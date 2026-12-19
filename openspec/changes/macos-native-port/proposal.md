# Proposal: Native macOS Port and Cross-Platform Conformance Architecture

## Why

Tessel is currently a pure native Windows 11 hardware and process monitor built with C# / WPF on .NET 10. Bringing Tessel to macOS (targeting Apple Silicon Macs first, with graceful degradation on Intel and virtualized macOS environments) requires a pure native Swift / SwiftUI implementation that matches Tessel's Obsidian Telemetry visual system, zero-scroll adaptive bento packing, Luminous Intensity Heatmap ("Silicon Die" grid), unified Thermals & Power tile, and keyboard-first process inspection.

Without an explicit cross-platform parity architecture, maintaining two native desktop apps (C#/WPF on Windows and Swift/SwiftUI on macOS) risks silent visual, mathematical, and feature drift. By keeping both platforms in one monorepo, separating shared behavioral specifications from platform adapter specifications, exporting machine-readable design tokens, conformance test vectors, and deterministic mock snapshots under `shared/`, and enforcing both Windows and Apple Silicon macOS test suites in GitHub Actions CI, Tessel can achieve byte-for-byte behavioral parity from day one and enforce parity continuously on every change.

## What Changes

- **Platform-Agnostic Spec Separation**: Refine existing living OpenSpec specifications (`hardware-telemetry`, `process-palette`, `responsive-dashboard`, `spec-governance`, `testing-architecture`) so shared product behavior applies identically across Windows and macOS while platform-specific mechanics (elevation/PawnIO vs unprivileged macOS sensors, `Ctrl+` vs `Cmd+` shortcuts, `%LocalAppData%` vs `~/Library/Application Support`, Inno Setup vs `.app`/`.dmg`) are cleanly scoped. Update `openspec/config.yaml` and `docs/SPEC_PROCESS.md` for dual-platform governance.
- **Shared Parity Truth Pack (`shared/`)**:
  - `shared/design-tokens.json`: Canonical Obsidian Telemetry color palette, severity colors, thermal thresholds, Silicon Die gradient stops, typography scale, and density padding/margin tiers consumed and validated by both Windows and macOS test suites.
  - `shared/conformance-tests/*.json`: Machine-readable golden input/output fixtures exported from `Tessel.Core` covering `BentoGridPackingSolver`, `SiliconDieHeatmapMapper`, `TelemetryFormatter`, `LayoutModeResolver`, `ThermalThresholdClassifier`, `TileDensityResolver`, `ProcessQueryEngine`, `CoreAggregator`, `IntegratedGpuClassifier`, `CoreTooltipFormatter`, `TelemetryHistoryStore`, and `WindowBoundsClamper`.
  - `shared/mock-snapshots/*.json`: Deterministic telemetry and process fixtures (`nominal-desktop`, `peak-npu-load`, `missing-sensors`, `apple-silicon-unified`) usable by both Windows and macOS apps for visual side-by-side verification and automated layout testing.
- **Windows Conformance Verification**: Add xUnit conformance and design-token validation tests in `tests/Tessel.Core.Tests` and `tests/Tessel.App.Tests` without breaking or regressing any existing Windows functionality.
- **Native macOS App (`macos/`)**:
  - Swift Package (`macos/Package.swift`, macOS 13+) organized into `CTesselSensors` (C/Objective-C system bridge), `TesselCore` (pure domain engine), `TesselApp` (SwiftUI/AppKit Obsidian Telemetry app), `TesselCoreTests` (full shared conformance + domain unit suite), and `TesselAppTests` (ViewModel, settings, layout, mock-snapshot, and defensive live-provider smoke tests).
  - Full SwiftUI parity across `LeftAnchored`, `TopAnchored`, `HorizontalRibbon`, and `MiniStrip` layouts, `BentoPackingLayout`, `SiliconDieHeatmap`, `SparklineView`, `CoreSpectrumView`, `ProcessPickerModal` (`Cmd+P` / `Option+Left` / `Option+Right` / `Enter` / `Esc` / `Cmd+W`), `ProcessDetailModal`, Always-on-Top (`Cmd+T`), `0.5s / 1s / 2s` cadence, `~/Library/Application Support/Tessel/settings.json` persistence, and `--mock-snapshot <name>` deterministic demo mode.
  - Live unprivileged macOS hardware and process telemetry via Mach (`host_processor_info`, `host_statistics64`), `sysctl`, `IOKit` (`IOAccelerator`, `IOBlockStorageDriver`, `IOPowerSources`, `AppleSmartBattery`, `AppleSMC`), dynamically loaded (`dlopen`) `libIOReport.dylib` and `IOHIDEventSystemClient` for Apple Silicon clocks, die temps, and CPU/GPU/ANE power rails, `getifaddrs`, and `libproc` (`proc_listallpids`, `proc_pidinfo`, `proc_pid_rusage`), with strict defensive degradation to `nil` (`"—"`) when sensors or root-only process metrics are unavailable.
- **macOS Verification, Packaging, and Dual-Platform CI**:
  - `scripts/verify-macos.sh` running `swift build`, `swift test`, and shared conformance checks.
  - `scripts/package-macos.sh` assembling a branded `Tessel.app` bundle (with generated `AppIcon.icns` from `src/Tessel.App/Assets/Tessel.svg` / vector spec), `Tessel-macOS.zip`, and `Tessel-macOS.dmg`.
  - `.github/workflows/ci.yml` running `scripts/verify.ps1` on `windows-latest` and `scripts/verify-macos.sh` + packaging smoke on `macos-15` (Apple Silicon).

## Capabilities

### New Capabilities
- `cross-platform-conformance`: Shared machine-readable design tokens (`shared/design-tokens.json`), golden conformance test vectors (`shared/conformance-tests/*.json`), deterministic mock snapshots (`shared/mock-snapshots/*.json`), and dual-platform CI parity enforcement across Windows and macOS.
- `macos-platform`: Pure native Swift/SwiftUI macOS application under `macos/`, unprivileged Apple Silicon / macOS hardware and process telemetry providers (`CTesselSensors`), native macOS window chrome/shortcuts/persistence, mock-snapshot mode, verification harness (`scripts/verify-macos.sh`), and `.app`/`.dmg`/`.zip` packaging (`scripts/package-macos.sh`).

### Modified Capabilities
- `hardware-telemetry`: Clarify cross-platform telemetry contract (keeping Windows elevated PawnIO explicit for Windows while documenting macOS unprivileged telemetry and Apple Silicon unified memory / ANE degradation behavior).
- `process-palette`: Define cross-platform shortcut parity (`Ctrl+P`/`Ctrl+W`/`Alt+Left/Right` on Windows; `Cmd+P`/`Cmd+W`/`Option+Left/Right` on macOS) and safe unprivileged process degradation on macOS.
- `responsive-dashboard`: Generalize Obsidian Telemetry, Silicon Die heatmap, zero-scroll bento packing, unified Thermals & Power, density tiers, window ergonomics, and Tessel branding across both Windows and macOS with explicit platform-idiomatic chrome and settings paths.
- `spec-governance`: Extend the simulated-company governance model (`docs/SPEC_PROCESS.md` and `openspec/config.yaml`) to track Windows and macOS verification sign-offs and conformance updates for shared changes.
- `testing-architecture`: Extend the testing architecture to include shared JSON conformance fixtures, design-token parity checks, macOS Swift test suites (`TesselCoreTests`, `TesselAppTests`), and dual-platform CI verification.

## Impact

- **Windows (`src/`, `tests/`, `scripts/verify.ps1`, `scripts/package.ps1`)**: Zero breaking changes to `Tessel.exe`, WPF views, or Windows packaging; adds non-invasive conformance & design-token verification tests in `tests/Tessel.Core.Tests` and `tests/Tessel.App.Tests`.
- **Shared (`shared/`)**: Introduces version-controlled JSON truth-pack files consumed by both C# and Swift test suites.
- **macOS (`macos/`, `scripts/verify-macos.sh`, `scripts/package-macos.sh`)**: Adds complete native Swift/SwiftUI macOS implementation and verification/packaging scripts.
- **CI (`.github/workflows/ci.yml`)**: Adds automated verification on both `windows-latest` and `macos-15` runners.

## Out of Scope

- **Mac App Store (MAS) Sandboxed Build**: Deep macOS hardware telemetry (`IOReport`, `IOHIDEventSystemClient`, `AppleSMC`, cross-process `libproc`) is incompatible with Mac App Store App Sandbox restrictions; distribution targets direct `.dmg`/`.zip`/Homebrew releases only.
- **Apple Developer ID Code Signing Credentials & Notarization Secrets**: No signing certificates, provisioning profiles, or notarytool secrets will be committed to the repository; `scripts/package-macos.sh` produces ad-hoc signed local bundles by default and accepts optional environment variables for Developer ID signing when invoked by a maintainer.
- **Third-Party macOS Kernel Extensions (KEXT / DriverKit)**: Tessel for macOS will not require or install any kernel extension or privileged launch daemon.
- **Process Termination / Priority Editing**: Both Windows and macOS Process Detail modals remain strictly read-only in v1.
- **Linux Port or Avalonia Rewrite**: Windows remains pure native C# / WPF (`src/Tessel.App`), and Linux is out of scope.
- **Intel Mac MSR Kernel Drivers**: Intel Macs degrade gracefully via standard Mach/`sysctl`/`IOKit`/`AppleSMC` APIs without privileged MSR drivers.
