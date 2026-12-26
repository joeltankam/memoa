using Serilog.Events;

namespace Cassy.Providers.Serilog;

/// <summary>
/// Configuration options for the Cassy Serilog provider.
/// </summary>
public sealed class SerilogProviderOptions
{
    /// <summary>
    /// The log event level for captured requests.
    /// Default: <see cref="LogEventLevel.Information"/>.
    /// </summary>
    public LogEventLevel Level { get; set; } = LogEventLevel.Information;

    /// <summary>
    /// Whether to include the request body in the log event.
    /// Default: <c>false</c>.
    /// </summary>
    public bool IncludeRequestBody { get; set; }

    /// <summary>
    /// Whether to include the response body in the log event.
    /// Default: <c>false</c>.
    /// </summary>
    public bool IncludeResponseBody { get; set; }

    /// <summary>
    /// Whether to include request headers in the log event.
    /// Default: <c>false</c>.
    /// </summary>
    public bool IncludeHeaders { get; set; }

    /// <summary>Include the captured query string. Disabled by default.</summary>
    public bool IncludeQueryString { get; set; }

    /// <summary>
    /// Maximum body length (in characters) to include in log events.
    /// Bodies exceeding this limit are truncated.
    /// Default: 4096.
    /// </summary>
    public int MaxBodyLength { get; set; } = 4096;
}
