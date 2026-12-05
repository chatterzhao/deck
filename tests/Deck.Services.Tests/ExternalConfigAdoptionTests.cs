using Deck.Core.Models;
using Deck.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Deck.Services.Tests;

/// <summary>
/// 已有项目容器配置纳入：发现、标准化复制、外部来源三方漂移判定。
/// </summary>
public class ExternalConfigAdoptionTests
{
    private readonly CustomLineageService _lineage = new(NullLogger<CustomLineageService>.Instance);

    [Fact]
    public void DiscoverFindsComposeVariantsAndClassifiesCompleteness()
    {
        var root = Path.Combine(Path.GetTempPath(), $"discover-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(root);
            // 根目录：只有 docker-compose.yml（partial）
            File.WriteAllText(Path.Combine(root, "docker-compose.yml"), "services: {}");
            // docker/ 子目录：完整三件套（complete）
            var dockerDir = Path.Combine(root, "docker");
            Directory.CreateDirectory(dockerDir);
            File.WriteAllText(Path.Combine(dockerDir, "compose.yaml"), "services: {}");
            File.WriteAllText(Path.Combine(dockerDir, "Dockerfile"), "FROM alpine");
            File.WriteAllText(Path.Combine(dockerDir, ".env"), "PROJECT_NAME=demo");

            var shallow = ConfigDiscovery.Discover(root, deep: false);
            Assert.Single(shallow);
            Assert.Equal("partial", shallow[0].Completeness);
            Assert.Contains("docker-compose.yml", shallow[0].Files);

            var deep = ConfigDiscovery.Discover(root, deep: true);
            Assert.Equal(2, deep.Count);
            Assert.Contains(deep, g => g.Completeness == "complete" && g.Directory == dockerDir);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void CopyStandardizedNormalizesComposeAndDockerfileNames()
    {
        var source = Path.Combine(Path.GetTempPath(), $"adopt-src-{Guid.NewGuid():N}");
        var target = Path.Combine(Path.GetTempPath(), $"adopt-dst-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(source);
            File.WriteAllText(Path.Combine(source, "docker-compose.yml"), "services: {}\n# from variant");
            File.WriteAllText(Path.Combine(source, "Dockerfile.dev"), "FROM alpine\n");
            File.WriteAllText(Path.Combine(source, ".env"), "PROJECT_NAME=orig\n");

            var copied = ConfigDiscovery.CopyStandardized(source, target);
            Assert.Contains("compose.yaml", copied);
            Assert.Contains("Dockerfile", copied);
            Assert.Contains(".env", copied);
            Assert.True(File.Exists(Path.Combine(target, "compose.yaml")));
            Assert.False(File.Exists(Path.Combine(target, "docker-compose.yml")));
            Assert.True(File.Exists(Path.Combine(target, "Dockerfile")));
            Assert.Contains("# from variant", File.ReadAllText(Path.Combine(target, "compose.yaml")));
        }
        finally
        {
            if (Directory.Exists(source)) Directory.Delete(source, true);
            if (Directory.Exists(target)) Directory.Delete(target, true);
        }
    }

    [Fact]
    public async Task StandardizedRenameDoesNotReportImmediateDrift()
    {
        // 真实场景：来源用 docker-compose.yml + Dockerfile.dev，导入后标准化为 compose.yaml + Dockerfile。
        // 文件名不同导致目录哈希天然不同；分离 SourceHash 与 LocalBaselineHash 后不应误报漂移。
        var project = Path.Combine(Path.GetTempPath(), $"adopt-rename-{Guid.NewGuid():N}");
        var origin = Path.Combine(Path.GetTempPath(), $"adopt-rename-src-{Guid.NewGuid():N}");
        try
        {
            var custom = Path.Combine(project, ".deck", "custom", "demo");
            Directory.CreateDirectory(origin);
            File.WriteAllText(Path.Combine(origin, "docker-compose.yml"), "services: {}\n");
            File.WriteAllText(Path.Combine(origin, "Dockerfile.dev"), "FROM alpine\n");
            var copied = ConfigDiscovery.CopyStandardized(origin, custom);
            Assert.Equal(2, copied.Count);

            await _lineage.WriteSourceAsync(custom, new CustomSourceInfo
            {
                OriginPath = origin, OriginKind = "external",
                SourceHash = _lineage.ComputeDirectoryHash(origin),
                LocalBaselineHash = _lineage.ComputeDirectoryHash(custom),
                CreatedAt = "2026-12-05T00:00:00Z",
            });

            var status = await _lineage.GetStatusAsync(project, "demo", CancellationToken.None);
            Assert.Equal("in-sync", status.OriginDrift);
            Assert.NotEqual(status.CurrentHash, status.CurrentOriginHash); // 哈希确实不同
            Assert.True(status.MatchesSource);
        }
        finally
        {
            if (Directory.Exists(project)) Directory.Delete(project, true);
            if (Directory.Exists(origin)) Directory.Delete(origin, true);
        }
    }

    [Fact]
    public async Task LineageReportsExternalOriginDriftStates()
    {
        var project = Path.Combine(Path.GetTempPath(), $"adopt-project-{Guid.NewGuid():N}");
        var origin = Path.Combine(Path.GetTempPath(), $"adopt-origin-{Guid.NewGuid():N}");
        try
        {
            var custom = Path.Combine(project, ".deck", "custom", "demo");
            Directory.CreateDirectory(origin);
            Directory.CreateDirectory(custom);
            var originFile = Path.Combine(origin, "compose.yaml");
            var customFile = Path.Combine(custom, "compose.yaml");
            File.WriteAllText(originFile, "services: {}\n# v1");
            File.WriteAllText(customFile, "services: {}\n# v1");
            var adoptedHash = _lineage.ComputeDirectoryHash(origin);
            await _lineage.WriteSourceAsync(custom, new CustomSourceInfo
            {
                OriginPath = origin, OriginKind = "external",
                SourceHash = adoptedHash,
                LocalBaselineHash = _lineage.ComputeDirectoryHash(custom),
                CreatedAt = "2026-12-05T00:00:00Z",
            });

            var inSync = await _lineage.GetStatusAsync(project, "demo", CancellationToken.None);
            Assert.True(inSync.OriginAvailable);
            Assert.Equal("in-sync", inSync.OriginDrift);

            // 外部源改了 → origin-changed
            File.WriteAllText(originFile, "services: {}\n# v2 from origin");
            var originChanged = await _lineage.GetStatusAsync(project, "demo", CancellationToken.None);
            Assert.Equal("origin-changed", originChanged.OriginDrift);

            // 副本也改了 → both-changed
            File.WriteAllText(customFile, "services: {}\n# v2 from deck");
            var both = await _lineage.GetStatusAsync(project, "demo", CancellationToken.None);
            Assert.Equal("both-changed", both.OriginDrift);

            // 外部源消失 → unavailable
            Directory.Delete(origin, true);
            var missing = await _lineage.GetStatusAsync(project, "demo", CancellationToken.None);
            Assert.Equal("unavailable", missing.OriginDrift);
            Assert.False(missing.OriginAvailable);
        }
        finally
        {
            if (Directory.Exists(project)) Directory.Delete(project, true);
            if (Directory.Exists(origin)) Directory.Delete(origin, true);
        }
    }
}
