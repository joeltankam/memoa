using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Cassy.Internal;

/// <summary>
/// OpenTelemetry instrumentation for Cassy: ActivitySource for traces, Meter for metrics.
/// </summary>
internal static class CassyDiagnostics
{
    public const string ActivitySourceName = "Cassy";
    public const string MeterName = "Cassy";

    public static readonly ActivitySource ActivitySource = new(ActivitySourceName, GetAssemblyVersion());
    public static readonly Meter Meter = new(MeterName, GetAssemblyVersion());

    // Metrics
    public static readonly Counter<long> RequestsCaptured = Meter.CreateCounter<long>(
        "cassy.requests.captured",
        description: "Total number of HTTP requests captured by Cassy.");

    public static readonly Counter<long> RequestsDropped = Meter.CreateCounter<long>(
        "cassy.requests.dropped",
        description: "Total number of captured requests dropped due to capacity, timeout or channel closure.");

    public static readonly Counter<long> RequestsWritten = Meter.CreateCounter<long>(
        "cassy.requests.written",
        description: "Total number of successful provider writes.");

    public static readonly Counter<long> RequestsFailed = Meter.CreateCounter<long>(
        "cassy.requests.failed",
        description: "Total number of failed provider writes after retries.");

    public static readonly Counter<long> ProviderRetries = Meter.CreateCounter<long>(
        "cassy.provider.retries",
        description: "Additional background provider write attempts.");

    public static readonly Histogram<double> ProviderWriteDuration = Meter.CreateHistogram<double>(
        "cassy.provider.write.duration",
        unit: "ms",
        description: "Duration of successful provider writes in milliseconds.");

    public static readonly UpDownCounter<int> ChannelQueueSize = Meter.CreateUpDownCounter<int>(
        "cassy.channel.queue_size",
        description: "Current number of requests queued in the background channel.");

    public static readonly Counter<long> RequestsSkipped = Meter.CreateCounter<long>(
        "cassy.requests.skipped",
        description: "Total number of requests skipped by filters.");

    private static string GetAssemblyVersion()
    {
        return typeof(CassyDiagnostics).Assembly.GetName().Version?.ToString() ?? "0.0.0";
    }
}
