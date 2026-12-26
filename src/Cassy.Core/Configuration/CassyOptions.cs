namespace Cassy;

/// <summary>
/// Root configuration for the Cassy middleware. Bind from the "Cassy" configuration section.
/// </summary>
public sealed class CassyOptions
{
    /// <summary>
    /// The configuration section name.
    /// </summary>
    public const string SectionName = "Cassy";

    /// <summary>
    /// Whether request capture is enabled. Default: <c>true</c>.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Configures what is captured from requests and responses.
    /// </summary>
    public CassyCaptureOptions Capture { get; set; } = new();

    /// <summary>
    /// Configures which requests are captured (path/method filters).
    /// </summary>
    public CassyFilterOptions Filters { get; set; } = new();

    /// <summary>
    /// Configures the pipeline that delivers captured requests to writers.
    /// </summary>
    public CassyPipelineOptions Pipeline { get; set; } = new();

    /// <summary>
    /// Configures request sampling. Default: capture all requests (<c>Rate = 1.0</c>).
    /// </summary>
    public CassySamplingOptions Sampling { get; set; } = new();

    /// <summary>
    /// The name of the HTTP header to use as correlation identifier.
    /// Default: <c>"X-Correlation-Id"</c>.
    /// </summary>
    public string CorrelationIdHeader { get; set; } = "X-Correlation-Id";
}
