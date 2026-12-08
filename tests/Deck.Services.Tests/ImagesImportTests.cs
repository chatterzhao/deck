using Deck.Core.Models;
using Deck.Services;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace Deck.Services.Tests;

/// <summary>
/// images import 场景：把项目根目录已有的 Dockerfile/compose/.env 导入为 images 快照。
/// 验证的是命令所依赖的服务链路：目录创建 + 文件落盘 + JSON 元数据。
/// </summary>
[Collection("DirectoryManagementWorkingDirectory")]
public class ImagesImportTests : IDisposable
{
    private readonly DirectoryManagementService _service;
    private readonly string _project;
    private readonly string _original;

    public ImagesImportTests()
    {
        _original = Directory.GetCurrentDirectory();
        var fileSystem = new FileSystemService(new Mock<ILogger<FileSystemService>>().Object);
        var permissions = new ImagePermissionService(new Mock<ILogger<ImagePermissionService>>().Object);
        _service = new DirectoryManagementService(new Mock<ILogger<DirectoryManagementService>>().Object, fileSystem, permissions);
        _project = Path.Combine(Path.GetTempPath(), $"deck_import_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_project);
        Environment.CurrentDirectory = _project;
    }

    public void Dispose()
    {
        Directory.SetCurrentDirectory(Directory.Exists(_original) ? _original : Path.GetTempPath());
        if (Directory.Exists(_project)) Directory.Delete(_project, true);
    }

    [Fact]
    public async Task ImportRootConfig_ShouldCreateSnapshotWithMetadata()
    {
        File.WriteAllText(Path.Combine(_project, "Dockerfile"), "FROM alpine\n");
        File.WriteAllText(Path.Combine(_project, "compose.yaml"), "services: {}\n");
        File.WriteAllText(Path.Combine(_project, ".env"), "PROJECT_NAME=legacy\n");

        var name = "legacy-app";
        var imageDir = _service.GetImageDirectory(name);
        Directory.CreateDirectory(imageDir);
        foreach (var file in new[] { "Dockerfile", "compose.yaml", ".env" })
            File.Copy(Path.Combine(_project, file), Path.Combine(imageDir, file), false);

        var metadata = new ImageMetadata
        {
            ImageName = name,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = "deck",
            SourceConfig = _project,
            ProjectRoot = Path.GetFullPath(Directory.GetCurrentDirectory()),
            BuildStatus = BuildStatus.Prepared,
            Engine = "podman",
        };
        await _service.SaveImageMetadataAsync(metadata);

        var reloaded = await _service.GetImageMetadataAsync(name);
        Assert.NotNull(reloaded);
        Assert.Equal("podman", reloaded!.Engine);
        Assert.Equal(BuildStatus.Prepared, reloaded.BuildStatus);
        Assert.Equal(_project, reloaded.SourceConfig);
        Assert.True(File.Exists(Path.Combine(imageDir, ".env")));
        Assert.True(File.Exists(Path.Combine(imageDir, "Dockerfile")));
        Assert.True(File.Exists(Path.Combine(imageDir, "compose.yaml")));
    }
}
