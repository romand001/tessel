# Proposal: Native Linux Desktop Host Application (Avalonia UI / .NET 10)

## Why

Tessel currently ships pure native desktop host applications for Windows 10/11 (C# / WPF / .NET 10) and macOS 13+ (Swift / SwiftUI), while Linux is supported only as a headless `tessel-agent` remote target. Developers running Linux workstations—including Ubuntu, Fedora, Arch, and hybrid Wayland/X11 desktops running autonomous coding agents, Docker stacks, and GPU/NPU workloads—cannot run the Tessel host dashboard locally or use Linux as their multi-machine monitoring cockpit.

By building the Linux desktop host on **.NET 10 + Avalonia UI** (`src/Tessel.Linux.App`) backed by a shared pure-C# ViewModel library (`src/Tessel.App.Shared`) and a native unprivileged Linux telemetry library (`src/Tessel.Linux.Telemetry`), Tessel achieves **100% reuse of `src/Tessel.Core` and its ViewModels**, keeps core domain logic synchronized across two languages (C# and Swift) instead of duplicating 23 core modules into a third language, builds cleanly on Linux and Windows without extra system `-dev` headers, supports both X11 and Wayland with Skia GPU acceleration, and enables deterministic headless UI verification via `Avalonia.Headless.XUnit`.

## What Changes

- **Shared Pure-C# ViewModel Layer (`src/Tessel.App.Shared`)**:
  - Extract the platform-agnostic ViewModels (`ViewModelBase`, `DashboardViewModel`, `WorkspaceViewModel`, `SettingsViewModel`, `CommandPaletteViewModel`, `DeviceSelectorViewModel`, `ProcessPickerViewModel`, `ProcessDetailViewModel`), `StaticMockProviders`, `Null*` test/fallback services, and `GitHubReleaseUpdateService` into a `net10.0` library preserving existing `Tessel.App.ViewModels` and `Tessel.App.Services` namespaces so Windows (`src/Tessel.App`, `tests/Tessel.App.Tests`) retains 100% API compatibility with minimal surgical changes.
  - Introduce `WorkspaceRuntimeHooks` (UI thread dispatch, dynamic theme applier, and local OS tag) and `IFileBackedSettingsStore` so Windows WPF and Linux Avalonia bind cleanly without ViewModel duplication.
- **Native Unprivileged Linux Telemetry (`src/Tessel.Linux.Telemetry`)**:
  - Implement `LinuxTelemetryProvider` (`ITelemetryProvider`) and `LinuxProcessTelemetryProvider` (`IProcessTelemetryProvider`) reading `/proc/stat`, `/proc/cpuinfo` & sysfs CPU topology, `cpufreq`, `/proc/meminfo`, `/proc/diskstats` & `/sys/block`, `/proc/net/dev` & `/sys/class/net`, `/sys/class/hwmon`, `/sys/class/thermal/thermal_zone*` fallback, `/sys/class/powercap/intel-rapl`, `/sys/class/power_supply`, `/sys/class/drm` AMD/Intel GPUs, runtime `NativeLibrary.TryLoad` (`dlopen`) NVIDIA NVML (`libnvidia-ml.so.1`) GPU & per-PID utilization, `/sys/class/accel` NPU detection, and `/proc/<pid>/{stat,status,io,fd}` with dynamic `sysconf(_SC_CLK_TCK)` / `sysconf(_SC_PAGESIZE)` queries and `(pid, start_time_ticks)` PID-reuse protection.
  - Degrade unavailable sensors and root-owned process fields cleanly to `null` (`"—"`) without requiring root or kernel modules.
- **Native Linux Desktop Host (`src/Tessel.Linux.App`, Avalonia UI 11.3)**:
  - Deliver full feature and visual parity with Windows and macOS: frameless 32px Obsidian titlebar with pressable top-left `TESSEL` brand menu button (`TesselLogoMark` + `"TESSEL"`, collapsing wordmark text in `MiniStrip` `< 380px`), X11/Wayland caption controls (`Minimize`/`Maximize`/`Close`), drag & resize support, HiDPI scaling, Always-on-Top (`Ctrl+T`), and standard `Ctrl`/`Alt` keyboard shortcuts.
  - Implement zero-scroll `BentoPackingPanel`, `BentoGridView`, `MiniStripView`, `WorkspacePaneHost` (split-tree multi-pane workspace with 22px Obsidian headers, draggable `[0.15, 0.85]` splitters, dimmed `0.45` reconnect/error overlays, `RE-PAIR` and `↑ UPDATE` controls), custom Skia `DrawingContext` controls (`SparklineControl`, `CoreMatrixControl` Silicon Die heatmap with luminance glow & adaptive tooltips, `CoreSpectrumControl`, `TesselLogoMark`), and all 5 modals (`CommandPaletteModal`, 6-tab `SettingsModal`, `DeviceSelectorModal` with mDNS `_tessel._tcp`/`_ssh._tcp` & inline TOFU pairing & SSH agent install/update, `ProcessPickerModal`, and strictly read-only `ProcessDetailModal`).
  - Implement Linux platform services: `LinuxSettingsStore` (`$XDG_CONFIG_HOME/tessel/settings.json` atomic writes), `LinuxCredentialStore` (FreeDesktop Secret Service via `secret-tool` with `0600` encrypted `$XDG_DATA_HOME/tessel/credentials.enc` fallback when no keyring daemon is active — never plaintext in `settings.json`), `LinuxNotificationService` (FreeDesktop `notify-send`), `LinuxStartupRegistrationService` (`$XDG_CONFIG_HOME/autostart/tessel.desktop`), `LinuxTrayIconService` (Avalonia `TrayIcon` StatusNotifierItem/AppIndicator), `LinuxAppUpdateService` (SHA-256 verified GitHub Release AppImage download & launch), `LinuxAppLifecycleService` (clean restart, `xdg-open` folder/URL, clipboard), and `--mock-snapshot <name-or-path>` deterministic launch mode.
- **Shared Truth Pack, Swift Parity, Verification, Packaging, and CI/Release**:
  - Extend `shared/design-tokens.json` with `linuxUiFont` and `linuxMonoFont`, and extend `shared/conformance-tests/notifications-and-updates.json` + C# `ReleaseUpdateEvaluator.cs` + Swift `ReleaseUpdateEvaluator.swift` with `linux-x64` (`Tessel-v{VER}-Linux-x86_64.AppImage`) and `linux-arm64` (`Tessel-v{VER}-Linux-aarch64.AppImage`) asset rules.
  - Add `tests/Tessel.Linux.Tests` (`Avalonia.Headless.XUnit` UI/layout/modal/theme/workspace tests + synthetic `/proc`/`/sys` parser tests + live Linux `/proc` smoke tests + Linux service tests).
  - Add `packaging/linux/` desktop integration assets (`tessel.desktop`, multi-size PNG/SVG icons), `scripts/verify-linux.sh`, and `scripts/package-linux.sh` producing portable `.tar.gz`, `.deb`, and `.AppImage` artifacts for `x86_64` and `aarch64`.
  - Wire Linux desktop verification and packaging into `.github/workflows/ci.yml` and `.github/workflows/release.yml` (adding Linux desktop assets to unified `SHA256SUMS.txt`), and update repository documentation (`README.md`, `AGENTS.md`, `CONTRIBUTING.md`, `SECURITY.md`, `.github/ISSUE_TEMPLATE/`).

## Capabilities

### New Capabilities
- `linux-platform`: Pure native .NET 10 / Avalonia UI Linux desktop host (`src/Tessel.Linux.App`), shared pure-C# ViewModel library (`src/Tessel.App.Shared`), unprivileged native Linux hardware & process telemetry provider (`src/Tessel.Linux.Telemetry`), XDG/FreeDesktop platform services, `--mock-snapshot` launch mode, headless UI & telemetry verification harness (`scripts/verify-linux.sh`), and `.tar.gz`/`.deb`/`.AppImage` packaging pipeline (`scripts/package-linux.sh`).

### Modified Capabilities
- `cross-platform-conformance`: Add Linux font tokens to `shared/design-tokens.json`, add `linux-x64`/`linux-arm64` release asset cases to `shared/conformance-tests/notifications-and-updates.json` (validated in both C# and Swift), and extend `.github/workflows/ci.yml` with Linux desktop verification and packaging checks.
- `app-settings`: Extend General, Notifications, Shortcuts, and Updates & About platform mechanics to cover Linux XDG settings (`~/.config/tessel/settings.json`), XDG autostart (`~/.config/autostart/tessel.desktop`), StatusNotifierItem system tray, FreeDesktop desktop notifications, and SHA-256-verified Linux `.AppImage` updates.
- `remote-protocol`: Extend OS-backed credential storage to specify Linux FreeDesktop Secret Service primary storage with `0600` machine-key-encrypted XDG fallback (never plaintext in `settings.json`).
- `testing-architecture`: Add `tests/Tessel.Linux.Tests` (Avalonia Headless UI/layout/modal/theme/workspace suite, synthetic & live `/proc`/`/sys` telemetry tests, and Linux service tests) and `scripts/verify-linux.sh`.
- `public-distribution`: Extend `.github/workflows/release.yml` and public documentation (`README.md`, `AGENTS.md`, `CONTRIBUTING.md`, `SECURITY.md`) to distribute and document triple-platform desktop binaries (Windows, macOS, Linux `.tar.gz`/`.deb`/`.AppImage`) alongside headless agents under unified `SHA256SUMS.txt`.

## Impact

- **Core & Shared (`shared/`, `src/Tessel.Core`, `macos/Sources/TesselCore`)**: Backward-compatible additions for Linux typography tokens and `linux-x64`/`linux-arm64` updater asset resolution across C# and Swift.
- **Shared ViewModels (`src/Tessel.App.Shared`, `src/Tessel.App`, `Tessel.sln`)**: Moves platform-agnostic ViewModels and services into `src/Tessel.App.Shared` while keeping namespaces identical so Windows `src/Tessel.App` and `tests/Tessel.App.Tests` continue compiling and passing with zero breaking changes.
- **Linux Host (`src/Tessel.Linux.Telemetry`, `src/Tessel.Linux.App`, `tests/Tessel.Linux.Tests`)**: Adds full native Linux desktop host app, unprivileged telemetry providers, and automated headless UI & telemetry test suite.
- **Packaging, Scripts & CI (`packaging/linux/`, `scripts/verify-linux.sh`, `scripts/package-linux.sh`, `.github/workflows/{ci,release}.yml`)**: Adds deterministic Linux verification, `.tar.gz`/`.deb`/`.AppImage` packaging, triple-platform CI parity, and unified release publishing.

## Out of Scope

- **Flatpak / Snap Store / AUR / RPM Packages**: Initial Linux desktop distribution targets portable `.tar.gz`, Debian/Ubuntu `.deb`, and portable `.AppImage` for `x86_64` and `aarch64`; distro-specific store submissions (Flathub, Snapcraft, RPM/COPR, AUR) are out of scope for this change.
- **Rewriting Windows WPF (`src/Tessel.App`) or macOS SwiftUI (`macos/`) onto Avalonia**: Windows remains pure native C# / WPF and macOS remains pure native Swift / SwiftUI; Avalonia is used specifically for the Linux desktop host while sharing `Tessel.Core` and `Tessel.App.Shared`.
- **Root / Privileged Linux Sensor Daemons or Kernel Modules**: Linux desktop telemetry runs strictly unprivileged via `/proc`, `/sys`, and runtime `dlopen` NVML (`libnvidia-ml.so.1`); privileged `setuid` helpers, `polkit` elevation, or custom kernel modules are out of scope.
- **Process Termination / Signal Mutation**: The Linux Process Detail modal remains strictly read-only, matching Windows and macOS.
- **Replacing the Rust Headless Linux Agent (`agent/linux/`)**: The lightweight Rust `tessel-agent` remains the dedicated headless Linux daemon for minimal server/SBC footprint.
- **GPG / Cosign Linux Package Signing Secrets**: No private signing keys are committed; release verification relies on `SHA256SUMS.txt` generated deterministically in GitHub Actions.
