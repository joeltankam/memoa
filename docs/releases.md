# Build and verify packages

[Documentation](README.md) / [Development](README.md#development)

## Development builds

Pull requests and pushes to `master` run [CI](../.github/workflows/ci.yml).
The build job restores and builds once, packs the solution and checks the examples.
The test job downloads compiled tests and runs them against disposable services.
The packages job inspects the archives and smoke-tests the packaged CLI on both
runtimes. Documentation and version checks run independently.

The .NET SDK combines `VersionPrefix` and `VersionSuffix` into `Version`.
All Cassy packages use that version. [Directory.Build.props](../Directory.Build.props)
sets development defaults only when neither a prefix nor a full version is supplied.

| Build | VersionPrefix | VersionSuffix | NuGet version |
| --- | --- | --- | --- |
| Local or branch build | `0.0.1` | `pre` | `0.0.1-pre` |
| Tag `v1.2.3-rc.1` | `1.2.3` | `rc.1` | `1.2.3-rc.1` |
| Tag `v1.2.3` | `1.2.3` | Empty | `1.2.3` |

For a one-off local build, use `dotnet pack -c Release -p:Version=1.2.3-beta.2`.
If you build and pack separately, supply the same version to both commands.

To inspect packages locally, run these Bash commands from the repository root
with the .NET 10 SDK, both ASP.NET Core runtimes and an empty output directory.

```bash
dotnet build -c Release
dotnet pack Cassy.slnx -c Release --no-build -o ./artifacts/pack
dotnet tool install Cassy.Replay.Cli --tool-path ./artifacts/tools --source ./artifacts/pack --prerelease
./artifacts/tools/cassy-replay sources
```

## Check a release candidate locally

The [version script](../eng/release-version.sh) accepts `vMAJOR.MINOR.PATCH`
with an optional prerelease suffix. For example, `v1.2.3-rc.1` selects
`1.2.3-rc.1` for packages. The SDK derives numeric assembly and file versions
from the version core and retains the suffix in the informational version. Build metadata
and leading zeros in numeric identifiers are rejected.

This local example checks the version without creating a tag or publishing.

```bash
(
  set -e
  settings=$(bash eng/release-version.sh v1.2.3-rc.1)
  while IFS= read -r setting; do export "$setting"; done <<< "$settings"
  dotnet msbuild src/Cassy.Core/Cassy.Core.csproj -getProperty:Version,PackageVersion
  dotnet pack src/Cassy.Replay.Cli -c Release -o ./artifacts/rc
)
```

## Configure publishing

1. In GitHub Settings → Environments, restrict the `nuget` environment to
   **tags** matching `v*`. Set its environment variable `NUGET_USER` to the
   personal nuget.org username that creates the policy. For an organization,
   use a member with publishing rights.
2. On [nuget.org](https://www.nuget.org/account/trustedpublishing), create a
   [Trusted Publishing policy](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing)
   for the intended package owner. Select GitHub, repository owner `joeltankam`,
   repository `Cassy`, workflow file `ci.yml` and environment `nuget`.
   Confirm the policy is active before tagging. No persistent API key is needed.
3. Restrict creation, updates and deletion of `v*` tags to release maintainers
   in Settings → Rules → Rulesets. Consider requiring a reviewer on `nuget`.
   Actions must allow the actions in the workflow, OIDC in `publish` and
   repository contents write access in `release`.

## Release checks

1. Confirm the intended commit on `master` passed all four checks. Review the
   packages and test results on the Actions run.
2. Push an annotated version tag on that commit. For example, run
   `git tag -a v1.2.3-rc.1 -m "Cassy 1.2.3-rc.1"` and
   `git push origin v1.2.3-rc.1`. **This publishes real packages**, including
   for prerelease tags.
3. Tag CI repeats verification with the selected version. Only after all checks
   pass does the publish job exchange GitHub OIDC for a temporary NuGet key and
   push the verified archives. Check nuget.org for validation and indexing.

If a push fails partway through, confirm any existing versions came from the
same run before rerunning failed jobs. NuGet skips duplicates. Use a new version
for corrections and never move a release tag.

## GitHub Releases

After the NuGet pushes succeed, the release job attaches the same packages
and a `SHA256SUMS` file to the existing tag's release using GitHub's built-in
token. The notes include package links, up to 100 non-merge commits since
the preceding version tag and GitHub's generated pull request and contributor
notes. [Release categories](../.github/release.yml) use PR labels. Unlabelled
PRs appear under Other changes.

A suffix such as `-rc.1` marks a prerelease and keeps it out of Latest.
GitHub determines Latest for stable versions. If asset upload fails, inspect
any draft for the tag before retrying the failed job. Avoid republishing
packages to repair a GitHub Release.
