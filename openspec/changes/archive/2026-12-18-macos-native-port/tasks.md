# Tasks: Native macOS Port and Cross-Platform Conformance Architecture

## 1. Stage 1 & Stage 2 — Spec Submission & Independent Spec Review Gate

- [x] 1.1 Validate OpenSpec change `macos-native-port` strictly (`openspec validate --all --strict`) and initialize `docs/spec-reviews/macos-native-port.md` with Verification Rubric and `PENDING` statuses.
- [x] 1.2 Obtain Independent Spec Review sign-off (`Spec Review Status: APPROVED` in `docs/spec-reviews/macos-native-port.md`) before starting implementation tasks.

## 2. Stage 3A — Governance Docs & Shared Cross-Platform Truth Pack (`shared/`)

- [x] 2.1 Update `openspec/config.yaml` and `docs/SPEC_PROCESS.md` for dual-platform (Windows + macOS) governance and shared conformance verification.
- [x] 2.2 Create `shared/design-tokens.json`, `shared/conformance-tests/*.json` (exported deterministically from `Tessel.Core`), and `shared/mock-snapshots/*.json`.
- [x] 2.3 Add `SharedConformanceTests` in `tests/Tessel.Core.Tests` and `DesignTokensAndMockSnapshotsTests` in `tests/Tessel.App.Tests`, and verify `scripts/verify.ps1` passes with zero warnings.

## 3. Stage 3B — macOS Swift Core & Conformance Suite (`macos/Sources/TesselCore`, `macos/Tests/TesselCoreTests`)

- [x] 3.1 Scaffold `macos/Package.swift` (macOS 13+) and implement `TesselCore` pure Swift domain models, protocols, `BentoGridPackingSolver`, `SiliconDieHeatmapMapper`, `TelemetryFormatter`, `LayoutModeResolver`, `ThermalThresholdClassifier`, `TileDensityResolver`, `CoreAggregator`, `IntegratedGpuClassifier`, `CoreTooltipFormatter`, `ProcessQueryEngine`, `RingBuffer`, `TelemetryHistoryStore`, `AppSettings`, `WindowBoundsClamper`, `DesignTokens`, and `MockSnapshotLoader`.
- [x] 3.2 Implement `macos/Tests/TesselCoreTests` executing 100% of `shared/design-tokens.json`, `shared/conformance-tests/*.json`, and `shared/mock-snapshots/*.json`.

## 4. Stage 3C — Native macOS SwiftUI UI, Modals, Persistence & Mock Mode (`macos/Sources/TesselApp`)

- [x] 4.1 Implement `ObsidianTheme`, `TesselLogoMark`, `BentoPackingLayout`, `SparklineView`, `CoreSpectrumView`, `CoreMatrixView`, `SettingsStore` (`~/Library/Application Support/Tessel/settings.json`), and ViewModels (`DashboardViewModel`, `ProcessPickerViewModel`, `ProcessDetailViewModel`).
- [x] 4.2 Implement `MainWindowView`, `BentoGridView`, `MiniStripView`, `ProcessPickerModal`, `ProcessDetailModal`, native macOS window controller (frameless 32pt titlebar with top-left traffic lights, floating Always-on-Top, native Menu Bar, `Cmd+P`/`Cmd+T`/`Cmd+W`/`Option+Left/Right`/`Esc`/`Enter` keyboard routing), and `--mock-snapshot <name>` CLI launch mode.

## 5. Stage 3D — Unprivileged Native macOS Telemetry (`CTesselSensors`) & App Smoke Tests

- [x] 5.1 Implement `macos/Sources/CTesselSensors` (C/Objective-C bridge using Mach, `sysctl`, `IOKit` `IOAccelerator`/`IOBlockStorageDriver`/`IOPowerSources`/`AppleSmartBattery`/`AppleSMC`, runtime `dlopen` `libIOReport.dylib` & `IOHIDEventSystemClient`, `getifaddrs`, and `libproc`) with safe fallback on missing/virtualized sensors.
- [x] 5.2 Implement `MacOsTelemetryProvider` and `MacOsProcessTelemetryProvider` in `TesselApp` and full `macos/Tests/TesselAppTests` (ViewModel workflows, isolated settings persistence, mock snapshots, and defensive non-root provider smoke tests).

## 6. Stage 3E — macOS Scripts, Packaging, and Dual-Platform GitHub Actions CI

- [x] 6.1 Create `scripts/verify-macos.sh`, `scripts/package-macos.sh` (assembling `Tessel.app` with generated `AppIcon.icns`, `Tessel-macOS.zip`, and `Tessel-macOS.dmg`), and `.github/workflows/ci.yml` (`windows-latest` + `macos-15`).
- [x] 6.2 Push branch `feat/macos-native-port` to `origin` and iterate until both GitHub Actions jobs (`windows-verify` and `macos-verify`) pass completely with zero failures.

## 7. Stage 4 & Stage 5 — Independent Verification Gate, Archive & Final Check

- [x] 7.1 Complete Independent Verification Gate (`Verification Status: PASSED` in `docs/spec-reviews/macos-native-port.md`) auditing Windows `scripts/verify.ps1`, Apple Silicon `macos-15` CI test & packaging evidence, and all Verification Rubric items.
- [x] 7.2 Archive `macos-native-port` via `openspec-archive-change` (syncing delta specs into `openspec/specs/`), re-run `scripts/verify.ps1` locally and push to confirm final Windows + macOS CI runs exit `0`.
