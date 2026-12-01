namespace Deck.Core.Models;

public sealed record RegistryMirrorCandidate(string Name, string Url);

public sealed class RegistryMirrorTestResult
{
    public required RegistryMirrorCandidate Candidate { get; init; }
    public bool IsAvailable { get; init; }
    public long ResponseTimeMs { get; init; }
    public int StatusCode { get; init; }
    public string? ErrorMessage { get; init; }
}
