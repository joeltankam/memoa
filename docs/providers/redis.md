# Redis Streams

[Documentation](../README.md) / [Compare providers](README.md)

Reference `Cassy.Providers.Redis`. Use Redis 6.2 or newer for paged reads.

```csharp
using Cassy;
using Cassy.Providers.Redis;

builder.Services.AddCassy().WriteTo.Redis("localhost:6379", options =>
{
    options.StreamKey = "cassy:requests";
    options.MaxLength = 10_000;
});
```

```bash
cassy-replay preview redis --redis-connection localhost:6379 --stream-key cassy:requests --take 20
```

`Database` defaults to -1, the connection default. If you configure `KeyPrefix`,
use the full `prefix:streamKey` with the CLI. Configure a separate multiplexer
in dependency injection to share an existing connection.

The writer appends `id`, `timestamp`, `method`, `path` and the JSON `data` payload.
`MaxLength` defaults to approximately 10,000 entries. Setting it to null
disables trimming. The bound is approximate and does not guarantee a time window.

The reader fetches 128 entries per page in stream order. Filters compare capture
timestamps in the payload because queued requests can be persisted later.
Cancellation stops waiting for a write. Redis can still apply a command already sent.
Retries can append the same ID twice. Use `--deduplicate` when appropriate.

[Delivery guarantees](../pipeline.md)
