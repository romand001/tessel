# cross-platform-conformance Specification

## Purpose

Maintains shared machine-readable design tokens, golden conformance test vectors, deterministic mock telemetry snapshots, and dual-platform CI parity enforcement so the native Windows (C#/WPF) and native macOS (Swift/SwiftUI) Tessel applications stay visually and mathematically identical over time.

## Requirements

### Requirement: Shared Machine-Readable Design Tokens (`shared/design-tokens.json`)
The repository MUST maintain `shared/design-tokens.json` as the canonical specification for Obsidian Telemetry default palette colors, 4 theme presets, 5 accent presets, severity colors, Silicon Die heatmap stops, thresholds, Windows/macOS/Linux typography stacks, density-tier layout tokens, and interactive control geometry tokens (`controls.toggleSwitch`, `controls.toggleChip`, `controls.settingsRow`), validated across Windows, macOS, and Linux test suites.

#### Scenario: Windows and macOS suites validate design-token parity
- **WHEN** the Windows (`Tessel.App.Tests` / `Tessel.Core.Tests`) and macOS (`TesselCoreTests`) test suites execute
- **THEN** both suites parse `shared/design-tokens.json` and verify that Obsidian default palette hex colors, all 4 theme presets, all 5 accent presets, thermal/load thresholds, Silicon Die heatmap stops, tile density thresholds, and interactive control geometry tokens (`toggleSwitch`, `toggleChip`, `settingsRow`) match their platform implementation without drift

#### Scenario: Linux suite validates design-token and typography parity
- **WHEN** the Linux (`Tessel.Linux.Tests` / `Tessel.Core.Tests`) test suite executes
- **THEN** it parses `shared/design-tokens.json` and verifies that all 4 theme presets, 5 accent presets, severity colors, Silicon Die stops, density thresholds, interactive control geometry tokens, and `linuxUiFont`/`linuxMonoFont` tokens match the Linux Avalonia theme without drift

### Requirement: Shared Golden Conformance Test Vectors (`shared/conformance-tests/`)
The repository MUST maintain machine-readable JSON conformance fixtures under `shared/conformance-tests/` covering all shared core domain algorithms, wire framing, split-pane operations, Command Palette search, shortcut/settings rules, notification/updater evaluation (including Windows, macOS, and Linux desktop asset rules), and layered network discovery across C#, Swift, and Rust.

#### Scenario: C# and Swift core engines execute identical golden test vectors
- **WHEN** `dotnet test` (Windows/Linux) and `swift test` (macOS) execute their conformance suites against `shared/conformance-tests/*.json` (including `command-palette.json`, `shortcuts-and-settings.json`, `notifications-and-updates.json` with `linux-x64` and `linux-arm64` AppImage cases, and `network-discovery.json`)
- **THEN** every fixture produces identical dispositions, tile placements, density tiers, RGB heatmap colors, formatted strings, process sort orders, history arrays, clamped window bounds, canonical CBOR frames, reassembled snapshots, split-pane layouts, Command Palette search rankings, shortcut parsing/conflict results, notification cooldown outcomes, SemVer/`SHA256SUMS.txt` update verification results, and layered network discovery parsing/classification/subnet-enumeration/merge outputs within deterministic tolerances

#### Scenario: Rust Linux agent executes identical remote-protocol wire conformance vectors
- **WHEN** `cargo test` in `agent/linux` executes `shared/conformance-tests/remote-protocol.json`
- **THEN** the Rust codec produces exact byte-identical canonical CBOR frames and decoded protocol structs matching C# and Swift

### Requirement: Shared Deterministic Mock Telemetry Snapshots (`shared/mock-snapshots/`)
The repository MUST provide deterministic mock telemetry and process snapshot JSON files under `shared/mock-snapshots/` covering nominal load, peak load with active NPU, missing sensors, and Apple Silicon unified-memory hardware, and Windows (`Tessel.exe`), macOS (`Tessel`), and Linux (`Tessel`) MUST support `--mock-snapshot <name-or-path>` without live sensors.

#### Scenario: Both platforms load shared mock snapshots cleanly
- **WHEN** tests or visual verification modes on Windows, macOS, or Linux load fixtures from `shared/mock-snapshots/`
- **THEN** each snapshot deserializes cleanly into the platform's telemetry model and renders deterministic readouts, `6`-tile vs `7`-tile packing, and `"—"` fallbacks without accessing live OS drivers

#### Scenario: Windows or macOS launches with `--mock-snapshot <name-or-path>`
- **WHEN** the application is invoked with `--mock-snapshot peak-npu-load` (by fixture name, `<name>.json`, or explicit file path) on Windows, macOS, or Linux
- **THEN** `MockSnapshotLoader` resolves and parses the fixture into `SystemTelemetrySnapshot` and `ProcessMetricsSnapshot` collections and launches the dashboard using static mock providers without initializing live OS or kernel-driver telemetry providers; if the fixture cannot be resolved or parsed, startup falls back safely to standard live providers without crashing

### Requirement: Dual-Platform Continuous Integration Parity Gate (`.github/workflows/ci.yml`)
The repository MUST define `.github/workflows/ci.yml` running `scripts/verify.ps1` on `windows-latest`, `scripts/verify-macos.sh` plus `scripts/package-macos.sh` on `macos-15`, `scripts/verify-linux.sh` plus `scripts/package-linux.sh` on `ubuntu-latest`, and `scripts/verify-linux-agent.sh` on `ubuntu-latest` on pushes and pull requests so cross-platform regressions fail CI automatically.

#### Scenario: Push or pull request triggers Windows and Apple Silicon macOS CI checks
- **WHEN** commits are pushed to a branch or opened as a pull request
- **THEN** GitHub Actions executes both the Windows verification job (`scripts/verify.ps1`) and the Apple Silicon macOS verification job (`scripts/verify-macos.sh` and `scripts/package-macos.sh`) and requires both jobs to pass

#### Scenario: Push or pull request triggers Linux headless agent CI verification
- **WHEN** commits are pushed to a branch or opened as a pull request
- **THEN** GitHub Actions executes `linux-agent-verify` (`bash scripts/verify-linux-agent.sh`) on `ubuntu-latest` and requires it to pass alongside the Windows and macOS jobs

#### Scenario: Push or pull request triggers Linux desktop CI verification and packaging
- **WHEN** commits are pushed to a branch or opened as a pull request
- **THEN** GitHub Actions executes `linux-desktop-verify` (`bash scripts/verify-linux.sh` and `bash scripts/package-linux.sh`) on `ubuntu-latest` and requires it to pass alongside the Windows, macOS, and Linux agent jobs
