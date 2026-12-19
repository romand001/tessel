# Proposal

## Why

On modern AMD Ryzen mobile APUs (such as the Ryzen AI 9 HX PRO 370 with integrated Radeon 890M), hardware only exposes a single die temperature (`Core (Tctl/Tdie)`) rather than per-core thermal diodes, and AMD's ADL2 driver reports `0 W` for integrated GPU power because the iGPU shares the APU package rail. Meanwhile, the CPU *does* expose per-core SMU wattage (`Core #1..#N (SMU)`), and mixing `(Effective)` / `Cores (Average)` clock sensors with actual core clocks skews average CPU frequency. Polishing how TaskMan extracts and displays these sensors removes misleading `"—"` placeholders and surfaces real per-core power data.

## What Changes

- Extract per-core CPU power sensors (`Core #N (SMU)` / `Core #N`) in `LibreHardwareMonitorProvider`, pass them through `CoreAggregator` and `CoreSample.PowerWatts`, and prevent per-core power sensors from falling back into aggregate package power.
- Prioritize primary per-core clock sensors (`Core #N`) over `(Effective)` and aggregate `Cores (Average)` clock sensors when populating per-core and average CPU clock readings.
- Format individual core hover tooltips adaptively (`CoreTooltipFormatter`): always display label, load %, and clock; show `Temp: XX°C` only when per-core temperature is exposed (omitting dead `Temp: —` on Ryzen CPUs); and show `Power: X.X W` whenever per-core wattage is available.
- Detect integrated APU GPUs sharing the CPU/APU package power rail (`IntegratedGpuClassifier` + `GpuTelemetry.IsSharedPackagePower`) when no independent GPU wattage is exposed while CPU package power is active, displaying `"Shared (APU)"` on the GPU card and tooltips and `"APU"` in the compact `Thermals & Power` wattage strip instead of `"—"`.
- Keep `LibreHardwareMonitorLib` on stable `0.9.6` (verified empirically that `0.9.7-pre794` does not add Strix Point `0x005Dxxxx` PM table mappings or ADL2 iGPU wattage).

## Out of Scope

- Upgrading to pre-release `LibreHardwareMonitorLib 0.9.7-pre*` or adding raw C++ COM P/Invoke wrappers for AMD ADLX.
- Fabricating synthetic per-core temperatures from package temperature or estimating discrete iGPU wattage splits.
- Modifying layout packing rules, tile counts, or process modal behavior.

## Capabilities

### New Capabilities

### Modified Capabilities

- `hardware-telemetry`: Add per-core power extraction (`CoreSample.PowerWatts`), clean primary-vs-effective core clock separation, and shared APU GPU power classification (`GpuTelemetry.IsSharedPackagePower`).
- `responsive-dashboard`: Render adaptive core hover tooltips (showing per-core watts and omitting unavailable `Temp: —`) and clear shared-APU GPU power labels (`"Shared (APU)"` / `"APU"`) on GPU and Thermals & Power cards.

## Impact

- `src/TaskMan.Core`: `TelemetryModels.cs`, `CoreAggregator.cs`, `TelemetryFormatter.cs`, new pure helpers (`IntegratedGpuClassifier`, `CoreTooltipFormatter`).
- `src/TaskMan.App`: `Services/LibreHardwareMonitorProvider.cs`, `Services/CompositeTelemetryProvider.cs`, `ViewModels/DashboardViewModel.cs`.
- `tests/TaskMan.Core.Tests` & `tests/TaskMan.App.Tests`: unit and STA ViewModel tests covering per-core power, clock precedence, tooltip formatting, and APU shared-power rendering.
