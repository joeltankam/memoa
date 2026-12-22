<div align="center">

# Memoa

**Capture HTTP traffic in ASP.NET Core and replay it against a test environment.**

[![CI](https://github.com/joeltankam/memoa/actions/workflows/ci.yml/badge.svg?branch=master)](https://github.com/joeltankam/memoa/actions/workflows/ci.yml)
[![.NET 8 and 10](https://img.shields.io/badge/.NET-8%20%7C%2010-512BD4?logo=dotnet)](global.json)
[![License](https://img.shields.io/badge/license-MIT-16856b)](#license)

[Quick start](#quick-start) · [Documentation](docs/README.md) · [Samples](docs/samples.md) · [Benchmarks](docs/benchmarks.md) · [Architecture](docs/architecture.md) · [Changelog](CHANGELOG.md)

</div>

Memoa records selected requests as structured data. Use it to reproduce a bug,
compare behavior across deployments, or replay a sequence of calls in staging.

- **Choose what to keep.** Filter by path and method, sample traffic, and set body size limits.
- **Control overload.** Write inline or use a bounded queue with configurable wait and drop policies.
- **Replay on your terms.** Preview requests, preserve relative timing, and [compare HTTP statuses](docs/replay-cli.md#compare-deployments) across deployments.
- **Measure delivery.** Track queue depth, drops and sink latency with OpenTelemetry.

Upgrading an existing app? Check the [migration guide](docs/migration.md) for CLI, replay API and capture changes.

## Quick start

With the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), run the
[local sample](samples/Memoa.Sample.Local/Program.cs) from the repository root.
It writes JSON files locally and needs no storage service.

```bash
dotnet run --project samples/Memoa.Sample.Local -- --urls http://127.0.0.1:5080
```

In a second terminal at the repository root, send a request and preview its replay.

```bash
curl http://127.0.0.1:5080/hello
dotnet run -f net10.0 --project src/Memoa.Replay.Cli -- preview file --directory samples/Memoa.Sample.Local/captures --take 1
```

```text
[PREVIEW] GET /hello

Preview complete: 1 total, 1 succeeded, 0 failed
```

`--take 1` selects the first matching recording in source order. The preview sends no traffic. Use an isolated target for live replay.
Replaying a write can repeat its side effects.

## Add capture to your app

Reference [Memoa.Core](src/Memoa.Core) and [Memoa.Sinks.File](src/Memoa.Sinks.File).
Register the middleware before the endpoints you want to record.

```csharp
using Memoa;
using Memoa.Sinks.File;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddMemoa(options =>
{
    options.Filters.Methods = ["GET"];
    options.Filters.PathIncludePatterns = ["/hello"];
    options.Capture.IncludeBody = false;
    options.Capture.IncludeHeaders = false;
    options.Capture.IncludeQueryString = false;
    options.CorrelationIdHeader = string.Empty;
}).WriteTo.FileSystem("./captures");

var app = builder.Build();
app.UseMemoa();
app.MapGet("/hello", () => "Hello from Memoa!");
await app.RunAsync();
```

> [!IMPORTANT]
> Default capture settings include request bodies, query strings and most headers.
> Add sensitive routes to `BodyExcludePathPatterns` and private query keys to
> `QueryParameterDenyList`. Use [JSON redaction](docs/configuration.md#redact-json-fields)
> to remove sensitive values from stored bodies. Review capture settings before recording real traffic.
> Restrict access to recordings, set [retention limits](docs/operations.md#set-a-retention-policy) and protect replay endpoints.

## How it works

```mermaid
flowchart LR
    A[ASP.NET Core] --> B[Filter and sample]
    B --> C[Capture]
    C -->|Background| D[Bounded queue]
    D --> E[Storage sinks]
    C -->|Inline| E
    E --> F[Replay CLI or API]
    F --> G[Test target]
```

The default queue holds 1,024 captures and drops incoming records when full.
Delivery is best effort. See [backpressure and shutdown](docs/pipeline.md)
and [metrics and traces](docs/observability.md) for operational details.
The [Kubernetes demo](deploy/demo/README.md) includes a Prometheus endpoint and
an importable Grafana dashboard.

| Component | Packages and guides |
| --- | --- |
| Capture | [Middleware](docs/getting-started.md) · [Filtering](docs/filtering.md) · [Custom sinks](docs/custom-sinks.md) |
| [Storage](docs/sinks/README.md) | [File](docs/sinks/file.md) · [SQLite](docs/sinks/sql.md#sqlite) · [PostgreSQL](docs/sinks/sql.md#postgresql) · [Azure Blob](docs/sinks/azure-blob-storage.md) · [Amazon S3](docs/sinks/amazon-s3.md) · [Redis Streams](docs/sinks/redis.md) |
| Logging | [Serilog sink](docs/sinks/README.md#serilog) · [Sample](samples/Memoa.Sample.Serilog) |
| Replay | [Core engine](src/Memoa.Replay.Core) · [CLI](docs/replay-cli.md) · [REST API](docs/replay-api.md) |

## Performance

For a 1 KiB JSON POST, inline capture allocated **7,104 bytes per submission**
in the [local benchmark](docs/benchmarks.md), down from 90,129 bytes.
The report covers latency, throughput, test hardware and recovery from a stalled
sink. The benchmark runs in process and excludes network and storage I/O.

## Development

Libraries and the replay CLI target .NET 8 and .NET 10. Building from source
requires the .NET 10 SDK. Install both ASP.NET Core runtimes to run the full suite.

```bash
dotnet build -c Release
dotnet test -c Release --no-build --filter "TestCategory!=Azurite"
dotnet run -c Release --project benchmarks/Memoa.Benchmarks
```

To include Azure Blob integration tests, start Azurite in a separate terminal
and run `dotnet test -c Release`.

```bash
docker run --rm -p 127.0.0.1:10000:10000 mcr.microsoft.com/azure-storage/azurite
```

The [CI workflow](.github/workflows/ci.yml) runs both target frameworks, checks
the packaged CLI and starts disposable PostgreSQL, Redis and Azurite services.
Set `MEMOA_POSTGRES` and `MEMOA_REDIS` to **disposable test instances** to
run those integration tests locally.

## License

MIT
