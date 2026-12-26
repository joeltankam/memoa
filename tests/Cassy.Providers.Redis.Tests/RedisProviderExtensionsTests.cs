using FluentAssertions;
using Cassy.Providers.Internal;
using Cassy.Providers.Redis;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Moq;
using NUnit.Framework;
using StackExchange.Redis;

namespace Cassy.Providers.Redis.Tests;

[TestFixture(TestOf = typeof(RedisProviderExtensions))]
internal class RedisProviderExtensionsTests
{
    [TestCase("")]
    [TestCase(" ")]
    public void Redis_RejectsAnEmptyExplicitConnectionString(string connection)
    {
        var services = new ServiceCollection();
        var builder = services.AddCassy();

        Action register = () => builder.WriteTo.Redis(connection);

        register.Should().Throw<ArgumentException>();
    }

    [Test]
    public void Redis_WithPreRegisteredMultiplexer_ShouldRegisterProviderAsRequestWriter()
    {
        var services = new ServiceCollection();
        services.AddLogging();

        var multiplexerMock = new Mock<IConnectionMultiplexer>(MockBehavior.Strict);
        services.AddSingleton(multiplexerMock.Object);

        var builder = services.AddCassy();

        builder.WriteTo.Redis();

        using var sp = services.BuildServiceProvider();
        var writers = sp.GetServices<IRequestWriter>().ToList();

        writers.Should().ContainSingle();
        writers[0].Should().BeOfType<RedisProvider>();
    }

    [Test]
    public void Redis_WithPreRegisteredMultiplexer_ShouldApplyConfigureAction()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(new Mock<IConnectionMultiplexer>(MockBehavior.Strict).Object);

        var builder = services.AddCassy();

        builder.WriteTo.Redis(opts =>
        {
            opts.StreamKey = "custom:stream";
            opts.MaxLength = 500;
            opts.KeyPrefix = "app";
        });

        using var sp = services.BuildServiceProvider();
        var options = sp.GetRequiredService<RedisProviderOptions>();

