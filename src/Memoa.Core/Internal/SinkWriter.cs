using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace Memoa.Internal;

/// <summary>
/// Delivers a recording in registration order. Each sink gets a single
/// outcome and trace span, even when a background write needs several attempts.
/// </summary>
internal sealed class SinkWriter
{
    private const int MaxRetryDelayMs = 5_000;
    private readonly IRequestSink[] _sinks;
    private readonly ILogger _logger;
    private readonly int _maxRetries;
    private readonly Func<IRequestSink, Exception, bool> _shouldRetry;

    public SinkWriter(
        IEnumerable<IRequestSink> sinks,
        ILogger logger,
        int maxRetries = 0,
        Func<IRequestSink, Exception, bool>? shouldRetry = null)
    {
        if (maxRetries is < 0 or > 10)
        {
            throw new ArgumentOutOfRangeException(nameof(maxRetries), "MaxSinkRetries must be between zero and ten.");
        }

        _sinks = sinks.ToArray();
        _logger = logger;
        _maxRetries = maxRetries;
        _shouldRetry = shouldRetry ?? IsTransient;
    }

    public async ValueTask WriteAsync(RecordedRequest request, CancellationToken cancellationToken)
    {
        foreach (var sink in _sinks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var sinkType = sink.GetType().Name;
            using var activity = MemoaDiagnostics.ActivitySource.StartActivity("memoa.sink.write");
            activity?.SetTag("memoa.sink.type", sinkType);
            activity?.SetTag("memoa.request.id", request.Id.ToString());

            var started = Stopwatch.GetTimestamp();
            try
            {
                if (_maxRetries == 0)
                {
                    await sink.WriteAsync(request, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    await WriteWithRetriesAsync(sink, request, cancellationToken).ConfigureAwait(false);
                }

                var duration = Stopwatch.GetElapsedTime(started);
                MemoaDiagnostics.RequestsWritten.Add(1);
                MemoaDiagnostics.SinkWriteDuration.Record(duration.TotalMilliseconds,
                    new KeyValuePair<string, object?>("memoa.sink.type", sinkType));
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                // A sink's own timeout must not cancel delivery to later sinks.
                MemoaDiagnostics.RequestsFailed.Add(1);
                activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
                _logger.LogError(ex, "Failed to write request {RequestId} to sink {SinkType}", request.Id, sinkType);
            }
        }
    }

    private static bool IsTransient(IRequestSink sink, Exception error)
    {
        return error is IOException or TimeoutException or HttpRequestException { StatusCode: null }
            or TaskCanceledException { InnerException: TimeoutException };
    }

    private async ValueTask WriteWithRetriesAsync(IRequestSink sink, RecordedRequest request, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await sink.WriteAsync(request, cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (Exception ex) when (attempt < _maxRetries && !cancellationToken.IsCancellationRequested)
            {
                if (!_shouldRetry(sink, ex))
                {
                    throw;
                }

                // Exponential backoff with jitter prevents synchronized retries across workers.
                var ceilingMs = Math.Min(MaxRetryDelayMs, 100 << attempt);
                var delayMs = Random.Shared.Next(ceilingMs / 2, ceilingMs + 1);
                await Task.Delay(delayMs, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                MemoaDiagnostics.SinkRetries.Add(1,
                    new KeyValuePair<string, object?>("memoa.sink.type", sink.GetType().Name));
            }
        }
    }
}
