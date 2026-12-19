## MODIFIED Requirements

### Requirement: Pure Headless Core Domain Test Suite
All pure domain logic in `src/Tessel.Core` (C#) and `macos/Sources/TesselCore` (Swift) MUST be covered by deterministic headless unit tests (`tests/Tessel.Core.Tests` and `macos/Tests/TesselCoreTests`) plus shared JSON conformance vectors (`shared/conformance-tests/*.json` and `shared/design-tokens.json`) with zero UI or hardware driver dependencies.

#### Scenario: Core unit tests execute in a non-elevated CLI shell
- **WHEN** `dotnet test tests/Tessel.Core.Tests` runs on Windows and `swift test` runs on macOS without Administrator/root elevation or a display session
- **THEN** both domain suites execute deterministically and pass without skipping or hardware dependencies, verifying `100%` viewport coverage, zero overlap, zero orphan holes, strictly monotonic heatmap luminance with `>= 4.5:1` contrast, `Full`/`Compact`/`Micro` density thresholds, and 100% of `shared/conformance-tests/*.json` and `shared/design-tokens.json`

### Requirement: Defensive Non-Elevated Telemetry Provider Smoke Verification
Windows and macOS hardware and process telemetry providers MUST support defensive unprivileged smoke execution inside `tests/Tessel.App.Tests` and `macos/Tests/TesselAppTests`, degrading restricted or missing sensors to `null`/`nil` without throwing unhandled exceptions.

#### Scenario: Providers are sampled under a non-elevated session
- **WHEN** `tests/Tessel.App.Tests` invokes Windows providers under `Elevated=False` or `macos/Tests/TesselAppTests` invokes macOS providers unprivileged (including on virtualized Apple Silicon CI runners)
- **THEN** each provider completes and returns `null`/`nil` or partial metrics cleanly without crashing the test host
