using FluentAssertions;
using Cassy.Providers.File;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;

namespace Cassy.Providers.File.Tests;

[TestFixture(TestOf = typeof(FileProviderExtensions))]
internal class FileProviderExtensionsTests
{
    [Test]
    public void FileSystem_WithDirectory_ShouldRegisterFileProviderAsRequestWriter()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var builder = services.AddCassy();

        builder.WriteTo.FileSystem("/tmp/requests");

        using var sp = services.BuildServiceProvider();
        var writers = sp.GetServices<IRequestWriter>().ToList();

        writers.Should().ContainSingle();
        writers[0].Should().BeOfType<FileProvider>();
    }

    [Test]
    public void FileSystem_WithDirectory_ShouldApplyConfigureAction()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var builder = services.AddCassy();

        builder.WriteTo.FileSystem("/tmp/requests", opts =>
        {
            opts.IndentJson = false;
            opts.FileNameFormat = "{id}.json";
        });

        using var sp = services.BuildServiceProvider();
        var options = sp.GetRequiredService<FileProviderOptions>();

        options.OutputDirectory.Should().Be("/tmp/requests");
        options.IndentJson.Should().BeFalse();
        options.FileNameFormat.Should().Be("{id}.json");
    }

    [Test]
    public void FileSystem_WithoutDirectory_ShouldUseDefaultDirectory()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var builder = services.AddCassy();

        builder.WriteTo.FileSystem();

        using var sp = services.BuildServiceProvider();
        var options = sp.GetRequiredService<FileProviderOptions>();

        options.OutputDirectory.Should().Be("./cassy-requests");
    }

    [Test]
    public void FileSystem_WithoutDirectory_ShouldApplyConfigureAction()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var builder = services.AddCassy();

        builder.WriteTo.FileSystem(opts =>
        {
            opts.OutputDirectory = "/custom";
            opts.IndentJson = false;
        });

        using var sp = services.BuildServiceProvider();
        var options = sp.GetRequiredService<FileProviderOptions>();

        options.OutputDirectory.Should().Be("/custom");
        options.IndentJson.Should().BeFalse();
    }

    [Test]
    public void FileSystem_ShouldReturnProviderBuilderForChaining()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var builder = services.AddCassy();

        var result = builder.WriteTo.FileSystem("/tmp/requests");

        result.Should().BeSameAs(builder.WriteTo);
    }

    [Test]
    public async Task FileSystem_WritesToEachConfiguredDirectory()
    {
        var root = Directory.CreateTempSubdirectory("cassy-multi-");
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
            services.AddCassy().WriteTo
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
            foreach (var writer in provider.GetServices<IRequestWriter>())
            {
                await writer.WriteAsync(request, CancellationToken.None);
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
