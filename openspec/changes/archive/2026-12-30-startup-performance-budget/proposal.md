# Proposal: Startup Performance Optimization & Regression Budget Governance

## Why

Desktop launches of Tessel previously took **~0.7–1.5s** on Linux (up to **2–4s** cold or with GPU power wake) and **~2.5–6.0s** post-UAC on Windows (plus up to **0.5–5s** stalls on macOS networks) before the main window appeared on screen. Profiling across all three desktop hosts isolated four root causes:

1. **Synchronous Hardware, Driver, and OS Initialization on the UI Thread Before `MainWindow` Renders**:
   - **Windows (`src/Tessel.App`, `src/Tessel.Windows.Telemetry`)**: `App.OnStartup` constructed `LibreHardwareMonitorProvider` (`computer.Open()` probing all 8 hardware groups including unused `Memory` and `Network`), `NativeWindowsTelemetryProvider` (WMI `Win32_DiskDrive`, five `PerformanceCounterCategory.Exists` `Perflib` scans, and three `ReadCategory()` baseline passes), `ProcessTelemetryProvider` (eager `GPU Engine` PDH check), and `WindowsTrayAndNotificationService` (eager WinForms/GDI+ `NotifyIcon` and exe icon extraction) synchronously on the UI thread before creating or showing `MainWindow`.
   - **Linux (`src/Tessel.Linux.App`, `src/Tessel.Linux.Telemetry`)**: `LinuxTelemetryProvider` called `LinuxNvmlHandle.TryLoad()` (`nvmlInit_v2`) and `/proc/cpuinfo` topology parsing in its constructor, `LinuxTelemetryProvider.SampleAsync()` returned `Task.FromResult(SampleSync())` synchronously on the UI thread during `DashboardViewModel` construction (opening every `/proc/<pid>/stat` and probing 56 speculative paths per `hwmon` chip), and `LinuxTrayIconService` eagerly created `TrayIcon` and decoded `Tessel.png` even when `MinimizeToTray` was disabled.
   - **macOS (`macos/`)**: `MacOsTelemetryProvider.init()` ran `tessel_ioreport_create()` and `primeBaselines()` on `@MainActor`, and `WorkspaceViewModel` invoked blocking `Host.current().localizedName` on `@MainActor` both during `init()` and on every 1-second telemetry tick.
2. **Eager Instantiation of Hidden Modals and Duplicate Startup Work**:
   - Windows (`MainWindow.xaml`) and Linux (`MainWindow.axaml`) eagerly constructed all 5 hidden modals (`SettingsModal`, `DeviceSelectorModal`, `ProcessPickerModal`, `ProcessDetailModal`, `CommandPaletteModal`) before `Show()`, applied themes twice, and deserialized `AppSettings` using cold reflection-based `System.Text.Json` (~35–45 ms on every returning launch).
3. **Uncompiled IL Packaging on .NET**:
   - Both `scripts/package-linux.sh` and `scripts/package.ps1` published pure IL assemblies without ReadyToRun precompilation, paying full cold JIT overhead across Avalonia/WPF, SkiaSharp, `System.Text.Json`, and Tessel on every launch.
4. **No Startup-Time Specification or Automated Regression Gate**:
   - Living specs constrained visual layout, telemetry accuracy, and packaging formats, but established zero maximum startup latency ceilings, zero built-in startup timing instrumentation, and zero structural guards preventing synchronous hardware/modal regressions from creeping back into launch paths.

## What Changes

- **Window-First Non-Blocking Startup Across All 3 Desktop Hosts (`src/Tessel.App.Shared`, `src/Tessel.Linux.*`, `src/Tessel.App`, `src/Tessel.Windows.Telemetry`, `macos/`)**:
  - Show `MainWindow` immediately with saved bounds, Obsidian theme, and `"—"` placeholders, deferring telemetry polling, remote reconnect loops, LAN mDNS discovery, and delayed GitHub Release update checks to `WorkspaceViewModel.StartDeferredServices(...)` / `startDeferredServices(...)` after the first window frame paints.
  - **Linux**: Defer NVML (`libnvidia-ml.so.1`) and CPU topology loading lazily off the constructor, execute `LinuxTelemetryProvider.SampleAsync()` and `LinuxProcessTelemetryProvider` on thread-pool tasks, read total thread count in 0.02 ms via `/proc/loadavg` (with `/proc/<pid>/stat` fallback for synthetic fixtures), and enumerate actual `hwmon` sensor files instead of probing 56 speculative paths per chip.
  - **Windows**: Defer `LibreHardwareMonitorProvider` (`computer.Open()`), `NativeWindowsTelemetryProvider` (WMI + single-pass `PerformanceCounterCategory.GetCategories()`), and `ProcessTelemetryProvider` (`GPU Engine` PDH) off constructors onto background threads; disable unused `IsMemoryEnabled` and `IsNetworkEnabled` in LHM; and progressively enrich fast native OS telemetry once `HardwareSensorsReady` fires.
  - **macOS**: Defer `tessel_ioreport_create()` and `primeBaselines()` off `@MainActor` into detached sampling, resolve initial local display name non-blockingly from `ProcessInfo.processInfo.hostName`, and refresh the friendly computer name (`Host.current().localizedName`) asynchronously on a detached task inside `startDeferredServices()`.
