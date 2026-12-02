using Deck.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Deck.Services.Tests;

public class CustomLineageServiceTests
{
    private readonly CustomLineageService _service =
        new(NullLogger<CustomLineageService>.Instance);

    [Fact]
    public async Task HashIgnoresOuterDirectoryNameAndDeckMetadata()
    {
        var rootA = Path.Combine(Path.GetTempPath(), $"lineage-a-{Guid.NewGuid():N}");
        var rootB = Path.Combine(Path.GetTempPath(), $"lineage-b-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(rootA);
            Directory.CreateDirectory(rootB);
            await File.WriteAllTextAsync(Path.Combine(rootA, "Dockerfile"), "FROM alpine\n# comment\n");
            await File.WriteAllTextAsync(Path.Combine(rootB, "Dockerfile"), "FROM alpine\n# comment\n");
            await File.WriteAllTextAsync(Path.Combine(rootA, ".deck-metadata"), "different-a");
            await File.WriteAllTextAsync(Path.Combine(rootB, ".deck-metadata"), "different-b");

            Assert.Equal(_service.ComputeDirectoryHash(rootA), _service.ComputeDirectoryHash(rootB));
        }
        finally { Directory.Delete(rootA, true); Directory.Delete(rootB, true); }
    }

    [Fact]
    public async Task HashDetectsCommentChange()
    {
        var root = Path.Combine(Path.GetTempPath(), $"lineage-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(root);
            var file = Path.Combine(root, "Dockerfile");
            await File.WriteAllTextAsync(file, "FROM alpine\n# original\n");
            var before = _service.ComputeDirectoryHash(root);
            await File.WriteAllTextAsync(file, "FROM alpine\n# changed\n");
            Assert.NotEqual(before, _service.ComputeDirectoryHash(root));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task StatusReportsMatchingAndModifiedCustom()
    {
        var project = Path.Combine(Path.GetTempPath(), $"lineage-project-{Guid.NewGuid():N}");
        try
        {
            var templates = Path.Combine(project, ".deck", "templates", "demo");
            var custom = Path.Combine(project, ".deck", "custom", "demo");
            Directory.CreateDirectory(templates);
            Directory.CreateDirectory(custom);
            await File.WriteAllTextAsync(Path.Combine(templates, "Dockerfile"), "FROM alpine\n");
            await File.WriteAllTextAsync(Path.Combine(custom, "Dockerfile"), "FROM alpine\n");
            var sourceHash = _service.ComputeDirectoryHash(templates);
            await _service.WriteSourceAsync(custom, new Deck.Core.Models.CustomSourceInfo
            {
                Template = "demo", Repository = "https://gitee.com/zhaoquan/deck.git",
                SourceHash = sourceHash, CreatedAt = "2026-12-01T00:00:00Z",
            });

            var matched = await _service.GetStatusAsync(project, "demo", CancellationToken.None);
            Assert.True(matched.MatchesSource);
            Assert.Equal("与上游一致", matched.Label);
            Assert.True(matched.TemplateAvailable);

            await File.WriteAllTextAsync(Path.Combine(custom, "Dockerfile"), "FROM alpine:3.20\n");
            var modified = await _service.GetStatusAsync(project, "demo", CancellationToken.None);
            Assert.False(modified.MatchesSource);
            Assert.Equal("已修改", modified.Label);
        }
        finally { Directory.Delete(project, true); }
    }
}
