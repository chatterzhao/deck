namespace Deck.Core.Models;

public sealed record DownloadProgress(long DownloadedBytes, long? TotalBytes);

public sealed record DownloadResult(string FilePath, long BytesDownloaded, bool Resumed, bool UsedCache);
