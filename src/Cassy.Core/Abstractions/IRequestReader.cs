namespace Cassy;

/// <summary>
/// Reads previously captured HTTP requests.
/// Providers can implement this interface alongside <see cref="IRequestWriter"/> to support replay.
/// </summary>
public interface IRequestReader
{
    /// <summary>
    /// Reads captured requests matching the given query.
    /// </summary>
    /// <param name="query">The filter criteria.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>An async stream of captured requests.</returns>
    IAsyncEnumerable<RecordedRequest> ReadAsync(RequestQuery query, CancellationToken cancellationToken);
}
