# Spec Review & Verification Record: `apu-telemetry-and-core-tooltip-polish`

- **Change ID:** `apu-telemetry-and-core-tooltip-polish`
- **Spec Author:** Product / Architecture Lead
- **Spec Reviewer:** Independent Spec Reviewer (Stage 2 Reviewer Agent)
- **Spec Review Status:** APPROVED
- **Implementers:** Implementation & Test Engineer
- **Independent Verifier:** Independent QA / Verification Engineer
- **Verification Status:** PASSED
- **Archive Status:** ARCHIVED

---

## 1. Independent Spec Review Gate (Stage 2)

> Audit `openspec/changes/apu-telemetry-and-core-tooltip-polish/{proposal.md, design.md, specs/, tasks.md}` and confirm strict OpenSpec validation passes before recording `Spec Review Status: APPROVED`.

### Spec Review Notes
- **2026-12-18 (Stage 2 Independent Spec Review — `APPROVED`):**
  - **OpenSpec Strict Validation:** `npx.cmd -y @fission-ai/openspec validate --all --strict` passed (`6 passed, 0 failed`: `change/apu-telemetry-and-core-tooltip-polish` plus all 5 living specs), and single-change validation `openspec validate apu-telemetry-and-core-tooltip-polish --strict` passed (`exit 0`).
  - **Scope & Proposal Audit:** `proposal.md` states the empirical Ryzen AI 9 HX PRO 370 / Radeon 890M sensor rationale clearly and defines explicit `## Out of Scope` boundaries (no `0.9.7-pre*` / ADLX COM interop, no fabricated per-core temperatures or estimated iGPU wattage splits, no layout/modal changes).
  - **Delta Spec Fidelity & Testability:** Audited `specs/hardware-telemetry/spec.md` and `specs/responsive-dashboard/spec.md` against living specs in `openspec/specs/`. All existing requirements and scenarios (`Multi-core SMT processor is sampled`, `Standard sampling tick executes`, `Core load increases from idle to peak`, `User toggles Physical Cores vs Logical Threads`, `NPU telemetry is unavailable vs available`, `Unified Thermals & Power renders sensors and wattage`) are preserved without silent drops or contradictions. Added scenarios use concrete, observable `MUST` + `WHEN`/`THEN` contracts.
  - **Architecture, Codebase Alignment & Test Strategy:** `design.md` documents 4 explicit architectural decisions, 2 risk mitigations, and a complete 3-tier `## Test Strategy & Design Decisions` section honoring DI test-double seams (`ITelemetryProvider`, `IProcessTelemetryProvider`, `ISettingsStore`) and the Stage 4 non-elevated UAC/UIPI protocol. Verified alignment with existing codebase contracts in `TelemetryModels.cs` (defaulted trailing record parameters preserve compatibility across all existing `CoreSample` and `GpuTelemetry` call sites and tests), `CoreAggregator.cs`, `TelemetryFormatter.cs`, `LibreHardwareMonitorProvider.cs`, `CompositeTelemetryProvider.cs`, `DashboardViewModel.cs`, and `BentoGridView.xaml`.
  - **Process & Gate Tasks:** `tasks.md` includes sequential Stage 1–5 gate tasks (`1.1`, `1.2`, `2.1`–`2.2` Core + xUnit, `3.1`–`3.2` App + STA tests + `-warnaserror`, `4.1` `scripts/verify.ps1` Independent Verification Gate, `4.2` Archive + final `scripts/verify.ps1`).
  - **Non-Blocking Implementation Notes:** (1) In `LibreHardwareMonitorProvider.ExtractCpu`, gate per-core power routing on `TryParseIndex(name, out int coreIdx)` so aggregate sensors like Intel `"CPU Cores"` are not misrouted into per-core slots while `Core #N` / `Core #N (SMU)` are isolated from `fallbackPower`; (2) in `CoreAggregator.AggregatePhysicalCores`, average (do not sum) sibling logical thread `PowerWatts` when falling back from `physicalCorePowersWatts` so physical core SMU wattage is not double-counted across SMT pairs; (3) ensure both `GpuTileTooltip` and `ThermalsPowerTileTooltip` clarify shared CPU package rail power when `IsSharedPackagePower == true`.
  - **Decision:** Zero blocking gaps. `Spec Review Status: APPROVED` recorded; Stage 3 implementation tasks (`2.1`–`3.2`) are unlocked.

