using System.Diagnostics;
using System.Threading.Channels;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Memoa.Internal;

/// <summary>
/// Pipeline that queues captured requests in a <see cref="Channel{T}"/> and writes them
/// to sinks via background workers, minimizing impact on request latency.
/// </summary>
internal sealed class BackgroundRequestPipeline : IRequestPipeline, IHostedService, IDisposable
{
    private readonly Channel<RecordedRequest> _channel;
    private readonly IEnumerable<IRequestSink> _sinks;
    private readonly ILogger<BackgroundRequestPipeline> _logger;
    private readonly MemoaPipelineOptions _options;
    private readonly CancellationTokenSource _cts = new();
    private readonly List<Task> _workers = [];

    public BackgroundRequestPipeline(
        IEnumerable<IRequestSink> sinks,
        IOptions<MemoaOptions> options,
        ILogger<BackgroundRequestPipeline> logger)
    {
        _sinks = sinks;
        _logger = logger;
        _options = options.Value.Pipeline;

        if (_options.MaxSinkRetries is < 0 or > 10)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "MaxSinkRetries must be between zero and ten.");
        }

        var channelOptions = new BoundedChannelOptions(_options.ChannelCapacity)
        {
            SingleWriter = false,
            SingleReader = _options.WorkerCount == 1,
            FullMode = _options.FullMode switch
            {
                ChannelFullMode.Wait => BoundedChannelFullMode.Wait,
                ChannelFullMode.DropOldest => BoundedChannelFullMode.DropOldest,
                ChannelFullMode.DropWrite => BoundedChannelFullMode.DropWrite,
                _ => BoundedChannelFullMode.DropWrite
            }
        };

        if (_options.EnqueueTimeout is { } timeout && (timeout < TimeSpan.Zero || timeout.TotalMilliseconds > int.MaxValue))
        {
            throw new ArgumentOutOfRangeException(nameof(options), "EnqueueTimeout must be between zero and Int32.MaxValue milliseconds.");
        }

        // TryWrite succeeds even when the channel discards an item. The callback
        // offsets the enqueue increment for both DropOldest and DropWrite.
        _channel = Channel.CreateBounded<RecordedRequest>(channelOptions, dropped =>
        {
#if NET7_0_OR_GREATER
            MemoaDiagnostics.ChannelQueueSize.Add(-1);
#endif
            RecordDrop(dropped, "full");
        });
    }

    public ValueTask SubmitAsync(RecordedRequest request, CancellationToken cancellationToken)
    {
        if (_channel.Writer.TryWrite(request))
        {
#if NET7_0_OR_GREATER
            MemoaDiagnostics.ChannelQueueSize.Add(1);
#endif
            return ValueTask.CompletedTask;
        }

        // If TryWrite failed and mode is Wait, use async write
        if (_options.FullMode == ChannelFullMode.Wait)
        {
            return WriteWithWaitAsync(request, cancellationToken);
        }

        RecordDrop(request, "closed");
        return ValueTask.CompletedTask;
    }

    private async ValueTask WriteWithWaitAsync(RecordedRequest request, CancellationToken cancellationToken)
    {
        using var deadline = _options.EnqueueTimeout.HasValue
            ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)
            : null;
        if (_options.EnqueueTimeout is { } timeout)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (timeout == TimeSpan.Zero)
            {
                RecordDrop(request, "timeout");
                return;
            }

            deadline!.CancelAfter(timeout);
        }

        try
        {
            await _channel.Writer.WriteAsync(request, deadline?.Token ?? cancellationToken).ConfigureAwait(false);
#if NET7_0_OR_GREATER
            MemoaDiagnostics.ChannelQueueSize.Add(1);
#endif
        }
        catch (OperationCanceledException) when (deadline?.IsCancellationRequested == true && !cancellationToken.IsCancellationRequested)
        {
            RecordDrop(request, "timeout");
        }
        catch (ChannelClosedException)
        {
            RecordDrop(request, "closed");
        }
    }

    private void RecordDrop(RecordedRequest request, string reason)
    {
        MemoaDiagnostics.RequestsDropped.Add(1, new KeyValuePair<string, object?>("memoa.drop.reason", reason));
        _logger.LogDebug("Dropped captured request {RequestId} ({Reason})", request.Id, reason);
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        var workerCount = Math.Max(1, _options.WorkerCount);

        _logger.LogInformation("Starting {WorkerCount} Memoa background pipeline worker(s)", workerCount);

        for (var i = 0; i < workerCount; i++)
        {
            var workerId = i;
            _workers.Add(Task.Run(() => ProcessAsync(workerId, _cts.Token), _cts.Token));
        }

        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("Stopping Memoa background pipeline, draining channel...");

        _channel.Writer.TryComplete();

        using var timeoutCts = new CancellationTokenSource(_options.ShutdownTimeout);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

        try
        {
            await Task.WhenAll(_workers).WaitAsync(linkedCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            _logger.LogWarning("Memoa background pipeline shutdown timed out after {Timeout}", _options.ShutdownTimeout);
        }

#if NET8_0_OR_GREATER
        await _cts.CancelAsync().ConfigureAwait(false);
#else
        _cts.Cancel();
#endif
    }

    private async Task ProcessAsync(int workerId, CancellationToken cancellationToken)
    {
        _logger.LogDebug("Memoa background worker {WorkerId} started", workerId);

        try
        {
            await foreach (var request in _channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
#if NET7_0_OR_GREATER
                MemoaDiagnostics.ChannelQueueSize.Add(-1);
#endif
                await WriteSinksAsync(request, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Expected during shutdown
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Memoa background worker {WorkerId} crashed", workerId);
        }

        _logger.LogDebug("Memoa background worker {WorkerId} stopped", workerId);
    }

    private async Task WriteSinksAsync(RecordedRequest request, CancellationToken cancellationToken)
    {
        foreach (var sink in _sinks)
        {
            using var activity = MemoaDiagnostics.ActivitySource.StartActivity("memoa.sink.write");
            activity?.SetTag("memoa.sink.type", sink.GetType().Name);
            activity?.SetTag("memoa.request.id", request.Id.ToString());

            var sw = Stopwatch.StartNew();
            try
            {
                if (_options.MaxSinkRetries == 0)
                {
                    await sink.WriteAsync(request, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    await WriteWithRetriesAsync(sink, request, cancellationToken).ConfigureAwait(false);
                }
                sw.Stop();

                MemoaDiagnostics.RequestsWritten.Add(1);
                MemoaDiagnostics.SinkWriteDuration.Record(sw.Elapsed.TotalMilliseconds,
                    new KeyValuePair<string, object?>("memoa.sink.type", sink.GetType().Name));
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                sw.Stop();
                MemoaDiagnostics.RequestsFailed.Add(1);
                activity?.SetStatus(ActivityStatusCode.Error, ex.Message);

                _logger.LogError(ex, "Failed to write request {RequestId} to sink {SinkType}",
                    request.Id, sink.GetType().Name);
            }
        }
    }

    private async ValueTask WriteWithRetriesAsync(IRequestSink sink, RecordedRequest request, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await sink.WriteAsync(request, cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (Exception ex) when (attempt < _options.MaxSinkRetries && !cancellationToken.IsCancellationRequested)
            {
                var transient = _options.ShouldRetry?.Invoke(sink, ex)
                    ?? (ex is IOException or TimeoutException or HttpRequestException { StatusCode: null }
                        or TaskCanceledException { InnerException: TimeoutException });
                if (!transient) throw;

                // Exponential backoff with jitter prevents synchronized retries across workers.
                var ceilingMs = Math.Min(5000, 100 << attempt);
                var delayMs = Random.Shared.Next(ceilingMs / 2, ceilingMs + 1);
                await Task.Delay(delayMs, cancellationToken).ConfigureAwait(false);
                MemoaDiagnostics.SinkRetries.Add(1,
                    new KeyValuePair<string, object?>("memoa.sink.type", sink.GetType().Name));
            }
        }
    }

    public void Dispose()
    {
        _cts.Dispose();
    }
}
