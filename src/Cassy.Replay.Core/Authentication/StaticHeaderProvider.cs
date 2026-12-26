namespace Cassy.Replay.Authentication;

/// <summary>
/// Sets a static authentication header, replacing any existing values for that name.
/// Useful for API key authentication (e.g., <c>X-Api-Key: secret</c>).
/// </summary>
public sealed class StaticHeaderProvider : IReplayAuthenticationProvider
{
    private readonly string _headerName;
    private readonly string _headerValue;

    public StaticHeaderProvider(string headerName, string headerValue)
    {
        ValidateHeader(headerName, headerValue);
        _headerName = headerName;
        _headerValue = headerValue;
    }

    public ValueTask AuthenticateAsync(HttpRequestMessage message, CancellationToken cancellationToken)
    {
        SetHeader(message, _headerName, _headerValue);
        return ValueTask.CompletedTask;
    }

    internal static void ValidateHeader(string name, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        using var check = new HttpRequestMessage();
        if (value.Any(char.IsControl) || !check.Headers.TryAddWithoutValidation(name, value))
            throw new ArgumentException("Invalid authentication header name or value.");
    }

    internal static void SetHeader(HttpRequestMessage message, string name, string value)
    {
        // A provider can run after recorded headers or another provider have populated the request.
        message.Headers.Remove(name);
        if (!message.Headers.TryAddWithoutValidation(name, value))
        {
            throw new InvalidOperationException("Could not set the target authentication header.");
        }
    }
}