---

## 2. Automated Verification Evidence (Stage 3 / Stage 4)

> **Stage 4 Independent Re-Verification Recorded (2026-12-18T22:51:18Z, `Elevated=False` — `PASSED`):**

- `powershell -ExecutionPolicy Bypass -File scripts/verify.ps1`: **PASSED (`exit 0`)**
  - `dotnet build TaskMan.sln --nologo -warnaserror`: **PASSED (`0 Warning(s), 0 Error(s)`)** across `TaskMan.Core`, `TaskMan.App`, `TaskMan.Core.Tests`, `TaskMan.App.Tests`.
  - `dotnet test TaskMan.sln --no-build --nologo`: **PASSED**
    - `TaskMan.Core.Tests` (`net10.0`): `304 passed, 0 failed, 0 skipped (304 total)` (includes 7 new regression cases in `ApuTelemetryHelpersTests`).
    - `TaskMan.App.Tests` (`net10.0-windows10.0.19041.0`): `51 passed, 0 failed, 0 skipped (51 total)`
  - `npx.cmd -y @fission-ai/openspec validate --all --strict`: **PASSED (`6 passed, 0 failed`: `change/apu-telemetry-and-core-tooltip-polish` + 5 living specs)**
  - `Spec Process Gate`: **PASSED**
- **Non-Elevated Shell Constraint Observed (`docs/SPEC_PROCESS.md` §2.4):** `IsInRole(WindowsBuiltInRole.Administrator) == False` (`Elevated=False`). `TaskMan.App.exe` embeds `requireAdministrator` (`app.manifest`) for PawnIO sensor access, and Windows UIPI / `Win32Exception 740` prevents non-elevated automation from launching or driving an elevated window. All Tier 1 Core (`304/304`) and Tier 2 STA WPF (`51/51`) automated verification passed completely; elevated live-app inspection on the Ryzen AI 9 HX PRO 370 host remains user-run and is not fabricated.
- **Defect 1 Resolution Verified (`RESOLVED`):**
  - Earlier Stage 4 audit (`2026-12-18T22:46:50Z`, `FAILED`) identified a trailing `\b` regex defect in `IntegratedGpuClassifier.DiscreteGpuRegex` (`src/TaskMan.Core/ApuTelemetryHelpers.cs` L11–13) that prevented `RX\s*\d`, `Radeon\s+Pro\s+W`, and `Arc\s+[AB]\d` from matching multi-digit discrete GPU model names.
  - Verified updated pattern `@"\b(?:RTX|GTX|GeForce|Quadro|Tesla|Titan|FirePro|RX(?:\s*\d+\w*)?|Radeon(?:\(TM\))?\s+Pro\s+W\d+\w*|Arc(?:\(TM\))?\s+[AB]\d+\w*)\b"` in `src/TaskMan.Core/ApuTelemetryHelpers.cs` (L11–13) and 7 added regression cases in `tests/TaskMan.Core.Tests/ApuTelemetryHelpersTests.cs` (L21–29): `DiscreteGpuRegex.IsMatch(...)` now returns `True` (`IsLikelyIntegratedGpu == false`) across all AMD RX, Radeon Pro W, and Intel Arc A/B discrete strings—including strings containing integrated keywords (`"AMD Radeon Vega RX 64"`, `"AMD Radeon RX Vega 56"`, `"AMD Radeon Graphics RX 7600"`, `"AMD Radeon(TM) Pro W7900"`, `"Intel(R) Arc(TM) A770 Graphics"`, `"Intel(R) Graphics - Arc A770"`, `"Intel(R) Graphics (Arc B580)"`)—while preserving `True` on all AMD/Intel integrated APU strings (`890M`, `780M`, `680M`, `Radeon(TM) Graphics`, `Vega 8`, `UHD`, `Iris Xe`, `Arc(TM) Graphics`).
