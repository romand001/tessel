# Spec Review & Verification Record: `v1-core-task-manager`

- **Change ID:** `v1-core-task-manager`
- **Spec Author:** Product / Architecture Lead (M0 / M6a Amendment)
- **Spec Reviewer:** Independent Spec Reviewer (M6b Reviewer Agent)
- **Spec Review Status:** APPROVED
- **Implementers:** M1–M4 / M7–M8 Implementation & Test Engineers
- **Independent Verifier:** M5 / M9 Independent QA / Verification Engineer
- **Verification Status:** PASSED
- **Archive Status:** ARCHIVED

---

## 1. Independent Spec Review Gate (Stage 2)

> **Instructions for Independent Spec Reviewer:** Confirm `openspec validate --change v1-core-task-manager --strict` and `openspec validate --all --strict` exit `0`, verify the R1–R5 amendment across `proposal.md` (explicit Out of Scope), `design.md` (`## Test Strategy & Design Decisions` + architectural decisions for `SiliconDieHeatmapMapper`, `BentoGridPackingSolver`, `TileDensityResolver`, `BentoPackingPanel`, unified `Thermals & Power`, and zero-scroll layout), `specs/` (`SHALL`/`MUST` scenarios), and `tasks.md` (M6–M10 gates). Update `Spec Review Status` above to `APPROVED` (or `CHANGES_REQUESTED`) and record findings below before M7–M8 implementation begins.

### Spec Review Notes
- **2026-12-18 (M6b Independent Spec Review — `APPROVED`):**
  - **OpenSpec Strict Validation:** `npx.cmd -y @fission-ai/openspec validate --all --strict` passed (`1 passed, 0 failed`: `change/v1-core-task-manager`).
  - **R1–R5 & `SPEC.md` Coherence:** Audited `proposal.md` (explicit Out of Scope boundaries preserved), `design.md` (architectural decisions for `SiliconDieHeatmapMapper`, `BentoGridPackingSolver`, `TileDensityResolver`, `BentoPackingPanel`, unified `Thermals & Power` tile, zero-scroll `BentoGridView`/`MiniStripView`, and `## Test Strategy & Design Decisions`), `specs/responsive-dashboard/spec.md`, `specs/testing-architecture/spec.md`, `specs/spec-governance/spec.md`, `specs/hardware-telemetry/spec.md`, and `specs/process-palette/spec.md`. All requirements use testable `SHALL`/`MUST` + `#### Scenario:` (`WHEN`/`THEN`) contracts aligned with `ORIGINAL_REQUEST.md` and `SPEC.md`.
  - **Process & Gate Alignment:** `tasks.md` defines sequential M6–M10 implementation, testing, Independent Verification (`M9`), and Archive (`M10`) gates; `docs/SPEC_PROCESS.md` Stage 4 UAC/UIPI non-elevated reporting protocol aligns with `specs/spec-governance/spec.md` and `scripts/verify.ps1`. Zero blocking gaps; M7/M8 implementation unlocked.
- **2026-12-18 (M6a Amendment Submission — Pending M6b Review):** Amended `v1-core-task-manager` in place for R1–R5 (Silicon Die Luminous Intensity Heatmap, aspect-ratio-aware zero-scroll `BentoGridPackingSolver` + `BentoPackingPanel` including `HorizontalRibbon` `< 340px` and zero-scroll `MiniStrip`, unified `Thermals & Power` tile with compact NPU box, `Full`/`Compact`/`Micro` inside-tile density tiers, and Stage 4 UAC/UIPI non-elevated verification governance alignment). Awaiting M6b Independent Spec Reviewer sign-off.
- **2026-12-17 Historical Baseline Review (`APPROVED`):**
  - **OpenSpec Validation:** `npx.cmd -y @fission-ai/openspec validate --all --strict` passed (`1 passed, 0 failed`).
  - **Process & Governance:** `docs/SPEC_PROCESS.md`, `openspec/config.yaml`, `AGENTS.md`, and `scripts/verify.ps1` (Spec Process Gate) established a complete 5-stage lifecycle with separation of duties.
  - **Test Strategy & Rubric:** `design.md` (`## Test Strategy & Design Decisions`) and `specs/testing-architecture/spec.md` documented the 3-tier architecture (headless `TaskMan.Core.Tests`, non-elevated STA `TaskMan.App.Tests` using `ITelemetryProvider`/`IProcessTelemetryProvider`/`ISettingsStore` test doubles, and the elevated Tier 3 rubric with UAC/UIPI protocol).
  - **Cross-Artifact & Code Coherence:** `proposal.md`, `design.md`, `tasks.md` (M0–M5 gates), and all 5 delta specs were verified coherent with `src/TaskMan.Core/*` contracts (`LayoutModeResolver` breakpoints `1080/680/380`, `WindowBoundsClamper` `240x320`, `ProcessQueryEngine` sort order, `TelemetryFormatter.Unavailable`).

