# Spec Review & Verification Record: `startup-performance-budget`

- **Change ID:** `startup-performance-budget`
- **Spec Author:** Product / Architecture Lead
- **Spec Reviewer:** Independent Spec Reviewer (Stage 2 Reviewer Agent)
- **Spec Review Status:** APPROVED
- **Implementers:** Implementation & Test Engineers (Stage 3 — optimizations pre-validated empirically prior to locking numeric ceilings per user direction)
- **Independent Verifier:** Independent QA / Verification Engineer (Stage 4 Verifier Agent)
- **Verification Status:** PASSED
- **Archive Status:** ARCHIVED

---

## 1. Independent Spec Review Gate (Stage 2)

> Audit `openspec/changes/startup-performance-budget/{proposal.md, design.md, specs/, tasks.md}` and confirm `openspec validate --all --strict` passes before recording `Spec Review Status: APPROVED`.

### Spec Review Notes
- **Decision:** `APPROVED` (no blocking spec defects found).
- **OpenSpec Strict Validation:**
  - `OPENSPEC_TELEMETRY=0 npx -y @fission-ai/openspec validate --all --strict` passed (`Totals: 16 passed, 0 failed (16 items)`, including `✓ change/startup-performance-budget`, exit `0`).
  - `OPENSPEC_TELEMETRY=0 npx -y @fission-ai/openspec validate startup-performance-budget --type change --strict` passed (`Change 'startup-performance-budget' is valid`, exit `0`).
- **Process-Order Transparency (User-Directed Empirical Pre-Validation):**
  - Production and test optimizations exist in the working tree ahead of Stage 2 sign-off because the user explicitly directed empirical optimization and Composite ReadyToRun benchmarking before spec authoring so numeric latency ceilings (`<= 250 ms` CI headless TTFR / `<= 325 ms` TTLT; `<= 350 ms` warm / `<= 400 ms` cold desktop TTFR; `<= 400–600 ms` TTLT) reflect measured evidence rather than estimates. Stage 3 reconciliation and Stage 4 Independent Verification remain gated and unapproved until completed independently.
- **Proposal & Out-of-Scope Audit:**
  - `proposal.md` documents exact root causes across Windows, Linux, and macOS and defines 4 explicit `## Out of Scope` boundaries (no framework/NativeAOT replacement, no OS-external launch overhead such as UAC/Defender/Gatekeeper/FUSE-less AppImage extraction, no visual/schema/wire-protocol/agent redesigns, no removing `FluentTheme`/`WithInterFont()`).
- **Delta Specs vs. Living Specs Zero-Drop & Header Audit:**
  - `specs/startup-performance/spec.md` (new capability): Defines 5 observable, testable `MUST` requirements with 7 `WHEN`/`THEN` scenarios covering latency ceilings, window-first non-blocking startup, lazy modals + operational idle pre-warming, lazy system tray + source-generated `AppSettingsJsonContext`, and Composite ReadyToRun + `--benchmark-startup` JSON instrumentation.
  - `specs/hardware-telemetry/spec.md` (`## MODIFIED Requirements`): Exact header match on `### Requirement: Elevated Sensor Initialization` vs. `openspec/specs/hardware-telemetry/spec.md`; preserves all 3 existing living scenarios (`Application launches on Windows 11 with PawnIO available`, `Application launches unprivileged on macOS`, `Individual sensor is unsupported on the host machine`) with zero dropped scenarios while updating Windows/macOS initialization to non-blocking background execution and omitting unused LHM Memory/Network groups.
  - `specs/testing-architecture/spec.md` (`## ADDED Requirements`): Adds `### Requirement: Startup Performance Structural and Benchmark Regression Guards` with 1 concrete `WHEN`/`THEN` scenario covering Core, Linux Headless, Windows STA, macOS tests, and packaging flags; zero header collisions or dropped living scenarios vs. `openspec/specs/testing-architecture/spec.md`.
- **Design, Tradeoffs, Test Strategy & Gate Tasks Audit:**
  - `design.md` provides empirical before/after Linux Composite R2R breakdowns, 4 architectural design subsections, 5 explicit risks/tradeoffs (including R2R package size and clean `obj/` caveat, progressive `"—"` placeholders, `/proc/loadavg` thread semantics, 1.5s pre-warm window, and source-gen JSON maintenance), and a 4-tier `## Test Strategy & Design Decisions` documenting DI seams and honest headless Linux host boundaries.
  - `tasks.md` includes complete Stage 1–5 gate tasks (`1.1`–`5.2`), including Spec Review Gate, implementation/test tasks, benchmark & verification commands, Independent Verification Gate, and archive reconciliation.
