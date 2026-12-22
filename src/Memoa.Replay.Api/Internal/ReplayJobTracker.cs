using System.Collections.Concurrent;
using Memoa.Replay;
using Microsoft.Extensions.Logging;

namespace Memoa.Replay.Api.Internal;

internal sealed class ReplayJobTracker
{
    private readonly ConcurrentDictionary<Guid, ReplayJobState> _jobs = new();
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
        ILoggerFactory loggerFactory)
    {
        _httpClientFactory = httpClientFactory;
        _requestSource = requestSource;
        _options = options;
        _loggerFactory = loggerFactory;
        _logger = loggerFactory.CreateLogger<ReplayJobTracker>();
    }

    public ReplayJobInfo StartJob(ReplayRunRequest request)
    {
        var initial = new ReplayJobInfo
        {
            JobId = Guid.NewGuid(),
            Status = "Running",
            StartedAtUtc = DateTimeOffset.UtcNow
        };
        var state = new ReplayJobState(initial);
        _jobs[initial.JobId] = state;
        _ = Task.Run(() => ExecuteJobAsync(state, request));
        return initial;
    }

    public ReplayJobInfo? GetJob(Guid jobId) =>
        _jobs.TryGetValue(jobId, out var state) ? state.Snapshot : null;

    public bool CancelJob(Guid jobId)
    {
        if (!_jobs.TryGetValue(jobId, out var state))
        {
            return false;
        }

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
        try
        {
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
                MaxRequests = request.Take,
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
                Take = request.Take
            };

            var result = await replayer.ReplayAsync(
                _requestSource.ReadAsync(query, cancellationToken),
                onOutcome: null,
                cancellationToken).ConfigureAwait(false);

            Finish(state, "Completed", result);
            _logger.LogInformation("Replay job {JobId} completed: {Total} total, {Succeeded} succeeded, {Failed} failed",
                jobId, result.Total, result.Succeeded, result.Failed);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            Finish(state, "Cancelled");
            _logger.LogInformation("Replay job {JobId} was cancelled", jobId);
        }
        catch (Exception ex)
        {
            Finish(state, "Failed");
            _logger.LogError(ex, "Replay job {JobId} failed", jobId);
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
            lock (_completed)
            {
                _completed.Enqueue(initial.JobId);
                while (_completed.Count > _options.CompletedJobLimit)
                {
                    _jobs.TryRemove(_completed.Dequeue(), out _);
                }
                state.Snapshot = final;
            }
        }
    }

    private sealed class ReplayJobState(ReplayJobInfo initial)
    {
        public volatile ReplayJobInfo Snapshot = initial;
        public CancellationTokenSource CancellationSource { get; } = new();
    }
}
