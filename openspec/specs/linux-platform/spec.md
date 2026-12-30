# linux-platform Specification

## Purpose

Defines the native Linux desktop host application (`src/Tessel.Linux.App`) built with .NET 10 and Avalonia UI, its shared cross-platform ViewModel layer (`src/Tessel.App.Shared`), unprivileged `/proc`/`/sys`/DRM/NVML telemetry providers (`src/Tessel.Linux.Telemetry`), Linux-idiomatic X11/Wayland chrome, XDG settings/autostart/credential services, mock-snapshot verification mode, headless test suite (`tests/Tessel.Linux.Tests`), and automated Linux verification and packaging scripts.

## Requirements

### Requirement: Native .NET 10 / Avalonia UI Linux Desktop Application Structure (`src/Tessel.Linux.App`)
The repository MUST provide a native Linux desktop host application under `src/Tessel.Linux.App` built with .NET 10 and Avalonia UI (zero WebView or Electron dependencies, zero required system `-dev` C headers to compile), reusing `src/Tessel.Core` and `src/Tessel.App.Shared`, isolating Linux hardware/process sampling in `src/Tessel.Linux.Telemetry`, and providing headless tests in `tests/Tessel.Linux.Tests`.

#### Scenario: Linux desktop projects build cleanly with zero warnings on Linux and Windows
- **WHEN** `dotnet build -warnaserror` builds `src/Tessel.Core`, `src/Tessel.App.Shared`, `src/Tessel.Linux.Telemetry`, `src/Tessel.Linux.App`, and `tests/Tessel.Linux.Tests`
- **THEN** all projects compile cleanly with zero warnings and zero errors without requiring Electron, WebView, or extra distro `-dev` packages, while `src/Tessel.App` and `tests/Tessel.App.Tests` continue compiling with zero breaking changes

### Requirement: Unprivileged Native Linux Hardware Telemetry (`src/Tessel.Linux.Telemetry`)
The Linux telemetry provider (`LinuxTelemetryProvider`) MUST collect live system telemetry unprivileged without root permissions or custom kernel modules—reading `/proc`, `/sys` (`cpufreq`, `hwmon`, `thermal_zone`, `powercap`, `power_supply`, `drm`, `accel`), and runtime-loaded NVIDIA NVML (`libnvidia-ml.so.1`)—and MUST degrade unavailable sensors cleanly to `null` (`"—"`).

#### Scenario: Application launches unprivileged on a Linux workstation
- **WHEN** `Tessel` runs as a standard non-root user on a Linux desktop or laptop (x86_64 or aarch64)
- **THEN** `LinuxTelemetryProvider` reports live aggregate and per-core/per-thread CPU utilization, clock speeds, memory breakdown, physical disk throughput and active percentage, active non-virtual network throughput and link speed, available `hwmon`/`thermal_zone` temperatures and fans, RAPL/hwmon wattage, battery state, NVIDIA (via runtime `libnvidia-ml.so.1`) or AMD/Intel DRM GPU metrics (including shared APU package-power classification), and NPU availability when exposed, without requiring `sudo` or throwing exceptions

#### Scenario: Application runs on a headless VM or container lacking hardware sensors or GPUs
- **WHEN** `LinuxTelemetryProvider` samples on a virtualized CI runner or host missing `hwmon`, RAPL, NVML, DRM, battery, fan, or NPU devices
- **THEN** missing sensors resolve cleanly to `null` (`"—"` in UI), CPU/memory/storage/network sampling completes without crashing, and `Npu.IsAvailable` resolves cleanly to `false`

### Requirement: Unprivileged Native Linux Per-Process Telemetry (`/proc`)
The Linux process telemetry provider (`LinuxProcessTelemetryProvider`) MUST sample running processes on demand from `/proc/<pid>`, dynamically querying `sysconf(_SC_CLK_TCK)` and `sysconf(_SC_PAGESIZE)`, guarding `(pid, start_time_ticks)` against PID reuse, optionally attaching NVML per-PID GPU utilization, and degrading unreadable root-owned fields cleanly without throwing.

