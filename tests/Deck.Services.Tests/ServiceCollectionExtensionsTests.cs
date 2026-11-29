using Deck.Core.Interfaces;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;

namespace Deck.Services.Tests;

public class ServiceCollectionExtensionsTests
{
    [Fact]
    public void AddDeckServices_ShouldRegisterBothContainerEngines()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDeckServices();
        using var provider = services.BuildServiceProvider();

        var engines = provider.GetServices<IContainerEngine>().ToArray();

        engines.Should().ContainSingle(engine => engine is PodmanEngine);
        engines.Should().ContainSingle(engine => engine is DockerEngine);
    }
}