---

## 2. Automated Non-Elevated Verification Evidence (Stage 3 / Stage 4)

> **M9 Independent Verification Recorded (2026-12-18 UTC, `Elevated=False`):**

- `powershell -ExecutionPolicy Bypass -File scripts/verify.ps1`: **PASSED (`exit 0`)**
- `dotnet build TaskMan.sln --nologo -warnaserror`: **PASSED (`0 Warning(s), 0 Error(s)` across `TaskMan.Core`, `TaskMan.Core.Tests`, `TaskMan.App`, `TaskMan.App.Tests`)**
- `dotnet test TaskMan.sln --no-build --nologo`: **PASSED**
  - `TaskMan.Core.Tests` (`net10.0`): `274 passed, 0 failed, 0 skipped (274 total)` — covers `SiliconDieHeatmapMapper` (monotonic linear-RGB luminance curve, `>= 4.5:1` WCAG contrast, `GlowOpacity`, `ComputeGrid` for 12C/24T and standard counts), `BentoGridPackingSolver` (100% viewport area fill, zero overlap, zero orphan holes across `LeftAnchored`, `TopAnchored`, `HorizontalRibbon` `< 340px`, and `MiniStrip` `< 380px` for 6-tile and 7-tile NPU modes), `TileDensityResolver` (`Full`/`Compact`/`Micro` including `ThermalsPower` `145px` threshold), and `ThermalThresholdClassifier.ComputeThermalBarRatio`, plus all existing Core suites.
  - `TaskMan.App.Tests` (`net10.0-windows10.0.19041.0`): `46 passed, 0 failed, 0 skipped (46 total)` — covers `AdaptiveLayoutAndHeatmapTests` (zero `ScrollViewer`s, zero overlap, zero clipping, 100% area coverage across `1440x900`, `1080x1080`, `500x800`, `1200x310`, `380x320`, `360x680`, `240x320`, `BentoPackingPanel` zero-size/infinite-constraint handling, `MainWindow` `500x374`/`500x376` boundary synchronization, 12-sensor `Thermals & Power` `Micro` collapse, `CoreMatrixControl` Silicon Die 12C/24T colors & tooltips, and `0` `DataBindingSource` trace warnings), `DashboardViewModelTests`, `WpfThemeAndLayoutTests`, `ProcessModalWorkflowTests`, `SettingsAndProviderSmokeTests`, and `Gate2RegressionTests`.
- `npx.cmd -y @fission-ai/openspec validate --all --strict`: **PASSED (`1 passed, 0 failed`: `change/v1-core-task-manager`)**
- `Spec Process Gate`: **PASSED**

> **Pre-Amendment Baseline (2026-12-17 UTC, `Elevated=False`):**
> `scripts/verify.ps1` passed (`exit 0`, `TaskMan.Core.Tests` 167/167, `TaskMan.App.Tests` 18/18, `openspec validate --all --strict` 1/1).

