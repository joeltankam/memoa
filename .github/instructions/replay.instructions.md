---
applyTo: 'src/Cassy.Replay.*/**/*.cs,src/Shared/ReplayHttp.cs'
---

# Replay boundaries

## Selection and execution

- Keep shared selection and dispatch behavior in `RequestReplayer`. Check filtering, optional ID deduplication, capture-time ordering and request limits with out-of-order and duplicate recordings.
- Preserve relative timing for sequential playback and the configured concurrency bound for parallel runs. Propagate cancellation during delays and HTTP calls.
- Preview may read storage. Assert that it sends no replay or token requests. Check invalid recordings and status comparison separately from transport failures.

## Destination and access

- Build the destination from the configured target. Recorded hosts and paths must never change its origin. Keep automatic redirects and cookie storage disabled in both hosts.
- Target credentials must replace conflicting recorded values. Assert the outgoing headers with synthetic credentials and check that diagnostics omit secrets.
- Keep the API target server-controlled. With a target configured, require a policy or API key unless the host explicitly opts into anonymous replay. Enforce both checks when both are configured.
- For shared changes, exercise [CLI](../../docs/replay-cli.md) and [API](../../docs/replay-api.md) behavior, including rejected inputs.
