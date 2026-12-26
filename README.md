# Cassy

[![CI][ci-badge]][ci]
[![.NET 8 and 10][dotnet-badge]](global.json)
[![MIT license][license-badge]](#license)

**Record selected ASP.NET Core requests and replay them against an isolated test server.**
Reproduce a bug, inspect the requests behind it, or compare HTTP status codes before and after a deployment.

[Quick start](#quick-start) · [Documentation](docs/README.md) · [Examples](docs/samples.md)

## Quick start

From the repository root with the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), start the file sample.
It records only `GET /hello` and needs no external services.

```bash
dotnet run --project samples/Cassy.Sample.Local -- --urls http://127.0.0.1:5080
```

In another terminal at the same root, make a request and preview the recording.

```bash
curl http://127.0.0.1:5080/hello
dotnet run -f net10.0 --project src/Cassy.Replay.Cli -- preview file -d samples/Cassy.Sample.Local/captures --take 1
```

```text
[PREVIEW] GET /hello
Preview complete: 1 total, 1 succeeded, 0 failed
```

Preview sends nothing to a replay target. [Inspect the JSON](docs/getting-started.md#inspect-the-recording)
or [troubleshoot a missing capture](docs/troubleshooting.md#no-recordings).

## Add capture to your app

Reference `Cassy.Core` and [a provider](docs/providers/README.md) in a .NET 8 or .NET 10 application.
The example uses `Cassy.Providers.File` to record metadata for a single route and keep the response status for later comparisons.

```csharp
using Cassy;
using Cassy.Providers.File;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddCassy(options =>
{
    options.Filters.Methods = ["GET"];
    options.Filters.PathIncludePatterns = ["/hello"];
    options.Capture.IncludeBody = false;
    options.Capture.IncludeHeaders = false;
    options.Capture.IncludeQueryString = false;
    options.Capture.IncludeRouteValues = false;
    options.Capture.IncludeResponse = true;
    options.CorrelationIdHeader = string.Empty;
}).WriteTo.FileSystem("./captures");

var app = builder.Build();
app.UseCassy();
app.MapGet("/hello", () => "Hello from Cassy!");
await app.RunAsync();
```

> [!IMPORTANT]
> The defaults include request bodies, query strings and most headers. Review
> [capture settings](docs/configuration.md) and [retention](docs/operations.md#set-a-retention-policy)
> before recording real traffic. Live replay can repeat writes and other side effects.

## How it works

```mermaid
flowchart LR
    A[ASP.NET Core] --> B[Filter and sample]
    B --> C[Capture]
    C -->|Background| D[Bounded queue]
    D --> E[Storage]
    C -->|Inline| E
    E --> F[Replay CLI or API]
    F --> G[Test server]
```

By default, Cassy queues up to 1,024 recordings in memory and drops new ones when full.
Delivery is best effort. Choose [inline delivery or backpressure](docs/pipeline.md) when waiting is preferable.

| Goal | Start here |
| --- | --- |
| Limit what gets recorded | [Routes and methods](docs/filtering.md) · [JSON redaction](docs/configuration.md#redact-json-fields) |
| Save recordings | [Files](docs/providers/file.md) · [SQLite and PostgreSQL](docs/providers/sql.md) · [Redis](docs/providers/redis.md) |
| Use object storage | [Amazon S3](docs/providers/amazon-s3.md) · [Azure Blob](docs/providers/azure-blob-storage.md) |
| Log or extend | [Serilog](docs/providers/README.md#serilog) · [Custom providers](docs/custom-providers.md) |
| Compare deployments | [Replay CLI](docs/replay-cli.md#compare-deployments) · [REST API](docs/replay-api.md) |
| Monitor delivery | [OpenTelemetry](docs/observability.md) · [Kubernetes and Grafana](deploy/demo/README.md) |

## Performance

The [reproducible benchmark](docs/benchmarks.md) measures latency, allocations and throughput for a 1 KiB JSON request.
It also shows how many recordings survive a stalled provider. The in-process measurements exclude network and storage I/O.

## Development

Use the .NET 10 SDK to build from source. See [Contributing](CONTRIBUTING.md) for local tests, disposable services and documentation checks.
Explore the [architecture](docs/architecture.md) or inspect the [CI workflow](.github/workflows/ci.yml).

## Repository layout and tools

Production projects live in `src/`, NUnit suites in `tests/` and build scripts in `eng/`.
See [AGENTS.md](AGENTS.md) for commands and conventions. Claude Code and GitHub Copilot use the same guidance.
The dev container includes Docker and the GitHub CLI. VS Code and Claude Code have MCP configurations for Microsoft Learn and NuGet.

Report vulnerabilities through the [security policy](SECURITY.md).

## License

MIT

[ci-badge]: https://github.com/joeltankam/Cassy/actions/workflows/ci.yml/badge.svg?branch=master
[ci]: https://github.com/joeltankam/Cassy/actions/workflows/ci.yml
[dotnet-badge]: https://img.shields.io/badge/.NET-8%20%7C%2010-512BD4?logo=dotnet
[license-badge]: https://img.shields.io/badge/license-MIT-16856b
