---
description: Rules for project files, MSBuild props and the solution file
applyTo: "**/*.{csproj,props,targets,slnx},global.json,eng/**/*.{ps1,sh,runsettings},.github/workflows/*.yml,.github/release.yml"
---

# MSBuild

- Package versions live in `Directory.Packages.props` (central package management), so a `PackageReference` has no `Version`.
- Shared settings belong in `Directory.Build.props` (`tests/Directory.Build.props` for tests). A `.csproj` holds only what is specific to that project.
- A nested `Directory.Build.props` must import its parent, as `tests/` does.
- Fix warnings instead of weakening `TreatWarningsAsErrors`, `NoWarn` or analyzer severities. If a suppression is justified, make it as narrow as possible and say why.
- `IsPublishable` and `IsPackable` default to `false`; enable them only in projects that are deployed or packed.
- Add projects to the solution with `dotnet sln add`.
- Build output goes to `artifacts/`; do not hard-code `bin/` or `obj/` paths.

## Scripts

- In PowerShell scripts, enable `Set-StrictMode -Version Latest` and `$ErrorActionPreference = 'Stop'` after parameter declarations. Check `$LASTEXITCODE` immediately after native commands.
- Use approved Verb-Noun functions, named parameters and full cmdlet names. Resolve paths from `$PSScriptRoot`. Use `-LiteralPath` for exact filenames and `try/finally` for cleanup.
- In Bash, use `set -euo pipefail`, quote expansions and trap cleanup of owned processes and temporary directories. Run `bash -n` on each changed script, then exercise success and failure cases.

## Build and packaging

- Align SDK setup in CI and Copilot with `global.json` and the targets in `Directory.Build.props`.
- Put rules that depend on project values such as `IsPackable` in `Directory.Build.targets`. Use `GlobalPackageReference` for repository-wide analyzers.
- Run tests through `dotnet test`. Keep `RunSettingsFilePath` aligned with `eng/Tests.runsettings` and verify CI still produces TRX and coverage after test tooling changes.
- Run `dotnet build -c Release` before `dotnet pack Cassy.slnx -c Release --no-build -o ./artifacts/pack`. Start with an empty output directory.
- Inspect `lib/<tfm>` for libraries and `tools/<tfm>/any` for the CLI on net8.0 and net10.0. Test the packaged CLI with `--help` and a local file preview.

## Release safeguards

- Test `bash eng/release-version.sh v1.2.3-rc.1` and rejection of `v1.2` locally. See [release checks](../../docs/releases.md) for package version verification.
- Keep checks read-only. Publish verified artifacts only on version tag pushes after docs, tests and package checks pass. Preserve NuGet Trusted Publishing in the `nuget` environment.
- Limit `id-token: write` to NuGet publishing and `contents: write` to the subsequent GitHub release. Reuse the verified packages for both steps.
