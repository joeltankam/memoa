using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Cassy.Internal;

/// <summary>Copies request and response metadata without retaining the live HTTP context.</summary>
internal static class CaptureMetadata
{
    public static string? GetCorrelationId(IHeaderDictionary headers, CassyOptions options)
    {
        var key = options.CorrelationIdHeader;
        if (string.IsNullOrEmpty(key) || !headers.TryGetValue(key, out var values) ||
            GlobMatcher.IsMatchAny(key, options.Capture.HeaderDenyList))
        {
            return null;
        }

        return values.FirstOrDefault();
    }

    public static IReadOnlyDictionary<string, string?>? GetRouteValues(HttpContext context)
    {
        var values = context.GetRouteData().Values;
        return values.Count == 0
            ? null
            : values.ToDictionary(static pair => pair.Key, static pair => pair.Value?.ToString());
    }

    public static string? GetQueryString(string? query, CassyCaptureOptions options)
    {
        if (!options.IncludeQueryString)
        {
            return null;
        }

        if (string.IsNullOrEmpty(query) || options.QueryParameterDenyList.Count == 0)
        {
            return query;
        }

        // Only decode names for matching. Preserve the order, duplicate keys and
        // original encoding of all retained parameters for replay.
        var parts = query[1..].Split('&');
        var kept = 0;
        foreach (var part in parts)
        {
            var separator = part.IndexOf('=');
            var name = WebUtility.UrlDecode(separator < 0 ? part : part[..separator]);
            if (!options.QueryParameterDenyList.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                parts[kept++] = part;
            }
        }

        if (kept == parts.Length)
        {
            return query;
        }

        return kept == 0 ? null : "?" + string.Join("&", parts, 0, kept);
    }

    public static IReadOnlyDictionary<string, string[]> GetHeaders(IHeaderDictionary headers, CassyCaptureOptions options)
    {
        var result = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);

        foreach (var header in headers)
        {
            if (GlobMatcher.ShouldInclude(header.Key, options.HeaderAllowList, options.HeaderDenyList))
            {
                result[header.Key] = header.Value.Select(static v => v ?? string.Empty).ToArray();
            }
        }

        return result;
    }
}
