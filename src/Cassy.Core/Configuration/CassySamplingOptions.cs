namespace Cassy;

/// <summary>
/// Configures request sampling for the Cassy middleware.
/// </summary>
public sealed class CassySamplingOptions
{
    /// <summary>
    /// Fraction of requests to capture. Must be between <c>0.0</c> (capture none)
    /// and <c>1.0</c> (capture all). Default: <c>1.0</c>.
    /// </summary>
    public double Rate { get; set; } = 1.0;
}
