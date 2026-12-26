---
applyTo: 'build/**/*.ps1,build/**/*.runsettings,build/**/*.sh,.github/workflows/*.yml,.github/release.yml,*.props,*.targets,**/*.csproj,global.json'
---

# Build and release checks

## Scripts

- In PowerShell scripts, enable `Set-StrictMode -Version Latest` and `$ErrorActionPreference = 'Stop'` after parameter declarations. Check `$LASTEXITCODE` immediately after native commands.
- Use approved Verb-Noun functions, named parameters and full cmdlet names. Resolve paths from `$PSScriptRoot`. Use `-LiteralPath` for exact filenames and `try/finally` for cleanup.
- In Bash, use `set -euo pipefail`, quote expansions and trap cleanup of owned processes and temporary directories. Run `bash -n` on each changed script, then exercise success and failure cases.

## Build and packaging

- Align SDK setup in CI and Copilot with `global.json` and the targets in `Directory.Build.props`. Keep dependency versions centralized in `Directory.Packages.props`.
- Keep defaults in `Directory.Build.props`. Put rules that depend on project values such as `IsPackable` in `Directory.Build.targets`. Use `GlobalPackageReference` for repository-wide analyzers.
- Run tests through `dotnet test`. Keep `RunSettingsFilePath` aligned with `build/Tests.runsettings` and verify CI still produces TRX and coverage after test tooling changes.
- Run `dotnet build -c Release` before `dotnet pack Cassy.slnx -c Release --no-build -o ./artifacts/pack`. Start with an empty output directory.
- Inspect `lib/<tfm>` for libraries and `tools/<tfm>/any` for the CLI on net8.0 and net10.0. Test the packaged CLI with `--help` and a local file preview.

## Release safeguards

- Test `bash build/release-version.sh v1.2.3-rc.1` and rejection of `v1.2` locally. See [release checks](../../docs/releases.md) for package version verification.
- Keep checks read-only. Publish verified artifacts only on version tag pushes after docs, tests and package checks pass. Preserve NuGet Trusted Publishing in the `nuget` environment.
- Limit `id-token: write` to NuGet publishing and `contents: write` to the subsequent GitHub release. Reuse the verified packages for both steps.
