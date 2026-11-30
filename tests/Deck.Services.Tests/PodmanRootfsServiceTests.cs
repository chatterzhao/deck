using System.Runtime.InteropServices;
using Deck.Core.Interfaces;
using Deck.Core.Models;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Deck.Services.Tests;

public class PodmanRootfsServiceTests
{
    [Fact]
    public async Task EnsureAsync_ShouldUseVersionAndArchitectureAsset()
    {
        var downloader = new Mock<IHttpDownloader>();
        string? requestedUrl = null;
        string? destination = null;
        downloader.Setup(x => x.DownloadAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<IProgress<DownloadProgress>?>(),
                It.IsAny<CancellationToken>()))
            .Callback<string, string, IProgress<DownloadProgress>?, CancellationToken>((url, path, _, _) =>
            {
                requestedUrl = url;
                destination = path;
            })
            .ReturnsAsync((string _, string path, IProgress<DownloadProgress>? _, CancellationToken _) =>
                new DownloadResult(path, 2 * 1024 * 1024, false, false));
        var service = new PodmanRootfsService(downloader.Object, NullLogger<PodmanRootfsService>.Instance);

        var result = await service.EnsureAsync("99.99.99");

        var architecture = RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "arm64" : "amd64";
        result.Should().Be(destination);
        requestedUrl.Should().Contain($"99.99-rootfs-{architecture}.tar.zst");
        destination.Should().EndWith($"99.99-rootfs-{architecture}.tar.zst");
    }
}
