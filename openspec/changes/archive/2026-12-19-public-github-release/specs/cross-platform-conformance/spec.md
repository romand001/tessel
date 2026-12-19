## MODIFIED Requirements

### Requirement: Shared Deterministic Mock Telemetry Snapshots (`shared/mock-snapshots/`)
The repository MUST provide deterministic mock telemetry and process snapshot JSON files under `shared/mock-snapshots/` covering nominal load, peak load with active NPU, missing sensors, and Apple Silicon unified-memory hardware, and both Windows (`Tessel.exe`) and macOS (`Tessel`) MUST provide a `MockSnapshotLoader` and `--mock-snapshot <name-or-path>` CLI launch mode so both platforms render identical visual states without live sensors.

#### Scenario: Both platforms load shared mock snapshots cleanly
- **WHEN** tests or visual verification modes on Windows or macOS load fixtures from `shared/mock-snapshots/`
- **THEN** each snapshot deserializes cleanly into the platform's telemetry model and renders deterministic readouts, `6`-tile vs `7`-tile packing, and `"—"` fallbacks without accessing live OS drivers

#### Scenario: Windows or macOS launches with `--mock-snapshot <name-or-path>`
- **WHEN** the application is invoked with `--mock-snapshot peak-npu-load` (by fixture name, `<name>.json`, or explicit file path) on Windows or macOS
- **THEN** `MockSnapshotLoader` resolves and parses the fixture into `SystemTelemetrySnapshot` and `ProcessMetricsSnapshot` collections and launches the dashboard using static mock providers without initializing live OS or kernel-driver telemetry providers; if the fixture cannot be resolved or parsed, startup falls back safely to standard live providers without crashing
