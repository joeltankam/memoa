using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Cassy.Replay.Authentication;

/// <summary>
/// Authentication provider that acquires OAuth 2.0 access tokens using the client credentials grant.
/// Tokens are cached in memory and refreshed automatically before expiry.
/// </summary>
public sealed class OAuthClientCredentialsProvider : IReplayAuthenticationProvider, IDisposable
{
    private const int MaxTokenResponseBytes = 64 * 1024;
    private readonly Uri _endpoint;
    private readonly TimeSpan _expiryBuffer;
    private readonly OAuthClientCredentialsOptions _options;
    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly SemaphoreSlim _semaphore = new(1, 1);

    // Readers outside the lock must see the token and its refresh time together.
    private volatile CachedToken? _cachedToken;

    public OAuthClientCredentialsProvider(OAuthClientCredentialsOptions options)
        : this(options, new HttpClient(ReplayHttp.CreateHandler()), ownsHttpClient: true)
    {
    }

    public OAuthClientCredentialsProvider(OAuthClientCredentialsOptions options, HttpClient httpClient)
        : this(options, httpClient, ownsHttpClient: false)
    {
    }

    private OAuthClientCredentialsProvider(OAuthClientCredentialsOptions options, HttpClient httpClient, bool ownsHttpClient)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(httpClient);

        options.Validate();
        _endpoint = new Uri(options.TokenEndpoint);
        _expiryBuffer = options.ExpiryBuffer;
        _options = options;
        _httpClient = httpClient;
        _ownsHttpClient = ownsHttpClient;
    }

    public async ValueTask AuthenticateAsync(HttpRequestMessage message, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var token = await GetTokenAsync(cancellationToken).ConfigureAwait(false);
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    private async Task<string> GetTokenAsync(CancellationToken cancellationToken)
    {
        if (_cachedToken is { IsCurrent: true } cached)
        {
            return cached.Value;
        }

        await _semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // Another worker may have refreshed while this one waited.
            if (_cachedToken is { IsCurrent: true } refreshed)
            {
                return refreshed.Value;
            }

            return await AcquireTokenAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _semaphore.Release();
        }
    }

    private async Task<string> AcquireTokenAsync(CancellationToken cancellationToken)
    {
        var parameters = new List<KeyValuePair<string, string>>
        {
            new("grant_type", "client_credentials"),
            new("client_id", _options.ClientId),
            new("client_secret", _options.ClientSecret)
        };

        if (!string.IsNullOrEmpty(_options.Scope))
        {
            parameters.Add(new("scope", _options.Scope));
        }

        if (!string.IsNullOrEmpty(_options.Resource))
        {
            parameters.Add(new("resource", _options.Resource));
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, _endpoint)
        {
            Content = new FormUrlEncodedContent(parameters)
        };

        // ResponseHeadersRead bypasses HttpClient's full-body buffering and body timeout.
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(_httpClient.Timeout);
        var started = DateTimeOffset.UtcNow;
        using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        if (response.Content.Headers.ContentLength > MaxTokenResponseBytes)
            throw new InvalidDataException("OAuth token response exceeds 64 KiB.");

        using var stream = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
        var bytes = new byte[MaxTokenResponseBytes + 1];
        var count = await stream.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false, deadline.Token)
            .ConfigureAwait(false);
        if (count > MaxTokenResponseBytes)
            throw new InvalidDataException("OAuth token response exceeds 64 KiB.");

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(bytes.AsMemory(0, count));
        }
        catch (JsonException)
        {
            throw new InvalidDataException("OAuth token response is not valid JSON.");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("access_token", out var token) || token.ValueKind != JsonValueKind.String ||
                token.GetString() is not { Length: > 0 } accessToken || accessToken.Any(c => c < '!' || c > '~'))
                throw new InvalidDataException("OAuth response requires a nonempty bearer access_token.");

            if (root.TryGetProperty("token_type", out var type) &&
                (type.ValueKind != JsonValueKind.String || !string.Equals(type.GetString(), "Bearer", StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("OAuth token_type must be Bearer.");

            if (!root.TryGetProperty("expires_in", out var expiry) ||
                expiry.ValueKind is not (JsonValueKind.Number or JsonValueKind.String) ||
                !int.TryParse(expiry.ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) ||
                seconds <= 0)
                throw new InvalidDataException("OAuth expires_in must be a positive integer in seconds.");

            var refreshAt = started.AddSeconds(seconds) - _expiryBuffer;
            if (refreshAt <= DateTimeOffset.UtcNow)
                throw new InvalidDataException("OAuth expires_in must exceed ExpiryBuffer and token acquisition time.");

            cancellationToken.ThrowIfCancellationRequested();
            _cachedToken = new CachedToken(accessToken, refreshAt);
            return accessToken;
        }
    }

    public void Dispose()
    {
        _semaphore.Dispose();
        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }
    }

    private sealed class CachedToken(string value, DateTimeOffset refreshAt)
    {
        public string Value { get; } = value;
        public bool IsCurrent => DateTimeOffset.UtcNow < refreshAt;
    }
}
