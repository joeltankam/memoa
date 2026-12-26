using Cassy.Replay.Authentication;

namespace Cassy.Replay;

/// <summary>
/// Authentication configuration for the replay target.
/// </summary>
public sealed class ReplayAuthentication
{
    /// <summary>
    /// Dynamic authentication provider that is invoked for each outgoing request.
    /// </summary>
    public IReplayAuthenticationProvider? Provider { get; set; }

    /// <summary>
    /// Bearer token to send in the <c>Authorization: Bearer {token}</c> header.
    /// Mutually exclusive with <see cref="HeaderName"/>/<see cref="HeaderValue"/>.
    /// </summary>
    public string? BearerToken { get; set; }

    /// <summary>
    /// Custom authentication header name (e.g., <c>"Authorization"</c>, <c>"X-Api-Key"</c>).
    /// Used together with <see cref="HeaderValue"/>.
    /// </summary>
    public string? HeaderName { get; set; }

    /// <summary>
    /// Custom authentication header value (e.g., <c>"Basic dXNlcjpwYXNz"</c>, <c>"my-key"</c>).
    /// Used together with <see cref="HeaderName"/>.
    /// </summary>
    public string? HeaderValue { get; set; }

    /// <summary>
    /// Optional callback to customize each outgoing <see cref="HttpRequestMessage"/> before it is sent.
    /// Use this for signing. Configure client certificates on the HTTP handler.
    /// Invoked after <see cref="Provider"/> or static properties are applied.
    /// </summary>
    public Action<HttpRequestMessage>? ConfigureRequest { get; set; }

    /// <summary>
    /// OAuth client credentials configuration for dynamic token acquisition.
    /// </summary>
    public OAuthClientCredentialsOptions? OAuthClientCredentials { get; set; }

    /// <summary>Validate one optional credential method plus an optional request callback.</summary>
    public void Validate()
    {
        var header = HeaderName is not null || HeaderValue is not null;
        if ((Provider is null ? 0 : 1) + (OAuthClientCredentials is null ? 0 : 1) +
            (BearerToken is null ? 0 : 1) + (header ? 1 : 0) > 1)
            throw new ArgumentException("Choose only one of Provider, OAuthClientCredentials, BearerToken or HeaderName/HeaderValue.");

        if (BearerToken is not null)
            StaticBearerTokenProvider.ValidateToken(BearerToken);

        if (header)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(HeaderName);
            ArgumentException.ThrowIfNullOrWhiteSpace(HeaderValue);
            StaticHeaderProvider.ValidateHeader(HeaderName, HeaderValue);
        }

        OAuthClientCredentials?.Validate();
    }
}
