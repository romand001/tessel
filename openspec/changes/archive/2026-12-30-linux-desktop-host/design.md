# Design: Native Linux Desktop Host Application (Avalonia UI / .NET 10)

## Context

Tessel's architecture already cleanly isolates pure cross-platform domain logic in `src/Tessel.Core` (`net10.0`, 23 modules covering Bento packing, binary split-tree workspace, Silicon Die heatmap, telemetry formatting/history, Command Palette fuzzy/MRU search, shortcuts, themes, notifications, GitHub Release SemVer + `SHA256SUMS.txt` verification, canonical CBOR `tessel-wire/1`, TLS 1.3 TOFU networking, mDNS discovery, and SSH agent deployment). In addition, all 8 ViewModels in `src/Tessel.App/ViewModels/` have near-zero WPF coupling (only UI thread dispatch, dynamic theme brush updates, and optional `SettingsStore.FilePath` access).

Meanwhile, `agent/linux/` already proves every unprivileged Linux telemetry path (`/proc/stat`, `/proc/cpuinfo`, `cpufreq`, `/proc/meminfo`, `/proc/diskstats`, `/proc/net/dev`, `hwmon`, `thermal_zone`, `powercap/intel-rapl`, `power_supply`, `drm`, runtime `dlopen` `libnvidia-ml.so.1`, `/sys/class/accel` NPU, and `/proc/<pid>` processes).

## Goals / Non-Goals

### Goals
- Support **Windows, macOS, and Linux** as first-class native desktop host apps with visual, behavioral, and keyboard-shortcut parity across all features (Obsidian Telemetry, 4 themes × 5 accents × 3 UI scales, zero-scroll Bento Grid + MiniStrip, multi-pane split workspace, Command Palette, 6-tab Settings modal, Device Selector with mDNS/TOFU/SSH deploy, Process Picker & read-only Detail, `--mock-snapshot`).
- Reuse 100% of `src/Tessel.Core` and `src/Tessel.App.Shared` ViewModels across Windows and Linux to avoid maintaining a third core implementation.
- Build and test cleanly on standard Ubuntu/Linux machines and `ubuntu-latest` CI runners with zero extra `-dev` C headers and zero display server required (`Avalonia.Headless.XUnit`).
- Ship self-contained Linux `x86_64` and `aarch64` desktop packages (`.tar.gz`, `.deb`, `.AppImage`) verified by deterministic scripts and integrated into GitHub Actions CI and Release workflows.

### Non-Goals
- Replacing Windows WPF (`src/Tessel.App`), macOS SwiftUI (`macos/`), or the lightweight Rust Linux headless agent (`agent/linux/`).
- Requiring root privileges, `sudo`, or system `-dev` library installations to build or run the Linux desktop app.

## Decisions

### 1. Stack Selection: .NET 10 + Avalonia UI 11.3 (`src/Tessel.Linux.App`)
- **Choice**: Use Avalonia UI `11.3.24` on `.NET 10` (`net10.0`) with `Avalonia.Desktop`, `Avalonia.Themes.Fluent`, and `Avalonia.Headless.XUnit`.
- **Tradeoffs**:
  - *Pros*: Reuses 100% of `Tessel.Core` (340 KB) and all 8 ViewModels (~260 KB) directly; declarative AXAML + custom `Panel` / `DrawingContext` mirrors WPF closely for high Obsidian Telemetry fidelity; bundles SkiaSharp and loads X11/Wayland/GL/fontconfig dynamically at runtime (no `-dev` headers needed); supports native X11 + Wayland and HiDPI; supports real headless UI tests in CI without Xvfb.
  - *Cons*: Self-contained bundle (~65–85 MB) and runtime RSS (~70–120 MB) are larger than a pure Rust binary (~15 MB / ~40 MB), which is acceptable for a desktop host workstation while `agent/linux/` stays ultra-lightweight Rust for headless servers/SBCs.

