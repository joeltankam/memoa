using Azure.Storage.Blobs;
using FluentAssertions;
using Cassy.Providers.AzureBlobStorage;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace Cassy.Providers.AzureBlobStorage.Tests;

/// <summary>
/// Integration tests for <see cref="AzureBlobStorageProvider"/> using Azurite.
/// Requires Azurite running on default ports (10000 for blob).
/// </summary>
[TestFixture(TestOf = typeof(AzureBlobStorageProvider))]
[Category("Azurite")]
internal class AzureBlobStorageProviderTests
{
    private static string AzuriteConnectionString =>
        Environment.GetEnvironmentVariable("AZURITE_CONNECTION_STRING")
        ?? "DefaultEndpointsProtocol=http;AccountName=devstoreaccount1;AccountKey=Eby8vdM02xNOcqFlqUwJPLlmEtlCDXJ1OUzFT50uSRZ6IFsuFq2UVErCz4I6tq/K1SZFPTOtr/KBHBeksoGMGw==;BlobEndpoint=http://127.0.0.1:10000/devstoreaccount1;";

    private BlobContainerClient _containerClient = null!;
    private AzureBlobStorageProviderOptions _options = null!;
    private AzureBlobStorageProvider _sut = null!;

    [SetUp]
    public async Task SetUp()
    {
        _options = new AzureBlobStorageProviderOptions
        {
            ContainerName = $"test-{Guid.NewGuid():N}",
            CreateContainerIfNotExists = true
        };

        _containerClient = new BlobContainerClient(AzuriteConnectionString, _options.ContainerName);
        _sut = new AzureBlobStorageProvider(_containerClient, _options, NullLogger<AzureBlobStorageProvider>.Instance);

        await _containerClient.CreateIfNotExistsAsync();
    }

    [TearDown]
    public async Task TearDown()
    {
        await _containerClient.DeleteIfExistsAsync();
    }

    [Test]
    public async Task CancelledOperationsDoNotStartStorageWork()
    {
        var provider = _sut;
        var token = new CancellationToken(canceled: true);
        Func<Task> write = () => provider.WriteAsync(CreateRequest(), token).AsTask();
        await write.Should().ThrowAsync<OperationCanceledException>();
        await using var records = provider.ReadAsync(new RequestQuery(), token).GetAsyncEnumerator();
        Func<Task> read = () => records.MoveNextAsync().AsTask();
        await read.Should().ThrowAsync<OperationCanceledException>();
    }

    [Test]
    public async Task WriteAsync_ShouldCreateBlobWithExpectedName()
    {
        // Arrange
        var request = CreateRequest();

        // Act
        await _sut.WriteAsync(request, CancellationToken.None);

        // Assert
        var ts = request.CapturedAtUtc;
        var expectedName = $"{ts.Year:D4}/{ts.Month:D2}/{ts.Day:D2}/{ts.Hour:D2}/{request.Id}.json";
        var blobClient = _containerClient.GetBlobClient(expectedName);
        var exists = await blobClient.ExistsAsync();
        exists.Value.Should().BeTrue();
    }

    [Test]
    public async Task WriteAsync_ShouldApplyBlobPrefix()
    {
        // Arrange
        _options.BlobPrefix = "my-prefix";
        var request = CreateRequest();

        // Act
        await _sut.WriteAsync(request, CancellationToken.None);

        // Assert
        var ts = request.CapturedAtUtc;
        var expectedName = $"my-prefix/{ts.Year:D4}/{ts.Month:D2}/{ts.Day:D2}/{ts.Hour:D2}/{request.Id}.json";
        var blobClient = _containerClient.GetBlobClient(expectedName);
        var exists = await blobClient.ExistsAsync();
        exists.Value.Should().BeTrue();
    }

    [Test]
    public async Task ReadAsync_ShouldReturnWrittenRequests()
    {
        // Arrange
        var request = CreateRequest();
        await _sut.WriteAsync(request, CancellationToken.None);

        var query = new RequestQuery();

        // Act
        var results = new List<RecordedRequest>();
        await foreach (var r in _sut.ReadAsync(query, CancellationToken.None))
        {
            results.Add(r);
        }

        // Assert
        results.Should().ContainSingle();
        results[0].Id.Should().Be(request.Id);
        results[0].Method.Should().Be(request.Method);
        results[0].Path.Should().Be(request.Path);
    }

    [Test]
    public async Task ReadAsync_ShouldFilterByMethod()
    {
        // Arrange
        var getRequest = CreateRequest(method: "GET");
        var postRequest = CreateRequest(method: "POST");
        await _sut.WriteAsync(getRequest, CancellationToken.None);
        await _sut.WriteAsync(postRequest, CancellationToken.None);

        var query = new RequestQuery { Methods = ["POST"] };

        // Act
        var results = new List<RecordedRequest>();
        await foreach (var r in _sut.ReadAsync(query, CancellationToken.None))
        {
            results.Add(r);
        }

        // Assert
        results.Should().ContainSingle();
        results[0].Method.Should().Be("POST");
    }

    [Test]
    public async Task ReadAsync_ShouldFilterByTimeRange()
    {
        // Arrange
        var now = DateTimeOffset.UtcNow;
        var oldRequest = CreateRequest(capturedAt: now.AddHours(-2));
        var newRequest = CreateRequest(capturedAt: now);
        await _sut.WriteAsync(oldRequest, CancellationToken.None);
        await _sut.WriteAsync(newRequest, CancellationToken.None);

        var query = new RequestQuery { From = now.AddHours(-1) };

        // Act
        var results = new List<RecordedRequest>();
        await foreach (var r in _sut.ReadAsync(query, CancellationToken.None))
        {
            results.Add(r);
        }

        // Assert
        results.Should().ContainSingle();
        results[0].Id.Should().Be(newRequest.Id);
    }

    [Test]
    public async Task ReadAsync_IncludesLaterDaysAndAppliesTakeAfterFiltering()
    {
        var start = DateTimeOffset.UnixEpoch;
        await _sut.WriteAsync(CreateRequest(path: "/other", capturedAt: start), CancellationToken.None);
        await _sut.WriteAsync(CreateRequest(path: "/orders/1", capturedAt: start.AddDays(1)), CancellationToken.None);
        await _sut.WriteAsync(CreateRequest(path: "/orders/2", capturedAt: start.AddDays(2)), CancellationToken.None);
        var results = new List<string>();
        var query = new RequestQuery { From = start, PathPattern = "/orders/*", Take = 1 };
        await foreach (var record in _sut.ReadAsync(query, CancellationToken.None)) results.Add(record.Path);
        results.Should().Equal("/orders/1");
    }

    [Test]
    public async Task WriteAsync_ShouldOverwriteExistingBlob()
    {
        // Arrange
        var request = CreateRequest();
        await _sut.WriteAsync(request, CancellationToken.None);

        // Act — write again (same ID)
        var act = async () => await _sut.WriteAsync(request, CancellationToken.None);

        // Assert
        await act.Should().NotThrowAsync();
    }

    private static RecordedRequest CreateRequest(
        string method = "GET",
        string path = "/api/test",
        DateTimeOffset? capturedAt = null)
    {
        return new RecordedRequest
        {
            Id = Guid.NewGuid(),
            CapturedAtUtc = capturedAt ?? DateTimeOffset.UtcNow,
            Method = method,
            Scheme = "https",
            Host = "localhost",
            Path = path,
            Protocol = "HTTP/1.1"
        };
    }
}
