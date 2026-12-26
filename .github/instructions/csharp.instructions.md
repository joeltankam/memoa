---
applyTo: '**/*.cs'
---

- Follow `.editorconfig` and adjacent code. Nullable and analyzer warnings fail the build.
- Keep libraries and the CLI compatible with net8.0 and net10.0. Samples and benchmarks target net10.0.
- Pass cancellation tokens through asynchronous I/O. Use `ConfigureAwait(false)` in library code.
- Before editing `src/Shared`, find every project linking that file and test affected consumers.
