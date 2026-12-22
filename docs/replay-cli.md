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
Use `--help` after any verb or source to see its options.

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

The engine buffers the selection and sorts by capture time. Use `--take` to
limit memory. Deduplication resets between invocations. It can reduce duplicate
replay after storage retries but cannot make a write idempotent on the target.

## Send to an isolated environment

```bash
memoa-replay run sqlite --database ./traffic.db \
  --target https://staging.example.com --methods GET \
  --path '/orders/**' --take 100 --deduplicate --parallelism 4 --delay 100
```

Supply an HTTP or HTTPS origin without a path. Requests carry
`X-Memoa-Replay: true`. The client does not follow redirects or maintain
a cookie jar. Recorded headers can contain credentials. Review your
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

## Interpret results

Preview output omits query strings. Live output reports each HTTP status.
A response, including a 4xx or 5xx, counts as a completed exchange. Transport
errors count as failures. Exit code 0 means no transport failures. Invalid
commands and failed runs return a nonzero exit code.

## Migration

The old flat `--source` syntax and `--dry-run` flag have been removed.
For example, replace `--source file --directory ./captures --dry-run` with
`preview file --directory ./captures`. A preview never needs a target.
