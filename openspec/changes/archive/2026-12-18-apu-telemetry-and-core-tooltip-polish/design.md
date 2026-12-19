# Design

## Context

Empirical sensor inspection on the Windows 11 host (`AMD Ryzen AI 9 HX PRO 370 w/ Radeon 890M`, Strix Point Family `0x1A`) with `LibreHardwareMonitorLib 0.9.6` revealed:
1. `/amdcpu/0` exposes a single die temperature sensor (`Core (Tctl/Tdie)`) and no individual `Core #1..#12` temperature sensors, while exposing per-core `[Power] Core #1..#12 (SMU)` and both `[Clock] Core #1..#12` and `[Clock] Core #1..#12 (Effective)` plus `Cores (Average)` / `Cores (Average Effective)`.
2. `/gpu-amd/0` (`AMD Radeon(TM) 890M Graphics`) exposes live clocks, load, memory, and `GPU VR SoC` temperature via ADL2, while reporting `[Power] GPU Core = 0` because integrated APU graphics share the CPU/APU package power rail.
3. Inspecting `LibreHardwareMonitorLib 0.9.7-pre794` confirmed it still lacks Strix Point `0x005Dxxxx` SMU PM table mappings (`5` tables up to `0x00621202` Granite Ridge) and still uses the same ADL2 GPU power interface.

## Goals / Non-Goals

**Goals:**
- Surface genuine per-core SMU wattage (`CoreSample.PowerWatts`) on AMD Ryzen CPUs and eliminate noisy `"Temp: —"` fragments from core hover tooltips when per-core thermal diodes are absent.
- Prevent `(Effective)` and `Cores (Average)` clock sensors from diluting or overwriting real per-core clock readings, while falling back to `(Effective)` when regular clocks are absent.
- Distinguish integrated APU shared package power (`"Shared (APU)"` / `"APU"`) from genuinely missing discrete/unprivileged GPU power (`"—"`).
- Keep all classification and formatting logic pure and unit-testable inside `TaskMan.Core`.

**Non-Goals:**
- Upgrading to pre-release `LibreHardwareMonitorLib 0.9.7-pre*` or adding fragile raw C++ COM vtable interop for AMD ADLX.
- Fabricating or duplicating package temperatures as per-core temperatures.

## Decisions

### 1. Keep `LibreHardwareMonitorLib 0.9.6` Stable
- **Decision:** Stay on stable `0.9.6` rather than adopting `0.9.7-pre794`.
- **Rationale:** Empirical reflection of `0.9.7-pre794` proved it adds no Strix Point (`0x005Dxxxx`) PM table layout and no ADLX GPU power support while adding extra pre-release native/BlackSharp dependencies.

### 2. Pure Helpers in `TaskMan.Core` (`IntegratedGpuClassifier`, `CoreTooltipFormatter`, `TelemetryFormatter.GpuPower`)
- **Decision:** Place integrated GPU name classification, shared-APU power text formatting, and adaptive core tooltip composition in `TaskMan.Core`, extending `CoreSample` with `double? PowerWatts = null` and `GpuTelemetry` with `bool IsSharedPackagePower = false` (using default parameter values for full binary/source compatibility with existing call sites).
- **Rationale:** Keeps all branching behavior deterministic and covered by fast headless unit tests in `TaskMan.Core.Tests`.
- **Alternative considered:** Hardcoding string checks inside `DashboardViewModel` or XAML converters — rejected because it splits domain formatting across UI layers.

### 3. Primary-First Core Clock & Explicit Per-Core Power Separation in `LibreHardwareMonitorProvider`
- **Decision:** In `ExtractCpu`:
  - Route `SensorType.Power` sensors matching `Core #N` (including `Core #N (SMU)`) into `cpuPowersByIndex` instead of letting them fall into `fallbackPower`.
  - Route `SensorType.Clock` sensors matching `Core #N` (excluding `(Effective)` and `Average`) into primary `cpuClocksByIndex` / `primaryCoreClocks`, keeping `(Effective)` clocks in a secondary fallback map used only when primary clocks are absent.
- **Rationale:** Matches the exact sensor names observed on Ryzen AI 9 HX PRO 370 (`Core #1`, `Core #1 (Effective)`, `Cores (Average)`, `Core #1 (SMU)`), avoiding skewed average clocks and preserving package power isolation.