- **Non-Blocking Implementation Notes (§1) Audit:**
  - Note (1) `LibreHardwareMonitorProvider.ExtractCpu` per-core power gating via `TryParseIndex`: **PASSED** (L395–403 route indexed `Core #N (SMU)` away from `fallbackPower` while aggregate `"CPU Cores"` is excluded from `powersByIndex`).
  - Note (2) `CoreAggregator.AggregatePhysicalCores` averaging sibling thread `PowerWatts` on fallback: **PASSED** (L71–75, L87 average sibling thread power rather than summing).
  - Note (3) Both `GpuTileTooltip` and `ThermalsPowerTileTooltip` clarify shared CPU package rail power: **PASSED** (`DashboardViewModel.cs` L1197–1215 inject `"Shared with CPU Package ({PowerCpuText})"` into both tooltips when `IsSharedPackagePower == true`).

---

## 3. Verification Rubric

- [x] **1. Core Classifier & Formatter Unit Tests**: `IntegratedGpuClassifier`, `TelemetryFormatter.GpuPower`, `CoreTooltipFormatter`, and `CoreAggregator` pass all unit tests in `tests/TaskMan.Core.Tests`.
  - *Observed (`PASSED`):* Verified in `src/TaskMan.Core/{TelemetryModels.cs, CoreAggregator.cs, TelemetryFormatter.cs, ApuTelemetryHelpers.cs}` and `tests/TaskMan.Core.Tests/ApuTelemetryHelpersTests.cs` (`TaskMan.Core.Tests` `304/304` passing after Defect 1 fix and 7 discrete-GPU regression tests).
- [x] **2. LHM CPU Clock & Per-Core Power Extraction**: `LibreHardwareMonitorProvider.ExtractCpu` routes `Core #N (SMU)` power into `CpuCorePowersWatts` (never polluting `CpuPackagePowerWatts`), prefers primary `Core #N` clocks over `(Effective)` / `Cores (Average)` clocks, and preserves non-elevated `null` degradation.
  - *Observed (`PASSED`):* Verified in `src/TaskMan.App/Services/LibreHardwareMonitorProvider.cs` (L261–276, L380–438), `TaskMan.App.csproj` (remains on stable `LibreHardwareMonitorLib 0.9.6`), `ApuTelemetryAndTooltipTests` (`ExtractSnapshotFromHardware_RoutesRyzenSmuPerCorePowerAndPrefersPrimaryCoreClocks`, `ExtractSnapshotFromHardware_FallsBackToEffectiveClocksAndIsolatesPerCorePowerFromPackageFallback`), and `SettingsAndProviderSmokeTests` (`NativeAndHardwareTelemetryProviders_DegradeSafelyWithoutElevation`).
- [x] **3. Shared APU GPU Power Detection**: `CompositeTelemetryProvider` sets `Gpu.IsSharedPackagePower = true` only when `GpuPowerWatts == null`, `CpuPackagePowerWatts > 0`, and `IntegratedGpuClassifier.IsLikelyIntegratedGpu(gpuName)` is true.
  - *Observed (`PASSED`):* Verified in `src/TaskMan.App/Services/CompositeTelemetryProvider.cs` (`MergeSnapshots` L89–92, `EnrichLogicalThreads` L137–175), `IntegratedGpuClassifier` (Defect 1 resolved), and `ApuTelemetryAndTooltipTests` (`CompositeTelemetryProvider_MergeSnapshots_FlagsSharedApuPowerOnlyForIntegratedGpuWithActiveCpuPackagePower`).
