using Deck.Console.Commands;
using Deck.Core.Interfaces;
using Deck.Core.Models;
using Deck.Services;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace Deck.Console.Tests.Commands;

/// <summary>
/// CleanCommand单元测试 - 验证三层配置清理的交互与删除逻辑
/// </summary>
public class CleanCommandTests
{
    private readonly Mock<IConsoleDisplay> _mockConsoleDisplay;
    private readonly Mock<IInteractiveSelectionService> _mockInteractiveSelection;
    private readonly Mock<ICleaningService> _mockCleaningService;
    private readonly Mock<IDirectoryManagementService> _mockDirectoryManagement;
    private readonly Mock<IResourceCleanupService> _mockResourceCleanup;
    private readonly Mock<ILoggingService> _mockLoggingService;
    private readonly Mock<ILogger> _mockLogger;
    private readonly CleanCommand _command;

    public CleanCommandTests()
    {
        _mockConsoleDisplay = new Mock<IConsoleDisplay>();
        _mockInteractiveSelection = new Mock<IInteractiveSelectionService>();
        _mockCleaningService = new Mock<ICleaningService>();
        _mockDirectoryManagement = new Mock<IDirectoryManagementService>();
        _mockResourceCleanup = new Mock<IResourceCleanupService>();
        _mockLoggingService = new Mock<ILoggingService>();
        _mockLogger = new Mock<ILogger>();

        _mockLoggingService
            .Setup(service => service.GetLogger(It.IsAny<string>()))
            .Returns(_mockLogger.Object);

        _mockCleaningService
            .Setup(service => service.GetCleaningWarningsAsync(
                It.IsAny<CleaningType>(),
                It.IsAny<List<string>>()))
            .ReturnsAsync(new List<CleaningWarning>());

        _command = new CleanCommand(
            _mockConsoleDisplay.Object,
            _mockInteractiveSelection.Object,
            _mockCleaningService.Object,
            _mockDirectoryManagement.Object,
            _mockResourceCleanup.Object,
            _mockLoggingService.Object);
    }

