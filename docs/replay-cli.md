# Replay CLI

[Documentation](README.md) / [Replay and operations](README.md#replay-and-operations)

Choose a verb, then a source. Start with a bounded preview and check the selection before sending requests.

| Command | Effect |
| --- | --- |
| `cassy-replay sources` | List supported storage backends. |
| `cassy-replay preview file -d ./captures --take 10` | Read and validate up to ten matches locally. |
| `cassy-replay run file -d ./captures --target https://staging.example.com --methods GET --take 10` | Send matching requests to the test origin. |
| `cassy-replay prune sqlite --database ./traffic.db --before 2025-01-01T00:00:00Z` | Count one expired batch. Deletion requires `--apply`. |

[Sources](#choose-a-source) · [Filters](#select-recordings) · [Live replay](#send-to-an-isolated-environment) · [Retention](#manage-sql-retention)

## Run from source

From the repository root, replace `cassy-replay` with
`dotnet run -f net10.0 --project src/Cassy.Replay.Cli --`.
The CLI uses Microsoft's System.CommandLine and targets .NET 8 and .NET 10.
Use `--help` after any verb or source to see its options. Required flags are
marked in source-specific help and checked before Cassy opens a connection.

```bash
dotnet run -f net8.0 --project src/Cassy.Replay.Cli -- preview sqlite --help
```

## Choose a source

| Command | Required settings | Options and notes |
| --- | --- | --- |
| `preview file` | `--directory` or `-d` | No additional flags. Searches recursively. |
| `preview sqlite` | `--database` | Opens an existing file in read-only mode |
| `preview postgres` | `--connection-string`, `-c` or `CASSY_POSTGRES` | Use a read-only database role |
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

The reader limits matches before deduplication. Repeated IDs can leave you with fewer than `--take` recordings.
The engine buffers the selection and sorts by capture time, preserving source
order for equal timestamps. With multiple workers, requests can finish out of
order. Use `--take` to limit memory. Deduplication resets between invocations.
It can reduce duplicate replay after storage retries but cannot make a write
idempotent on the target.

## Send to an isolated environment

```bash
cassy-replay run sqlite --database ./traffic.db \
  --target https://staging.example.com --methods GET \
  --path '/orders/**' --take 100 --deduplicate --parallelism 4 --delay 100
```

Supply an HTTP or HTTPS origin without a path. Requests carry
`X-Cassy-Replay: true`. The client does not follow redirects or maintain
a cookie jar. Replay strips recorded Authorization, Proxy-Authorization, Cookie,
X-Api-Key, the configured target authentication header and connection-specific
headers. Other custom headers may still contain credentials. Review your
[capture policy](configuration.md) before sending any traffic. Custom credentials
and body secrets are not detected automatically. Add header and query names to
`Capture.HeaderDenyList` and `Capture.QueryParameterDenyList`. Configure
`Capture.JsonPropertyDenyList` for sensitive JSON properties or disable body capture.

- `--timeline none` is the default. `--parallelism` bounds workers and
  `--delay` spaces dispatches in milliseconds.
- `--timeline relative` waits for the recorded interval after each response.
  It runs sequentially. Network latency adds to elapsed time.

Choose one authentication method per run. Command-line secrets can appear in
shell history, process listings and logs. Prefer a protected environment variable
injected by your secret manager. Pass its name with `--auth-oauth-client-secret-env CASSY_CLIENT_SECRET`.
Use HTTPS for credentialed targets.

| Method | Options |
| --- | --- |
| Bearer | `--auth-token` |
| Custom header | `--auth-header 'Name:Value'` |
| OAuth client credentials | `--auth-oauth-endpoint`, `--auth-oauth-client-id`, `--auth-oauth-client-secret-env` or `--auth-oauth-client-secret`, optional `--auth-oauth-scope` |

OAuth token endpoints require HTTPS. Only use `--auth-oauth-allow-http` in isolated
development. The issuer must return a nonempty bearer `access_token` and positive
integer `expires_in` seconds (number or decimal string) exceeding the default
60-second refresh buffer plus acquisition time. Missing expiry now fails.

## Compare deployments

Set `options.Capture.IncludeResponse = true` when recording. Status
comparison needs response metadata only. Start with a preview to identify
missing responses before sending traffic.

```bash
cassy-replay preview file -d ./captures --methods GET --compare-status --take 20
cassy-replay run file -d ./captures --methods GET --compare-status --take 20 --target https://staging.example.com
```

With `--compare-status`, a recorded 404 replayed as 404 passes, while a
recorded 201 replayed as 200 fails. Missing response metadata fails that
record without sending it. Other records continue. The comparison ignores
response bodies and elapsed time.

## Interpret results

A successful preview for one selected recording prints two lines.

```text
[PREVIEW] GET /hello
Preview complete: 1 total, 1 succeeded, 0 failed
```

A zero total means nothing matched. Check the [directory and filters](troubleshooting.md#no-recordings) before a live run.

Preview validates each request without authenticating or contacting a target.
It omits query strings. Both commands reject invalid recorded paths and truncated or
[redacted](configuration.md#redact-json-fields) request bodies. An intentionally omitted body is still replayed as empty.

By default, any received HTTP status counts as a completed exchange. Validation
errors, transport errors and requested comparisons that fail yield a nonzero
exit code. Results and summaries go to standard output. Validation errors and
per-record failures go to standard error. For storage failures, Cassy reports
the exception type and omits the SDK message, which can include credentials.

The exit code is `0` for success, `1` for a handled failure and `130` when an active command observes cancellation.

## Manage SQL retention

```bash
cassy-replay prune sqlite --database ./traffic.db --before 2025-01-01T00:00:00Z --limit 100
cassy-replay prune postgres --before 2025-01-01T00:00:00Z
```

| Option | Behavior |
| --- | --- |
| `--before` | Required UTC cutoff in `yyyy-MM-ddTHH:mm:ssZ` form. Future values are rejected. |
| `--limit` | Maximum rows in one batch, from 1 to 10,000. Defaults to 1,000. |
| `--apply` | Permanently delete this batch. The default counts rows without deleting anything. |

Use the [SQL retention guide](providers/sql.md#expire-old-recordings) to check permissions
and review the cutoff. The operation spans the selected table, across all paths and methods.
