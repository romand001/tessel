# hardware-telemetry Specification

## Purpose

Collects real-time Windows hardware telemetry and sensor metrics (CPU aggregate and per-core/thread metrics, GPU, memory, temperatures, power & cooling, storage, network, and dynamic NPU telemetry) with low overhead and safe degradation when individual sensors are unavailable.

## Requirements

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

### Requirement: CPU and Individual Core Telemetry
The telemetry engine MUST sample aggregate CPU utilization, clock frequency, package temperature, package power draw, and per-logical-processor load while supporting aggregation into both Physical Core and Logical Thread views, including per-core clock, temperature, and power wattage when exposed by hardware sensors.

#### Scenario: Multi-core SMT processor is sampled
- **WHEN** the host CPU exposes both physical cores and logical threads (such as 12 cores / 24 threads)
- **THEN** each sample provides total CPU percentage, effective/average clock frequency, package temperature when exposed, and individual entries for both logical threads and aggregated physical cores

#### Scenario: Multi-core SMT processor with per-core SMU wattage is sampled
- **WHEN** the host CPU exposes per-core power sensors (such as AMD `Core #1..#N (SMU)`) and no per-core thermal diodes
- **THEN** each sample computes average clock frequency preferring actual core clocks over `(Effective)` or `Average` sensors, attaches per-core power watts to each core sample, keeps per-core temperatures `null`, and does not pollute aggregate package power

#### Scenario: CPU exposes per-core thermal diodes
- **WHEN** the host CPU exposes per-core temperature sensors (such as Intel `CPU Core #1..#N`)
- **THEN** each physical core and logical thread sample includes its measured per-core temperature alongside clock and any available per-core power

### Requirement: GPU, Memory, Storage, Network, and Cooling Telemetry
The telemetry engine MUST capture live metrics for GPU (utilization, VRAM/shared memory, clock, temperature, power, and shared APU package-power status), Memory (in-use, available, committed, cached, total), Storage (read/write throughput, active percentage, SSD temperatures), Network (upload/download throughput and active interface), and Power & Cooling (CPU/GPU wattage, fan RPMs, and battery charge/discharge state when present).

#### Scenario: Standard sampling tick executes
- **WHEN** a sampling interval elapses
- **THEN** a unified immutable snapshot is produced containing current values for CPU, GPU, memory, temperatures, power & cooling, storage, and network along with a UTC timestamp

#### Scenario: Integrated APU GPU reports no independent GPU wattage
- **WHEN** the primary GPU is an integrated APU GPU (such as AMD Radeon 890M/780M or Intel integrated graphics) whose GPU power sensor is unavailable or reports `<= 0 W` while CPU package power is active (`> 0 W`)
- **THEN** the snapshot records `Gpu.PowerWatts` as `null` and sets `Gpu.IsSharedPackagePower` to `true`

#### Scenario: Discrete GPU or unprivileged session has unavailable GPU power
- **WHEN** the primary GPU is a discrete GPU without a valid power reading, or CPU package power is also unavailable
- **THEN** the snapshot records `Gpu.PowerWatts` as `null` and sets `Gpu.IsSharedPackagePower` to `false`

### Requirement: Dynamic NPU Telemetry
The telemetry engine MUST detect and sample NPU / AI accelerator telemetry when exposed by the host operating system (Windows NPU performance counters or Apple Silicon ANE telemetry), and mark NPU telemetry as unavailable otherwise.

#### Scenario: Host exposes NPU performance counters
- **WHEN** Windows exposes active NPU engine utilization counters or Apple Silicon exposes active ANE telemetry on the host
- **THEN** the telemetry snapshot marks NPU as available and includes current NPU utilization percentage (or safely degrades unavailable percentage fields while preserving availability metadata)

#### Scenario: Host has no NPU telemetry counters
- **WHEN** the host OS does not expose NPU / ANE telemetry counters (or runs in a VM without NPU passthrough)
- **THEN** the telemetry snapshot marks NPU as unavailable without logging errors or stalling polling

### Requirement: Configurable Sampling Cadence and Rolling History
The telemetry engine MUST poll at a configurable interval supporting `0.5s`, `1s` (default), and `2s` and maintain an in-memory `60s` rolling history window for time-series sparklines.

#### Scenario: Sampling interval changes at runtime
- **WHEN** the user switches the sampling interval from `1s` to `0.5s` or `2s`
- **THEN** the polling loop updates its cadence immediately and adjusts the rolling buffer capacity so the displayed sparkline window continues to represent `60s` of recent history

### Requirement: Local Windows Sensor Service Security and Zero-Idle Contract (`TesselSensorService`)
`TesselSensorService` (`src/Tessel.SensorService`, `LocalSystem`) MUST expose `\\.\pipe\TesselLocalSensors` locally with `PIPE_REJECT_REMOTE_CLIENTS` and an ACL limited to `LocalSystem`, `Administrators`, and Local `AuthenticatedUsers`, accept strictly read-only versioned commands (`ping`, `sample`) rejecting unknown/oversized frames, and run zero periodic polling when idle.

#### Scenario: Local client samples sensors while remote or mutating requests are rejected
- **WHEN** `TesselSensorService` is listening on `\\.\pipe\TesselLocalSensors` with zero active GUI clients, and later receives a `sample` request followed by an unknown, oversized (`> 4 KiB`), or mutating command (e.g., `kill` or `exec`)
- **THEN** the service runs zero periodic polling loops while idle, serves a valid `LibreHardwareSnapshot` on `sample` via its pre-warmed PawnIO handle, rejects unknown/mutating commands with `UnsupportedCommand` and oversized/malformed frames with `InvalidFrame`, and is configured with `PIPE_REJECT_REMOTE_CLIENTS` so remote SMB/LAN clients cannot connect
