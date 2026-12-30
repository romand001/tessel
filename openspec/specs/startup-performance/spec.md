# startup-performance Specification

## Purpose

Constrains maximum desktop application startup latency (`timeToFirstFrameMs` and `timeToFirstTelemetryMs`) across Linux, Windows, and macOS, and enforces window-first non-blocking initialization, lazy startup modal/tray instantiation with post-operational idle modal pre-warming, source-generated `AppSettings` JSON serialization, Composite ReadyToRun self-contained packaging, and `--benchmark-startup` instrumentation to prevent startup regressions.

## Requirements

### Requirement: Maximum Desktop Startup Latency Ceilings
Packaged Release builds MUST satisfy warm `StartupProfiler` ceilings (with OS `CreateProcess` wall-clock logged on Windows): Windows `timeToFirstFrameMs <= 500 ms`, `timeToFirstTelemetryMs <= 550 ms` (calibrated against `.NET 10` blank-WPF floor `~280–300 ms`), single-instance IPC wake `<= 50 ms`, `Ctrl+P` first list `<= 50 ms`, and `Ctrl+,` / theme switch `<= 50 ms`; Linux headless R2R `<= 250 ms` TTFR / `<= 325 ms` TTLT; macOS `<= 350 ms` warm (`<= 400 ms` cold) TTFR and `<= 400 ms` TTLT.

#### Scenario: Linux Composite ReadyToRun benchmark executes with saved settings and live telemetry
- **WHEN** the packaged Linux Composite ReadyToRun build launches across 3 warm runs with an existing `settings.json` and live `/proc`, `/sys`, and optional NVML telemetry
- **THEN** median `timeToFirstFrameMs` is `<= 250 ms`, median `timeToFirstTelemetryMs` is `<= 325 ms`, and the window renders the themed Obsidian dashboard cleanly without blocking on hardware initialization

#### Scenario: Packaged desktop build launches on Windows, Linux, or macOS
- **WHEN** a user launches the packaged Release desktop app (unprivileged `asInvoker` framework-dependent installer or self-contained portable on Windows, native `.deb`/`.tar.gz` or FUSE-mounted binary on Linux, `.app` bundle on macOS)
- **THEN** on Windows warm `StartupProfiler` `timeToFirstFrameMs` is `<= 500 ms` and `timeToFirstTelemetryMs` is `<= 550 ms` (with full `CreateProcess` wall-clock logged and 100% Obsidian Telemetry visual parity), on Linux/macOS `timeToFirstFrameMs` is `<= 350 ms` warm (`<= 400 ms` cold) and `timeToFirstTelemetryMs` is `<= 400 ms`, `Ctrl+P` first-frame render is `<= 50 ms`, and `Ctrl+,` Settings / live theme switch complete in `<= 50 ms`

### Requirement: Window-First Non-Blocking Startup Architecture
All three desktop hosts (`src/Tessel.Linux.App`, `src/Tessel.App`, `macos/Sources/TesselApp`) MUST display `MainWindow` before initiating hardware/sensor driver probing, WMI/PDH enumeration, NVML loading, Apple Silicon IOReport setup, LAN mDNS discovery, remote reconnect loops, or update checks, deferring background services via `StartDeferredServices` / `startDeferredServices` after the first frame renders.

#### Scenario: Telemetry provider is slow or hardware drivers are cold at startup
- **WHEN** a desktop host launches with a slow or blocking `ITelemetryProvider` (e.g., `1,200 ms` latency, cold PawnIO/WMI/PDH on Windows, sleeping NVIDIA RTD3 GPU on Linux, or cold IOReport/IOKit on macOS)
- **THEN** telemetry and process provider constructors return without blocking (`< 50 ms` on Linux/macOS; `< 250 ms` on Windows with `LibreHardwareMonitorProvider.IsReady == false`), `MainWindow` paints its first frame immediately without waiting on telemetry, and `SampleAsync` executes strictly off the UI thread once deferred services start

#### Scenario: macOS resolves local device display name without stalling `@MainActor`
- **WHEN** the macOS desktop app initializes `WorkspaceViewModel` and processes live telemetry ticks
- **THEN** startup uses non-blocking `ProcessInfo.processInfo.hostName` immediately without calling `Host.current().localizedName` on `@MainActor`, and refreshes the friendly computer name asynchronously on a detached background task inside `startDeferredServices()`

### Requirement: Lazy Startup Surfaces and Operational Idle Modal Pre-Warming
Windows and Linux `MainWindow` MUST defer all 5 modals and `MiniStripView` (outside `MiniStrip`), lazily materialize active `SettingsModal` tabs, and stagger idle modal pre-warming once operational. Windows MUST also defer `TesselMenuPopup` items, freeze `ObsidianTheme.xaml` brushes (`po:Freeze="True"`), swap a single detached theme dictionary on `App.Resources`, and render `CoreMatrixControl` via `DrawingContext` with 100% visual parity.

