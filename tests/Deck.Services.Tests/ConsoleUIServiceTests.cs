using Deck.Core.Models;
using Deck.Services;
using FluentAssertions;
using Xunit;

namespace Deck.Services.Tests;

[CollectionDefinition("ConsoleUIServiceTests", DisableParallelization = true)]
public class ConsoleUIServiceTestsCollection
{
}

[Collection("ConsoleUIServiceTests")]
public class ConsoleUIServiceTests : IDisposable
{
    private readonly TextReader _originalInput = Console.In;
    private readonly TextWriter _originalOutput = Console.Out;
    private readonly StringWriter _output = new();

    public ConsoleUIServiceTests()
    {
        Console.SetOut(_output);
    }

    [Fact]
    public void ShowConfirmation_WithEof_ShouldReturnFalse()
    {
        Console.SetIn(new StringReader(string.Empty));

        var result = new ConsoleUIService().ShowConfirmation("Delete?");

        result.Should().BeFalse();
        _output.ToString().Should().Contain("EOF");
    }

    [Fact]
    public void ShowTemplateWorkflowSelection_WithEof_ShouldReturnSafeEditableWorkflow()
    {
        Console.SetIn(new StringReader(string.Empty));

        var result = new ConsoleUIService().ShowTemplateWorkflowSelection();

        result.Should().Be(TemplateWorkflowType.CreateEditableConfig);
        _output.ToString().Should().Contain("EOF");
    }

    [Fact]
    public void ShowThreeLayerSelection_WithEof_ShouldCancelSelection()
    {
        Console.SetIn(new StringReader(string.Empty));
        var options = new StartCommandThreeLayerOptions
        {
            Configs = new List<ConfigOption>
            {
                new() { Name = "demo", IsAvailable = true }
            }
        };

        var result = new ConsoleUIService().ShowThreeLayerSelection(options);

        result.Should().BeNull();
        _output.ToString().Should().Contain("EOF");
    }

    [Fact]
    public void ShowEnvironmentSelection_WithEof_ShouldCancelSelection()
    {
        Console.SetIn(new StringReader(string.Empty));

        var result = new ConsoleUIService().ShowEnvironmentSelection();

        result.Should().BeNull();
    }

    public void Dispose()
    {
        Console.SetIn(_originalInput);
        Console.SetOut(_originalOutput);
        _output.Dispose();
    }
}
