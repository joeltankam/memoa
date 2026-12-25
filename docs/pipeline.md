# Delivery pipeline

[Documentation](README.md) / [Capture and storage](README.md#capture-and-storage)

Choose how long a request can wait for storage and what happens if a destination slows down.
Both modes deliver to sinks in registration order. A successful write to one destination can coexist with a failure at another.

## Pipeline modes

| Decision | Background (default) | Inline |
| --- | --- | --- |
| When does the middleware return? | After submitting the recording to a bounded queue | After awaiting sink writes |
| What if storage is slow? | The queue can fill up | Each capture can take longer |
| Can Memoa retry? | Optional per sink | One attempt per sink |
| When to choose it | Bursts with a defined overload policy | Small local workflows and debugging |

The client may receive response bytes before either path finishes. Delivery is best effort.
A process crash can lose queued recordings. Neither mode provides transactional delivery across sinks.

### Background

The default queue has 1,024 slots and one worker. This example lets the middleware wait up to 50 ms for a free slot.

```csharp
builder.Services.AddMemoa(options =>
{
    options.Pipeline.Mode = PipelineMode.Background;
    options.Pipeline.FullMode = ChannelFullMode.Wait;
    options.Pipeline.EnqueueTimeout = TimeSpan.FromMilliseconds(50);
});
```

### Inline

```csharp
builder.Services.AddMemoa(options => options.Pipeline.Mode = PipelineMode.Inline);
```

A timeout local to one sink lets later sinks proceed. Cancelling the HTTP request stops further delivery.
The [file sample](../samples/Memoa.Sample.Local/Program.cs) uses inline delivery by default.

## Channel full behavior

| `FullMode` | When the queue is full | Drop reason |
| --- | --- | --- |
| `DropWrite` (default) | Discard the incoming recording. | `full` |
| `DropOldest` | Discard the oldest queued recording to admit the new one. | `full` |
| `Wait` | Wait for space until cancellation, shutdown or the optional deadline. | `timeout` if the deadline expires |

`EnqueueTimeout` applies only to `Wait`. A value of zero drops immediately on saturation.
The default (`null`) leaves the wait unbounded by Memoa. A timeout discards the recording.
Caller cancellation propagates. Submitting after the queue closes can produce a `closed` drop.

## Worker count

Each worker reads one recording at a time and calls its sinks in sequence.
With `WorkerCount` greater than one, writes to the same sink can overlap and complete out of order.
Increase concurrency only when the destination has capacity and the sink is thread-safe.

## Background retries and duplicate writes

Each worker makes one attempt per sink by default. Set `MaxSinkRetries` between 1 and 10 to retry the failing sink
with the same `RecordedRequest.Id`. Earlier successful sinks are skipped on that retry.
The default policy retries I/O exceptions, HTTP transport errors without a status code and timeouts.

```csharp
options.Pipeline.MaxSinkRetries = 3;
options.Pipeline.ShouldRetry = (sink, error) =>
    sink is Memoa.Sinks.File.FileSink && error is IOException;
```

The example replaces the default classifier and allows up to four attempts for matching file errors.
Workers wait 50–100 ms before the first retry. The range doubles up to 2.5–5 seconds, with a randomized delay per attempt.
During backoff, the worker cannot process other recordings or reach later sinks.

A sink can commit a write before reporting a timeout. [SQL sinks](sinks/sql.md) use the recording ID as a unique key.
[Redis Streams](sinks/redis.md) can contain repeated IDs. Use `--deduplicate` for a single replay selection
and target-side idempotency for operations that change state.

## Shutdown behavior

1. Memoa closes the queue to new submissions.
2. Workers drain queued recordings until they finish, the host cancels or `ShutdownTimeout` expires (default 30 seconds).
3. Memoa signals cancellation to the workers. Cancellation interrupts retry delays. A sink must observe the token to stop promptly.

## Tuning recommendations

- **Depth grows during a burst.** Estimate slots from the excess arrival rate and burst duration.
  At 200 arrivals and 150 completed recordings per second, ten seconds of excess traffic need about 500 free slots.
- **Depth grows continuously.** A larger queue only postpones saturation. Reduce sampling or increase sustainable write throughput.
- **Memory grows under load.** Capacity limits queued record count. Budget separately for body sizes, active workers and waiting producers.

## Metrics

Compare `memoa.channel.queue_size`, `memoa.requests.dropped` and `memoa.sink.write.duration`.
The [metrics guide](observability.md) explains per-sink counts. The [stalled sink experiment](benchmarks.md) demonstrates overload and recovery.
