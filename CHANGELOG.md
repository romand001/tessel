# Changelog

All notable changes to **Tessel** are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [0.6.2] - 2026-12-30

### Fixed
- **Hardened SSH Agent Bootstrap:** Enforced LF-only POSIX deploy scripts, race-free service bootstrap and credential reads, and firewall port-reachability warnings.

## [0.6.1] - 2026-12-30

### Changed
- **Startup Performance Budget:** Optimized cold startup across Windows, macOS, and Linux (deferred telemetry warmup, source-generated `AppSettingsJsonContext`, Composite ReadyToRun packaging, and `StartupProfiler` budget enforcement).

## [0.6.0] - 2026-12-30

### Changed
- **Modernized Settings Controls:** Replaced legacy checkboxes with modern pill toggle switches and hardened Settings UI conformance tests across Windows, macOS, and Linux.

## [0.5.1] - 2026-12-30

### Fixed
- **SSH Agent Deployment Reliability:** Prevented GUI OpenSSH OS-detection hangs, added per-step timeouts, and wired live deployment cancellation.

## [0.5.0] - 2026-12-30

### Added
- **Native Linux Desktop Host (`src/Tessel.Linux.App`, `src/Tessel.Linux.Telemetry`):** Added a pure .NET 10 / Avalonia UI desktop app for X11 and Wayland sharing `Tessel.App.Shared` ViewModels, with unprivileged `/proc`, `/sys`, `hwmon`, `thermal_zone`, `intel-rapl`, DRM, and runtime `dlopen` NVML telemetry plus `.tar.gz`, `.deb`, and `.AppImage` packaging (`scripts/package-linux.sh`) and headless `Avalonia.Headless.XUnit` verification (`scripts/verify-linux.sh`).

## [0.4.1] - 2026-12-30

### Fixed
- **Process List Accuracy:** Excluded Windows `System Idle Process` from live process lists and process counts.

## [0.4.0] - 2026-12-30

### Added
- **Layered Network Discovery:** Added `~/.ssh/config` host parsing, multi-NIC mDNS discovery (`_tessel._tcp` / `_ssh._tcp`), and on-demand LAN scanning in the Device Selector across Windows and macOS.

## [0.3.0] - 2026-12-30

### Added
- **Pressable TESSEL Menu & Command Palette (`Ctrl+K` / `Cmd+K`):** Added a fuzzy-searchable command palette and pressable header menu with recent command history and keyboard navigation across Windows and macOS.
- **6-Tab Settings Modal (`Ctrl+,` / `Cmd+,`):** Added General, Appearance (theme & accent catalog, UI scale, sparkline/glow toggles), Telemetry (units, history window, thermal/load thresholds, tile visibility), Alerts (cooldowns, thermal/disconnect/update notifications), Shortcuts (custom keybinding catalog), and About/Updates (SemVer GitHub Release update checker).

## [0.2.0] - 2026-12-29

