## Purpose

Collects real-time Windows hardware telemetry and sensor metrics (CPU aggregate and per-core/thread metrics, GPU, memory, temperatures, power & cooling, storage, network, and dynamic NPU telemetry) with low overhead and safe degradation when individual sensors are unavailable.

## ADDED Requirements

### Requirement: Elevated Sensor Initialization
The application MUST request Administrator privileges at startup so hardware temperature, wattage, and fan sensors can be queried immediately through the PawnIO-backed hardware monitor without relying on blocked legacy drivers.

#### Scenario: Application launches on Windows 11 with PawnIO available
- **WHEN** the application starts under an elevated Windows session with PawnIO installed
- **THEN** the telemetry provider initializes CPU, GPU, motherboard/cooling, memory, storage, and network sensors and publishes live thermal and power readings on the first sample tick

#### Scenario: Individual sensor is unsupported on the host machine
- **WHEN** a specific hardware sensor (such as a fan tachometer, battery sensor on a desktop, or per-core temperature diode) is absent or returns null
- **THEN** the telemetry snapshot records the reading as unavailable (`null`) and the system continues polling all remaining sensors without crashing

### Requirement: CPU and Individual Core Telemetry
The telemetry engine MUST sample aggregate CPU utilization, clock frequency, package temperature, package power draw, and per-logical-processor load while supporting aggregation into both Physical Core and Logical Thread views.

#### Scenario: Multi-core SMT processor is sampled
- **WHEN** the host CPU exposes both physical cores and logical threads (such as 12 cores / 24 threads)
- **THEN** each sample provides total CPU percentage, effective/average clock frequency, package temperature when exposed, and individual entries for both logical threads and aggregated physical cores

### Requirement: GPU, Memory, Storage, Network, and Cooling Telemetry
The telemetry engine MUST capture live metrics for GPU (utilization, VRAM/shared memory, clock, temperature, power), Memory (in-use, available, committed, cached, total), Storage (read/write throughput, active percentage, SSD temperatures), Network (upload/download throughput and active interface), and Power & Cooling (CPU/GPU wattage, fan RPMs, and battery charge/discharge state when present).

#### Scenario: Standard sampling tick executes
- **WHEN** a sampling interval elapses
- **THEN** a unified immutable snapshot is produced containing current values for CPU, GPU, memory, temperatures, power & cooling, storage, and network along with a UTC timestamp

### Requirement: Dynamic NPU Telemetry
The telemetry engine MUST detect and sample NPU / AI accelerator utilization when exposed by Windows performance counters, and mark NPU telemetry as unavailable otherwise.

#### Scenario: Host exposes NPU performance counters
- **WHEN** Windows exposes active NPU engine utilization counters on the host
- **THEN** the telemetry snapshot marks NPU as available and includes current NPU utilization percentage

#### Scenario: Host has no NPU telemetry counters
- **WHEN** Windows does not expose NPU performance counters on the host
- **THEN** the telemetry snapshot marks NPU as unavailable without logging errors or stalling polling

### Requirement: Configurable Sampling Cadence and Rolling History
The telemetry engine MUST poll at a configurable interval supporting `0.5s`, `1s` (default), and `2s` and maintain an in-memory `60s` rolling history window for time-series sparklines.

#### Scenario: Sampling interval changes at runtime
- **WHEN** the user switches the sampling interval from `1s` to `0.5s` or `2s`
- **THEN** the polling loop updates its cadence immediately and adjusts the rolling buffer capacity so the displayed sparkline window continues to represent `60s` of recent history
