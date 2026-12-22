using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using Memoa.Replay.Authentication;
using Microsoft.Extensions.Logging;

namespace Memoa.Replay;

/// <summary>
/// Replays captured HTTP requests against a target server,
/// optionally reproducing the original timeline between requests.
/// </summary>
public sealed class RequestReplayer : IDisposable
{
    /// <summary>
    /// Custom header added to every replayed request to indicate it originated from the Memoa replay engine.
    /// </summary>
    public const string ReplayHeader = "X-Memoa-Replay";

    private static readonly HashSet<string> ExcludedHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        ReplayHeader, "Host", "Authorization", "Proxy-Authorization", "Cookie", "X-Api-Key",
        "Connection", "Keep-Alive", "Proxy-Connection", "TE", "Trailer", "Transfer-Encoding", "Upgrade"
    };

    private readonly HttpClient _httpClient;
    private readonly ReplayOptions _options;
    private readonly ILogger<RequestReplayer> _logger;
    private OAuthClientCredentialsProvider? _oauthProvider;
    private object? _oauthLock;

    public RequestReplayer(HttpClient httpClient, ReplayOptions options, ILogger<RequestReplayer> logger)
    {
        _httpClient = httpClient;
        _options = options;
        _logger = logger;
    }

    /// <summary>
    /// Replays all requests from the given source, respecting the configured timeline and parallelism options.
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
        var sorted = await CollectAndSortAsync(requests, _options.MaxRequests, _options.DeduplicateById, cancellationToken).ConfigureAwait(false);

        if (sorted.Count == 0)
        {
            return new ReplayResult(0, 0, 0);
        }

        return _options.Mode switch
        {
            TimelineMode.Relative => await ReplayRelativeAsync(sorted, onOutcome, cancellationToken).ConfigureAwait(false),
            _ => await ReplayParallelAsync(sorted, onOutcome, cancellationToken).ConfigureAwait(false)
        };
    }

    private async Task<ReplayResult> ReplayRelativeAsync(
        List<RecordedRequest> sorted,
        Action<ReplayOutcome>? onOutcome,
        CancellationToken cancellationToken)
    {
        var total = sorted.Count;
        var succeeded = 0;
        var failed = 0;

        for (var i = 0; i < sorted.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (i > 0)
            {
                var delta = sorted[i].CapturedAtUtc - sorted[i - 1].CapturedAtUtc;
                if (delta > TimeSpan.Zero)
                {
                    _logger.LogDebug("Timeline delay: {Delay}ms before request {RequestId}", delta.TotalMilliseconds, sorted[i].Id);
                    await Task.Delay(delta, cancellationToken).ConfigureAwait(false);
                }
            }

            var outcome = await ReplaySingleAsync(sorted[i], cancellationToken).ConfigureAwait(false);
            if (outcome.Success)
            {
                succeeded++;
            }
            else
            {
                failed++;
            }

            onOutcome?.Invoke(outcome);
        }

        return new ReplayResult(total, succeeded, failed);
    }

    private async Task<ReplayResult> ReplayParallelAsync(
        List<RecordedRequest> sorted,
        Action<ReplayOutcome>? onOutcome,
        CancellationToken cancellationToken)
    {
        var total = sorted.Count;
        var succeeded = 0;
        var failed = 0;

        var parallelOptions = new ParallelOptions
        {
            MaxDegreeOfParallelism = Math.Max(1, _options.Parallelism),
            CancellationToken = cancellationToken
        };

        // Parallel.ForEachAsync serializes MoveNextAsync across its bounded workers.
        // Pacing the source spaces dispatches without a trailing delay or a task per record.
        await Parallel.ForEachAsync(PaceAsync(sorted, _options.DelayMs, cancellationToken), parallelOptions, async (request, token) =>
        {
            var outcome = await ReplaySingleAsync(request, token).ConfigureAwait(false);
            if (outcome.Success)
            {
                Interlocked.Increment(ref succeeded);
            }
            else
            {
                Interlocked.Increment(ref failed);
            }

            onOutcome?.Invoke(outcome);
        }).ConfigureAwait(false);

        return new ReplayResult(total, succeeded, failed);
    }

    private static async IAsyncEnumerable<RecordedRequest> PaceAsync(
        List<RecordedRequest> requests, int delayMs,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        for (var index = 0; index < requests.Count; index++)
        {
            if (index > 0 && delayMs > 0)
            {
                await Task.Delay(delayMs, cancellationToken).ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();
            yield return requests[index];
        }
    }

    private async Task<ReplayOutcome> ReplaySingleAsync(RecordedRequest request, CancellationToken cancellationToken)
    {
        try
        {
            if (request.Body?.Truncated == true)
                return new ReplayOutcome(request, false, null, "Refusing to replay a truncated request body.");

            if (request.Body?.Redacted == true)
                return new ReplayOutcome(request, false, null, "Refusing to replay a redacted request body.");

            if (_options.CompareStatus && request.Response is null)
                return new ReplayOutcome(request, false, null, "Missing recorded response status.");

            using var message = BuildHttpRequestMessage(request);
            if (_options.DryRun)
            {
                _logger.LogInformation("[DRY-RUN] {Method} {Path}", request.Method, request.Path);
                return new ReplayOutcome(request, true, null, null);
            }


            await ApplyAuthenticationAsync(message, cancellationToken).ConfigureAwait(false);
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

    private HttpRequestMessage BuildHttpRequestMessage(RecordedRequest request)
    {
        var method = new HttpMethod(request.Method);
        var uri = $"{request.Path}{request.QueryString ?? ""}";
        if (!uri.StartsWith('/') || uri.StartsWith("//", StringComparison.Ordinal) || uri.StartsWith("/\\", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Replay requires a path relative to the configured target origin.");
        }
        var message = new HttpRequestMessage(method, uri);

        // Add replay indicator header
        message.Headers.TryAddWithoutValidation(ReplayHeader, "true");

        if (request.Headers is not null)
        {
            var connectionHeaders = request.Headers
                .Where(h => h.Key.Equals("Connection", StringComparison.OrdinalIgnoreCase))
                .SelectMany(h => h.Value)
                .SelectMany(value => value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var (key, values) in request.Headers)
            {
                if (key.StartsWith("Content-", StringComparison.OrdinalIgnoreCase) ||
                    ExcludedHeaders.Contains(key) || connectionHeaders.Contains(key) ||
                    key.Equals(_options.Authentication?.HeaderName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                message.Headers.TryAddWithoutValidation(key, values);
            }
        }

        if (request.Body is not null)
        {
            if (request.Body.Text is not null)
            {
                message.Content = new StringContent(request.Body.Text, Encoding.UTF8);
            }
            else if (request.Body.Base64Bytes is not null)
            {
                message.Content = new ByteArrayContent(Convert.FromBase64String(request.Body.Base64Bytes));
            }

            if (message.Content is not null && request.Body.ContentType is not null)
            {
                message.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(request.Body.ContentType);
            }
        }

        return message;
    }

    private async ValueTask ApplyAuthenticationAsync(HttpRequestMessage message, CancellationToken cancellationToken)
    {
        var auth = _options.Authentication;
        if (auth is null)
        {
            return;
        }

        // Priority 1: Explicit provider (highest precedence)
        if (auth.Provider is not null)
        {
            await auth.Provider.AuthenticateAsync(message, cancellationToken).ConfigureAwait(false);
        }
        // Priority 2: OAuth client credentials (auto-creates provider)
        else if (auth.OAuthClientCredentials is not null)
        {
            var provider = GetOrCreateOAuthProvider(auth.OAuthClientCredentials);
            await provider.AuthenticateAsync(message, cancellationToken).ConfigureAwait(false);
        }
        // Priority 3: Static bearer token
        else if (!string.IsNullOrEmpty(auth.BearerToken))
        {
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auth.BearerToken);
        }
        // Priority 4: Static header
        else if (!string.IsNullOrEmpty(auth.HeaderName) && !string.IsNullOrEmpty(auth.HeaderValue))
        {
            message.Headers.TryAddWithoutValidation(auth.HeaderName, auth.HeaderValue);
        }

        // Always invoke ConfigureRequest last (allows additional customization)
        auth.ConfigureRequest?.Invoke(message);
    }

    private OAuthClientCredentialsProvider GetOrCreateOAuthProvider(OAuthClientCredentialsOptions options)
    {
        return _oauthProvider ?? LazyInitializer.EnsureInitialized(ref _oauthProvider, ref _oauthLock,
            () => new OAuthClientCredentialsProvider(options, _httpClient));
    }

    private static async Task<List<RecordedRequest>> CollectAndSortAsync(
        IAsyncEnumerable<RecordedRequest> requests,
        int? maxRequests,
        bool deduplicate,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (maxRequests is < 0) throw new ArgumentOutOfRangeException(nameof(maxRequests));
        if (maxRequests == 0) return [];

        var list = new List<RecordedRequest>();
        var seen = deduplicate ? new HashSet<Guid>() : null;
        var remaining = maxRequests;

        await foreach (var request in requests.WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            if (seen is null || seen.Add(request.Id)) list.Add(request);
            if (--remaining == 0) break;
        }

        list.Sort((a, b) => a.CapturedAtUtc.CompareTo(b.CapturedAtUtc));
        return list;
    }

    public void Dispose()
    {
        _oauthProvider?.Dispose();
    }
}