### Added
- **Remote Telemetry Wire Protocol (`tessel-wire/1`):** Zero-dependency RFC 8949 canonical integer-keyed CBOR codec and 5-byte length-prefixed binary framing over TLS 1.3 (with TLS 1.2 fallback), splitting static `ServerManifest` from compact numeric `TelemetryTick`, demand-driven read-only process streaming (`ProcessSubscribe`/`ProcessUnsubscribe`), SHA-256 leaf certificate TOFU pinning, constant-time pairing tokens, per-IP auth throttling, and zero-secret `_tessel._tcp.local.` mDNS discovery.
- **Platform-Native Headless Agents (`tessel-agent`):** Lightweight zero-idle daemons for **Linux (Rust)** with `/proc`, `/sys`, `hwmon`, runtime `dlopen` NVIDIA NVML + per-PID GPU, AMD/Intel DRM, multi-socket RAPL/`amd_energy`, Raspberry Pi thermal zones, battery, and Intel/AMD NPU support; **Windows (C#)** reusing PawnIO/WMI/PDH providers via `Tessel.Windows.Telemetry`; and **macOS (Swift)** reusing unprivileged `CTesselSensors` via `TesselMacTelemetry`.
- **VS Code-Style Multi-Pane Workspace (Windows WPF & macOS SwiftUI):** Shared `PaneWorkspaceEngine` binary split-tree workspace with `Ctrl+N`/`Cmd+N` Device Selector, inline TOFU pairing, `Alt`/`Option` focus/structural-move/resize shortcuts, `Ctrl+E`/`Cmd+E` maximize toggle, modal-first `Ctrl+W`/`Cmd+W`, focused-pane `Ctrl+P`/`Cmd+P` scoping, OS credential storage (Windows DPAPI / macOS Keychain), single-local-pane visual invariance, and dimmed `RECONNECTING` backoff recovery.
- **Saved Device Management & One-Click SSH Deploy:** Two-step inline Forget confirmation, Re-pair, live SemVer agent update detection, `_ssh._tcp` LAN host discovery, and in-app SSH push-install/update across Linux, macOS, and Windows OpenSSH targets with `SHA256SUMS.txt` verification.
- **Dynamic Titlebar Polish & Triple-Platform Release Packaging:** Dynamically hides `Devices`/`Processes` titlebar buttons on narrow windows so caption controls never clip, and packages standalone `tessel-agent` archives (`Linux x86_64/aarch64` glibc 2.31, `Windows x64`, `macOS arm64`) alongside desktop installers in `.github/workflows/release.yml`.

## [0.1.0] - 2026-12-19

### Added
- **Windows Native App (`src/Tessel.Core`, `src/Tessel.App`):** Pure C# / WPF (.NET 10) hardware monitor with dark-first Obsidian Telemetry theme, zero-scroll aspect-ratio-aware `BentoGridPackingSolver` (`LeftAnchored`, `TopAnchored`, `HorizontalRibbon`, `MiniStrip`), inside-tile adaptive density tiers (`Full`/`Compact`/`Micro`), Silicon Die luminous CPU core heatmap with Physical Core vs. Logical Thread toggle, 60-second sparklines, unified Thermals & Power tile, dynamic NPU tile, Always-on-Top (`Ctrl+T`), configurable sampling cadence (`0.5s`/`1s`/`2s`), `--mock-snapshot` CLI mode, and local JSON preference persistence.
- **Keyboard-First Process Palette:** On-demand live Process Picker (`Ctrl+P` / `Cmd+P`) with live filtering, `Alt+Left/Right` (`Option+Left/Right` on macOS) sort cycling, and read-only live Process Detail modal (`Enter`), dismissed with `Esc` or `Ctrl+W`/`Cmd+W`.
- **APU & Core Tooltip Polish:** Integrated APU shared-package power classification (`Shared (APU)` / `APU`), accurate primary vs. effective clock routing, per-core SMU wattage tooltips without dead `"Temp: —"` placeholders, and clean `"—"` degradation for unavailable sensors.
- **Windows Branding & Installer:** Geometric Obsidian `TesselLogoMark` vector emblem, 6-frame `Tessel.ico`, Inno Setup 6 installer (`Tessel-Setup.exe`) with non-blocking signed PawnIO driver detection/install prompt, and `Tessel-Portable.zip` packaging (`scripts/package.ps1`).
- **Native macOS Port (`macos/`):** Pure Swift / SwiftUI (macOS 13+) app with unprivileged Mach, `sysctl`, `IOKit`, `getifaddrs`, `AppleSMC`, `libproc`, and runtime-resolved Apple Silicon `IOReport`/`IOHID` telemetry, macOS shortcuts, `--mock-snapshot <name>` mode, headless `AppIcon.icns` generation, and `.app`/`.zip`/`.dmg` packaging (`scripts/package-macos.sh`).
- **Cross-Platform Truth Pack, Docs & Release Pipeline (`shared/`, `.github/workflows/`):** Canonical `shared/design-tokens.json`, golden `shared/conformance-tests/*.json` suites, 4 `shared/mock-snapshots/*.json` fixtures, rendered high-DPI screenshots (`docs/screenshots/`), MIT `LICENSE`, `CONTRIBUTING.md`, `SECURITY.md`, issue/PR templates, and automated GitHub Release packaging.
