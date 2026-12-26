---
applyTo: 'src/Cassy.Providers.*/**/*.cs,src/Shared/ProviderClient.cs,src/Shared/RecordingStore.cs,src/Cassy.Core/Internal/*Pipeline.cs,src/Cassy.Core/Internal/RequestDispatcher.cs'
---

# Delivery and storage

## Write path

- Providers are singletons. Inline requests and background workers can write concurrently. Protect shared state and pass cancellation through lock waits, storage calls and retries.
- Propagate write failures to `RequestDispatcher` for accounting. Inline delivery attempts each provider once. Background retries apply only to the failing provider and reuse `RecordedRequest.Id`.
- A timeout can follow a committed write. Use the recording ID as a unique key where supported. Document duplicate behavior for append-only storage.
- Exercise queue saturation, partial provider failure and shutdown during a blocked write. Verify cancellation interrupts retry waits and successful providers are not retried.

## Read path

- Expose `IAsyncEnumerable<RecordedRequest>` from `IRequestReader.ReadAsync`. Push supported filters into storage and use `query.ApplyAsync(records, cancellationToken)` for common filtering.
- Apply the match limit after filtering. Test with nonmatching rows before the first match and cancellation during enumeration. Release connections and streams when enumeration ends early.
- See [custom providers](../../docs/custom-providers.md) for registration and [delivery](../../docs/pipeline.md) for overload and retry policies.
