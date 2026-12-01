using System.Text.Json;
using Deck.Core.Interfaces;
using Deck.Core.Models;
using Deck.Core.Serialization;
using Microsoft.Extensions.Logging;

namespace Deck.Services;

/// <summary>
/// 逐文件比较 custom 与 images 快照，判断配置是否已漂移。
/// 快照是只读证据，本服务绝不修改任何一边；只输出报告供 UI 提示"重新构建"。
/// </summary>
public class ConfigurationDriftService : IConfigurationDriftService
{
    private readonly ILogger<ConfigurationDriftService> _logger;

    public ConfigurationDriftService(ILogger<ConfigurationDriftService> logger)
    {
        _logger = logger;
    }

    public async Task<ProjectDriftReport> DetectAsync(string projectRoot, CancellationToken cancellationToken = default)
    {
        var report = new ProjectDriftReport { ProjectRoot = Path.GetFullPath(projectRoot) };
        var imagesDir = Path.Combine(report.ProjectRoot, ".deck", "images");
        if (!Directory.Exists(imagesDir)) return report;

        foreach (var imageDir in Directory.GetDirectories(imagesDir).OrderBy(path => path))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var imageName = Path.GetFileName(imageDir);
            report.Snapshots.Add(await DetectOneAsync(report.ProjectRoot, imageName, imageDir, cancellationToken));
        }
        return report;
    }

    public async Task<ConfigurationDriftReport> DetectSnapshotAsync(
        string projectRoot, string imageName, CancellationToken cancellationToken = default)
    {
        var root = Path.GetFullPath(projectRoot);
        var imageDir = Path.Combine(root, ".deck", "images", imageName);
        if (!Directory.Exists(imageDir))
            return new ConfigurationDriftReport
            {
                ProjectRoot = root,
                ImageName = imageName,
                Error = "images 快照不存在",
            };
        return await DetectOneAsync(root, imageName, imageDir, cancellationToken);
    }

    private async Task<ConfigurationDriftReport> DetectOneAsync(
        string projectRoot, string imageName, string imageDir, CancellationToken cancellationToken)
    {
        var result = new ConfigurationDriftReport
        {
            ProjectRoot = projectRoot,
            ImageName = imageName,
        };

        var metadata = await ReadMetadataAsync(imageDir);
        if (metadata == null)
        {
            result.Error = "快照缺少 .deck-metadata";
            return result;
        }

        result.CreatedAt = metadata.CreatedAt;
        var customName = Path.GetFileName(metadata.SourceConfig.TrimEnd('/', '\\'));
        result.CustomName = customName;

        if (string.IsNullOrEmpty(customName))
        {
            result.Error = "快照未记录来源 custom";
            return result;
        }

        var customDir = Path.Combine(projectRoot, ".deck", "custom", customName);
        if (!Directory.Exists(customDir))
        {
            result.Error = $"来源 custom 已不存在: {customName}";
            return result;
        }

        var customFiles = EnumerateFiles(customDir);
        var imageFiles = EnumerateFiles(imageDir);

        foreach (var file in customFiles.Keys.Union(imageFiles.Keys).OrderBy(name => name))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var customHas = customFiles.TryGetValue(file, out var customSize);
            var imageHas = imageFiles.TryGetValue(file, out var imageSize);
            var change = new DriftFileChange
            {
                File = file,
                CustomSize = customHas ? customSize : 0,
                ImageSize = imageHas ? imageSize : 0,
            };

            if (customHas && imageHas)
                change.Kind = customSize == imageSize && FilesEqual(
                    Path.Combine(customDir, file), Path.Combine(imageDir, file)) ? DriftKind.Same : DriftKind.Modified;
            else if (customHas)
                change.Kind = DriftKind.Added;
            else
                change.Kind = DriftKind.Removed;

            result.Files.Add(change);
        }

        result.HasDrift = result.Files.Any(item => item.Kind != DriftKind.Same);
        return result;
    }

    private static Dictionary<string, long> EnumerateFiles(string directory)
    {
        var result = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.GetFiles(directory, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(directory, file).Replace('\\', '/');
            if (relative == ".deck-metadata") continue;
            result[relative] = new FileInfo(file).Length;
        }
        return result;
    }

    private static bool FilesEqual(string left, string right)
    {
        try
        {
            var leftBytes = File.ReadAllBytes(left);
            var rightBytes = File.ReadAllBytes(right);
            return leftBytes.AsSpan().SequenceEqual(rightBytes);
        }
        catch
        {
            return false;
        }
    }

    private static async Task<ImageMetadata?> ReadMetadataAsync(string imageDir)
    {
        var path = Path.Combine(imageDir, ".deck-metadata");
        if (!File.Exists(path)) return null;
        var text = await File.ReadAllTextAsync(path);

        var trimmed = text.TrimStart();
        if (trimmed.StartsWith('{'))
        {
            try
            {
                return JsonSerializer.Deserialize(text, DeckJsonSerializerContext.Default.ImageMetadata);
            }
            catch
            {
                return null;
            }
        }

        var metadata = new ImageMetadata { ImageName = Path.GetFileName(imageDir) };
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split('=', 2);
            if (parts.Length != 2) continue;
            var key = parts[0].Trim();
            var value = parts[1].Trim();
            switch (key)
            {
                case "IMAGE_NAME": metadata.ImageName = value; break;
                case "CREATED_AT": DateTime.TryParse(value, out var created); metadata.CreatedAt = created; break;
                case "SOURCE_CONFIG": metadata.SourceConfig = value; break;
                case "PROJECT_ROOT": metadata.ProjectRoot = value; break;
            }
        }
        return metadata;
    }
}
