# Tasks

## 1. Spec Submission & Independent Review Gate

- [x] 1.1 Validate `apu-telemetry-and-core-tooltip-polish` via `npx.cmd -y @fission-ai/openspec validate --all --strict` and initialize `docs/spec-reviews/apu-telemetry-and-core-tooltip-polish.md`; verify exit code `0`.
- [x] 1.2 Obtain Independent Spec Review sign-off (`Spec Review Status: APPROVED` in `docs/spec-reviews/apu-telemetry-and-core-tooltip-polish.md`) before starting implementation.

## 2. Core Models, Classifiers & Formatters (`TaskMan.Core` + Unit Tests)

- [x] 2.1 Extend `CoreSample` with optional `PowerWatts`, extend `GpuTelemetry` with optional `IsSharedPackagePower`, and update `CoreAggregator.AggregatePhysicalCores` to support per-core power aggregation; verify `TaskMan.Core.Tests` covers physical/logical power propagation.
- [x] 2.2 Add `IntegratedGpuClassifier`, `CoreTooltipFormatter`, and `TelemetryFormatter.GpuPower` in `src/TaskMan.Core`; verify headless xUnit tests in `tests/TaskMan.Core.Tests` cover APU vs discrete GPUs, full/compact shared-APU labels, and all core tooltip combinations.

## 3. Provider & ViewModel Integration (`TaskMan.App` + STA Tests)

- [x] 3.1 Update `LibreHardwareMonitorProvider` (`ExtractCpu` per-core SMU power extraction and primary-vs-effective core clock precedence) and `CompositeTelemetryProvider` (propagate per-core power + compute `Gpu.IsSharedPackagePower`); verify clean build with `-warnaserror`.
- [x] 3.2 Update `DashboardViewModel` (`CoreTileViewModel` adaptive tooltip + `PowerText`, `GpuPowerText`, `PowerGpuText`, and GPU / Thermals & Power tooltips) and add STA ViewModel tests in `tests/TaskMan.App.Tests`; verify `dotnet test TaskMan.sln` passes with zero warnings.

## 4. Independent Verification Gate & Archive

- [x] 4.1 Complete Independent Verification via `powershell -ExecutionPolicy Bypass -File scripts/verify.ps1` and independent review against the rubric in `docs/spec-reviews/apu-telemetry-and-core-tooltip-polish.md`, recording `Verification Status: PASSED`.
- [x] 4.2 Archive `apu-telemetry-and-core-tooltip-polish` into `openspec/changes/archive/` (syncing delta specs to `openspec/specs/`), update `Archive Status: ARCHIVED`, and re-run `powershell -ExecutionPolicy Bypass -File scripts/verify.ps1` to confirm exit code `0`.
