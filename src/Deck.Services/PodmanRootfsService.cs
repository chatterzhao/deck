using System.Runtime.InteropServices;
using Deck.Core.Interfaces;
using Deck.Core.Models;
using Microsoft.Extensions.Logging;

namespace Deck.Services;

public class PodmanRootfsService : IPodmanRootfsService
{
    private const string LatestReleaseUrl = "https://github.com/containers/podman-machine-wsl-os/releases/latest/download";

    private readonly IHttpDownloader _downloader;
    private readonly ILogger<PodmanRootfsService> _logger;

    public PodmanRootfsService(IHttpDownloader downloader, ILogger<PodmanRootfsService> logger)
    {
        _downloader = downloader;
        _logger = logger;
    }

    public async Task<string?> EnsureAsync(
        string podmanVersion,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var versionParts = podmanVersion.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (versionParts.Length < 2 ||
            !int.TryParse(versionParts[0], out var major) ||
            !int.TryParse(versionParts[1], out var minor))
        {
            _logger.LogWarning("无法解析 Podman 版本: {Version}", podmanVersion);
            return null;
        }

        var architecture = RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "arm64" : "amd64";
        var assetName = $"{major}.{minor}-rootfs-{architecture}.tar.zst";
        var cacheDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".deck",
            "cache",
            "podman-rootfs");
        var cachePath = Path.Combine(cacheDirectory, assetName);

        if (File.Exists(cachePath) && new FileInfo(cachePath).Length > 1024 * 1024)
        {
            _logger.LogInformation("使用缓存的 Podman rootfs: {Path}", cachePath);
            return cachePath;
        }

        try
        {
            var url = $"{LatestReleaseUrl}/{Uri.EscapeDataString(assetName)}";
            _logger.LogInformation("下载 Podman rootfs: {Url}", url);
            var result = await _downloader.DownloadAsync(url, cachePath, progress, cancellationToken);
            if (result.BytesDownloaded < 1024 * 1024)
            {
                File.Delete(cachePath);
                _logger.LogWarning("Podman rootfs 文件异常，大小不足 1MB: {Path}", cachePath);
                return null;
            }

            return cachePath;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Deck 下载 Podman rootfs 失败，将回退到 Podman 自带下载");
            return null;
        }
    }
}
