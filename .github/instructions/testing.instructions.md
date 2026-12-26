---
applyTo: 'src/*.Tests/**/*.cs'
---

- Extend the nearest NUnit fixture. Use FluentAssertions and existing test helpers. Use Moq for boundaries such as `IRequestWriter`.
- Test observable results. For capture changes, assert both the stored recording and what the HTTP client receives.
- Prefer deterministic completion signals over sleeps. Clean up temporary recordings even on failure.
- Run the affected project on both targets, e.g. `dotnet test src/Cassy.Core.Tests -c Release`. SQLite and PostgreSQL share `Cassy.Providers.Sql.Tests`.
