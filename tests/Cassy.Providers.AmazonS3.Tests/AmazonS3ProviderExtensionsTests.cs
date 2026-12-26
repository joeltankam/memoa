using Amazon.S3;
using Amazon.S3.Model;
using FluentAssertions;
using Cassy.Providers.AmazonS3;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using NUnit.Framework;

namespace Cassy.Providers.AmazonS3.Tests;

[TestFixture(TestOf = typeof(AmazonS3ProviderExtensions))]
internal class AmazonS3ProviderExtensionsTests
{
    [Test]
    public void AmazonS3_ShouldRegisterProviderAsRequestWriter()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var builder = services.AddCassy();

        services.AddSingleton<IAmazonS3>(Mock.Of<IAmazonS3>());

        builder.WriteTo.AmazonS3(opts =>
        {
            opts.BucketName = "test-bucket";
        });

        using var sp = services.BuildServiceProvider();
        var writers = sp.GetServices<IRequestWriter>().ToList();

        writers.Should().ContainSingle();
        writers[0].Should().BeOfType<AmazonS3Provider>();
    }

    [Test]
    public void AmazonS3_ShouldApplyConfigureAction()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IAmazonS3>(Mock.Of<IAmazonS3>());
        var builder = services.AddCassy();

        builder.WriteTo.AmazonS3(opts =>
        {
            opts.BucketName = "my-bucket";
            opts.KeyPrefix = "prefix";
            opts.CreateBucketIfNotExists = false;
        });

        using var sp = services.BuildServiceProvider();
        var options = sp.GetRequiredService<AmazonS3ProviderOptions>();

        options.BucketName.Should().Be("my-bucket");
        options.KeyPrefix.Should().Be("prefix");
        options.CreateBucketIfNotExists.Should().BeFalse();
    }

    [Test]
    public void AmazonS3_ShouldNotReplaceExistingIAmazonS3Registration()
    {
        var services = new ServiceCollection();
        services.AddLogging();

        var existingMock = new Mock<IAmazonS3>(MockBehavior.Strict);
        services.AddSingleton(existingMock.Object);

        var builder = services.AddCassy();

        builder.WriteTo.AmazonS3(opts => opts.BucketName = "bucket");

        using var sp = services.BuildServiceProvider();
        var resolvedS3 = sp.GetRequiredService<IAmazonS3>();

        resolvedS3.Should().BeSameAs(existingMock.Object);
    }

    [Test]
    public void AmazonS3_ShouldReturnProviderBuilderForChaining()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IAmazonS3>(Mock.Of<IAmazonS3>());
        var builder = services.AddCassy();

        var result = builder.WriteTo.AmazonS3(opts => opts.BucketName = "bucket");

        result.Should().BeSameAs(builder.WriteTo);
    }

    [Test]
    public async Task AmazonS3_MultipleBucketsShareOnlyTheHostClient()
    {
        var client = new Mock<IAmazonS3>(MockBehavior.Strict);
        var buckets = new List<string>();
        client.Setup(s => s.PutObjectAsync(It.IsAny<PutObjectRequest>(), It.IsAny<CancellationToken>()))
            .Callback<PutObjectRequest, CancellationToken>((put, _) => buckets.Add(put.BucketName))
            .ReturnsAsync(new PutObjectResponse());
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["BucketName"] = "second",
            ["CreateBucketIfNotExists"] = "false"
        }).Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(client.Object);
        services.AddCassy().WriteTo.AmazonS3(options =>
        {
            options.BucketName = "first";
            options.CreateBucketIfNotExists = false;
        }).AmazonS3(configuration);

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

        buckets.Should().Equal("first", "second");
        client.Verify(s => s.Dispose(), Times.Never);
    }

    [Test]
    public void AmazonS3_RegistersDistinctOwnedClientsForDifferentEndpoints()
    {
        var services = new ServiceCollection();
        services.AddCassy().WriteTo
            .AmazonS3(options => options.Region = "us-east-1")
            .AmazonS3(options => options.Region = "eu-west-1");

        // Inspect the descriptors without requesting AWS credentials or starting an SDK client.
        var clients = services.Where(d => d.ServiceType == typeof(IAmazonS3)).ToList();
        clients.Should().HaveCount(2);
        clients[0].IsKeyedService.Should().BeFalse();
        clients[1].IsKeyedService.Should().BeTrue();
        clients.Should().OnlyContain(d => d.Lifetime == ServiceLifetime.Singleton);
    }
}
