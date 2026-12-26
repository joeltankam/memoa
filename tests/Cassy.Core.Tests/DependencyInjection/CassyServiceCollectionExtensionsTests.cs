using FluentAssertions;
using Cassy.Internal;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Configuration;
using Moq;
using NUnit.Framework;

namespace Cassy.Tests;

[TestFixture(TestOf = typeof(CassyServiceCollectionExtensions))]
internal class CassyServiceCollectionExtensionsTests
{
    [TestCase("Sampling:Rate", "NaN")]
    [TestCase("Sampling:Rate", "1.1")]
    [TestCase("Sampling:Rate", "-0.1")]
    [TestCase("Capture:MaxBodySizeBytes", "-1")]
    [TestCase("Capture:MaxResponseBodySizeBytes", "-1")]
    [TestCase("Pipeline:ChannelCapacity", "0")]
    [TestCase("Pipeline:WorkerCount", "0")]
    [TestCase("Pipeline:MaxProviderRetries", "11")]
    [TestCase("Pipeline:ShutdownTimeout", "-00:00:01")]
    [TestCase("Pipeline:EnqueueTimeout", "00:00:01")]
    public async Task InvalidConfigurationFailsAtStartup(string key, string value)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { [key] = value }).Build();
        using var host = new HostBuilder().ConfigureServices(services => services.AddCassy(config)).Build();
        Func<Task> start = () => host.StartAsync();
        await start.Should().ThrowAsync<Microsoft.Extensions.Options.OptionsValidationException>()
            .WithMessage($"*{key.Replace(':', '.')}*");
    }

    [Test]
    public void ConfigurationNarrowsAllowedTrafficAndPreservesDefaultExclusions()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Filters:PathIncludePatterns:0"] = "/orders/**",
            ["Filters:Methods:0"] = "GET",
            ["Capture:HeaderDenyList:0"] = "X-Internal"
        }).Build();
        var services = new ServiceCollection();
        services.AddCassy(config);
        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<CassyOptions>>().Value;
        options.Filters.PathIncludePatterns.Should().Equal("/orders/**");
        options.Filters.Methods.Should().Equal("GET");
        options.Capture.HeaderDenyList.Should().Contain("Authorization").And.Contain("X-Internal");
    }

    [Test]
    public void AddCassy_ShouldReturnBuilder()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddLogging();

        // Act
        var builder = services.AddCassy();

        // Assert
        builder.Should().NotBeNull();
        builder.Should().BeAssignableTo<ICassyBuilder>();
        builder.WriteTo.Should().NotBeNull();
    }

    [Test]
    public void AddCassy_ShouldConfigureOptions()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddLogging();

        // Act
        services.AddCassy(opts =>
        {
            opts.Enabled = false;
            opts.CorrelationIdHeader = "X-Custom";
        });

        var sp = services.BuildServiceProvider();
        var options = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<CassyOptions>>().Value;

        // Assert
        options.Enabled.Should().BeFalse();
        options.CorrelationIdHeader.Should().Be("X-Custom");
    }

    [Test]
    public void AddCassy_ShouldResolveInlineRequestPipeline_WhenModeIsInline()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddLogging();

        services.AddCassy(opts =>
        {
            opts.Pipeline.Mode = PipelineMode.Inline;
        });

        var sp = services.BuildServiceProvider();

        // Act
        var pipeline = sp.GetRequiredService<IRequestPipeline>();

        // Assert
        pipeline.Should().BeOfType<InlineRequestPipeline>();
    }

    [Test]
    public void AddCassy_ShouldResolveBackgroundRequestPipeline_WhenModeIsBackground()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddLogging();

        services.AddCassy(opts =>
        {
            opts.Pipeline.Mode = PipelineMode.Background;
        });

        var sp = services.BuildServiceProvider();

        // Act
        var pipeline = sp.GetRequiredService<IRequestPipeline>();

        // Assert
        pipeline.Should().BeOfType<BackgroundRequestPipeline>();
    }

    [TestCase(PipelineMode.Background)]
    [TestCase(PipelineMode.Inline)]
    public async Task RepeatedRegistration_DeliversOnceWithASingleHostedService(PipelineMode mode)
    {
        var services = new ServiceCollection().AddLogging();
        services.AddCassy();
        services.AddCassy(options => options.Pipeline.Mode = mode);
        var writer = new Mock<IRequestWriter>();
        writer.Setup(s => s.WriteAsync(It.IsAny<RecordedRequest>(), It.IsAny<CancellationToken>()))
            .Returns(ValueTask.CompletedTask);
        services.AddSingleton(writer.Object);

        using var provider = services.BuildServiceProvider();
        var service = provider.GetServices<IHostedService>().Single();
        var pipeline = provider.GetRequiredService<IRequestPipeline>();
        var request = new RecordedRequest
        {
            Id = Guid.NewGuid(),
            CapturedAtUtc = DateTimeOffset.UtcNow,
            Method = "GET",
            Scheme = "https",
            Host = "localhost",
            Path = "/",
            Protocol = "HTTP/2"
        };

        await service.StartAsync(CancellationToken.None);
        await pipeline.SubmitAsync(request, CancellationToken.None);
        await service.StopAsync(CancellationToken.None);

        writer.Verify(s => s.WriteAsync(request, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public void ConfigurationExposesProviderSettingsAndBindsRetryLimit()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Cassy:Providers:File:OutputDirectory"] = "./captures",
            ["Cassy:Pipeline:MaxProviderRetries"] = "3"
        }).Build();
        var services = new ServiceCollection();

        var builder = services.AddCassy(configuration.GetSection("Cassy"));

        builder.WriteTo.Configuration!["File:OutputDirectory"].Should().Be("./captures");
        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<CassyOptions>>().Value;
        options.Pipeline.MaxProviderRetries.Should().Be(3);
    }

    [Test]
    public void WriteTo_ShouldExposeServiceCollection()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddLogging();

        // Act
        var builder = services.AddCassy();

        // Assert
        builder.WriteTo.Services.Should().BeSameAs(services);
    }

    [Test]
    public async Task AddCassy_ShouldWorkWithTestServer()
    {
        // Arrange
        var writerMock = new Mock<IRequestWriter>(MockBehavior.Strict);
        writerMock
            .Setup(s => s.WriteAsync(It.IsAny<RecordedRequest>(), It.IsAny<CancellationToken>()))
            .Returns(ValueTask.CompletedTask);

        using var host = await new HostBuilder()
            .ConfigureWebHost(webBuilder =>
            {
                webBuilder
                    .UseTestServer()
                    .ConfigureServices(services =>
                    {
                        services.AddCassy(opts =>
                        {
                            opts.Pipeline.Mode = PipelineMode.Inline;
                        });
                        services.AddSingleton<IRequestWriter>(writerMock.Object);
                    })
                    .Configure(app =>
                    {
                        app.UseCassy();
                        app.Run(static async ctx => await ctx.Response.WriteAsync("OK"));
                    });
            })
            .StartAsync();

        var client = host.GetTestClient();

        // Act
        var response = await client.GetAsync("/api/test");

        // Assert
        response.EnsureSuccessStatusCode();
        writerMock.Verify(
            s => s.WriteAsync(It.Is<RecordedRequest>(r => r.Path == "/api/test"), It.IsAny<CancellationToken>()),
            Times.Once);
    }
}
