using System.Net;
using Deck.Core.Models;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Deck.Services.Tests;

public class RegistryMirrorServiceTests
{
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
