# Observability

Memoa integrates with the .NET OpenTelemetry ecosystem using `System.Diagnostics` primitives.
Memoa emits telemetry through the runtime. Add the OpenTelemetry hosting package and your chosen exporters to collect it.

## ActivitySource (Distributed Tracing)

**Source name:** `"Memoa"`

### Activities

| Activity | Description | Tags |
|----------|-------------|------|
| `memoa.capture` | Spans the full request capture lifecycle | `http.method`, `http.path`, `memoa.correlation_id`, `memoa.request.id` |
| `memoa.sink.write` | Spans a single sink write operation | `memoa.sink.type`, `memoa.request.id` |

### Subscribing to Traces

```csharp
builder.Services.AddOpenTelemetry()
    .WithTracing(tracing =>
    {
        tracing.AddSource("Memoa");
    });
```

## Meter (Metrics)

**Meter name:** `"Memoa"`

### Instruments

| Metric | Type | Unit | Description |
|--------|------|------|-------------|
| `memoa.requests.captured` | Counter | — | Total requests captured by the middleware |
| `memoa.requests.skipped` | Counter | — | Requests skipped by filters |
| `memoa.requests.dropped` | Counter | — | Captures discarded by `memoa.drop.reason` (`full`, `timeout`, `closed`) |
| `memoa.requests.written` | Counter | — | Requests successfully written to sinks |
| `memoa.requests.failed` | Counter | — | Requests that failed to write to sinks |
| `memoa.sink.retries` | Counter | — | Additional background attempts by `memoa.sink.type` |
| `memoa.sink.write.duration` | Histogram | ms | Successful sink write duration including retry waits |
| `memoa.channel.queue_size` | UpDownCounter | — | Current background channel depth |

### Subscribing to Metrics

```csharp
builder.Services.AddOpenTelemetry()
    .WithMetrics(metrics =>
    {
        metrics.AddMeter("Memoa");
    });
```

## Diagnostics Logging

Memoa uses `Microsoft.Extensions.Logging` with structured log messages:

| Level | Category | Example |
|-------|----------|---------|
| Debug | `Memoa.*Sink` | "Wrote captured request {RequestId} to {Target}" |
| Debug | `Memoa.Internal.BackgroundRequestPipeline` | "Dropped captured request {RequestId} ({Reason})" |
| Warning | `Memoa.*Sink` | "Failed to deserialize file {FilePath}, skipping" |
| Information | `Memoa.Internal.BackgroundRequestPipeline` | "Starting {WorkerCount} Memoa background pipeline worker(s)" |
| Error | `Memoa.Internal.BackgroundRequestPipeline` | "Failed to write request {RequestId} to sink {SinkType}" |

### Configuring Log Levels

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

## Health Monitoring Dashboard

Key metrics for monitoring Memoa health:

1. **`memoa.requests.dropped` rate** — If non-zero, increase `ChannelCapacity` or `WorkerCount`
2. **`memoa.requests.failed` rate** — Indicates sink connectivity issues
3. **`memoa.sink.write.duration` p99** — Monitor for slow sinks affecting throughput
4. **`memoa.channel.queue_size`** — Sustained high values indicate workers can't keep up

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

## Exporter Compatibility

Memoa's instrumentation is compatible with any OpenTelemetry exporter:

- OTLP (Jaeger, Tempo, etc.)
- Prometheus
- Azure Monitor / Application Insights
- AWS X-Ray
- Datadog
