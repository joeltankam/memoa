using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using Cassy.Replay.Authentication;
using Microsoft.Extensions.Logging;

namespace Cassy.Replay;

/// <summary>
/// Replays captured HTTP requests against a target server,
/// optionally reproducing the original timeline between requests.
/// </summary>
public sealed class RequestReplayer : IDisposable
{
    /// <summary>
    /// Custom header added to every replayed request to indicate it originated from the Cassy replay engine.
    /// </summary>
    public const string ReplayHeader = "X-Cassy-Replay";

    private readonly HttpClient _httpClient;
    private readonly Uri? _target;
    private readonly ReplayOptions _options;
    private readonly ILogger<RequestReplayer> _logger;
    private OAuthClientCredentialsProvider? _oauthProvider;
    private object? _oauthLock;

    /// <summary>
    /// Creates a replayer using the caller's HTTP client. The caller retains ownership of the client.
    /// </summary>
    public RequestReplayer(HttpClient httpClient, ReplayOptions options, ILogger<RequestReplayer> logger)
    {
        options.Validate();
        var target = options.TargetBaseUrl ?? httpClient.BaseAddress?.AbsoluteUri;
        if (target is not null || !options.DryRun)
        {
            if (!ReplayHttp.TryOrigin(target, out var origin))
            {
                throw new ArgumentException("Live replay requires an HTTP(S) origin in TargetBaseUrl or HttpClient.BaseAddress.");
            }

            if (httpClient.BaseAddress is { } address && address.AbsoluteUri != origin.AbsoluteUri)
            {
                throw new ArgumentException("TargetBaseUrl must match HttpClient.BaseAddress.");
            }

            _target = origin;
        }

        _httpClient = httpClient;
        _options = options;
        _logger = logger;
    }

    /// <summary>
    /// Replays the selection in timestamp order. Equal timestamps preserve source order.
    /// With multiple workers, requests can complete in a different order.
    /// </summary>
    /// <param name="requests">An async stream of captured requests to replay.</param>
    /// <param name="onOutcome">Optional callback invoked after each request is replayed (or skipped in dry-run mode).</param>
    /// <param name="cancellationToken">A token to cancel the replay.</param>
    /// <returns>A summary of the replay session.</returns>
    public async Task<ReplayResult> ReplayAsync(
        IAsyncEnumerable<RecordedRequest> requests,
        Action<ReplayOutcome>? onOutcome,
        CancellationToken cancellationToken)
    {
        var selected = await CollectAndSortAsync(requests, _options.MaxRequests, _options.DeduplicateById, cancellationToken)
            .ConfigureAwait(false);
        if (selected.Count == 0)
        {
            return new ReplayResult(0, 0, 0);
        }

        var relative = _options.Mode == TimelineMode.Relative;
        var parallelOptions = new ParallelOptions
        {
            MaxDegreeOfParallelism = relative ? 1 : _options.Parallelism,
            CancellationToken = cancellationToken
        };

        // MoveNextAsync is serialized. With one worker a relative delay begins only
        // after the preceding response, while fixed delays pace concurrent dispatches.
        var failed = 0;
        var paced = PaceAsync(selected, relative, _options.DelayMs, cancellationToken);
        await Parallel.ForEachAsync(paced, parallelOptions, async (request, token) =>
        {
            var outcome = await ReplaySingleAsync(request, token).ConfigureAwait(false);
            if (!outcome.Success)
            {
                Interlocked.Increment(ref failed);
            }

            onOutcome?.Invoke(outcome);
        }).ConfigureAwait(false);

        return new ReplayResult(selected.Count, selected.Count - failed, failed);
    }

    public void Dispose()
    {
        _oauthProvider?.Dispose();
    }

