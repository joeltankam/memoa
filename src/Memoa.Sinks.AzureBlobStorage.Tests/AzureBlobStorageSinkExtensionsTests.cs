using Azure.Storage.Blobs;
using FluentAssertions;
using Memoa.Sinks.AzureBlobStorage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using NUnit.Framework;

namespace Memoa.Sinks.AzureBlobStorage.Tests;

[TestFixture(TestOf = typeof(AzureBlobStorageSinkExtensions))]
internal class AzureBlobStorageSinkExtensionsTests
{
    [TestCase("")]
    [TestCase(" ")]
    public void AzureBlobStorage_RejectsAnEmptyExplicitConnectionString(string connection)
    {
        var services = new ServiceCollection();
        var builder = services.AddMemoa();

        Action register = () => builder.WriteTo.AzureBlobStorage(connection);

        register.Should().Throw<ArgumentException>();
    }

    [Test]
    public void AzureBlobStorage_ShouldRegisterSinkWithConnectionString()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var builder = services.AddMemoa();

        builder.WriteTo.AzureBlobStorage("UseDevelopmentStorage=true");

        using var sp = services.BuildServiceProvider();

        var sinks = sp.GetServices<IRequestSink>().ToList();
        sinks.Should().ContainSingle();
        sinks[0].Should().BeOfType<AzureBlobStorageSink>();
    }

    [Test]
    public void AzureBlobStorage_ShouldApplyCustomOptions()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var builder = services.AddMemoa();

        builder.WriteTo.AzureBlobStorage("UseDevelopmentStorage=true", opts =>
        {
            opts.ContainerName = "custom-container";
            opts.BlobPrefix = "prefix";
        });

        using var sp = services.BuildServiceProvider();

        var options = sp.GetRequiredService<AzureBlobStorageSinkOptions>();
        options.ContainerName.Should().Be("custom-container");
        options.BlobPrefix.Should().Be("prefix");
    }

    [Test]
    public async Task AzureBlobStorage_MultipleSinksKeepTheirContainerAndPrefix()
    {
        var service = new Mock<BlobServiceClient>(MockBehavior.Strict);
        var first = new Mock<BlobContainerClient>(MockBehavior.Strict);
        var second = new Mock<BlobContainerClient>(MockBehavior.Strict);
        service.Setup(s => s.GetBlobContainerClient("first")).Returns(first.Object);
        service.Setup(s => s.GetBlobContainerClient("second")).Returns(second.Object);
        first.Setup(c => c.GetBlobClient("a/test.json")).Returns(Mock.Of<BlobClient>());
        second.Setup(c => c.GetBlobClient("b/test.json")).Returns(Mock.Of<BlobClient>());
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ContainerName"] = "second",
            ["BlobPrefix"] = "b",
            ["BlobNameFormat"] = "test.json",
            ["CreateContainerIfNotExists"] = "false"
        }).Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(service.Object);
        services.AddMemoa().WriteTo.AzureBlobStorage(options =>
        {
            options.ContainerName = "first";
            options.BlobPrefix = "a";
            options.BlobNameFormat = "test.json";
            options.CreateContainerIfNotExists = false;
        }).AzureBlobStorage(configuration);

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

        provider.GetServices<BlobContainerClient>().Should().Equal(first.Object, second.Object);
        first.Verify(c => c.GetBlobClient("a/test.json"), Times.Once);
        second.Verify(c => c.GetBlobClient("b/test.json"), Times.Once);
        service.Verify(s => s.GetBlobContainerClient("first"), Times.Once);
        service.Verify(s => s.GetBlobContainerClient("second"), Times.Once);
    }
}