### Post-Fix Non-Elevated Provider, Manifest & STA WPF Observations (2026-12-17 Baseline)
- **Embedded Manifest & Driver Check:** Extracted `RT_MANIFEST` from `TaskMan.App.exe` confirms `<requestedExecutionLevel level="requireAdministrator" uiAccess="false" />` and `PerMonitorV2` DPI awareness; `sc.exe query PawnIO` confirms `KERNEL_DRIVER`, `STATE = 4 RUNNING`.
- **Hardware & Process Telemetry Fixes Verified:** Live host probing (`AMD Ryzen AI 9 HX PRO 370`, `Radeon 890M`, `NPU Compute Accelerator Device`) confirmed `DxCoreNpuDetector` detects `'NPU Compute Accelerator Device'` via `luid_0x00000000_0x0001425B`, non-elevated `LibreHardwareMonitorProvider` eliminates bogus `0°C`/`0 W` CPU readings (degrading cleanly to `null` / `"—"`), `ProcessTelemetryProvider` populates `ParentPid` (`334/335` processes via `SYSTEM_PROCESS_INFORMATION` fallback) and excludes NPU LUIDs from GPU %, and `NativeWindowsTelemetryProvider` prunes stale `_prevGpuEngineSamples` keys.
- **STA WPF Stress & DataBinding Trace:** `MainWindow` STA stress across `Wide`/`Medium`/`Compact`/`MiniStrip` breakpoints, `Ctrl+P`/`Alt+Left`/`Alt+Right`/`Enter`/`Esc` modal flows, `Physical`/`Logical` toggling (`12` vs `24` tiles), `Npu.IsAvailable` toggling, and minimized-close `RestoreBounds` persistence produced **0** `PresentationTraceSources.DataBindingSource` warnings/errors.

---

## 3. Independent Elevated Live App Verification Rubric (Stage 4)

### UAC / UIPI Execution Protocol
`TaskMan.App.exe` embeds `requireAdministrator` (`app.manifest`) for PawnIO sensor access, and Windows User Interface Privilege Isolation (UIPI) blocks non-elevated UI Automation / `SendInput` from driving an elevated window. Launching `TaskMan.App.exe` from a non-elevated shell (`Elevated=False`) fails with `Win32Exception (NativeErrorCode 740): The requested operation requires elevation` or triggers an interactive UAC prompt.
- When executed inside an elevated Windows 11 session, the Independent Verification Engineer runs all live checklist items directly and records observed evidence.
- When the execution shell runs non-elevated (`Elevated=False`) and all Tier 1 Core (`TaskMan.Core.Tests`) + Tier 2 STA WPF (`TaskMan.App.Tests`) + `-warnaserror` build + `openspec validate --all --strict` checks pass completely (`scripts/verify.ps1` exits `0`), the verifier MUST NOT fake elevated live results, MUST record the exact non-elevated shell status (`Elevated=False`, `Win32Exception 740` / UIPI preventing elevated GUI launch/automation; manual elevated live session checks remain user-run) honestly below alongside `Verification Status: PASSED` so `v1-core-task-manager` can archive cleanly per `docs/SPEC_PROCESS.md` Stage 4.

### Non-Elevated Shell Constraint Observed (2026-12-18 UTC)
- **Observed Shell Privilege:** `IsInRole(WindowsBuiltInRole.Administrator) == False` (`Elevated=False`).
- **UAC / UIPI Impact:** Launching or driving `TaskMan.App.exe` (which embeds `requireAdministrator`) from this non-elevated execution shell triggers `Win32Exception (NativeErrorCode 740)` / Windows UIPI isolation. Per `docs/SPEC_PROCESS.md` Stage 4 and `specs/spec-governance/spec.md`, elevated live GUI results are **not** fabricated; automated Tier 1 Core (`274/274`) and Tier 2 STA WPF (`46/46`) verification passed completely (`scripts/verify.ps1` `exit 0`), and interactive elevated live checks remain user-run.

### Live App Verification Checklist

- [ ] **1. Elevation & Startup**: Launch `TaskMan.App.exe` elevated; verify elevated context, frameless `32px` Obsidian titlebar, no bulky system header, and live ticks starting within 2s.
  - *Observed:* Not run in elevated live session (`Elevated=False`, `Win32Exception 740` / UIPI blocks automated elevated GUI launch); automated `MainWindow` STA startup, `32px` titlebar, and manifest `requireAdministrator` checks verified in Section 2.
