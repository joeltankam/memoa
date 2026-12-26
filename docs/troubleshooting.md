# Troubleshooting

[Documentation](README.md) / [Replay and operations](README.md#replay-and-operations)

Find the first point where the expected result disappears. Start with a synthetic request you can identify by path and time.
Keep credentials, personal data and full recording contents out of logs and issue reports.

| Symptom | Check first |
| --- | --- |
| Missing file or empty preview | [Capture and storage](#no-recordings) |
| A request is missing a body or header | [Capture policy](#missing-fields) |
| Dropped or repeated recordings | [Delivery and retries](#drops-and-duplicates) |
| Preview works but a live comparison fails | [Replay validation](#replay-failures) |
| A replay job is rejected or disappears | [API limits and job history](#replay-api-errors) |

## No recordings

1. **Check the request.** In the [local sample](getting-started.md), `GET /hello` is recorded and `GET /health` is excluded.
   Check the method, full path and [glob syntax](filtering.md#glob-syntax). Set the sampling rate to `1` for a controlled local test.
2. **Check registration.** Register a destination through `WriteTo` and call `UseCassy()` before the endpoint.
   An exception that escapes the downstream pipeline prevents submission.
3. **Check delivery.** Compare `cassy.requests.captured` with `cassy.requests.written` and `cassy.requests.failed`.
   Background writes can finish after the response. A disabled middleware bypasses the counters.
4. **Check the source.** Verify the directory, account, database or stream. Use an absolute path for files if the app and CLI
   have different working directories. Remove time and path filters for one bounded preview.

```bash
cassy-replay preview file -d ./captures --take 1
```

The CLI reports a missing directory as an error. An existing empty directory can return a successful preview with zero matches.
The local sample uses `samples/Cassy.Sample.Local/captures` when started from its project.

## Missing fields

- **Request body absent.** Check `IncludeBody`, `BodyExcludePathPatterns` and the incoming `Content-Length`.
  A chunked request without a declared length still produces metadata.
- **Response status absent.** Enable `IncludeResponse` before capturing new requests. Response bodies also require `IncludeResponseBody`.
- **Header absent.** Check `IncludeHeaders`, the allow list and the deny list in that order. A denial wins.
- **JSON contents absent.** Inspect `Redacted` and `Truncated`. [JSON redaction](configuration.md#redact-json-fields) can suppress a whole body
  if filtering would leave an incomplete or invalid document.

## Drops and duplicates

Use the [drop reason](observability.md#read-the-metrics) to separate a full queue from an enqueue timeout or shutdown.
Check provider write latency and retries before increasing workers. The [recovery checklist](operations.md#diagnose-slow-or-failed-writes)
explains how to verify that storage has caught up.

A write can succeed before the client times out. Repeated IDs may be retries. `--deduplicate` keeps the first occurrence within one
selection. It cannot prevent duplicate side effects across jobs. See [retry behavior](pipeline.md#background-retries-and-duplicate-writes).

## Replay failures

| Observation | Action |
| --- | --- |
| A preview rejects a request | Check the stored path and body. Capture fresh synthetic data if the body was redacted or truncated. |
| `--compare-status` fails in preview | Check for a recorded response. The basic file sample does not capture status. |
| An HTTP 500 counts as success | Enable [status comparison](replay-cli.md#compare-deployments) to flag a difference from the recorded status. |
| The target returns 401 | Configure test credentials. Recorded authorization and cookies are stripped during replay. |
| The target returns a redirect | Inspect the target origin. Cassy's CLI and API do not follow redirects. |

## Replay API errors

| HTTP status | What to check |
| --- | --- |
| 400 | Check the range, `take`, job fields and timing. A live job also needs a server-configured target. |
| 401 or 403 | Check the API key header and the host's authorization policy. Target credentials are separate. |
| 404 | Check the route prefix and job ID. Poll the same process. Restarts and history eviction remove jobs. |
| 429 | Wait for an active job to finish. The API has no waiting queue. |

See the [API reference](replay-api.md) for request examples and job limits.
