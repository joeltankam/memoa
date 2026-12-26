---
description: Rules for project files, MSBuild props and the solution file
applyTo: "**/*.{csproj,props,targets,slnx}"
---

# MSBuild

- Package versions live in `Directory.Packages.props` (central package management), so a `PackageReference` has no `Version`.
- Shared settings belong in `Directory.Build.props` (`tests/Directory.Build.props` for tests). A `.csproj` holds only what is specific to that project.
- A nested `Directory.Build.props` must import its parent, as `tests/` does. The isolated `eng/` scripts are the exception.
- Fix warnings instead of weakening `TreatWarningsAsErrors`, `NoWarn` or analyzer severities. If a suppression is justified, make it as narrow as possible and say why.
- `IsPublishable` and `IsPackable` default to `false`; enable them only in projects that are deployed or packed.
- Add projects to the solution with `dotnet sln add`.
- Build output goes to `artifacts/`; do not hard-code `bin/` or `obj/` paths.
