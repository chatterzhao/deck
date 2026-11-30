using Deck.Core.Interfaces;
using Deck.Core.Models;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Deck.Services.Tests;

/// <summary>
/// ResourceCleanupService单元测试 - 验证三层统一清理的删除逻辑
/// </summary>
public class ResourceCleanupServiceTests
{
    private const string ResourceName = "demo-1-20250101-0000-dev";
    private static readonly string ImagesResourcePath = Path.Combine(".deck", "images", ResourceName);
    private static readonly string CustomResourcePath = Path.Combine(".deck", "custom", "my-config");

    private readonly Mock<IFileSystemService> _fileSystemMock;
    private readonly Mock<IProcessRunner> _processRunnerMock;
    private readonly Mock<IContainerEngineFactory> _engineFactoryMock = new();
    private readonly ResourceCleanupService _service;

    public ResourceCleanupServiceTests()
    {
        _fileSystemMock = new Mock<IFileSystemService>();
        _processRunnerMock = new Mock<IProcessRunner>();
        var podmanEngine = new Mock<IContainerEngine>();
        podmanEngine.SetupGet(engine => engine.Type).Returns(ContainerEngineType.Podman);
        _engineFactoryMock.Setup(x => x.GetPreferredEngineAsync()).ReturnsAsync(podmanEngine.Object);

        _service = new ResourceCleanupService(
            NullLogger<ResourceCleanupService>.Instance,
            _fileSystemMock.Object,
            _processRunnerMock.Object,
            _engineFactoryMock.Object);
    }

    #region FindRelatedContainersAsync

    [Fact]
    public async Task FindRelatedContainersAsync_ShouldReturnOnlyRelatedContainers()
    {
        // Arrange
        SetupProcessOutput("ps -a --format", $"{ResourceName}\nother-app\n{ResourceName}-test\ndeck_{ResourceName}");

        // Act
        var containers = await _service.FindRelatedContainersAsync(ResourceName);

        // Assert
        containers.Should().BeEquivalentTo(new[] { ResourceName, $"{ResourceName}-test", $"deck_{ResourceName}" });
    }

