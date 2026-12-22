using System.Runtime.CompilerServices;
using Memoa.Internal;

namespace Memoa;

/// <summary>
/// Query parameters for reading captured requests from a source.
/// </summary>
public sealed record RequestQuery
{
    /// <summary>
    /// Filter requests captured at or after this UTC time.
    /// </summary>
    public DateTimeOffset? From { get; init; }

    /// <summary>
    /// Filter requests captured at or before this UTC time.
    /// </summary>
    public DateTimeOffset? To { get; init; }

    /// <summary>
    /// Glob pattern to match request paths.
    /// </summary>
    public string? PathPattern { get; init; }

    /// <summary>
    /// Filter by HTTP method(s).
    /// </summary>
    public IReadOnlyCollection<string>? Methods { get; init; }

    /// <summary>
    /// Maximum number of requests to return.
    /// </summary>
    public int? Take { get; init; }

    /// <summary>
    /// Apply inclusive time bounds, method and path filters, then stop after
    /// the specified number of matches in source order.
    /// </summary>
    public async IAsyncEnumerable<RecordedRequest> ApplyAsync(
        IAsyncEnumerable<RecordedRequest> records,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Take is <= 0) yield break;

        var remaining = Take;
        await foreach (var record in records.WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (record.CapturedAtUtc < From || record.CapturedAtUtc > To) continue;
            if (Methods is { Count: > 0 } && !Methods.Contains(record.Method, StringComparer.OrdinalIgnoreCase)) continue;
            if (!string.IsNullOrEmpty(PathPattern) && !GlobMatcher.IsMatch(record.Path, PathPattern)) continue;

            yield return record;
            if (--remaining == 0) yield break;
        }
    }
}