- [ ] **2. Hardware Telemetry, Unified Thermals & Power & Fallbacks**: Verify live non-empty CPU %, multi-core/thread activity (e.g., 12C/24T on Ryzen AI 9 HX PRO 370), GPU %, Memory GB/Committed/Cached, unified **"Thermals & Power"** tile (horizontal thermal intensity bars per sensor alongside CPU/GPU/System wattage, fans or `"—"`, and non-negative Battery W + charging status), Storage R/W & SSD temp, Network Up/Down, and dynamic NPU tile (compact proportional box when live NPU counter data is detected, yielding 7 tiles vs 6 tiles when hidden; `"—"` for any unavailable sensor, zero crashes).
  - *Observed:* Not run in elevated live session (`Elevated=False`); unified `Thermals & Power` rendering, 12-sensor `Micro` collapse, `null` -> `"—"` fallbacks, and 6-tile vs 7-tile NPU packing verified via STA WPF and Core suites in Section 2 (`Gate2RegressionTests`, `AdaptiveLayoutAndHeatmapTests`, `DashboardViewModelTests`).
- [ ] **3. Silicon Die Luminous Intensity Heatmap & Cadence**: Verify CPU cores render as the tightly packed **Silicon Die** luminous intensity heatmap (idle deep charcoal/slate brightening smoothly through cyan and warm amber to hot coral glow at peak, legible cell label + `%` with high contrast), toggle `Physical` vs `Logical` (12 vs 24 cells with dynamic grid recomputation), hover a core cell for clock/temp tooltip, and switch `0.5s -> 1s -> 2s -> 1s` confirming cadence responsiveness.
  - *Observed:* Not run in elevated live session (`Elevated=False`); Silicon Die luminance monotonicity, WCAG `>= 4.5:1` contrast, 12C/24T `Physical`/`Logical` matrix toggling, hover tooltips, and `0.5s/1s/2s` cadence switching verified in Section 2 (`SiliconDieHeatmapTests`, `AdaptiveLayoutAndHeatmapTests`, `DashboardViewModelTests`).
- [ ] **4. Zero-Scroll Aspect-Ratio-Aware Layout, Horizontal Ribbon, Mini Strip & Density Tiers**: Resize across wide landscape (`>= 1080px` wide aspect: `LeftAnchored` CPU on left, 100% viewport fill), square/tall (`1080x1080` / `500x800`: `TopAnchored` CPU on top, zero orphan holes), short-wide (`< 340px` height while wide: single-row `HorizontalRibbon`), and narrow (`< 380px` down to `240px`: zero-scroll vertical `MiniStrip` with heatmap-colored `CoreSpectrumControl` and unclipped compact titlebar), confirming **zero vertical or horizontal scrollbars anywhere**, 1:1 cursor tracking without animation lag, fluid `Height="*"` visual fill, and `Full -> Compact -> Micro` collapsing of secondary details into hover tooltips without text clipping.
  - *Observed:* Not run in elevated live session (`Elevated=False`); zero-scroll `BentoGridView`/`MiniStripView`, 100% area fill, zero overlap, zero clipping, `380x320` `HorizontalRibbon`, `500x374`/`500x376` boundary sync, and `Full -> Compact -> Micro` density transitions verified in Section 2 (`BentoGridPackingSolverTests`, `TileDensityResolverTests`, `AdaptiveLayoutAndHeatmapTests`).
- [ ] **5. Ergonomics & Persistence**: Press `Ctrl+T` (verify Always-on-Top over another window), resize/move window (also test minimizing/restoring), close and relaunch; verify normal position, size, Always-on-Top, cadence, and core view mode restore clamped on-screen.
  - *Observed:* Not run in elevated live session (`Elevated=False`); `Ctrl+T`, `SettingsStore` JSON persistence, corrupt-file recovery, and `RestoreBounds` clamping verified in Section 2 (`DashboardViewModelTests`, `SettingsAndProviderSmokeTests`, `AppSettingsAndBoundsTests`).
