namespace Cassy;

/// <summary>
/// Writes captured HTTP requests to a destination.
/// </summary>
public interface IRequestWriter
{
    /// <summary>
    /// Writes a single captured request.
    /// </summary>
    /// <param name="request">The captured request.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    ValueTask WriteAsync(RecordedRequest request, CancellationToken cancellationToken);
}
