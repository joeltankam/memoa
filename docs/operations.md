# Operate Cassy

[Documentation](README.md) / [Replay and operations](README.md#replay-and-operations)

[Before capture](#before-recording-traffic) · [Retention](#set-a-retention-policy) · [Recovery](#diagnose-slow-or-failed-writes) · [Safe replay](#replay-safely)

## Before recording traffic

1. Choose a narrow path and method allow list. Start with metadata only.
   [Filter examples](filtering.md) and [capture options](configuration.md) cover both steps.
2. Send synthetic traffic with test values in headers, query strings, routes
   and bodies. Inspect the stored JSON, log events and traces. Paths, route
   values and correlation IDs can contain personal data even with bodies disabled.
3. Decide who can read recordings, where backups go and when each copy expires.
   Restrict the storage identity to its own directory, schema, stream or prefix.
   Keep the management API out of public routing and exclude it from capture.

## Set a retention policy

Cassy does not run a background deletion service. Select a retention period
with the owner of the recorded data and apply it at the destination.

| Backend | Control | Check |
| --- | --- | --- |
| File | Rotate closed date partitions outside the web root | Confirm the oldest retained file and available disk space |
| S3 and Azure | Expire objects under a dedicated prefix | Include older versions and soft-deleted copies in the policy |
| SQLite and PostgreSQL | [Prune one indexed batch](providers/sql.md#expire-old-recordings) | Preview the row count for a UTC cutoff and test batches on a copy |
| Redis | Set `MaxLength` | Monitor stream length and memory. Approximate trimming allows overshoot |
| Serilog | Configure log and export retention | Check downstream log stores and access rules |

## Diagnose slow or failed writes

- **Depth rises and drops start.** Compare per-provider write durations with the
  arrival rate. Reduce sampling or recorded body limits while investigating.
  Adding workers helps only if the destination has capacity.
- **Retries rise.** Check storage latency, network errors and timeouts. Enabling
  retries holds workers longer. A completed write followed by a timeout can
  produce duplicates. Review [pipeline behavior](pipeline.md).
- **Writes recover.** Verify that depth returns to baseline, successful writes
  resume and losses stop growing. Compare IDs in the destination. A drained
  queue cannot recover dropped records. See the [stalled provider experiment](benchmarks.md).

Track [metrics and traces](observability.md) in the application or try the
[Prometheus and Grafana demo](../deploy/demo/README.md).

## Replay safely

For [API jobs](replay-api.md#bound-memory-and-concurrency), size the per-process
job limit and the per-job record limit together. If the API returns 429, check
running jobs before retrying. Overlapping jobs can send the same request twice.

1. Use a read-only source identity. Inspect a small, time-bounded selection
   with [preview](replay-cli.md). Check for omitted, redacted, truncated or binary bodies.
2. Choose a separate target with test credentials, isolated databases and
   outbound access restricted to test services. Disable real payments,
   notifications and downstream writes. Exclude replay traffic from capture.
3. Start with a low request count and one worker. Check response statuses at
   the target. Use
   [status comparison](replay-cli.md#compare-deployments) to flag changed
   responses. By default an HTTP 500 counts as a completed exchange.
4. Where writes are intentional, use target-side idempotency. Selection-level
   deduplication does not cover separate jobs. Cancellation cannot undo
   requests that have already reached the destination.
