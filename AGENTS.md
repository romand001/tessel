# Tessel — Agent Guide

Pure native triple-platform hardware & process monitor: **Windows 10/11** (C# / WPF / .NET 10 LTS in `src/`), **macOS 13+** (Swift / SwiftUI in `macos/`), and **Linux** (C# / Avalonia UI / .NET 10 LTS in `src/Tessel.Linux.*` + Rust headless agent in `agent/linux/`), synchronized via a shared design-token & conformance truth pack (`shared/`).

## Commands

Run from the repository root:

```powershell
# Full Windows verification harness (build -warnaserror + unit/STA tests + OpenSpec validation + Spec Process Gate)
powershell -ExecutionPolicy Bypass -File scripts/verify.ps1

# Build & run Windows app directly (live elevated or sensor-free mock snapshot)
dotnet build Tessel.sln
dotnet run --project src/Tessel.App
dotnet run --project src/Tessel.App -- --mock-snapshot peak-npu-load

# Run Windows unit tests only
dotnet test tests/Tessel.Core.Tests
dotnet test tests/Tessel.App.Tests

# Package Windows installer & portable zip (self-contained win-x64 default, or -FrameworkDependent)
powershell -ExecutionPolicy Bypass -File scripts/package.ps1
powershell -ExecutionPolicy Bypass -File scripts/package.ps1 -FrameworkDependent -OutputDir dist-fd

# Bump SemVer across all 13 manifests & promote CHANGELOG.md (patch | minor | major | X.Y.Z)
powershell -ExecutionPolicy Bypass -File scripts/bump-version.ps1 patch

# OpenSpec commands (use npx.cmd on Windows PowerShell 5.1)
npx.cmd -y @fission-ai/openspec list
npx.cmd -y @fission-ai/openspec status --change <change-id>
npx.cmd -y @fission-ai/openspec validate --all --strict
```

On macOS (`macos/`):

```bash
# Full macOS verification harness (Swift build + TesselCoreTests conformance + TesselAppTests smoke)
bash scripts/verify-macos.sh

# Run macOS app directly (unprivileged live or sensor-free mock snapshot)
swift run --package-path macos Tessel
swift run --package-path macos Tessel --mock-snapshot peak-npu-load

# Package Tessel.app, Tessel-macOS.zip, and Tessel-macOS.dmg
bash scripts/package-macos.sh --output-dir dist-macos
```

On Linux (`src/Tessel.Linux.*` & `agent/linux/`):

```bash
# Full Linux verification harness (Desktop build -warnaserror + Core & Avalonia Headless UI & /proc tests + OpenSpec + Rust agent)
bash scripts/verify-linux.sh

# Run Linux desktop host directly (unprivileged live or sensor-free mock snapshot)
dotnet run --project src/Tessel.Linux.App
dotnet run --project src/Tessel.Linux.App -- --mock-snapshot peak-npu-load

# Package Linux .tar.gz, .deb, and .AppImage
bash scripts/package-linux.sh --arch x86_64 --output-dir dist-linux
```

## Architecture Map

- `docs/SPEC_PROCESS.md` & `docs/spec-reviews/` — Simulated-company spec-submission, independent review, and verification sign-off records.
- `docs/screenshots/` — High-DPI rendered Obsidian Telemetry screenshots embedded in `README.md`.
- `openspec/specs/` — Living source-of-truth requirements (read relevant capability specs on demand before modifying a feature).
- `openspec/changes/` — Active change proposals (`proposal.md`, `design.md`, delta `specs/`, `tasks.md`) and `archive/`.
- `shared/` — Canonical cross-platform truth pack (`design-tokens.json`, `conformance-tests/*.json`, `mock-snapshots/*.json`) validated identically by C# and Swift tests.
- `src/Tessel.Core/` — Pure, testable C# domain models, rolling ring buffers, responsive layout state, formatting helpers, mock snapshot loader, and process filter/sort logic (no WPF or Win32 dependencies).
- `src/Tessel.App.Shared/` — Shared platform-agnostic MVVM ViewModels and cross-platform services reused by Windows (`Tessel.App`) and Linux (`Tessel.Linux.App`).
- `src/Tessel.App/` — Windows WPF UI (`Views/`, `Controls/`, `Themes/`) and Windows platform services (`Services/`).
- `src/Tessel.Linux.Telemetry/` — Native unprivileged Linux `/proc`, `/sys`, `hwmon`, `thermal_zone`, `intel-rapl`, DRM, and runtime `dlopen` NVML telemetry & process providers.
- `src/Tessel.Linux.App/` — Native Linux Avalonia UI desktop host (`Views/`, `Controls/`, `Themes/`, `Services/`) supporting X11 and Wayland.
- `tests/Tessel.Core.Tests/` — Headless xUnit test suite covering `Tessel.Core` and `shared/` conformance vectors.
- `tests/Tessel.App.Tests/` — Non-elevated STA WPF/ViewModel/layout/settings/branding/provider smoke test suite.
- `tests/Tessel.Linux.Tests/` — Headless `Avalonia.Headless.XUnit` Linux UI, synthetic & live `/proc` telemetry, and XDG/credential/updater service tests.
- `macos/` — Native Swift / SwiftUI macOS 13+ Swift Package (`CTesselSensors`, `TesselCore`, `TesselAppKit`, `TesselApp`, `TesselCoreTests`, `TesselAppTests`).
- `agent/linux/` — Lightweight Rust Linux headless `tessel-agent` daemon (`tessel-wire/1` over TLS 1.3).
- `scripts/verify.ps1`, `scripts/verify-macos.sh`, `scripts/verify-linux.sh`, `scripts/verify-linux-agent.sh` & `scripts/check-version-parity.sh` — Single deterministic quality gates (including cross-platform SemVer parity) for Windows, macOS, and Linux.
- `scripts/bump-version.ps1` & `scripts/bump-version.sh` — Synchronized SemVer version bumper across all 13 Windows/macOS/Linux/agent manifests and `CHANGELOG.md`.
- `scripts/package.ps1`, `scripts/package-macos.sh` & `scripts/package-linux.sh` — Platform packaging scripts (`Tessel-Setup.exe` + `Tessel-Portable.zip`; `Tessel.app` + `Tessel-macOS.zip` + `Tessel-macOS.dmg`; Linux `.tar.gz` + `.deb` + `.AppImage`).
- `.github/workflows/ci.yml` & `.github/workflows/release.yml` — Triple-platform CI parity gate and tag-triggered GitHub Release pipeline.

## Workflow

1. Follow the simulated-company spec process in `docs/SPEC_PROCESS.md`: create/update an OpenSpec change in `openspec/changes/<kebab-name>/` (including `## Test Strategy & Design Decisions` in `design.md` and gate tasks in `tasks.md`) and initialize `docs/spec-reviews/<change-id>.md`.
2. Obtain Independent Spec Review sign-off (`Spec Review Status: APPROVED` in `docs/spec-reviews/<change-id>.md`) before starting implementation.
3. Put pure non-UI logic in `src/Tessel.Core` (C#) and `macos/Sources/TesselCore` (Swift) with headless conformance tests, and cover UI/ViewModel/provider smoke behavior in `tests/Tessel.App.Tests` and `macos/Tests/TesselAppTests`.
4. Run `powershell -ExecutionPolicy Bypass -File scripts/verify.ps1` (and `bash scripts/verify-macos.sh` / macOS CI for macOS or `shared/` changes) before finishing any task.
5. Complete Independent Verification (`Verification Status: PASSED` in `docs/spec-reviews/<change-id>.md`) before archiving the change via `openspec-archive-change` (merging delta specs into `openspec/specs/`) and re-running `scripts/verify.ps1`.
6. **Semantic Versioning & Changelog (mandatory on every user-facing merge to `main`):**
   - While working on a change, record user-facing changes under `## [Unreleased]` in `CHANGELOG.md` (Keep a Changelog format).
   - Before merging any user-facing change to `main`, bump the SemVer version across all 13 manifests and promote `## [Unreleased]` into `## [X.Y.Z] - YYYY-MM-DD` using `scripts/bump-version.ps1 <patch|minor|major>` (Windows) or `bash scripts/bump-version.sh <patch|minor|major>` (macOS/Linux):
     - `fix:` / `perf:` → `patch` (`0.x.Y+1`)
     - `feat:` → `minor` (`0.X+1.0`; breaking changes also bump `minor` while `< 1.0.0`, or `major` once `>= 1.0.0`)
     - Pure non-user-facing chores (`chore:`, `docs:`, `test:`, `ci:`) do not require a version bump.
   - All verification harnesses (`scripts/verify.ps1`, `scripts/verify-linux.sh`, `scripts/verify-macos.sh`) enforce strict cross-platform version parity and require `CHANGELOG.md` to contain `## [Unreleased]` plus a `## [<Version>]` entry.
   - When merging a bumped version to `main`, create and push the matching annotated release tag (`git tag -a vX.Y.Z -m "Tessel vX.Y.Z (Beta)" && git push origin vX.Y.Z`) so `.github/workflows/release.yml` publishes the synchronized triple-platform GitHub Release.

## Environment & Hardware Gotchas

- **PowerShell 5.1 ExecutionPolicy:** Calling `npm` or `npx` fails on `.ps1` shims — always invoke `npm.cmd` and `npx.cmd`.
- **Windows 11 Temperatures & PawnIO:** `LibreHardwareMonitorLib` uses the signed **PawnIO** driver (never WinRing0, which Defender blocks) and requires Administrator elevation (`app.manifest` sets `requireAdministrator`). Always wrap sensor reads defensively so unsupported sensors degrade to `null` / `"—"` instead of throwing.
- **macOS Unprivileged Sensors:** `CTesselSensors` reads Mach, `sysctl`, `IOKit`, `getifaddrs`, `AppleSMC`, `libproc`, and runtime `dlopen` Apple Silicon `IOReport`/`IOHID` channels without root or KEXTs; missing sensors (such as on virtualized CI runners or fanless Macs) must degrade cleanly to `nil` / `"—"`.
- **AMD Ryzen Hybrid CPUs (e.g., Strix Point 12C/24T):** Core counts and logical thread counts differ (`NumberOfCores` vs `Environment.ProcessorCount`); keep Physical Core vs Logical Thread aggregation explicit and never assume fixed core counts.
- **NPU Telemetry:** NPU counters may be absent on hardware without an NPU or missing driver counters — treat the NPU tile as dynamically shown only when live NPU data is present.
- **High-DPI & Live Graphs:** Draw sparklines/core matrices with lightweight `StreamGeometry` / `DrawingVisual` (WPF) or Canvas (SwiftUI) and frozen brushes to keep Tessel's own CPU usage near ~1%.
