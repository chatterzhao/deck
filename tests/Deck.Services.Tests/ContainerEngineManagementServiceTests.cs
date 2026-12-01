using Deck.Core.Interfaces;
using Deck.Services;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace Deck.Services.Tests;

public class ContainerEngineManagementServiceTests
{
    private readonly Mock<IConsoleUIService> _consoleUi = new();
    private readonly Mock<IUserInteractionPolicy> _policy = new();
    private readonly ContainerEngineManagementService _service;

    public ContainerEngineManagementServiceTests()
    {
        _service = new ContainerEngineManagementService(
            Mock.Of<ILogger<ContainerEngineManagementService>>(),
            Mock.Of<ILoggerFactory>(),
            _consoleUi.Object,
            _policy.Object,
            Mock.Of<IInteractiveSelectionService>(),
            Mock.Of<IPodmanRootfsService>(),
            Mock.Of<IHttpDownloader>());
    }

    [Fact]
    public async Task ConfirmAsync_WhenAssumeYes_ShouldNotPromptEvenIfNonInteractive()
    {
        _policy.SetupGet(policy => policy.AssumeYes).Returns(true);
        _policy.SetupGet(policy => policy.CanPrompt).Returns(false);

        var result = await InvokeConfirmAsync("Install?");

        result.Should().BeTrue();
        _consoleUi.Verify(ui => ui.ShowConfirmation(It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task ConfirmAsync_WhenNonInteractiveWithoutAssumeYes_ShouldReturnFalseWithoutPrompting()
    {
        _policy.SetupGet(policy => policy.AssumeYes).Returns(false);
        _policy.SetupGet(policy => policy.CanPrompt).Returns(false);

        var result = await InvokeConfirmAsync("Install?");

        result.Should().BeFalse();
        _consoleUi.Verify(ui => ui.ShowConfirmation(It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task ConfirmAsync_WhenInteractive_ShouldHonorConsoleDefault()
    {
        _policy.SetupGet(policy => policy.AssumeYes).Returns(false);
        _policy.SetupGet(policy => policy.CanPrompt).Returns(true);
        _consoleUi.Setup(ui => ui.ShowConfirmation("Install?")).Returns(false);

        var result = await InvokeConfirmAsync("Install?");

        result.Should().BeFalse();
        _consoleUi.Verify(ui => ui.ShowConfirmation("Install?"), Times.Once);
    }

    private Task<bool> InvokeConfirmAsync(string message)
    {
        var method = typeof(ContainerEngineManagementService).GetMethod(
            "ConfirmAsync",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        method.Should().NotBeNull();
        return (Task<bool>)method!.Invoke(_service, new object[] { message })!;
    }
}
