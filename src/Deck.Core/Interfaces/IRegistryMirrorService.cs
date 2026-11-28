using Deck.Core.Models;

namespace Deck.Core.Interfaces;

public interface IRegistryMirrorService
{
    IReadOnlyList<RegistryMirrorCandidate> GetCandidates();

    Task<IReadOnlyList<RegistryMirrorTestResult>> TestAsync(
        IEnumerable<RegistryMirrorCandidate>? candidates = null,
        CancellationToken cancellationToken = default);

    Task ConfigureKiriAsync(
        string configPath,
        IEnumerable<string> mirrors,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<string>> GetKiriMirrorsAsync(
        string? configPath = null,
        CancellationToken cancellationToken = default);
}
