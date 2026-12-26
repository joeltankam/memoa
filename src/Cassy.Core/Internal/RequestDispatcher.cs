using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace Cassy.Internal;

/// <summary>
/// Delivers a recording in registration order. Each writer gets a single
/// outcome and trace span, even when a background write needs several attempts.
/// </summary>
internal sealed class RequestDispatcher
{
    private const int MaxRetryDelayMs = 5_000;
    private readonly IRequestWriter[] _writers;
    private readonly ILogger _logger;
    private readonly int _maxRetries;
    private readonly Func<IRequestWriter, Exception, bool> _shouldRetry;

    public RequestDispatcher(
        IEnumerable<IRequestWriter> writers,
        ILogger logger,
        int maxRetries = 0,
        Func<IRequestWriter, Exception, bool>? shouldRetry = null)
    {
        if (maxRetries is < 0 or > 10)
        {
            throw new ArgumentOutOfRangeException(nameof(maxRetries), "MaxProviderRetries must be between zero and ten.");
        }

        _writers = writers.ToArray();
        _logger = logger;
        _maxRetries = maxRetries;
        _shouldRetry = shouldRetry ?? IsTransient;
    }

    public async ValueTask WriteAsync(RecordedRequest request, CancellationToken cancellationToken)
    {
        foreach (var writer in _writers)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var providerType = writer.GetType().Name;
            using var activity = CassyDiagnostics.ActivitySource.StartActivity("cassy.provider.write");
            activity?.SetTag("cassy.provider.type", providerType);
            activity?.SetTag("cassy.request.id", request.Id.ToString());

            var started = Stopwatch.GetTimestamp();
            try
            {
                if (_maxRetries == 0)
                {
                    await writer.WriteAsync(request, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    await WriteWithRetriesAsync(writer, request, cancellationToken).ConfigureAwait(false);
                }

                var duration = Stopwatch.GetElapsedTime(started);
                CassyDiagnostics.RequestsWritten.Add(1);
                CassyDiagnostics.ProviderWriteDuration.Record(duration.TotalMilliseconds,
                    new KeyValuePair<string, object?>("cassy.provider.type", providerType));
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                // A writer's own timeout must not cancel delivery to later writers.
                CassyDiagnostics.RequestsFailed.Add(1);
                activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
                _logger.LogError(ex, "Failed to write request {RequestId} to provider {ProviderType}", request.Id, providerType);
            }
        }
    }

    private static bool IsTransient(IRequestWriter writer, Exception error)
    {
        return error is IOException or TimeoutException or HttpRequestException { StatusCode: null }
            or TaskCanceledException { InnerException: TimeoutException };
    }

    private async ValueTask WriteWithRetriesAsync(IRequestWriter writer, RecordedRequest request, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await writer.WriteAsync(request, cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (Exception ex) when (attempt < _maxRetries && !cancellationToken.IsCancellationRequested)
            {
                if (!_shouldRetry(writer, ex))
                {
                    throw;
                }

                // Exponential backoff with jitter prevents synchronized retries across workers.
                var ceilingMs = Math.Min(MaxRetryDelayMs, 100 << attempt);
                var delayMs = Random.Shared.Next(ceilingMs / 2, ceilingMs + 1);
                await Task.Delay(delayMs, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                CassyDiagnostics.ProviderRetries.Add(1,
                    new KeyValuePair<string, object?>("cassy.provider.type", writer.GetType().Name));
            }
        }
    }
}