        options.StreamKey.Should().Be("custom:stream");
        options.MaxLength.Should().Be(500);
        options.KeyPrefix.Should().Be("app");
    }

    [Test]
    public void Redis_WithPreRegisteredMultiplexer_ShouldReturnProviderBuilderForChaining()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(new Mock<IConnectionMultiplexer>(MockBehavior.Strict).Object);

        var builder = services.AddCassy();

        var result = builder.WriteTo.Redis();

        result.Should().BeSameAs(builder.WriteTo);
    }

    [Test]
    public void Redis_WithPreRegisteredMultiplexer_ShouldUseDefaultOptions_WhenNoConfigure()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(new Mock<IConnectionMultiplexer>(MockBehavior.Strict).Object);

        var builder = services.AddCassy();

        builder.WriteTo.Redis();

        using var sp = services.BuildServiceProvider();
        var options = sp.GetRequiredService<RedisProviderOptions>();

        options.StreamKey.Should().Be("cassy:requests");
        options.MaxLength.Should().Be(10_000);
        options.Database.Should().Be(-1);
        options.KeyPrefix.Should().BeNull();
    }

    [Test]
    public async Task Redis_MultipleProvidersKeepTheirDatabaseAndStreamKey()
    {
        var redis = new Mock<IConnectionMultiplexer>(MockBehavior.Strict);
        var first = new Mock<IDatabase>();
        var second = new Mock<IDatabase>();
        redis.Setup(m => m.GetDatabase(1, null)).Returns(first.Object);
        redis.Setup(m => m.GetDatabase(2, null)).Returns(second.Object);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["StreamKey"] = "second",
            ["Database"] = "2"
        }).Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(redis.Object);
        services.AddCassy().WriteTo.Redis(options =>
        {
            options.StreamKey = "first";
            options.Database = 1;
        }).Redis(configuration);

        var request = new RecordedRequest
        {
            Id = Guid.NewGuid(),
            CapturedAtUtc = DateTimeOffset.UtcNow,
            Method = "GET",
            Scheme = "https",
            Host = "example.invalid",
            Path = "/hello",
            Protocol = "HTTP/2"
        };
        using (var provider = services.BuildServiceProvider())
        {
            foreach (var writer in provider.GetServices<IRequestWriter>())
            {
                await writer.WriteAsync(request, CancellationToken.None);
            }
        }

        first.Verify(d => d.StreamAddAsync("first", It.IsAny<NameValueEntry[]>(), null, 10_000, true, CommandFlags.None), Times.Once);
        second.Verify(d => d.StreamAddAsync("second", It.IsAny<NameValueEntry[]>(), null, 10_000, true, CommandFlags.None), Times.Once);
        redis.Verify(m => m.Dispose(), Times.Never);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void DefaultClient_IsDisposedOnceWhetherOrNotTheHostResolvesIt(bool resolveDefault)
    {
        var client = new Mock<IConnectionMultiplexer>();
        var services = new ServiceCollection();
        var resolve = ProviderClient<IConnectionMultiplexer>.Register(services, new object(), () => client.Object, preferHost: false);

        using (var provider = services.BuildServiceProvider())
        {
            resolve(provider).Should().BeSameAs(client.Object);
            if (resolveDefault)
            {
                provider.GetRequiredService<IConnectionMultiplexer>().Should().BeSameAs(client.Object);
            }
        }

        client.Verify(c => c.Dispose(), Times.Once);
    }

    [Test]
    public void ReplacingTheDefaultClientKeepsPreviouslyRegisteredDestinations()
    {
        var first = new Mock<IConnectionMultiplexer>();
        var second = new Mock<IConnectionMultiplexer>();
        var services = new ServiceCollection();
        var resolveFirst = ProviderClient<IConnectionMultiplexer>.Register(services, new object(), () => first.Object, preferHost: false);
        services.RemoveAll<IConnectionMultiplexer>();
        var resolveSecond = ProviderClient<IConnectionMultiplexer>.Register(services, new object(), () => second.Object, preferHost: false);

        using var provider = services.BuildServiceProvider();
        resolveFirst(provider).Should().BeSameAs(first.Object);
        resolveSecond(provider).Should().BeSameAs(second.Object);
        provider.GetRequiredService<IConnectionMultiplexer>().Should().BeSameAs(second.Object);
    }

    [Category("Redis")]
    [TestCase(true)]
    [TestCase(false)]
    public async Task Redis_ExplicitDestinationIsIndependentOfHostRegistrationOrder(bool hostFirst)
    {
        var connection = Environment.GetEnvironmentVariable("CASSY_REDIS");
        if (string.IsNullOrEmpty(connection))
        {
            Assert.Ignore("Set CASSY_REDIS to a disposable server.");
        }

        var key = $"cassy:test:{Guid.NewGuid():N}";
        var host = new Mock<IConnectionMultiplexer>(MockBehavior.Strict);
        var services = new ServiceCollection();
        services.AddLogging();
        if (hostFirst)
        {
            services.AddSingleton(host.Object);
        }

        services.AddCassy().WriteTo.Redis(connection!, options => options.StreamKey = key);
        if (!hostFirst)
        {
            services.AddSingleton(host.Object);
        }

        using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<IConnectionMultiplexer>().Should().BeSameAs(host.Object);
        var writer = provider.GetRequiredService<IRequestWriter>();
        using var reader = await ConnectionMultiplexer.ConnectAsync(connection!);
        var database = reader.GetDatabase();
        try
        {
            await writer.WriteAsync(new RecordedRequest
            {
                Id = Guid.NewGuid(),
                CapturedAtUtc = DateTimeOffset.UtcNow,
                Method = "GET",
                Scheme = "https",
                Host = "example.invalid",
                Path = "/hello",
                Protocol = "HTTP/2"
            }, CancellationToken.None);

            (await database.StreamLengthAsync(key)).Should().Be(1);
            host.VerifyNoOtherCalls();
        }
        finally
        {
            await database.KeyDeleteAsync(key);
        }
    }

    [Test]
    public void Redis_ExplicitDestinationLeavesTheHostConnectionAvailable()
    {
        var redis = new Mock<IConnectionMultiplexer>(MockBehavior.Strict);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(redis.Object);
        services.AddCassy().WriteTo.Redis().Redis("invalid-test-connection=true");

        using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<IConnectionMultiplexer>().Should().BeSameAs(redis.Object);
        services.Should().ContainSingle(d => d.ServiceType == typeof(IConnectionMultiplexer) && d.IsKeyedService);
    }
}
