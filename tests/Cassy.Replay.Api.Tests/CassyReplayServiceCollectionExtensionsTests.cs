using FluentAssertions;
using Cassy.Replay.Api;
using Cassy.Replay.Api.Internal;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using NUnit.Framework;
using Moq;

namespace Cassy.Replay.Api.Tests;

[TestFixture(TestOf = typeof(CassyReplayServiceCollectionExtensions))]
internal class CassyReplayServiceCollectionExtensionsTests
{
    [Test]
    public void ReplayResolvesSingleReadableProvider()
    {
        var services = new ServiceCollection();
        var writer = new Mock<IRequestWriter>();
        writer.As<IRequestReader>();
        services.AddCassyReplay();
        services.AddSingleton(Mock.Of<IRequestWriter>());
        services.AddSingleton(writer.Object);
        using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<IRequestReader>().Should().BeSameAs(writer.Object);
    }

    [Test]
    public void WriteOnlyProviderRequiresExplicitReader()
    {
        var services = new ServiceCollection();
        services.AddSingleton(Mock.Of<IRequestWriter>());
        services.AddCassyReplay();

        using var provider = services.BuildServiceProvider();
        var resolve = () => provider.GetRequiredService<IRequestReader>();
        resolve.Should().Throw<InvalidOperationException>().WithMessage("*IRequestReader*");
    }

    [Test]
    public void MultipleReadableProvidersRequireExplicitReader()
    {
        var services = new ServiceCollection();
        var writer = new Mock<IRequestWriter>();
        writer.As<IRequestReader>();
        services.AddSingleton(writer.Object);
        services.AddSingleton(writer.Object);
        services.AddCassyReplay();
        using var provider = services.BuildServiceProvider();
        var resolve = () => provider.GetRequiredService<IRequestReader>();
        resolve.Should().Throw<InvalidOperationException>().WithMessage("*IRequestReader*");

        var reader = new DummyRequestReader();
        services.AddSingleton<IRequestReader>(reader);
        using var configured = services.BuildServiceProvider();
        configured.GetRequiredService<IRequestReader>().Should().BeSameAs(reader);
    }

    [Test]
    public void AddCassyReplay_ShouldRegisterOptions_WithDefaults()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IRequestReader>(new DummyRequestReader());

        // Act
        services.AddCassyReplay();

        var sp = services.BuildServiceProvider();
        var options = sp.GetRequiredService<CassyReplayApiOptions>();

        // Assert
        options.Should().NotBeNull();
        options.RoutePrefix.Should().Be("/replay");
        options.ApiKeyHeaderName.Should().Be("X-Api-Key");
        options.MaxParallelism.Should().Be(10);
    }

    [Test]
    public void AddCassyReplay_ShouldApplyConfigureAction()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddLogging();

        // Act
        services.AddCassyReplay(opts =>
        {
            opts.RoutePrefix = "/api/replay";
            opts.ApiKey = "secret-key";
            opts.MaxParallelism = 5;
        });

        var sp = services.BuildServiceProvider();
        var options = sp.GetRequiredService<CassyReplayApiOptions>();

        // Assert
        options.RoutePrefix.Should().Be("/api/replay");
        options.ApiKey.Should().Be("secret-key");
        options.MaxParallelism.Should().Be(5);
    }

    [Test]
    public void AddCassyReplay_ShouldRegisterReplayJobTracker()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IRequestReader>(new DummyRequestReader());

        // Act
        services.AddCassyReplay();

        var sp = services.BuildServiceProvider();
        var tracker = sp.GetService<ReplayJobTracker>();

        // Assert
        tracker.Should().NotBeNull();
    }

    [Test]
    public void AddCassyReplay_WithConfiguration_ShouldBindOptions()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddLogging();

        var configData = new Dictionary<string, string?>
        {
            ["RoutePrefix"] = "/my-replay",
            ["ApiKey"] = "config-key",
            ["MaxParallelism"] = "3"
        };

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(configData)
            .Build();

        // Act
        services.AddCassyReplay(configuration);

        var sp = services.BuildServiceProvider();
        var options = sp.GetRequiredService<CassyReplayApiOptions>();

        // Assert
        options.RoutePrefix.Should().Be("/my-replay");
        options.ApiKey.Should().Be("config-key");
        options.MaxParallelism.Should().Be(3);
    }

    [Test]
    public void AddCassyReplay_ShouldReturnServiceCollection_ForChaining()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddLogging();

        // Act
        var result = services.AddCassyReplay();

        // Assert
        result.Should().BeSameAs(services);
    }
}

internal sealed class DummyRequestReader : IRequestReader
{
    public async IAsyncEnumerable<RecordedRequest> ReadAsync(
        RequestQuery query,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await Task.CompletedTask;
        yield break;
    }
}
