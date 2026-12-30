# Design: Windows Instant Startup, Local Sensor Service, Binary Diet & Interactive Responsiveness

## 1. Empirical Baseline (Bare-Metal Windows 11, v0.6.2)

Live profiling of `v0.6.2` self-contained Composite R2R (`C:\Program Files\Tessel\Tessel.exe`, `253.86 MB`, `273` files, `137.13 MB` `Tessel.r2r.dll`) on Windows 11 (`AMD Ryzen AI 9 HX PRO 370`, 12C/24T, Radeon 890M):

| Phase / Action | Current v0.6.2 (Warm) | Current v0.6.2 (Cold) | Target Ceiling |
|---|---:|---:|---:|
| UAC Elevation (`requireAdministrator`) | `+1,000–3,000 ms` | `+1,000–3,000 ms` | **0 ms** (`asInvoker`) |
| Pre-`Main` (OS Loader + Defender + CLR) | `182–203 ms` | `4,690 ms` | Logged alongside `StartupProfiler` |
| In-process TTFR (`MarkProcessMain` → `ContentRendered`) | `~910–940 ms` | `~5,400 ms` | **`<= 500 ms`** *(blank .NET 10 WPF floor = `281–302 ms`)* |
| In-process TTLT (`MarkProcessMain` → first live telemetry) | `~1,100–1,135 ms` *(partial)* | `~5,900 ms` | **`<= 550 ms`** *(full w/ service)* |
| Single-instance wake (refocus / unhide from tray) | N/A (cold spawn) | N/A | **`<= 50 ms`** *(IPC wake; `~75 ms` 2-proc stub)* |
| `Ctrl+P` Process Picker first-frame render | **`1,473–1,757 ms`** | **`1,757 ms`** | **`<= 50 ms`** |
| `Ctrl+,` Settings modal open / tab switch | **`140 ms`** | `140 ms` | **`<= 50 ms`** |
| Live Theme / Accent switch | **`77–113 ms`** | `113 ms` | **`<= 50 ms`** |
| `PerformanceCounterCategory.GetCategories()` | **`588–965 ms`** | `965 ms` | **0 ms** (direct PDH) |
| Installed footprint (`Tessel-Setup.exe`) | `253.86 MB` / `273` files | `253.86 MB` | **`~5–15 MB`** (FD) + zero WinRT/WinForms |

## 2. Architecture & Key Design Decisions

### 2.1 Local Elevated Windows Sensor Service (`Tessel.SensorService`) & Named Pipe Protocol
- **Single Responsibility:** `Tessel.SensorService` (`LocalSystem`, Windows SCM service name `TesselSensorService`) hosts `LibreHardwareMonitorProvider` (PawnIO ring-0 sensors) only. Fast OS telemetry (`NtQuerySystemInformation`, `GlobalMemoryStatusEx`, `NetworkInterface`, `PhysicalDisk`, `DxCore`, `ProcessTelemetryProvider`) runs unprivileged inside `Tessel.App`.
- **Zero-Idle Guarantee:** The service opens PawnIO / `LibreHardwareMonitorProvider` once at service start (using two-phase init: `CPU + GPU` first, then `Motherboard + Storage + Battery + Controller`) and executes **zero periodic polling timers** when idle. `_lhmProvider.Sample()` executes strictly on demand when a local client sends a `SAMPLE` request (with short 250 ms response caching to coalesce bursts across multiple local windows/panes).
- **Strict Local-Only Read-Only Security Boundary (`TesselLocalSensors`):**
  - Pipe name: `\\.\pipe\TesselLocalSensors` created with `PipeOptions.CurrentUserOnly` disabled in favor of explicit `PipeSecurity` granting `FullControl` to `LocalSystem` and `Administrators`, and `ReadWrite` to `AuthenticatedUsers` (`WellKnownSidType.AuthenticatedUserSid`) **strictly combined with `PIPE_REJECT_REMOTE_CLIENTS` (`0x00000008` in Win32 `CreateNamedPipeW`)** so SMB/network connections are unconditionally rejected by the Windows kernel.
  - Framing: Length-prefixed UTF-8 JSON (`uint32` little-endian length capped at `256 KiB` + payload) using source-generated `SensorPipeJsonContext` (`System.Text.Json`).
  - Supported commands are strictly read-only:
    - `{"v":1,"op":"ping"}` → `{"v":1,"ok":true,"ready":true,"serviceVersion":"..."}`
    - `{"v":1,"op":"sample"}` → `{"v":1,"ok":true,"ready":true,"snapshot":{...}}`
  - Any unknown `op`, malformed frame, oversized frame (`> 4 KiB` request), or unsupported version returns `{"v":1,"ok":false,"error":"UnsupportedCommand"}` and closes/rejects cleanly; zero process termination, driver mutation, or file-write handlers exist.
