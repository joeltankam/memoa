using System.Runtime.CompilerServices;
using System.Text.Json;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Logging;

namespace Cassy.Providers.AmazonS3;

/// <summary>
/// Writes captured HTTP requests to Amazon S3 as JSON objects.
/// </summary>
public sealed class AmazonS3Provider : IRequestWriter, IRequestReader
{
    private readonly IAmazonS3 _s3Client;
    private readonly AmazonS3ProviderOptions _options;
    private readonly ILogger<AmazonS3Provider> _logger;
    private bool _bucketEnsured;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static readonly JsonSerializerOptions ReadJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public AmazonS3Provider(IAmazonS3 s3Client, AmazonS3ProviderOptions options, ILogger<AmazonS3Provider> logger)
    {
        _s3Client = s3Client;
        _options = options;
        _logger = logger;
    }

    public async ValueTask WriteAsync(RecordedRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await EnsureBucketAsync(cancellationToken).ConfigureAwait(false);

        var key = FormatKey(request);
        var json = JsonSerializer.SerializeToUtf8Bytes(request, JsonOptions);

        using var stream = new MemoryStream(json);
        var putRequest = new PutObjectRequest
        {
            BucketName = _options.BucketName,
            Key = key,
            InputStream = stream,
            ContentType = "application/json"
        };

        await _s3Client.PutObjectAsync(putRequest, cancellationToken).ConfigureAwait(false);

        _logger.LogDebug("Wrote captured request {RequestId} to S3 key {Key}", request.Id, key);
    }

    public IAsyncEnumerable<RecordedRequest> ReadAsync(RequestQuery query, CancellationToken cancellationToken) =>
        query.ApplyAsync(ReadRecordsAsync(cancellationToken), cancellationToken);

    private async IAsyncEnumerable<RecordedRequest> ReadRecordsAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var prefix = _options.KeyPrefix;
        string? continuationToken = null;

        do
        {
            var listRequest = new ListObjectsV2Request
            {
                BucketName = _options.BucketName,
                Prefix = prefix,
                ContinuationToken = continuationToken
            };

            var listResponse = await _s3Client.ListObjectsV2Async(listRequest, cancellationToken).ConfigureAwait(false);

            foreach (var s3Object in listResponse.S3Objects)
            {
                cancellationToken.ThrowIfCancellationRequested();

                RecordedRequest? request;
                try
                {
                    var getRequest = new GetObjectRequest
                    {
                        BucketName = _options.BucketName,
                        Key = s3Object.Key
                    };

                    using var response = await _s3Client.GetObjectAsync(getRequest, cancellationToken).ConfigureAwait(false);
                    using var responseStream = response.ResponseStream;
                    request = await JsonSerializer.DeserializeAsync<RecordedRequest>(
                        responseStream, ReadJsonOptions, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogWarning(ex, "Failed to read S3 object {Key}, skipping", s3Object.Key);
                    continue;
                }

                if (request is null)
                {
                    continue;
                }

                yield return request;
            }

            continuationToken = listResponse.IsTruncated == true ? listResponse.NextContinuationToken : null;
        }
        while (continuationToken is not null);
    }

    private string FormatKey(RecordedRequest request)
    {
        var ts = request.CapturedAtUtc;
        var key = _options.KeyFormat
            .Replace("{year}", ts.Year.ToString("D4"), StringComparison.OrdinalIgnoreCase)
            .Replace("{month}", ts.Month.ToString("D2"), StringComparison.OrdinalIgnoreCase)
            .Replace("{day}", ts.Day.ToString("D2"), StringComparison.OrdinalIgnoreCase)
            .Replace("{hour}", ts.Hour.ToString("D2"), StringComparison.OrdinalIgnoreCase)
            .Replace("{id}", request.Id.ToString(), StringComparison.OrdinalIgnoreCase)
            .Replace("{method}", request.Method, StringComparison.OrdinalIgnoreCase);

        if (!string.IsNullOrEmpty(_options.KeyPrefix))
        {
            key = $"{_options.KeyPrefix.TrimEnd('/')}/{key}";
        }

        return key;
    }

    private async Task EnsureBucketAsync(CancellationToken cancellationToken)
    {
        if (_bucketEnsured)
        {
            return;
        }

        if (_options.CreateBucketIfNotExists)
        {
            try
            {
                await _s3Client.PutBucketAsync(new PutBucketRequest
                {
                    BucketName = _options.BucketName
                }, cancellationToken).ConfigureAwait(false);
            }
            catch (AmazonS3Exception ex) when (
                ex.ErrorCode == "BucketAlreadyOwnedByYou" ||
                ex.ErrorCode == "BucketAlreadyExists")
            {
                // Bucket already exists, that's fine
            }
        }

        _bucketEnsured = true;
    }
}
