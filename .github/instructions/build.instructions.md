---
applyTo: 'build/**/*.ps1,build/**/*.psm1,build/**/*.sh,.github/workflows/*.yml'
---

- Resolve PowerShell paths from `$PSScriptRoot`. Check `$LASTEXITCODE` after native commands.
- Run `bash -n` on changed shell scripts. Keep the walkthrough isolated from existing recordings.
- Keep .NET versions aligned with `Directory.Build.props`. Verify library and CLI package layouts on both targets.
- Keep publishing restricted to release tags after verification. Use read-only repository permissions for checks.
