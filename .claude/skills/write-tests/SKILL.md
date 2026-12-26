---
name: write-tests
description: Writes and runs NUnit unit and integration tests for .NET code. Use when asked to add, extend or fix tests, or to raise coverage of a class, method or endpoint.
---

# Write tests

Read `.github/instructions/tests.instructions.md` first for the conventions.

1. Read the code under test and its dependencies. List the behaviors to cover: normal path, boundaries, invalid input, failures, cancellation.
2. Find `tests/<Project>.Tests`. If it is missing, follow the `add-project` skill.
3. Unit-test logic; use integration tests for wiring, routing, serialization and persistence.
4. Assert observable behavior rather than implementation details.
5. Run `dotnet test --filter "FullyQualifiedName~<Class>Tests"` and check that the number of tests run is not zero.
6. If a test exposes a bug in production code, report it. Do not bend the test to pass, or change behavior without being asked.

Coverage: `dotnet test --collect:"XPlat Code Coverage"`.
