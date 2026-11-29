using Deck.Core.Models;

namespace Deck.Core.Interfaces;

public interface IRegistryMirrorService
{
    IReadOnlyList<RegistryMirrorCandidate> GetCandidates();

    Task<IReadOnlyList<RegistryMirrorTestResult>> TestAsync(
        IEnumerable<RegistryMirrorCandidate>? candidates = null,
        CancellationToken cancellationToken = default);
}
