# Spec Delta

## Purpose

Defines the three-tier automated and independent verification architecture, dependency-injection boundaries, and deterministic non-elevated test execution guarantees for TaskMan.

## ADDED Requirements

### Requirement: Pure Headless Core Domain Test Suite
All pure domain logic in `src/TaskMan.Core` (ring buffers, history coordination, layout breakpoints, Silicon Die heatmap luminance/contrast/grid math, aspect-ratio-aware grid packing, density tiers, thermal classification/bars, formatting, core aggregation, process query engine, and window bounds clamping) MUST be covered by deterministic headless unit tests in `tests/TaskMan.Core.Tests` with zero WPF or Win32 dependencies.

#### Scenario: Core unit tests execute in a non-elevated CLI shell
- **WHEN** `dotnet test tests/TaskMan.Core.Tests` runs without Administrator elevation or a display session
- **THEN** all domain unit tests execute deterministically and pass without skipping or hardware dependencies, verifying `100%` viewport coverage, zero overlap, zero orphan holes across all viewport regimes (`6` and `7` tiles), strictly monotonic heatmap luminance with `>= 4.5:1` contrast, and `Full`/`Compact`/`Micro` density tier thresholds

### Requirement: Non-Elevated STA WPF and ViewModel Test Suite
The solution MUST include an automated WPF test suite (`tests/TaskMan.App.Tests`) executing on STA threads without Administrator elevation, blocking modal loops, or interactive UI dialogs to verify themes, zero-scroll synchronous `Measure`/`Arrange` layout across all viewport regimes, Silicon Die Physical/Logical matrix toggling, unified Thermals & Power rendering, inside-tile density tier adaptation, ViewModel state transitions, keyboard navigation, and local settings persistence.

#### Scenario: Zero-scroll layout, Silicon Die, and modal workflows are tested without elevation
- **WHEN** `tests/TaskMan.App.Tests` instantiates `MainWindow`, `BentoGridView`, `MiniStripView`, `CoreMatrixControl`, and modals using injected test doubles across wide (`LeftAnchored`), square/tall (`TopAnchored`), short-wide (`HorizontalRibbon`), and narrow (`MiniStrip`) viewports with both `6`-tile and `7`-tile NPU configurations
- **THEN** all views measure and arrange with zero vertical or horizontal scrollbars, zero tile overlap, zero viewport overflow, responsive `Physical`/`Logical` and `Full`/`Compact`/`Micro` transitions, `Ctrl+T`/`0.5s`/`1s`/`2s` switching, and deterministic `Ctrl+P`/`Alt+Left`/`Alt+Right`/`Enter`/`Esc`/`Ctrl+W` modal flows

### Requirement: Dependency Injection Seams for Testability
Dashboard and modal presentation components MUST accept injected telemetry, process-telemetry, and settings-store abstractions (`ITelemetryProvider`, `IProcessTelemetryProvider`, `ISettingsStore`) and support suppressing automatic background polling during automated tests.

#### Scenario: Test doubles simulate unavailable sensors and dynamic NPU visibility
- **WHEN** an automated test injects a stub telemetry provider emitting `null` sensors or toggling NPU availability
- **THEN** the UI and ViewModels render `"—"` fallbacks and update `6`-tile vs `7`-tile NPU packing deterministically without touching live kernel drivers

### Requirement: Defensive Non-Elevated Telemetry Provider Smoke Verification
Windows hardware and process telemetry providers MUST support defensive non-elevated smoke execution inside `tests/TaskMan.App.Tests`, degrading restricted or missing sensors to `null` without throwing unhandled exceptions.

#### Scenario: Providers are sampled under a non-elevated session
- **WHEN** `tests/TaskMan.App.Tests` invokes hardware and process telemetry providers under `Elevated=False`
- **THEN** each provider completes or returns `null`/partial metrics cleanly without crashing the test host

### Requirement: Documented Test Decisions and Live Verification Rubric
Every OpenSpec change MUST document its testing tiers, isolation seams, and verification constraints in `design.md` (`## Test Strategy & Design Decisions`) and provide an executable live verification rubric in `docs/spec-reviews/<change-id>.md`.

#### Scenario: Independent verifier audits automated and live verification evidence
- **WHEN** the Independent Verification Engineer runs `scripts/verify.ps1` and evaluates the rubric for `TaskMan.App.exe`
- **THEN** every hardware telemetry panel, Silicon Die heatmap, zero-scroll dynamic packing regime, unified Thermals & Power tile, persistence behavior, and keyboard process workflow is audited against explicit pass/fail criteria with honest environment status recorded
