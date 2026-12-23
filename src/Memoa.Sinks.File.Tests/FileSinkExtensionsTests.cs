using FluentAssertions;
using Memoa.Sinks.File;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;

namespace Memoa.Sinks.File.Tests;

[TestFixture(TestOf = typeof(FileSinkExtensions))]
internal class FileSinkExtensionsTests
{
    [Test]
    public void FileSystem_WithDirectory_ShouldRegisterFileSinkAsRequestSink()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var builder = services.AddMemoa();

        builder.WriteTo.FileSystem("/tmp/requests");

        using var sp = services.BuildServiceProvider();
        var sinks = sp.GetServices<IRequestSink>().ToList();

        sinks.Should().ContainSingle();
        sinks[0].Should().BeOfType<FileSink>();
    }

    [Test]
    public void FileSystem_WithDirectory_ShouldApplyConfigureAction()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var builder = services.AddMemoa();

        builder.WriteTo.FileSystem("/tmp/requests", opts =>
        {
            opts.IndentJson = false;
            opts.FileNameFormat = "{id}.json";
        });

        using var sp = services.BuildServiceProvider();
        var options = sp.GetRequiredService<FileSinkOptions>();

        options.OutputDirectory.Should().Be("/tmp/requests");
        options.IndentJson.Should().BeFalse();
        options.FileNameFormat.Should().Be("{id}.json");
    }

    [Test]
    public void FileSystem_WithoutDirectory_ShouldUseDefaultDirectory()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var builder = services.AddMemoa();

        builder.WriteTo.FileSystem();

        using var sp = services.BuildServiceProvider();
        var options = sp.GetRequiredService<FileSinkOptions>();

        options.OutputDirectory.Should().Be("./memoa-requests");
    }

    [Test]
    public void FileSystem_WithoutDirectory_ShouldApplyConfigureAction()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var builder = services.AddMemoa();

        builder.WriteTo.FileSystem(opts =>
        {
            opts.OutputDirectory = "/custom";
            opts.IndentJson = false;
        });

        using var sp = services.BuildServiceProvider();
        var options = sp.GetRequiredService<FileSinkOptions>();

        options.OutputDirectory.Should().Be("/custom");
        options.IndentJson.Should().BeFalse();
    }

    [Test]
    public void FileSystem_ShouldReturnSinkBuilderForChaining()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var builder = services.AddMemoa();

        var result = builder.WriteTo.FileSystem("/tmp/requests");

        result.Should().BeSameAs(builder.WriteTo);
    }

    [Test]
    public async Task FileSystem_WritesToEachConfiguredDirectory()
    {
        var root = Directory.CreateTempSubdirectory("memoa-multi-");
        try
        {
            var first = Path.Combine(root.FullName, "first");
            var second = Path.Combine(root.FullName, "second");
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["OutputDirectory"] = second,
                ["FileNameFormat"] = "second-{id}.json"
            }).Build();
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddMemoa().WriteTo
                .FileSystem(first, options => options.FileNameFormat = "first-{id}.json")
                .FileSystem(configuration);

            using var provider = services.BuildServiceProvider();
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
            foreach (var sink in provider.GetServices<IRequestSink>())
            {
                await sink.WriteAsync(request, CancellationToken.None);
            }

            Directory.GetFiles(first).Should().Equal(Path.Combine(first, $"first-{request.Id}.json"));
            Directory.GetFiles(second).Should().Equal(Path.Combine(second, $"second-{request.Id}.json"));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}
