using Deck.Core.Interfaces;
using Deck.Core.Models;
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
            _interactionPolicy.Object,
            Mock.Of<IDirectoryManagementService>());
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

    [Fact]
    public void GenerateUniqueImageName_ShouldIncludeSecondsAndAvoidExistingSnapshots()
    {
        var method = typeof(StartCommandServiceSimple).GetMethod(
            "GenerateUniqueImageName",
            BindingFlags.NonPublic | BindingFlags.Instance);
        method.Should().NotBeNull();

        var firstName = (string)method!.Invoke(_service, new object[] { "nodejs-custom", EnvironmentType.Development })!;
        firstName.Should().MatchRegex(@"^nodejs-custom-\d{8}-\d{6}-dev(?:-\d+)?$");

        Directory.CreateDirectory(Path.Combine(_testDirectory, ".deck", "images", firstName));
        var secondName = (string)method.Invoke(_service, new object[] { "nodejs-custom", EnvironmentType.Development })!;

        secondName.Should().NotBe(firstName);
        Directory.Exists(Path.Combine(_testDirectory, ".deck", "images", secondName)).Should().BeFalse();
    }

    [Fact]
    public async Task CopyDirectoryAsync_WhenTargetExists_ShouldRefuseOverwrite()
    {
        var sourcePath = Path.Combine(_testDirectory, "source");
        var targetPath = Path.Combine(_testDirectory, "target");
        Directory.CreateDirectory(sourcePath);
        Directory.CreateDirectory(targetPath);
        await File.WriteAllTextAsync(Path.Combine(sourcePath, "state.txt"), "new");
        await File.WriteAllTextAsync(Path.Combine(targetPath, "state.txt"), "original");

        var method = typeof(StartCommandServiceSimple).GetMethod(
            "CopyDirectoryAsync",
            BindingFlags.NonPublic | BindingFlags.Instance);
        method.Should().NotBeNull();

        var copyTask = (Task)method!.Invoke(_service, new object[] { sourcePath, targetPath })!;
        Func<Task> act = () => copyTask;
        await act.Should().ThrowAsync<InvalidOperationException>();
        (await File.ReadAllTextAsync(Path.Combine(targetPath, "state.txt"))).Should().Be("original");
    }

    [Fact]
    public void RegistryPrefix_ShouldPreserveNonDockerHubRegistries()
    {
        InvokePrivateStatic<bool>("IsDockerHubRegistry", "mcr.microsoft.com").Should().BeFalse();
        InvokePrivateStatic<bool>("IsDockerHubRegistry", "registry.example:5000").Should().BeFalse();
        InvokePrivateStatic<bool>("IsDockerHubRegistry", "docker.io").Should().BeTrue();
        InvokePrivateStatic<bool>("IsDockerHubRegistry", "docker.m.daocloud.io").Should().BeTrue();
        InvokePrivateStatic<string>("NormalizeRegistryPrefix", "https://docker.m.daocloud.io/v2/")
            .Should().Be("docker.m.daocloud.io");
    }

    [Fact]
    public async Task ReadRegistryFromEnvFile_ShouldReadConfiguredValue()
    {
        var envPath = Path.Combine(_testDirectory, ".env");
        await File.WriteAllTextAsync(envPath, "PROJECT_NAME=demo\nDOCKER_REGISTRY=mcr.microsoft.com\n");

        InvokePrivateStatic<string>("ReadRegistryFromEnvFile", envPath).Should().Be("mcr.microsoft.com");
    }

    private static T InvokePrivateStatic<T>(string methodName, params object[] arguments)
    {
        var method = typeof(StartCommandServiceSimple).GetMethod(
            methodName,
            BindingFlags.NonPublic | BindingFlags.Static);
        method.Should().NotBeNull();
        return (T)method!.Invoke(null, arguments)!;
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
