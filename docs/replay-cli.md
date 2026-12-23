# Replay CLI

Start with `preview`. It reads recordings without connecting to a replay
target. Only `run` sends HTTP requests. Both commands use the same query filters.

```bash
memoa-replay sources
memoa-replay preview file --directory ./captures --take 10
memoa-replay run file --directory ./captures --target https://staging.example.com --methods GET --take 10
```

## Run from source

From the repository root, replace `memoa-replay` with
`dotnet run -f net10.0 --project src/Memoa.Replay.Cli --`.
The CLI uses Microsoft's System.CommandLine and targets .NET 8 and .NET 10.
Use `--help` after any verb or source to see its options. Required flags are
marked in source-specific help and checked before Memoa opens a connection.

```bash
dotnet run -f net8.0 --project src/Memoa.Replay.Cli -- preview sqlite --help
```

## Choose a source

| Command | Required settings | Optional settings |
| --- | --- | --- |
| `preview file` | `--directory` or `-d` | Existing directory, searched recursively |
| `preview sqlite` | `--database` | Opens an existing file in read-only mode |
| `preview postgres` | `--connection-string`, `-c` or `MEMOA_POSTGRES` | Use a read-only database role |
| `preview azure` | `--connection-string` or `-c` | `--container`, `--prefix` |
| `preview s3` | `--bucket` | `--region`, `--service-url` |
| `preview redis` | `--redis-connection` | `--stream-key` |

Replace `preview` with `run` and add `--target` to send requests.

## Select recordings

| Option | Behavior |
| --- | --- |
| `--from`, `--to` | Inclusive capture timestamps. Use ISO 8601 with an explicit offset. |
| `--methods GET POST` | Match one or more methods, ignoring case. |
| `--path '/orders/**'` | Match a [path glob](filtering.md). Quote it to prevent shell expansion. |
| `--take 50` | Stop after the first 50 matches in source order. Zero sends nothing. |
| `--deduplicate` | Keep the first occurrence of each request ID within the selection. |
| `--compare-status` | Require a recorded response. For live replay, fail on any difference from its HTTP status code. |

The engine buffers the selection and sorts by capture time, preserving source
order for equal timestamps. With multiple workers, requests can finish out of
order. Use `--take` to limit memory. Deduplication resets between invocations.
It can reduce duplicate replay after storage retries but cannot make a write
idempotent on the target.

## Send to an isolated environment

```bash
memoa-replay run sqlite --database ./traffic.db \
  --target https://staging.example.com --methods GET \
  --path '/orders/**' --take 100 --deduplicate --parallelism 4 --delay 100
```

Supply an HTTP or HTTPS origin without a path. Requests carry
`X-Memoa-Replay: true`. The client does not follow redirects or maintain
a cookie jar. Replay strips recorded Authorization, Proxy-Authorization, Cookie,
X-Api-Key, the configured target authentication header and connection-specific
headers. Other custom headers may still contain credentials. Review your
[capture policy](configuration.md) before sending any traffic.

- `--timeline none` is the default. `--parallelism` bounds workers and
  `--delay` spaces dispatches in milliseconds.
- `--timeline relative` waits for the recorded interval after each response.
  It runs sequentially. Network latency adds to elapsed time.

Choose one authentication method per run. Avoid placing reusable secrets
in command history or shared logs.

| Method | Options |
| --- | --- |
| Bearer | `--auth-token` |
| Custom header | `--auth-header 'Name:Value'` |
| OAuth client credentials | `--auth-oauth-endpoint`, `--auth-oauth-client-id`, `--auth-oauth-client-secret`, optional `--auth-oauth-scope` |

## Compare deployments

Set `options.Capture.IncludeResponse = true` when recording. Status
comparison needs response metadata only. Start with a preview to identify
missing responses before sending traffic.

```bash
memoa-replay preview file -d ./captures --methods GET --compare-status --take 20
memoa-replay run file -d ./captures --methods GET --compare-status --take 20 --target https://staging.example.com
```

With `--compare-status`, a recorded 404 replayed as 404 passes, while a
recorded 201 replayed as 200 fails. Missing response metadata fails that
record without sending it. Other records continue. The comparison ignores
response bodies and elapsed time.

## Interpret results

Preview validates each request without authenticating or contacting a target.
It omits query strings. Both commands reject invalid destinations and truncated or
[redacted](configuration.md#redact-json-fields) request bodies. An intentionally omitted body is still replayed as empty.

By default, any received HTTP status counts as a completed exchange. Validation
errors, transport errors and requested comparisons that fail yield a nonzero
exit code. Results and summaries go to standard output. Validation errors and
per-record failures go to standard error. For storage failures, Memoa reports
the exception type and omits the SDK message, which can include credentials.

## Manage SQL retention

```bash
memoa-replay prune sqlite --database ./traffic.db --before 2025-01-01T00:00:00Z --limit 100
memoa-replay prune postgres --before 2025-01-01T00:00:00Z
```

| Option | Behavior |
| --- | --- |
| `--before` | Required UTC cutoff in `yyyy-MM-ddTHH:mm:ssZ` form. Future values are rejected. |
| `--limit` | Maximum rows in one batch, from 1 to 10,000. Defaults to 1,000. |
| `--apply` | Permanently delete this batch. The default counts rows without deleting anything. |

Use the [SQL retention guide](sinks/sql.md#expire-old-recordings) to check permissions
and review the cutoff. The operation spans the selected table, across all paths and methods.

## Migration

The old flat `--source` syntax and `--dry-run` flag have been removed.
For example, replace `--source file --directory ./captures --dry-run` with
`preview file --directory ./captures`. A preview never needs a target.
