using Cassy.Replay;

namespace Cassy.Replay.Api;

/// <summary>
/// Configuration options for the Cassy replay REST API endpoints.
/// </summary>
public sealed class CassyReplayApiOptions
{
    /// <summary>
    /// The configuration section name. Default: <c>"Cassy:Replay"</c>.
    /// </summary>
    public const string SectionName = "Cassy:Replay";

    /// <summary>
    /// The route prefix for replay endpoints.
    /// Default: <c>"/replay"</c>.
    /// </summary>
    public string RoutePrefix { get; set; } = "/replay";

    /// <summary>
    /// The name of an ASP.NET Core authorization policy to require on all replay endpoints.
    /// When <c>null</c>, no policy-based authorization is applied.
    /// </summary>
    public string? AuthorizationPolicy { get; set; }

    /// <summary>Explicitly allow replay routes without Cassy authorization when the host secures the routes.</summary>
    public bool AllowAnonymousReplay { get; set; }

    /// <summary>
    /// The name of the header used for API key authentication.
    /// Default: <c>"X-Api-Key"</c>.
    /// </summary>
    public string ApiKeyHeaderName { get; set; } = "X-Api-Key";

    /// <summary>
    /// The expected API key value. When set, requests must include a matching header.
    /// When <c>null</c>, API key authentication is not applied.
    /// </summary>
    public string? ApiKey { get; set; }

    /// <summary>
    /// The base URL to replay requests against.
    /// Only dry runs are allowed when no HTTP(S) origin is configured.
    /// </summary>
    public string? TargetBaseUrl { get; set; }

    /// <summary>
    /// The default timeline mode for replay sessions.
    /// Default: <see cref="TimelineMode.None"/>.
    /// </summary>
    public TimelineMode DefaultTimelineMode { get; set; } = TimelineMode.None;

    /// <summary>
    /// Maximum allowed parallelism for client-requested replay sessions.
    /// Default: 10.
    /// </summary>
    public int MaxParallelism { get; set; } = 10;

    /// <summary>
    /// Default authentication configuration for the replay target.
    /// Only the server can supply credentials.
    /// </summary>
    public ReplayAuthentication? TargetAuthentication { get; set; }

    /// <summary>Maximum number of finished jobs kept in memory per instance.</summary>
    public int CompletedJobLimit { get; set; } = 100;

    /// <summary>Maximum records returned by a listing or selected for one job.</summary>
    public int MaxRecords { get; set; } = 100;

    /// <summary>Maximum active replay jobs per process, including dry runs.</summary>
    public int MaxConcurrentJobs { get; set; } = 2;
}
