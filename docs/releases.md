# Build and verify packages

[Documentation](README.md) / [Development](README.md#development)

## Development builds

A push to `master` runs the [CI workflow](../.github/workflows/ci.yml).
The verification job uploads packages, test results and coverage. Only a
version tag triggers publication. The development version comes from
[Version.props](../Version.props).

To inspect packages locally, run these Bash commands from the repository root
with the .NET 10 SDK, both ASP.NET Core runtimes and an empty output directory.

```bash
dotnet build -c Release
for project in src/*/*.csproj; do
  if [[ "$project" != *.Tests.csproj ]]; then
    dotnet pack "$project" -c Release --no-restore -o ./artifacts/pack
  fi
done
dotnet tool install Memoa.Replay.Cli --tool-path ./artifacts/tools --source ./artifacts/pack --prerelease
./artifacts/tools/memoa-replay sources
```

## Check a release candidate locally

The [version script](../build/release-version.sh) accepts `vMAJOR.MINOR.PATCH`
with an optional prerelease suffix. For example, `v1.2.3-rc.1` selects
`1.2.3-rc.1` for packages and `1.2.3` for the assembly version. Build metadata
and leading zeros in numeric identifiers are rejected.

This local example checks the version without creating a tag or publishing.

```bash
(
  set -e
  settings=$(bash build/release-version.sh v1.2.3-rc.1)
  while IFS= read -r setting; do export "$setting"; done <<< "$settings"
  dotnet msbuild src/Memoa.Core/Memoa.Core.csproj -getProperty:Version
  dotnet pack src/Memoa.Replay.Cli -c Release -o ./artifacts/rc
)
```

## Release checks

1. Review the [changelog](../CHANGELOG.md), [migration notes](migration.md)
   and latest successful verification run for the commit being released.
2. Check both framework binaries in each package and run a preview using
   the packaged tool. CI also checks the filename against the tag version.
3. Treat pushing a version tag as a publication action. After verification,
   the workflow downloads those packages and uses the repository's configured
   NuGet credential to publish them. Existing versions are skipped.

A failed release should be investigated from the workflow logs. Use a new
version if a published package needs a correction.
