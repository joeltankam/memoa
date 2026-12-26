---
applyTo: '**/*.cs'
---

# C# conventions

## Style and contracts

- Follow `.editorconfig`. Use four spaces, a 160-character line limit, file-scoped namespaces and `System` imports first outside the namespace.
- Use PascalCase for types, public members and constants, `I` for interfaces, `_camelCase` for private and internal fields, and camelCase for parameters and locals.
- Place opening braces on new lines. Use braces for multiline control flow. Prefer block-bodied methods and readonly fields where possible.
- Annotate intentional nulls with `?`. Use `is null`, `is not null` and typed patterns. Validate external input at the boundary. Use `nameof` for parameter names.
- Document public contracts with XML comments. Explain defaults, units, ownership and cancellation where relevant. Check existing callers before changing signatures or serialized fields.

## Runtime and dependencies

- Libraries and CLI target net8.0 and net10.0. Samples and benchmarks target net10.0. Check APIs on both library targets. Nullable and analyzer warnings fail the build.
- Pass cancellation tokens through waits, I/O and async enumeration. Use `ConfigureAwait(false)` in libraries. Await work before disposing owned streams and clients.
- Keep per-request allocations bounded. Avoid buffering an entire body to inspect a prefix. Restore borrowed stream positions and response wrappers even on failure.
- Keep package versions in `Directory.Packages.props` and references in the consuming project. Check `Directory.Build.props` and `Directory.Build.targets` before adding project overrides.

- Prefer internal sealed implementation types. Catch exceptions only when you can handle them.
- Use structured logging, injectable clocks and typed HTTP clients where appropriate.
- Keep endpoint registration separate from startup. Use typed results and avoid exposing exception details in HTTP responses.
