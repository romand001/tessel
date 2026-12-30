## MODIFIED Requirements

### Requirement: Elevated Sensor Initialization
On Windows, `Tessel.App` MUST launch unprivileged (`asInvoker`) and read PawnIO sensors from a zero-idle `TesselSensorService` over `\\.\pipe\TesselLocalSensors`, falling back to two-phase in-process LHM (non-blocking `Dispose()`) with auto-reconnect. Native Windows telemetry MUST pre-prime fast baselines and open PDH directly without `GetCategories()`/`Exists(...)`. macOS sensors MUST initialize lazily off `@MainActor`.

#### Scenario: Application launches on Windows 11 with PawnIO available
- **WHEN** the application starts unprivileged (`asInvoker`) on Windows 11 with `TesselSensorService` running and PawnIO installed
- **THEN** zero UAC prompt is shown, `Tessel.App` streams fast native OS telemetry (with pre-primed CPU/network baselines, direct `PhysicalDisk` access without a 212-category Perflib scan, and skipped redundant `GPU Engine` PDH polling when hardware sensors supply GPU load) and retrieves pre-warmed PawnIO thermal, wattage, GPU, VRAM, and fan readings from `\\.\pipe\TesselLocalSensors` on the first telemetry tick (`< 15 ms` pipe read)

#### Scenario: Windows application launches without TesselSensorService installed or running
- **WHEN** `Tessel.exe` launches unprivileged (such as from Portable ZIP, `/CURRENTUSER` install, or development runs) while `TesselSensorService` is absent or stopped
- **THEN** the window opens immediately without UAC, displays all native Windows OS metrics (CPU load/cores/clocks, memory, storage I/O, network, NPU, native battery), degrades unavailable PawnIO-only sensors cleanly to `"—"` (or uses two-phase in-process `LibreHardwareMonitorProvider` opening `CPU + GPU` first then `Motherboard + Storage + Battery + Controller` if launched as Administrator), and automatically connects to `\\.\pipe\TesselLocalSensors` without requiring a restart once the service starts

#### Scenario: Application launches unprivileged on macOS
- **WHEN** the application starts as a standard user on macOS
- **THEN** the telemetry provider initializes native Mach, `sysctl`, `IOKit`, and runtime-resolved Apple Silicon sensor channels asynchronously off `@MainActor` without requesting root elevation and publishes available telemetry on the first sample tick

#### Scenario: Individual sensor is unsupported on the host machine
- **WHEN** a specific hardware sensor (such as a fan tachometer on a fanless MacBook Air or desktop, battery sensor on a desktop, or per-core temperature diode) is absent or returns null
- **THEN** the telemetry snapshot records the reading as unavailable (`null`) and the system continues polling all remaining sensors without crashing

## ADDED Requirements

### Requirement: Local Windows Sensor Service Security and Zero-Idle Contract (`TesselSensorService`)
`TesselSensorService` (`src/Tessel.SensorService`, `LocalSystem`) MUST expose `\\.\pipe\TesselLocalSensors` locally with `PIPE_REJECT_REMOTE_CLIENTS` and an ACL limited to `LocalSystem`, `Administrators`, and Local `AuthenticatedUsers`, accept strictly read-only versioned commands (`ping`, `sample`) rejecting unknown/oversized frames, and run zero periodic polling when idle.

#### Scenario: Local client samples sensors while remote or mutating requests are rejected
- **WHEN** `TesselSensorService` is listening on `\\.\pipe\TesselLocalSensors` with zero active GUI clients, and later receives a `sample` request followed by an unknown, oversized (`> 4 KiB`), or mutating command (e.g., `kill` or `exec`)
- **THEN** the service runs zero periodic polling loops while idle, serves a valid `LibreHardwareSnapshot` on `sample` via its pre-warmed PawnIO handle, rejects unknown/mutating commands with `UnsupportedCommand` and oversized/malformed frames with `InvalidFrame`, and is configured with `PIPE_REJECT_REMOTE_CLIENTS` so remote SMB/LAN clients cannot connect