    private static async Task<IReadOnlyList<RecordedRequest>> CollectAndSortAsync(
        IAsyncEnumerable<RecordedRequest> requests,
        int? maxRequests,
        bool deduplicate,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (maxRequests is < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxRequests));
        }

        if (maxRequests == 0)
        {
            return [];
        }

        var selected = new List<RecordedRequest>();
        var seen = deduplicate ? new HashSet<Guid>() : null;
        var ordered = true;
        var read = 0;
        await foreach (var request in requests.WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (seen is null || seen.Add(request.Id))
            {
                ordered = ordered && (selected.Count == 0 || selected[^1].CapturedAtUtc <= request.CapturedAtUtc);
                selected.Add(request);
            }

            // The read limit applies before deduplication and sorting.
            if (++read == maxRequests)
            {
                break;
            }
        }

        // Skip the extra sort and allocation for already chronological sources.
        // OrderBy is stable, so simultaneous captures retain their source order.
        return ordered ? selected : selected.OrderBy(static request => request.CapturedAtUtc).ToArray();
    }

    private async IAsyncEnumerable<RecordedRequest> PaceAsync(
        IReadOnlyList<RecordedRequest> requests,
        bool relative,
        int delayMs,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var fixedDelay = TimeSpan.FromMilliseconds(delayMs);
        for (var index = 0; index < requests.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var request = requests[index];
            if (index > 0)
            {
                var delay = relative ? request.CapturedAtUtc - requests[index - 1].CapturedAtUtc : fixedDelay;
                if (delay > TimeSpan.Zero)
                {
                    _logger.LogDebug("Timeline delay: {Delay}ms before request {RequestId}", delay.TotalMilliseconds, request.Id);
                    await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
                }
            }

            yield return request;
        }
    }

    private async Task<ReplayOutcome> ReplaySingleAsync(RecordedRequest request, CancellationToken cancellationToken)
    {
        try
        {
            using var message = new HttpRequestMessage();
            var error = ReplayRequestBuilder.Prepare(message, request, _options);
            if (error is not null)
            {
                return new ReplayOutcome(request, false, null, error);
            }

            if (_options.DryRun)
            {
                _logger.LogInformation("[DRY-RUN] {Method} {Path}", request.Method, request.Path);
                return new ReplayOutcome(request, true, null, null);
            }

            message.RequestUri = new Uri(_target!, message.RequestUri!);
            try
            {
                await ApplyAuthenticationAsync(message, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                // A custom provider or signing callback may include credentials in exception text.
                _logger.LogWarning("Replay target authentication failed ({FailureType})", ex.GetType().Name);
                return new ReplayOutcome(request, false, null, "Replay target authentication failed.");
            }
            using var response = await _httpClient.SendAsync(
                message, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);

            if (_options.CompareStatus && request.Response is { StatusCode: var expected } &&
                expected != (int)response.StatusCode)
            {
                return new ReplayOutcome(request, false, (int)response.StatusCode,
                    $"Expected HTTP {expected}, received HTTP {(int)response.StatusCode}.");
            }

            _logger.LogDebug("Replayed {Method} {Path} → {StatusCode}", request.Method, request.Path, (int)response.StatusCode);
            return new ReplayOutcome(request, true, (int)response.StatusCode, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Failed to replay {Method} {Path} ({RequestId})", request.Method, request.Path, request.Id);
            return new ReplayOutcome(request, false, null, ex.Message);
        }
    }

    private async ValueTask ApplyAuthenticationAsync(HttpRequestMessage message, CancellationToken cancellationToken)
    {
        var auth = _options.Authentication;
        if (auth is null)
        {
            return;
        }

        if (auth.Provider is not null)
        {
            await auth.Provider.AuthenticateAsync(message, cancellationToken).ConfigureAwait(false);
        }
        else if (auth.OAuthClientCredentials is not null)
        {
            var provider = GetOrCreateOAuthProvider(auth.OAuthClientCredentials);
            await provider.AuthenticateAsync(message, cancellationToken).ConfigureAwait(false);
        }
        else if (!string.IsNullOrEmpty(auth.BearerToken))
        {
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auth.BearerToken);
        }
        else if (!string.IsNullOrEmpty(auth.HeaderName) && !string.IsNullOrEmpty(auth.HeaderValue))
        {
            StaticHeaderProvider.SetHeader(message, auth.HeaderName, auth.HeaderValue);
        }

        auth.ConfigureRequest?.Invoke(message);
    }

    private OAuthClientCredentialsProvider GetOrCreateOAuthProvider(OAuthClientCredentialsOptions options)
    {
        return _oauthProvider ?? LazyInitializer.EnsureInitialized(ref _oauthProvider, ref _oauthLock,
            () => new OAuthClientCredentialsProvider(options, _httpClient));
    }
}