#### Scenario: User opens Process Picker (`Ctrl+P`) and Process Detail unprivileged on Linux
- **WHEN** the user opens `Ctrl+P` without root privileges and selects a process with `Enter`
- **THEN** `LinuxProcessTelemetryProvider` enumerates accessible processes with live CPU %, Working Set (RSS), Private Memory (`RssAnon`), Disk I/O rates, optional NVML GPU %, thread count, open FD count (`Handles`), uptime, PID, and Parent PID, safely degrades root-restricted `/proc/<pid>/{io,fd}` to `0`, and transitions the Process Detail modal to `"EXITED"` if the process exits or its PID is reused

### Requirement: Native Linux Desktop Ergonomics, Full Feature Parity, XDG Services, and Mock-Snapshot Mode
The Linux Avalonia desktop app MUST deliver Obsidian Telemetry and multi-pane parity with Windows and macOS, including the 32px titlebar pressable `TESSEL` menu, zero-scroll `BentoPackingPanel`, Silicon Die heatmap, all 5 modals, live themes/accents/scales, `Ctrl`/`Alt` shortcuts, XDG settings/autostart/tray/notifications/credentials/updater services, and `--mock-snapshot <name-or-path>` launch mode.

#### Scenario: User invokes Linux shortcuts, switches themes, splits panes, and restarts
- **WHEN** the user presses `Ctrl+Shift+P` (Command Palette), `Ctrl+,` (6-tab Settings), `Ctrl+N` (Device Selector), `Ctrl+P` (Process Picker), `Ctrl+T` (Always-on-Top), `Ctrl+E` (Maximize Pane), `Ctrl+W` (Close Modal/Pane), switches themes/accents/units/visible tiles, resizes across `LeftAnchored`, `TopAnchored`, `HorizontalRibbon`, and `MiniStrip` down to `240×320`, closes, and relaunches
- **THEN** all views render with zero scrollbars and zero clipping, theme and unit updates apply live immediately, and preferences/bounds/workspace persist atomically in `$XDG_CONFIG_HOME/tessel/settings.json`

#### Scenario: Developer launches Linux app with `--mock-snapshot`
- **WHEN** `Tessel` is invoked on Linux with `--mock-snapshot peak-npu-load` (or another fixture from `shared/mock-snapshots/`)
- **THEN** `MockSnapshotLoader` resolves the fixture into static providers without polling `/proc` or `/sys`, rendering identical deterministic 6-tile/7-tile layouts and readouts to Windows and macOS

### Requirement: Linux Verification Harness (`scripts/verify-linux.sh`) and Multi-Format Packaging (`scripts/package-linux.sh`)
The repository MUST provide `scripts/verify-linux.sh` to build and test all Linux desktop, core, and agent targets with `-warnaserror` and strict OpenSpec checks, plus `scripts/package-linux.sh` to package self-contained Linux `x86_64` and `aarch64` `.tar.gz`, `.deb` (with `tessel.desktop` and hicolor icons), and `.AppImage` artifacts.

#### Scenario: Linux verification and packaging scripts execute on Ubuntu/Linux
- **WHEN** `bash scripts/verify-linux.sh` and `bash scripts/package-linux.sh --arch x86_64 --output-dir dist-linux` run on Linux
- **THEN** `scripts/verify-linux.sh` exits `0` with all Core conformance, Avalonia Headless UI, Linux telemetry, OpenSpec, and Rust Linux agent tests passing with zero warnings, and `scripts/package-linux.sh` outputs valid, non-empty `Tessel-v<ver>-Linux-x86_64.tar.gz`, `Tessel-v<ver>-Linux-x86_64.deb`, and `Tessel-v<ver>-Linux-x86_64.AppImage` packages
