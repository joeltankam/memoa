# Cassy

Cassy captures ASP.NET Core HTTP traffic and replays stored requests against an isolated target.
See [AGENTS.md](../AGENTS.md) for working rules, [architecture](../docs/architecture.md) for the data flow and [contributing](../CONTRIBUTING.md) for local setup.

## Find the change

- `src/Cassy.Core` owns middleware, filtering, redaction and delivery. Keep storage SDKs in `src/Cassy.Providers.*`.
- `IRequestWriter` receives recordings. `IRequestReader` supplies them for replay. A write-only provider need not implement reading.
- `src/Cassy.Replay.Core` owns selection, timing and request construction. Keep command parsing in `Cassy.Replay.Cli` and endpoint authorization and jobs in `Cassy.Replay.Api`.
- Check every project linking a changed `src/Shared` file. For example, both replay hosts use `ReplayHttp.cs`.

## Preserve behavior

- Capture must leave the request readable, invoke the application once and preserve its response and exceptions. Apply configured limits and redaction before delivery.
- Use synthetic recordings. Never log credentials or commit real captures. Live replay can repeat writes. Use only a controlled target and keep preview free of outbound replay requests.

## Validate from the repository root

Use the .NET 10 SDK and ASP.NET Core 8 and 10 runtimes. Check installed runtimes with `dotnet --list-runtimes`.
For local tests without services, unset `CASSY_POSTGRES` and `CASSY_REDIS` before running these commands.

```bash
dotnet build -c Release
dotnet test -c Release --no-build --filter "TestCategory!=Azurite"
```

- For full integration coverage, use disposable PostgreSQL, Redis and Azurite instances as described in CONTRIBUTING.md. Tests delete data. Run the test command without the filter.
- For middleware, file provider or CLI changes, run `bash eng/test-first-capture.sh` on Linux after the Release build. Compare capture benchmarks on the same host for performance changes.
- Keep each commit buildable. Include regression tests and [affected guides](instructions/docs-sync.instructions.md) with behavior changes. Use a focused prefix such as `fix:`, `feat:`, `test:`, `refactor:`, `docs:` or `ci:`.
- Report the checks run, failures and skipped coverage with reasons.
