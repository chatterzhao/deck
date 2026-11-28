using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using Deck.Core.Interfaces;
using Deck.Core.Models;
using Microsoft.Extensions.Logging;

namespace Deck.Services;

public class RegistryMirrorService : IRegistryMirrorService
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<RegistryMirrorService> _logger;

    private static readonly RegistryMirrorCandidate[] DefaultCandidates =
    {
        new("DaoCloud", "https://docker.m.daocloud.io"),
        new("轩辕镜像", "https://docker.xuanyuan.me"),
        new("1MS", "https://docker.1ms.run")
    };

    public RegistryMirrorService(HttpClient httpClient, ILogger<RegistryMirrorService> logger)
    {
        _httpClient = httpClient;
        _logger = logger;
    }

    public IReadOnlyList<RegistryMirrorCandidate> GetCandidates() => DefaultCandidates;

    public async Task<IReadOnlyList<RegistryMirrorTestResult>> TestAsync(
        IEnumerable<RegistryMirrorCandidate>? candidates = null,
        CancellationToken cancellationToken = default)
    {
        var selectedCandidates = candidates?.ToArray() ?? DefaultCandidates;
        var results = await Task.WhenAll(selectedCandidates.Select(candidate =>
            TestCandidateAsync(candidate, cancellationToken)));
        return results.OrderByDescending(result => result.IsAvailable)
            .ThenBy(result => result.ResponseTimeMs)
            .ToArray();
    }

    public async Task ConfigureKiriAsync(
        string configPath,
        IEnumerable<string> mirrors,
        CancellationToken cancellationToken = default)
    {
        var normalizedMirrors = mirrors
            .Select(NormalizeMirrorUrl)
            .Where(url => !string.IsNullOrEmpty(url))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(16)
            .ToArray();

        if (normalizedMirrors.Length == 0)
        {
            throw new ArgumentException("至少需要一个有效镜像源", nameof(mirrors));
        }

        JsonNode root;
        if (File.Exists(configPath))
        {
            var existing = await File.ReadAllTextAsync(configPath, cancellationToken);
            root = JsonNode.Parse(existing) ?? throw new InvalidDataException("Kiri 配置不是有效 JSON 对象");
            if (root is not JsonObject)
            {
                throw new InvalidDataException("Kiri 配置根节点必须是 JSON 对象");
            }
        }
        else
        {
            root = new JsonObject();
        }

        root["registry-mirrors"] = new JsonArray(normalizedMirrors.Select(url => JsonValue.Create(url)).ToArray());
        var directory = Path.GetDirectoryName(configPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        if (File.Exists(configPath))
        {
            var backupPath = $"{configPath}.backup.{DateTime.Now:yyyyMMdd-HHmmss}";
            File.Copy(configPath, backupPath);
        }

        var tempPath = configPath + ".tmp";
        await File.WriteAllTextAsync(tempPath, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), cancellationToken);
        File.Move(tempPath, configPath, true);
        _logger.LogInformation("已配置 Kiri 镜像源: {Mirrors}", normalizedMirrors);
    }

    public async Task<IReadOnlyList<string>> GetKiriMirrorsAsync(
        string? configPath = null,
        CancellationToken cancellationToken = default)
    {
        configPath ??= Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".kiri",
            "daemon.json");

        if (!File.Exists(configPath))
        {
            return Array.Empty<string>();
        }

        var root = JsonNode.Parse(await File.ReadAllTextAsync(configPath, cancellationToken)) as JsonObject;
        var mirrors = root?["registry-mirrors"] as JsonArray;
        return mirrors?
            .Where(node => node is JsonValue value && value.TryGetValue<string>(out _))
            .Select(node => node!.GetValue<string>())
            .ToArray() ?? Array.Empty<string>();
    }

    private async Task<RegistryMirrorTestResult> TestCandidateAsync(
        RegistryMirrorCandidate candidate,
        CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            using var request = new HttpRequestMessage(HttpMethod.Get,
                new Uri(NormalizeMirrorUrl(candidate.Url) + "/v2/library/hello-world/manifests/latest"));
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.oci.image.index.v1+json"));
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.docker.distribution.manifest.list.v2+json"));
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.docker.distribution.manifest.v2+json"));

            using var response = await _httpClient.SendAsync(request, timeout.Token);
            var statusCode = (int)response.StatusCode;
            var isAvailable = statusCode is 200 or 401;
            return new RegistryMirrorTestResult
            {
                Candidate = candidate,
                IsAvailable = isAvailable,
                ResponseTimeMs = stopwatch.ElapsedMilliseconds,
                StatusCode = statusCode,
                ErrorMessage = isAvailable ? null : $"HTTP {statusCode}"
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return new RegistryMirrorTestResult
            {
                Candidate = candidate,
                IsAvailable = false,
                ResponseTimeMs = stopwatch.ElapsedMilliseconds,
                ErrorMessage = ex.Message
            };
        }
    }

    private static string NormalizeMirrorUrl(string mirror)
    {
        var value = mirror.Trim().TrimEnd('/');
        if (!value.Contains("://", StringComparison.Ordinal))
        {
            value = "https://" + value;
        }

        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp) ||
            string.IsNullOrWhiteSpace(uri.Host) ||
            !string.IsNullOrEmpty(uri.UserInfo))
        {
            return string.Empty;
        }

        return uri.GetLeftPart(UriPartial.Authority);
    }
}