### 2. Zero-Duplication Shared ViewModel Library (`src/Tessel.App.Shared`)
- **Choice**: Move the 8 UI-framework-agnostic ViewModels (`ViewModelBase`, `DashboardViewModel`, `WorkspaceViewModel`, `SettingsViewModel`, `CommandPaletteViewModel`, `DeviceSelectorViewModel`, `ProcessPickerViewModel`, `ProcessDetailViewModel`), `StaticMockProviders`, `Null*` services, and `GitHubReleaseUpdateService` into `src/Tessel.App.Shared` (`net10.0`), preserving `Tessel.App.ViewModels` and `Tessel.App.Services` namespaces.
- **Runtime Bridge**: Introduce `WorkspaceRuntimeHooks` (`DispatchToUi`, `ApplyTheme`, `LocalOsTag`) and `IFileBackedSettingsStore`. Both `src/Tessel.App` (WPF) and `src/Tessel.Linux.App` (Avalonia) register their platform implementations via `[ModuleInitializer]` (and `WorkspaceViewModel` still accepts explicit constructor overrides for deterministic unit tests).
- **Platform Summary**: Update `SettingsViewModel.PlatformSummary` and local pane `OsTag` to reflect the active OS (`Windows` / `Linux` / `macOS`) accurately instead of hardcoding `"Windows"`.

### 3. Native Unprivileged Linux Telemetry (`src/Tessel.Linux.Telemetry`)
- **Choice**: Implement pure C# Linux telemetry providers (`LinuxTelemetryProvider`, `LinuxProcessTelemetryProvider`, `LinuxNvmlLoader`, `LinuxProcParsers`) mirroring the proven algorithms of `agent/linux/src/{telemetry,nvml,processes}.rs`.
- **Hardware & Sensor Constraints**:
  - CPU topology & loads: `/proc/stat` deltas + `/proc/cpuinfo` & `/sys/devices/system/cpu/cpu*/topology/{physical_package_id,core_id}` physical core grouping + `cpufreq/scaling_cur_freq`.
  - Memory: `/proc/meminfo` (`MemTotal`, `MemAvailable`, `Cached` + `Buffers` + `SReclaimable`, `Committed_AS`).
  - Storage: `/proc/diskstats` physical block device deltas (skipping `loop*`, `ram*`, `zram*`, `dm-*`, `sr*`, partition suffixes) + `/sys/block/<dev>/device/model` + NVMe `hwmon` drive temps.
  - Network: `/proc/net/dev` non-virtual active interface selection + `/sys/class/net/<iface>/{operstate,speed,carrier}`.
  - Thermals & Power: `/sys/class/hwmon/hwmon*` (CPU `coretemp`/`k10temp`/`zenpower`, per-core `Core N` temps, GPU `amdgpu`/`nouveau`/`i915`/`xe`, NVMe `nvme`, fans `fan*_input`, power `power*_average`/`power*_input`) + `/sys/class/thermal/thermal_zone*` fallback for ARM/SBCs + `/sys/class/powercap/intel-rapl*` energy_uj wraparound-safe delta wattage + `/sys/class/power_supply/*` battery.
  - GPU: Runtime `NativeLibrary.TryLoad("libnvidia-ml.so.1")` P/Invoke for NVIDIA utilization, VRAM, clock, temp, power, and per-PID GPU utilization; `/sys/class/drm/card*/device` fallback for AMD/Intel GPUs (including shared APU package-power classification via `IntegratedGpuClassifier`).
  - NPU: `/sys/class/accel/accel*` detection (AMD XDNA `amdxdna`, Intel VPU `intel_vpu`) with safe degradation when absent.
  - Processes: `/proc/<pid>/{stat,status,io,fd}` using P/Invoke `sysconf(_SC_CLK_TCK)` & `sysconf(_SC_PAGESIZE)` (handling x86_64 4KB and ARM64 16KB/64KB kernels), guarding `(pid, start_time_ticks)` against PID reuse, degrading inaccessible root `/proc/<pid>/{io,fd}` cleanly to `0`.
  - Every file/sysfs parser accepts an injectable root directory (`procRoot`, `sysRoot`) so unit tests exercise deterministic synthetic fixtures on both Linux and Windows!

