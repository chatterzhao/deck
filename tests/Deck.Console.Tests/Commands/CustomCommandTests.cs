using Deck.Console.Commands;
using Deck.Core.Interfaces;
using Deck.Core.Models;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace Deck.Console.Tests.Commands;

public class CustomCommandTests
{
    private static readonly string CustomConfigPath = Path.Combine("/project", ".deck", "custom", "my-node");
    private static readonly string CustomComposePath = Path.Combine(CustomConfigPath, "compose.yaml");

    private readonly Mock<IConsoleDisplay> _consoleDisplay = new();
    private readonly Mock<IInteractiveSelectionService> _interactiveSelection = new();
    private readonly Mock<IDirectoryManagementService> _directoryManagement = new();
    private readonly Mock<IFileSystemService> _fileSystem = new();
    private readonly Mock<ILoggingService> _loggingService = new();
    private readonly Mock<ILogger> _logger = new();
    private readonly CustomCommand _command;

    public CustomCommandTests()
    {
        _loggingService.Setup(x => x.GetLogger(It.IsAny<string>())).Returns(_logger.Object);
        _directoryManagement.Setup(x => x.GetCustomConfigPath(It.IsAny<string>()))
            .Returns<string>(name => Path.Combine("/project", ".deck", "custom", name));
        _directoryManagement.Setup(x => x.GenerateUniqueCustomName(It.IsAny<string>()))
            .Returns<string>(name => name + "-custom");

        _command = new CustomCommand(
            _consoleDisplay.Object,
            _interactiveSelection.Object,
            _directoryManagement.Object,
            _fileSystem.Object,
            _loggingService.Object);
    }

    [Fact]
    public async Task ExecuteCreateAsync_WithMatchingTemplate_ShouldCreateCustomConfiguration()
    {
        var template = CreateTemplate("nodejs-default");
        SetupTemplates(template);
        _directoryManagement.Setup(x => x.CreateCustomFromTemplateAsync("nodejs-default", "my-node", "nodejs"))
            .ReturnsAsync(true);

        var result = await _command.ExecuteCreateAsync("my-node", "nodejs");

        result.Should().BeTrue();
        _directoryManagement.Verify(x => x.CreateCustomFromTemplateAsync("nodejs-default", "my-node", "nodejs"), Times.Once);
        _consoleDisplay.Verify(x => x.ShowSuccess("✅ 已创建自定义配置: my-node"), Times.Once);
    }

