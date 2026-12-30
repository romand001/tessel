# Proposal: Windows Instant Startup, Local Sensor Service, Binary Diet & Interactive Responsiveness

## Why

Empirical profiling of the installed `v0.6.2` Windows Composite ReadyToRun build (`C:\Program Files\Tessel\Tessel.exe`, 254 MB across 273 files) on bare-metal Windows 11 (`AMD Ryzen AI 9 HX PRO 370`, 12C/24T) revealed that although the prior `startup-performance-budget` change reduced headless Linux Avalonia startup to `~166 ms`, live Windows startup and interactive operations remain unacceptably slow:

1. **Every-launch UAC friction & cold restarts:** `src/Tessel.App/app.manifest` enforces `requireAdministrator` solely for PawnIO kernel sensor access, adding a 1–3s UAC Secure Desktop prompt on every launch, and reopening Tessel spawns a cold process instead of focusing/unhiding an existing window.
2. **137.13 MB monolithic `Tessel.r2r.dll` & dead framework bloat:** Targeting `net10.0-windows10.0.19041.0` bundles unused `Microsoft.Windows.SDK.NET.dll` (`23.86 MB`) + `WinRT.Runtime.dll`, `<UseWindowsForms>true</UseWindowsForms>` pulls in `~12.6 MB` of WinForms/Drawing solely for `NotifyIcon`, and `PublishReadyToRunComposite=true` compiles all unused BCL/WinRT/WinForms IL into one unsigned `137.13 MB` PE image — driving `~4.7s` cold pre-`Main` Defender scans (`~10.1s` cold TTFR) and `~195 ms` warm pre-`Main` overhead.
3. **Heavy WPF first-frame construction (`~740 ms` warm):** `MainWindow` takes `~380–404 ms` to construct plus `~341–357 ms` to paint (`~1.12 s` warm post-UAC TTFR, nearly 3× over budget) due to redundant live-dictionary `ThemeManager.Apply` (`~77–113 ms` mutating 40 keys across both `App.Resources` and `Window.Resources`), unfrozen XAML brushes in `ObsidianTheme.xaml`, eager hidden `MiniStripView` and `TesselMenuPopup`, heavy `RelativeSource`/`MultiBinding`/`ItemsControl` overhead in `BentoGridView` and `CoreMatrixControl`, and eager modal ViewModels.
4. **Slow time-to-useful-telemetry (`1.3s–4.0s+`):** `NativeWindowsTelemetryProvider` sleeps `80 ms` after `ContentRendered`, calls `NetworkInterface.GetAllNetworkInterfaces()` twice, and scans all 212 Perflib categories via `PerformanceCounterCategory.GetCategories()` (`588–965 ms`), while `LibreHardwareMonitorProvider` opens all 6 hardware groups sequentially before raising `SensorsReady` (and blocks `Dispose()` on teardown).
5. **Interactive "doing things" lag:** First `Ctrl+P` Process Picker open stalls for **`1.5–1.8 seconds`** (calling `PerformanceCounterCategory.Exists("GPU Engine")` = `746 ms`, reading `GPU Engine` twice, sleeping `180 ms`, and rebuilding 330+ `ObservableCollection` rows every second for `45–51 ms` on the UI thread), while `Ctrl+,` Settings materializes all 6 tabs at once (**`140 ms`** UI freeze) and live theme switching freezes for **`77–113 ms`**.

## What Changes

1. **Unprivileged Windows GUI + Persistent Zero-Idle Local Sensor Service (`Tessel.SensorService`):**
   - Switch `src/Tessel.App/app.manifest` from `requireAdministrator` to `asInvoker` (zero UAC prompt on open).
   - Add a lightweight local Windows Service (`src/Tessel.SensorService`) running as `LocalSystem` that keeps PawnIO / `LibreHardwareMonitorProvider` warm in memory with **zero periodic polling when idle** (`~0%` idle CPU) and serves strictly read-only `LibreHardwareSnapshot` messages over an ACL-protected local Named Pipe (`\\.\pipe\TesselLocalSensors`, `PIPE_REJECT_REMOTE_CLIENTS`) in `< 15 ms` on frame 1.
   - When the service is absent or stopped (Portable ZIP, `/CURRENTUSER`, dev runs), `Tessel.exe` launches immediately unprivileged, streams native OS telemetry, uses in-process LHM if run elevated or degrades PawnIO-only sensors to `"—"`, auto-connects without restart when the service comes online, and exposes a compact Sensor Service status row in `Settings → General` (with one-click **Install / Start Sensor Service** and **Restart as Administrator**) plus a subtle `TESSEL` menu entry shown only when hardware sensors are unavailable.
   - Move Windows `Launch on Startup` to unprivileged `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` (cleaning up legacy elevated `TesselAutoStart` scheduled tasks cleanly).
2. **Single-Instance Wake (`<= 50 ms`):**
   - Add a per-user Mutex + local IPC wake signal so relaunching `Tessel.exe` focuses/unhides the running window in `<= 50 ms` (`--benchmark-startup`, `--mock-snapshot`, and `--new-instance` bypass single-instance); keep `MinimizeToTray` opt-in (default `false`).
