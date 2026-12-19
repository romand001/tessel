# Proposal: Public GitHub Presentation & Dual-Platform Release Pipeline

## Why

Tessel now has a complete dual-platform native implementation (Windows 10/11 C#/WPF and macOS 13+ Swift/SwiftUI), a shared cross-platform conformance truth pack, packaging scripts, and dual-platform CI, yet the repository is not yet presentable or straightforward for external users and contributors to discover, evaluate, download, or report hardware issues on GitHub:

- There is no root `README.md`, no open-source `LICENSE`, no visual screenshots of the Obsidian Telemetry UI, and no `CONTRIBUTING.md`, `SECURITY.md`, `CHANGELOG.md`, or GitHub issue/PR templates.
- `AGENTS.md` still describes Tessel as Windows-only and omits the macOS Swift port and `shared/` truth pack.
- Prebuilt binaries are not published via an automated GitHub Release workflow (and Windows installer/portable packages are not built in GitHub Actions at all).
- While macOS supports `--mock-snapshot <name>` for deterministic sensor-free launches and visual verification, Windows `Tessel.App` does not yet have a reusable `MockSnapshotLoader` or `--mock-snapshot <name>` CLI launch mode, preventing parity and deterministic Windows screenshot capture.

## What Changes

- **P1 — Public GitHub Presentation & Community Docs:**
  - Add an MIT `LICENSE` file.
  - Add a comprehensive root `README.md` featuring the Tessel emblem, CI/license/platform badges, genuine rendered Obsidian Telemetry screenshots (`docs/screenshots/`), feature overview, download & installation instructions (Windows installer/portable + PawnIO, macOS DMG/ZIP + Gatekeeper notes, SHA256 verification), keyboard shortcuts, transparent hardware compatibility & known limitations table, build/test instructions, and architecture overview.
  - Add `CONTRIBUTING.md` (including prerequisites, `scripts/verify.ps1` / `scripts/verify-macos.sh`, `shared/` parity rules, and the OpenSpec review workflow in `docs/SPEC_PROCESS.md`), `SECURITY.md` (responsible disclosure, Windows `requireAdministrator` + signed PawnIO rationale vs WinRing0, unprivileged macOS sensors, zero telemetry/phone-home), and `CHANGELOG.md` (`v1.0.0`).
  - Add structured `.github/ISSUE_TEMPLATE/` forms (`bug_report.yml`, `hardware_compatibility.yml`, `feature_request.yml`, `config.yml`) and `.github/PULL_REQUEST_TEMPLATE.md`.
  - Update `AGENTS.md` to accurately reflect the dual-platform Windows + macOS + `shared/` architecture and verification commands.
- **P2 — Windows `--mock-snapshot` Parity & Deterministic UI Screenshots:**
  - Add pure `MockSnapshotLoader` (`MockSnapshotFixture`, JSON loader, and fixture path resolver matching `macos/Sources/TesselCore/MockSnapshotLoader.swift`) to `src/Tessel.Core/MockSnapshotLoader.cs`.
  - Add `StaticMockTelemetryProvider`, `StaticMockProcessTelemetryProvider`, and `--mock-snapshot <name-or-path>` CLI argument parsing in `src/Tessel.App` (`App.xaml.cs`), matching macOS `TesselMacApp.swift` so Windows can launch deterministically without initializing live OS/PawnIO drivers.
  - Render crisp, genuine high-DPI screenshots of the live WPF UI from `shared/mock-snapshots/*.json` into `docs/screenshots/` (`dashboard-wide.png`, `dashboard-npu-load.png`, `ministrip.png`, `process-picker.png`) and embed them in `README.md`.
- **P3 — Automated Dual-Platform GitHub Release Workflow (`.github/workflows/release.yml`):**
  - Add `.github/workflows/release.yml` triggered on `v*` tag pushes and manual `workflow_dispatch`.
  - Run full verification (`scripts/verify.ps1` on `windows-latest`, `scripts/verify-macos.sh` on `macos-15`), package Windows (`Tessel-v<ver>-Windows-x64-Setup.exe` and `Tessel-v<ver>-Windows-x64-Portable.zip` via `scripts/package.ps1`) and macOS (`Tessel-v<ver>-macOS-arm64.dmg` and `Tessel-v<ver>-macOS-arm64.zip` via `scripts/package-macos.sh`), generate a unified `SHA256SUMS.txt`, upload artifacts, and publish a GitHub Release automatically on `v*` tag pushes.

## Out of Scope

- Changing Windows UAC elevation policy (`app.manifest` stays `requireAdministrator` per existing `hardware-telemetry` spec).
- Modifying live hardware telemetry providers (`LibreHardwareMonitorProvider`, `NativeWindowsTelemetryProvider`, `ProcessTelemetryProvider`, `CTesselSensors`, `MacOsTelemetryProvider`), adding new hardware drivers, or changing non-English PDH counter queries (tracked as documented known gaps for a future dedicated hardware-support change).
- Adding `--dump-sensors` hardware diagnostic CLI export or in-app PawnIO runtime banners (tracked for a future ease-of-use change).
- Purchasing or embedding Authenticode or Apple Developer ID signing/notarization certificates or secrets in the repository.
- Building universal `arm64 + x86_64` macOS binaries or `win-arm64` Windows packages (tracked as documented platform limitations).
- Modifying existing macOS Swift source code or `shared/` conformance test vectors.

## Capabilities

### New Capabilities

- `public-distribution`: Public GitHub repository presentation (`README.md`, `LICENSE`, `CONTRIBUTING.md`, `SECURITY.md`, `CHANGELOG.md`, rendered `docs/screenshots/`, GitHub issue/PR templates, dual-platform `AGENTS.md`) and automated tag-triggered dual-platform GitHub Release workflow (`.github/workflows/release.yml`) producing verified Windows and macOS installers/archives with `SHA256SUMS.txt`.

### Modified Capabilities

- `cross-platform-conformance`: Extend `Shared Deterministic Mock Telemetry Snapshots` so both Windows (`Tessel.exe --mock-snapshot <name-or-path>`) and macOS (`Tessel --mock-snapshot <name-or-path>`) resolve and launch shared `shared/mock-snapshots/*.json` fixtures deterministically without accessing live OS/kernel drivers.

## Impact

- **Core & Windows App:** `src/Tessel.Core/MockSnapshotLoader.cs`, `src/Tessel.App/Services/StaticMockProviders.cs`, `src/Tessel.App/App.xaml.cs`, `tests/Tessel.Core.Tests/MockSnapshotLoaderTests.cs`, `tests/Tessel.App.Tests/DesignTokensAndMockSnapshotsTests.cs`.
- **Public Docs & Templates:** `README.md`, `LICENSE`, `CONTRIBUTING.md`, `SECURITY.md`, `CHANGELOG.md`, `AGENTS.md`, `docs/screenshots/*.png`, `.github/ISSUE_TEMPLATE/*`, `.github/PULL_REQUEST_TEMPLATE.md`.
- **Release Automation:** `.github/workflows/release.yml`.
- **Governance:** `openspec/changes/public-github-release/*`, `docs/spec-reviews/public-github-release.md`, and living specs in `openspec/specs/`.
