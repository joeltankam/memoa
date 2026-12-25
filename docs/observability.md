# Monitor capture and delivery

[Documentation](README.md) / [Replay and operations](README.md#replay-and-operations)

The [Memoa meter and activity source](../src/Memoa.Core/Internal/MemoaDiagnostics.cs) are both named `Memoa`.
Start with queue depth, drops and write failures. Inspect sink latency and retry counts to explain changes.

## Connect OpenTelemetry

Reference `OpenTelemetry.Extensions.Hosting` and the exporter package for your telemetry backend.
Subscribe to the meter and activity source before building the app. Add your exporter to each signal you want to send.

```csharp
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

builder.Services.AddOpenTelemetry()
    .WithMetrics(metrics => metrics.AddMeter("Memoa"))
    .WithTracing(tracing => tracing.AddSource("Memoa"));
```

The [local sample](../samples/Memoa.Sample.Local/Program.cs) includes a Prometheus exporter.
Start it with background delivery and visit `http://127.0.0.1:5080/hello` before inspecting `/metrics`.

```bash
dotnet run --project samples/Memoa.Sample.Local -- --urls http://127.0.0.1:5080 --Demo:Metrics=true --Demo:Background=true
```

## Read the metrics

One captured request can generate several sink writes. With two healthy sinks, 100 captures can produce 200 successful writes.
A failed attempt that later succeeds contributes one retry and one success. Only a final failure increments the failure counter.

| Instrument | Type | Meaning |
| --- | --- | --- |
| `memoa.requests.captured` | Counter | Recordings assembled before delivery |
| `memoa.requests.skipped` | Counter | Requests excluded by filters or sampling while capture is enabled |
| `memoa.requests.dropped` | Counter | Discarded recordings by `memoa.drop.reason` (`full`, `timeout` or `closed`) |
| `memoa.channel.queue_size` | UpDownCounter | Background queue depth, excluding active writes |
| `memoa.requests.written` | Counter | Successful sink writes |
| `memoa.requests.failed` | Counter | Final failed sink writes |
| `memoa.sink.retries` | Counter | Additional background attempts by `memoa.sink.type` |
| `memoa.sink.write.duration` | Histogram (ms) | Successful sink latency including backoff, by `memoa.sink.type` |

A low latency percentile can coexist with a failing sink because the histogram only includes successful writes.
Check the failure counter alongside p99. For sustained drops, follow the [recovery checklist](operations.md#diagnose-slow-or-failed-writes).

## Trace a recording

| Activity | Scope | Tags |
| --- | --- | --- |
| `memoa.capture` | Capture, downstream handling and submission | `http.method`, `http.path`, `memoa.correlation_id` when present, `memoa.request.id` |
| `memoa.sink.write` | One sink's attempts including retries | `memoa.sink.type`, `memoa.request.id` |

Match spans by `memoa.request.id`. Background delivery can finish after the capture span ends.
Review access to traces because paths and correlation IDs can contain personal data.

## Diagnostics logging

Use `Microsoft.Extensions.Logging` to change verbosity for Memoa independently of the rest of the app.
This `appsettings.json` snippet keeps warnings and errors from the pipeline while suppressing worker startup messages.

```json
{
  "Logging": {
    "LogLevel": {
      "Memoa": "Information",
      "Memoa.Internal": "Warning"
    }
  }
}
```

For a short investigation, set `Memoa.Internal` to `Debug`. Inspect drop reasons and sink errors by request ID.
Restore normal logging afterwards and review retention for the diagnostic output.

## Grafana dashboard

Import the [dashboard JSON](../deploy/demo/grafana.json) with a Prometheus
data source. The [local Kubernetes example](../deploy/demo/README.md) exposes
the following metrics through the sample application's optional exporter.

```promql
# Capture rate
rate(memoa_requests_captured_total[5m])

# Drop rate (should be 0)
rate(memoa_requests_dropped_total[5m])

# Sink write latency p99
histogram_quantile(0.99, sum by (le) (rate(memoa_sink_write_duration_milliseconds_bucket[5m])))

# Queued captures across workers
sum(memoa_channel_queue_size)
```
