---
applyTo: 'README.md,CONTRIBUTING.md,docs/**/*.md,deploy/demo/README.md'
---

- Use repository-relative links from the current file with exact path casing. Keep fenced JSON valid.
- Stage new guides before running `pwsh -File build/Test-Documentation.ps1`. The checker reads the Git index.
- Keep the complete examples in the README, Replay API and custom provider guides compilable. Run the first-capture script after editing them.
