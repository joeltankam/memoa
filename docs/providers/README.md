# Choose a provider

[Documentation](../README.md) / [Capture and storage](../README.md#capture-and-storage)

Every storage provider implements `IRequestWriter` for capture and `IRequestReader` for replay.
`Cassy.Providers.Serilog` implements only `IRequestWriter` and emits structured log events.

| Destination | Use it for | CLI source | Retention |
| --- | --- | --- | --- |
| [Files](file.md) | Local debugging and individual JSON recordings | `file` | Rotate directories |
| [SQLite](sql.md#sqlite) | A portable database on one host | `sqlite` | [Prune by capture time](sql.md#expire-old-recordings) |
| [PostgreSQL](sql.md#postgresql) | Shared, indexed storage | `postgres` | [Prune by capture time](sql.md#expire-old-recordings) |
| [Azure Blob](azure-blob-storage.md) | Object storage on Azure | `azure` | Container lifecycle policy |
| [Amazon S3](amazon-s3.md) | S3 and compatible services | `s3` | Bucket lifecycle policy |
| [Redis Streams](redis.md) | A rolling window of recent traffic | `redis` | Approximate stream length |
| [Serilog](#serilog) | Correlating requests with application logs | — | Logging provider policy |

## Choose by replay behavior

| Need | Choose | Trade-off |
| --- | --- | --- |
| Keep one row per ID in capture order | [SQLite or PostgreSQL](sql.md) | Requires a table and index. The first stored payload wins. |
| Inspect individual recordings | [Files](file.md) | Directory traversal follows filesystem order. |
| Retain a large archive by prefix | [S3](amazon-s3.md) or [Azure Blob](azure-blob-storage.md) | Queries can list and decode many objects. |
| Keep a rolling stream | [Redis](redis.md) | Writes can repeat IDs and trimming is approximate. |
| Correlate requests with application logs | [Serilog](#serilog) | Log events cannot be used as a replay source. |

The reader applies `--take` before the replay engine sorts the selection.
For a reproducible time window, use [inclusive time filters](../replay-cli.md#select-recordings) and a bounded count.

## Write to several destinations

Call `WriteTo` once and chain extension methods. Include each provider's namespace.
Each worker attempts the providers in registration order. A failure at one provider does
not roll back a successful write elsewhere. See [delivery and retries](../pipeline.md).

```csharp
using Cassy;
using Cassy.Providers.File;
using Cassy.Providers.Sqlite;

builder.Services.AddCassy()
    .WriteTo.FileSystem("./captures")
    .Sqlite("Data Source=traffic.db");
```

You can register the same storage type more than once. Each registration keeps
its own settings, including the directory, bucket, container or stream key.
Register a shared `IAmazonS3` before calling `AmazonS3` to use it across buckets.
For Redis, pass a connection string for a dedicated connection or omit it to
use the application's default `IConnectionMultiplexer`.

When more than one provider can read, choose an explicit `IRequestReader` for
the [replay API](../replay-api.md). The [CLI](../replay-cli.md) selects one
source per command. All built-in readers apply the same inclusive capture
time, method, path and count filters. Source order varies, so `--take 5`
does not necessarily select the five newest recordings.

## Serilog

Reference `Cassy.Providers.Serilog`. Supply a logger with a configured destination
as shown in the [console sample](../../samples/Cassy.Sample.Serilog/Program.cs).

```csharp
using Cassy;
using Cassy.Providers.Serilog;

builder.Services.AddCassy(o => o.Capture.IncludeResponse = true)
    .WriteTo.Serilog(logger, o => o.Level = Serilog.Events.LogEventLevel.Information);
```

Events include the method, path, host, request ID, correlation ID and capture time.
Client IP and response status and duration appear when captured. Only enable
`IncludeHeaders`, `IncludeQueryString`, `IncludeRequestBody` or `IncludeResponseBody`
after reviewing log access. `MaxBodyLength` defaults to 4,096 characters.
These settings control the log event. Configure [capture](../configuration.md)
separately to prevent collecting sensitive data in the first place.

[Implement a custom provider](../custom-providers.md) · [Plan retention](../operations.md)