3. **Windows Binary Diet & Dual Packaging:**
   - Retarget Windows projects from `net10.0-windows10.0.19041.0` to `net10.0-windows` (eliminating `Microsoft.Windows.SDK.NET.dll` and `WinRT.Runtime.dll`).
   - Replace WinForms `NotifyIcon` with native Win32 `Shell_NotifyIconW` P/Invoke and remove `<UseWindowsForms>true</UseWindowsForms>` (eliminating WinForms/Drawing DLLs).
   - Strip debugger/DAC artifacts on Release publish (`DebuggerSupport=false`, `DebugType=none`).
   - Update `scripts/package.ps1` and `packaging/Tessel.iss` so `Tessel-Setup.exe` defaults to **framework-dependent** (`~5–10 MB`, Microsoft-signed shared `.NET 10 Desktop Runtime (x64)` with Per-Assembly R2R on Tessel DLLs, automatic `TesselSensorService` install/start/upgrade/uninstall, and interactive `winget` `.NET 10 Desktop Runtime` prompt if missing) while `Tessel-Portable.zip` stays **self-contained** (stripped of WinRT/WinForms/debugger bloat).
4. **Aggressive WPF First-Frame & Interactive UI Optimizations (100% Visual Parity):**
   - Freeze all XAML brushes (`po:Freeze="True"`), skip default startup `ThemeManager.Apply`, and swap a single detached `ResourceDictionary` on `App.Resources` (cutting theme switch from `~90 ms` to `< 10 ms`).
   - Defer `MiniStripView` on Windows (matching Linux), lazily construct `TesselMenuPopup` content on first click, and lazily materialize `SettingsModal` tabs on demand (eliminating the `140 ms` UI hitch on Windows and Linux).
   - Replace `CoreMatrixControl`'s nested `ItemsControl`/`UniformGrid`/`Viewbox` visual tree with a direct `DrawingContext` heatmap control (matching `SparklineControl`'s architecture) and simplify `BentoGridView` density bindings to achieve warm Windows `StartupProfiler` `TTFR <= 500 ms` and `TTLT <= 550 ms` (empirically calibrated against the `~280–300 ms` `.NET 10` blank-WPF window floor) with 100% Obsidian Telemetry visual parity.
5. **Instant Telemetry, Direct PDH, Two-Phase LHM & `< 50 ms` `Ctrl+P` Process Picker:**
   - Pre-prime fast CPU/network baselines asynchronously at `App.OnStartup` so the `80 ms` delta window elapses during WPF window render (0 ms delay on first sample).
   - Eliminate `PerformanceCounterCategory.GetCategories()` (`588–965 ms`) and `Exists("GPU Engine")` (`746 ms`): open `PhysicalDisk` directly (`~1 ms`), resolve GPU/NPU counters without full Perflib enumeration, and skip redundant `GPU Engine` PDH polling when LHM reports GPU load.
   - Split `LibreHardwareMonitorProvider` into fast phase (`CPU + GPU` first → immediate `SensorsReady`) and secondary phase (`Motherboard + Storage + Battery + Controller`) with non-blocking `Dispose()`.
   - Make `Ctrl+P` render all processes immediately (`<= 50 ms`) from a single `NtQuerySystemInformation(5)` read (reusing kernel I/O counters), run a fast `~250 ms` follow-up tick for CPU % / Disk I/O, stream GPU % asynchronously, and update `FilteredProcesses` and dashboard collections in-place (with matching progressive `Ctrl+P`/`Cmd+P` and lazy Settings tab parity on Linux and macOS).

## Out of Scope

- Replacing WPF / Avalonia / SwiftUI or rewriting the GUI in NativeAOT / Win32 / Rust / C++.
- Purchasing or configuring commercial Authenticode code-signing certificates.
- Replacing PawnIO with WinRing0 or any unsigned kernel driver.
- Exposing `TesselSensorService` over TCP/UDP or LAN (remote monitoring remains strictly on `Tessel.Agent` over TLS 1.3 `tessel-wire/1`).
- Changing the `MinimizeToTray` default from `false` to `true`.
- Changing Obsidian Telemetry visual design, color tokens, layout packing rules, or `tessel-wire/1` remote wire protocol.

## Impact

- **Affected Specs:** `startup-performance`, `hardware-telemetry`, `windows-packaging`, `app-settings`, `process-palette`, `testing-architecture`.
- **Affected Code:** `src/Tessel.SensorService/` (new Windows Service), `src/Tessel.Windows.Telemetry/`, `src/Tessel.App/`, `src/Tessel.App.Shared/`, `src/Tessel.Core/`, `src/Tessel.Agent/`, `src/Tessel.Linux.App/`, `src/Tessel.Linux.Telemetry/`, `macos/Sources/TesselMacTelemetry/`, `macos/Sources/TesselAppKit/`, `scripts/package.ps1`, `packaging/Tessel.iss`, `tests/`.
