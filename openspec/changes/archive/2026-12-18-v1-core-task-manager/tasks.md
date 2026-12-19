# Tasks

## M0. Spec Process, OpenSpec Alignment & Spec Review Gate

- [x] M0.1 Establish simulated-company spec process (`docs/SPEC_PROCESS.md`), initialize `docs/spec-reviews/v1-core-task-manager.md`, and integrate process gates into `AGENTS.md`, `openspec/config.yaml`, and `scripts/verify.ps1`.
- [x] M0.2 Align `openspec/changes/v1-core-task-manager/` (`proposal.md`, `design.md` with `## Test Strategy & Design Decisions`, `specs/spec-governance/spec.md`, `specs/testing-architecture/spec.md`, reconciled `specs/responsive-dashboard/spec.md`, and `tasks.md`) and verify `openspec validate --all --strict` passes.
- [x] M0.3 **Independent Spec Review Gate**: Independent Spec Reviewer audits `v1-core-task-manager` artifacts and records `Spec Review Status: APPROVED` in `docs/spec-reviews/v1-core-task-manager.md` before M1–M4 implementation begins.

## M1. Solution Wiring, `TaskMan.Core` & `TaskMan.Core.Tests`

- [x] M1.1 Register `src/TaskMan.Core/TaskMan.Core.csproj` and `tests/TaskMan.Core.Tests/TaskMan.Core.Tests.csproj` in `TaskMan.sln`, and delete scaffold placeholders `src/TaskMan.Core/Class1.cs` and `tests/TaskMan.Core.Tests/UnitTest1.cs`.
- [x] M1.2 Add `src/TaskMan.Core/Interfaces.cs` (`ITelemetryProvider`, `IProcessTelemetryProvider`, `ISettingsStore`) and thread-safe `src/TaskMan.Core/TelemetryHistoryStore.cs` (60s rolling `RingBuffer<double?>` coordinator with immutable snapshot copies and atomic cadence resize).
- [x] M1.3 Implement comprehensive headless unit tests in `tests/TaskMan.Core.Tests/` (`RingBufferTests`, `LayoutAndClassifierTests`, `TelemetryFormatterTests`, `CoreAggregatorTests`, `ProcessQueryEngineTests`, `AppSettingsAndBoundsTests`, `TelemetryHistoryStoreTests`) and verify `scripts/verify.ps1` exits `0`.

## M2. `TaskMan.App` Project & Telemetry Services

- [x] M2.1 Create `src/TaskMan.App/TaskMan.App.csproj` (`net10.0-windows10.0.19041.0`, `UseWPF=true`, `LibreHardwareMonitorLib`, `System.Management`, `System.Diagnostics.PerformanceCounter`) and `src/TaskMan.App/app.manifest` (`requireAdministrator`).
- [x] M2.2 Implement `LibreHardwareMonitorProvider` (PawnIO backend, CPU/GPU/SSD temps, power W, fan RPMs, non-negative battery `PowerWatts` magnitude + charging status, defensive `null` degradation) and `NativeWindowsTelemetryProvider` (`NtQuerySystemInformation` per-thread CPU load, `GlobalMemoryStatusEx` + `GetPerformanceInfo`, `PhysicalDisk` + `Win32_DiskDrive` SSD temp pairing, per-adapter `Id` Network tracking with hysteresis, dynamic `NPU` / `DXCore` MCDM discovery) plus `CompositeTelemetryProvider`.
- [x] M2.3 Implement `ProcessTelemetryProvider` (on-demand modal polling, `NtQuerySystemInformation(SystemProcessInformation)`, `GetProcessIoCounters`, `NtQueryInformationProcess` `ParentPid`, batch `GPU Engine` counters, fast initial baseline prime, `(Pid, CreateTimeUtc)` PID-reuse guard & `EXITED` freeze) and `SettingsStore` (`%LocalAppData%\TaskMan\settings.json`); verify `dotnet build src/TaskMan.App/TaskMan.App.csproj -p:OutputType=Library --nologo -warnaserror` passes.

