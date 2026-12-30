# startup-performance Specification

## Purpose

Constrains maximum desktop application startup latency (`timeToFirstFrameMs` and `timeToFirstTelemetryMs`) across Linux, Windows, and macOS, and enforces window-first non-blocking initialization, lazy startup modal/tray instantiation with post-operational idle modal pre-warming, source-generated `AppSettings` JSON serialization, Composite ReadyToRun self-contained packaging, and `--benchmark-startup` instrumentation to prevent startup regressions.

## Requirements

### Requirement: Maximum Desktop Startup Latency Ceilings
Packaged self-contained Release builds across Linux, Windows, and macOS MUST render an interactive themed main window (`timeToFirstFrameMs`) within `350 ms` warm (`400 ms` cold or Windows WPF) and populate initial core OS telemetry (`timeToFirstTelemetryMs`) within `400 ms` on Linux/macOS (`600 ms` on Windows with progressive PawnIO/LHM enrichment). Linux Composite ReadyToRun headless benchmarks MUST stay `<= 250 ms` TTFR and `<= 325 ms` TTLT.

#### Scenario: Linux Composite ReadyToRun benchmark executes with saved settings and live telemetry
- **WHEN** the packaged Linux Composite ReadyToRun build launches across 3 warm runs with an existing `settings.json` and live `/proc`, `/sys`, and optional NVML telemetry
- **THEN** median `timeToFirstFrameMs` is `<= 250 ms`, median `timeToFirstTelemetryMs` is `<= 325 ms`, and the window renders the themed Obsidian dashboard cleanly without blocking on hardware initialization

#### Scenario: Packaged desktop build launches on Windows, Linux, or macOS
- **WHEN** a user launches the packaged Release desktop app (post-UAC on Windows, native `.deb`/`.tar.gz` or FUSE-mounted binary on Linux, `.app` bundle on macOS)
- **THEN** the themed, interactive `MainWindow` appears within `<= 350 ms` warm (`<= 400 ms` cold / Windows WPF) and initial live core OS metrics populate within `<= 400 ms` on Linux/macOS (`<= 600 ms` on Windows)

### Requirement: Window-First Non-Blocking Startup Architecture
All three desktop hosts (`src/Tessel.Linux.App`, `src/Tessel.App`, `macos/Sources/TesselApp`) MUST display `MainWindow` before initiating hardware/sensor driver probing, WMI/PDH enumeration, NVML loading, Apple Silicon IOReport setup, LAN mDNS discovery, remote reconnect loops, or update checks, deferring background services via `StartDeferredServices` / `startDeferredServices` after the first frame renders.

#### Scenario: Telemetry provider is slow or hardware drivers are cold at startup
- **WHEN** a desktop host launches with a slow or blocking `ITelemetryProvider` (e.g., `1,200 ms` latency, cold PawnIO/WMI/PDH on Windows, sleeping NVIDIA RTD3 GPU on Linux, or cold IOReport/IOKit on macOS)
- **THEN** telemetry and process provider constructors return without blocking (`< 50 ms` on Linux/macOS; `< 250 ms` on Windows with `LibreHardwareMonitorProvider.IsReady == false`), `MainWindow` paints its first frame immediately without waiting on telemetry, and `SampleAsync` executes strictly off the UI thread once deferred services start

#### Scenario: macOS resolves local device display name without stalling `@MainActor`
- **WHEN** the macOS desktop app initializes `WorkspaceViewModel` and processes live telemetry ticks
- **THEN** startup uses non-blocking `ProcessInfo.processInfo.hostName` immediately without calling `Host.current().localizedName` on `@MainActor`, and refreshes the friendly computer name asynchronously on a detached background task inside `startDeferredServices()`

### Requirement: Lazy Startup Surfaces and Operational Idle Modal Pre-Warming
Windows and Linux `MainWindow` MUST defer instantiation of all 5 modal overlays until opened or pre-warmed (and Linux MUST also defer `MiniStripView` outside `MiniStrip` width), then stagger idle pre-warming of all 5 hidden modals one per low-priority UI frame once operational (after first frame and first telemetry tick, outside `--benchmark-startup`), cancelling cleanly on close.

#### Scenario: Desktop window opens and pre-warms hidden modals once operational
- **WHEN** `MainWindow` is created and shown in standard desktop bounds, and later runs `ScheduleIdleModalPrewarm` after first frame and telemetry
- **THEN** zero modal controls exist at initial paint (`HasAnyMaterializedModal == false`), and after operational idle pre-warming finishes, all 5 modal overlays are materialized cleanly while remaining hidden until invoked

### Requirement: Lazy System Tray and Source-Generated Settings Serialization
Platform system tray services (`LinuxTrayIconService`, `WindowsTrayAndNotificationService`) MUST defer native tray creation until `MinimizeToTray` is enabled or a tray-backed notification is sent, and .NET settings stores (`LinuxSettingsStore`, `SettingsStore`) MUST use source-generated `AppSettingsJsonContext` metadata instead of cold runtime reflection.

#### Scenario: App launches with Minimize-to-Tray disabled and an existing `settings.json`
- **WHEN** `MainWindow` launches with `MinimizeToTray == false` and an existing `settings.json` containing preferences, custom shortcuts, saved remote devices, and workspace layout
- **THEN** zero native `TrayIcon` or WinForms `NotifyIcon` instances are materialized (`IsMaterialized == false`), and `AppSettings` deserializes cleanly via `AppSettingsJsonContext.Default.AppSettings` with full schema fidelity

### Requirement: Composite ReadyToRun Packaging and Built-In Startup Benchmark Instrumentation
Self-contained .NET Release packaging scripts (`scripts/package-linux.sh` and `scripts/package.ps1`) MUST enable both `PublishReadyToRun=true` and `PublishReadyToRunComposite=true`, and all three desktop hosts MUST provide monotonic `StartupProfiler` instrumentation supporting `--benchmark-startup` (and `--benchmark-startup=telemetry` / `--wait-telemetry`) to emit JSON timing reports and exit `0`.

#### Scenario: Developer or CI runs Release packaging and `--benchmark-startup`
- **WHEN** self-contained Release packages are built via `scripts/package-linux.sh` or `scripts/package.ps1` and the app is invoked with `--benchmark-startup` or `--benchmark-startup=telemetry`
- **THEN** packaging compiles Composite ReadyToRun native images (`PublishReadyToRun=true` and `PublishReadyToRunComposite=true`), and `--benchmark-startup` prints valid JSON containing `appInitMs`, `windowCreatedMs`, `windowShownMs`, `timeToFirstFrameMs`, and `timeToFirstTelemetryMs` and exits with code `0`
