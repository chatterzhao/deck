using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Deck.Core.Interfaces;
using Deck.Core.Models;
using Deck.Core.Serialization;
using Microsoft.Extensions.Logging;

namespace Deck.Services;

/// <summary>
/// custom 血缘与内容一致性服务。
/// 哈希规则：目录内所有文件的"相对路径 + 原始字节"，按相对路径排序后依次写入 SHA256。
/// 纳入注释与空白（配置即代码，注释是有意义的改动）；排除 Deck 自身元数据；不含外层目录名。
/// </summary>
public class CustomLineageService : ICustomLineageService
{
    public const string SourceFileName = ".deck-source.json";
    private static readonly string[] ExcludedFiles = { ".deck-metadata", SourceFileName };
    private readonly ILogger<CustomLineageService> _logger;

    public CustomLineageService(ILogger<CustomLineageService> logger) => _logger = logger;

    public string ComputeDirectoryHash(string directory)
    {
        if (!Directory.Exists(directory)) return string.Empty;

        var files = Directory.GetFiles(directory, "*", SearchOption.AllDirectories)
            .Where(path => !ExcludedFiles.Contains(Path.GetFileName(path), StringComparer.OrdinalIgnoreCase))
            .Select(path => new
            {
                Relative = Path.GetRelativePath(directory, path).Replace('\\', '/'),
                Path = path,
            })
            .OrderBy(item => item.Relative, StringComparer.Ordinal)
            .ToList();

        using var sha = SHA256.Create();
        foreach (var item in files)
        {
            var pathBytes = Encoding.UTF8.GetBytes(item.Relative);
            sha.TransformBlock(pathBytes, 0, pathBytes.Length, null, 0);

            var marker = new byte[] { 0x00 };
            sha.TransformBlock(marker, 0, marker.Length, null, 0);

            byte[] content;
            try { content = File.ReadAllBytes(item.Path); }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "读取文件用于哈希失败: {Path}", item.Path);
                content = Array.Empty<byte>();
            }

            // PROJECT_NAME 由 Deck 在复制时按 custom 名称改写，属预期行为而非"用户修改"。
            // 从 .env 中剔除该行，避免改名派生被误判为已修改；其余 env 变量仍纳入哈希。
            if (item.Relative == ".env")
                content = RemoveProjectNameLine(content);

