# Choose a sink

Every storage sink implements `IRequestSink` for capture and `IRequestSource` for replay.
Serilog emits structured events for logging only.

| Destination | Use it for | CLI source | Retention |
| --- | --- | --- | --- |
| [Files](file.md) | Local debugging and individual JSON recordings | `file` | Rotate directories |
| [SQLite](sql.md#sqlite) | A portable database on one host | `sqlite` | [Prune by capture time](sql.md#expire-old-recordings) |
| [PostgreSQL](sql.md#postgresql) | Shared, indexed storage | `postgres` | [Prune by capture time](sql.md#expire-old-recordings) |
| [Azure Blob](azure-blob-storage.md) | Object storage on Azure | `azure` | Container lifecycle policy |
| [Amazon S3](amazon-s3.md) | S3 and compatible services | `s3` | Bucket lifecycle policy |
| [Redis Streams](redis.md) | A rolling window of recent traffic | `redis` | Approximate stream length |
| [Serilog](#serilog) | Correlating requests with application logs | — | Logging provider policy |

## Write to several destinations

Call `WriteTo` once and chain extension methods. Include each sink's namespace.
Each worker attempts the sinks in registration order. A failure at one sink does
not roll back a successful write elsewhere. See [delivery and retries](../pipeline.md).

```csharp
using Memoa;
using Memoa.Sinks.File;
using Memoa.Sinks.Sqlite;

builder.Services.AddMemoa()
    .WriteTo.FileSystem("./captures")
    .Sqlite("Data Source=traffic.db");
```

You can register the same storage type more than once. Each registration keeps
its own settings, including the directory, bucket, container or stream key.
Register a shared `IAmazonS3` before calling `AmazonS3` to use it across buckets.
For Redis, pass a connection string for a dedicated connection or omit it to
use the application's default `IConnectionMultiplexer`.

When more than one sink can read, choose an explicit `IRequestSource` for
the [replay API](../replay-api.md). The [CLI](../replay-cli.md) selects one
source per command. All built-in readers apply the same inclusive capture
time, method, path and count filters. Source order varies, so `--take 5`
does not necessarily select the five newest recordings.

## Serilog

Reference `Serilog.Sinks.Memoa`. Supply a logger with a configured destination
as shown in the [console sample](../../samples/Memoa.Sample.Serilog/Program.cs).

```csharp
using Memoa;
using Serilog.Sinks.Memoa;

builder.Services.AddMemoa(o => o.Capture.IncludeResponse = true)
    .WriteTo.Serilog(logger, o => o.Level = Serilog.Events.LogEventLevel.Information);
```

Events include the method, path, host, request ID, correlation ID and capture time.
Client IP and response status and duration appear when captured. Only enable
`IncludeHeaders`, `IncludeQueryString`, `IncludeRequestBody` or `IncludeResponseBody`
after reviewing log access. `MaxBodyLength` defaults to 4,096 characters.
These settings control the log event. Configure [capture](../configuration.md)
separately to prevent collecting sensitive data in the first place.

[Implement a custom sink](../custom-sinks.md) · [Plan retention](../operations.md)
