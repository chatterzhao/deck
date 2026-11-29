using Deck.Core.Models;

namespace Deck.Core.Interfaces;

public interface IHttpDownloader
{
    Task<DownloadResult> DownloadAsync(
        string url,
        string destinationPath,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default);
}