- **Codebase Grounding & Actionable Stage 3 Notes (Must Address Before Stage 4 Verification):**
  - All referenced files, symbols, properties, CLI flags (`--benchmark-startup`, `--benchmark-startup=telemetry`, `--wait-telemetry`), JSON fields (`appInitMs`, `windowCreatedMs`, `windowShownMs`, `timeToFirstFrameMs`, `timeToFirstTelemetryMs`), and packaging flags (`PublishReadyToRun=true`, `PublishReadyToRunComposite=true`) match the repository.
  1. **[Fix Before Stage 4 — Violates `startup-performance` Req 2 Scenario 2]** `macos/Sources/TesselAppKit/WorkspaceViewModel.swift:470`: `DeviceSelectorViewModel.rebuildList()` still calls `Host.current().localizedName` synchronously on `@MainActor`, and `WorkspaceViewModel.init()` invokes `refreshDeviceSelectorInventory()` (line 1149) -> `deviceSelector.updateInventory(...)` (line 2046) -> `rebuildList()` (line 343) during startup. Pass `localDeviceDisplayName` into `DeviceSelectorViewModel.updateInventory(...)` so `rebuildList()` uses the cached fast hostname immediately (zero `@MainActor` calls to `Host.current().localizedName`) and updates cleanly once `startDeferredServices()` resolves the friendly name asynchronously.
  2. **[Minor Implementation Parity Note]** `StartupProfiler.markWindowCreated()` is defined in `macos/Sources/TesselCore/StartupProfiler.swift` and unit-tested in `TesselAppTests.swift`, but not yet invoked in `TesselMacApp.swift` or `MainWindowView.swift`, leaving `"windowCreatedMs":null` in macOS `--benchmark-startup` output. Consider recording `markWindowCreated()` when `MainWindowView` initializes for full parity with Windows/Linux reports.
  3. **[Minor Wording Precision]** `MacOsTelemetryProvider`'s pre-optimization `primeBaselines()` helper was refactored into `ensureInitializedAndPrimeIfNeeded()`, and `LinuxCredentialStore` additionally uses `AppSettingsJsonContext.Default.DictionaryStringString`. No spec edit needed.

---

## 2. Automated Verification Evidence (Stage 3 / Stage 4)

### Linux Verification Harness (`bash scripts/verify-linux.sh`)
- **Result:** `exit 0` (`11s`, `PATH="$HOME/.dotnet:$HOME/.cargo/bin:$PATH"`, `DOTNET_ROOT="$HOME/.dotnet"`).
- **Linux Desktop, Telemetry, Shared ViewModels & Tests Build (`-warnaserror`):** All 6 projects (`Tessel.Core`, `Tessel.App.Shared`, `Tessel.Linux.Telemetry`, `Tessel.Linux.App`, `Tessel.Core.Tests`, `Tessel.Linux.Tests`) succeeded with **0 Warning(s), 0 Error(s)**.
- **`Tessel.Core.Tests`:** `Passed! - Failed: 0, Passed: 374, Skipped: 0, Total: 374, Duration: 424 ms` (includes `StartupOptimizationTests.cs`: `AppSettingsJsonContext` full settings + string enum round-trip, `StartupProfiler` monotonic milestones & JSON formatting, `--benchmark-startup` CLI parsing).
- **`Tessel.Linux.Tests`:** `Passed! - Failed: 0, Passed: 20, Skipped: 0, Total: 20, Duration: 1 s` (includes `StartupPerformanceTests.cs`: zero eager modals/MiniStrip + idle pre-warming of all 5 hidden modals, lazy `LinuxTrayIconService`, `< 50 ms` non-blocking `LinuxTelemetryProvider` ctor with `SharedNvml == null` and async `SampleAsync`, `1,200 ms` delayed telemetry provider unable to block first frame past `500 ms`, and Composite ReadyToRun packaging script flag checks).
- **OpenSpec Strict Validation:** `Totals: 16 passed, 0 failed (16 items)` (includes `✓ change/startup-performance-budget`); delta specs verified zero-drop against living `openspec/specs/{hardware-telemetry,testing-architecture}/spec.md`.
- **Spec Process Gate:** Passed.
- **Linux Headless Rust Agent (`scripts/verify-linux-agent.sh`):** `cargo test` (`-D warnings`) `5 passed, 0 failed` (`0.18 s`) + `release` build `-D warnings` clean (`0.05 s`).

