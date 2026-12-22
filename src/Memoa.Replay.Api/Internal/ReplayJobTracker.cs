using Memoa.Replay;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Memoa.Replay.Api.Internal;

internal sealed class ReplayJobTracker
{
    private readonly object _gate = new();
    private readonly Dictionary<Guid, ReplayJobState> _jobs = new();
    private readonly CancellationToken _stopping;
    private readonly Queue<Guid> _completed = new();
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IRequestSource _requestSource;
    private readonly MemoaReplayApiOptions _options;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger<ReplayJobTracker> _logger;

    public ReplayJobTracker(
        IHttpClientFactory httpClientFactory,
        IRequestSource requestSource,
        MemoaReplayApiOptions options,
        ILoggerFactory loggerFactory,
        IHostApplicationLifetime? lifetime = null)
    {
        _stopping = lifetime?.ApplicationStopping ?? CancellationToken.None;
        _httpClientFactory = httpClientFactory;
        _requestSource = requestSource;
        _options = options;
        _loggerFactory = loggerFactory;
        _logger = loggerFactory.CreateLogger<ReplayJobTracker>();
    }

    public ReplayJobInfo? TryStartJob(ReplayRunRequest request)
    {
        ReplayJobState state;
        var initial = new ReplayJobInfo
        {
            JobId = Guid.NewGuid(),
            Status = "Running",
            StartedAtUtc = DateTimeOffset.UtcNow
        };

        // Reserve capacity before scheduling work. Completed jobs are retained
        // for inspection but never occupy an active slot.
        lock (_gate)
        {
            if (_jobs.Count - _completed.Count >= _options.MaxConcurrentJobs || _stopping.IsCancellationRequested)
                return null;

            state = new ReplayJobState(initial, _stopping);
            _jobs.Add(initial.JobId, state);
        }

        _ = Task.Run(() => ExecuteJobAsync(state, request));
        return initial;
    }

    public ReplayJobInfo? GetJob(Guid jobId)
    {
        lock (_gate)
        {
            return _jobs.TryGetValue(jobId, out var state) ? state.Snapshot : null;
        }
    }

    public bool CancelJob(Guid jobId)
    {
        ReplayJobState? state;
        lock (_gate)
        {
            if (!_jobs.TryGetValue(jobId, out state)) return false;
        }

        // Cancellation can invoke callbacks. Never run these under the registry lock.
        lock (state)
        {
            if (state.Snapshot.Status != "Running" || state.CancellationSource.IsCancellationRequested)
            {
                return false;
            }

            state.CancellationSource.Cancel();
            return true;
        }
    }

    private async Task ExecuteJobAsync(ReplayJobState state, ReplayRunRequest request)
    {
        var jobId = state.Snapshot.JobId;
        var cancellationToken = state.CancellationSource.Token;
        ReplayResult? result = null;
        var status = "Failed";
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var take = Math.Min(request.Take ?? _options.MaxRecords, _options.MaxRecords);
            var targetBaseUrl = _options.TargetBaseUrl;
            using var httpClient = _httpClientFactory.CreateClient("MemoaReplay");
            if (!string.IsNullOrEmpty(targetBaseUrl))
            {
                httpClient.BaseAddress = new Uri(targetBaseUrl);
            }

            var timelineMode = request.TimelineMode ?? _options.DefaultTimelineMode;
            var parallelism = Math.Min(request.Parallelism ?? 1, _options.MaxParallelism);

            var replayOptions = new ReplayOptions
            {
                Mode = timelineMode,
                MaxRequests = take,
                DeduplicateById = request.DeduplicateById,
                CompareStatus = request.CompareStatus,
                Parallelism = parallelism,
                DryRun = request.DryRun,
                TargetBaseUrl = targetBaseUrl,
                Authentication = _options.TargetAuthentication
            };

            var replayerLogger = _loggerFactory.CreateLogger<RequestReplayer>();
            using var replayer = new RequestReplayer(httpClient, replayOptions, replayerLogger);

            var query = new RequestQuery
            {
                From = request.From,
                To = request.To,
                PathPattern = request.PathPattern,
                Methods = request.Methods,
                Take = take
            };

            result = await replayer.ReplayAsync(
                _requestSource.ReadAsync(query, cancellationToken),
                onOutcome: null,
                cancellationToken).ConfigureAwait(false);

            status = "Completed";
            _logger.LogInformation("Replay job {JobId} completed: {Total} total, {Succeeded} succeeded, {Failed} failed",
                jobId, result.Total, result.Succeeded, result.Failed);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            status = "Cancelled";
            _logger.LogInformation("Replay job {JobId} was cancelled", jobId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Replay job {JobId} failed", jobId);
        }
        finally
        {
            Finish(state, status, result);
        }
    }

    private void Finish(ReplayJobState state, string status, ReplayResult? result = null)
    {
        var initial = state.Snapshot;
        lock (state)
        {
            var final = new ReplayJobInfo
            {
                JobId = initial.JobId,
                StartedAtUtc = initial.StartedAtUtc,
                CompletedAtUtc = DateTimeOffset.UtcNow,
                Status = status,
                Result = result
            };
            state.CancellationSource.Dispose();
            lock (_gate)
            {
                _completed.Enqueue(initial.JobId);
                while (_completed.Count > _options.CompletedJobLimit)
                {
                    _jobs.Remove(_completed.Dequeue());
                }
                state.Snapshot = final;
            }
        }
    }

    private sealed class ReplayJobState(ReplayJobInfo initial, CancellationToken stopping)
    {
        public ReplayJobInfo Snapshot { get; set; } = initial;
        public CancellationTokenSource CancellationSource { get; } = CancellationTokenSource.CreateLinkedTokenSource(stopping);
    }
}
