---
name: tests-writer
description: Add or repair Cassy NUnit regression tests for a method, feature or reported failure.
argument-hint: "[symbol, scenario or failing test]"
---

1. Read the implementation, its callers and the closest fixture. Follow the [testing instructions](../../instructions/testing.instructions.md).
2. Identify an observable outcome. For a bug, reproduce it with a failing test before the fix when possible.
3. Add focused cases for the changed behavior and relevant failure boundaries. Use a local HTTP handler for replay and isolated storage for providers.
4. Run the fixture, substituting the project path and fixture name in `dotnet test <project> -c Release --filter "FullyQualifiedName~<fixture>"`.
5. Check that tests were discovered on both targets. Report failures and skipped integrations.