- [x] **4. Adaptive UI Readouts & Tooltips**: `DashboardViewModel` renders `"Shared (APU)"` on GPU card and `"APU"` on compact `Thermals & Power` wattage strip when `IsSharedPackagePower == true`, degrades to `"—"` otherwise, omits `"Temp: —"` on core tooltips without per-core thermal diodes, and shows per-core `Power: X.X W` when exposed.
  - *Observed (`PASSED`):* Verified in `src/TaskMan.App/ViewModels/DashboardViewModel.cs` (L112–130, L1072, L1144, L1195–1216), `BentoGridView.xaml` (L114, L212, L327, L385), `MiniStripView.xaml` (L64, L117), `CoreMatrixControl.xaml` (L105), and `ApuTelemetryAndTooltipTests` (`DashboardViewModel_RendersSharedApuLabelsAndAdaptiveCoreTooltips`, `DashboardViewModel_DegradesDiscreteMissingGpuPowerToDash`).
- [x] **5. Full Verification Harness & Elevated Note**: `powershell -ExecutionPolicy Bypass -File scripts/verify.ps1` exits `0` (`0` warnings, all Core & App STA tests passing, `openspec validate --all --strict` passing, Spec Process Gate passing), with non-elevated shell constraint documented honestly per `docs/SPEC_PROCESS.md`.
  - *Observed (`PASSED`):* `scripts/verify.ps1` exited `0` (`0 Warning(s), 0 Error(s)`, `TaskMan.Core.Tests` `304/304`, `TaskMan.App.Tests` `51/51`, `openspec validate --all --strict` `6/6`, Spec Process Gate passed); non-elevated shell (`Elevated=False`) documented honestly above (manual elevated live checks remain user-run).

---

## 4. Sign-Off History

| Stage | Date / Timestamp (UTC) | Role | Outcome | Notes |
|---|---|---|---|---|
| Spec Submission | 2026-12-18 | Product / Architecture Lead | Submitted | Created OpenSpec change `apu-telemetry-and-core-tooltip-polish` based on empirical host sensor dump. |
| Independent Spec Review | 2026-12-18 | Independent Spec Reviewer (Stage 2 Reviewer Agent) | APPROVED | Zero blocking gaps; `openspec validate --all --strict` (`6/6`), delta-vs-living spec audit, `design.md` test strategy, `tasks.md` gates, and codebase contract alignment verified. |
| Independent Verification | 2026-12-18T22:46:50Z | Independent QA / Verification Engineer | FAILED | `scripts/verify.ps1` passed (`exit 0`, `0` warnings, Core `297/297`, App `51/51`, OpenSpec `6/6`; `Elevated=False`), and §1 Notes (1)–(3) + Rubric items 2/4/5 passed, but independent audit found Defect 1 in `IntegratedGpuClassifier.DiscreteGpuRegex` (trailing `\b` disables `RX\s*\d`, `Radeon\s+Pro\s+W`, and `Arc\s+[AB]\d` exclusions, causing false positives on discrete GPU strings containing integrated tokens). |
| Independent Re-Verification | 2026-12-18T22:51:18Z | Independent QA / Verification Engineer | PASSED | Defect 1 resolved in `IntegratedGpuClassifier.DiscreteGpuRegex` with 7 regression tests; `scripts/verify.ps1` passed (`exit 0`, `0` warnings, Core `304/304`, App `51/51`, OpenSpec `6/6`, Spec Process Gate passed); all 5 Rubric items and §1 Notes (1)–(3) verified; `Elevated=False` documented honestly per `docs/SPEC_PROCESS.md` §2.4 (elevated live inspection remains user-run). Authorized for Stage 5 Archive. |
| Archive | 2026-12-18 | Product / Architecture Lead | ARCHIVED | Archived to `openspec/changes/archive/2026-12-18-apu-telemetry-and-core-tooltip-polish` (synced `hardware-telemetry` and `responsive-dashboard` into `openspec/specs/`); final `scripts/verify.ps1` and `openspec validate --archived --strict` verified. |
