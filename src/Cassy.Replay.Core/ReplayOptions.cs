namespace Cassy.Replay;

/// <summary>
/// Options controlling how captured requests are replayed.
/// </summary>
public sealed class ReplayOptions
{
    /// <summary>
    /// Maximum records to consume in source order before sorting. Null is unlimited.
    /// </summary>
    public int? MaxRequests { get; set; }

    /// <summary>
    /// Keep only the first occurrence of each request ID within the selected records.
    /// </summary>
    public bool DeduplicateById { get; set; }

    /// <summary>
    /// Require a recorded response and count different HTTP status codes as failures.
    /// </summary>
    public bool CompareStatus { get; set; }

    /// <summary>
    /// The timeline mode controlling inter-request timing.
    /// Default: <see cref="TimelineMode.None"/>.
    /// </summary>
    public TimelineMode Mode { get; set; } = TimelineMode.None;

    /// <summary>
    /// Number of concurrent requests when <see cref="Mode"/> is <see cref="TimelineMode.None"/>.
    /// Must be 1 in <see cref="TimelineMode.Relative"/> mode (always sequential).
    /// Default: 1.
    /// </summary>
    public int Parallelism { get; set; } = 1;

    /// <summary>
    /// Fixed delay in milliseconds between requests when <see cref="Mode"/> is <see cref="TimelineMode.None"/>.
    /// Must be zero for relative timing. Default: 0 (no delay).
    /// </summary>
    public int DelayMs { get; set; }

    /// <summary>
    /// When <c>true</c>, requests are logged but not actually sent.
    /// </summary>
    public bool DryRun { get; set; }

    /// <summary>
    /// HTTP(S) origin for replay. Defaults to HttpClient.BaseAddress. When both are set they must match.
    /// </summary>
    public string? TargetBaseUrl { get; set; }

    /// <summary>
    /// Authentication configuration for the replay target.
    /// When set, authentication headers are applied to every replayed request.
    /// </summary>
    public ReplayAuthentication? Authentication { get; set; }

    internal void Validate()
    {
        var errors = new List<string>();
        if (MaxRequests < 0) errors.Add("MaxRequests cannot be negative.");
        if (!Enum.IsDefined(Mode)) errors.Add("Mode must be None or Relative.");
        if (Parallelism < 1) errors.Add("Parallelism must be positive.");
        if (DelayMs < 0) errors.Add("DelayMs cannot be negative.");
        if (Mode == TimelineMode.Relative && (Parallelism != 1 || DelayMs != 0))
            errors.Add("Relative timing requires Parallelism = 1 and DelayMs = 0.");
        if (errors.Count > 0)
            throw new Microsoft.Extensions.Options.OptionsValidationException(string.Empty, typeof(ReplayOptions), errors);

        if (Authentication?.Provider is null) Authentication?.OAuthClientCredentials?.Validate();
    }
}