#### Scenario: Desktop window opens and pre-warms hidden modals once operational
- **WHEN** `MainWindow` is created and shown in standard desktop bounds, and later runs `ScheduleIdleModalPrewarm` after first frame and telemetry
- **THEN** zero modal controls and zero `MiniStripView` instances exist at initial paint (`HasAnyMaterializedModal == false`, `HasMaterializedMiniStrip == false`), `TesselMenuPopup` menu content is deferred until first menu open, `SettingsModal` only materializes its active tab body when created, and after operational idle pre-warming finishes all 5 modal overlays are materialized cleanly while remaining hidden until invoked

#### Scenario: User switches themes or opens Settings tabs without UI hitches
- **WHEN** the user opens `SettingsModal` or switches theme/accent presets on Windows or Linux
- **THEN** `ThemeManager` skips redundant startup apply for default `ObsidianDark + Cyan`, swaps a single detached `ResourceDictionary` on `App.Resources` (without mutating keys one-by-one across `Window.Resources`), and `SettingsModal` materializes only the selected tab view on demand, completing within `<= 50 ms`

### Requirement: Lazy System Tray and Source-Generated Settings Serialization
Platform system tray services (`LinuxTrayIconService`, `WindowsTrayAndNotificationService`) MUST defer native tray creation until `MinimizeToTray` is enabled or a tray-backed notification is sent, and .NET settings stores (`LinuxSettingsStore`, `SettingsStore`) MUST use source-generated `AppSettingsJsonContext` metadata instead of cold runtime reflection.

#### Scenario: App launches with Minimize-to-Tray disabled and an existing `settings.json`
- **WHEN** `MainWindow` launches with `MinimizeToTray == false` and an existing `settings.json` containing preferences, custom shortcuts, saved remote devices, and workspace layout
- **THEN** zero native `TrayIcon` or WinForms `NotifyIcon` instances are materialized (`IsMaterialized == false`), and `AppSettings` deserializes cleanly via `AppSettingsJsonContext.Default.AppSettings` with full schema fidelity

### Requirement: Composite ReadyToRun Packaging and Built-In Startup Benchmark Instrumentation
Linux Release packaging (`scripts/package-linux.sh`) MUST enable Composite ReadyToRun (`PublishReadyToRun=true`, `PublishReadyToRunComposite=true`). Windows Release packaging (`scripts/package.ps1`) MUST target `net10.0-windows` with Per-Assembly ReadyToRun, `DebuggerSupport=false`, and zero WinRT/WinForms DLLs. All hosts MUST provide `StartupProfiler` (`--benchmark-startup` JSON output, exit `0`).

#### Scenario: Developer or CI runs Release packaging and `--benchmark-startup`
- **WHEN** Release packages are built via `scripts/package-linux.sh` or `scripts/package.ps1` and the app is invoked with `--benchmark-startup` or `--benchmark-startup=telemetry`
- **THEN** Linux packaging compiles Composite ReadyToRun native images (`PublishReadyToRun=true` and `PublishReadyToRunComposite=true`), Windows packaging emits framework-dependent `Tessel-Setup.exe` and self-contained `Tessel-Portable.zip` with `PublishReadyToRun=true`, `DebugType=none`, and zero `Microsoft.Windows.SDK.NET.dll`, `WinRT.Runtime.dll`, or `System.Windows.Forms*.dll` files, and `--benchmark-startup` prints valid JSON containing `appInitMs`, `windowCreatedMs`, `windowShownMs`, `timeToFirstFrameMs`, and `timeToFirstTelemetryMs` (plus `processWallMs` on Windows) and exits with code `0`

### Requirement: Windows Single-Instance Instant Wake
The Windows desktop host (`src/Tessel.App`) MUST enforce a per-user single-instance lock before WPF initialization so relaunching `Tessel.exe` signals the running instance over a per-user local IPC pipe to restore, unhide, and focus `MainWindow` within `<= 50 ms`, bypassing single-instance for `--benchmark-startup`, `--mock-snapshot`, and `--new-instance`.

#### Scenario: User relaunches Tessel while an instance is running or minimized to tray
- **WHEN** a primary `Tessel.exe` instance is already open, minimized, or hidden in the System Tray and a second `Tessel.exe` process launches without bypass flags
- **THEN** the secondary process notifies the primary instance over the per-user wake pipe and exits `0` immediately without creating a second window, and the primary instance restores and activates `MainWindow` within `<= 50 ms`

#### Scenario: Benchmark or mock snapshot launch runs alongside an existing instance
- **WHEN** `Tessel.exe` is invoked with `--benchmark-startup`, `--mock-snapshot <name>`, or `--new-instance`
- **THEN** single-instance forwarding is bypassed so isolated benchmark, test, and mock sessions run independently without interfering with an active user window
