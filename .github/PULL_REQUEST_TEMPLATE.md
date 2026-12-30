## Summary

<!-- Briefly describe what changed and why. -->

## Related Issue

<!-- Closes #123 -->

## Scope

- [ ] Windows (`src/Tessel.Core`, `src/Tessel.App.Shared`, `src/Tessel.App`, `src/Tessel.Agent`, `tests/`)
- [ ] macOS (`macos/`)
- [ ] Linux desktop host (`src/Tessel.Linux.Telemetry`, `src/Tessel.Linux.App`, `tests/Tessel.Linux.Tests`)
- [ ] Linux headless agent (`agent/linux/`)
- [ ] Shared design tokens / conformance vectors (`shared/`)
- [ ] Documentation / Packaging / CI

## Verification Checklist

- [ ] Ran `powershell -ExecutionPolicy Bypass -File scripts/verify.ps1` (Windows build `-warnaserror`, tests, OpenSpec strict validation, Spec Process Gate)
- [ ] Ran `bash scripts/verify-macos.sh` or verified `macos-verify` in GitHub Actions (required for macOS or `shared/` changes)
- [ ] Ran `bash scripts/verify-linux.sh` (Linux desktop build `-warnaserror`, Avalonia Headless UI + `/proc` telemetry tests, OpenSpec, and Rust agent)
- [ ] Updated `shared/conformance-tests/` and/or `shared/design-tokens.json` if shared domain or visual behavior changed
- [ ] Followed `docs/SPEC_PROCESS.md` for feature or spec changes (OpenSpec change + `docs/spec-reviews/<change-id>.md`)
