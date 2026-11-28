using Deck.Console.Commands;
using Deck.Core.Interfaces;
using Deck.Core.Models;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace Deck.Console.Tests.Commands;

public class RegistryCommandTests
{
    private readonly Mock<IConsoleDisplay> _consoleDisplay = new();
    private readonly Mock<IRegistryMirrorService> _mirrorService = new();
    private readonly Mock<IConfigurationService> _configurationService = new();
    private readonly Mock<IInteractiveSelectionService> _interactiveSelection = new();
    private readonly Mock<IUserInteractionPolicy> _policy = new();
    private readonly Mock<ILoggingService> _loggingService = new();
    private readonly RegistryCommand _command;

    public RegistryCommandTests()
    {
        _loggingService.Setup(x => x.GetLogger(It.IsAny<string>())).Returns(Mock.Of<ILogger>());
        _policy.SetupGet(x => x.CanPrompt).Returns(false);
        _configurationService.Setup(x => x.GetConfigAsync()).ReturnsAsync(new DeckConfig());
        _mirrorService.Setup(x => x.GetCandidates()).Returns(new[]
        {
            new RegistryMirrorCandidate("轩辕镜像", "https://docker.xuanyuan.me")
        });
        _mirrorService.Setup(x => x.TestAsync(It.IsAny<IEnumerable<RegistryMirrorCandidate>?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[]
            {
                new RegistryMirrorTestResult
                {
                    Candidate = new RegistryMirrorCandidate("轩辕镜像", "https://docker.xuanyuan.me"),
                    IsAvailable = true,
                    ResponseTimeMs = 120
                }
            });

        _command = new RegistryCommand(
            _consoleDisplay.Object,
            _mirrorService.Object,
            _configurationService.Object,
            _interactiveSelection.Object,
            _policy.Object,
            _loggingService.Object);
    }

    [Fact]
    public async Task ExecuteConfigureAsync_WithYes_ShouldConfigureKiriAndProject()
    {
        var result = await _command.ExecuteConfigureAsync(null, assumeYes: true, nonInteractive: true);

        result.Should().BeTrue();
        _mirrorService.Verify(x => x.ConfigureKiriAsync(
            It.IsAny<string>(),
            It.Is<IEnumerable<string>>(mirrors => mirrors.SequenceEqual(new[] { "docker.xuanyuan.me" })),
            It.IsAny<CancellationToken>()), Times.Once);
        _configurationService.Verify(x => x.SaveConfigAsync(It.Is<DeckConfig>(config =>
            config.Registry.PreferredMirror == "docker.xuanyuan.me" &&
            config.Registry.Mirrors.SequenceEqual(new[] { "docker.xuanyuan.me" }))), Times.Once);
    }

    [Fact]
    public async Task ExecuteConfigureAsync_WhenRequestedMirrorIsUnavailable_ShouldFailWithoutWriting()
    {
        _mirrorService.Setup(x => x.TestAsync(It.IsAny<IEnumerable<RegistryMirrorCandidate>?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[]
            {
                new RegistryMirrorTestResult
                {
                    Candidate = new RegistryMirrorCandidate("轩辕镜像", "https://docker.xuanyuan.me"),
                    IsAvailable = false,
                    ErrorMessage = "timeout"
                }
            });

        var result = await _command.ExecuteConfigureAsync("docker.xuanyuan.me", assumeYes: true, nonInteractive: true);

        result.Should().BeFalse();
        _mirrorService.Verify(x => x.ConfigureKiriAsync(
            It.IsAny<string>(), It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ExecuteConfigureAsync_WhenNonInteractiveWithoutYes_ShouldNotWriteConfiguration()
    {
        var result = await _command.ExecuteConfigureAsync(null, nonInteractive: true);

        result.Should().BeFalse();
        _mirrorService.Verify(x => x.ConfigureKiriAsync(
            It.IsAny<string>(), It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()), Times.Never);
        _configurationService.Verify(x => x.SaveConfigAsync(It.IsAny<DeckConfig>()), Times.Never);
    }
}