    [Fact]
    public async Task ExecuteCreateAsync_WithMultipleTemplates_ShouldSelectAndPromptForName()
    {
        var first = CreateTemplate("nodejs-default");
        var second = CreateTemplate("nodejs-minimal");
        SetupTemplates(first, second);
        _interactiveSelection.Setup(x => x.ShowSingleSelectionAsync(
                It.IsAny<InteractiveSelector<ConfigurationOption>>(),
                null,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SelectionResult<ConfigurationOption> { SelectedItem = second });
        _interactiveSelection.Setup(x => x.ShowInputAsync(
                It.IsAny<string>(),
                It.IsAny<string?>(),
                It.IsAny<Func<string, bool>?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync("my-node");
        _directoryManagement.Setup(x => x.CreateCustomFromTemplateAsync("nodejs-minimal", "my-node", "nodejs"))
            .ReturnsAsync(true);

        var result = await _command.ExecuteCreateAsync(null, "nodejs");

        result.Should().BeTrue();
        _directoryManagement.Verify(x => x.CreateCustomFromTemplateAsync("nodejs-minimal", "my-node", "nodejs"), Times.Once);
    }

    [Fact]
    public async Task ExecuteCreateAsync_WhenTemplateDoesNotExist_ShouldReturnFalse()
    {
        SetupTemplates(CreateTemplate("python-default"));

        var result = await _command.ExecuteCreateAsync("my-node", "nodejs");

        result.Should().BeFalse();
        _directoryManagement.Verify(x => x.CreateCustomFromTemplateAsync(
            It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task ExecuteCreateAsync_WhenConfigurationExists_ShouldNotOverwrite()
    {
        SetupTemplates(CreateTemplate("nodejs-default"));
        _fileSystem.Setup(x => x.DirectoryExists(CustomConfigPath)).Returns(true);

        var result = await _command.ExecuteCreateAsync("my-node", "nodejs");

        result.Should().BeFalse();
        _directoryManagement.Verify(x => x.CreateCustomFromTemplateAsync(
            It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }

    [Theory]
    [InlineData("../evil")]
    [InlineData("nested/name")]
    [InlineData(".hidden")]
    [InlineData("..")]
    public async Task ExecuteCreateAsync_WithUnsafeName_ShouldReturnFalse(string configName)
    {
        SetupTemplates(CreateTemplate("nodejs-default"));

        var result = await _command.ExecuteCreateAsync(configName, "nodejs");

        result.Should().BeFalse();
        _directoryManagement.Verify(x => x.CreateCustomFromTemplateAsync(
            It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task ExecuteEditAsync_WithExistingConfiguration_ShouldShowPathAndFiles()
    {
        SetupCustom(CreateCustom("my-node", CustomConfigPath));
        _fileSystem.Setup(x => x.FileExists(CustomComposePath)).Returns(true);

        var result = await _command.ExecuteEditAsync("my-node");

        result.Should().BeTrue();
        _consoleDisplay.Verify(x => x.ShowSuccess($"配置目录: {CustomConfigPath}"), Times.Once);
        _consoleDisplay.Verify(x => x.ShowInfo($"  ✅ {CustomComposePath}"), Times.Once);
    }

    [Fact]
    public async Task ExecuteEditAsync_WithMissingConfiguration_ShouldReturnFalse()
    {
        SetupCustom();

        var result = await _command.ExecuteEditAsync("missing");

        result.Should().BeFalse();
    }

    [Fact]
    public async Task ExecuteCleanAsync_WithConfirmation_ShouldDeleteConfiguration()
    {
        var config = CreateCustom("my-node", "/project/.deck/custom/my-node");
        SetupCustom(config);
        _interactiveSelection.Setup(x => x.ShowConfirmationAsync(
                It.IsAny<string>(), false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        _fileSystem.Setup(x => x.SafeDeleteDirectoryAsync(config.Path, true)).ReturnsAsync(true);

        var result = await _command.ExecuteCleanAsync("my-node");

        result.Should().BeTrue();
        _fileSystem.Verify(x => x.SafeDeleteDirectoryAsync(config.Path, true), Times.Once);
    }

    [Fact]
    public async Task ExecuteCleanAsync_WithYes_ShouldDeleteWithoutPrompt()
    {
        var config = CreateCustom("my-node", "/project/.deck/custom/my-node");
        SetupCustom(config);
        _fileSystem.Setup(x => x.SafeDeleteDirectoryAsync(config.Path, true)).ReturnsAsync(true);

        var result = await _command.ExecuteCleanAsync("my-node", assumeYes: true);

        result.Should().BeTrue();
        _interactiveSelection.Verify(x => x.ShowConfirmationAsync(
            It.IsAny<string>(), false, It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ExecuteCleanAsync_WhenCancelled_ShouldNotDeleteConfiguration()
    {
        var config = CreateCustom("my-node", "/project/.deck/custom/my-node");
        SetupCustom(config);
        _interactiveSelection.Setup(x => x.ShowConfirmationAsync(
                It.IsAny<string>(), false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var result = await _command.ExecuteCleanAsync("my-node");

        result.Should().BeTrue();
        _fileSystem.Verify(x => x.SafeDeleteDirectoryAsync(It.IsAny<string>(), It.IsAny<bool>()), Times.Never);
    }

    [Fact]
    public async Task ExecuteCleanAsync_WithPathOutsideCustomRoot_ShouldRefuseDeletion()
    {
        SetupCustom(CreateCustom("unsafe", "/project/.deck/images/important"));

        var result = await _command.ExecuteCleanAsync("unsafe");

        result.Should().BeFalse();
        _fileSystem.Verify(x => x.SafeDeleteDirectoryAsync(It.IsAny<string>(), It.IsAny<bool>()), Times.Never);
    }

    private void SetupTemplates(params ConfigurationOption[] templates)
    {
        _directoryManagement.Setup(x => x.GetThreeLayerOptionsAsync())
            .ReturnsAsync(new ThreeLayerOptions { Templates = templates.ToList() });
    }

    private void SetupCustom(params ConfigurationOption[] configurations)
    {
        _directoryManagement.Setup(x => x.GetThreeLayerOptionsAsync())
            .ReturnsAsync(new ThreeLayerOptions { Custom = configurations.ToList() });
    }

    private static ConfigurationOption CreateTemplate(string name) =>
        new() { Name = name, Type = ConfigurationType.Templates, Path = $"/project/.deck/templates/{name}" };

    private static ConfigurationOption CreateCustom(string name, string path) =>
        new() { Name = name, Type = ConfigurationType.Custom, Path = path };
}
