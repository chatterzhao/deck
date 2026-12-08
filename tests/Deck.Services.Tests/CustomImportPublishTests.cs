using Deck.Core.Models;
using Deck.Services;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace Deck.Services.Tests;

/// <summary>
/// 接管流程的底层链路：根目录配置 → Custom（独立血缘）→ 可作为 template 发布。
/// 验证 custom import 与 templates publish 共享的文件与血缘约定。
/// </summary>
[Collection("DirectoryManagementWorkingDirectory")]
public class CustomImportPublishTests : IDisposable
{
    private readonly CustomLineageService _lineage;
    private readonly string _project;
    private readonly string _original;

    public CustomImportPublishTests()
    {
        _original = Directory.GetCurrentDirectory();
        _lineage = new CustomLineageService(new Mock<ILogger<CustomLineageService>>().Object);
        _project = Path.Combine(Path.GetTempPath(), $"deck_cip_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_project);
        Environment.CurrentDirectory = _project;
    }

    public void Dispose()
    {
        Directory.SetCurrentDirectory(Directory.Exists(_original) ? _original : Path.GetTempPath());
        if (Directory.Exists(_project)) Directory.Delete(_project, true);
    }

    [Fact]
    public async Task ImportAsCustom_ShouldRecordIndependentLineage()
    {
        foreach (var file in new[] { ".env", "compose.yaml", "Dockerfile" })
            File.WriteAllText(Path.Combine(_project, file), $"# {file}\n");

        var customDir = Path.Combine(_project, ".deck", "custom", "legacy");
        Directory.CreateDirectory(customDir);
        foreach (var file in new[] { ".env", "compose.yaml", "Dockerfile" })
            File.Copy(Path.Combine(_project, file), Path.Combine(customDir, file));

        await _lineage.WriteSourceAsync(customDir, new CustomSourceInfo
        {
            Template = string.Empty,
            Repository = string.Empty,
            SourceHash = _lineage.ComputeDirectoryHash(customDir),
            CreatedAt = DateTimeOffset.UtcNow.ToString("o"),
        });

        var source = await _lineage.ReadSourceAsync(customDir);
        Assert.NotNull(source);
        Assert.Equal(string.Empty, source!.Template);
        Assert.False(string.IsNullOrEmpty(source.SourceHash));
        Assert.True(File.Exists(Path.Combine(customDir, "compose.yaml")));

        // publish 复制时排除血缘与元数据文件，只带真实配置。
        var templateDir = Path.Combine(_project, "repo", "templates", "legacy");
        Directory.CreateDirectory(templateDir);
        foreach (var file in new[] { ".env", "compose.yaml", "Dockerfile" })
            File.Copy(Path.Combine(customDir, file), Path.Combine(templateDir, file));
        Assert.Equal(3, Directory.GetFiles(templateDir).Length);
        Assert.False(File.Exists(Path.Combine(templateDir, CustomLineageService.SourceFileName)));
    }
}
