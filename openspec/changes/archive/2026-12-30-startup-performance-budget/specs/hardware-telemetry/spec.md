# hardware-telemetry Specification

## MODIFIED Requirements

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
