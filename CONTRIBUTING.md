# Contributing to Cassy

[Documentation](docs/README.md) · [Architecture](docs/architecture.md) · [CI workflow](.github/workflows/ci.yml) · [Release guide](docs/releases.md)

Build from the repository root with the .NET 10 SDK. Install the ASP.NET Core 8 and 10 runtimes to test both supported targets.
Samples and benchmarks run on .NET 10.

## Build and test

```bash
dotnet --list-runtimes
dotnet build -c Release
dotnet test -c Release --no-build --filter "TestCategory!=Azurite"
```

Unset `CASSY_POSTGRES` and `CASSY_REDIS` to skip those integrations.
For a focused run, choose the project and framework you changed.

```bash
dotnet test tests/Cassy.Core.Tests -f net8.0
dotnet test tests/Cassy.Core.Tests -f net10.0
```

## Run integration tests

Use **disposable instances only**. Tests write and delete records.
The [workflow](.github/workflows/ci.yml) provisions all three services in CI.

| Service | Local setup |
| --- | --- |
| Azure Blob | Start Azurite on port 10000 with the command below. |
| PostgreSQL | Set `CASSY_POSTGRES` to a connection string for an isolated test database. |
| Redis | Set `CASSY_REDIS` to the test server's connection string. |

```bash
docker run --rm -p 127.0.0.1:10000:10000 mcr.microsoft.com/azure-storage/azurite
```

Leave Azurite running. In a separate terminal with the test connection strings configured, run the full suite.

```bash
dotnet test -c Release --no-build
```

## Find the code

| Change | Entry point |
| --- | --- |
| Capture, filters and delivery | [Cassy.Core](src/Cassy.Core) |
| Storage and retrieval | [Provider guides](docs/providers/README.md) and [shared implementations](src/Shared) |
| Selection, timing and HTTP requests | [Replay engine](src/Cassy.Replay.Core) |
| Command parsing and job management | [CLI](src/Cassy.Replay.Cli) · [Replay API](src/Cassy.Replay.Api) |
| Examples and benchmarks | [Samples](samples) · [Capture benchmark](docs/benchmarks.md) |

## Check the documentation

Run the link checker with PowerShell from the repository root. It follows local Markdown links from the README,
checks path casing against the Git index, validates heading references and parses fenced JSON examples.
Stage new files before running it so Git can see them.

```powershell
./eng/Test-Documentation.ps1
```

After the Release build, use Bash and curl on Linux to reproduce the CI walkthrough.
It compiles the complete programs from the README, API and custom provider guides on both targets.
It then starts the local sample on port 5080 with a fresh content root and previews its recording with both CLI runtimes.

```bash
bash eng/test-first-capture.sh
```

## Check a change

- Add a regression test for behavior changes. Keep both supported frameworks passing.
- Update the relevant [guide](docs/README.md) alongside option, command or API changes. Use synthetic data in examples.
- Check the [first capture](docs/getting-started.md) when changing the middleware, file provider or CLI.
- For capture performance changes, compare [benchmark runs](docs/benchmarks.md) on the same host.

## Pull requests

Discuss large changes in an issue first. Branch from master and follow [AGENTS.md](AGENTS.md). Review generated changes, run `dotnet format --verify-no-changes` and describe the motivation and verification in your pull request.
