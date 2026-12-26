---
applyTo: 'tests/*.Tests/**/*.cs,tests/*.Tests/*.csproj'
---

# Cassy tests

## Location and structure

- Extend the nearest `tests/<project>.Tests` fixture. SQLite and PostgreSQL share `Cassy.Providers.Sql.Tests`.
- Keep Moq and HTTP test dependencies in the projects that use them. `tests/Directory.Build.props` supplies NUnit, FluentAssertions, runner dependencies and analyzers. `Directory.Build.targets` supplies `InternalsVisibleTo`.
- Use an internal `<Type>Tests` class with `[TestFixture(TestOf = typeof(...))]` where applicable. Name tests for the outcome, e.g. `WriteAsync_ShouldCreateDirectoryStructure_WhenMissing`.
- Use `[Test]` for one behavior, `[TestCase]` for equivalent inputs and `[TestCaseSource]` for constructed cases. Separate arrange, act and assert with blank lines.

## Assertions and isolation

- Prefer FluentAssertions for results and exceptions. For capture, assert both the stored recording and what the application or client receives.
- Use Moq at external boundaries. Prefer local strict mocks, `It.Is<T>` for meaningful arguments and explicit `Verify` counts for required or forbidden calls. Use `NullLogger<T>.Instance` when logs are irrelevant.
- Return `async Task` and await assertions. Use a real `CancellationTokenSource` for cancellation. Signal completion explicitly and bound waits instead of sleeping.
- Use `TestServer` for middleware and a local HTTP handler for replay. Give each test unique storage. Dispose resources with `using`, `await using` or `[TearDown]`, including on failure.

## Run and interpret

- Run `dotnet test tests/Cassy.Core.Tests -c Release` with the affected project path. Confirm discovery and results for net8.0 and net10.0.
- Retain the `Azurite`, `PostgreSql` and `Redis` categories for service tests. Follow [integration setup](../../CONTRIBUTING.md) before running them. Report skipped services separately from passing tests.
