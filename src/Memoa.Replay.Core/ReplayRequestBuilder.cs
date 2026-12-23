using System.Net.Http.Headers;
using System.Text;

namespace Memoa.Replay;

/// <summary>Applies the same recording validation and header policy to preview and live replay.</summary>
internal static class ReplayRequestBuilder
{
    private static readonly HashSet<string> ExcludedHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        RequestReplayer.ReplayHeader, "Host", "Authorization", "Proxy-Authorization", "Cookie", "X-Api-Key",
        "Connection", "Keep-Alive", "Proxy-Connection", "TE", "Trailer", "Transfer-Encoding", "Upgrade"
    };

    /// <summary>
    /// Populate a caller-owned message. Return the recording error when the request must not be sent.
    /// The caller disposes the message even if parsing a header or body throws.
    /// </summary>
    public static string? Prepare(HttpRequestMessage message, RecordedRequest request, ReplayOptions options)
    {
        if (request.Body is { Truncated: true })
        {
            return "Refusing to replay a truncated request body.";
        }

        if (request.Body is { Redacted: true })
        {
            return "Refusing to replay a redacted request body.";
        }

        if (options.CompareStatus && request.Response is null)
        {
            return "Missing recorded response status.";
        }

        var path = string.Concat(request.Path, request.QueryString);
        if (!path.StartsWith('/') || path.StartsWith("//", StringComparison.Ordinal) || path.StartsWith("/\\", StringComparison.Ordinal))
        {
            return "Replay requires a path relative to the configured target origin.";
        }

        message.Method = new HttpMethod(request.Method);
        message.RequestUri = new Uri(path, UriKind.Relative);
        message.Headers.TryAddWithoutValidation(RequestReplayer.ReplayHeader, "true");

        if (request.Headers is { Count: > 0 } headers)
        {
            CopyHeaders(message.Headers, headers, options.Authentication?.HeaderName);
        }

        if (request.Body is { } body)
        {
            message.Content = body switch
            {
                { Text: { } text } => new StringContent(text, Encoding.UTF8),
                { Base64Bytes: { } encoded } => new ByteArrayContent(Convert.FromBase64String(encoded)),
                _ => null
            };

            if (message.Content is not null && body.ContentType is not null)
            {
                message.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(body.ContentType);
            }
        }

        return null;
    }

    private static void CopyHeaders(HttpRequestHeaders destination, IReadOnlyDictionary<string, string[]> headers, string? authHeader)
    {
        var connectionHeaders = GetConnectionHeaders(headers);
        foreach (var (key, values) in headers)
        {
            if (ExcludedHeaders.Contains(key) || key.StartsWith("Content-", StringComparison.OrdinalIgnoreCase) ||
                key.Equals(authHeader, StringComparison.OrdinalIgnoreCase) || connectionHeaders?.Contains(key) == true)
            {
                continue;
            }

            destination.TryAddWithoutValidation(key, values);
        }
    }

    // Recorded dictionaries may have case-sensitive keys and multiple Connection fields.
    private static HashSet<string>? GetConnectionHeaders(IReadOnlyDictionary<string, string[]> headers)
    {
        HashSet<string>? names = null;
        foreach (var (key, values) in headers)
        {
            if (!key.Equals("Connection", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            names ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var value in values)
            {
                names.UnionWith(value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
            }
        }

        return names;
    }
}
