using Deck.Core.Models;

namespace Deck.Core.Interfaces;

public interface IUserInteractionPolicy
{
    string? PreferredEngine { get; set; }
    bool AssumeYes { get; set; }
    bool NonInteractive { get; set; }
    OptionType? TargetType { get; set; }
    string? TargetName { get; set; }
    TemplateWorkflowType? TemplateWorkflow { get; set; }
    EnvironmentType? PreferredEnvironment { get; set; }
    bool CanPrompt { get; }
}
