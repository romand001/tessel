## MODIFIED Requirements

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
