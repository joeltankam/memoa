# Changelog

## Unreleased

Memoa libraries and the replay CLI target .NET 8 and .NET 10. Building this
checkout requires the .NET 10 SDK. Start with the [migration guide](docs/migration.md)
if you use an earlier build.

### Capture and storage

- Truncated responses now report the full byte count in `RecordedBody.Length`.
- Added [SQLite and PostgreSQL](docs/sinks/sql.md) with one recording per ID,
  indexed capture times and preview-first retention batches.
- Added bounded queue waits, drop accounting and opt-in per-sink retries.
  See [delivery guarantees](docs/pipeline.md).
- Reduced request body allocations and avoided response buffering when only
  metadata is requested. See the [benchmark results](docs/benchmarks.md).
- Added query exclusions, body exclusions and [JSON field redaction](docs/configuration.md#redact-json-fields).
  Configured path and method allow lists now narrow capture correctly.
- File writes publish completed JSON by rename. Redis readers page through
  streams. Object storage queries now span date boundaries.
- Repeated file, S3, Azure Blob and Redis sink registrations retain their own
  destinations. A sink timeout no longer skips later inline writes.

### Replay

- `StaticHeaderProvider` now replaces matching recorded credentials instead of
  sending them alongside the target credential.
- Added `sources`, `preview`, `run` and `prune` commands using System.CommandLine.
  See the [CLI reference](docs/replay-cli.md).
- Added ID deduplication, bounded selection, relative timing and optional
  HTTP status comparison. Replay rejects truncated and redacted request bodies.
- The [API](docs/replay-api.md) bounds active jobs and history, validates
  filters and uses server-managed destinations and credentials.
- Replay preserves source order for timestamp ties. The CLI reports storage
  failures without printing raw SDK exception messages.

### Breaking changes

- Retired .NET 6, the flat `--source` syntax, per-job target and credential
  overrides, and the unused `StatusCodeRanges` option.
- Serilog now omits request bodies, headers and query strings by default.
- Redis paging requires Redis 6.2 or newer. The API defaults to 100 records
  per job or listing and two active jobs per server process.

### Operations

- Added an [ASP.NET Core demo](deploy/demo/README.md) with Kubernetes manifests,
  Prometheus metrics and a Grafana dashboard.
- CI tests both runtimes, verifies every package and runs the packaged CLI.
  [Release builds](docs/releases.md) derive their version from the release tag.
