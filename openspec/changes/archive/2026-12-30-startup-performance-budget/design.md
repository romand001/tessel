# Design: Startup Performance Optimization & Regression Budget Governance

## 1. Context & Empirical Baseline

Baseline profiling of `Tessel.Linux.App` (self-contained Release `linux-x64`, Intel Core Ultra 5 235 + NVIDIA RTX A400, Avalonia Headless) alongside source audits of Windows WPF (`src/Tessel.App`) and macOS SwiftUI (`macos/`) established the exact startup critical path before optimization:

| Component | Before (Linux Plain) | After (Linux Composite R2R, Warm) | After (Linux Composite R2R, Cold Cache) |
|---|---:|---:|---:|
| `App.Initialize` | 131 ms | 48–62 ms | 147 ms |
| Telemetry + process provider ctors | 26 ms *(up to 2s on GPU RTD3 wake)* | 0.6 ms | 0.6 ms |
| `DashboardViewModel` + `settings.json` load | 79 ms *(+45 ms reflection JSON)* | 12 ms | ~15 ms |
| `WorkspaceViewModel` + tray service | 32 ms | 7 ms | ~10 ms |
| `MainWindow` construction | 218 ms *(5 eager modals)* | 38 ms | ~105 ms |
| `Show()` + first layout & Skia frame | 170 ms | 49 ms | ~84 ms |
| **Time to First Rendered Window (`timeToFirstFrameMs`)** | **~664 ms** *(~710 ms w/ settings)* | **166–176 ms** | **364 ms** |
| **Time to First Live Telemetry (`timeToFirstTelemetryMs`)** | *(blocked before window)* | **196–206 ms** | **400 ms** |
| **Process Wall Time (`exec` → exit)** | **710–720 ms** | **240–250 ms** | **530 ms** |

On Windows, synchronous `LibreHardwareMonitorProvider` (`Computer.Open()` across 8 hardware groups: 1.5–4.0s), `NativeWindowsTelemetryProvider` (WMI `Win32_DiskDrive` + 5× PDH `Exists` + 3× `ReadCategory`), `ProcessTelemetryProvider` (`GPU Engine` PDH), and `WindowsTrayAndNotificationService` (WinForms/GDI+) previously blocked `OnStartup` for ~2.5–6.0s before `MainWindow` was created. On macOS, `Host.current().localizedName` on `@MainActor` risked 0.5–5.0s reverse-DNS/SCDynamicStore freezes both at startup and on every 1-second tick, while `MacOsTelemetryProvider.init()` ran `dlopen(libIOReport)` and IOKit baseline reads synchronously on `@MainActor`.

## 2. Architecture & Key Design Decisions

