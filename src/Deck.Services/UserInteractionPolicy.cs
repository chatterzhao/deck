using Deck.Core.Interfaces;
using Deck.Core.Models;

namespace Deck.Services;

public class UserInteractionPolicy : IUserInteractionPolicy
{
    public string? PreferredEngine { get; set; }
    public bool AssumeYes { get; set; }
    public bool NonInteractive { get; set; }
    public OptionType? TargetType { get; set; }
    public string? TargetName { get; set; }
    public TemplateWorkflowType? TemplateWorkflow { get; set; }
    public EnvironmentType? PreferredEnvironment { get; set; }

    public bool CanPrompt => !NonInteractive && !Console.IsInputRedirected;
}