### 4. Linux Desktop Ergonomics & Platform Services (`src/Tessel.Linux.App`)
- **Frameless Window & Titlebar**: Custom 32px Obsidian titlebar with pressable top-left `TESSEL` brand dropdown menu button (`TesselLogoMark` + `"TESSEL"` collapsing text in MiniStrip `< 380px`), drag via `BeginMoveDrag`, double-click maximize/restore, right-side Linux window caption buttons (`Minimize`, `Maximize/Restore`, `Close`), and edge resize support across X11 and Wayland (`ExtendClientAreaToDecorationsHint="True"`, `SystemDecorations="BorderOnly"` or custom resize borders when `SystemDecorations="None"`).
- **Dynamic Theme Engine (`AvaloniaThemeManager`)**: Synchronizes all 4 themes × 5 accents into `Application.Current.Resources` (`DynamicResource` brushes/colors) and `AvaloniaObsidianBrushes` for live theme switching without restart.
- **XDG Settings (`LinuxSettingsStore`)**: Atomic write (`temp` + `File.Move(overwrite: true)`) to `$XDG_CONFIG_HOME/tessel/settings.json` (default `~/.config/tessel/settings.json`), clamping restored window bounds to detected Avalonia screen geometry (defaulting safely to `1920×1080` in headless mode).
- **Secure Credentials (`LinuxCredentialStore`)**:
  - Primary: FreeDesktop Secret Service via `secret-tool` (`lookup`/`store`/`clear` with `service=com.tessel.remote-agent.tokens`, `device-id=<id>`) using `ArgumentList` (token piped via stdin — never exposed on command-line arguments!).
  - Fallback (headless / minimal WMs without `gnome-keyring` or `kwallet`): AES-256-GCM authenticated encryption stored in `$XDG_DATA_HOME/tessel/credentials.enc` (file mode `0600` on Unix) using a per-user `0600` key file derived with `/etc/machine-id` + user salt so pairing tokens are NEVER stored as plaintext in `settings.json`.
- **OS Notifications (`LinuxNotificationService`)**: Invokes `notify-send` via `ArgumentList` (no shell interpolation) with urgency mapped from `NotificationCategory` (`critical`/`normal` for thermal/disconnect, `low`/`normal` for updates/test), degrading silently if `notify-send` or a notification daemon is absent.
- **XDG Autostart (`LinuxStartupRegistrationService`)**: Writes/removes `$XDG_CONFIG_HOME/autostart/tessel.desktop` (`Type=Application`, `Name=Tessel`, `Exec=<$APPIMAGE or Environment.ProcessPath>`, `X-GNOME-Autostart-enabled=true`).
- **System Tray (`LinuxTrayIconService`)**: Uses Avalonia `TrayIcon` (`StatusNotifierItem` on Linux KDE/GNOME/wlroots) with `Show Tessel`, `Command Palette`, `Settings`, `Always on Top`, `Restart Tessel`, `Quit Tessel`, and Close-to-Tray intercept.
- **SHA-256-Verified Updater (`GitHubReleaseUpdateService` + Linux launcher)**:
  - `ReleaseUpdateEvaluator.GetExpectedAssetName` adds `"linux-x64" -> Tessel-v{VER}-Linux-x86_64.AppImage` and `"linux-arm64" -> Tessel-v{VER}-Linux-aarch64.AppImage` in both C# and Swift (plus `shared/conformance-tests/notifications-and-updates.json`).
  - After strict `SHA256SUMS.txt` verification, Linux sets executable permissions (`0755`) on the verified `.AppImage` and launches it cleanly (never running unverified binaries; deleting mismatched downloads immediately).
- **Keyboard Shortcuts**: Uses standard Linux `Ctrl`/`Alt` chords (`FormatForWindows()` formatting such as `Ctrl+Shift+P`, `Ctrl+,`, `Ctrl+N`, `Ctrl+P`, `Ctrl+T`, `Ctrl+E`, `Ctrl+W`, `Alt+Arrows`, `Alt+Shift+Arrows`, `Alt+=`/`Alt+-`, `Alt+Left`/`Alt+Right`), with shortcut capture in `Settings -> Shortcuts` taking priority over modal dismissal so `Esc` cancels recording cleanly.

