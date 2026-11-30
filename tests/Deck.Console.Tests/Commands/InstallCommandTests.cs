using Deck.Console.Commands;
using Deck.Core.Interfaces;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace Deck.Console.Tests.Commands;

public class InstallCommandTests
{
    private readonly Mock<IConsoleDisplay> _consoleDisplay = new();
    private readonly Mock<IContainerEngineManagementService> _engineManagement = new();
    private readonly Mock<IUserInteractionPolicy> _policy = new();
    private readonly Mock<ILoggingService> _loggingService = new();
    private readonly InstallCommand _command;

    public InstallCommandTests()
    {
        _loggingService.Setup(x => x.GetLogger(It.IsAny<string>())).Returns(Mock.Of<ILogger>());
        _policy.SetupGet(x => x.CanPrompt).Returns(true);
        _command = new InstallCommand(
            _consoleDisplay.Object,
            _engineManagement.Object,
            _policy.Object,
            _loggingService.Object);
    }

    [Fact]
    public async Task ExecuteAsync_WithKiriAndYes_ShouldInstallWithoutPrompt()
    {
        _engineManagement.Setup(x => x.InstallEngineAsync("kiri")).ReturnsAsync(true);

        var result = await _command.ExecuteAsync("kiri", assumeYes: true, nonInteractive: true);

        result.Should().BeTrue();
        _policy.VerifySet(x => x.AssumeYes = true, Times.Once);
        _policy.VerifySet(x => x.NonInteractive = true, Times.Once);
        _engineManagement.Verify(x => x.InstallEngineAsync("kiri"), Times.Once);
    }

    [Fact]
    public async Task ExecuteAsync_WhenInstalledEngineIsNotReady_ShouldReturnFalse()
    {
        _engineManagement.Setup(x => x.InstallEngineAsync("kiri")).ReturnsAsync(false);

        var result = await _command.ExecuteAsync("kiri", assumeYes: true, nonInteractive: true);

        result.Should().BeFalse();
        _engineManagement.Verify(x => x.InstallEngineAsync("kiri"), Times.Once);
    }

    [Fact]
    public async Task ExecuteAsync_WhenNonInteractiveWithoutYes_ShouldFailBeforeInstall()
    {
        _policy.SetupGet(x => x.CanPrompt).Returns(false);

        var result = await _command.ExecuteAsync("kiri", nonInteractive: true);

        result.Should().BeFalse();
        _engineManagement.Verify(x => x.InstallEngineAsync(It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task ExecuteAsync_WithAuto_ShouldUseEngineSelectionFlow()
    {
        _engineManagement.Setup(x => x.InstallContainerEngineAsync()).ReturnsAsync(true);

        var result = await _command.ExecuteAsync("auto");

        result.Should().BeTrue();
        _engineManagement.Verify(x => x.InstallContainerEngineAsync(), Times.Once);
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("")]
    public async Task ExecuteAsync_WithUnsupportedComponent_ShouldFail(string component)
    {
        var result = await _command.ExecuteAsync(component);

        result.Should().BeFalse();
        _engineManagement.Verify(x => x.InstallEngineAsync(It.IsAny<string>()), Times.Never);
    }
}