- **Lazy Startup Surfaces, Idle Modal Pre-Warming, Lazy System Tray, and Source-Generated JSON**:
  - Defer instantiation of all 5 modal overlays at launch on Windows and Linux (plus `MiniStripView` on Linux when starting outside `MiniStrip` width), and stagger idle background pre-warming of all 5 hidden modals (`ScheduleIdleModalPrewarm`) once the app is operational (after first frame + first telemetry tick, skipped in `--benchmark-startup`) so first interactive modal opens incur zero lag.
  - Defer native `TrayIcon` / WinForms `NotifyIcon` creation until `MinimizeToTray` is enabled or a tray-backed notification is dispatched, and cache the Linux `WindowIcon`.
  - Add source-generated `AppSettingsJsonContext` in `src/Tessel.Core` and adopt it in `LinuxSettingsStore`, `SettingsStore`, and `LinuxCredentialStore` to eliminate cold reflection JSON overhead at launch.
- **Composite ReadyToRun Release Packaging & Cross-Platform Startup Instrumentation**:
  - Enable `PublishReadyToRun=true` and `PublishReadyToRunComposite=true` for self-contained Release builds in `scripts/package-linux.sh` and `scripts/package.ps1`.
  - Add zero-allocation monotonic `StartupProfiler` (`src/Tessel.Core/StartupProfiler.cs`, `macos/Sources/TesselCore/StartupProfiler.swift`) and `--benchmark-startup` / `--benchmark-startup=telemetry` CLI flags across Windows, Linux, and macOS emitting compact JSON timing breakdowns (`appInitMs`, `windowCreatedMs`, `windowShownMs`, `timeToFirstFrameMs`, `timeToFirstTelemetryMs`).
- **Startup Performance Constraint Spec & Automated Regression Guards**:
  - Introduce the new `startup-performance` living capability spec constraining maximum startup latency (**≤ 250 ms** CI headless TTFR / **≤ 325 ms** TTLT; **≤ 350 ms** warm / **≤ 400 ms** cold packaged desktop TTFR; **≤ 400 ms** Linux/macOS and **≤ 600 ms** Windows fast OS TTLT) alongside structural non-blocking and ReadyToRun requirements.
  - Align `hardware-telemetry` (`Elevated Sensor Initialization`) with progressive background PawnIO/LHM enrichment, and extend `testing-architecture` with structural and benchmark startup regression guards across `tests/Tessel.Core.Tests`, `tests/Tessel.Linux.Tests`, `tests/Tessel.App.Tests`, and `macos/Tests/TesselAppTests`.

## Capabilities

### New Capabilities
- `startup-performance`: Constrains desktop startup latency (`timeToFirstFrameMs` and `timeToFirstTelemetryMs`), mandates window-first non-blocking initialization, lazy startup modal/tray instantiation with post-operational idle modal pre-warming, source-generated `AppSettings` JSON serialization, Composite ReadyToRun self-contained packaging, and `--benchmark-startup` JSON instrumentation across Windows, Linux, and macOS.

### Modified Capabilities
- `hardware-telemetry`: Clarify `Elevated Sensor Initialization` to permit non-blocking progressive background initialization of Windows PawnIO / LibreHardwareMonitor sensors (enabling only actively extracted hardware groups) and off-MainActor macOS sensor initialization so first window paint and fast OS telemetry never stall on kernel/hardware probing.
- `testing-architecture`: Add automated startup-performance structural and benchmark regression test requirements across Core, Linux Headless, Windows STA, and macOS test suites.

## Impact

- **Core & Shared (`src/Tessel.Core`, `src/Tessel.App.Shared`, `macos/Sources/TesselCore`)**: Adds `AppSettingsJsonContext`, `StartupProfiler`, and `WorkspaceViewModel.StartDeferredServices(...)` with 100% backward-compatible defaults for existing tests.
- **Desktop Hosts & Telemetry (`src/Tessel.Linux.*`, `src/Tessel.App`, `src/Tessel.Windows.Telemetry`, `macos/Sources/*`)**: Measured Linux Composite R2R startup improves from **~664 ms → 175 ms** median TTFR (**3.8× faster**) and **205 ms** median live NVIDIA+`/proc` TTLT, with matching architectural wins on Windows and macOS.
- **Packaging (`scripts/package-linux.sh`, `scripts/package.ps1`)**: Self-contained Release builds emit Composite ReadyToRun native images (+~7 MB compressed on Linux, +~20 MB compressed on Windows).
- **Tests (`tests/Tessel.*.Tests`, `macos/Tests/TesselAppTests`)**: New deterministic startup regression tests enforcing zero eager modals/tray, sub-50 ms non-blocking constructors, non-blocking slow-telemetry first paint, idle modal pre-warming, source-generated JSON round-trip, `StartupProfiler` CLI/JSON behavior, and ReadyToRun packaging flags.

## Out of Scope

- Replacing Avalonia UI, WPF, SwiftUI, or `.NET 10` with NativeAOT or alternate UI frameworks.
- Eliminating OS-external launch overhead outside Tessel's process boundary (Windows UAC user confirmation prompt, Windows Defender/SmartScreen antivirus scans, macOS Gatekeeper first-run verification, or Linux FUSE-less `APPIMAGE_EXTRACT_AND_RUN` SquashFS decompression).
- Redesigning dashboard visuals, `AppSettings` JSON schema, `tessel-wire/1` remote protocol, or Rust/macOS/Windows headless `tessel-agent` daemons.
- Removing `FluentTheme` or `WithInterFont()` from the Linux Avalonia host.
