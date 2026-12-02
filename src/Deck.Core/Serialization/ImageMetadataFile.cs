using System.Globalization;
using System.Text.Json;
using Deck.Core.Models;

namespace Deck.Core.Serialization;

/// <summary>
/// .deck-metadata 的唯一读写实现。
///
/// 规范格式：JSON，显式带 format / schemaVersion 标识。
/// 历史格式：无标识 JSON（v0）与 deck-shell 留下的 KEY=VALUE，只读兼容；
/// 两者都不得再被写入，通过 `deck images migrate` 升级为规范格式。
/// </summary>
public static class ImageMetadataFile
{
    public const string CanonicalFormat = "deck-image-metadata";
    public const int CanonicalVersion = 1;

    private static readonly char[] LeadingWhitespace = { '\uFEFF', ' ', '\t', '\r', '\n' };

    /// <summary>
    /// 以规范格式序列化；调用方不得再自行拼装元数据文本。
    /// </summary>
    public static string Serialize(ImageMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        metadata.Format = CanonicalFormat;
        metadata.SchemaVersion = CanonicalVersion;
        return JsonSerializer.Serialize(metadata, DeckJsonSerializerContext.Default.ImageMetadata);
    }

    /// <summary>
    /// 读取任意历史格式；未来版本（schemaVersion 大于当前）明确拒绝，避免静默误读。
    /// </summary>
    public static ImageMetadata? Deserialize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;

        var trimmed = text.TrimStart(LeadingWhitespace);
        if (trimmed.StartsWith('{'))
        {
            try
            {
                var metadata = JsonSerializer.Deserialize(trimmed, DeckJsonSerializerContext.Default.ImageMetadata);
                if (metadata is null) return null;
                return metadata.SchemaVersion is > CanonicalVersion ? null : metadata;
            }
            catch (JsonException)
            {
                // 损坏的 JSON 继续尝试历史 KEY=VALUE，尽量保留可读信息。
            }
        }

        return ParseKeyValue(trimmed);
    }

    /// <summary>
    /// 判断文件是否需要迁移到规范格式；无法解析时返回 false（调用方应先判 null 以计入失败）。
    /// </summary>
    public static bool NeedsMigration(string? text)
    {
        var metadata = Deserialize(text);
        return NeedsMigration(metadata);
    }

    /// <summary>
    /// 判断已解析的元数据是否需要迁移。与字符串重载共用同一判定，避免二次解析造成语义分歧。
    /// </summary>
    public static bool NeedsMigration(ImageMetadata? metadata) =>
        metadata is not null
        && (metadata.Format != CanonicalFormat || metadata.SchemaVersion != CanonicalVersion);

    private static ImageMetadata? ParseKeyValue(string text)
    {
        var metadata = new ImageMetadata { ImageName = string.Empty };
        var found = false;

        foreach (var line in text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = line.IndexOf('=');
            if (separator <= 0) continue;

            var key = line[..separator].Trim();
            var value = line[(separator + 1)..].Trim();
            if (value.Length == 0) continue;

            switch (key)
            {
                case "IMAGE_NAME": metadata.ImageName = value; break;
                case "CREATED_AT": metadata.CreatedAt = ParseDate(value) ?? metadata.CreatedAt; break;
                case "CREATED_BY": metadata.CreatedBy = value; break;
                case "SOURCE_CONFIG": metadata.SourceConfig = value; break;
                case "PROJECT_ROOT": metadata.ProjectRoot = value; break;
                case "ENGINE": metadata.Engine = value; break;
                case "CONTAINER_NAME": metadata.ContainerName = value; break;
                case "BUILD_STATUS":
                    if (Enum.TryParse<BuildStatus>(value, ignoreCase: true, out var status))
                        metadata.BuildStatus = status;
                    break;
                case "LAST_STARTED": metadata.LastStarted = ParseDate(value) ?? metadata.LastStarted; break;
                default: continue;
            }

            found = true;
        }

        return found ? metadata : null;
    }

    private static DateTime? ParseDate(string value) =>
        DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed)
            ? parsed
            : null;
}
