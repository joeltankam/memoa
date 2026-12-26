---
name: tests-writer
description: Add or repair Cassy NUnit regression tests for a method, feature or reported failure.
argument-hint: "[symbol, scenario or failing test]"
---

# Write a regression test

## Reproduce

1. Read the implementation, caller, documented contract and nearest fixture. Follow the [testing conventions](../../instructions/tests.instructions.md).
2. State the input, trigger and expected observable outcome. For a bug, run the smallest reproducer before the fix when possible. Confirm it fails for the reported reason.
3. Reuse fixture helpers. Parameterize cases with the same assertion. Keep distinct failure modes independently diagnosable.

## Select relevant cases

| Change | Evidence to assert |
| --- | --- |
| Middleware | Send an unknown-length body over the capture limit. Check recorded truncation, complete downstream bytes and unchanged response. |
| Delivery | Fail one writer after another succeeds. Check the attempted IDs and per-writer call counts under the selected retry policy. |
| Reader | Place a nonmatch before a matching record. Check filtering before the match limit and cancellation during enumeration. |
| Replay | Record outbound requests with a fake handler. Check target origin, header replacement and zero sends in preview. |

## Verify

For example, run the middleware fixture, then its project. Substitute the corresponding project and fixture for other changes.

```bash
dotnet test tests/Cassy.Core.Tests -c Release --filter "FullyQualifiedName~CassyMiddlewareTests"
dotnet test tests/Cassy.Core.Tests -c Release --no-build
```

Rebuild if code changed between runs. Check discovery on net8.0 and net10.0. Zero matching tests means the filter needs correction.
Use disposable services for integrations. Report the scenario covered, results per target and any skipped tests or missing prerequisites.
