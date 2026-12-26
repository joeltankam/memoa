using System.Text.RegularExpressions;

namespace Cassy.Internal;

/// <summary>
/// Converts simple glob/wildcard patterns to regex and provides matching.
/// </summary>
internal static class GlobMatcher
{
    /// <summary>
    /// Tests whether a value matches a glob pattern.
    /// '*' stays within one path segment, '**' crosses segments and '?' matches one character.
    /// </summary>
    public static bool IsMatch(string value, string pattern)
    {
        if (!pattern.Contains('*') && !pattern.Contains('?'))
        {
            return string.Equals(value, pattern, StringComparison.OrdinalIgnoreCase);
        }

        var regexPattern = GlobToRegex(pattern);
        return Regex.IsMatch(value, regexPattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    /// <summary>
    /// Tests whether a value matches any of the given glob patterns.
    /// </summary>
    public static bool IsMatchAny(string value, IReadOnlyList<string> patterns)
    {
        for (var i = 0; i < patterns.Count; i++)
        {
            if (IsMatch(value, patterns[i]))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>An empty include list allows every value. Exclusions always win.</summary>
    public static bool ShouldInclude(string value, IReadOnlyList<string> includes, IReadOnlyList<string> excludes)
        => (includes.Count == 0 || IsMatchAny(value, includes)) && !IsMatchAny(value, excludes);

    private static string GlobToRegex(string pattern)
    {
        var escaped = Regex.Escape(pattern);
        // Replace escaped glob tokens with regex equivalents
        // \*\* matches any path segments
        escaped = escaped.Replace(@"\*\*", ".*");
        // \* matches anything except path separator
        escaped = escaped.Replace(@"\*", "[^/]*");
        // \? matches single character
        escaped = escaped.Replace(@"\?", ".");
        return $"^{escaped}$";
    }
}