### Windows Full-Solution Cross-Compile (`dotnet build Tessel.sln -p:EnableWindowsTargeting=true --nologo -warnaserror`)
- **Result:** `exit 0` (`1.66 s`).
- **Build Summary:** All 10 solution projects (`Tessel.Core`, `Tessel.Windows.Telemetry`, `Tessel.Linux.Telemetry`, `Tessel.App.Shared`, `Tessel.Core.Tests`, `Tessel.Agent`, `Tessel.App`, `Tessel.Linux.App`, `Tessel.App.Tests`, `Tessel.Linux.Tests`) compiled cleanly with **0 Warning(s), 0 Error(s)**.

### Fresh Linux Composite ReadyToRun Startup Benchmark (4 Runs: 1 Warm-Up + 3 Warm Runs)
- **Build:** Clean republish (fresh `obj/`/`bin/` and fresh temp output directory) of `StartupProbe.csproj` against latest `src/Tessel.Linux.App` with `-c Release -r linux-x64 --self-contained true -p:PublishReadyToRun=true -p:PublishReadyToRunComposite=true` (emitted `StartupProbe.r2r.dll`, `72 MB`).
- **Host & Live Telemetry Observed (Run 1):** `Intel(R) Core(TM) Ultra 5 235 (10C / 10T)`, `NVIDIA RTX A400` (`49°C` via live NVML), `283` processes / `838` threads; Run 1 created a real `1.2 KB` `~/.config/tessel/settings.json` consumed by Warm Runs 1–3 (cleaned up afterward).
- **Observed Runs (`--wait-telemetry`):**
  - Run 1 (warm-up): `{"appInitMs":51.32,"windowCreatedMs":117.22,"windowShownMs":140.39,"timeToFirstFrameMs":166.02,"timeToFirstTelemetryMs":211.20}` (`wallMs=270 ms`)
  - Warm Run 1: `{"appInitMs":56.93,"windowCreatedMs":129.73,"windowShownMs":152.43,"timeToFirstFrameMs":177.53,"timeToFirstTelemetryMs":212.63}` (`wallMs=264 ms`)
  - Warm Run 2: `{"appInitMs":48.64,"windowCreatedMs":118.71,"windowShownMs":141.45,"timeToFirstFrameMs":166.29,"timeToFirstTelemetryMs":203.54}` (`wallMs=257 ms`)
  - Warm Run 3: `{"appInitMs":44.87,"windowCreatedMs":116.60,"windowShownMs":139.72,"timeToFirstFrameMs":165.34,"timeToFirstTelemetryMs":200.36}` (`wallMs=250 ms`)
- **Median Across 3 Warm Runs:**
  - `appInitMs`: **48.64 ms**
  - `windowCreatedMs`: **118.71 ms**
  - `windowShownMs`: **141.45 ms**
  - `timeToFirstFrameMs`: **166.29 ms** (budget `<= 250.00 ms` -> **PASS**, 33.5% headroom)
  - `timeToFirstTelemetryMs`: **203.54 ms** (budget `<= 325.00 ms` -> **PASS**, 37.4% headroom)
  - Process wall time (`exec` → exit): **257 ms** median (`250–264 ms`)

