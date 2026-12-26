---
applyTo: 'README.md,CONTRIBUTING.md,docs/**/*.md,deploy/demo/README.md,build/README.md'
---

# Reader guides

## Structure and examples

- Start with one `#` title. Use descriptive, unique headings in order. Separate headings, lists and fenced blocks with blank lines.
- State the prerequisite, action and expected result. Number sequential steps. Use tables for options, including defaults and units.
- Use backticks for symbols, flags and paths. Label fenced blocks by language. Keep JSON valid without comments or trailing commas. Use synthetic data and placeholders for secrets.
- Link to the exact relative path from the current file. Update inbound fragments when renaming headings. Link new guides from `docs/README.md`.
- `build/README.md` ships inside NuGet packages. Use absolute GitHub links there so they resolve outside the repository.

## Verification

1. Stage new guides before running `pwsh -File build/Test-Documentation.ps1` from the root. The checker uses Git's exact path casing and checks links, headings and JSON examples.
2. Keep the **first** `csharp` fence in root `README.md`, `docs/replay-api.md` and `docs/custom-providers.md` a complete program. CI extracts that block verbatim.
3. After changing these programs, build Release and run `bash build/test-first-capture.sh` on Linux with curl and port 5080 available. It compiles both targets and previews a fresh capture.
