using System.Net;
using Deck.Core.Models;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Deck.Services.Tests;

public class HttpDownloaderTests : IDisposable
{
    private readonly string _testDirectory = Path.Combine(Path.GetTempPath(), $"deck-download-{Guid.NewGuid():N}");

    public HttpDownloaderTests()
    {
        Directory.CreateDirectory(_testDirectory);
    }

    [Fact]
    public async Task DownloadAsync_WhenInterrupted_ShouldResumeFromPartFile()
    {
        var destination = Path.Combine(_testDirectory, "rootfs.tar.zst");
        var handler = new InterruptingHandler();
        var downloader = new HttpDownloader(new HttpClient(handler), NullLogger<HttpDownloader>.Instance);

        var result = await downloader.DownloadAsync("https://example.test/rootfs", destination);

        result.BytesDownloaded.Should().Be(256);
        handler.RequestCount.Should().Be(2);
        File.ReadAllBytes(destination).Should().Equal(Enumerable.Range(0, 256).Select(value => (byte)value).ToArray());
        File.Exists(destination + ".part").Should().BeFalse();
    }

    [Fact]
    public async Task DownloadAsync_WithExistingPart_ShouldRequestRemainingBytes()
    {
        var destination = Path.Combine(_testDirectory, "rootfs.tar.zst");
        await File.WriteAllBytesAsync(destination + ".part", Enumerable.Range(0, 64).Select(value => (byte)value).ToArray());
        var handler = new ResumeHandler();
        var downloader = new HttpDownloader(new HttpClient(handler), NullLogger<HttpDownloader>.Instance);

        var result = await downloader.DownloadAsync("https://example.test/rootfs", destination);

        result.Resumed.Should().BeTrue();
        result.BytesDownloaded.Should().Be(256);
        File.ReadAllBytes(destination).Should().Equal(Enumerable.Range(0, 256).Select(value => (byte)value).ToArray());
    }

    [Fact]
    public async Task DownloadAsync_WhenServerIgnoresRange_ShouldRestartCleanly()
    {
        var destination = Path.Combine(_testDirectory, "rootfs.tar.zst");
        await File.WriteAllBytesAsync(destination + ".part", new byte[64]);
        var handler = new FullContentHandler();
        var downloader = new HttpDownloader(new HttpClient(handler), NullLogger<HttpDownloader>.Instance);

        var result = await downloader.DownloadAsync("https://example.test/rootfs", destination);

        result.Resumed.Should().BeFalse();
        File.ReadAllBytes(destination).Should().Equal(Enumerable.Range(0, 256).Select(value => (byte)value).ToArray());
    }

    [Fact]
    public async Task DownloadAsync_WhenDestinationExists_ShouldUseCache()
    {
        var destination = Path.Combine(_testDirectory, "rootfs.tar.zst");
        await File.WriteAllBytesAsync(destination, [1, 2, 3]);
        var handler = new FullContentHandler();
        var downloader = new HttpDownloader(new HttpClient(handler), NullLogger<HttpDownloader>.Instance);

        var result = await downloader.DownloadAsync("https://example.test/rootfs", destination);

        result.UsedCache.Should().BeTrue();
        handler.RequestCount.Should().Be(0);
    }

    public void Dispose()
    {
        Directory.Delete(_testDirectory, true);
    }

    private sealed class InterruptingHandler : HttpMessageHandler
    {
        private bool _interrupted;
        public int RequestCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestCount++;
            if (!_interrupted)
            {
                _interrupted = true;
                var response = new HttpResponseMessage(HttpStatusCode.PartialContent)
                {
                    Content = new ByteArrayContent(Array.Empty<byte>())
                };
                response.Content.Headers.ContentLength = 256;
                response.Content = new ThrowingStreamContent(64, 256);
                return Task.FromResult(response);
            }

            if (request.Headers.Range == null)
            {
                var full = Enumerable.Range(0, 256).Select(value => (byte)value).ToArray();
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(full)
                });
            }

            request.Headers.Range.Ranges.Should().ContainSingle();
            request.Headers.Range.Ranges.Single().From.Should().Be(64);
            var remaining = Enumerable.Range(64, 192).Select(value => (byte)value).ToArray();
            var completed = new HttpResponseMessage(HttpStatusCode.PartialContent)
            {
                Content = new ByteArrayContent(remaining)
            };
            completed.Content.Headers.ContentLength = 192;
            return Task.FromResult(completed);
        }
    }

    private sealed class ResumeHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Headers.Range.Should().NotBeNull();
            request.Headers.Range!.Ranges.Single().From.Should().Be(64);
            var remaining = Enumerable.Range(64, 192).Select(value => (byte)value).ToArray();
            var response = new HttpResponseMessage(HttpStatusCode.PartialContent)
            {
                Content = new ByteArrayContent(remaining)
            };
            response.Content.Headers.ContentLength = 192;
            return Task.FromResult(response);
        }
    }

    private sealed class FullContentHandler : HttpMessageHandler
    {
        public int RequestCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestCount++;
            var content = Enumerable.Range(0, 256).Select(value => (byte)value).ToArray();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(content)
            });
        }
    }

    private sealed class ThrowingStreamContent(int bytesBeforeFailure, long declaredLength) : HttpContent
    {
        private readonly byte[] _prefix = Enumerable.Range(0, bytesBeforeFailure).Select(value => (byte)value).ToArray();

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            return WriteAsync(stream);
        }

        protected override bool TryComputeLength(out long length)
        {
            length = declaredLength;
            return true;
        }

        private async Task WriteAsync(Stream stream)
        {
            await stream.WriteAsync(_prefix);
            throw new IOException("simulated connection drop");
        }
    }
}