            sha.TransformBlock(content, 0, content.Length, null, 0);
        }
        sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
        return Convert.ToHexString(sha.Hash ?? Array.Empty<byte>()).ToLowerInvariant();
    }

    /// <summary>剔除 .env 中的 PROJECT_NAME 行，保留其他内容与行序。</summary>
    private static byte[] RemoveProjectNameLine(byte[] content)
    {
        var text = Encoding.UTF8.GetString(content);
        var kept = text.Split('\n')
            .Where(line => !line.StartsWith("PROJECT_NAME=", StringComparison.Ordinal));
        return Encoding.UTF8.GetBytes(string.Join('\n', kept));
    }

    public async Task<CustomSourceInfo?> ReadSourceAsync(string customDirectory)
    {
        var path = Path.Combine(customDirectory, SourceFileName);
        if (!File.Exists(path)) return null;
        try
        {
            var text = await File.ReadAllTextAsync(path);
            return JsonSerializer.Deserialize(text, DeckJsonSerializerContext.Default.CustomSourceInfo);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "读取血缘标记失败: {Path}", path);
            return null;
        }
    }

    public async Task WriteSourceAsync(string customDirectory, CustomSourceInfo info)
    {
        if (!Directory.Exists(customDirectory)) return;
        var path = Path.Combine(customDirectory, SourceFileName);
        var text = JsonSerializer.Serialize(info, DeckJsonSerializerContext.Default.CustomSourceInfo);
        await File.WriteAllTextAsync(path, text);
    }

    public Task<CustomLineageStatus> GetStatusAsync(
        string projectRoot, string customName, CancellationToken cancellationToken)
        => GetStatusInternalAsync(projectRoot, customName, cancellationToken);

    public async Task<CustomLineageReport> GetReportAsync(
        string projectRoot, CancellationToken cancellationToken)
    {
        var report = new CustomLineageReport { ProjectRoot = Path.GetFullPath(projectRoot) };
        var customDir = Path.Combine(report.ProjectRoot, ".deck", "custom");
        if (!Directory.Exists(customDir)) return report;

        foreach (var directory in Directory.GetDirectories(customDir).OrderBy(path => path))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var name = Path.GetFileName(directory);
            report.Customs.Add(await GetStatusInternalAsync(report.ProjectRoot, name, cancellationToken));
        }
        return report;
    }

    private async Task<CustomLineageStatus> GetStatusInternalAsync(
        string projectRoot, string customName, CancellationToken cancellationToken)
    {
        var root = Path.GetFullPath(projectRoot);
        var customDir = Path.Combine(root, ".deck", "custom", customName);
        var status = new CustomLineageStatus
        {
            CustomName = customName,
            CustomPath = customDir,
        };

        if (!Directory.Exists(customDir))
        {
            status.Label = "custom 不存在";
            return status;
        }

        status.CurrentHash = ComputeDirectoryHash(customDir);
        var source = await ReadSourceAsync(customDir);
        status.Source = source;

        // 外部项目配置来源：三方比对（纳入时哈希 / 当前外部源 / 当前 Deck 副本）。
        // 这是"已有项目容器配置纳入"的核心——原文件改了，Deck 必须能感知。
        if (!string.IsNullOrEmpty(source?.OriginPath))
        {
            var originPath = source.OriginPath;
            status.OriginAvailable = Directory.Exists(originPath);
            status.OriginDrift = "unavailable";
            if (status.OriginAvailable)
            {
                status.CurrentOriginHash = ComputeDirectoryHash(originPath);
                status.OriginChanged = !string.IsNullOrEmpty(source.SourceHash)
                    && status.CurrentOriginHash != source.SourceHash;
                // 副本基线优先用 LocalBaselineHash；旧文件没有该字段时回退 SourceHash。
                var localBaseline = string.IsNullOrEmpty(source.LocalBaselineHash)
                    ? source.SourceHash : source.LocalBaselineHash;
                var localChanged = !string.IsNullOrEmpty(localBaseline)
                    && status.CurrentHash != localBaseline;
                status.OriginDrift = status.OriginChanged
                    ? (localChanged ? "both-changed" : "origin-changed")
                    : (localChanged ? "local-changed" : "in-sync");
            }
            status.MatchesSource = status.OriginDrift == "in-sync";
            status.Label = status.OriginDrift switch
            {
                "in-sync" => "与外部来源一致",
                "origin-changed" => "外部来源已更新",
                "local-changed" => "Deck 副本已修改",
                "both-changed" => "双侧均已修改 · 需决策",
                _ => "外部来源不可用",
            };
            return status;
        }

        if (source == null || string.IsNullOrEmpty(source.Template))
        {
            status.MatchesSource = false;
            status.Label = "独立配置 · 无上游";
            return status;
        }

        var templateDir = Path.Combine(root, ".deck", "templates", source.Template);
        status.TemplateAvailable = Directory.Exists(templateDir);
        status.MatchesSource = !string.IsNullOrEmpty(source.SourceHash)
            && status.CurrentHash == source.SourceHash;

        if (status.TemplateAvailable)
        {
            status.CurrentTemplateHash = ComputeDirectoryHash(templateDir);
            status.UpstreamChanged = !string.IsNullOrEmpty(source.SourceHash)
                && status.CurrentTemplateHash != source.SourceHash;
        }

        status.Label = status.MatchesSource
            ? (status.UpstreamChanged ? "与创建时一致 · 上游已更新" : "与上游一致")
            : (status.UpstreamChanged ? "已修改 · 上游也已更新" : "已修改");
        return status;
    }
}
