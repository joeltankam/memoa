# Cassy

Cassy captures ASP.NET Core traffic and replays stored HTTP requests.
Start in `src/Cassy.Core` for middleware and delivery, `src/Cassy.Providers.*` for storage,
and `src/Cassy.Replay.Core` for behavior shared by the CLI and API.

- Keep capture failures from changing the application's response. Check redaction before persisting or logging data.
- Use synthetic recordings and local test targets. Replay can send credentials and repeat writes.
- Include regression tests and affected guides with behavior changes. Keep commits focused and independently testable.

## Verify from the repository root

Use the .NET 10 SDK and ASP.NET Core 8 and 10 runtimes. Build with `dotnet build -c Release`.
For a local run, leave `CASSY_POSTGRES` and `CASSY_REDIS` unset and run
`dotnet test -c Release --no-build --filter "TestCategory!=Azurite"`.
Use only disposable services for integrations. Tests delete data. See [CONTRIBUTING.md](../CONTRIBUTING.md).

For middleware, file provider or CLI changes, run `bash build/test-first-capture.sh` on Linux
after the Release build. Report checks skipped and why.
