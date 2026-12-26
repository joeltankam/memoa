---
name: add-project
description: Adds a project to a .NET solution with matching naming, layout, solution entry and test project. Use when creating a class library, service, console app or test project.
---

# Add a project

Name projects `<Solution>.<Area>`, where `<Solution>` is the `.slnx` file name. The folder has the same name.

1. `dotnet new <template> -o src/<Name>`
2. In the new `.csproj`, remove what `Directory.Build.props` already sets (`Nullable`, `ImplicitUsings`). Set `TargetFrameworks` to `$(CassyLibraryTargetFrameworks)` for libraries or `TargetFramework` to `$(CassyAppTargetFramework)` for samples. Move any package `Version` to `Directory.Packages.props`.
3. `dotnet sln add src/<Name>`
4. Create `tests/<Name>.Tests/<Name>.Tests.csproj` with only a `ProjectReference` to the new project; `tests/Directory.Build.props` supplies the rest. Add it with `dotnet sln add`.
5. `dotnet build`
