---
name: code-reviewer
description: Review a Cassy pull request, branch or local diff for regressions, data exposure and missing tests.
argument-hint: "[PR number, URL, branch or local changes]"
---

# Review a Cassy change

## Establish scope

- **PR**. Read `gh pr view <pr> --json title,body,baseRefName,headRefName,headRefOid` and `gh pr diff <pr>`. Check `gh pr checks <pr>` for the reviewed revision.
- **Branch**. Confirm the intended base and inspect `git diff <base>...<head>` from the merge base.
- **Working tree**. Run `git status --short`, `git diff` and `git diff --cached`. Read relevant untracked files separately.

Trace changed lines through callers and tests. Distinguish newly introduced defects from existing behavior. Verify the review target before attributing local test results to a PR.

## Test the assumptions

- **Capture**. Can a truncated or chunked body change what the app receives? Can a capture failure invoke the app twice, mask its exception or expose redacted data?
- **Delivery**. Check [provider behavior](../../instructions/providers.instructions.md) under concurrent writes, retries, queue saturation and shutdown.
- **Replay**. Check [destination and access rules](../../instructions/replay.instructions.md), preview, credential replacement and cancellation.
- **Compatibility**. Check public callers, stored recordings, defaults, documentation and both frameworks. Look for unbounded allocation or I/O on the request path.

## Report

Lead with findings ordered by impact. For each, include `file:line`, trigger, observed or predicted consequence and a minimal fix or regression test.
Separate blocking defects from lower-impact risks. Mark uncertainties as questions. Omit cosmetic preferences.
If no defects are supported by evidence, say so. List checks run and untested paths.

Return the review in chat. Only when explicitly asked to post, confirm the head revision still matches and use
`gh pr review <pr> --comment --body-file <file>` with Copilot attribution. Leave approval and change requests to the reviewer.