### Code & Packaging Audits (Windows, Linux & macOS)
- **Packaging (`scripts/package-linux.sh:81-82`, `scripts/package.ps1:124-125`):** Confirmed both scripts pass `PublishReadyToRun=true` and `PublishReadyToRunComposite=true` on self-contained Release builds.
- **Windows Source Audit:** Confirmed `LibreHardwareMonitorProvider` defaults to `eagerInitialize: false` and disables unused `IsMemoryEnabled`/`IsNetworkEnabled`; `NativeWindowsTelemetryProvider` keeps constructor sub-ms and uses single-pass `PerformanceCounterCategory.GetCategories()` in background warmup; `CompositeTelemetryProvider(progressiveHardwareInit: true)` streams fast native OS telemetry and forwards `HardwareSensorsReady` to `App.xaml.cs`; `ProcessTelemetryProvider` defers `GPU Engine` PDH; `WindowsTrayAndNotificationService` stays lazy (`IsMaterialized == false`); `SettingsStore` uses `AppSettingsJsonContext.Default.AppSettings`; and `MainWindow` uses empty `ModalOverlayHost` + `ScheduleIdleModalPrewarm` (`DispatcherPriority.ApplicationIdle`, cancelled on close).
- **macOS Source Audit:** Confirmed zero synchronous `Host.current().localizedName` calls remain on `@MainActor` (`WorkspaceViewModel.swift` uses `ProcessInfo.processInfo.hostName` initially, passes `localDeviceDisplayName` to `DeviceSelectorViewModel.updateInventory`, and refreshes friendly name asynchronously inside `Task.detached(priority: .utility)` in `startDeferredServices()`); `MacOsTelemetryProvider.init()` is non-blocking and defers topology/`tessel_ioreport_create()`/baseline priming to detached `.utility` `sample()`; `MainWindowView.swift:20` calls `StartupProfiler.markWindowCreated()` and line 136 calls `markWindowShown()`; `TesselMacApp.swift` defers services post-first-frame and supports `--benchmark-startup` / `=telemetry`. Stage 4 audit caught a Swift `private` access error in `macos/Tests/TesselAppTests/TesselAppTests.swift:963` (`localDash.latestSnapshot`), which was fixed by the Implementation Engineer to assert public `@Published` `localDash.cpuLoadText == TelemetryFormatter.unavailable` before `startDeferredServices(...)` and `!= TelemetryFormatter.unavailable` + `localDash.cpuName == fixture.snapshot.cpu.name` afterward (plus `windowCreatedMs`/`windowShownMs` assertions) and re-verified against `macos/Sources/TesselCore` & `TesselAppKit` declarations.

### Environment Constraints (Per `docs/SPEC_PROCESS.md` Stage 4 Protocol)
- This verification ran on a **headless Linux x86_64 VM** (no X11/Wayland compositor, no Windows WPF runtime/STA executor, no elevated PawnIO Windows host, and no macOS/Swift toolchain).
- Live Windows WPF STA tests (`tests/Tessel.App.Tests`), live elevated `Tessel.exe` startup/PawnIO checks, and live macOS Swift compilation/tests (`bash scripts/verify-macos.sh`) cannot execute directly on this host; Windows was verified via 10-project `-warnaserror` cross-compilation (`EnableWindowsTargeting=true`) + code audit, and macOS was statically symbol/concurrency-audited for `macos-15` CI execution. Live bare-metal Windows/macOS desktop runs remain CI/user-run on native hosts.

---

## 3. Verification Rubric

