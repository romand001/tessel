# testing-architecture Delta Specification

## MODIFIED Requirements

### Requirement: Defensive Non-Elevated Telemetry Provider Smoke Verification
Windows, macOS, and Linux hardware and process telemetry providers MUST support defensive unprivileged smoke execution inside `tests/Tessel.App.Tests`, `macos/Tests/TesselAppTests`, and `tests/Tessel.Linux.Tests`, degrading restricted or missing sensors to `null`/`nil` without throwing unhandled exceptions.

#### Scenario: Providers are sampled under a non-elevated session
- **WHEN** `tests/Tessel.App.Tests` invokes Windows providers under `Elevated=False`, `macos/Tests/TesselAppTests` invokes macOS providers unprivileged, or `tests/Tessel.Linux.Tests` invokes `LinuxTelemetryProvider` and `LinuxProcessTelemetryProvider` unprivileged (both against synthetic `/proc`/`/sys` fixtures and live host `/proc` on Linux)
- **THEN** each provider completes and returns `null`/`nil` or partial metrics cleanly without crashing the test host

## ADDED Requirements

### Requirement: Headless Linux Avalonia UI, Telemetry, and Verification Suite (`tests/Tessel.Linux.Tests`)
The solution MUST include an automated Linux test suite (`tests/Tessel.Linux.Tests`) powered by `Avalonia.Headless.XUnit` running without root privileges or a display server to verify Linux Avalonia UI layout, themes, modals, multi-pane workspace workflows, branding, synthetic and live `/proc`/`/sys` telemetry, and Linux XDG/credential/updater platform services, executed deterministically by `scripts/verify-linux.sh`.

#### Scenario: Linux desktop UI, telemetry, and service tests run headlessly in CI
- **WHEN** `bash scripts/verify-linux.sh` runs on Ubuntu/Linux (or `dotnet test tests/Tessel.Linux.Tests` runs on Windows/Linux) without an active X11/Wayland compositor
- **THEN** `Avalonia.Headless.XUnit` verifies zero-scroll `BentoPackingPanel` and `MainWindow` across `LeftAnchored`, `TopAnchored`, `HorizontalRibbon`, and `MiniStrip` (`240×320`) with `6`/`7`-tile and custom tile subsets, custom Skia controls, pressable `TESSEL` titlebar menu, live 4-theme / 5-accent switching, `Ctrl+Shift+P` Command Palette, 6-tab `SettingsModal`, `Ctrl+N` Device Selector, `Ctrl+P` Process Picker/Detail, synthetic & live Linux `/proc`/`/sys` telemetry, and Linux platform services with zero errors and zero warnings
