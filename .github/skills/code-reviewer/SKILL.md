---
name: code-reviewer
description: Review a Cassy pull request, branch or local diff for regressions, data exposure and missing tests.
argument-hint: "[PR number, URL, branch or local changes]"
---

1. Confirm the comparison. For a PR, read `gh pr view <pr>` and `gh pr diff <pr>`. For local changes, inspect staged, unstaged and relevant new files.
2. Trace changed behavior through callers and tests. Check applicable risks.
   - Capture must preserve response streams and redact sensitive fields before delivery.
   - Check queue limits, cancellation, shutdown and provider failures for lost or duplicated recordings.
   - Check replay destinations, credential replacement and whether preview can send traffic.
   - Check how public changes affect callers, stored data and both target frameworks.
3. Lead with concrete findings ordered by impact. Give the file and line, trigger, consequence and a fix or regression test. If none, say so and identify unverified paths.
4. Return the review in chat. Post a comment-only review only on explicit request and disclose Copilot authorship.