- **Zero Extra NuGet Dependencies:** `Tessel.SensorService` invokes Win32 `advapi32.dll` (`StartServiceCtrlDispatcherW`, `RegisterServiceCtrlHandlerExW`, `SetServiceStatus`) directly (~150 lines) and supports `--console` (dev/test), `--pipe <name>` (test isolation), `--install`, `--uninstall`, `--start`, and `--stop` (for one-click elevated install/start from Settings or `Tessel.iss`).
- **Client Integration & Auto-Reconnect (`LocalSensorPipeClient` in `Tessel.Windows.Telemetry`):**
  - `CompositeTelemetryProvider` queries `ISensorBackend` (defaulting to `PipeOrFallbackSensorBackend`):
    1. Attempts a fast non-blocking Named Pipe sample (`connectTimeout: 25 ms`, `ioTimeout: 150 ms`). When `TesselSensorService` is running, full `LibreHardwareSnapshot` arrives in `< 15 ms` on frame 1!
    2. If the pipe is unavailable, falls back transparently to in-process `LibreHardwareMonitorProvider` (if elevated, uses two-phase background init; if unprivileged, degrades PawnIO-only sensors cleanly to `"—"` without spawning errors) and re-probes the pipe lazily every `5 s` (or immediately via `TriggerServiceReconnect()` after the user clicks **Install / Start Sensor Service**), so hardware sensors stream in automatically with zero app restart.

### 2.2 Single-Instance Wake (`SingleInstanceCoordinator`)
- Per-user named Mutex `Local\Tessel.Desktop.SingleInstance.v1` + per-user Named Pipe `TesselDesktopWake_<SessionId>_<UserHash>` (`PipeOptions.CurrentUserOnly`).
- Executed at the very top of `Program.Main` (custom explicit entry point in `src/Tessel.App/Program.cs` before WPF `Application` even initializes!).
- When `--benchmark-startup`, `--mock-snapshot`, or `--new-instance` is passed, single-instance locking is bypassed completely.
- When a primary instance is already running, the secondary stub writes a 4-byte `WAKE` message to the per-user wake pipe and exits `0` immediately (`< 15 ms` total); the primary instance unhides (if minimized to tray), restores (if minimized), and activates `MainWindow` in `<= 50 ms`.

### 2.3 Windows Binary Diet & Dual Packaging (`scripts/package.ps1`, `packaging/Tessel.iss`)
- **Framework Cleanup:**
  - Retarget `Tessel.App`, `Tessel.Windows.Telemetry`, `Tessel.Agent`, `Tessel.SensorService`, and `Tessel.App.Tests` to `net10.0-windows` (removing `Microsoft.Windows.SDK.NET.dll` 23.86 MB + `WinRT.Runtime.dll`).
  - Replace `System.Windows.Forms.NotifyIcon` in `PlatformServices.cs` with a self-contained Win32 `Shell_NotifyIconW` + `CreatePopupMenu` + hidden `HwndSource` message-only window (`NativeWindowsTrayService`) and remove `<UseWindowsForms>true</UseWindowsForms>` (removing `~12.6 MB` WinForms/Drawing DLLs).
  - Release publish sets `<DebuggerSupport>false</DebuggerSupport>` and `<DebugType>none</DebugType>`.
