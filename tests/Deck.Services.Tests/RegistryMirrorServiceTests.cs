using System.Net;
using Deck.Core.Models;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Deck.Services.Tests;

public class RegistryMirrorServiceTests : IDisposable
{
    private readonly string _testDirectory = Path.Combine(Path.GetTempPath(), $"deck-registry-tests-{Guid.NewGuid():N}");

    public RegistryMirrorServiceTests()
    {
        Directory.CreateDirectory(_testDirectory);
    }

    [Fact]
    public async Task ConfigureKiriAsync_ShouldPreserveExistingSettingsAndCreateBackup()
    {
        var configPath = Path.Combine(_testDirectory, "daemon.json");
        await File.WriteAllTextAsync(configPath, """{"insecure-registries":["registry.lan:5000"]}""");
        var service = CreateService();

        await service.ConfigureKiriAsync(configPath, new[] { "docker.xuanyuan.me", "https://docker.m.daocloud.io/" });

        var json = await File.ReadAllTextAsync(configPath);
        json.Should().Contain("registry.lan:5000");
        json.Should().Contain("https://docker.xuanyuan.me");
        json.Should().Contain("https://docker.m.daocloud.io");
        Directory.GetFiles(_testDirectory, "daemon.json.backup.*").Should().ContainSingle();
        var mirrors = await service.GetKiriMirrorsAsync(configPath);
        mirrors.Should().Equal("https://docker.xuanyuan.me", "https://docker.m.daocloud.io");
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, true)]
    [InlineData(HttpStatusCode.Unauthorized, true)]
    [InlineData(HttpStatusCode.ServiceUnavailable, false)]
    public async Task TestAsync_ShouldTreatRegistryAuthenticationChallengeAsReachable(HttpStatusCode statusCode, bool expected)
    {
        var service = CreateService(new StubHttpMessageHandler(statusCode));
        var candidate = new RegistryMirrorCandidate("test", "https://mirror.example");

        var results = await service.TestAsync(new[] { candidate });

        results.Should().ContainSingle();
        results[0].IsAvailable.Should().Be(expected);
        results[0].StatusCode.Should().Be((int)statusCode);
    }

    public void Dispose()
    {
        Directory.Delete(_testDirectory, true);
    }

    private RegistryMirrorService CreateService(HttpMessageHandler? handler = null)
    {
        var httpClient = handler == null ? new HttpClient() : new HttpClient(handler);
        return new RegistryMirrorService(httpClient, NullLogger<RegistryMirrorService>.Instance);
    }

    private sealed class StubHttpMessageHandler(HttpStatusCode statusCode) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(new HttpResponseMessage(statusCode));
        }
    }
}
