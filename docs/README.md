# Cassy documentation

[Repository](../README.md) · [Samples](samples.md) · [Troubleshooting](troubleshooting.md)

**New to Cassy?** [Capture and preview your first request](getting-started.md) with a local ASP.NET Core app.
The guides describe `master`. Libraries and the replay CLI support .NET 8 and .NET 10. Building the repository requires the .NET 10 SDK.

## Choose a workflow

| I want to… | Follow these guides |
| --- | --- |
| Reproduce a bug | [Capture one route](filtering.md) → [Preview](replay-cli.md#select-recordings) → [Replay safely](operations.md#replay-safely) |
| Check a new deployment | [Record response status](configuration.md) → [Compare deployments](replay-cli.md#compare-deployments) |
| Automate a replay | [Host the API](replay-api.md) → [Limit concurrent jobs](replay-api.md#bound-memory-and-concurrency) |
| Investigate missing data | [Find the symptom](troubleshooting.md) → [Read the metrics](observability.md) → [Tune delivery](pipeline.md) |
| Limit sensitive data | [Redact JSON](configuration.md#redact-json-fields) → [Set retention](operations.md#set-a-retention-policy) |

## Capture and storage

- [Configuration reference](configuration.md) covers defaults, `appsettings.json`, environment overrides and field exclusions.
- [Filtering](filtering.md) explains path globs, HTTP methods and sampling.
- [Delivery pipeline](pipeline.md) covers inline writes, bounded queues, retries, duplicates and shutdown.
- [Compare providers](providers/README.md) to choose storage, combine destinations or log to Serilog.

| Local and relational | Object storage | Streams and logs |
| --- | --- | --- |
| [Files](providers/file.md) | [Azure Blob](providers/azure-blob-storage.md) | [Redis Streams](providers/redis.md) |
| [SQLite](providers/sql.md#sqlite) · [PostgreSQL](providers/sql.md#postgresql) | [Amazon S3](providers/amazon-s3.md) | [Serilog](providers/README.md#serilog) |

## Replay and operations

- [CLI reference](replay-cli.md) covers `sources`, `preview`, `run` and `prune`.
- [REST API](replay-api.md) covers authentication, selections, job status and cancellation.
- [Operations](operations.md) covers access, retention, recovery and replay isolation.
- [SQL retention](providers/sql.md#expire-old-recordings) shows how to count rows before deleting a bounded batch.
- [Observability](observability.md) maps counters and spans to the [Kubernetes and Grafana demo](../deploy/demo/README.md).

## Development

- [Architecture](architecture.md) traces a request through the middleware, storage and replay engine.
- [Custom provider guide](custom-providers.md) shows how to write a destination and expose it for replay.
- [Benchmark report](benchmarks.md) measures capture overhead and recovery after a provider stalls.
- [Contributing](../CONTRIBUTING.md) covers builds and tests. [Release guide](releases.md) covers packaging and version checks.
- [Architecture decisions](adr/0001-record-architecture-decisions.md) explains how to record significant design choices.
