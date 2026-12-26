using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace Cassy.Providers.Redis;

/// <summary>
/// Writes captured HTTP requests to a Redis Stream.
/// </summary>
public sealed class RedisProvider : IRequestWriter, IRequestReader
{
    private readonly IConnectionMultiplexer _redis;
    private readonly RedisProviderOptions _options;
    private readonly ILogger<RedisProvider> _logger;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static readonly JsonSerializerOptions ReadJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public RedisProvider(IConnectionMultiplexer redis, RedisProviderOptions options, ILogger<RedisProvider> logger)
    {
        _redis = redis;
        _options = options;
        _logger = logger;
    }

    public async ValueTask WriteAsync(RecordedRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var db = _redis.GetDatabase(_options.Database);
        var streamKey = GetStreamKey();

        var json = JsonSerializer.Serialize(request, JsonOptions);

        var entries = new NameValueEntry[]
        {
            new("id", request.Id.ToString()),
            new("timestamp", request.CapturedAtUtc.ToUnixTimeMilliseconds().ToString()),
            new("method", request.Method),
            new("path", request.Path),
            new("data", json)
        };

        // StackExchange.Redis cannot retract an issued command. Stop waiting on cancellation.
        cancellationToken.ThrowIfCancellationRequested();
        var write = _options.MaxLength is int limit
            ? db.StreamAddAsync(streamKey, entries, maxLength: limit, useApproximateMaxLength: true)
            : db.StreamAddAsync(streamKey, entries);
        await write.WaitAsync(cancellationToken).ConfigureAwait(false);

        _logger.LogDebug("Wrote captured request {RequestId} to Redis stream {StreamKey}", request.Id, streamKey);
    }

    public IAsyncEnumerable<RecordedRequest> ReadAsync(RequestQuery query, CancellationToken cancellationToken) =>
        query.ApplyAsync(ReadRecordsAsync(cancellationToken), cancellationToken);

    private async IAsyncEnumerable<RecordedRequest> ReadRecordsAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var db = _redis.GetDatabase(_options.Database);
        var streamKey = GetStreamKey();

        // Stream IDs reflect persistence time. Filter by the capture timestamp in
        // the payload, including records that spent time in a background queue.
        const int pageSize = 128;
        RedisValue startId = "-";
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var entries = await db.StreamRangeAsync(streamKey, startId, "+", pageSize)
                .WaitAsync(cancellationToken).ConfigureAwait(false);
            if (entries is not { Length: > 0 }) yield break;

            foreach (var entry in entries)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var dataField = Array.Find(entry.Values, v => v.Name == "data");
                if (dataField.Value.IsNullOrEmpty)
                {
                    continue;
                }

                RecordedRequest? request;
                try
                {
                    request = JsonSerializer.Deserialize<RecordedRequest>(dataField.Value.ToString(), ReadJsonOptions);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogWarning(ex, "Failed to deserialize Redis stream entry {EntryId}, skipping", entry.Id);
                    continue;
                }

                if (request is null)
                {
                    continue;
                }

                yield return request;
            }

            if (entries.Length < pageSize) yield break;
            startId = $"({entries[^1].Id}";
        }
    }

    private string GetStreamKey()
    {
        if (string.IsNullOrEmpty(_options.KeyPrefix))
        {
            return _options.StreamKey;
        }

        return $"{_options.KeyPrefix}:{_options.StreamKey}";
    }
}
