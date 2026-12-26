# Monitor capture and delivery

[Documentation](README.md) / [Replay and operations](README.md#replay-and-operations)

The [Cassy meter and activity source](../src/Cassy.Core/Internal/CassyDiagnostics.cs) are both named `Cassy`.
Start with queue depth, drops and write failures. Inspect provider latency and retry counts to explain changes.

## Connect OpenTelemetry

Reference `OpenTelemetry.Extensions.Hosting` and the exporter package for your telemetry backend.
Subscribe to the meter and activity source before building the app. Add your exporter to each signal you want to send.

```csharp
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

builder.Services.AddOpenTelemetry()
    .WithMetrics(metrics => metrics.AddMeter("Cassy"))
    .WithTracing(tracing => tracing.AddSource("Cassy"));
```

The [local sample](../samples/Cassy.Sample.Local/Program.cs) includes a Prometheus exporter.
Start it with background delivery and visit `http://127.0.0.1:5080/hello` before inspecting `/metrics`.

```bash
dotnet run --project samples/Cassy.Sample.Local -- --urls http://127.0.0.1:5080 --Demo:Metrics=true --Demo:Background=true
```

## Read the metrics

One captured request can generate several provider writes. With two healthy providers, 100 captures can produce 200 successful writes.
A failed attempt that later succeeds contributes one retry and one success. Only a final failure increments the failure counter.

| Instrument | Type | Meaning |
| --- | --- | --- |
| `cassy.requests.captured` | Counter | Recordings assembled before delivery |
| `cassy.requests.skipped` | Counter | Requests excluded by filters or sampling while capture is enabled |
| `cassy.requests.dropped` | Counter | Discarded recordings by `cassy.drop.reason` (`full`, `timeout` or `closed`) |
| `cassy.channel.queue_size` | UpDownCounter | Background queue depth, excluding active writes |
| `cassy.requests.written` | Counter | Successful provider writes |
| `cassy.requests.failed` | Counter | Final failed provider writes |
| `cassy.provider.retries` | Counter | Additional background attempts by `cassy.provider.type` |
| `cassy.provider.write.duration` | Histogram (ms) | Successful provider latency including backoff, by `cassy.provider.type` |

A low latency percentile can coexist with a failing provider because the histogram only includes successful writes.
Check the failure counter alongside p99. For sustained drops, follow the [recovery checklist](operations.md#diagnose-slow-or-failed-writes).

## Trace a recording

| Activity | Scope | Tags |
| --- | --- | --- |
| `cassy.capture` | Capture, downstream handling and submission | `http.method`, `http.path`, `cassy.correlation_id` when present, `cassy.request.id` |
| `cassy.provider.write` | One provider's attempts including retries | `cassy.provider.type`, `cassy.request.id` |

Match spans by `cassy.request.id`. Background delivery can finish after the capture span ends.
Review access to traces because paths and correlation IDs can contain personal data.

## Diagnostics logging

Use `Microsoft.Extensions.Logging` to change verbosity for Cassy independently of the rest of the app.
This `appsettings.json` snippet keeps warnings and errors from the pipeline while suppressing worker startup messages.

```json
{
  "Logging": {
    "LogLevel": {
      "Cassy": "Information",
      "Cassy.Internal": "Warning"
    }
  }
}
```

For a short investigation, set `Cassy.Internal` to `Debug`. Inspect drop reasons and provider errors by request ID.
Restore normal logging afterwards and review retention for the diagnostic output.

## Grafana dashboard

Import the [dashboard JSON](../deploy/demo/grafana.json) with a Prometheus
data source. The [local Kubernetes example](../deploy/demo/README.md) exposes
the following metrics through the sample application's optional exporter.

```promql
# Capture rate
rate(cassy_requests_captured_total[5m])

# Drop rate (should be 0)
rate(cassy_requests_dropped_total[5m])

# Provider write latency p99
histogram_quantile(0.99, sum by (le) (rate(cassy_provider_write_duration_milliseconds_bucket[5m])))

# Queued captures across workers
sum(cassy_channel_queue_size)
```
