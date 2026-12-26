# Delivery pipeline

[Documentation](README.md) / [Capture and storage](README.md#capture-and-storage)

Choose how long a request can wait for storage and what happens if a destination slows down.
Both modes deliver to providers in registration order. A successful write to one destination can coexist with a failure at another.

## Pipeline modes

| Decision | Background (default) | Inline |
| --- | --- | --- |
| When does the middleware return? | After submitting the recording to a bounded queue | After awaiting provider writes |
| What if storage is slow? | The queue can fill up | Each capture can take longer |
| Can Cassy retry? | Optional per provider | One attempt per provider |
| When to choose it | Bursts with a defined overload policy | Small local workflows and debugging |

The client may receive response bytes before either path finishes. Delivery is best effort.
A process crash can lose queued recordings. Neither mode provides transactional delivery across providers.

### Background

The default queue has 1,024 slots and one worker. This example lets the middleware wait up to 50 ms for a free slot.

```csharp
builder.Services.AddCassy(options =>
{
    options.Pipeline.Mode = PipelineMode.Background;
    options.Pipeline.FullMode = ChannelFullMode.Wait;
    options.Pipeline.EnqueueTimeout = TimeSpan.FromMilliseconds(50);
});
```

### Inline

```csharp
builder.Services.AddCassy(options => options.Pipeline.Mode = PipelineMode.Inline);
```

A timeout local to one provider lets later providers proceed. Cancelling the HTTP request stops further delivery.
The [file sample](../samples/Cassy.Sample.Local/Program.cs) uses inline delivery by default.

## Channel full behavior

| `FullMode` | When the queue is full | Drop reason |
| --- | --- | --- |
| `DropWrite` (default) | Discard the incoming recording. | `full` |
| `DropOldest` | Discard the oldest queued recording to admit the new one. | `full` |
| `Wait` | Wait for space until cancellation, shutdown or the optional deadline. | `timeout` if the deadline expires |

Configure `EnqueueTimeout` only with `Wait`. Other full modes reject it at startup. A value of zero drops immediately on saturation.
The default (`null`) leaves the wait unbounded by Cassy. A timeout discards the recording.
Caller cancellation propagates. Submitting after the queue closes can produce a `closed` drop.

## Worker count

Each worker reads one recording at a time and calls its providers in sequence.
With `WorkerCount` greater than one, writes to the same provider can overlap and complete out of order.
Increase concurrency only when the destination has capacity and the provider is thread-safe.

## Background retries and duplicate writes

Each worker makes one attempt per provider by default. Set `MaxProviderRetries` between 1 and 10 to retry the failing provider
with the same `RecordedRequest.Id`. Earlier successful providers are skipped on that retry.
The default policy retries I/O exceptions, HTTP transport errors without a status code and timeouts.

```csharp
options.Pipeline.MaxProviderRetries = 3;
options.Pipeline.ShouldRetry = (provider, error) =>
    provider is Cassy.Providers.File.FileProvider && error is IOException;
```

The example replaces the default classifier and allows up to four attempts for matching file errors.
Workers wait 50–100 ms before the first retry. The range doubles up to 2.5–5 seconds, with a randomized delay per attempt.
During backoff, the worker cannot process other recordings or reach later providers.

A provider can commit a write before reporting a timeout. [SQL providers](providers/sql.md) use the recording ID as a unique key.
[Redis Streams](providers/redis.md) can contain repeated IDs. Use `--deduplicate` for a single replay selection
and target-side idempotency for operations that change state.

## Shutdown behavior

1. Cassy closes the queue to new submissions.
2. Workers drain queued recordings until they finish, the host cancels or `ShutdownTimeout` expires (default 30 seconds).
3. Cassy signals cancellation to the workers. Cancellation interrupts retry delays. A provider must observe the token to stop promptly.

## Tuning recommendations

- **Depth grows during a burst.** Estimate slots from the excess arrival rate and burst duration.
  At 200 arrivals and 150 completed recordings per second, ten seconds of excess traffic need about 500 free slots.
- **Depth grows continuously.** A larger queue only postpones saturation. Reduce sampling or increase sustainable write throughput.
- **Memory grows under load.** Capacity limits queued record count. Budget separately for body sizes, active workers and waiting producers.

## Metrics

Compare `cassy.channel.queue_size`, `cassy.requests.dropped` and `cassy.provider.write.duration`.
The [metrics guide](observability.md) explains per-provider counts. The [stalled provider experiment](benchmarks.md) demonstrates overload and recovery.
