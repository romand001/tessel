# testing-architecture Specification

## ADDED Requirements

### Requirement: Startup Performance Structural and Benchmark Regression Guards
Automated test suites across `tests/Tessel.Core.Tests`, `tests/Tessel.Linux.Tests`, `tests/Tessel.App.Tests`, and `macos/Tests/TesselAppTests` MUST include deterministic structural startup regression guards covering source-generated settings serialization, `StartupProfiler` instrumentation, lazy modal/tray instantiation, operational idle modal pre-warming, non-blocking provider constructors/sampling, and Composite ReadyToRun packaging flags.

#### Scenario: Structural startup regression tests execute in CI verification suites
- **WHEN** `bash scripts/verify-linux.sh`, `scripts/verify.ps1`, or `bash scripts/verify-macos.sh` runs automated tests across Core, Linux Headless, Windows STA, and macOS suites
- **THEN** automated tests confirm `AppSettingsJsonContext` round-trips full settings with string enums, `StartupProfiler` parses `--benchmark-startup` variants and formats valid JSON, `MainWindow` instantiates zero modals and zero tray icons at initial paint and pre-warms all 5 hidden modals cleanly on idle, telemetry constructors return non-blockingly without loading NVML/PawnIO/WMI/PDH/IOReport, a `1,200 ms` delayed telemetry provider cannot delay Linux headless first frame past `500 ms`, and `scripts/package-linux.sh` and `scripts/package.ps1` both specify `PublishReadyToRun=true` and `PublishReadyToRunComposite=true`
