# AGENTS.md

Cassy captures and replays ASP.NET Core requests. Libraries and the CLI target .NET 8 and 10. Samples and benchmarks use .NET 10.

## Layout

- `src/`: application and library projects
- `tests/`: NUnit suites for both targets. SQLite and PostgreSQL share a suite.
- `eng/`: packaging files, test settings and verification scripts
- `docs/`: architecture and decision records
- `Directory.Build.props`, `Directory.Packages.props`: shared build settings and package versions
- `artifacts/`: all build output (ignored)

## Find the change

- `src/Cassy.Core` owns middleware, filtering, redaction and delivery. Keep storage SDKs in `src/Cassy.Providers.*`.
- `IRequestWriter` receives recordings. `IRequestReader` supplies them for replay. A write-only provider need not implement reading.
- `src/Cassy.Replay.Core` owns selection, timing and request construction. Keep command parsing in `Cassy.Replay.Cli` and endpoint authorization and jobs in `Cassy.Replay.Api`.
- Check every project linking a changed `src/Shared` file. For example, both replay hosts use `ReplayHttp.cs`.

## Preserve behavior

- Capture must leave the request readable, invoke the application once and preserve its response and exceptions. Apply configured limits and redaction before delivery.
- Use synthetic recordings. Never log credentials or commit real captures. Live replay can repeat writes. Use only a controlled target and keep preview free of outbound replay requests.

## Commands

Run from the repository root with the .NET 10 SDK and ASP.NET Core 8 and 10 runtimes.

```sh
dotnet build -c Release
dotnet test -c Release --no-build
dotnet test -c Release --no-build --filter "TestCategory!=Azurite"   # without Azurite
dotnet test tests/Cassy.Core.Tests -c Release --filter "FullyQualifiedName~CassyMiddlewareTests"
dotnet format --verify-no-changes
dotnet run --project samples/Cassy.Sample.Api
```

Tests delete data. Follow [CONTRIBUTING.md](CONTRIBUTING.md) for disposable services. For local runs without services, unset `CASSY_POSTGRES` and `CASSY_REDIS` and use the Azurite exclusion above.

## Working rules

- A change is done when build, tests and `dotnet format --verify-no-changes` pass. Update tests and affected guides with behavior changes. Report failed and skipped checks.
- Keep diffs focused; do not reformat or refactor unrelated code.
- Use a focused commit prefix such as `fix:`, `feat:`, `build:` or `docs:`.
- For middleware, file provider or CLI changes, run `bash eng/test-first-capture.sh` on Linux after the Release build. Compare performance on the same host.
- Ask before adding a dependency, changing the target framework or SDK, or editing CI workflows.
- Never commit secrets; use user secrets or environment variables.

## Detailed guidance

Read the matching file before editing:

| Editing | Read |
| --- | --- |
| `*.cs` | `.github/instructions/csharp.instructions.md` |
| `tests/**` | also `.github/instructions/tests.instructions.md` |
| Projects, solution, MSBuild, scripts and CI | `.github/instructions/msbuild.instructions.md` |
| Behavior changes | `.github/instructions/docs-sync.instructions.md` |
| Documentation | `.github/instructions/markdown.instructions.md` |
| Storage and delivery | `.github/instructions/providers.instructions.md` |
| Replay | `.github/instructions/replay.instructions.md` |

Task playbooks are in `.claude/skills/<name>/SKILL.md`: `add-project`, `manage-packages`, `write-tests`, `review-pr`, `write-docs`.
