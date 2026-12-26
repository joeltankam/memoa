using System.Runtime.CompilerServices;
using System.Text.Json;
using Azure.Storage.Blobs;
using Microsoft.Extensions.Logging;

namespace Cassy.Providers.AzureBlobStorage;

/// <summary>
/// Writes captured HTTP requests to Azure Blob Storage as JSON blobs.
/// </summary>
public sealed class AzureBlobStorageProvider : IRequestWriter, IRequestReader
{
    private readonly BlobContainerClient _containerClient;
    private readonly AzureBlobStorageProviderOptions _options;
    private readonly ILogger<AzureBlobStorageProvider> _logger;
    private bool _containerEnsured;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public AzureBlobStorageProvider(
        BlobContainerClient containerClient,
        AzureBlobStorageProviderOptions options,
        ILogger<AzureBlobStorageProvider> logger)
    {
        _containerClient = containerClient;
        _options = options;
        _logger = logger;
    }

    public async ValueTask WriteAsync(RecordedRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await EnsureContainerAsync(cancellationToken).ConfigureAwait(false);

        var blobName = FormatBlobName(request);
        var blobClient = _containerClient.GetBlobClient(blobName);

        var json = JsonSerializer.SerializeToUtf8Bytes(request, JsonOptions);
        using var stream = new MemoryStream(json);

        await blobClient.UploadAsync(stream, overwrite: true, cancellationToken).ConfigureAwait(false);

        _logger.LogDebug("Wrote captured request {RequestId} to blob {BlobName}", request.Id, blobName);
    }

    public IAsyncEnumerable<RecordedRequest> ReadAsync(RequestQuery query, CancellationToken cancellationToken) =>
        query.ApplyAsync(ReadRecordsAsync(cancellationToken), cancellationToken);

    private async IAsyncEnumerable<RecordedRequest> ReadRecordsAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var prefix = _options.BlobPrefix;

        await foreach (var blobItem in _containerClient.GetBlobsAsync(
            traits: Azure.Storage.Blobs.Models.BlobTraits.None,
            states: Azure.Storage.Blobs.Models.BlobStates.None,
            prefix: prefix,
            cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();
            RecordedRequest? request;
            try
            {
                var blobClient = _containerClient.GetBlobClient(blobItem.Name);
                var response = await blobClient.DownloadStreamingAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
                using var download = response.Value;
                request = await JsonSerializer.DeserializeAsync<RecordedRequest>(
                    download.Content, JsonOptions, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Failed to deserialize blob {BlobName}, skipping", blobItem.Name);
                continue;
            }

            if (request is null)
            {
                continue;
            }

            yield return request;
        }
    }

    private string FormatBlobName(RecordedRequest request)
    {
        var ts = request.CapturedAtUtc;
        var name = _options.BlobNameFormat
            .Replace("{year}", ts.Year.ToString("D4"), StringComparison.OrdinalIgnoreCase)
            .Replace("{month}", ts.Month.ToString("D2"), StringComparison.OrdinalIgnoreCase)
            .Replace("{day}", ts.Day.ToString("D2"), StringComparison.OrdinalIgnoreCase)
            .Replace("{hour}", ts.Hour.ToString("D2"), StringComparison.OrdinalIgnoreCase)
            .Replace("{id}", request.Id.ToString(), StringComparison.OrdinalIgnoreCase)
            .Replace("{method}", request.Method, StringComparison.OrdinalIgnoreCase);

        if (!string.IsNullOrEmpty(_options.BlobPrefix))
        {
            name = $"{_options.BlobPrefix.TrimEnd('/')}/{name}";
        }

        return name;
    }

    private async Task EnsureContainerAsync(CancellationToken cancellationToken)
    {
        if (_containerEnsured)
        {
            return;
        }

        if (_options.CreateContainerIfNotExists)
        {
            await _containerClient.CreateIfNotExistsAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        _containerEnsured = true;
    }
}
