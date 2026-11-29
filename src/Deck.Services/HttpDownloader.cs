using System.Net;
using System.Net.Http.Headers;
using Deck.Core.Interfaces;
using Deck.Core.Models;
using Microsoft.Extensions.Logging;

namespace Deck.Services;

public class HttpDownloader : IHttpDownloader
{
    private const int MaxAttempts = 4;
    private const int BufferSize = 128 * 1024;
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(60);

    private readonly HttpClient _httpClient;
    private readonly ILogger<HttpDownloader> _logger;

    public HttpDownloader(HttpClient httpClient, ILogger<HttpDownloader> logger)
    {
        _httpClient = httpClient;
        _logger = logger;
    }

    public async Task<DownloadResult> DownloadAsync(
        string url,
        string destinationPath,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (File.Exists(destinationPath) && new FileInfo(destinationPath).Length > 0)
        {
            var cached = new DownloadResult(destinationPath, new FileInfo(destinationPath).Length, false, true);
            progress?.Report(new DownloadProgress(cached.BytesDownloaded, cached.BytesDownloaded));
            return cached;
        }

        var directory = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var partPath = destinationPath + ".part";
        var resumed = File.Exists(partPath) ? new FileInfo(partPath).Length : 0;
        Exception? lastError = null;

        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.UserAgent.ParseAdd("Deck/1.0");
                if (resumed > 0)
                {
                    request.Headers.Range = new RangeHeaderValue(resumed, null);
                }

                using var response = await _httpClient.SendAsync(
                    request,
                    HttpCompletionOption.ResponseHeadersRead,
                    cancellationToken);

                if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable && resumed > 0)
                {
                    File.Delete(partPath);
                    resumed = 0;
                    throw new IOException("服务器不接受当前续传位置，已准备重新下载");
                }

                if (response.StatusCode == HttpStatusCode.OK && resumed > 0)
                {
                    File.Delete(partPath);
                    resumed = 0;
                }
                else if (response.StatusCode is not (HttpStatusCode.OK or HttpStatusCode.PartialContent))
                {
                    response.EnsureSuccessStatusCode();
                }

                long? totalBytes = response.Content.Headers.ContentLength;
                if (response.StatusCode == HttpStatusCode.PartialContent && totalBytes.HasValue)
                {
                    totalBytes += resumed;
                }

                await using var content = await response.Content.ReadAsStreamAsync(cancellationToken);
                await using var file = new FileStream(
                    partPath,
                    FileMode.OpenOrCreate,
                    FileAccess.Write,
                    FileShare.None,
                    BufferSize,
                    useAsync: true);
                if (file.Length != resumed)
                {
                    file.SetLength(resumed);
                }
                file.Position = resumed;

                var buffer = new byte[BufferSize];
                long downloaded = resumed;
                while (true)
                {
                    using var readTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    readTimeout.CancelAfter(ReadTimeout);
                    int read;
                    try
                    {
                        read = await content.ReadAsync(buffer.AsMemory(), readTimeout.Token);
                    }
                    catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                    {
                        throw new IOException("下载读取超时");
                    }

                    if (read == 0)
                    {
                        break;
                    }

                    await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    downloaded += read;
                    progress?.Report(new DownloadProgress(downloaded, totalBytes));
                }

                await file.FlushAsync(cancellationToken);
                if (totalBytes.HasValue && downloaded != totalBytes.Value)
                {
                    File.Delete(partPath);
                    resumed = 0;
                    throw new IOException($"下载不完整: 期望 {totalBytes.Value} 字节，实际 {downloaded} 字节");
                }

                file.Close();
                File.Move(partPath, destinationPath, true);
                var result = new DownloadResult(destinationPath, downloaded, resumed > 0, false);
                progress?.Report(new DownloadProgress(downloaded, downloaded));
                _logger.LogInformation("下载完成: {Url} -> {Path} ({Bytes} 字节)", url, destinationPath, downloaded);
                return result;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException)
            {
                lastError = ex;
                _logger.LogWarning(ex, "下载失败 {Url}，第 {Attempt}/{MaxAttempts} 次", url, attempt, MaxAttempts);
                if (attempt == MaxAttempts)
                {
                    break;
                }

                await Task.Delay(TimeSpan.FromSeconds(Math.Pow(2, attempt - 1)), cancellationToken);
            }
        }

        throw lastError ?? new IOException("下载失败");
    }
}