## M3. Obsidian UI, Controls, ViewModels & Modals

- [x] M3.1 Build `Themes/ObsidianTheme.xaml` (matte charcoal canvas, elevated cards, 1px hairline borders, tabular monospace styles, thermal/load accent brushes) and `MainWindow` with `WindowChrome` (`MinWidth=240`, `MinHeight=320`, slim `32px` custom titlebar that collapses optional wordmark/badge below `380px` width without clipping).
- [x] M3.2 Build lightweight `SparklineControl` (`DrawingContext`/`StreamGeometry` with frozen brushes and clean `null`-gap breaks) and `CoreMatrixControl` (Compact Core Matrix tiles with load bar, micro-sparkline, hover clock/temp tooltip, Physical/Logical toggle, and Mini Strip bar spectrum).
- [x] M3.3 Implement `DashboardViewModel`, `MiniStripView`, `ProcessPickerModal` (`Ctrl+P` from anywhere, auto-focused search, default Name sort, `Alt+Left`/`Alt+Right` sort cycling, `SelectedPid` retention, `Up`/`Down`/`Enter`), and strictly read-only `ProcessDetailModal` (`EXITED` freeze, `Esc`/`Ctrl+W` close, `Ctrl+P` jump back to Picker), plus `RestoreBounds` non-minimized persistence.
- [x] M3.4 Register `src/TaskMan.App/TaskMan.App.csproj` in `TaskMan.sln` and verify `scripts/verify.ps1` exits `0`.

## M4. `TaskMan.App.Tests` (WPF STA & Integration Tests)

- [x] M4.1 Create `tests/TaskMan.App.Tests/TaskMan.App.Tests.csproj` (`net10.0-windows10.0.19041.0`, `UseWPF=true`, xUnit + STA runner) and register it in `TaskMan.sln`.
- [x] M4.2 Implement `DashboardViewModelTests`, `ProcessModalWorkflowTests`, `WpfThemeAndLayoutTests` (resizing `1200 -> 800 -> 500 -> 340 -> 240`), and `SettingsAndProviderSmokeTests` (JSON round-trip, `RestoreBounds`, corrupt recovery, non-elevated defensive provider smoke checks), ensuring zero blocking dialogs and `scripts/verify.ps1` exiting `0`.

## M5. Independent Verification Gate & OpenSpec Archive

- [x] M5.1 **Independent Verification Gate**: Independent QA / Verification Engineer (separate from implementers) runs `scripts/verify.ps1` and executes the Elevated Live App Verification Rubric on Windows 11, recording observed evidence and `Verification Status: PASSED` in `docs/spec-reviews/v1-core-task-manager.md` (satisfied via M9 under Stage 4 UAC/UIPI protocol).
- [x] M5.2 Reconcile all task checkboxes, archive `v1-core-task-manager` via `openspec-archive-change` (syncing delta specs into `openspec/specs/`), mark `Archive Status: ARCHIVED` in `docs/spec-reviews/v1-core-task-manager.md`, and run final `powershell -ExecutionPolicy Bypass -File scripts/verify.ps1` (`exit 0`).

## M6. Amendment OpenSpec Alignment & Independent Spec Review Gate (R1–R5)

- [x] M6a **OpenSpec & Review Init**: Amend `openspec/changes/v1-core-task-manager/` (`proposal.md`, `design.md` including updated `## Test Strategy & Design Decisions`, `specs/responsive-dashboard/spec.md`, `specs/testing-architecture/spec.md`, `specs/spec-governance/spec.md`, `tasks.md`), align `docs/SPEC_PROCESS.md` Stage 4 if needed, reset `docs/spec-reviews/v1-core-task-manager.md` statuses to `PENDING` for re-review, and confirm `npx.cmd -y @fission-ai/openspec validate --change v1-core-task-manager --strict` exits `0`.
- [x] M6b **Independent Spec Review Gate**: Independent Spec Reviewer audits amended `v1-core-task-manager` artifacts and records `Spec Review Status: APPROVED` in `docs/spec-reviews/v1-core-task-manager.md` before M7/M8 implementation begins.

