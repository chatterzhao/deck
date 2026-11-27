using Deck.Core.Interfaces;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using System.Reflection;
using Xunit;

namespace Deck.Services.Tests;

[CollectionDefinition("StartCommandServiceTests", DisableParallelization = true)]
public class StartCommandServiceTestsCollection
{
}

[Collection("StartCommandServiceTests")]
public class StartCommandServiceSimpleTests : IDisposable
{
    private readonly string _originalDirectory;
    private readonly string _testDirectory;
    private readonly Mock<IConsoleUIService> _consoleUi = new();
    private readonly Mock<IProcessRunner> _processRunner = new();
    private readonly Mock<IUserInteractionPolicy> _interactionPolicy = new();
    private readonly StartCommandServiceSimple _service;

    public StartCommandServiceSimpleTests()
    {
        _originalDirectory = Directory.GetCurrentDirectory();
        _testDirectory = Path.Combine(Path.GetTempPath(), $"deck-start-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_testDirectory);
        Directory.SetCurrentDirectory(_testDirectory);

        CreateLayerDirectory("images", "nodejs-app", "python-app");
        CreateLayerDirectory("custom", "nodejs-custom", "python-custom");
        CreateLayerDirectory("templates", "nodejs-default", "python-default");

        _service = new StartCommandServiceSimple(
            NullLogger<StartCommandServiceSimple>.Instance,
            NullLoggerFactory.Instance,
            _consoleUi.Object,
            Mock.Of<IEnhancedFileOperationsService>(),
            Mock.Of<IConfigurationService>(),
            Mock.Of<IRemoteTemplatesService>(),
            Mock.Of<IFileSystemService>(),
            Mock.Of<IEnvironmentConfigurationService>(),
            Mock.Of<IContainerEngineManagementService>(),
            _processRunner.Object,
            _interactionPolicy.Object);
    }

    [Fact]
    public async Task GetOptionsAsync_WithMatchingPrefix_ShouldFilterAllLayers()
    {
        var options = await _service.GetOptionsAsync("NODEJS");

        options.EnvType.Should().Be("NODEJS");
        options.Images.Select(x => x.Name).Should().Equal("nodejs-app");
        options.Configs.Select(x => x.Name).Should().Equal("nodejs-custom");
        options.Templates.Select(x => x.Name).Should().Equal("nodejs-default");
    }

    [Fact]
    public async Task GetOptionsAsync_WhenPrefixDoesNotMatch_ShouldFallBackToAllOptions()
    {
        var options = await _service.GetOptionsAsync("rust");

        options.EnvType.Should().Be("unknown");
        options.Images.Should().HaveCount(2);
        options.Configs.Should().HaveCount(2);
        options.Templates.Should().HaveCount(2);
        _consoleUi.Verify(x => x.ShowWarning("未找到 'rust-' 开头的配置，改为显示全部选项"), Times.Once);
    }

    [Fact]
    public async Task StartContainerAsync_WhenContainerIsRunning_ShouldReuseWithoutStarting()
    {
        _processRunner.Setup(x => x.RunAsync(
                "podman",
                It.Is<string>(arguments => arguments.StartsWith("inspect ")),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProcessExecutionResult { ExitCode = 0, StandardOutput = "running\n" });

        var result = await InvokeStartContainerAsync("nodejs-app-dev");

        result.Should().BeTrue();
        _processRunner.Verify(x => x.RunAsync(
            "podman",
            It.Is<string>(arguments => arguments.StartsWith("start ")),
            It.IsAny<CancellationToken>()), Times.Never);
        _consoleUi.Verify(x => x.ShowInfo("♻️  容器已在运行，直接复用: nodejs-app-dev"), Times.Once);
    }

    [Fact]
    public async Task StartContainerAsync_WhenContainerIsStopped_ShouldOnlyStartExistingContainer()
    {
        _processRunner.Setup(x => x.RunAsync(
                "podman",
                It.Is<string>(arguments => arguments.StartsWith("inspect ")),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProcessExecutionResult { ExitCode = 0, StandardOutput = "exited\n" });
        _processRunner.Setup(x => x.RunAsync(
                "podman",
                "start nodejs-app-dev",
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProcessExecutionResult { ExitCode = 0 });

        var result = await InvokeStartContainerAsync("nodejs-app-dev");

        result.Should().BeTrue();
        _processRunner.Verify(x => x.RunAsync(
            "podman",
            "start nodejs-app-dev",
            It.IsAny<CancellationToken>()), Times.Once);
        _consoleUi.Verify(x => x.ShowInfo("🔨 容器不存在或状态未知，执行构建并启动"), Times.Never);
    }

    private Task<bool> InvokeStartContainerAsync(string containerName)
    {
        var method = typeof(StartCommandServiceSimple).GetMethod(
            "StartContainerAsync",
            BindingFlags.NonPublic | BindingFlags.Instance);
        method.Should().NotBeNull();
        return (Task<bool>)method!.Invoke(
            _service,
            new object[] { "nodejs-app", containerName, "podman", CancellationToken.None })!;
    }

    public void Dispose()
    {
        Directory.SetCurrentDirectory(_originalDirectory);
        Directory.Delete(_testDirectory, true);
    }

    private void CreateLayerDirectory(string layer, params string[] names)
    {
        foreach (var name in names)
        {
            Directory.CreateDirectory(Path.Combine(_testDirectory, ".deck", layer, name));
        }
    }
}
