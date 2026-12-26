namespace Cassy.Internal;

/// <summary>
/// Abstraction over the delivery of captured requests to writers.
/// </summary>
internal interface IRequestPipeline
{
    /// <summary>
    /// Submits a captured request to be delivered to all registered writers.
    /// </summary>
    ValueTask SubmitAsync(RecordedRequest request, CancellationToken cancellationToken);
}
