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
    private readonly SinkWriter _writer;
    private readonly ILogger<BackgroundRequestPipeline> _logger;
    private readonly MemoaPipelineOptions _options;
    private readonly CancellationTokenSource _cts = new();
    private readonly List<Task> _workers = [];

    public BackgroundRequestPipeline(
        IEnumerable<IRequestSink> sinks,
        IOptions<MemoaOptions> options,
        ILogger<BackgroundRequestPipeline> logger)
    {
        _logger = logger;
        _options = options.Value.Pipeline;

        _writer = new SinkWriter(sinks, logger, _options.MaxSinkRetries, _options.ShouldRetry);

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
            MemoaDiagnostics.ChannelQueueSize.Add(-1);
            RecordDrop(dropped, "full");
        });
    }

    public ValueTask SubmitAsync(RecordedRequest request, CancellationToken cancellationToken)
    {
        if (_channel.Writer.TryWrite(request))
        {
            MemoaDiagnostics.ChannelQueueSize.Add(1);
            return ValueTask.CompletedTask;
        }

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
            MemoaDiagnostics.ChannelQueueSize.Add(1);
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

        await _cts.CancelAsync().ConfigureAwait(false);
    }

    private async Task ProcessAsync(int workerId, CancellationToken cancellationToken)
    {
        _logger.LogDebug("Memoa background worker {WorkerId} started", workerId);

        try
        {
            await foreach (var request in _channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                MemoaDiagnostics.ChannelQueueSize.Add(-1);
                await _writer.WriteAsync(request, cancellationToken).ConfigureAwait(false);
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

    public void Dispose()
    {
        _cts.Dispose();
    }
}
