using Deck.Core.Models;

namespace Deck.Core.Interfaces;

public interface IPodmanRootfsService
{
    Task<string?> EnsureAsync(
        string podmanVersion,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default);
}
