# Proposal

## Why

Windows Task Manager splits key hardware signals across separate tabs, hides real CPU/GPU/SSD temperatures and wattage, and breaks down when resized into a compact side monitor. TaskMan provides a single-page, modern, minimal, native Windows 11 telemetry dashboard with editor-style keyboard process inspection so hardware and processes stay instantly visible without visual clutter.

To eliminate stacked per-core row clutter, vertical scrolling dead zones, orphan grid holes, and cramped card clipping across arbitrary desktop and side-monitor proportions, the dashboard upgrades its CPU core visualization to a Luminous Intensity Heatmap ("Silicon Die" grid) and replaces fixed scrolling layouts with a zero-scroll, aspect-ratio-aware dynamic tile packing engine, a unified "Thermals & Power" tile, and adaptive inside-tile density tiers.

## What Changes

- Establish a repeatable simulated-company spec submission, independent review, and verification process (`docs/SPEC_PROCESS.md`, `docs/spec-reviews/`, `scripts/verify.ps1` Spec Process Gate) integrated with OpenSpec.
- Create the native Windows 11 WPF solution (`TaskMan.sln`) on .NET 10 (LTS) split into testable `TaskMan.Core` and native `TaskMan.App`, plus automated `TaskMan.Core.Tests` (headless) and `TaskMan.App.Tests` (STA WPF/integration) suites.
- Configure Administrator elevation in the application manifest so `LibreHardwareMonitorLib` (PawnIO driver) can read real CPU, GPU, SSD temperatures, wattage, and fan RPMs immediately at startup.
- Implement live telemetry polling (default `1s`, switchable `0.5s / 1s / 2s`, `60s` rolling history) for CPU + individual cores/threads, GPU, memory, temperatures, power & cooling (wattage, fans, battery), storage, network, and NPU (shown when exposed).
- Build the single-page **Obsidian Telemetry** dark-first UI powered by a pure `TaskMan.Core` aspect-ratio-aware grid packing solver (`BentoGridPackingSolver`) and synchronous WPF `BentoPackingPanel` that fill 100% of the viewport with zero vertical scrolling and zero orphan holes across wide (`LeftAnchored`), square/tall (`TopAnchored`), short-wide (`< 340px`, single-row `HorizontalRibbon`), and narrow (`< 380px`, zero-scroll vertical `MiniStrip`) proportions.
- Upgrade the CPU core matrix (`CoreMatrixControl`) into a tightly packed **Luminous Intensity Heatmap ("Silicon Die" grid)** mapped via `SiliconDieHeatmapMapper` along a continuous linear-RGB luminance curve (deep charcoal/slate -> crisp cyan -> warm amber -> hot coral glow) with guaranteed WCAG text contrast, hover clock/temperature tooltips, and Physical Core vs. Logical Thread toggling.
- Combine `Temperatures` and `Power & Cooling` into a single unified **Thermals & Power** tile featuring horizontal thermal intensity bars alongside CPU/GPU/System wattage, cooling fans, and battery telemetry, and give `NPU` a compact proportional box so every card stays purposefully filled (`6` tiles without NPU, `7` tiles with NPU).
- Implement fluid `Height="*"` visual stretching and inside-tile **Adaptive Density Tiers** (`Full` -> `Compact` -> `Micro` via `TileDensityResolver`), collapsing secondary details cleanly into hover tooltips as tiles shrink so hero metrics and charts never clip or overlap.
- Build keyboard-first code-editor-style modals: `Ctrl+P` live Process Picker (default Name sort, `Alt+Left` / `Alt+Right` sort cycling) and `Enter` live read-only Process Detail modal, with `Esc` / `Ctrl+W` close and `Ctrl+P` re-entry from anywhere.
- Persist window size, position, sampling interval, core display mode, and always-on-top (`Ctrl+T`) preferences locally.

## Out of Scope

- Process mutation actions (End Task, End Process Tree, Priority/Affinity changes, Open File Location) — deferred to a future change.
- Light theme or user-draggable manual pane splitters.
- Cross-platform (Linux/macOS) support or web/remote streaming UI.
- Historical telemetry export or disk logging beyond the in-memory `60s` rolling window.

## Capabilities

### New Capabilities

- `spec-governance`: Simulated-company specification submission, independent spec review gate, independent verification gate (including honest non-elevated UAC/UIPI shell reporting), and deterministic quality-gate enforcement via `scripts/verify.ps1`.
- `testing-architecture`: Three-tier automated and independent live verification architecture covering headless core unit tests (including packing, heatmap luminance/contrast, and density tiers), STA WPF/ViewModel/layout/smoke tests behind DI seams, and the elevated Windows 11 live verification rubric.
- `hardware-telemetry`: Elevated Windows hardware and sensor collection covering CPU, individual cores/threads, GPU, memory, temperatures, power & cooling, storage, network, and dynamic NPU telemetry with graceful fallback for unavailable sensors.
- `responsive-dashboard`: Single-page Obsidian Telemetry WPF dashboard with zero-scroll aspect-ratio-aware dynamic tile packing (`LeftAnchored`, `TopAnchored`, `HorizontalRibbon`, `MiniStrip`), Luminous Intensity Heatmap ("Silicon Die" grid), unified Thermals & Power tile, adaptive inside-tile density tiers (`Full`/`Compact`/`Micro`), rolling 60s sparklines, sampling rate toggles, always-on-top, and window state persistence.
- `process-palette`: Code-editor-style live Process Picker (`Ctrl+P`) and read-only Process Detail (`Enter`) modals with real-time metrics, filtering, sort-column cycling (`Alt+Left` / `Alt+Right`), and `Esc` / `Ctrl+W` dismissal.

### Modified Capabilities

## Impact

- Process & review governance: `docs/SPEC_PROCESS.md`, `docs/spec-reviews/v1-core-task-manager.md`, `AGENTS.md`, `openspec/config.yaml`, `scripts/verify.ps1`.
- .NET 10 solution: `TaskMan.sln`, `src/TaskMan.Core` (`SiliconDieHeatmap.cs`, `BentoGridPackingSolver.cs`, `TileDensityResolver.cs`, `LayoutModeResolver.cs`), `src/TaskMan.App` (`BentoPackingPanel`, `CoreMatrixControl`, `CoreSpectrumControl`, `BentoGridView`, `MiniStripView`, `ObsidianTheme.xaml`, `DashboardViewModel`, `DashboardConverters`, `MainWindow`), `tests/TaskMan.Core.Tests`, `tests/TaskMan.App.Tests`.
- Dependencies: `LibreHardwareMonitorLib` (PawnIO backend), `System.Management` / Windows PDH performance counters, and `xunit` for tests.
- Runtime prerequisites: Windows 11, `.NET 10 SDK` (for development), Administrator privileges, and `PawnIO` kernel driver for full thermal/power sensor access.
