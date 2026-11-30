using System.Text.Json;
using Deck.Console.Commands;
using Deck.Core.Interfaces;
using Deck.Core.Models;
using Deck.Services;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace Deck.Console.Tests.Commands;

public class RmCommandTests
{
    private const string ProjectName = "demo-snapshot";
    private const string ContainerName = "demo-snapshot-dev";
    private const string ImageName = "demo-snapshot:latest";

    private readonly Mock<IConsoleDisplay> _consoleDisplay = new();
    private readonly Mock<IDirectoryManagementService> _directoryManagement = new();
    private readonly Mock<IInteractiveSelectionService> _interactiveSelection = new();
    private readonly Mock<ILoggingService> _loggingService = new();
    private readonly Mock<IContainerEngineFactory> _engineFactory = new();
    private readonly Mock<IProcessRunner> _processRunner = new();
    private readonly RmCommand _command;

    public RmCommandTests()
    {
        _loggingService.Setup(service => service.GetLogger(It.IsAny<string>())).Returns(Mock.Of<ILogger>());
        var engine = new Mock<IContainerEngine>();
        engine.SetupGet(item => item.Type).Returns(ContainerEngineType.Podman);
        _engineFactory.Setup(factory => factory.GetPreferredEngineAsync()).ReturnsAsync(engine.Object);
        _directoryManagement
            .Setup(service => service.GetImagesAsync())
            .ReturnsAsync(new List<ConfigurationOption>
            {
                new()
                {
                    Name = ProjectName,
                    Type = ConfigurationType.Images,
                    Metadata = new ImageMetadata { ContainerName = ContainerName }
                }
            });

        _command = new RmCommand(
            _consoleDisplay.Object,
            _directoryManagement.Object,
            _interactiveSelection.Object,
            _loggingService.Object,
            _engineFactory.Object,
            _processRunner.Object);
    }

    [Fact]
    public async Task ExecuteAsync_WithNamedContainerAndNoForce_ShouldRequireConfirmation()
    {
        SetupContainerInventory();
        _interactiveSelection
            .Setup(service => service.ShowConfirmationAsync(It.IsAny<string>(), false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var result = await _command.ExecuteAsync(ContainerName);

        result.Should().BeTrue();
        _interactiveSelection.Verify(
            service => service.ShowConfirmationAsync(It.IsAny<string>(), false, It.IsAny<CancellationToken>()),
            Times.Once);
        _processRunner.Verify(
            runner => runner.RunAsync("podman", It.Is<string>(arguments => arguments.StartsWith("rm ")), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task ExecuteAsync_WithForce_ShouldNotPromptOrRemoveImageByDefault()
    {
        SetupContainerInventory();

        var result = await _command.ExecuteAsync(ContainerName, force: true);

        result.Should().BeTrue();
        _interactiveSelection.Verify(
            service => service.ShowConfirmationAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()),
            Times.Never);
        _processRunner.Verify(
            runner => runner.RunAsync("podman", $"rm -f {ContainerName}", It.IsAny<CancellationToken>()),
            Times.Once);
        _processRunner.Verify(
            runner => runner.RunAsync("podman", It.Is<string>(arguments => arguments.StartsWith("rmi ")), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task ExecuteAsync_WithRemoveImage_ShouldDeleteAssociatedImageAfterContainer()
    {
        SetupContainerInventory();

        var result = await _command.ExecuteAsync(ContainerName, force: true, removeImage: true);

        result.Should().BeTrue();
        _processRunner.Verify(
            runner => runner.RunAsync("podman", $"rmi {ImageName}", It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task ExecuteAsync_WithAll_ShouldNotDeleteUnrelatedEngineContainers()
    {
        SetupContainerInventory("unrelated-app");

        var result = await _command.ExecuteAsync(all: true, force: true);

        result.Should().BeTrue();
        _processRunner.Verify(
            runner => runner.RunAsync("podman", $"rm -f {ContainerName}", It.IsAny<CancellationToken>()),
            Times.Once);
        _processRunner.Verify(
            runner => runner.RunAsync("podman", "rm -f unrelated-app", It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task ExecuteAsync_WhenInventoryQueryFails_ShouldFailWithoutDeleting()
    {
        _processRunner
            .Setup(runner => runner.RunAsync("podman", It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProcessExecutionResult { ExitCode = 1, StandardError = "engine unavailable" });

        var result = await _command.ExecuteAsync(all: true, force: true);

        result.Should().BeFalse();
        _processRunner.Verify(
            runner => runner.RunAsync("podman", It.Is<string>(arguments => arguments.StartsWith("rm ")), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task ExecuteAsync_WithUnrelatedNamedContainer_ShouldRefuseDeletion()
    {
        SetupContainerInventory("unrelated-app");

        var result = await _command.ExecuteAsync("unrelated-app", force: true);

        result.Should().BeFalse();
        _processRunner.Verify(
            runner => runner.RunAsync("podman", "rm -f unrelated-app", It.IsAny<CancellationToken>()),
            Times.Never);
    }

#pragma warning disable IL2026, IL3050
    private void SetupContainerInventory(params string[] unrelatedContainers)
    {
        var records = unrelatedContainers
            .Append(ContainerName)
            .Select(name => JsonSerializer.Serialize(new
            {
                Names = new[] { name },
                Image = name == ContainerName ? ImageName : "other:latest",
                Status = "Exited",
                CreatedAt = "2025-01-01T00:00:00Z",
                Labels = new Dictionary<string, string>
                {
                    ["com.docker.compose.project"] = name == ContainerName ? ProjectName : "other-project"
                }
            }));

        _processRunner
            .Setup(runner => runner.RunAsync(
                "podman",
                It.Is<string>(arguments => arguments.StartsWith("ps -a")),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProcessExecutionResult
            {
                ExitCode = 0,
                StandardOutput = string.Join('\n', records)
            });
        _processRunner
            .Setup(runner => runner.RunAsync(
                "podman",
                It.Is<string>(arguments => !arguments.StartsWith("ps -a")),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProcessExecutionResult { ExitCode = 0 });
    }
}
