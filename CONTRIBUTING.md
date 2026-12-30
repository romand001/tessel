# Contributing to Tessel

Thank you for considering a contribution to **Tessel**! Whether you are reporting missing hardware sensors on your machine, improving documentation, or submitting a pull request across Windows, macOS, or Linux, this guide explains how the repository is organized and verified.

## Repository Layout

| Path | Purpose |
| --- | --- |
| `src/Tessel.Core/` | Pure, testable C# domain logic (.NET 10, zero WPF/Win32 dependencies) |
| `src/Tessel.App.Shared/` | Shared pure-C# MVVM ViewModels and services reused by Windows and Linux hosts |
| `src/Tessel.App/` | Native Windows 10/11 WPF UI and Win32 / DXCore / `LibreHardwareMonitorLib` (PawnIO) providers |
| `src/Tessel.Linux.Telemetry/` | Native unprivileged Linux `/proc`, `/sys`, `hwmon`, RAPL, DRM, and runtime NVML telemetry providers |
| `src/Tessel.Linux.App/` | Native Linux Avalonia UI (.NET 10) desktop host supporting X11 and Wayland |
| `tests/Tessel.Core.Tests/` | Headless xUnit domain and shared conformance tests |
| `tests/Tessel.App.Tests/` | Non-elevated STA WPF, ViewModel, settings, branding, and provider smoke tests |
| `tests/Tessel.Linux.Tests/` | Headless `Avalonia.Headless.XUnit` Linux UI, synthetic & live `/proc` telemetry, and XDG service tests |
| `agent/linux/` | Lightweight Rust Linux headless `tessel-agent` daemon |
| `macos/Sources/TesselCore/` | Pure Swift domain logic matching `src/Tessel.Core/` |
| `macos/Sources/CTesselSensors/` | Native unprivileged C/Objective-C macOS sensor bindings (Mach, `sysctl`, `IOKit`, `AppleSMC`, `libproc`, runtime `IOReport`/`IOHID`) |
| `macos/Sources/TesselAppKit/` & `TesselApp/` | Native macOS 13+ SwiftUI/AppKit presentation and providers |
| `macos/Tests/` | Swift Core, shared conformance, and App smoke tests |
| `shared/` | Canonical cross-platform truth pack (`design-tokens.json`, `conformance-tests/*.json`, `mock-snapshots/*.json`) |
| `openspec/` & `docs/spec-reviews/` | Living capability specifications and spec-review/verification records |

## Prerequisites

- **Windows:**
  - [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
  - [Node.js 22+](https://nodejs.org/) (for OpenSpec validation via `npx.cmd`)
  - Optional: [Inno Setup 6](https://jrsoftware.org/isinfo.php) (for `scripts/package.ps1`, auto-installed via `winget` if missing)
- **macOS:**
  - macOS 13+ with Xcode Command Line Tools (`swift --version` 5.9+)
- **Linux:**
  - [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (Desktop Host)
  - [Node.js 22+](https://nodejs.org/) (OpenSpec validation)
  - Rust toolchain (`rustc` / `cargo`, edition 2021, for `agent/linux/`)

## Local Development & Verification

### Windows (PowerShell)
```powershell
# Run full verification gate (build -warnaserror + tests + OpenSpec validation + Spec Process Gate)
powershell -ExecutionPolicy Bypass -File scripts/verify.ps1

# Build & run live app (requests UAC elevation for PawnIO sensors)
dotnet run --project src/Tessel.App

# Run sensor-free mock mode using a shared fixture
dotnet run --project src/Tessel.App -- --mock-snapshot peak-npu-load

# Build installer & portable zip into dist/
powershell -ExecutionPolicy Bypass -File scripts/package.ps1
```

> **Windows PowerShell 5.1 tip:** Use `npx.cmd` instead of `npx` when running OpenSpec CLI commands to avoid ExecutionPolicy shim errors.

### macOS (Bash / Zsh)
```bash
# Run full macOS verification suite (Swift build + Core/Conformance/App smoke tests)
bash scripts/verify-macos.sh

# Run live unprivileged app
swift run --package-path macos Tessel

# Run sensor-free mock mode using a shared fixture
swift run --package-path macos Tessel --mock-snapshot peak-npu-load

# Build Tessel.app, Tessel-macOS.zip, and Tessel-macOS.dmg into dist-macos/
bash scripts/package-macos.sh
```

### Linux (Bash)
```bash
# Run full Linux verification suite (Desktop build -warnaserror, Core + Avalonia Headless UI + /proc tests, OpenSpec, Rust agent)
bash scripts/verify-linux.sh

# Run live unprivileged Linux desktop host
dotnet run --project src/Tessel.Linux.App

# Run sensor-free mock mode using a shared fixture
dotnet run --project src/Tessel.Linux.App -- --mock-snapshot peak-npu-load

# Package Linux .tar.gz, .deb, and .AppImage into dist-linux/
bash scripts/package-linux.sh --arch x86_64 --output-dir dist-linux
```

## Cross-Platform Parity Rules

1. **Keep pure domain logic out of UI/OS layers:** Put layout packing, formatting, classifiers, aggregation, ring buffers, and query logic in `src/Tessel.Core` (C#) and `macos/Sources/TesselCore` (Swift).
2. **Update `shared/` whenever shared behavior changes:** Both `tests/Tessel.Core.Tests` and `macos/Tests/TesselCoreTests` assert identical results against `shared/design-tokens.json`, `shared/conformance-tests/*.json`, and `shared/mock-snapshots/*.json`.
3. **Never crash on missing sensors:** Hardware telemetry providers must wrap driver/OS reads defensively so unsupported sensors degrade cleanly to `null`/`nil` (`"—"`).
4. **Zero compiler warnings:** Windows (`scripts/verify.ps1`) and Linux (`scripts/verify-linux.sh`) builds run with `-warnaserror` / `-D warnings`, and macOS builds must stay warning-free in CI.

## Specification Process (`docs/SPEC_PROCESS.md`)

Tessel uses [OpenSpec](openspec/specs/) to keep living requirements in sync with the codebase and CI (`scripts/verify.ps1` runs `openspec validate --all --strict` and checks the Spec Process Gate):

- **Small bug fixes or documentation tweaks:** Open a PR directly and confirm `scripts/verify.ps1` (and `scripts/verify-macos.sh` when applicable) passes.
- **New capabilities or behavioral changes:** Follow [docs/SPEC_PROCESS.md](docs/SPEC_PROCESS.md) by proposing an OpenSpec change under `openspec/changes/<change-id>/` with a matching review record in `docs/spec-reviews/<change-id>.md`.

## Reporting Hardware Issues

If temperatures, clocks, wattage, fans, GPU, or NPU readings show `—` on your hardware, please open a **Hardware Compatibility / Missing Sensor Report** using our issue template. Including your exact CPU/GPU/motherboard model, OS locale, and PawnIO status makes sensor routing fixes much faster to verify.
