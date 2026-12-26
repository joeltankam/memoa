---
applyTo: 'src/**/*.cs,src/**/*.csproj,tests/**/*.cs,tests/**/*.csproj,*.props,*.targets,*.slnx,samples/**/*.cs,benchmarks/**/*.cs,eng/**/*.sh,.github/workflows/*.yml'
---

# Match documentation to behavior

Check public signatures, binding keys, defaults and observable behavior against the diff. Update affected guides in the same commit.
Paths below are relative to `docs/` unless marked as repository root.

| Change | What to verify |
| --- | --- |
| Capture options or binding | `configuration.md` names, types, units, defaults and JSON keys. Check the root README and `getting-started.md` examples. |
| Filtering, sampling or redaction | `filtering.md` precedence, exclusions and examples showing what is recorded. |
| Queue, retries or shutdown | `pipeline.md` limits and failure outcomes. Check `operations.md` and `troubleshooting.md` for recovery steps. |
| Logs, metrics or traces | `observability.md` instrument names, units and tags. Check matching panels in root `deploy/demo/grafana.json`. |
| Provider or storage format | `providers/README.md`, provider guide and `custom-providers.md`. Verify registration, read support, retention and CLI source names. |
| Replay command or endpoint | `replay-cli.md` flags, defaults and examples. `replay-api.md` routes, auth, DTOs and status codes. Check both for shared changes. |
| Package or dependency | Root README, `README.md` and `architecture.md`. Verify package names and dependency direction against project references. |
| Samples, benchmarks or publishing | Update `samples.md`, `benchmarks.md` or `releases.md` with executable commands and prerequisites. |

Follow the [Markdown checks](markdown.instructions.md) for changed examples and links.