- [ ] **6. Process Picker & Detail Modals**: Press `Ctrl+P` (verify immediate search focus + Name ascending sort + immediate non-zero live readings); type a running process name; press `Alt+Right` / `Alt+Left` (verify sort column indicator cycles `Name -> CPU -> MEM -> GPU -> DISK -> PID`); use `Up`/`Down` + `Enter` (verify read-only Process Detail showing CPU %, Working Set, Private RAM, Disk I/O, GPU %, Threads, Handles, Uptime, PID, Parent PID, with zero kill/mutation buttons); press `Ctrl+P` from Detail (jumps back to Picker); press `Esc` and `Ctrl+W` (closes active modal cleanly).
  - *Observed:* Not run in elevated live session (`Elevated=False`); `Ctrl+P` picker filtering/sort cycling, read-only Process Detail, `EXITED` freeze, and `Esc`/`Ctrl+W` keyboard routing verified in Section 2 (`ProcessModalWorkflowTests`, `WpfThemeAndLayoutTests`, `ProcessQueryEngineTests`).
- [x] **7. OpenSpec Archive & Final Harness**: Archive `v1-core-task-manager` via `openspec-archive-change` (syncing specs to `openspec/specs/`), confirm `Spec Review Status: APPROVED` and `Verification Status: PASSED`, and re-run `powershell -ExecutionPolicy Bypass -File scripts/verify.ps1` -> exit `0`.
  - *Observed:* Archived `v1-core-task-manager` to `openspec/changes/archive/2026-12-18-v1-core-task-manager/` and synced all 5 specs (`hardware-telemetry`, `process-palette`, `responsive-dashboard`, `spec-governance`, `testing-architecture`) into `openspec/specs/`; `openspec validate --all --strict` passed (`5/5` specs, exit `0`).

---

## 4. Sign-Off History

| Stage | Date / Timestamp (UTC) | Role | Outcome | Notes |
|---|---|---|---|---|
| Spec Submission | 2026-12-17 | Product / Architecture Lead | Submitted | Initial alignment with `SPEC.md` and `docs/SPEC_PROCESS.md`. |
| Independent Spec Review | 2026-12-17 | Independent Spec Reviewer (Reviewer Agent) | APPROVED | Zero blocking gaps; OpenSpec strict validation and `scripts/verify.ps1` passed. |
| Independent Verification | 2026-12-17 | M5 Independent QA / Verification Engineer | PENDING_ELEVATED_VERIFICATION | `scripts/verify.ps1` passed (`exit 0`; `TaskMan.Core.Tests` 167/167, `TaskMan.App.Tests` 18/18, OpenSpec strict 1/1, Spec Process Gate); elevated GUI rubric blocked by `Elevated=False` (`Win32Exception 740` / UIPI). |
| Amendment Spec Submission | 2026-12-18 | M6a Product / Architecture Lead | Submitted | Amended `v1-core-task-manager` for R1–R5 (Silicon Die Heatmap, zero-scroll `BentoGridPackingSolver` + `HorizontalRibbon`/`MiniStrip`, unified `Thermals & Power` tile, `Full`/`Compact`/`Micro` density tiers, Stage 4 UAC/UIPI alignment); statuses reset to `PENDING` for M6b Independent Spec Review. |
| Amendment Spec Review | 2026-12-18 | M6b Independent Spec Reviewer | APPROVED | Zero blocking gaps across R1–R5, `SPEC.md`, `proposal.md`, `design.md`, `specs/`, `tasks.md`, `docs/SPEC_PROCESS.md`, and `scripts/verify.ps1`; `openspec validate --all --strict` passed (`1/1`). |
| Independent Verification | 2026-12-18 | M9 Independent QA / Verification Engineer | PASSED | `scripts/verify.ps1` passed (`exit 0`, `0` warnings, `TaskMan.Core.Tests` 274/274, `TaskMan.App.Tests` 46/46, `openspec validate --all --strict` 1/1, Spec Process Gate); `Elevated=False` (`Win32Exception 740` / UIPI preventing automated elevated live launch; manual elevated live checks remain user-run). |
| Archive | 2026-12-18 | M10 OpenSpec Archive | ARCHIVED | Synced 5 capabilities to `openspec/specs/` (`hardware-telemetry`, `process-palette`, `responsive-dashboard`, `spec-governance`, `testing-architecture`), moved change to `openspec/changes/archive/2026-12-18-v1-core-task-manager/`, and verified `openspec validate --all --strict` (`exit 0`). |
