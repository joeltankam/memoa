# Upgrade an existing application

[Documentation](README.md) / [Development](README.md#development)

These changes describe the `master` branch. Check the [changelog](../CHANGELOG.md) for your version.
Upgrade the capture, sink and replay packages together. Test against a copy of your recordings before resuming automation.

## Build and configure capture

- Target .NET 8 or .NET 10. Support for .NET 6 has ended. Use the .NET 10 SDK for repository builds.
- Remove `StatusCodeRanges`. It never filtered recordings. Enable response metadata and check the status in a [custom sink](custom-sinks.md).
- Recheck explicit method and path include lists. Nonempty configuration lists now replace the built-in allow lists.
- Review [field exclusions](configuration.md#default-exclusions). Disabling header capture affects requests and responses.
- Serilog now requires explicit opt-in for `IncludeRequestBody`, `IncludeHeaders` and `IncludeQueryString`.

## Update storage

| Destination | Migration check |
| --- | --- |
| Files | Keep paths inside the configured directory. Readers skip symbolic links. |
| Redis | Use Redis 6.2 or newer for paged reads. Pass a connection string for a dedicated client. |
| SQL | Provision the [table and index](sinks/sql.md#schema-and-permissions) or allow creation on first write. |
| Multiple sinks | Check each configured destination. Repeated registrations retain separate settings. Choose an explicit replay source. |

Readers filter by the timestamp inside the recording. Verify range queries against known capture times.

## Replace legacy commands

| Previous syntax | Current syntax |
| --- | --- |
| `--source file --directory ./captures --dry-run` | `preview file --directory ./captures` |
| `--source file --target URL --directory ./captures` | `run file --target URL --directory ./captures` |

Start with [preview](replay-cli.md) and a small `--take`. Truncated and redacted request bodies now fail validation.
Supply test credentials. Recorded Authorization, Proxy-Authorization, Cookie, X-Api-Key and the configured authentication header are stripped.

## Update API clients

Move `targetBaseUrl` and `authentication` out of job JSON. Set `TargetBaseUrl` and `TargetAuthentication` on the server.
Replace `authBearerToken` with server-side `TargetAuthentication.BearerToken`. Unknown fields now return HTTP 400.

- Send `"dryRun": true` for a preview. Omitting it requests live replay.
- Check [job limits](replay-api.md#bound-memory-and-concurrency). The defaults are 100 records and two active jobs per process.
- Handle HTTP 429 by waiting for an active job to finish.
- Save results externally when you need history across restarts. The default `CompletedJobLimit` retains 100 finished jobs in memory.

Complete the [operations checklist](operations.md) before enabling retries or live jobs.
