# Design: Public GitHub Presentation & Dual-Platform Release Pipeline

## Context

Tessel is a dual-platform pure native hardware monitor (`src/` C#/WPF on Windows 10/11 and `macos/` Swift/SwiftUI on macOS 13+) governed by `docs/SPEC_PROCESS.md` and synchronized via `shared/`. To launch publicly on GitHub cleanly while keeping the existing codebase minimal and surgical, this change focuses strictly on:

1. Public repository documentation, MIT licensing, community templates, and transparent hardware compatibility notes.
2. Windows `--mock-snapshot <name-or-path>` CLI parity (mirroring `macos/Sources/TesselCore/MockSnapshotLoader.swift` and `macos/Sources/TesselApp/TesselMacApp.swift`) so deterministic visual screenshots can be rendered directly from the real WPF UI without live hardware drivers or UAC prompts.
3. An automated tag-triggered GitHub Release workflow (`.github/workflows/release.yml`) reusing `scripts/verify.ps1`, `scripts/package.ps1`, `scripts/verify-macos.sh`, and `scripts/package-macos.sh`.

## Decisions

### 1. Pure `MockSnapshotLoader` in `src/Tessel.Core` + Thin CLI Wiring in `src/Tessel.App`
- Place `MockSnapshotFixture` and `MockSnapshotLoader` (`Load`, `Parse`, `ResolveFixturePath`, and `TryParseMockSnapshotArgument`) in `src/Tessel.Core/MockSnapshotLoader.cs` using `System.Text.Json` (zero WPF/Win32 or external package dependencies), mirroring `macos/Sources/TesselCore/MockSnapshotLoader.swift`.
- Place lightweight `StaticMockTelemetryProvider` and `StaticMockProcessTelemetryProvider` in `src/Tessel.App/Services/StaticMockProviders.cs`, implementing `ITelemetryProvider` and `IProcessTelemetryProvider`.
- Wire `App.xaml.cs` `OnStartup` via a testable helper (`TryCreateMockProviders(string[] args, ...)`) so `--mock-snapshot <name-or-path>` instantiates static providers with `autoStartPolling: false` and seeds the initial snapshot immediately via `SampleOnceAsync()`, falling back cleanly to live providers (`CompositeTelemetryProvider` / `ProcessTelemetryProvider`) if no flag is passed or the fixture path/JSON is invalid.
- Refactor `tests/Tessel.App.Tests/DesignTokensAndMockSnapshotsTests.cs` to use `Tessel.Core.MockSnapshotLoader` instead of duplicating fixture JSON parsing.

### 2. Genuine High-DPI WPF Screenshot Capture Without Modifying `app.manifest`
- Because `Tessel.exe` embeds `app.manifest` with `requireAdministrator`, launching `Tessel.exe` directly from a non-elevated shell triggers Windows UAC.
- To capture 100% genuine, pixel-accurate UI screenshots without modifying `app.manifest` or adding build bloat to `Tessel.sln`, use a scratch .NET 10 WPF STA harness under the conversation scratch directory referencing `src/Tessel.App/Tessel.App.csproj`.
- The harness instantiates the real `MainWindow` with `ObsidianTheme.xaml`, `StaticMockTelemetryProvider` (feeding a deterministic sequence of slightly varied samples derived from `shared/mock-snapshots/*.json` so 60-second sparklines render realistic live curves rather than flat single points), and `RenderTargetBitmap` at 192 DPI (`2x` scale) into `docs/screenshots/`:
  - `docs/screenshots/dashboard-wide.png` (`nominal-desktop`, `LeftAnchored` 6-tile desktop view)
  - `docs/screenshots/dashboard-npu-load.png` (`peak-npu-load`, `LeftAnchored` 7-tile APU + NPU view with luminous Silicon Die heatmap)
  - `docs/screenshots/ministrip.png` (`peak-npu-load`, narrow `MiniStrip` side-monitor mode with 7th NPU strip and glowing CPU spectrum)
  - `docs/screenshots/process-picker.png` (`nominal-desktop`, `Ctrl+P` Process Picker modal overlay)
- Every generated PNG is visually inspected before being committed and embedded in `README.md`.

### 3. Dual-Platform GitHub Release Workflow (`.github/workflows/release.yml`)
- Reuse existing verification and packaging scripts directly (`scripts/verify.ps1`, `scripts/package.ps1`, `scripts/verify-macos.sh`, `scripts/package-macos.sh`) so release builds are guaranteed to match tested packaging behavior.
- Support both:
  - `push.tags: ["v*"]` — extracts semantic version from `github.ref_name` (stripping leading `v`), verifies & packages both platforms, aggregates assets, computes `SHA256SUMS.txt`, and publishes a GitHub Release using GitHub's preinstalled `gh` CLI with `permissions: contents: write` (avoiding third-party release action supply-chain dependencies).
  - `workflow_dispatch` — allows dry-run verification and packaging into workflow artifacts without publishing a public release.
- Name release assets unambiguously by version, OS, and architecture:
  - `Tessel-v<ver>-Windows-x64-Setup.exe`
  - `Tessel-v<ver>-Windows-x64-Portable.zip`
  - `Tessel-v<ver>-macOS-arm64.dmg`
  - `Tessel-v<ver>-macOS-arm64.zip`
  - `SHA256SUMS.txt`
- On `windows-latest`, Inno Setup 6 (`ISCC.exe`) is preinstalled in standard paths checked by `scripts/package.ps1`; if absent on a future runner image, install `innosetup` via `choco` or let `scripts/package.ps1`'s `winget` fallback handle it cleanly.

### 4. Transparent Hardware Support & Adoption Documentation
- Rather than hiding known platform constraints, `README.md` and `SECURITY.md` document:
  - Windows `requireAdministrator` + signed PawnIO driver (never WinRing0), including how Portable ZIP users install PawnIO (`winget install namazso.PawnIO` or `https://pawnio.eu/`).
  - Unsigned binary expectations (Windows SmartScreen, macOS Gatekeeper quarantine `xattr -cr /Applications/Tessel.app`, and `SHA256SUMS.txt` verification).
  - Current hardware compatibility matrix and known limitations (e.g., non-English Windows PDH counter localization, macOS `arm64`-only release binaries, Apple Silicon CPU clock `—`), pairing directly with the new `.github/ISSUE_TEMPLATE/hardware_compatibility.yml` form.

## Risks / Trade-offs

- **GitHub Actions YAML cannot be executed locally on Windows:** Validate YAML syntax and workflow structure statically during verification (including verifying `scripts/package.ps1` arguments and `scripts/package-macos.sh` flags match exact script parameters). Full end-to-end execution of `release.yml` happens on GitHub Actions when a tag or `workflow_dispatch` is triggered.
- **Screenshot staleness if UI evolves later:** Generating screenshots from `shared/mock-snapshots/*.json` via the real WPF views ensures visual honesty today and keeps future re-captures deterministic.
- **Windows `Tessel.exe --mock-snapshot` still triggers UAC when launched interactively:** Because `app.manifest` intentionally retains `requireAdministrator` per user decision and `hardware-telemetry` spec, `--mock-snapshot` prevents live driver initialization after launch while automated verification exercises the startup wiring headlessly/in STA without elevation.

## Test Strategy & Design Decisions

### Tier 1 — Headless Core Unit Tests (`tests/Tessel.Core.Tests`)
- **What it covers:** New `MockSnapshotLoaderTests` verifying:
  - All 4 fixtures in `shared/mock-snapshots/*.json` resolve by bare name (`peak-npu-load`), filename (`peak-npu-load.json`), and explicit file path, and deserialize accurately into `MockSnapshotFixture` (`SystemTelemetrySnapshot` + `ProcessMetricsSnapshot[]`).
  - `TryParseMockSnapshotArgument` handles `--mock-snapshot <value>`, `--mock-snapshot=<value>`, missing values, extra flags, and absent flags cleanly.
  - Missing files and malformed JSON fail safely (`TryLoad` returns `false` / `Load` throws clean `IOException`/`JsonException`) without crashing.
- **Why here:** Pure .NET 10 domain/IO parsing with zero WPF or OS driver dependencies; executes fast and deterministically on every `scripts/verify.ps1` run.

### Tier 2 — Non-Elevated STA WPF & Startup Wiring Tests (`tests/Tessel.App.Tests`)
- **What it covers:**
  - `DesignTokensAndMockSnapshotsTests` refactored to use `Tessel.Core.MockSnapshotLoader` across all 4 shared fixtures.
  - Startup wiring tests verifying `App.TryCreateMockProviders` returns `StaticMockTelemetryProvider` + `StaticMockProcessTelemetryProvider` when given `--mock-snapshot peak-npu-load` (populating `DashboardViewModel` and `ProcessPicker` with 7-tile NPU layout and mock processes without touching live OS providers) and returns `false` gracefully when given an unknown fixture name or no flag.
  - Verification that `docs/screenshots/*.png` assets exist and are valid non-empty PNG images referenced by `README.md`.
- **DI / Mocking Seam:** Uses `ITelemetryProvider`, `IProcessTelemetryProvider`, and `InMemorySettingsStore` with `autoStartPolling: false`.

### Tier 3 — Static Packaging, Workflow, Docs & Visual Audit (Stage 4 Independent Verification)
- Execute `powershell -ExecutionPolicy Bypass -File scripts/verify.ps1` (`-warnaserror` build, all `Tessel.Core.Tests` + `Tessel.App.Tests`, `openspec validate --all --strict`, Spec Process Gate).
- Visually inspect all generated PNGs in `docs/screenshots/` to verify zero clipping, legible contrast, proper Obsidian palette, and crisp typography.
- Audit `README.md`, `LICENSE`, `CONTRIBUTING.md`, `SECURITY.md`, `CHANGELOG.md`, `AGENTS.md`, `.github/ISSUE_TEMPLATE/*`, `.github/PULL_REQUEST_TEMPLATE.md`, and `.github/workflows/release.yml` for broken relative links, accurate CLI flags, valid YAML syntax, and no sensitive or inaccurate claims.
- Note honestly in `docs/spec-reviews/public-github-release.md` that Windows runs non-elevated (`Elevated=False`) and GitHub Actions `release.yml` tag execution runs remotely on GitHub once pushed/tagged.
