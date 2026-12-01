using Deck.Core.Models;
using Deck.Services;
using Xunit;

namespace Deck.Services.Tests;

public class ConfigurationDriftServiceTests
{
    [Fact]
    public async Task DetectAsync_ReportsNoDriftWhenSnapshotMatchesCustom()
    {
        var root = CreateTempProject();
        try
        {
            var custom = Path.Combine(root, ".deck", "custom", "demo");
            var image = Path.Combine(root, ".deck", "images", "demo-20260101-0000");
            Directory.CreateDirectory(custom);
            Directory.CreateDirectory(image);
            await File.WriteAllTextAsync(Path.Combine(custom, "Dockerfile"), "FROM alpine\n");
            await File.WriteAllTextAsync(Path.Combine(image, "Dockerfile"), "FROM alpine\n");
            await File.WriteAllTextAsync(Path.Combine(image, ".deck-metadata"),
                $"IMAGE_NAME=demo-20260101-0000\nSOURCE_CONFIG={custom}\nPROJECT_ROOT={root}\n");

            var service = new ConfigurationDriftService(
                Microsoft.Extensions.Logging.Abstractions.NullLogger<ConfigurationDriftService>.Instance);
            var report = await service.DetectAsync(root);

            Assert.Single(report.Snapshots);
            Assert.False(report.Snapshots[0].HasDrift);
            Assert.Equal(0, report.DriftCount);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task DetectAsync_ReportsModifiedFileAsDrift()
    {
        var root = CreateTempProject();
        try
        {
            var custom = Path.Combine(root, ".deck", "custom", "demo");
            var image = Path.Combine(root, ".deck", "images", "demo-20260101-0000");
            Directory.CreateDirectory(custom);
            Directory.CreateDirectory(image);
            await File.WriteAllTextAsync(Path.Combine(custom, "Dockerfile"), "FROM alpine:3.20\n");
            await File.WriteAllTextAsync(Path.Combine(image, "Dockerfile"), "FROM alpine:3.19\n");
            await File.WriteAllTextAsync(Path.Combine(image, ".deck-metadata"),
                $"IMAGE_NAME=demo-20260101-0000\nSOURCE_CONFIG={custom}\nPROJECT_ROOT={root}\n");

            var service = new ConfigurationDriftService(
                Microsoft.Extensions.Logging.Abstractions.NullLogger<ConfigurationDriftService>.Instance);
            var report = await service.DetectAsync(root);

            Assert.True(report.Snapshots[0].HasDrift);
            Assert.Contains(report.Snapshots[0].Files, item => item.File == "Dockerfile" && item.Kind == DriftKind.Modified);
            Assert.Equal(1, report.DriftCount);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task DetectAsync_HandlesJsonMetadataAndMissingCustom()
    {
        var root = CreateTempProject();
        try
        {
            var image = Path.Combine(root, ".deck", "images", "demo-20260101-0000");
            Directory.CreateDirectory(image);
            await File.WriteAllTextAsync(Path.Combine(image, ".deck-metadata"),
                """
                {"imageName":"demo-20260101-0000","sourceConfig":"/gone/.deck/custom/demo","projectRoot":"/gone"}
                """);

            var service = new ConfigurationDriftService(
                Microsoft.Extensions.Logging.Abstractions.NullLogger<ConfigurationDriftService>.Instance);
            var report = await service.DetectAsync(root);

            Assert.Contains("已不存在", report.Snapshots[0].Error);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static string CreateTempProject()
    {
        var root = Path.Combine(Path.GetTempPath(), $"deck-drift-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        return root;
    }
}
