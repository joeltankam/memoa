# Pipeline

The pipeline controls how captured requests are delivered from the middleware to the registered sinks.
Memoa offers two pipeline modes to balance latency impact and delivery guarantees.

## Pipeline Modes

### Background (default)

Captured requests are written to a bounded `Channel<T>` and processed by background workers.
This minimizes the impact on HTTP request latency.

```csharp
builder.Services.AddMemoa(options =>
{
    options.Pipeline.Mode = PipelineMode.Background;
    options.Pipeline.ChannelCapacity = 2048;
    options.Pipeline.WorkerCount = 2;
});
```

**Characteristics:**

- Enqueueing decouples request latency from storage while the queue has space
- Requests may be dropped if the channel fills up (configurable)
- Delivery is best-effort during application shutdown (drains within `ShutdownTimeout`)
- Ordering is preserved per-worker

### Inline

The middleware awaits writes to all sinks before returning. The client may already have received response bytes.

```csharp
builder.Services.AddMemoa(options =>
{
    options.Pipeline.Mode = PipelineMode.Inline;
});
```

**Characteristics:**

- Each sink is attempted before the middleware returns. Failed writes are logged and counted
- A timeout local to one sink lets later sinks proceed. Cancelling the HTTP request stops further delivery
- Adds latency to every captured request (depends on sink performance)
- Simpler model — no background workers
- Suitable when the caller can afford to wait for each sink

## Channel Full Behavior

When the background channel is full, the `FullMode` setting determines what happens:

| Mode | Behavior |
|------|----------|
| `DropWrite` (default) | The new request is discarded; a metric is emitted |
| `DropOldest` | The oldest request in the channel is discarded to make room |
| `Wait` | Wait asynchronously for space, subject to cancellation and optional `EnqueueTimeout` |

```json
{
  "Memoa": {
    "Pipeline": {
      "FullMode": "DropWrite",
      "ChannelCapacity": 4096
    }
  }
}
```

In `Wait` mode, set `options.Pipeline.EnqueueTimeout = TimeSpan.FromMilliseconds(50)`
to bound the extra wait when the queue is full. Zero drops immediately on saturation.
The default (`null`) waits until space opens, shutdown begins or the caller cancels.
A timeout discards only the capture. Caller cancellation still propagates.

The queue bounds the number of records, not bytes or pending writers. Budget for
request and response body limits, worker concurrency and producers waiting for space.
All modes are best effort. A process crash can lose queued records.

## Worker Count

Multiple background workers can process the channel concurrently for higher throughput:

```csharp
options.Pipeline.WorkerCount = 4;
```

Each worker independently reads from the channel and writes to all registered sinks.
Ordering across workers is not guaranteed when `WorkerCount > 1`.

## Background retries and duplicate writes

Each worker tries each sink once by default. To retry a transient failure, set
`MaxSinkRetries` (1–10). Only the failing sink receives another attempt, with
the same `RecordedRequest.Id`. The built-in policy retries I/O exceptions,
HTTP transport errors without a status code, and timeouts. Override the policy
in code when different sinks have different delivery requirements.

```csharp
options.Pipeline.MaxSinkRetries = 3;
options.Pipeline.ShouldRetry = (sink, error) =>
    sink is Memoa.Sinks.File.FileSink && error is IOException;
```

Workers wait 50–100 ms before the first retry. The range doubles up to
2.5–5 seconds, with a randomized delay per attempt. Shutdown cancellation
interrupts backoff. While waiting, that worker cannot serve other requests
or later sinks. Monitor queue depth and drops when enabling retries.

A write may succeed before the sink reports a timeout. Use the record ID as a
unique key or deduplicate in the consumer. Append-only destinations such as
Redis Streams can receive duplicates. The queue is in memory and has no crash
recovery. The written and failed counters describe final per-sink outcomes.
The retry counter counts additional attempts separately.

## Shutdown Behavior

On application shutdown:

1. The channel writer is completed (no new requests accepted)
2. Workers continue draining remaining items
3. If not drained within `ShutdownTimeout`, processing stops
4. The `CancellationToken` is signaled for graceful worker termination

```json
{
  "Memoa": {
    "Pipeline": {
      "ShutdownTimeout": "00:01:00"
    }
  }
}
```

## Tuning Recommendations

| Scenario | Recommended Settings |
|----------|---------------------|
| Low-traffic API | `Background`, capacity 256, 1 worker |
| High-traffic API | `Background`, capacity 4096, 2-4 workers |
| Prefer backpressure to loss | `Inline` or `Background` with `FullMode: Wait` |
| Development/debugging | `Inline` (simplest) |

## Metrics

The pipeline emits OpenTelemetry metrics to help you tune:

- `memoa.channel.queue_size` — Current channel depth
- `memoa.requests.dropped` — Losses by `memoa.drop.reason` (`full`, `timeout`, `closed`)
- `memoa.requests.captured` — Total captured requests
- `memoa.sink.write.duration` — Histogram of sink write times

See [Observability](observability.md) for details.
