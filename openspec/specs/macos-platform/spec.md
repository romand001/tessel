# macos-platform Specification

## Purpose

Defines the pure native macOS 13+ Swift / SwiftUI Tessel application under `macos/`, its unprivileged Mach/sysctl/IOKit/IOReport/IOHID/AppleSMC/`libproc` telemetry providers, macOS-idiomatic chrome, shortcuts, settings persistence, mock-snapshot verification mode, and automated verification and packaging scripts.

## Requirements

### Requirement: Native Swift / SwiftUI macOS Application Structure (`macos/`)
The repository MUST provide a pure native macOS 13+ Swift Package under `macos/` (`Package.swift`) with zero WebView or Electron dependencies, separating C sensor bindings (`CTesselSensors`), pure domain logic (`TesselCore`), SwiftUI/AppKit presentation (`TesselApp`), and automated tests (`TesselCoreTests`, `TesselAppTests`).

#### Scenario: macOS Swift Package builds cleanly on Apple Silicon
- **WHEN** `swift build` executes inside `macos/` on macOS 13+ (including Apple Silicon `macos-15` CI runners)
- **THEN** `CTesselSensors`, `TesselCore`, and `TesselApp` compile with zero errors using standard Apple Command Line Tools / Xcode SDKs without requiring private SDK headers or kernel extensions

### Requirement: Unprivileged Native macOS Hardware Telemetry
The macOS telemetry provider MUST collect live system telemetry without root privileges or kernel extensions—using Mach, `sysctl`, `IOKit`, `getifaddrs`, and runtime-resolved (`dlopen`) Apple Silicon energy/thermal sensors—and MUST degrade unavailable sensors safely to `nil` (`"—"`).

#### Scenario: Application launches unprivileged on Apple Silicon Mac
- **WHEN** `Tessel` runs as a standard user on an Apple Silicon Mac
- **THEN** the provider reports live aggregate and per-core CPU load (labeling P-cores and E-cores when exposed), Activity Monitor-aligned memory metrics, GPU utilization and unified memory allocation, storage read/write throughput, active non-virtual network adapter throughput, battery status, and any exposed IOReport/IOHID/SMC temperatures, wattage, and fan RPMs without prompting for administrator credentials (noting current Apple Silicon platform constraints: CPU clock frequency is unavailable/`"—"`, Committed memory reflects swap usage, ANE utilization is wattage-estimated, and system thread count is unavailable)

#### Scenario: Application runs on virtualized CI or restricted hardware lacking SMC/IOReport sensors
- **WHEN** `MacOsTelemetryProvider` samples on a virtualized macOS CI runner or hardware missing SMC, IOReport, IOHID, battery, fan, or NPU sensors
- **THEN** missing sensors resolve cleanly to `nil` (`"—"` in UI), CPU/memory/storage/network sampling completes without crashing or throwing unhandled errors, and `Npu.IsAvailable` resolves safely to `false` when no active ANE telemetry is exposed

### Requirement: Unprivileged macOS Per-Process Telemetry (`libproc`)
The macOS process telemetry provider MUST sample running processes on demand using `libproc` and optional `IOAccelerator` usage statistics, validating `(pid, createTimeUtc)` against PID reuse and degrading restricted root/system daemon metrics safely without throwing errors when running unprivileged.

#### Scenario: User opens Process Picker (`Cmd+P`) unprivileged on macOS
- **WHEN** the user opens the Process Picker without root elevation
- **THEN** the provider enumerates visible running processes with live CPU %, physical footprint / resident memory, Disk I/O rates, threads, open file descriptors (`Handles`), uptime, PID, and Parent PID for accessible user processes while safely degrading restricted system daemon fields to `0` or `nil` without crashing

### Requirement: Native macOS Ergonomics, Shortcuts, Persistence, and Mock-Snapshot Mode
The macOS SwiftUI app MUST deliver Obsidian Telemetry and zero-scroll `BentoPackingLayout` with top-left traffic lights in a 32pt titlebar, native Menu Bar, floating Always-on-Top (`Cmd+T`), macOS shortcuts (`Cmd+P`, `Cmd+W`/`Esc`, `Option+Left/Right`), atomic `~/Library/Application Support/Tessel/settings.json` persistence, and `--mock-snapshot <name>` mode.

#### Scenario: User invokes macOS keyboard shortcuts and restarts the app
- **WHEN** the user toggles Always-on-Top with `Cmd+T`, switches sampling cadence (`0.5s`/`1s`/`2s`), opens and navigates the Process Picker with `Cmd+P` / `Option+Right` / `Enter` / `Esc` / `Cmd+W`, resizes the window, closes the app, and relaunches
- **THEN** preferences and clamped normal window bounds restore accurately from `~/Library/Application Support/Tessel/settings.json` and all modals and shortcuts operate identically to Windows Tessel

#### Scenario: Developer launches macOS app with `--mock-snapshot`
- **WHEN** `Tessel` is launched with `--mock-snapshot peak-npu-load` (or another fixture from `shared/mock-snapshots/`)
- **THEN** the app renders that deterministic snapshot without polling live OS hardware sensors so layouts across `LeftAnchored`, `TopAnchored`, `HorizontalRibbon`, and `MiniStrip` can be inspected side by side with Windows

### Requirement: macOS Verification Harness (`scripts/verify-macos.sh`) and Packaging Pipeline (`scripts/package-macos.sh`)
The repository MUST provide `scripts/verify-macos.sh` to build and test the macOS Swift package and `scripts/package-macos.sh` to assemble a branded `Tessel.app` bundle (`Info.plist` and `AppIcon.icns`), `Tessel-macOS.zip`, and `Tessel-macOS.dmg` with ad-hoc signing by default and optional Developer ID signing via env vars.

#### Scenario: macOS verification and packaging scripts execute on Apple Silicon
- **WHEN** `bash scripts/verify-macos.sh` and `bash scripts/package-macos.sh` run on macOS
- **THEN** `scripts/verify-macos.sh` exits `0` with all Swift Core, Conformance, and App smoke tests passing, and `scripts/package-macos.sh` outputs a valid `Tessel.app` bundle, non-empty `Tessel-macOS.zip`, and `Tessel-macOS.dmg` in the target output directory
