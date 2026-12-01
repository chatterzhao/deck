using System.Diagnostics;
using System.Net.Http.Headers;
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
            _logger.LogDebug(ex, "镜像源测试失败: {Url}", candidate.Url);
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
