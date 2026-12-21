namespace Memoa.Replay.Authentication;

/// <summary>
/// Authentication provider that applies a static header name/value pair to every request.
/// Useful for API key authentication (e.g., <c>X-Api-Key: secret</c>).
/// </summary>
public sealed class StaticHeaderProvider : IReplayAuthenticationProvider
{
    private readonly string _headerName;
    private readonly string _headerValue;

    public StaticHeaderProvider(string headerName, string headerValue)
    {
#if NET8_0_OR_GREATER
        ArgumentException.ThrowIfNullOrWhiteSpace(headerName);
#else
        if (string.IsNullOrWhiteSpace(headerName))
        {
            throw new ArgumentException("A non-empty value is required.", nameof(headerName));
        }
#endif
#if NET8_0_OR_GREATER
        ArgumentException.ThrowIfNullOrWhiteSpace(headerValue);
#else
        if (string.IsNullOrWhiteSpace(headerValue))
        {
            throw new ArgumentException("A non-empty value is required.", nameof(headerValue));
        }
#endif
        _headerName = headerName;
        _headerValue = headerValue;
    }

    public ValueTask AuthenticateAsync(HttpRequestMessage message, CancellationToken cancellationToken)
    {
        message.Headers.TryAddWithoutValidation(_headerName, _headerValue);
        return ValueTask.CompletedTask;
    }
}
