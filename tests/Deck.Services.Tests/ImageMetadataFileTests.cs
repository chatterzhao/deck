using System.Text.Json;
using Deck.Core.Models;
using Deck.Core.Serialization;
using FluentAssertions;
using Xunit;

namespace Deck.Services.Tests;

/// <summary>
/// .deck-metadata 唯一读写实现的契约测试：
/// 规范格式必须带标识，历史格式只读兼容且必须被识别为待迁移。
/// </summary>
public class ImageMetadataFileTests
{
    [Fact]
    public void Serialize_WritesCanonicalFormatAndVersion()
    {
        var metadata = new ImageMetadata
        {
            ImageName = "demo-build",
            SourceConfig = "demo-custom",
            Engine = "docker",
            BuildStatus = BuildStatus.Prepared,
        };

        var json = ImageMetadataFile.Serialize(metadata);

        using var document = JsonDocument.Parse(json);
        document.RootElement.GetProperty("format").GetString().Should().Be("deck-image-metadata");
        document.RootElement.GetProperty("schemaVersion").GetInt32().Should().Be(1);
        document.RootElement.GetProperty("imageName").GetString().Should().Be("demo-build");
        metadata.Format.Should().Be(ImageMetadataFile.CanonicalFormat);
        metadata.SchemaVersion.Should().Be(ImageMetadataFile.CanonicalVersion);
    }

    [Fact]
    public void Deserialize_CanonicalJson_ShouldNotNeedMigration()
    {
        const string json = """
            {"format":"deck-image-metadata","schemaVersion":1,"imageName":"demo","sourceConfig":"demo-custom","engine":"kiri","buildStatus":3,"projectRoot":"/tmp/project"}
            """;

        var metadata = ImageMetadataFile.Deserialize(json);

        metadata.Should().NotBeNull();
        metadata!.ImageName.Should().Be("demo");
        metadata.Engine.Should().Be("kiri");
        metadata.BuildStatus.Should().Be(BuildStatus.Running);
        metadata.ProjectRoot.Should().Be("/tmp/project");
        ImageMetadataFile.NeedsMigration(json).Should().BeFalse();
    }

    [Fact]
    public void Deserialize_LegacyJsonWithoutMarker_ShouldNeedMigration()
    {
        const string json = """
            {"imageName":"legacy-json","sourceConfig":"legacy-custom","buildStatus":2}
            """;

        var metadata = ImageMetadataFile.Deserialize(json);

        metadata.Should().NotBeNull();
        metadata!.ImageName.Should().Be("legacy-json");
        metadata.Format.Should().BeNull();
        ImageMetadataFile.NeedsMigration(json).Should().BeTrue();
    }

    [Fact]
    public void Deserialize_KeyValue_ShouldReadAllFieldsAndNeedMigration()
    {
        const string text = "IMAGE_NAME=legacy-kv\nCREATED_AT=2026-12-02T01:00:00Z\nCREATED_BY=tester\nSOURCE_CONFIG=kv-custom\nPROJECT_ROOT=/tmp/kv\nENGINE=podman\nCONTAINER_NAME=kv-container\nBUILD_STATUS=Running\nLAST_STARTED=2026-12-02T02:00:00Z";

        var metadata = ImageMetadataFile.Deserialize(text);

        metadata.Should().NotBeNull();
        metadata!.ImageName.Should().Be("legacy-kv");
        metadata.CreatedBy.Should().Be("tester");
        metadata.SourceConfig.Should().Be("kv-custom");
        metadata.ProjectRoot.Should().Be("/tmp/kv");
        metadata.Engine.Should().Be("podman");
        metadata.ContainerName.Should().Be("kv-container");
        metadata.BuildStatus.Should().Be(BuildStatus.Running);
        metadata.LastStarted.Should().NotBeNull();
        ImageMetadataFile.NeedsMigration(text).Should().BeTrue();
    }

    [Fact]
    public void Deserialize_UnsupportedSchemaVersion_ShouldReturnNull()
    {
        const string json = """
            {"format":"deck-image-metadata","schemaVersion":2,"imageName":"future"}
            """;

        ImageMetadataFile.Deserialize(json).Should().BeNull();
    }

    [Fact]
    public void Deserialize_UnrecognizedText_ShouldReturnNull()
    {
        ImageMetadataFile.Deserialize("not metadata at all").Should().BeNull();
        ImageMetadataFile.Deserialize(null).Should().BeNull();
    }

    [Fact]
    public void UnparseableMetadata_IsReportedAsFailed_NotSilentlySkipped()
    {
        // migrate 契约：无法解析的快照必须计入 Failed 并逐个报错，不能静默归入 Skipped。
        // 判定顺序由 CLI handler 保证：先 Deserialize 判 null，再调用 NeedsMigration(metadata)。
        foreach (var broken in new[] { "not metadata at all", "!!!", "{ broken json" })
        {
            var metadata = ImageMetadataFile.Deserialize(broken);

            metadata.Should().BeNull();
            // 对象重载对 null 返回 false，因此必须先判 null 才能正确计入 Failed。
            ImageMetadataFile.NeedsMigration(metadata).Should().BeFalse();
        }
    }

    [Fact]
    public void SerializeThenDeserialize_ShouldPreserveFields()
    {
        var original = new ImageMetadata
        {
            ImageName = "roundtrip",
            CreatedAt = new DateTime(2026, 12, 2, 1, 2, 3, DateTimeKind.Utc),
            CreatedBy = "tester",
            SourceConfig = "custom",
            ProjectRoot = "/tmp/project",
            BuildStatus = BuildStatus.Built,
            Engine = "docker",
            ContainerName = "container",
        };

        var restored = ImageMetadataFile.Deserialize(ImageMetadataFile.Serialize(original));

        restored.Should().NotBeNull();
        restored!.ImageName.Should().Be(original.ImageName);
        restored.CreatedBy.Should().Be(original.CreatedBy);
        restored.SourceConfig.Should().Be(original.SourceConfig);
        restored.ProjectRoot.Should().Be(original.ProjectRoot);
        restored.BuildStatus.Should().Be(original.BuildStatus);
        restored.Engine.Should().Be(original.Engine);
        restored.ContainerName.Should().Be(original.ContainerName);
        restored.Format.Should().Be(ImageMetadataFile.CanonicalFormat);
        restored.SchemaVersion.Should().Be(ImageMetadataFile.CanonicalVersion);
    }
}
