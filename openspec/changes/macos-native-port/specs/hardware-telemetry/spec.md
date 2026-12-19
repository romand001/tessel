## MODIFIED Requirements

### Requirement: Elevated Sensor Initialization
On Windows, the application MUST request Administrator privileges at startup so hardware temperature, wattage, and fan sensors can be queried immediately through the PawnIO-backed hardware monitor without relying on blocked legacy drivers. On macOS, the application MUST initialize unprivileged hardware sensors at startup without requiring root privileges or kernel extensions. On every platform, unsupported sensors MUST degrade safely to `null`/`nil` (`"—"`).

#### Scenario: Application launches on Windows 11 with PawnIO available
- **WHEN** the application starts under an elevated Windows session with PawnIO installed
- **THEN** the telemetry provider initializes CPU, GPU, motherboard/cooling, memory, storage, and network sensors and publishes live thermal and power readings on the first sample tick

#### Scenario: Application launches unprivileged on macOS
- **WHEN** the application starts as a standard user on macOS
- **THEN** the telemetry provider initializes native Mach, `sysctl`, `IOKit`, and runtime-resolved Apple Silicon sensor channels without requesting root elevation and publishes available telemetry on the first sample tick

#### Scenario: Individual sensor is unsupported on the host machine
- **WHEN** a specific hardware sensor (such as a fan tachometer on a fanless MacBook Air or desktop, battery sensor on a desktop, or per-core temperature diode) is absent or returns null
- **THEN** the telemetry snapshot records the reading as unavailable (`null`) and the system continues polling all remaining sensors without crashing

### Requirement: Dynamic NPU Telemetry
The telemetry engine MUST detect and sample NPU / AI accelerator telemetry when exposed by the host operating system (Windows NPU performance counters or Apple Silicon ANE telemetry), and mark NPU telemetry as unavailable otherwise.

#### Scenario: Host exposes NPU performance counters
- **WHEN** Windows exposes active NPU engine utilization counters or Apple Silicon exposes active ANE telemetry on the host
- **THEN** the telemetry snapshot marks NPU as available and includes current NPU utilization percentage (or safely degrades unavailable percentage fields while preserving availability metadata)

#### Scenario: Host has no NPU telemetry counters
- **WHEN** the host OS does not expose NPU / ANE telemetry counters (or runs in a VM without NPU passthrough)
- **THEN** the telemetry snapshot marks NPU as unavailable without logging errors or stalling polling
