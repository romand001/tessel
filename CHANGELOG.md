# Changelog

All notable changes to **Tessel** are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added
- Public GitHub repository presentation: `README.md` with rendered high-DPI Obsidian Telemetry screenshots (`docs/screenshots/`), MIT `LICENSE`, `CONTRIBUTING.md`, `SECURITY.md`, `CHANGELOG.md`, and structured GitHub issue/PR templates (including a Hardware Compatibility Report form).
- Windows `--mock-snapshot <name-or-path>` CLI launch mode and pure `Tessel.Core.MockSnapshotLoader` for sensor-free visual verification matching macOS parity.
- Automated dual-platform GitHub Release workflow (`.github/workflows/release.yml`) building verified Windows (`Setup.exe`, `Portable.zip`) and macOS (`.dmg`, `.zip`) artifacts with `SHA256SUMS.txt`.

### Changed
- Updated `AGENTS.md` to reflect the dual-platform Windows + macOS architecture and shared conformance truth pack.

## [1.0.0] - 2026-12-19

### Added
- **Windows Native App (`src/Tessel.Core`, `src/Tessel.App`):** Pure C# / WPF (.NET 10) hardware monitor with dark-first Obsidian Telemetry theme, zero-scroll aspect-ratio-aware `BentoGridPackingSolver` (`LeftAnchored`, `TopAnchored`, `HorizontalRibbon`, `MiniStrip`), inside-tile adaptive density tiers (`Full`/`Compact`/`Micro`), Silicon Die luminous CPU core heatmap with Physical Core vs. Logical Thread toggle, 60-second sparklines, unified Thermals & Power tile, dynamic NPU tile, Always-on-Top (`Ctrl+T`), configurable sampling cadence (`0.5s`/`1s`/`2s`), and local JSON preference persistence.
- **Keyboard-First Process Palette:** On-demand live Process Picker (`Ctrl+P` / `Cmd+P`) with live filtering, `Alt+Left/Right` (`Option+Left/Right` on macOS) sort cycling, and read-only live Process Detail modal (`Enter`), dismissed with `Esc` or `Ctrl+W`/`Cmd+W`.
- **APU & Core Tooltip Polish:** Integrated APU shared-package power classification (`Shared (APU)` / `APU`), accurate primary vs. effective clock routing, per-core SMU wattage tooltips without dead `"Temp: —"` placeholders, and clean `"—"` degradation for unavailable sensors.
- **Windows Branding & Installer:** Geometric Obsidian `TesselLogoMark` vector emblem, 6-frame `Tessel.ico`, Inno Setup 6 installer (`Tessel-Setup.exe`) with non-blocking signed PawnIO driver detection/install prompt, and `Tessel-Portable.zip` packaging (`scripts/package.ps1`).
- **Native macOS Port (`macos/`):** Pure Swift / SwiftUI (macOS 13+) app with unprivileged Mach, `sysctl`, `IOKit`, `getifaddrs`, `AppleSMC`, `libproc`, and runtime-resolved Apple Silicon `IOReport`/`IOHID` telemetry, macOS shortcuts, `--mock-snapshot <name>` mode, headless `AppIcon.icns` generation, and `.app`/`.zip`/`.dmg` packaging (`scripts/package-macos.sh`).
- **Cross-Platform Truth Pack & Dual-Platform CI (`shared/`, `.github/workflows/ci.yml`):** Canonical `shared/design-tokens.json`, 8 golden `shared/conformance-tests/*.json` suites, and 4 `shared/mock-snapshots/*.json` fixtures enforced on both `windows-latest` and `macos-15` runners.
