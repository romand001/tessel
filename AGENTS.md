# Tessel — Agent Guide

Pure native Windows 11 hardware & process task manager (C# / WPF / .NET 10 LTS).

## Commands

Run from repo root (`c:\code\taskman`):

```powershell
# Full verification harness (build + unit tests + OpenSpec validation)
powershell -ExecutionPolicy Bypass -File scripts/verify.ps1

# Build & run app directly
dotnet build Tessel.sln
dotnet run --project src/Tessel.App

# Run unit tests only
dotnet test tests/Tessel.Core.Tests

# Package installer & portable zip (self-contained win-x64 default, or -FrameworkDependent)
powershell -ExecutionPolicy Bypass -File scripts/package.ps1
powershell -ExecutionPolicy Bypass -File scripts/package.ps1 -FrameworkDependent -OutputDir dist-fd

# OpenSpec commands (use npx.cmd on Windows PowerShell 5.1)
npx.cmd @fission-ai/openspec list
npx.cmd @fission-ai/openspec status --change <change-id>
npx.cmd @fission-ai/openspec validate --all
```

## Architecture Map

- `docs/SPEC_PROCESS.md` & `docs/spec-reviews/` — Simulated-company spec-submission, independent review, and verification sign-off records.
- `openspec/specs/` — Living source-of-truth requirements (read relevant capability specs on demand before modifying a feature).
- `openspec/changes/` — Active change proposals (`proposal.md`, `design.md`, delta `specs/`, `tasks.md`) and `archive/`.
- `src/Tessel.Core/` — Pure, testable domain models, rolling ring buffers, responsive layout state, formatting helpers, and process filter/sort logic (no WPF or Win32 dependencies).
- `src/Tessel.App/` — WPF UI (`Views/`, `Controls/`, `ViewModels/`, `Themes/`) and Windows telemetry providers (`Services/`).
- `tests/Tessel.Core.Tests/` — Headless xUnit test suite covering `Tessel.Core`.
- `tests/Tessel.App.Tests/` — Non-elevated STA WPF/ViewModel/layout/settings/provider smoke test suite.
- `scripts/verify.ps1` — Single deterministic quality gate (build + tests + OpenSpec validation + Spec Process Gate).
- `scripts/package.ps1` — Builds `Tessel-Setup.exe` (Inno Setup) and `Tessel-Portable.zip` (`win-x64` self-contained or `-FrameworkDependent`).

## Workflow

1. Follow the simulated-company spec process in `docs/SPEC_PROCESS.md`: create/update an OpenSpec change in `openspec/changes/<kebab-name>/` (including `## Test Strategy & Design Decisions` in `design.md` and gate tasks in `tasks.md`) and initialize `docs/spec-reviews/<change-id>.md`.
2. Obtain Independent Spec Review sign-off (`Spec Review Status: APPROVED` in `docs/spec-reviews/<change-id>.md`) before starting implementation.
3. Put pure non-UI logic in `Tessel.Core` with headless xUnit tests (`tests/Tessel.Core.Tests`), and cover WPF/ViewModel/provider smoke behavior in `tests/Tessel.App.Tests`.
4. Run `powershell -ExecutionPolicy Bypass -File scripts/verify.ps1` before finishing any task.
5. Complete Independent Verification (`Verification Status: PASSED` in `docs/spec-reviews/<change-id>.md`) before archiving the change via `openspec-archive-change` (merging delta specs into `openspec/specs/`) and re-running `scripts/verify.ps1`.

## Environment & Hardware Gotchas

- **PowerShell 5.1 ExecutionPolicy:** Calling `npm` or `npx` fails on `.ps1` shims — always invoke `npm.cmd` and `npx.cmd`.
- **Windows 11 Temperatures & PawnIO:** `LibreHardwareMonitorLib` uses the signed **PawnIO** driver (never WinRing0, which Defender blocks) and requires Administrator elevation (`app.manifest` sets `requireAdministrator`). Always wrap sensor reads defensively so unsupported sensors degrade to `null` / `"—"` instead of throwing.
- **AMD Ryzen Hybrid CPUs (e.g., Strix Point 12C/24T):** Core counts and logical thread counts differ (`NumberOfCores` vs `Environment.ProcessorCount`); keep Physical Core vs Logical Thread aggregation explicit and never assume fixed core counts.
- **NPU Telemetry:** NPU counters may be absent on hardware without an NPU or missing driver counters — treat the NPU tile as dynamically shown only when live NPU data is present.
- **High-DPI & Live Graphs:** Draw sparklines/core matrices with lightweight `StreamGeometry` / `DrawingVisual` or frozen brushes to keep Tessel's own CPU usage near ~1%.
