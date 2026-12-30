# Tasks: Windows Instant Startup, Local Sensor Service, Binary Diet & Interactive Responsiveness

## 1. Stage 1 & Stage 2 — Spec Submission & Independent Spec Review Gate

- [x] 1.1 Author OpenSpec change `windows-instant-startup` (`proposal.md`, `design.md` with `## Test Strategy & Design Decisions`, delta specs across `startup-performance`, `hardware-telemetry`, `windows-packaging`, `app-settings`, `process-palette`, and `testing-architecture`, `tasks.md`), initialize `docs/spec-reviews/windows-instant-startup.md` with `PENDING` statuses and Verification Rubric, and confirm `npx.cmd -y @fission-ai/openspec validate --all --strict` exits `0`.
- [x] 1.2 Obtain Independent Spec Review sign-off (`Spec Review Status: APPROVED` in `docs/spec-reviews/windows-instant-startup.md`) from an Independent Spec Reviewer distinct from the Spec Author before starting implementation.

## 2. Stage 3A — Local Sensor Service, Named Pipe Security & Single-Instance Wake

- [x] 2.1 Add shared sensor pipe protocol (`SensorPipeProtocol`, `SensorPipeJsonContext`), `ISensorServiceManager` abstraction, and single-instance bypass CLI flag helpers in `src/Tessel.Core/`.
- [x] 2.2 Implement `LocalSensorPipeServer` (explicit `PIPE_REJECT_REMOTE_CLIENTS` + ACL for `LocalSystem`/`Administrators`/`AuthenticatedUsers`, strictly read-only `ping`/`sample`, zero idle polling) and `LocalSensorPipeClient` (fast connect/read + auto-reconnect) plus two-phase `LibreHardwareMonitorProvider` (`CPU + GPU` fast phase, secondary phase, non-blocking `Dispose()`) in `src/Tessel.Windows.Telemetry/`.
- [x] 2.3 Create lightweight `src/Tessel.SensorService/` Windows Service executable (`net10.0-windows`, zero extra NuGet packages, native Win32 SCM dispatcher, `--console`, `--pipe`, `--install`, `--uninstall`, `--start`, `--stop`) and register in `Tessel.sln` and version parity scripts.
- [x] 2.4 Switch `src/Tessel.App/app.manifest` to `asInvoker`, add `Program.cs` explicit entry point with `SingleInstanceCoordinator` (`<= 50 ms` IPC refocus/unhide, bypassed for `--benchmark-startup`/`--mock-snapshot`/`--new-instance`), and wire `SensorService` status + one-click Install/Start & Restart-as-Admin controls in `SettingsViewModel`, `SettingsModal`, and `MainWindow` (`TESSEL` menu conditional entry).

## 3. Stage 3B — Windows Binary Diet, Native Win32 Tray, Direct PDH & Instant `Ctrl+P`

- [x] 3.1 Retarget Windows projects (`Tessel.App`, `Tessel.Windows.Telemetry`, `Tessel.Agent`, `Tessel.SensorService`, `Tessel.App.Tests`) to `net10.0-windows`, replace WinForms `NotifyIcon` with native Win32 `Shell_NotifyIconW` (`WindowsTrayAndNotificationService`), remove `<UseWindowsForms>true</UseWindowsForms>`, and switch `WindowsStartupRegistrationService` to unprivileged `HKCU\...\Run` with legacy `TesselAutoStart` cleanup.
- [x] 3.2 Eliminate `PerformanceCounterCategory.GetCategories()` and `Exists("GPU Engine")` from `NativeWindowsTelemetryProvider` and `ProcessTelemetryProvider`, add `PrePrimeFastBaselines()` kicked off in `App.OnStartup` (0 ms first-sample sleep), skip redundant `GPU Engine` PDH when LHM reports GPU load, and make `ProcessTelemetryProvider.SampleProcessesAsync()` return immediately (`<= 50 ms`) from a single `NtQuerySystemInformation(5)` read with fast ~250 ms follow-up delta tick and async GPU % enrichment.
- [x] 3.3 Optimize `ProcessPickerViewModel` and `DashboardViewModel` (`src/Tessel.App.Shared`) for in-place collection updates and progressive `Ctrl+P` follow-up refresh.