    [Fact]
    public async Task FindRelatedContainersAsync_WhenEngineUnavailable_ShouldReturnEmpty()
    {
        // Arrange
        _processRunnerMock
            .Setup(runner => runner.RunAsync("podman", It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProcessExecutionResult { ExitCode = -1, StandardError = "podman not found" });

        // Act
        var containers = await _service.FindRelatedContainersAsync(ResourceName);

        // Assert
        containers.Should().BeEmpty();
    }

    #endregion

    #region FindRelatedImagesAsync

    [Fact]
    public async Task FindRelatedImagesAsync_ShouldMatchRepositoryNameAndIgnoreUnrelated()
    {
        // Arrange
        SetupProcessOutput(
            "images --format",
            $"localhost/{ResourceName}:latest\nlocalhost/other-app:latest\n{ResourceName}:v2\n<none>:<none>");

        // Act
        var images = await _service.FindRelatedImagesAsync(ResourceName);

        // Assert
        images.Should().BeEquivalentTo(new[] { $"localhost/{ResourceName}:latest", $"{ResourceName}:v2" });
    }

    #endregion

    #region CleanupAsync

    [Fact]
    public async Task CleanupAsync_ShouldRemoveContainerImageAndConfigDirectory()
    {
        // Arrange
        SetupConfigDirectoryExists();

        var removedCommands = new List<string>();
        _processRunnerMock
            .Setup(runner => runner.RunAsync("podman", It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<string, string, CancellationToken>((_, arguments, _) => removedCommands.Add(arguments))
            .ReturnsAsync((string _, string arguments, CancellationToken _) => new ProcessExecutionResult
            {
                ExitCode = 0,
                StandardOutput = arguments.StartsWith("ps -a")
                    ? ResourceName
                    : arguments.StartsWith("images")
                        ? $"localhost/{ResourceName}:latest"
                        : string.Empty
            });

        // Act
        var result = await _service.CleanupAsync(new ResourceCleanupRequest
        {
            ResourceType = UnifiedResourceType.Images,
            ResourceName = ResourceName
        });

        // Assert
        result.IsSuccess.Should().BeTrue();
        result.RemovedContainers.Should().Contain(ResourceName);
        result.RemovedImages.Should().Contain($"localhost/{ResourceName}:latest");
        result.ConfigDirectoryRemoved.Should().BeTrue();

        removedCommands.Should().Contain($"rm -f {ResourceName}");
        removedCommands.Should().Contain($"rmi -f localhost/{ResourceName}:latest");
        _fileSystemMock.Verify(fileSystem => fileSystem.SafeDeleteDirectoryAsync(ImagesResourcePath, true), Times.Once);
    }

    [Fact]
    public async Task CleanupAsync_WhenEngineUnavailable_ShouldFailAndPreserveConfigDirectory()
    {
        // Arrange
        _processRunnerMock
            .Setup(runner => runner.RunAsync("podman", It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProcessExecutionResult { ExitCode = -1, StandardError = "podman not found" });
        SetupConfigDirectoryExists();

        // Act
        var result = await _service.CleanupAsync(new ResourceCleanupRequest
        {
            ResourceType = UnifiedResourceType.Images,
            ResourceName = ResourceName
        });

        // Assert
        result.IsSuccess.Should().BeFalse();
        result.Errors.Should().Contain(error => error.Contains("查询关联容器失败"));
        result.RemovedContainers.Should().BeEmpty();
        result.RemovedImages.Should().BeEmpty();
        result.ConfigDirectoryRemoved.Should().BeFalse();
        result.Details.Should().Contain(detail => detail.Contains("已保留配置目录"));
        _fileSystemMock.Verify(fileSystem => fileSystem.SafeDeleteDirectoryAsync(ImagesResourcePath, true), Times.Never);
    }

    [Fact]
    public async Task CleanupAsync_WhenImageQueryFails_ShouldPreserveConfigDirectory()
    {
        SetupConfigDirectoryExists();
        _processRunnerMock
            .Setup(runner => runner.RunAsync("podman", It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string _, string arguments, CancellationToken _) => arguments.StartsWith("images")
                ? new ProcessExecutionResult { ExitCode = 1, StandardError = "image inventory unavailable" }
                : new ProcessExecutionResult { ExitCode = 0, StandardOutput = ResourceName });

        var result = await _service.CleanupAsync(new ResourceCleanupRequest
        {
            ResourceType = UnifiedResourceType.Images,
            ResourceName = ResourceName
        });

        result.IsSuccess.Should().BeFalse();
        result.Errors.Should().Contain(error => error.Contains("查询关联镜像失败"));
        result.ConfigDirectoryRemoved.Should().BeFalse();
        _processRunnerMock.Verify(
            runner => runner.RunAsync("podman", It.Is<string>(arguments => arguments.StartsWith("rm ")), It.IsAny<CancellationToken>()),
            Times.Never);
        _fileSystemMock.Verify(fileSystem => fileSystem.SafeDeleteDirectoryAsync(It.IsAny<string>(), It.IsAny<bool>()), Times.Never);
    }

    [Fact]
    public async Task CleanupAsync_WhenConfigOnlyRequested_ShouldNotQueryEngine()
    {
        SetupConfigDirectoryExists();

        var result = await _service.CleanupAsync(new ResourceCleanupRequest
        {
            ResourceType = UnifiedResourceType.Images,
            ResourceName = ResourceName,
            ConfigOnly = true
        });

        result.IsSuccess.Should().BeTrue();
        result.ConfigDirectoryRemoved.Should().BeTrue();
        _processRunnerMock.Verify(
            runner => runner.RunAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
        _fileSystemMock.Verify(fileSystem => fileSystem.SafeDeleteDirectoryAsync(ImagesResourcePath, true), Times.Once);
    }

    [Fact]
    public async Task CleanupAsync_WhenInventoryIsEmpty_ShouldDeleteConfigDirectory()
    {
        SetupConfigDirectoryExists();
        _processRunnerMock
            .Setup(runner => runner.RunAsync("podman", It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProcessExecutionResult { ExitCode = 0 });

        var result = await _service.CleanupAsync(new ResourceCleanupRequest
        {
            ResourceType = UnifiedResourceType.Images,
            ResourceName = ResourceName
        });

        result.IsSuccess.Should().BeTrue();
        result.ConfigDirectoryRemoved.Should().BeTrue();
    }

    [Fact]
    public async Task CleanupAsync_WhenProductionContainerExists_ShouldAbortBeforeAnyDeletion()
    {
        SetupConfigDirectoryExists();
        var productionContainer = $"{ResourceName}-prod";
        var commands = new List<string>();
        _processRunnerMock
            .Setup(runner => runner.RunAsync("podman", It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<string, string, CancellationToken>((_, arguments, _) => commands.Add(arguments))
            .ReturnsAsync((string _, string arguments, CancellationToken _) => new ProcessExecutionResult
            {
                ExitCode = 0,
                StandardOutput = arguments.StartsWith("ps -a")
                    ? $"{ResourceName}\n{productionContainer}"
                    : arguments.StartsWith("images")
                        ? $"localhost/{ResourceName}:latest"
                        : string.Empty
            });

        var result = await _service.CleanupAsync(new ResourceCleanupRequest
        {
            ResourceType = UnifiedResourceType.Images,
            ResourceName = ResourceName
        });

        result.IsSuccess.Should().BeFalse();
        result.Errors.Should().Contain(error => error.Contains("生产容器") && error.Contains(productionContainer));
        result.RemovedContainers.Should().BeEmpty();
        result.RemovedImages.Should().BeEmpty();
        result.ConfigDirectoryRemoved.Should().BeFalse();
        commands.Should().NotContain(arguments => arguments.StartsWith("stop ") || arguments.StartsWith("rm ") || arguments.StartsWith("rmi "));
        _fileSystemMock.Verify(fileSystem => fileSystem.SafeDeleteDirectoryAsync(It.IsAny<string>(), It.IsAny<bool>()), Times.Never);
    }

    [Fact]
    public async Task CleanupAsync_WhenOnlyRemovingImageAndProductionContainerExists_ShouldStillAbort()
    {
        SetupConfigDirectoryExists();
        _processRunnerMock
            .Setup(runner => runner.RunAsync("podman", It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string _, string arguments, CancellationToken _) => new ProcessExecutionResult
            {
                ExitCode = 0,
                StandardOutput = arguments.StartsWith("ps -a")
                    ? $"{ResourceName}-production"
                    : arguments.StartsWith("images")
                        ? $"localhost/{ResourceName}:latest"
                        : string.Empty
            });

        var result = await _service.CleanupAsync(new ResourceCleanupRequest
        {
            ResourceType = UnifiedResourceType.Images,
            ResourceName = ResourceName,
            RemoveContainers = false,
            RemoveImages = true,
            RemoveConfigDirectory = false
        });

        result.IsSuccess.Should().BeFalse();
        _processRunnerMock.Verify(
            runner => runner.RunAsync("podman", It.Is<string>(arguments => arguments.StartsWith("rmi ")), It.IsAny<CancellationToken>()),
            Times.Never);
        _fileSystemMock.Verify(fileSystem => fileSystem.SafeDeleteDirectoryAsync(It.IsAny<string>(), It.IsAny<bool>()), Times.Never);
    }

    [Fact]
    public async Task CleanupAsync_WithDryRun_ShouldNotDeleteAnything()
    {
        // Arrange
        SetupProcessOutput("ps -a --format", ResourceName);
        SetupProcessOutput("images --format", $"localhost/{ResourceName}:latest");
        SetupConfigDirectoryExists();

        // Act
        var result = await _service.CleanupAsync(new ResourceCleanupRequest
        {
            ResourceType = UnifiedResourceType.Images,
            ResourceName = ResourceName,
            DryRun = true
        });

        // Assert
        result.IsSuccess.Should().BeTrue();
        result.DryRun.Should().BeTrue();
        result.RemovedContainers.Should().Contain(ResourceName);
        result.RemovedImages.Should().Contain($"localhost/{ResourceName}:latest");
        result.ConfigDirectoryRemoved.Should().BeTrue();

        _fileSystemMock.Verify(
            fileSystem => fileSystem.SafeDeleteDirectoryAsync(It.IsAny<string>(), It.IsAny<bool>()),
            Times.Never);
        _processRunnerMock.Verify(
            runner => runner.RunAsync("podman", It.Is<string>(arguments => arguments.StartsWith("rm ")), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task CleanupAsync_WithEmptyResourceName_ShouldReturnError()
    {
        // Act
        var result = await _service.CleanupAsync(new ResourceCleanupRequest
        {
            ResourceType = UnifiedResourceType.Images,
            ResourceName = "  "
        });

        // Assert
        result.IsSuccess.Should().BeFalse();
        result.Errors.Should().NotBeEmpty();
        _processRunnerMock.Verify(
            runner => runner.RunAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task CleanupAsync_ForCustomResource_ShouldOnlyDeleteConfigDirectory()
    {
        // Arrange
        _fileSystemMock.Setup(fileSystem => fileSystem.DirectoryExists(CustomResourcePath)).Returns(true);
        _fileSystemMock
            .Setup(fileSystem => fileSystem.SafeDeleteDirectoryAsync(CustomResourcePath, true))
            .ReturnsAsync(true);

        // Act
        var result = await _service.CleanupAsync(new ResourceCleanupRequest
        {
            ResourceType = UnifiedResourceType.Custom,
            ResourceName = "my-config",
            RemoveContainers = false,
            RemoveImages = false
        });

        // Assert
        result.IsSuccess.Should().BeTrue();
        result.ConfigDirectoryRemoved.Should().BeTrue();
        _processRunnerMock.Verify(
            runner => runner.RunAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task CleanupAsync_WhenConfigDirectoryMissing_ShouldNotReportRemoval()
    {
        // Arrange
        _processRunnerMock
            .Setup(runner => runner.RunAsync("podman", It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProcessExecutionResult { ExitCode = 0 });

        // Act
        var result = await _service.CleanupAsync(new ResourceCleanupRequest
        {
            ResourceType = UnifiedResourceType.Images,
            ResourceName = ResourceName
        });

        // Assert
        result.IsSuccess.Should().BeTrue();
        result.ConfigDirectoryRemoved.Should().BeFalse();
        result.Details.Should().Contain(detail => detail.Contains("配置目录不存在"));
    }

    #endregion

    #region Helper Methods

    private void SetupProcessOutput(string argumentPrefix, string output)
    {
        _processRunnerMock
            .Setup(runner => runner.RunAsync(
                "podman",
                It.Is<string>(arguments => arguments.StartsWith(argumentPrefix)),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProcessExecutionResult { ExitCode = 0, StandardOutput = output });
    }

    private void SetupConfigDirectoryExists()
    {
        _fileSystemMock.Setup(fileSystem => fileSystem.DirectoryExists(ImagesResourcePath)).Returns(true);
        _fileSystemMock
            .Setup(fileSystem => fileSystem.SafeDeleteDirectoryAsync(ImagesResourcePath, true))
            .ReturnsAsync(true);
    }

    #endregion
}