### 2.1 Window-First Lifecycle & `StartDeferredServices`
All three desktop hosts now follow an identical two-phase startup lifecycle:
1. **Critical Path (Before First Frame)**:
   - Record `StartupProfiler.MarkProcessMain()`.
   - Load `AppSettings` via source-generated `AppSettingsJsonContext` (C#) / `JSONDecoder` (Swift).
   - Construct lightweight providers (zero driver/WMI/PDH/NVML/IOReport/DNS work in constructors), `DashboardViewModel(..., autoStartPolling: false)`, `WorkspaceViewModel(..., startDiscovery: false, checkUpdatesOnStart: false, applyThemeOnConstruct: false, deferRemoteConnect: true)`, and `MainWindow` (with zero modal views instantiated).
   - Show `MainWindow` and render the first themed frame (`ContentRendered` on WPF, `Opened` + `DispatcherPriority.Background` post on Avalonia, `onAppear` + `@MainActor Task` on SwiftUI), recording `StartupProfiler.MarkFirstFrameRendered()`.
2. **Deferred Operational Phase (After First Frame)**:
   - Invoke `WorkspaceViewModel.StartDeferredServices(...)` / `startDeferredServices(...)` idempotently:
     - Starts local telemetry polling off the UI thread.
     - Starts any restored remote pane reconnect loops.
     - Starts LAN mDNS / `~/.ssh/config` discovery on a background thread.
     - Delays automatic GitHub Release update checks by 2,500 ms so `HttpClient`/DNS/TLS never competes for CPU during launch.
     - On macOS, dispatches a detached `.utility` task to resolve the friendly `Host.current().localizedName` off `@MainActor` and smoothly updates `localDeviceDisplayName` and the local `DevicePaneViewModel.displayName` when it differs from the instant trimmed `ProcessInfo.processInfo.hostName`.

### 2.2 Non-Blocking Platform Telemetry & Progressive Windows Enrichment
- **Linux (`LinuxTelemetryProvider` & `LinuxProcessTelemetryProvider`)**:
  - `LinuxNvmlHandle.TryLoad()` and `/proc/cpuinfo` topology parsing initialize lazily on the first `SampleSync()` inside `Task.Run(() => SampleSync(), ct)`.
  - `LinuxProcessTelemetryProvider` accepts `Func<INvmlProvider?>` (`linuxTelemetry.GetOrLoadNvml`) so constructing the process provider never triggers NVML loading, and runs `SampleProcessesAsync`/`SampleSingleProcessAsync` on `Task.Run`.
  - `ReadProcessAndThreadCounts()` reads kernel thread count in a single 30-byte `/proc/loadavg` read (falling back to `/proc/<pid>/stat` when `/proc/loadavg` is absent in synthetic fixtures), and `ReadHwmonSensors()` enumerates actual chip directory files instead of probing 56 speculative paths per chip.
- **Windows (`LibreHardwareMonitorProvider`, `NativeWindowsTelemetryProvider`, `CompositeTelemetryProvider`, `ProcessTelemetryProvider`)**:
  - `LibreHardwareMonitorProvider` removes `TryInitializeComputer()` from its default constructor, disables unused `IsMemoryEnabled` and `IsNetworkEnabled`, and exposes `SampleNonBlocking()` + `SensorsReady`.
  - `CompositeTelemetryProvider(progressiveHardwareInit: true)` runs native OS metrics immediately while LHM opens in the background, forwarding `HardwareSensorsReady` so `App.xaml.cs` triggers an immediate enrichment tick the millisecond PawnIO sensors become available.
  - `NativeWindowsTelemetryProvider` keeps construction sub-millisecond (`CheckIsElevated`, `ReadCpuName`, `ReadPhysicalCoreCount`), primes fast CPU/network baselines immediately, and runs WMI `Win32_DiskDrive` + single-pass `PerformanceCounterCategory.GetCategories()` concurrently in background tasks.
  - `ProcessTelemetryProvider` defers `GPU Engine` PDH initialization until first on-demand `Ctrl+P` open.
- **macOS (`MacOsTelemetryProvider`)**:
  - Defers `tessel_read_cpu_topology`, `tessel_ioreport_create()`, and `primeBaselines()` off `@MainActor` into the first detached `.utility` `sample()` invocation.

### 2.3 Lazy Startup Modals + Operational Idle Pre-Warming
- Windows (`MainWindow.xaml/.cs`) and Linux (`MainWindow.axaml/.cs`) replace the 5 eager modal elements with an empty `ModalOverlayHost` `Grid` and lazy `Ensure*Overlay()` factories exposed through internal properties (`SettingsOverlay`, `DeviceSelectorOverlay`, `ProcessPickerOverlay`, `ProcessDetailOverlay`, `CommandPaletteOverlay`) so existing code and tests stay source-compatible while launch instantiates **0** modals.
- Linux also defers `MiniStripView` via `SingleLocalPaneHost` when opening outside `MiniStrip` width.
- **Idle Modal Pre-Warming**: Once both first frame AND first live telemetry snapshot complete (outside `--benchmark-startup`), `MainWindow.ScheduleIdleModalPrewarm(initialDelayMs: 1500, stepDelayMs: 80)` steps through all 5 modals one per low-priority idle UI frame (`DispatcherPriority.ContextIdle` on Avalonia, `DispatcherPriority.ApplicationIdle` on WPF), cancelling cleanly via `CancellationTokenSource` if the window closes. This combines zero startup overhead with zero first-open modal lag once operational.
- `LinuxTrayIconService` and `WindowsTrayAndNotificationService` defer native `TrayIcon`/`NotifyIcon` creation until `SetVisible(true)` or `Send(...)`, and `LinuxTrayIconService` caches the decoded `WindowIcon`.

### 2.4 Composite ReadyToRun Packaging & Startup Instrumentation
- `scripts/package-linux.sh` and `scripts/package.ps1` pass `PublishReadyToRun=true` and `PublishReadyToRunComposite=true` on self-contained Release builds, eliminating cross-assembly R2R call thunks and cold JIT compilation across Tessel, Avalonia/WPF, SkiaSharp, and BCL assemblies.
- `StartupProfiler` (`src/Tessel.Core/StartupProfiler.cs`, `macos/Sources/TesselCore/StartupProfiler.swift`) records monotonic timestamps with zero runtime overhead and powers `--benchmark-startup` / `--benchmark-startup=telemetry` JSON output.

## 3. Risks & Trade-Offs

1. **Package Size & Build Duration (`PublishReadyToRunComposite=true`)**: Increases compressed Linux packages by ~7 MB (`49 MB → 56 MB` `.tar.gz`; `43 MB` `.deb`) and Windows self-contained artifacts by ~20 MB compressed (~66 MB uncompressed) while adding ~20–45s to Release packaging time in exchange for ~3.8× faster startup. Switching between Composite and non-Composite R2R into the same dirty `obj/` folder can leave stale R2R metadata, so packaging scripts always pass both flags consistently.
2. **Brief `"—"` Placeholders & Progressive Windows Sensors**: Displaying the window before hardware polling finishes shows `"—"` for ~30–250 ms (Linux/macOS) or ~400–600 ms (Windows core OS metrics), with Windows PawnIO/LHM temps/watts/fans streaming in once background `Computer.Open()` finishes (~1–2.5s).
3. **Linux `/proc/loadavg` Kernel Thread Count**: Reports total kernel-schedulable tasks (matching `htop`/`sysctl`), which reads slightly higher than summing readable user `/proc/<pid>/stat` files while reducing per-tick file opens from hundreds to one 30-byte read.
4. **Idle Pre-Warming Window**: Opening a modal in the very first ~1.5s before idle pre-warming runs still incurs a one-time ~5–25 ms lazy construction cost; after ~2s operational idle, all 5 modals are pre-warmed with zero first-open latency.
5. **Source-Generated JSON Maintenance**: Future `AppSettings` properties must stay compatible with `System.Text.Json` source generation (concrete properties/enums).

## Test Strategy & Design Decisions

Startup regressions fail silently unless guarded at **both** structural (deterministic, zero-flake) and measured (Release/Composite R2R) layers:

1. **Tier 1 — Pure Core Domain & Serialization Tests (`tests/Tessel.Core.Tests/StartupOptimizationTests.cs`)**:
   - Runs headlessly without UI or OS privileges.
   - Verifies `AppSettingsJsonContext.Default.AppSettings` full round-trip fidelity (string enums, split-tree `WorkspaceLayout`, `SavedRemoteDevices`, `HiddenTiles`, `CustomShortcuts`, `RecentCommandIds`), monotonic `StartupProfiler` timing & JSON formatting, and `--benchmark-startup` / `--benchmark-startup=telemetry` / `--wait-telemetry` CLI parsing.
2. **Tier 2 — Linux Headless Structural & Non-Blocking Startup Guards (`tests/Tessel.Linux.Tests/StartupPerformanceTests.cs`)**:
   - Uses `Avalonia.Headless.XUnit` and injected `ITelemetryProvider` / `IProcessTelemetryProvider` / `ISettingsStore` test doubles (suppressing background loops).
   - Verifies: (a) `MainWindow` opens with `HasAnyMaterializedModal == false` and `HasMaterializedMiniStrip == false`, then `ScheduleIdleModalPrewarm(0, 0)` cleanly materializes all 5 hidden modals; (b) `LinuxTrayIconService.IsMaterialized == false` when `MinimizeToTray == false`; (c) `new LinuxTelemetryProvider()` completes in `< 50 ms` without loading NVML (`SharedNvml == null`) and `SampleAsync()` runs off-thread; (d) a `1,200 ms` delayed `ITelemetryProvider` cannot delay first rendered frame past `500 ms` in Debug headless mode; and (e) both `scripts/package-linux.sh` and `scripts/package.ps1` contain `PublishReadyToRun=true` and `PublishReadyToRunComposite=true`.
3. **Tier 3 — Windows STA WPF & macOS XCTest Structural Guards (`tests/Tessel.App.Tests/StartupPerformanceTests.cs`, `macos/Tests/TesselAppTests/TesselAppTests.swift`)**:
   - Windows STA tests verify zero modals at initial paint, idle modal pre-warm materializing all 5 modals while staying `Visibility.Collapsed`, lazy `WindowsTrayAndNotificationService`, and non-blocking `LibreHardwareMonitorProvider` (`IsReady == false`) / `NativeWindowsTelemetryProvider` / `ProcessTelemetryProvider` constructors (`< 250 ms` without elevation or UAC). Cross-compiled on Linux with `dotnet build Tessel.sln -p:EnableWindowsTargeting=true -warnaserror`; executed live on Windows runners/workstations.
   - macOS `TesselAppTests` verify `StartupProfiler` milestones/JSON/CLI parsing, non-blocking `MacOsTelemetryProvider()` init (`< 50 ms` on `@MainActor`), and `WorkspaceViewModel.startDeferredServices` on `macos-15` CI / Apple Silicon Macs.
4. **Tier 4 — Packaged Release Composite R2R Startup Benchmark Verification**:
   - Independent QA executes median-of-3 warm runs against the published Composite ReadyToRun Linux headless harness (with real `settings.json` + live `/proc`/NVML), verifying `timeToFirstFrameMs <= 250 ms` and `timeToFirstTelemetryMs <= 325 ms`, while honestly recording headless Linux VM boundaries (no X11/Wayland compositor, Windows STA/live exe, or macOS Swift runtime on this host per `docs/SPEC_PROCESS.md` Stage 4 protocol).
