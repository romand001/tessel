# Tasks: Native Linux Desktop Host Application (Avalonia UI / .NET 10)

## 1. Stage 1 & Stage 2 — Spec Submission & Independent Spec Review Gate

- [x] 1.1 Author OpenSpec change `linux-desktop-host` (`proposal.md`, `design.md` with `## Test Strategy & Design Decisions`, 1 ADDED + 5 MODIFIED capability specs, `tasks.md`), initialize `docs/spec-reviews/linux-desktop-host.md` with `PENDING` statuses and Verification Rubric, and confirm `openspec validate --all --strict` exits `0`.
- [x] 1.2 Obtain Independent Spec Review sign-off (`Spec Review Status: APPROVED` in `docs/spec-reviews/linux-desktop-host.md`) from an Independent Spec Reviewer distinct from the Spec Author before starting implementation tasks.

## 2. Stage 3A — Shared Truth Pack, Core & Swift Parity, and Shared ViewModel Extraction

- [x] 2.1 Extend `shared/design-tokens.json` with `linuxUiFont` and `linuxMonoFont`, extend `shared/conformance-tests/notifications-and-updates.json` with `linux-x64` and `linux-arm64` AppImage asset cases, update `ReleaseUpdateEvaluator` in both `src/Tessel.Core` (C#) and `macos/Sources/TesselCore` (Swift), and verify `tests/Tessel.Core.Tests` passes 100%.
- [x] 2.2 Extract the 8 platform-agnostic ViewModels (`ViewModelBase`, `DashboardViewModel`, `WorkspaceViewModel`, `SettingsViewModel`, `CommandPaletteViewModel`, `DeviceSelectorViewModel`, `ProcessPickerViewModel`, `ProcessDetailViewModel`), `StaticMockProviders`, `Null*` services, and `GitHubReleaseUpdateService` into `src/Tessel.App.Shared` (`net10.0`) with `WorkspaceRuntimeHooks` and `IFileBackedSettingsStore`, preserving existing `Tessel.App` namespaces and verifying `dotnet build Tessel.sln -p:EnableWindowsTargeting=true -warnaserror` builds with 0 warnings / 0 errors.

## 3. Stage 3B — Native Unprivileged Linux Telemetry (`src/Tessel.Linux.Telemetry`)

- [x] 3.1 Implement `LinuxProcParsers`, `LinuxNvmlLoader` (zero-dependency `NativeLibrary.TryLoad` `libnvidia-ml.so.1`), `LinuxTelemetryProvider` (`ITelemetryProvider`), and `LinuxProcessTelemetryProvider` (`IProcessTelemetryProvider`) covering CPU topology/loads/clocks, memory, disk I/O & active %, active NIC & link speed, `hwmon` & `thermal_zone` temps/fans/power, `intel-rapl` wattage, battery, NVIDIA/AMD/Intel GPU + shared APU classification, `/sys/class/accel` NPU detection, and `/proc/<pid>` with `sysconf` units and PID-reuse protection.

## 4. Stage 3C — Native Linux Avalonia Desktop Host (`src/Tessel.Linux.App`)

- [x] 4.1 Scaffold `src/Tessel.Linux.App` (`net10.0`, Avalonia 11.3), wire `ObsidianTheme.axaml`, `AvaloniaThemeManager`, `AvaloniaObsidianBrushes`, value converters, vector `TesselLogoMark`, and custom Skia controls (`BentoPackingPanel`, `SparklineControl`, `CoreMatrixControl`, `CoreSpectrumControl`).
- [x] 4.2 Implement `BentoGridView`, `MiniStripView`, `WorkspacePaneHost`, and frameless 32px titlebar `MainWindow` with pressable top-left `TESSEL` brand dropdown menu (collapsing text in MiniStrip), Linux caption controls, keyboard shortcuts (`Ctrl`/`Alt`), and `--mock-snapshot` launch mode in `Program.cs` / `App.axaml.cs`.
- [x] 4.3 Implement all 5 modals with full parity: `CommandPaletteModal`, 6-tab left-rail `SettingsModal` (including click-to-record shortcuts & updater progress), `DeviceSelectorModal` (mDNS `_tessel._tcp`/`_ssh._tcp`, inline TOFU pairing, Forget/Re-pair, SSH agent install/update), `ProcessPickerModal`, and read-only `ProcessDetailModal`.
- [x] 4.4 Implement Linux platform services: `LinuxSettingsStore` (atomic `$XDG_CONFIG_HOME/tessel/settings.json`), `LinuxCredentialStore` (FreeDesktop Secret Service via `secret-tool` + `0600` AES-256-GCM `$XDG_DATA_HOME/tessel/credentials.enc` fallback), `LinuxNotificationService` (`notify-send`), `LinuxStartupRegistrationService` (`$XDG_CONFIG_HOME/autostart/tessel.desktop`), `LinuxTrayIconService` (Avalonia `TrayIcon`), `LinuxAppUpdateService` (SHA-256 verified AppImage launcher), and `LinuxAppLifecycleService`.

## 5. Stage 3D — Automated Headless Linux Test Suite (`tests/Tessel.Linux.Tests`)

- [x] 5.1 Add `tests/Tessel.Linux.Tests` with synthetic `/proc`/`/sys` telemetry & process parser tests, guarded live unprivileged Linux `/proc` smoke tests, and Linux platform service unit tests (`LinuxSettingsStore`, `LinuxCredentialStore`, `LinuxStartupRegistrationService`, `LinuxAppUpdateService`, `--mock-snapshot`).
- [x] 5.2 Add `Avalonia.Headless.XUnit` UI tests covering zero-scroll `BentoPackingPanel` & `MainWindow` across `LeftAnchored`/`TopAnchored`/`HorizontalRibbon`/`MiniStrip` (`240×320`) with 6/7-tile & custom tile subsets, custom Skia controls, pressable `TESSEL` titlebar menu, live 4-theme / 5-accent switching, Command Palette, 6-tab Settings, Device Selector, Process Picker/Detail, and multi-pane workspace workflows.

## 6. Stage 3E — Linux Packaging, Verification Scripts, CI/Release Workflows & Docs

- [x] 6.1 Add Linux desktop integration assets under `packaging/linux/` (`tessel.desktop`, generated PNG/SVG icons), deterministic `scripts/verify-linux.sh`, and `scripts/package-linux.sh` building `.tar.gz`, `.deb`, and `.AppImage` for `x86_64` and `aarch64`.
- [x] 6.2 Wire Linux desktop verification and packaging into `.github/workflows/ci.yml` and `.github/workflows/release.yml` (unified `SHA256SUMS.txt` across all 14 assets), and update `README.md`, `AGENTS.md`, `CONTRIBUTING.md`, `SECURITY.md`, and `.github/ISSUE_TEMPLATE/` for triple-platform desktop support.

## 7. Stage 4 & Stage 5 — Independent Verification Gate, Sync & Final Checks

- [x] 7.1 Complete Independent Verification Gate (`Verification Status: PASSED` in `docs/spec-reviews/linux-desktop-host.md`) auditing `scripts/verify-linux.sh`, `scripts/package-linux.sh`, Windows cross-target build (`-p:EnableWindowsTargeting=true -warnaserror`), `scripts/verify-linux-agent.sh`, `openspec validate --all --strict`, and all rubric items with honest environment reporting.
- [x] 7.2 Reconcile all checkboxes, archive `linux-desktop-host` cleanly into `openspec/changes/archive/` syncing delta specs into `openspec/specs/`, and run `bash scripts/verify-linux.sh` (and Windows/OpenSpec checks) confirming exit `0`.