### 5. Packaging & Distribution (`packaging/linux/`, `scripts/package-linux.sh`)
- Build self-contained .NET 10 output (`dotnet publish -c Release -r linux-x64 --self-contained true` / `linux-arm64`).
- Produce three formats per architecture in `dist-linux/`:
  1. `Tessel-v{VER}-Linux-{arch}.tar.gz`: Portable self-contained directory containing `Tessel`, bundled native libraries, `tessel.desktop`, and icons.
  2. `Tessel-v{VER}-Linux-{arch}.deb`: Debian/Ubuntu package built deterministically via `dpkg-deb --build` installing into `/opt/tessel/`, symlinking `/usr/bin/tessel`, installing `/usr/share/applications/tessel.desktop` and `/usr/share/icons/hicolor/{scalable,256x256,64x64,48x48,32x32,16x16}/apps/tessel.{svg,png}`.
  3. `Tessel-v{VER}-Linux-{arch}.AppImage`: Portable AppImage assembled from `Tessel.AppDir` (`AppRun`, `tessel.desktop`, `tessel.png`, `usr/lib/tessel/*`) via `appimagetool` (auto-located or downloaded in CI/packaging script with `--skip-appimage` escape hatch only for offline dev runs; CI requires all 3 artifacts).

## Test Strategy & Design Decisions

### Tier 1: Shared Core & Conformance Suite (`tests/Tessel.Core.Tests`, `macos/Tests/TesselCoreTests`)
- Validates `shared/design-tokens.json` (including `linuxUiFont`/`linuxMonoFont`) and `shared/conformance-tests/notifications-and-updates.json` (including `linux-x64` and `linux-arm64` AppImage asset names) identically in C# and Swift.
- Executes headlessly on Linux, Windows, and macOS with zero UI or hardware dependencies.

### Tier 2: Linux Telemetry & Platform Service Unit Suite (`tests/Tessel.Linux.Tests`)
- **Synthetic `/proc` & `/sys` Fixture Tests** (run on BOTH Linux and Windows in `Tessel.sln`!): Injects temporary mock filesystem trees into `LinuxProcParsers`, `LinuxTelemetryProvider`, and `LinuxProcessTelemetryProvider` to deterministically test CPU topology grouping (hybrid/SMT cores), `/proc/stat` deltas, `/proc/meminfo`, `/proc/diskstats` filtering & throughput, `/proc/net/dev` active NIC selection, `hwmon` CPU/GPU/NVMe temps & fans, `thermal_zone` ARM fallback, `intel-rapl` energy wraparound deltas, `power_supply` battery, DRM AMD/Intel GPU + shared APU package power detection, `/sys/class/accel` NPU detection, and `/proc/<pid>` CPU/RSS/IO/PID-reuse protection.
- **Defensive Live Linux Smoke Test** (guarded `OperatingSystem.IsLinux()`): Samples real host `/proc` and `/sys` unprivileged without crashing, verifying valid CPU/memory metrics and safe `null` degradation on VMs or hosts without hardware sensors/NVML/NPU.
- **Platform Service Unit Tests**: Tests `LinuxSettingsStore` (XDG path, atomic writes, corruption fallback, backward compatibility), `LinuxCredentialStore` (encrypted fallback round-trip, `0600` permissions, deletion, zero plaintext in `settings.json`), `LinuxStartupRegistrationService` (XDG `.desktop` write/verify/remove in temp dir), `LinuxAppUpdateService` (mock `HttpMessageHandler` verifying `SHA256SUMS.txt` match/mismatch deletion for Linux AppImage), and `App.TryCreateMockProviders` (`--mock-snapshot`).