## M7. `TaskMan.Core` Pure Domain Engine & Unit Tests (R1–R4)

- [x] M7a Implement pure domain logic in `src/TaskMan.Core/`: `SiliconDieHeatmap.cs` (`SiliconDieHeatmapMapper` with linear-RGB luminance curve, WCAG `>= 4.5:1` text contrast, `GlowOpacity`, and `ComputeGrid`), `BentoGridPackingSolver.cs` (`LeftAnchored`, `TopAnchored`, `HorizontalRibbon`, `MiniStrip`, aspect-ratio gating, compact NPU box), `TileDensityResolver.cs` (`Full`, `Compact`, `Micro`), and `ThermalThresholdClassifier.ComputeThermalBarRatio` in `LayoutModeResolver.cs`.
- [x] M7b Implement exhaustive headless unit tests in `tests/TaskMan.Core.Tests/` (`SiliconDieHeatmapTests`, `BentoGridPackingSolverTests`, `TileDensityResolverTests`, `LayoutAndClassifierTests`) covering 6-tile/7-tile viewport fill invariants, zero overlap, zero orphan holes, luminance monotonicity, WCAG contrast, and density thresholds; verify `dotnet test tests/TaskMan.Core.Tests` passes 100%.

## M8. `TaskMan.App` WPF Redesign & STA Integration Tests (R1–R4)

- [x] M8a Implement WPF redesign in `src/TaskMan.App/`: `BentoPackingPanel` (synchronous `MeasureOverride`/`ArrangeOverride` + inheriting `DensityTier`/`Disposition`), `CoreMatrixControl` (Silicon Die heatmap grid with `INotifyCollectionChanged` recompute & `Viewbox` cell labels) & heatmap-colored `CoreSpectrumControl`, zero-scroll `BentoGridView` & `MiniStripView`, unified `"Thermals & Power"` tile with fluid `Height="*"` thermal intensity bars, inside-tile `Full`/`Compact`/`Micro` adaptive triggers & hover tooltip fallbacks in `DashboardViewModel`/`DashboardConverters`/`ObsidianTheme.xaml`, and `MainWindow` viewport size tracking.
- [x] M8b Implement non-elevated STA WPF tests in `tests/TaskMan.App.Tests/` (`AdaptiveLayoutAndHeatmapTests`, `WpfThemeAndLayoutTests`, `DashboardViewModelTests`) verifying zero scrollbars, zero tile overlap, zero clipping across all 5 viewport regimes (`LeftAnchored`, `TopAnchored` square/tall, `HorizontalRibbon`, `MiniStrip`), `6`-tile vs `7`-tile NPU toggle, `Physical`/`Logical` Silicon Die toggle, unified `Thermals & Power`, and `Full`/`Compact`/`Micro` density tiers; verify `dotnet test tests/TaskMan.App.Tests` passes 100%.

## M9. Independent Verification Gate (R5)

- [x] M9 **Independent Verification Gate**: Independent QA / Verification Engineer runs `powershell -ExecutionPolicy Bypass -File scripts/verify.ps1` (`0` warnings, all Core & App STA tests passing, `openspec validate --all --strict` passing), records observed evidence and honest non-elevated `Elevated=False` / `Win32Exception 740` / UIPI status alongside `Verification Status: PASSED` in `docs/spec-reviews/v1-core-task-manager.md`, and reconciles all implementation/verification checkboxes in `tasks.md`.

## M10. OpenSpec Archive & Final Verification (R5)

- [x] M10 Archive `v1-core-task-manager` cleanly via `openspec-archive-change` (syncing delta specs into `openspec/specs/` and moving change to `openspec/changes/archive/YYYY-MM-DD-v1-core-task-manager/`), update `Archive Status: ARCHIVED` and Sign-Off History in `docs/spec-reviews/v1-core-task-manager.md`, and run final `powershell -ExecutionPolicy Bypass -File scripts/verify.ps1` confirming exit `0`.