### 4. Shared APU Power Detection Criteria
- **Decision:** In `CompositeTelemetryProvider.MergeSnapshots`, set `GpuTelemetry.IsSharedPackagePower = true` only when `lhm.GpuPowerWatts is null && lhm.CpuPackagePowerWatts is > 0 && IntegratedGpuClassifier.IsLikelyIntegratedGpu(gpuName)`.
- **Rationale:** Ensures non-elevated runs (where `CpuPackagePowerWatts` is also `null`) and discrete GPUs (`RTX`, `RX 7900`, `Arc A770`, etc.) continue to show `"—"` honestly, while elevated AMD/Intel APU systems clearly communicate that GPU power is part of the shared APU package rail.

## Risks / Trade-offs

- **[Risk] Name-based integrated GPU heuristics could misclassify an unusual OEM adapter string** → Mitigation: Explicitly exclude discrete GPU tokens (`RX `, `RTX`, `GTX`, `Quadro`, `Arc A`, `Arc B`, `Radeon Pro W`, `FirePro`, `Tesla`) before matching known integrated GPU patterns (`Radeon(TM) 780M/890M/880M/760M/740M/680M/660M`, `Radeon(TM) Graphics`, `Radeon Vega`, `Intel(R) UHD/HD/Iris/Graphics`), and gate strictly on `CpuPackagePowerWatts > 0 && GpuPowerWatts == null`.
- **[Risk] Logical threads share physical core SMU wattage** → Mitigation: In `CompositeTelemetryProvider.EnrichLogicalThreads`, assign each physical core's SMU power to its sibling logical threads (or aggregate cleanly in `CoreAggregator.AggregatePhysicalCores` via average/direct physical override so Physical Core tiles show exact per-core SMU wattage).

## Test Strategy & Design Decisions

### Tier 1 — Headless Core Unit Tests (`tests/TaskMan.Core.Tests`)
- **Why:** Fast, deterministic validation of pure telemetry modeling, classification, and formatting with zero hardware or WPF dependencies.
- **Coverage:**
  - `IntegratedGpuClassifier`: positive matches (Radeon 890M/780M/Graphics, Intel UHD/Iris/Arc Graphics) and negative matches (RTX 4090, Radeon RX 7900 XTX, Arc A770, null/empty).
  - `TelemetryFormatter.GpuPower`: real wattage formatting, shared-APU full (`"Shared (APU)"`) vs compact (`"APU"`), and fallback (`"—"`).
  - `CoreTooltipFormatter`: omits `Temp:` when `TemperatureC` is `null`, includes `Temp:` when present, includes `Power:` when `PowerWatts` is present, handles both present and neither present.
  - `CoreAggregator`: passes through `physicalCorePowersWatts` cleanly and aggregates logical thread power without losing clocks or temperatures.

### Tier 2 — Non-Elevated STA WPF & ViewModel Tests (`tests/TaskMan.App.Tests`)
- **Why:** Verifies end-to-end binding from `SystemTelemetrySnapshot` through `DashboardViewModel` to WPF `BentoGridView` and `CoreMatrixControl` without requiring Administrator elevation.
- **Seams:** Uses existing `ITelemetryProvider`, `IProcessTelemetryProvider`, and `ISettingsStore` test doubles.
- **Coverage:**
  - `DashboardViewModel` populates `GpuPowerText == "Shared (APU)"`, `PowerGpuText == "APU"`, enriched `GpuTileTooltip`/`ThermalsPowerTileTooltip`, and adaptive `CoreTileViewModel.TooltipText` (with SMU watts and without `Temp: —` on AMD-like snapshots; with `Temp:` on Intel-like snapshots).
  - `DashboardViewModel` degrades honestly to `"—"` on discrete GPUs and non-elevated snapshots where `IsSharedPackagePower == false`.
  - `LibreHardwareMonitorProvider` non-elevated smoke check continues to pass with zero exceptions and no bogus `0 W` / `0°C` readings.

### Tier 3 — Elevated Windows 11 Verification (UAC / UIPI Protocol)
- **Constraint:** Agent execution shell runs non-elevated (`Elevated=False`) while `TaskMan.App.exe` embeds `requireAdministrator` for PawnIO sensor access. Per `docs/SPEC_PROCESS.md`, Tier 1 and Tier 2 verification is executed deterministically via `scripts/verify.ps1`, while elevated live verification on the user's Ryzen AI 9 HX PRO 370 host is documented honestly in `docs/spec-reviews/apu-telemetry-and-core-tooltip-polish.md`.
