---
name: manage-packages
description: Adds, updates and audits NuGet packages in a solution using central package management. Use when adding or upgrading a dependency, or fixing vulnerable, deprecated or outdated packages.
---

# Manage packages

Versions live only in `Directory.Packages.props`.

- Add: `dotnet package add <Id> --project <path>` updates both files. For a package every test project needs, edit `tests/Directory.Build.props` and `Directory.Packages.props`.
- Audit: `dotnet package list --vulnerable --include-transitive`, then `--deprecated` and `--outdated`.
- Fix a transitive vulnerability by upgrading the direct dependency. If no release fixes it, add a `PackageVersion` for the transitive package (transitive pinning is on) with a comment saying why.

Before adding or upgrading:

- Get current versions from the NuGet MCP server or `dotnet package search`, not from memory.
- Check the license, the maintenance status and that the ID is the intended package.
- Keep `Microsoft.AspNetCore.*` and `Microsoft.Extensions.*` on the major version of the target framework.
- Read the release notes before a major upgrade.

Finish with `dotnet build` and `dotnet test`.
