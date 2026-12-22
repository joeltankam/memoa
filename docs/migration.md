# Upgrade to the current master branch

These changes apply to the source tree. Check your package version before
using the new APIs. Upgrade the capture, sink and replay packages together.

| Area | Action |
| --- | --- |
| Frameworks | Target .NET 8 or .NET 10. .NET 6 support has ended. Use the .NET 10 SDK for repository builds. |
| CLI | Replace `--source file --dry-run` with `preview file` and `--source file --target …` with `run file --target …`. See [CLI migration](replay-cli.md#migration). |
| Replay API | Move `targetBaseUrl` and `authentication` out of job JSON. Configure `TargetBaseUrl` and `TargetAuthentication` on the server. Replace `authBearerToken` with server-side `TargetAuthentication.BearerToken`. Unknown job fields now fail validation. |
| Replay validation | Preview and live runs reject truncated request bodies. Stored credentials in Authorization, Proxy-Authorization, Cookie, X-Api-Key or the configured auth header are ignored. Configure fresh target credentials. |
| Replay limits | The API now defaults to 100 records per job or listing and two active jobs per process. Configure `MaxRecords` and `MaxConcurrentJobs` before migrating larger workloads. Handle HTTP 429 when busy. |
| Job history | Persist results externally if needed. The API keeps the last `CompletedJobLimit` finished jobs in memory, default 100. |
| Filters | Remove `StatusCodeRanges`. This option never filtered recordings. Filter on `RecordedRequest.Response?.StatusCode` in a custom sink with response capture enabled. |
| Configuration | Explicit nonempty method and path include lists now replace the built-in allow lists. Review narrowed selections. |
| Sensitive data | The header opt-out now covers both directions. Check [capture settings](configuration.md) for omitted query keys, headers and body paths. |
| Serilog | Request bodies, headers and query strings now require explicit opt-in via `IncludeRequestBody`, `IncludeHeaders` and `IncludeQueryString`. |
| Storage | File names must resolve under the configured directory. Readers skip symbolic links. Redis paging requires Redis 6.2 or newer. Sources now filter on the recording timestamp. SQL backends need a [table and index](sinks/sql.md). |

Run a small capture and preview before resuming automation. Check the
[operations guide](operations.md) before enabling retries or live jobs.
