# Memoa documentation

[Run the first capture](getting-started.md) · [Try a sample](samples.md) · [Upgrade an existing app](migration.md)

## Capture

| Task | Guide |
| --- | --- |
| Limit traffic to chosen routes and methods | [Filters and globs](filtering.md) |
| Control bodies, headers, query strings and sampling | [Configuration reference](configuration.md) |
| Pick storage, logging and retention | [Compare sinks](sinks/README.md) |
| Handle bursts and temporary storage outages | [Queue capacity, retries and shutdown](pipeline.md) |

## Inspect and replay

Begin with a small selection of GET requests. Preview it before connecting to an isolated test environment.

- [Replay CLI](replay-cli.md) covers sources, filters, authentication and timing.
- [Replay API](replay-api.md) covers protected endpoints and job management.
- [Operations](operations.md) covers recovery and replay isolation.
- [SQL retention](sinks/sql.md#expire-old-recordings) shows how to preview and prune a bounded batch.

## Deploy and extend

- [Metrics and traces](observability.md) and [Kubernetes demo with Prometheus and Grafana](../deploy/demo/README.md)
- [Architecture](architecture.md) and [custom sinks](custom-sinks.md)
- [Performance case study and reproducible benchmark](benchmarks.md)
- [Build and test](../README.md#development) and [CI workflow](../.github/workflows/ci.yml)
- [Package verification and release builds](releases.md) and [changelog](../CHANGELOG.md)
