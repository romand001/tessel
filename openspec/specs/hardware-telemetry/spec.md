# hardware-telemetry Specification

## Purpose

Collects real-time Windows hardware telemetry and sensor metrics (CPU aggregate and per-core/thread metrics, GPU, memory, temperatures, power & cooling, storage, network, and dynamic NPU telemetry) with low overhead and safe degradation when individual sensors are unavailable.

## Requirements

### Requirement: Elevated Sensor Initialization
On Windows, the application MUST request Administrator privileges at startup for PawnIO-backed hardware sensors while initializing PawnIO / LibreHardwareMonitor (actively consumed sensor groups only) and WMI/PDH discovery asynchronously off the UI thread so launch never blocks. On macOS, unprivileged hardware sensors MUST initialize lazily off `@MainActor` without root or KEXTs. Unsupported sensors MUST degrade safely to `null`/`nil` (`"—"`).

#### Scenario: Application launches on Windows 11 with PawnIO available
- **WHEN** the application starts under an elevated Windows session with PawnIO installed
- **THEN** the telemetry provider keeps constructor execution non-blocking, publishes fast native OS telemetry (CPU load, cores, memory, uptime, network, storage) immediately while opening PawnIO/LibreHardwareMonitor CPU, GPU, motherboard/cooling, storage, and battery sensors in the background (omitting unused LHM memory/network groups), and streams live thermal, wattage, and fan readings immediately once background initialization finishes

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