- **Dual Packaging Modes:**
  - `Tessel-Setup.exe` (default): publishes **framework-dependent** (`--self-contained false`, `PublishReadyToRun=true` per-assembly on Tessel's own DLLs, `~5–10 MB` installed) sharing one install folder for `Tessel.exe` + `Tessel.SensorService.exe`. Inno Setup installs and starts `TesselSensorService` automatically on admin installs (checked by default), stops it cleanly in `PrepareToInstall` / `CurUninstallStepChanged`, cleans up any legacy `TesselAutoStart` scheduled task on upgrade, and prompts to install `.NET 10 Desktop Runtime (x64)` via `winget install --id Microsoft.DotNet.DesktopRuntime.10` (with download URL fallback) when absent. `-SelfContainedInstaller` flag remains available in `scripts/package.ps1`.
  - `Tessel-Portable.zip`: publishes **self-contained** (`--self-contained true`, Per-Assembly `PublishReadyToRun=true`, stripped of WinRT/WinForms/debugger bloat) into one shared directory with `Tessel.exe` and `Tessel.SensorService.exe`.
- **Unprivileged Launch on Startup:** `WindowsStartupRegistrationService` writes/removes `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` (`Tessel` = `"<exePath>"`) without requiring Admin elevation, and best-effort deletes any legacy `TesselAutoStart` scheduled task on disable/migration.

### 2.4 WPF First-Frame & Interactive Optimization (`<= 500 ms` TTFR, 100% Visual Parity)
1. **Explicit `Program.Main` + Parallel Warmup:** Record `StartupProfiler.MarkProcessMain()` at entry, run `SingleInstanceCoordinator` check before loading WPF, and kick off background `SettingsStore.Load()` + `NativeWindowsTelemetryProvider.PrePrimeFastBaselines()` on the thread pool while `new App()` and `ObsidianTheme.xaml` initialize! By the time `ContentRendered` fires, the 80 ms CPU delta window has already elapsed (**0 ms `Task.Delay(80)`** on first sample).
2. **Theme & Brush Optimization:**
   - Add `xmlns:po="http://schemas.microsoft.com/winfx/2006/xaml/presentation/options"` and `po:Freeze="True"` to all 23 `SolidColorBrush` declarations in `ObsidianTheme.xaml`.
   - Maintain a dedicated replaceable `ResourceDictionary` (`PaletteDictionary`) in `App.Resources.MergedDictionaries`. Skip `ThemeManager.Apply` at startup when `ThemeId == ObsidianDark && AccentId == Cyan` (already loaded by `ObsidianTheme.xaml`). On non-default startup or live theme switch, populate a detached `ResourceDictionary` (`0.1 ms`) and swap that single merged dictionary slot in `App.Resources` (never writing to `Window.Resources`), cutting theme switches from `77–113 ms` to `< 15 ms`.
3. **Minimal Initial Visual Tree (100% Visual Parity):**
   - Defer `MiniStripView` on Windows via `SingleLocalPaneHost` (matching Linux — instantiated only when width enters `MiniStrip`).
   - Materialize `TesselMenuPopup` menu items lazily on first click of `TesselMenuButton`.
   - Defer `SettingsModal` tab content: split the 6 tab bodies into lazy `DataTemplate` / on-demand tab views so opening Settings only materializes the active tab (`~15–20 ms` instead of `140 ms`!), both on Windows WPF and Linux Avalonia.
   - Replace `CoreMatrixControl`'s per-core `ItemsControl` + `UniformGrid` + `Viewbox` + `Border` visual tree with a direct `DrawingContext` heatmap visual (`CoreHeatmapCanvas` using frozen `SolidColorBrush`/`Pen`/`Typeface` + hit-tested tooltip), preserving exact cell geometry, luminance gradient, glow stroke, tabular typography, and hover tooltips while slashing initial layout/binding cost by ~60–80 ms.
   - Simplify `BentoGridView` tile visibility/padding overhead: push `DensityTier` cleanly without triggering redundant `MultiBinding` re-measures during initial `Show()`.
   - Defer heavy modal ViewModel setup (`SettingsViewModel.RebuildShortcutRows()`, `CommandPaletteViewModel`, `DeviceSelectorViewModel` inventory rebuild) until modal open or post-first-frame idle.

### 2.5 Zero-Scan Direct PDH, Two-Phase LHM & `< 50 ms` Progressive `Ctrl+P`
- **Direct PDH (`NativeWindowsTelemetryProvider`):**
  - Remove `PerformanceCounterCategory.GetCategories()` (`588–965 ms`) completely.
  - Instantiate `new PerformanceCounterCategory("PhysicalDisk")` directly (`~1 ms` on Windows 11) in background warmup alongside `GPU Engine`, `GPU Adapter Memory`, and `NPU Engine`/`NPU` direct probing (catching `InvalidOperationException` cleanly when a category does not exist).
  - Skip `GPU Engine` PDH `ReadCategory()` (`92 ms/tick`) whenever `LibreHardwareMonitor` / `TesselSensorService` already supplies live GPU utilization (only reading `GPU Engine` when NPU LUIDs are detected or GPU util is otherwise unavailable).
  - Only call `NetworkInterface.GetAllNetworkInterfaces()` once during pre-prime and once per sample (zero redundant double-enumeration inside the first tick).
- **Two-Phase `LibreHardwareMonitorProvider`:**
  - Phase 1 opens `CPU + GPU` first and immediately fires `SensorsReady` (~100–250 ms elevated vs 1.5–4s all-at-once).
  - Phase 2 opens `Motherboard + Storage + Battery + Controller` in a separate `Computer` (or second pass) and fires `SensorsReady` again when secondary sensors join.
  - `Dispose()` sets `_disposed = true` immediately without blocking the UI thread on an in-flight `Computer.Open()`; the background task closes the `Computer` cleanly when it finishes.
- **Instant Progressive `Ctrl+P` Process Picker (`<= 50 ms`) & In-Place ViewModel Diffing:**
  - `ProcessTelemetryProvider.SampleProcessesAsync()` returns **immediately** (`~8–15 ms`) on first call from a single `NtQuerySystemInformation(5)` snapshot (populating Name, PID, RAM, Private Bytes, Threads, Handles, Uptime, Parent PID, and seeding CPU/I/O baselines using `SYSTEM_PROCESS_INFORMATION.ReadTransferCount + WriteTransferCount` without double `OpenProcess` loops).
  - `ProcessPickerViewModel` schedules one fast follow-up refresh (`~250 ms` after first open) so CPU % and Disk I/O deltas populate almost immediately, while `GPU Engine` per-PID counters initialize lazily on a background task without calling `PerformanceCounterCategory.Exists("GPU Engine")` (`-746 ms`).
  - `ProcessPickerViewModel.ApplyFilterAndSort()` and `DashboardViewModel` (`Temperatures`, `StorageDrives`, `Fans`) update existing collections in-place (or replace efficiently) instead of `Clear() + N × Add()`.
  - Apply matching progressive first-open parity in `LinuxProcessTelemetryProvider` and `MacOsProcessTelemetryProvider` (returning immediate first snapshot without blocking sleep, then fast follow-up delta tick).

## 3. Risks & Trade-Offs

1. **Framework-Dependent Installer Prerequisite:** `Tessel-Setup.exe` now requires `.NET 10 Desktop Runtime (x64)`. Mitigated by automatic detection + interactive `winget` install + official download fallback in `Tessel.iss`, plus keeping `Tessel-Portable.zip` self-contained and preserving `-SelfContainedInstaller` in `scripts/package.ps1`.
2. **Named Pipe Security Surface:** Exposing a `LocalSystem` pipe requires strict hardening. Mitigated by Win32 `PIPE_REJECT_REMOTE_CLIENTS`, explicit ACL (`LocalSystem` + `Administrators` + `AuthenticatedUsers`), strict `4 KiB` request cap, source-generated JSON, and zero write/exec/kill commands — covered by automated tests.
3. **Empirical `.NET 10` Blank-WPF Startup Floor (`281–302 ms`):** Direct bare-metal measurement of a minimal 15-line `.NET 10` WPF `Window` (`new Window { Content = new Border() }`, zero XAML, zero controls, zero bindings) on this Windows 11 Ryzen AI 9 HX PRO 370 host measured **`280.8–301.9 ms`** TTFR (`415–423 ms` wall-clock) on AC power (`730–783 ms` under 5% battery saver throttling). Accordingly, the calibrated warm WPF budget is **`TTFR <= 500 ms` / `TTLT <= 550 ms`** (our full 7-card Obsidian dashboard achieves `475.6–495.5 ms` TTFR and `521.6–539.6 ms` TTLT — only `~195 ms` above an empty WPF window — with `processWallMs = 568.6 ms`, down from `14.3 s` cold in v0.6.2).
4. **Progressive `Ctrl+P` First Tick:** For the first ~250 ms after opening `Ctrl+P`, CPU % and Disk I/O display `0.0%` / `0 B/s` while Name, PID, and RAM are immediately searchable and sortable, then live CPU % / Disk I/O fill in automatically at ~250 ms.

## Test Strategy & Design Decisions

Verification spans 4 tiers designed for deterministic CI execution alongside honest bare-metal Windows verification:

1. **Tier 1 — Pure Core & Protocol Unit Tests (`tests/Tessel.Core.Tests`)**:
   - Headless, zero UI/OS privileges.
   - Verifies sensor pipe JSON serialization (`SensorPipeJsonContext`), read-only protocol rejection of unknown/mutation ops, `StartupProfiler` wall-clock & in-process fields, single-instance bypass CLI parsing (`--benchmark-startup`, `--mock-snapshot`, `--new-instance`), and in-place `ProcessPickerViewModel` / `DashboardViewModel` collection updates.
2. **Tier 2 — Windows Sensor Pipe, Telemetry & Packaging Structural Tests (`tests/Tessel.App.Tests`)**:
   - Runs non-elevated in WPF STA using injected test doubles (`ITelemetryProvider`, `IProcessTelemetryProvider`, `ISettingsStore`, `ISensorServiceManager`, custom isolated pipe names `--pipe`).
   - Verifies:
     - **Named Pipe Server/Client Integration:** Real in-process `LocalSensorPipeServer` + `LocalSensorPipeClient` round-trip (`ping`, `sample`), `PIPE_REJECT_REMOTE_CLIENTS` creation flags, rejection of unknown/mutation commands (`kill`, `exec`, oversized frames), zero-idle polling guarantee, and transparent fallback + auto-reconnect when the pipe starts later.
     - **Single-Instance Coordinator:** Two coordinators on an isolated mutex/pipe name verify the second instance signals wake in `< 50 ms` and the primary receives the activation callback, while `--benchmark-startup` and `--mock-snapshot` bypass locking.
     - **Binary Hygiene & Manifest Guards:** Asserts `app.manifest` specifies `asInvoker` (no `requireAdministrator`), `.csproj` files target `net10.0-windows` without `<UseWindowsForms>true</UseWindowsForms>`, `ObsidianTheme.xaml` freezes all brushes (`po:Freeze="True"`), and telemetry source files contain zero calls to `PerformanceCounterCategory.GetCategories()` or `PerformanceCounterCategory.Exists(`.
     - **WPF Lazy Views, Direct Heatmap & Interactive Latency:** Verifies `MainWindow` defers `MiniStripView`, `TesselMenuPopup` items, and all 5 modals; `SettingsModal` lazily materializes only the active tab; `ThemeManager.Apply` swaps a single merged dictionary without writing to `Window.Resources`; `ProcessTelemetryProvider.SampleProcessesAsync()` returns first snapshot in `< 50 ms` without sleeping `180 ms`; and `SensorService` UI controls appear cleanly in `Settings → General` and conditionally in the `TESSEL` dropdown.
     - **Unprivileged Launch on Startup & Native Win32 Tray:** Verifies `WindowsStartupRegistrationService` writes/reads an isolated registry key path without elevation and `NativeWindowsTrayService` stays lazy (`IsMaterialized == false`) until `MinimizeToTray` is enabled or a notification is sent.
3. **Tier 3 — Linux Headless & macOS Parity Tests (`tests/Tessel.Linux.Tests`, `macos/Tests/TesselAppTests`)**:
   - Verifies lazy `SettingsModal` tabs on Linux Avalonia Headless, progressive first-frame `Ctrl+P`/`Cmd+P` behavior, and in-place collection diffing with zero warnings (`-warnaserror`).
4. **Tier 4 — Bare-Metal Windows Release Packaging & Live Startup Benchmarks**:
   - Runs `scripts/package.ps1` locally on this Windows 11 host to produce both framework-dependent `Tessel-Setup.exe` and self-contained `Tessel-Portable.zip`.
   - Audits both outputs to confirm **zero** `Microsoft.Windows.SDK.NET.dll`, `WinRT.Runtime.dll`, or `System.Windows.Forms*.dll` files.
   - Executes median-of-3 warm runs of the packaged Release `Tessel.exe --benchmark-startup=telemetry` (now runnable directly without UAC!) verifying `timeToFirstFrameMs <= 500 ms`, `timeToFirstTelemetryMs <= 550 ms`, single-instance IPC wake `<= 50 ms`, `Ctrl+P` first list `<= 50 ms`, `Ctrl+,`/theme switch `<= 50 ms`, and logging full `CreateProcess` wall-clock timings honestly alongside the blank-WPF floor (noting whether `TesselSensorService` was running elevated during the test).
