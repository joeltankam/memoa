namespace Memoa;

/// <summary>Optional maintenance operations for a recording store.</summary>
public interface IRecordingRetention
{
    /// <summary>
    /// Count one batch of the oldest recordings strictly before the UTC cutoff.
    /// Only delete the batch when <paramref name="apply"/> is explicitly true.
    /// Returns the number of matching or deleted rows, up to <paramref name="limit"/>.
    /// </summary>
    Task<int> PruneAsync(DateTimeOffset before, int limit = 1000, bool apply = false,
        CancellationToken cancellationToken = default);
}