- [x] **1. OpenSpec Strict Validation & Governance**: `openspec validate --all --strict` exits `0`; new `startup-performance` spec and delta specs (`hardware-telemetry`, `testing-architecture`) define observable, testable `MUST` ceilings (`<= 250 ms` CI headless TTFR / `<= 325 ms` TTLT; `<= 350 ms` warm / `<= 400 ms` cold desktop TTFR; `<= 400 ms` Linux/macOS and `<= 600 ms` Windows fast OS TTLT) without dropping any existing living scenarios.
- [x] **2. Core Source-Generated JSON & Startup Instrumentation**: `AppSettingsJsonContext` round-trips full `AppSettings` with string enums and split-tree layout; `StartupProfiler` (C# & Swift) records monotonic milestones, parses `--benchmark-startup` variants, and formats compact JSON cleanly, verified by `tests/Tessel.Core.Tests/StartupOptimizationTests.cs`.
- [x] **3. Linux Startup Optimizations & Composite R2R Benchmark**: `LinuxTelemetryProvider` and `LinuxProcessTelemetryProvider` defer NVML/topology off constructors and sample asynchronously on `Task.Run`; `MainWindow` opens with zero materialized modals/MiniStrip and pre-warms all 5 hidden modals cleanly on idle; `LinuxTrayIconService` stays lazy when `MinimizeToTray == false`; `scripts/package-linux.sh` enables Composite ReadyToRun; and median-of-3 warm Linux Composite ReadyToRun benchmarks confirm `timeToFirstFrameMs <= 250 ms` and `timeToFirstTelemetryMs <= 325 ms`.
- [x] **4. Windows Startup Optimizations & Composite R2R Cross-Compile**: `LibreHardwareMonitorProvider` defers `Computer.Open()` and disables unused Memory/Network groups; `NativeWindowsTelemetryProvider` defers WMI/PDH to background warmup using single-pass `GetCategories()`; `CompositeTelemetryProvider` streams fast OS metrics then enriches on `HardwareSensorsReady`; `ProcessTelemetryProvider` and `WindowsTrayAndNotificationService` are lazy; `MainWindow` defers all 5 modals and supports idle pre-warming; `scripts/package.ps1` enables Composite ReadyToRun; and `dotnet build Tessel.sln -p:EnableWindowsTargeting=true -warnaserror` compiles all 10 projects with 0 warnings / 0 errors.
- [x] **5. macOS Startup Optimizations**: `MacOsTelemetryProvider` defers `tessel_ioreport_create()` and `primeBaselines()` off `@MainActor`; `WorkspaceViewModel` avoids synchronous `Host.current().localizedName` on `@MainActor` using fast `ProcessInfo.processInfo.hostName` + async detached friendly-name refresh inside `startDeferredServices()`; `TesselMacApp` & `MainWindowView` defer services until post-first-frame and support `--benchmark-startup`; and `TesselAppTests.swift` covers `StartupProfiler`, non-blocking provider init, and deferred workspace startup.
- [x] **6. Full Automated Verification Harness**: `bash scripts/verify-linux.sh` (Core tests, Linux Headless UI/telemetry/startup tests, Rust agent tests, OpenSpec strict validation, Spec Process Gate) and Windows cross-compile build exit `0` with honest environment reporting for non-runnable Windows STA/live exe and macOS Swift targets on this Linux host.

---

## 4. Sign-Off History

| Stage | Date / Timestamp (UTC) | Role | Outcome | Notes |
|---|---|---|---|---|
| Spec Submission | 2026-12-30 | Product / Architecture Lead | Submitted | Authored `startup-performance-budget` OpenSpec change locking empirically calibrated startup latency ceilings (`<= 250 ms` CI headless TTFR / `<= 325 ms` TTLT; `<= 350 ms` warm / `<= 400 ms` cold desktop TTFR; `<= 400–600 ms` TTLT), window-first non-blocking startup, lazy modals with operational idle pre-warming, lazy tray, source-generated JSON, async macOS hostname refresh, and Composite ReadyToRun packaging across Linux and Windows. |
| Independent Spec Review | 2026-12-30 | Independent Spec Reviewer (Stage 2 Reviewer Agent) | APPROVED | Verified strict OpenSpec validation (`16 passed, 0 failed`), explicit Out-of-Scope boundaries, zero-drop delta specs (`startup-performance`, `hardware-telemetry`, `testing-architecture`), empirical baseline & 4-tier Test Strategy in `design.md`, complete Stage 1–5 gate tasks, and full codebase grounding. Documented user-directed empirical pre-validation transparently and flagged two macOS Stage 3 follow-ups before Stage 4 verification (`DeviceSelectorViewModel.rebuildList()` line 470 still calling `Host.current().localizedName` on `@MainActor`, and unused `StartupProfiler.markWindowCreated()`). |
| Independent Verification | 2026-12-30 | Independent QA / Verification Engineer (Stage 4 Verifier Agent) | PASSED | Verified `bash scripts/verify-linux.sh` (`exit 0`: Core 374/374, Linux 20/20, OpenSpec 16/16, Spec Process Gate, Rust agent 5/5 + release clean), 10-project Windows cross-compile `-warnaserror` (`exit 0`, 0 warnings/0 errors), fresh 4-run Linux Composite ReadyToRun benchmark with live `~/.config/tessel/settings.json` + NVML (warm medians: `166.29 ms` TTFR `<= 250 ms`, `203.54 ms` TTLT `<= 325 ms`), Composite R2R packaging flags in `package-linux.sh` & `package.ps1`, and full Windows/Linux/macOS code audit (caught and verified fix for `private` `latestSnapshot` access in `TesselAppTests.swift`). Recorded honest headless Linux VM constraints for Windows STA/live exe and macOS Swift execution. |
| Archive & Sync | 2026-12-30 | Product / Architecture Lead | ARCHIVED | Archived `startup-performance-budget` to `openspec/changes/archive/2026-12-30-startup-performance-budget/`, synced living specs (`openspec/specs/startup-performance/spec.md`, `hardware-telemetry/spec.md`, `testing-architecture/spec.md`), and confirmed final `bash scripts/verify-linux.sh` + Windows cross-compile build exit `0`. |
