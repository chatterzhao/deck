using Deck.Console.Commands;
using Deck.Core.Interfaces;
using Deck.Core.Models;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace Deck.Console.Tests.Commands;

public class TemplatesCommandTests
{
    private readonly Mock<IConsoleDisplay> _consoleDisplay = new();
    private readonly Mock<IInteractiveSelectionService> _interactiveSelection = new();
    private readonly Mock<IDirectoryManagementService> _directoryManagement = new();
    private readonly Mock<IConfigurationService> _configurationService = new();
    private readonly Mock<INetworkService> _networkService = new();
    private readonly Mock<ILoggingService> _loggingService = new();
    private readonly Mock<IRemoteTemplatesService> _remoteTemplatesService = new();
    private readonly TemplatesCommand _command;

    public TemplatesCommandTests()
    {
        _loggingService.Setup(x => x.GetLogger(It.IsAny<string>())).Returns(Mock.Of<ILogger>());
        _remoteTemplatesService.Setup(x => x.SyncTemplatesAsync(true))
            .ReturnsAsync(new SyncResult { Success = true, SyncedTemplateCount = 1 });
        _remoteTemplatesService.Setup(x => x.ClearTemplateCacheAsync()).ReturnsAsync(true);

        _command = new TemplatesCommand(
            _consoleDisplay.Object,
            _interactiveSelection.Object,
            _directoryManagement.Object,
            _configurationService.Object,
            _networkService.Object,
            _loggingService.Object,
            _remoteTemplatesService.Object);
    }

    [Fact]
    public async Task ExecuteSyncAsync_ShouldRunRemoteSync()
    {
        var result = await _command.ExecuteSyncAsync();

        result.Should().BeTrue();
        _remoteTemplatesService.Verify(x => x.SyncTemplatesAsync(true), Times.Once);
    }

    [Fact]
    public async Task ExecuteCleanAsync_WithYes_ShouldClearCache()
    {
        var result = await _command.ExecuteCleanAsync(assumeYes: true);

        result.Should().BeTrue();
        _remoteTemplatesService.Verify(x => x.ClearTemplateCacheAsync(), Times.Once);
        _interactiveSelection.Verify(x => x.ShowConfirmationAsync(
            It.IsAny<string>(), false, It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ExecuteCleanAsync_WhenCancelled_ShouldKeepCache()
    {
        _interactiveSelection.Setup(x => x.ShowConfirmationAsync(
                It.IsAny<string>(), false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var result = await _command.ExecuteCleanAsync();

        result.Should().BeTrue();
        _remoteTemplatesService.Verify(x => x.ClearTemplateCacheAsync(), Times.Never);
    }
}
