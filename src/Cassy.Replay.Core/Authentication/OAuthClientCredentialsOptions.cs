namespace Cassy.Replay.Authentication;

/// <summary>
/// Configuration options for OAuth 2.0 client credentials token acquisition.
/// </summary>
public sealed class OAuthClientCredentialsOptions
{
    /// <summary>
    /// The token endpoint URL (e.g., <c>https://login.microsoftonline.com/{tenant}/oauth2/v2.0/token</c>).
    /// </summary>
    public string TokenEndpoint { get; set; } = string.Empty;

    /// <summary>
    /// The OAuth client identifier.
    /// </summary>
    public string ClientId { get; set; } = string.Empty;

    /// <summary>
    /// The OAuth client secret.
    /// </summary>
    public string ClientSecret { get; set; } = string.Empty;

    /// <summary>
    /// The requested scope (e.g., <c>api://my-app/.default</c>).
    /// When <c>null</c>, no scope is sent in the token request.
    /// </summary>
    public string? Scope { get; set; }

    /// <summary>
    /// The requested resource (for Azure AD v1 endpoints).
    /// When <c>null</c>, no resource is sent in the token request.
    /// </summary>
    public string? Resource { get; set; }

    /// <summary>
    /// Buffer time before token expiry to trigger a refresh.
    /// Default: 60 seconds.
    /// </summary>
    public TimeSpan ExpiryBuffer { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>Permit an HTTP token endpoint for isolated development only.</summary>
    public bool AllowInsecureHttp { get; set; }

    /// <summary>Validate endpoint, credentials and refresh window before replay.</summary>
    public void Validate()
    {
        if (ExpiryBuffer < TimeSpan.Zero || ExpiryBuffer >= TimeSpan.FromSeconds(int.MaxValue))
        {
            throw new Microsoft.Extensions.Options.OptionsValidationException(string.Empty,
                typeof(OAuthClientCredentialsOptions), ["ExpiryBuffer must be non-negative and be smaller than the maximum token lifetime."]);
        }
        if (!ReplayHttp.TryUrl(TokenEndpoint, out var url) || url.Fragment.Length != 0)
            throw new ArgumentException("TokenEndpoint must be an absolute HTTP(S) URL without credentials or fragment.");
        if (url.Scheme != Uri.UriSchemeHttps && !AllowInsecureHttp)
            throw new ArgumentException("TokenEndpoint requires HTTPS. AllowInsecureHttp is for development only.");
        ArgumentException.ThrowIfNullOrWhiteSpace(ClientId);
        ArgumentException.ThrowIfNullOrWhiteSpace(ClientSecret);
    }
}
