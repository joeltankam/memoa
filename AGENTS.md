# AGENTS.md

Cassy captures and replays ASP.NET Core requests. Libraries and the CLI target .NET 8 and 10. Samples and benchmarks use .NET 10.

## Layout

- `src/`: application and library projects
- `tests/`: NUnit suites for both targets. SQLite and PostgreSQL share a suite.
- `eng/`: packaging files, test settings and verification scripts
- `docs/`: architecture and decision records
- `Directory.Build.props`, `Directory.Packages.props`: shared build settings and package versions
- `artifacts/`: all build output (ignored)

## Commands

Run from the repository root.

```sh
dotnet build                  # warnings are errors
dotnet test                   # all tests
dotnet test --filter "TestCategory!=Azurite"   # without Azurite
dotnet test tests/Cassy.Core.Tests --filter "FullyQualifiedName~CassyMiddlewareTests"
dotnet format --verify-no-changes
dotnet run --project samples/Cassy.Sample.Api
```

See [CONTRIBUTING.md](CONTRIBUTING.md) for disposable test services. Use synthetic recordings and replay only against controlled targets.

## Working rules

- A change is done when build, tests and `dotnet format --verify-no-changes` pass. Add or update tests with behavior changes.
- Keep diffs focused; do not reformat or refactor unrelated code.
- Ask before adding a dependency, changing the target framework or SDK, or editing CI workflows.
- Never commit secrets; use user secrets or environment variables.

## Detailed guidance

Read the matching file before editing:

| Editing | Read |
| --- | --- |
| `*.cs` | `.github/instructions/csharp.instructions.md` |
| `tests/**` | also `.github/instructions/tests.instructions.md` |
| `*.csproj`, `*.props`, `*.slnx` | `.github/instructions/msbuild.instructions.md` |

Task playbooks are in `.claude/skills/<name>/SKILL.md`: `add-project`, `manage-packages`, `write-tests`, `review-pr`, `write-docs`.