    [Fact]
    public async Task ExecuteAsync_WhenNoResources_ShouldShowCleanMessage()
    {
        // Arrange
        _mockDirectoryManagement
            .Setup(service => service.GetThreeLayerOptionsAsync())
            .ReturnsAsync(new ThreeLayerOptions());

        // Act
        var result = await _command.ExecuteAsync();

        // Assert
        result.Should().BeTrue();
        _mockConsoleDisplay.Verify(display => display.ShowInfo("✨ 暂无资源需要清理"), Times.Once);
        _mockResourceCleanup.Verify(
            service => service.CleanupAsync(It.IsAny<ResourceCleanupRequest>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task ExecuteAsync_WhenInputIsEmpty_ShouldCancelWithoutDeleting()
    {
        // Arrange
        SetupThreeLayerOptions(image: "demo-1-20250101-0000-dev");
        _mockInteractiveSelection
            .Setup(selection => selection.ReadLineAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string?)null);

        // Act
        var result = await _command.ExecuteAsync();

        // Assert
        result.Should().BeTrue();
        _mockConsoleDisplay.Verify(display => display.ShowInfo("已取消清理操作"), Times.Once);
        _mockResourceCleanup.Verify(
            service => service.CleanupAsync(It.IsAny<ResourceCleanupRequest>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task ExecuteAsync_WhenImageConfirmed_ShouldDeleteContainerImageAndConfig()
    {
        // Arrange
        const string imageName = "demo-1-20250101-0000-dev";
        SetupThreeLayerOptions(image: imageName);
        SetupUserInput("1");
        SetupConfirmation(true);
        _mockResourceCleanup
            .Setup(service => service.CleanupAsync(It.IsAny<ResourceCleanupRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ResourceCleanupResult
            {
                IsSuccess = true,
                ResourceName = imageName,
                RemovedContainers = new List<string> { imageName },
                ConfigDirectoryRemoved = true,
                Details = new List<string> { $"✅ 已删除配置目录: .deck/images/{imageName}" }
            });

        // Act
        var result = await _command.ExecuteAsync();

        // Assert
        result.Should().BeTrue();
        _mockResourceCleanup.Verify(
            service => service.CleanupAsync(
                It.Is<ResourceCleanupRequest>(request =>
                    request.ResourceType == UnifiedResourceType.Images &&
                    request.ResourceName == imageName &&
                    request.RemoveContainers &&
                    request.RemoveImages &&
                    request.RemoveConfigDirectory),
                It.IsAny<CancellationToken>()),
            Times.Once);
        _mockConsoleDisplay.Verify(
            display => display.ShowSuccess($"✅ 清理完成: {imageName} (共删除 2 个资源)"),
            Times.Once);
    }

    [Fact]
    public async Task ExecuteAsync_WhenDryRun_ShouldPassDryRunWithoutConfirmation()
    {
        const string imageName = "demo-1-20250101-0000-dev";
        SetupThreeLayerOptions(image: imageName);
        SetupUserInput("1");
        _mockResourceCleanup
            .Setup(service => service.CleanupAsync(It.IsAny<ResourceCleanupRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ResourceCleanupResult { IsSuccess = true, ResourceName = imageName });

        var result = await _command.ExecuteAsync(dryRun: true);

        result.Should().BeTrue();
        _mockInteractiveSelection.Verify(
            selection => selection.ShowConfirmationAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()),
            Times.Never);
        _mockResourceCleanup.Verify(
            service => service.CleanupAsync(
                It.Is<ResourceCleanupRequest>(request => request.DryRun && !request.ConfigOnly),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task ExecuteAsync_WhenConfigOnly_ShouldSkipAssociatedResourceCleanup()
    {
        const string imageName = "demo-1-20250101-0000-dev";
        SetupThreeLayerOptions(image: imageName);
        SetupUserInput("1");
        SetupConfirmation(true);
        _mockResourceCleanup
            .Setup(service => service.CleanupAsync(It.IsAny<ResourceCleanupRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ResourceCleanupResult { IsSuccess = true, ResourceName = imageName });

        var result = await _command.ExecuteAsync(configOnly: true);

        result.Should().BeTrue();
        _mockResourceCleanup.Verify(
            service => service.CleanupAsync(
                It.Is<ResourceCleanupRequest>(request => request.ConfigOnly && !request.DryRun),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task ExecuteAsync_WhenConfirmationDeclined_ShouldNotDelete()
    {
        // Arrange
        SetupThreeLayerOptions(image: "demo-1-20250101-0000-dev");
        SetupUserInput("1");
        SetupConfirmation(false);

        // Act
        var result = await _command.ExecuteAsync();

        // Assert
        result.Should().BeTrue();
        _mockConsoleDisplay.Verify(display => display.ShowInfo("已取消清理操作"), Times.Once);
        _mockResourceCleanup.Verify(
            service => service.CleanupAsync(It.IsAny<ResourceCleanupRequest>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task ExecuteAsync_WhenCustomSelected_ShouldOnlyDeleteConfigDirectory()
    {
        // Arrange
        const string customName = "my-custom-config";
        SetupThreeLayerOptions(custom: customName);
        SetupUserInput("1");
        SetupConfirmation(true);
        _mockResourceCleanup
            .Setup(service => service.CleanupAsync(It.IsAny<ResourceCleanupRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ResourceCleanupResult
            {
                IsSuccess = true,
                ResourceName = customName,
                ConfigDirectoryRemoved = true
            });

        // Act
        var result = await _command.ExecuteAsync();

        // Assert
        result.Should().BeTrue();
        _mockResourceCleanup.Verify(
            service => service.CleanupAsync(
                It.Is<ResourceCleanupRequest>(request =>
                    request.ResourceType == UnifiedResourceType.Custom &&
                    request.ResourceName == customName &&
                    !request.RemoveContainers &&
                    !request.RemoveImages),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task ExecuteAsync_WhenTemplateSelected_ShouldShowGuidanceAndNotDelete()
    {
        // Arrange
        SetupThreeLayerOptions(template: "dotnet-deck");
        SetupUserInput("1");

        // Act
        var result = await _command.ExecuteAsync();

        // Assert
        result.Should().BeTrue();
        _mockConsoleDisplay.Verify(
            display => display.ShowInfo("💡 建议使用: deck templates update"),
            Times.Once);
        _mockResourceCleanup.Verify(
            service => service.CleanupAsync(It.IsAny<ResourceCleanupRequest>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task ExecuteAsync_WhenInvalidIndex_ShouldShowErrorAndNotDelete()
    {
        // Arrange
        SetupThreeLayerOptions(image: "demo-1-20250101-0000-dev");
        SetupUserInput("99");

        // Act
        var result = await _command.ExecuteAsync();

        // Assert
        result.Should().BeFalse();
        _mockConsoleDisplay.Verify(display => display.ShowError("❌ 无效的序号: 99"), Times.Once);
        _mockResourceCleanup.Verify(
            service => service.CleanupAsync(It.IsAny<ResourceCleanupRequest>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    #region Helper Methods

    private void SetupThreeLayerOptions(string? image = null, string? custom = null, string? template = null)
    {
        var options = new ThreeLayerOptions();

        if (image != null)
        {
            options.Images.Add(new ConfigurationOption { Name = image, Type = ConfigurationType.Images });
        }

        if (custom != null)
        {
            options.Custom.Add(new ConfigurationOption { Name = custom, Type = ConfigurationType.Custom });
        }

        if (template != null)
        {
            options.Templates.Add(new ConfigurationOption { Name = template, Type = ConfigurationType.Templates });
        }

        _mockDirectoryManagement
            .Setup(service => service.GetThreeLayerOptionsAsync())
            .ReturnsAsync(options);
    }

    private void SetupUserInput(string input)
    {
        _mockInteractiveSelection
            .Setup(selection => selection.ReadLineAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(input);
    }

    private void SetupConfirmation(bool confirmed)
    {
        _mockInteractiveSelection
            .Setup(selection => selection.ShowConfirmationAsync(
                It.IsAny<string>(),
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(confirmed);
    }

    #endregion
}
