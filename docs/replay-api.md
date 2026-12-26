# Replay API

[Documentation](README.md) / [Replay and operations](README.md#replay-and-operations)

Bind the replay API to a private HTTPS listener. Load `ReplayKey` from a secret store or protected environment variable. Keep secrets out of source control. Anyone who can list
recordings can read their captured contents. Anyone who can run a job can
repeat state-changing requests.

[Register](#register-the-service) · [Preview](#list-recordings-and-preview-a-job) · [Poll or cancel](#poll-or-cancel-a-job) · [Live replay](#run-a-live-job)

> [!WARNING]
> With a target configured, omitting `dryRun` starts a live replay. Use `"dryRun": true` for a preview.
> Keep the target unset when the API should only inspect recordings.

## Register the service

Reference `Cassy.Replay.Api`, `Cassy.Core` and a [readable provider](providers/README.md).
The [replay sample](../samples/Cassy.Sample.Replay/Program.cs) uses a local directory.

```csharp
using Cassy;
using Cassy.Replay.Api;
using Cassy.Providers.File;

var builder = WebApplication.CreateBuilder(args);
var key = builder.Configuration["ReplayKey"];
if (string.IsNullOrWhiteSpace(key))
{
    throw new InvalidOperationException("Set ReplayKey.");
}

builder.Services.AddCassy(options =>
{
    options.Filters.PathIncludePatterns = ["/api/**"];
    options.Capture.IncludeBody = false;
    options.Capture.IncludeHeaders = false;
    options.Capture.IncludeQueryString = false;
}).WriteTo.FileSystem("./captures");

builder.Services.AddCassyReplay(options =>
{
    options.ApiKey = key;
    options.TargetBaseUrl = builder.Configuration["ReplayTarget"];
    options.MaxParallelism = 4;
    options.CompletedJobLimit = 100;
    options.MaxRecords = 100;
    options.MaxConcurrentJobs = 2;
});

var app = builder.Build();
app.UseCassy();
app.MapCassyReplay();
app.MapGet("/api/hello", () => "Hello");
await app.RunAsync();
```

An explicit singleton `IRequestReader` takes priority. Otherwise Cassy uses
the only registered `IRequestWriter` that also implements `IRequestReader`.
If there are zero or multiple candidates, register the intended source explicitly.

Set `AuthorizationPolicy` to require a named ASP.NET Core policy. If you also
set `ApiKey`, callers must satisfy both checks. The default header is
`X-Api-Key`. Send exactly one nonempty value without commas.

**Migration** — Even preview-only hosts must now configure a policy or key before
mapping routes. For an independently protected host, set `AllowAnonymousReplay = true`
to opt out explicitly. Configured policies and keys still apply. Exclude management routes from capture.

Collect information events from `Cassy.Replay.Api.Audit` for listing requests,
accepted job starts and cancellation requests. Correlate trace IDs with your
host's authenticated access logs. Key and target authentication failures emit
warnings. ASP.NET Core handles policy denials. Keep header and body logging
disabled for these routes, including at the proxy.

## List recordings and preview a job

These examples use the [replay sample](samples.md#replay-api) and a shell variable
called `ReplayKey`. The default prefix is `/replay`. Change `RoutePrefix` to mount elsewhere.

```bash
curl -H "X-Api-Key: $ReplayKey" 'https://localhost:5081/replay?methods=POST&take=5'
curl -i -H "X-Api-Key: $ReplayKey" -H 'Content-Type: application/json' \
  -d '{"dryRun":true,"methods":["POST"],"pathPattern":"/api/**","take":5,"deduplicateById":true}' \
  https://localhost:5081/replay/run
```

| Endpoint | Result |
| --- | --- |
| `GET /replay` | Full recordings, up to 100 by default. Accepts `from`, `to`, `path`, comma-separated `methods` and `take`. |
| `POST /replay/run` | HTTP 202 with a job ID and a `Location` header. HTTP 429 when all job slots are occupied. |
| `GET /replay/jobs/{id}` | Current status, timestamps and final counts if completed. Unknown or evicted IDs return 404. |
| `POST /replay/jobs/{id}/cancel` | Requests cancellation. Returns 404 if the job is absent or no longer cancellable. |

Time bounds are inclusive. Use ISO 8601 UTC timestamps. A negative limit,
reversed range or unknown job field returns 400. Zero selects nothing.

## Poll or cancel a job

The HTTP 202 response includes a `jobId` and a relative `Location` such as
`/replay/jobs/4171bfe4-fc78-49ba-bae4-8acb4c361809`. Use the returned ID on the same server instance.

```bash
job=4171bfe4-fc78-49ba-bae4-8acb4c361809
curl -H "X-Api-Key: $ReplayKey" "https://localhost:5081/replay/jobs/$job"
```

While a job is `Running`, `completedAtUtc` and `result` are null. A preview of one valid recording can finish like this.

```json
{
  "jobId": "4171bfe4-fc78-49ba-bae4-8acb4c361809",
  "status": "Completed",
  "startedAtUtc": "2026-01-05T10:00:00Z",
  "completedAtUtc": "2026-01-05T10:00:01Z",
  "result": { "total": 1, "succeeded": 1, "failed": 0 }
}
```

- `Completed` means processing finished. Check `result.failed` for individual failures and `result.total` for an empty selection.
- `Failed` means the job could not finish, for example when storage could not be read.
- `Cancelled` means the worker stopped after cancellation. Any operations already sent to a live target can still take effect.

To stop a running job, use its cancellation endpoint.

```bash
curl -X POST -H "X-Api-Key: $ReplayKey" "https://localhost:5081/replay/jobs/$job/cancel"
```

History is local to the process. A restart clears it. `CompletedJobLimit` retains the most recent 100 finished jobs by default.
See [API troubleshooting](troubleshooting.md#replay-api-errors) for missing jobs and rejected requests.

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
exactly one credential method when needed (provider, bearer token, custom
header pair or OAuth client credentials). Conflicting settings now fail during
route mapping. Keep secrets in protected server configuration. Callers cannot
override the target or its credentials. Use HTTPS for authenticated targets.

OAuth requires an HTTPS token URL without embedded credentials or fragments.
Only isolated development may opt into HTTP via `AllowInsecureHttp = true`.
Supply a client ID and secret. The issuer must return a bearer `access_token`
and positive integer `expires_in` seconds, either numeric or a decimal string.
The lifetime must exceed acquisition time plus the nonnegative `ExpiryBuffer`
(default 60 seconds). Missing expiry no longer implies one hour.

`ConfigureRequest` runs after authentication for message changes such as
signing. Configure mTLS on the transport. Pass a caller-owned `HttpClient`
to `RequestReplayer`, or configure the named client after `AddCassyReplay`
using a certificate from the host's protected store.

```csharp
builder.Services.AddHttpClient("CassyReplay")
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        ClientCertificates = { clientCertificate }
    });
```

The built-in OAuth flow shares this client with the target. For a separate
issuer transport, configure `Provider` with an `OAuthClientCredentialsProvider`
using its own client with automatic redirects disabled.

Custom credential headers and secrets in bodies are not detected automatically.
Append application names to `Capture.HeaderDenyList`, `Capture.QueryParameterDenyList`
and `Capture.JsonPropertyDenyList` for JSON redaction. Disable body capture for
other sensitive payloads. Review existing recordings before replay. A custom header
set through `HeaderName` and `HeaderValue` or `StaticHeaderProvider` replaces
all recorded values with the same name, regardless of casing. With no target
configured, only `dryRun: true` is allowed. Live replay is the default when
`dryRun` is omitted. Never use a production destination.

| JSON field | Behavior |
| --- | --- |
| `from`, `to`, `methods`, `pathPattern` | Filter by capture time, method array and [glob](filtering.md). |
| `take` | Limit the selection before sorting. Defaults to `MaxRecords`. |
| `deduplicateById` | Keep the first occurrence of each request ID within the selection. Defaults to false. |
| `timelineMode` | `0` for concurrent dispatch or `1` for relative, sequential timing. Defaults to the server's `DefaultTimelineMode`, initially `0`. |
| `parallelism` | Positive worker count, default 1, requests above the limit are rejected. The limit is `MaxParallelism` (default 10). Use 1 for relative timing. |
| `dryRun` | Validate requests and log methods and paths without sending traffic. |
| `compareStatus` | Require a recorded status code. Count differing live status codes as failures. Defaults to false. |

For a status comparison, capture response metadata with `IncludeResponse`
enabled. Submit `{"methods":["GET"],"take":20,"compareStatus":true}` to
compare against the configured server. In comparison mode, missing response metadata
fails validation. Truncated or redacted request bodies fail validation in all modes. Other records continue.

By default, an HTTP error response still counts as a completed exchange.
Use [status comparison](replay-cli.md#compare-deployments) to detect regressions and follow the [replay checklist](operations.md#replay-safely).