## 4. Stage 3C — Aggressive WPF First-Frame Optimization & Linux/macOS Parity

- [x] 4.1 Freeze all `ObsidianTheme.xaml` brushes (`po:Freeze="True"`), skip redundant startup `ThemeManager.Apply` for default `ObsidianDark + Cyan`, and replace live key-by-key writes with single detached `ResourceDictionary` swap on `App.Resources`.
- [x] 4.2 Defer `MiniStripView` on Windows, lazily build `TesselMenuPopup` items on first open, lazily materialize `SettingsModal` tabs on demand, replace `CoreMatrixControl`'s nested `ItemsControl`/`UniformGrid`/`Viewbox` grid with a direct `DrawingContext` heatmap control (100% Obsidian Telemetry visual parity), and trim `BentoGridView`/`WorkspaceViewModel`/`GitHubReleaseUpdateService` startup overhead to hit `TTFR <= 500 ms` and `TTLT <= 550 ms` (above the `~280–300 ms` blank `.NET 10` WPF floor).
- [x] 4.3 Add quick cross-platform parity: lazy `SettingsModal` tabs in `src/Tessel.Linux.App`, and progressive first-open `Ctrl+P`/`Cmd+P` behavior in `LinuxProcessTelemetryProvider` and `macos/Sources/TesselMacTelemetry` + `TesselAppKit`.

## 5. Stage 3D — Dual Windows Packaging & Automated Tests

- [x] 5.1 Update `scripts/package.ps1` and `packaging/Tessel.iss` so `Tessel-Setup.exe` defaults to framework-dependent (`net10.0-windows`, Per-Assembly R2R on Tessel DLLs, `DebuggerSupport=false`, automatic `TesselSensorService` install/start/upgrade/uninstall, legacy `TesselAutoStart` cleanup, and interactive `winget` `.NET 10 Desktop Runtime` prompt if missing) while `Tessel-Portable.zip` remains self-contained (stripped of WinRT/WinForms/debugger bloat).
- [x] 5.2 Add comprehensive automated tests in `tests/Tessel.Core.Tests/`, `tests/Tessel.App.Tests/`, `tests/Tessel.Linux.Tests/`, and `macos/Tests/TesselAppTests/` covering Named Pipe security/round-trip/fallback, single-instance wake, `asInvoker` & zero WinRT/WinForms/Perflib guards, frozen brushes, lazy `MiniStripView`/`TesselMenuPopup`/Settings tabs, `< 50 ms` progressive `Ctrl+P`, unprivileged startup registration, and native Win32 tray.
- [x] 5.3 Update `CHANGELOG.md` under `## [Unreleased]`, run `powershell -ExecutionPolicy Bypass -File scripts/verify.ps1`, run `scripts/package.ps1`, verify zero WinRT/WinForms DLLs in both installer and portable outputs, and execute bare-metal Windows warm Release `--benchmark-startup=telemetry` confirming `TTFR <= 500 ms`, `TTLT <= 550 ms`, single-instance IPC wake `<= 50 ms`, `Ctrl+P <= 50 ms`, and `Ctrl+,`/theme switch `<= 50 ms`.

## 6. Stage 4 & Stage 5 — Independent Verification Gate, Archive & Version Bump

- [x] 6.1 Complete Independent Verification Gate (`Verification Status: PASSED` in `docs/spec-reviews/windows-instant-startup.md`) auditing `scripts/verify.ps1`, packaged artifacts, live Windows startup & interactive benchmarks, and all Verification Rubric criteria.
- [x] 6.2 Reconcile all checkboxes, archive `windows-instant-startup` cleanly into `openspec/changes/archive/` syncing all 6 delta specs into `openspec/specs/`, update `Archive Status: ARCHIVED`, bump SemVer via `scripts/bump-version.ps1 minor` (promoting `CHANGELOG.md`), and run final `scripts/verify.ps1` confirming exit `0`.
