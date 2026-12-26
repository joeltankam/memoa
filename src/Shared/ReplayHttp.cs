using System.Diagnostics.CodeAnalysis;

namespace Cassy.Replay;

/// <summary>Destination rules shared by the CLI and the hosted replay API.</summary>
internal static class ReplayHttp
{
    public static bool TryUrl(string? value, [NotNullWhen(true)] out Uri? uri) =>
        Uri.TryCreate(value, UriKind.Absolute, out uri) &&
        uri.Scheme is "http" or "https" && uri.UserInfo.Length == 0;

    public static bool TryOrigin(string? value, [NotNullWhen(true)] out Uri? uri) =>
        TryUrl(value, out uri) && uri.PathAndQuery == "/" && uri.Fragment.Length == 0;

    // Avoid following a redirect away from the test origin or carrying
    // session cookies from one recorded user to another.
    public static HttpClientHandler CreateHandler() => new() { AllowAutoRedirect = false, UseCookies = false };
}