### Tier 3: Avalonia Headless UI, Layout, Theme & Modal Test Suite (`tests/Tessel.Linux.Tests` via `Avalonia.Headless.XUnit`)
- Runs completely headlessly (no X11/Wayland display server or Xvfb required!) on both Linux and Windows CI runners using DI test doubles (`ITelemetryProvider`, `IProcessTelemetryProvider`, `ISettingsStore`, `ICredentialStore`, `IDeviceDiscoveryService`, `IRemoteAgentClient`, `INotificationService`, `IStartupRegistrationService`, `ITrayIconService`, `IAppUpdateService`, `IAppLifecycleService`).
- Verifies:
  - Zero-scroll `BentoPackingPanel` & `MainWindow` across `LeftAnchored` (`1240×780`), `TopAnchored` (`600×780`), `HorizontalRibbon` (`1080×300`), and `MiniStrip` (`300×640` and `240×320`) with both 6-tile and 7-tile NPU snapshots and custom visible tile subsets.
  - Custom Skia controls (`SparklineControl` null gaps & isolated dots, `CoreMatrixControl` Silicon Die Physical/Logical toggle & tooltips, `CoreSpectrumControl`, `TesselLogoMark`) measure, arrange, and render without throwing.
  - Pressable top-left `TESSEL` dropdown menu button (collapsing wordmark text in MiniStrip while keeping logo clickable and caption buttons unclipped down to `240px`).
  - Live dynamic theme/accent switching (all 4 themes × 5 accents updating `DynamicResource` brushes).
  - Keyboard-first workflows: `Ctrl+Shift+P` Command Palette search/MRU/execution, `Ctrl+,` 6-tab Settings modal live-apply & click-to-record shortcut conflict protection, `Ctrl+N` Device Selector & inline TOFU pairing, `Ctrl+P` Process Picker sort cycling & read-only Process Detail modal, and multi-pane split/navigate/move/resize/maximize/close (`Alt+Arrows`, `Alt+Shift+Arrows`, `Alt+=`/`Alt+-`, `Ctrl+E`, `Ctrl+W`, `Ctrl+T`).

### Tier 4: Packaging, Verification Harness & Live Desktop Rubric (`scripts/verify-linux.sh`, `scripts/package-linux.sh`)
- `scripts/verify-linux.sh` deterministically runs `-warnaserror` build, `Tessel.Core.Tests`, `Tessel.Linux.Tests`, `openspec validate --all --strict`, Spec Process Gate, and `scripts/verify-linux-agent.sh`.
- `scripts/package-linux.sh` produces and verifies non-empty `.tar.gz`, `.deb` (validated via `dpkg-deb --info` & `--contents`), and `.AppImage` artifacts.
- **Headless Server / CI Environment Boundary**: When executing on a headless Linux host without an active X11/Wayland compositor, live interactive window-manager checks (Wayland/X11 drag, live KDE/GNOME tray rendering, desktop `notify-send` toast popup, and live AppImage visual launch) are honestly recorded as manual bare-metal desktop checks per `docs/SPEC_PROCESS.md` while all automated headless Avalonia UI, live `/proc` telemetry, conformance, and packaging checks pass completely.

## Risks / Tradeoffs

- **Windows CI (`scripts/verify.ps1`) runs `dotnet build Tessel.sln -warnaserror` and `dotnet test Tessel.sln`**: Any project added to `Tessel.sln` must compile cleanly with zero warnings and pass all tests on `windows-latest` as well as `ubuntu-latest`. Keeping `Tessel.App.Shared`, `Tessel.Linux.Telemetry`, `Tessel.Linux.App`, and `Tessel.Linux.Tests` pure `net10.0` (with Linux-only live `/proc` assertions guarded by `OperatingSystem.IsLinux()`) guarantees green builds and tests on both Windows and Linux.
- **macOS CI (`macos-15`) parses `shared/conformance-tests/notifications-and-updates.json`**: Updating `ReleaseUpdateEvaluator.swift` simultaneously with `ReleaseUpdateEvaluator.cs` guarantees `macos-verify` stays 100% green.
- **Wayland vs X11 Window Chrome & Always-on-Top**: Wayland compositors restrict programmatic window positioning and global always-on-top depending on compositor policies; `MainWindow` degrades gracefully when compositor ignores `Position` or `Topmost` without throwing, while working natively on X11 and XWayland.
- **AppImage Generation in CI (`ubuntu-latest`)**: `appimagetool` requires `--appimage-extract-and-run` (or `APPIMAGE_EXTRACT_AND_RUN=1`) in containers without FUSE; `scripts/package-linux.sh` sets `APPIMAGE_EXTRACT_AND_RUN=1` automatically so packaging works identically in containers and local dev machines.
