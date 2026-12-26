using System.Net.Http.Headers;

namespace Cassy.Replay.Authentication;

/// <summary>
/// Authentication provider that applies a static bearer token to every request.
/// </summary>
public sealed class StaticBearerTokenProvider : IReplayAuthenticationProvider
{
    private readonly string _token;

    public StaticBearerTokenProvider(string token)
    {
        ValidateToken(token);
        _token = token;
    }

    internal static void ValidateToken(string token)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Any(c => c < '!' || c > '~'))
            throw new ArgumentException("Bearer token must contain visible ASCII characters only.");
    }

    public ValueTask AuthenticateAsync(HttpRequestMessage message, CancellationToken cancellationToken)
    {
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        return ValueTask.CompletedTask;
    }
}
