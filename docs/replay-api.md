# Replay API

Host the replay API on a private management endpoint. Anyone who can list
recordings can read their captured contents. Anyone who can run a job can
repeat state-changing requests.

## Register the service

Reference `Memoa.Replay.Api`, `Memoa.Core` and a [readable sink](sinks/README.md).
The [replay sample](../samples/Memoa.Sample.Replay/Program.cs) uses a local directory.

```csharp
using Memoa;
using Memoa.Replay.Api;
using Memoa.Sinks.File;

var builder = WebApplication.CreateBuilder(args);
var key = builder.Configuration["ReplayKey"];
if (string.IsNullOrWhiteSpace(key))
    throw new InvalidOperationException("Set ReplayKey.");

builder.Services.AddMemoa(options =>
{
    options.Filters.PathIncludePatterns = ["/api/**"];
    options.Capture.IncludeBody = false;
    options.Capture.IncludeHeaders = false;
    options.Capture.IncludeQueryString = false;
}).WriteTo.FileSystem("./captures");

builder.Services.AddMemoaReplay(options =>
{
    options.ApiKey = key;
    options.TargetBaseUrl = builder.Configuration["ReplayTarget"];
    options.MaxParallelism = 4;
    options.CompletedJobLimit = 100;
    options.MaxRecords = 100;
    options.MaxConcurrentJobs = 2;
});

var app = builder.Build();
app.UseMemoa();
app.MapMemoaReplay();
app.MapGet("/api/hello", () => "Hello");
await app.RunAsync();
```

An explicit singleton `IRequestSource` takes priority. Otherwise Memoa uses
the only registered `IRequestSink` that also implements `IRequestSource`.
If there are zero or multiple candidates, register the intended source explicitly.

Set `AuthorizationPolicy` to require a named ASP.NET Core policy. If you also
set `ApiKey`, callers must satisfy both checks. The default header is
`X-Api-Key`. With neither setting configured the endpoints are open unless
your host protects them. Use HTTPS and exclude the management routes from capture.

## List recordings and preview a job

These examples use the [replay sample](samples.md#replay-api) and a shell variable
called `ReplayKey`. The default prefix is `/replay`. Change `RoutePrefix` to mount elsewhere.

```bash
curl -H "X-Api-Key: $ReplayKey" 'http://127.0.0.1:5081/replay?methods=POST&take=5'
curl -i -H "X-Api-Key: $ReplayKey" -H 'Content-Type: application/json' \
  -d '{"dryRun":true,"methods":["POST"],"pathPattern":"/api/**","take":5,"deduplicateById":true}' \
  http://127.0.0.1:5081/replay/run
```

| Endpoint | Result |
| --- | --- |
| `GET /replay` | Full recordings, up to 100 by default. Accepts `from`, `to`, `path`, comma-separated `methods` and `take`. |
| `POST /replay/run` | HTTP 202 with a job ID and a `Location` header. HTTP 429 when all job slots are occupied. |
| `GET /replay/jobs/{id}` | Current status, timestamps and final counts if completed. Unknown or evicted IDs return 404. |
| `POST /replay/jobs/{id}/cancel` | Requests cancellation. Returns 404 if the job is absent or no longer cancellable. |

Time bounds are inclusive. Use ISO 8601 UTC timestamps. A negative limit,
reversed range or unknown job field returns 400. Zero selects nothing.

## Bound memory and concurrency

`MaxRecords` limits both listings and replay selections to 100 recordings by
default. A larger `take` returns 400. Without `take`, listings use the smaller
of 100 and `MaxRecords`, while jobs use `MaxRecords`. Record counts do not
limit bytes. Budget for captured request and response bodies.

`MaxConcurrentJobs` defaults to two active jobs per server process, including
dry runs. Additional runs receive 429 without entering a queue. Wait for a job
to finish before resubmitting. A cancellation frees its slot once the job has
stopped. Host shutdown also requests cancellation. `MaxParallelism` applies
separately to each job. All three settings must be positive.

## Run a live job

Set `TargetBaseUrl` to an isolated HTTP(S) origin with no path, query,
fragment or credentials. Configure `TargetAuthentication` on the server for
a bearer token, custom header or OAuth client credentials. With no target
configured, only `dryRun: true` is allowed. Live replay is the default when
`dryRun` is omitted. Never use a production destination.

| JSON field | Behavior |
| --- | --- |
| `from`, `to`, `methods`, `pathPattern` | Filter by capture time, method array and [glob](filtering.md). |
| `take` | Limit the selection before sorting. Defaults to `MaxRecords`. |
| `deduplicateById` | Keep the first occurrence of each request ID within the selection. Defaults to false. |
| `timelineMode` | `0` for concurrent dispatch or `1` for relative, sequential timing. Defaults to the server's `DefaultTimelineMode`, initially `0`. |
| `parallelism` | Positive worker count, default 1, capped at `MaxParallelism` (default 10). Use 1 for relative timing. |
| `dryRun` | Validate requests and log methods and paths without sending traffic. |
| `compareStatus` | Require a recorded status code. Count differing live status codes as failures. Defaults to false. |

For a status comparison, capture response metadata with `IncludeResponse`
enabled. Submit `{"methods":["GET"],"take":20,"compareStatus":true}` to
compare against the configured server. In comparison mode, missing response metadata fails validation. Truncated
or redacted request bodies fail validation in all modes. Other records continue.

Jobs are local to the process. Poll the same instance that accepted the job.
A job moves from `Running` to `Completed`, `Cancelled` or `Failed`.
Completed jobs can contain transport failures. By default HTTP error responses count as completed exchanges. The most recent 100 finished jobs are retained by default.
Restarting the process loses job history. See [operations](operations.md).
