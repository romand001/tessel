# Tasks: Startup Performance Optimization & Regression Budget Governance

## 1. Stage 1 & Stage 2 — Spec Submission & Independent Spec Review Gate

- [x] 1.1 Author OpenSpec change `startup-performance-budget` (`proposal.md`, `design.md` with `## Test Strategy & Design Decisions`, new `startup-performance` spec + modified `hardware-telemetry` and `testing-architecture` delta specs, `tasks.md`), initialize `docs/spec-reviews/startup-performance-budget.md` with `PENDING` statuses and Verification Rubric, and confirm `openspec validate --all --strict` exits `0`.
- [x] 1.2 Obtain Independent Spec Review sign-off (`Spec Review Status: APPROVED` in `docs/spec-reviews/startup-performance-budget.md`) from an Independent Spec Reviewer distinct from the Spec Author.

## 2. Stage 3A — Core Startup Infrastructure & Shared Deferred Lifecycle

- [x] 2.1 Add source-generated `AppSettingsJsonContext` (`src/Tessel.Core/AppSettingsJsonContext.cs`, `PaneWorkspaceEngine.cs`) and zero-allocation monotonic `StartupProfiler` + `--benchmark-startup` CLI parsing (`src/Tessel.Core/StartupProfiler.cs`, `macos/Sources/TesselCore/StartupProfiler.swift`), plus `WorkspaceViewModel.StartDeferredServices(...)` in `src/Tessel.App.Shared/ViewModels/WorkspaceViewModel.cs`.

## 3. Stage 3B — Cross-Platform Startup Optimizations & Composite ReadyToRun Packaging

- [x] 3.1 Linux (`src/Tessel.Linux.Telemetry`, `src/Tessel.Linux.App`, `scripts/package-linux.sh`): Defer NVML & CPU topology off constructors, run `SampleAsync` / process sampling off-thread, use `/proc/loadavg` fast thread count and `hwmon` file enumeration, switch settings/credentials to `AppSettingsJsonContext`, lazy-instantiate 5 modals + `MiniStripView` with operational idle pre-warming (`ScheduleIdleModalPrewarm`), make `LinuxTrayIconService` lazy with cached `WindowIcon`, wire window-first `App.axaml.cs` + `--benchmark-startup`, and enable Composite ReadyToRun in `scripts/package-linux.sh`.
- [x] 3.2 Windows (`src/Tessel.Windows.Telemetry`, `src/Tessel.App`, `scripts/package.ps1`): Defer `LibreHardwareMonitorProvider` (`Computer.Open()`), `NativeWindowsTelemetryProvider` (WMI + single-pass `GetCategories()` PDH), and `ProcessTelemetryProvider` (`GPU Engine` PDH) off constructors; disable unused LHM Memory/Network groups; add progressive `CompositeTelemetryProvider` + `HardwareSensorsReady` enrichment; make `WindowsTrayAndNotificationService` lazy; switch `SettingsStore` to `AppSettingsJsonContext`; lazy-instantiate 5 modals with operational idle pre-warming; wire `ContentRendered` window-first `App.xaml.cs` + `--benchmark-startup`; and enable Composite ReadyToRun in `scripts/package.ps1`.
- [x] 3.3 macOS (`macos/Sources/TesselMacTelemetry`, `macos/Sources/TesselAppKit`, `macos/Sources/TesselApp`): Defer `tessel_ioreport_create()` and `primeBaselines()` off `@MainActor`, replace blocking `Host.current().localizedName` on `@MainActor` with non-blocking `ProcessInfo.processInfo.hostName` + async background friendly-name refresh inside `startDeferredServices()`, and wire post-first-frame startup + `--benchmark-startup`.

## 4. Stage 3C — Automated Structural & Benchmark Startup Regression Tests

- [x] 4.1 Add automated startup tests in `tests/Tessel.Core.Tests/StartupOptimizationTests.cs`, `tests/Tessel.Linux.Tests/StartupPerformanceTests.cs`, `tests/Tessel.App.Tests/StartupPerformanceTests.cs`, and `macos/Tests/TesselAppTests/TesselAppTests.swift` covering source-gen JSON, `StartupProfiler`, zero eager modals/tray, idle modal pre-warming, non-blocking constructors/slow-telemetry first frame, and Composite ReadyToRun packaging flags.
- [x] 4.2 Run `bash scripts/verify-linux.sh`, `dotnet build Tessel.sln -p:EnableWindowsTargeting=true -warnaserror`, and Linux Composite ReadyToRun median-of-3 startup benchmarks confirming `timeToFirstFrameMs <= 250 ms` and `timeToFirstTelemetryMs <= 325 ms`.

## 5. Stage 4 & Stage 5 — Independent Verification Gate, Archive & Final Checks

- [x] 5.1 Complete Independent Verification Gate (`Verification Status: PASSED` in `docs/spec-reviews/startup-performance-budget.md`) auditing all verification suites, cross-platform builds, Composite ReadyToRun benchmark evidence, and Verification Rubric items with honest environment reporting.
- [x] 5.2 Reconcile all checkboxes, archive `startup-performance-budget` cleanly into `openspec/changes/archive/` syncing delta specs into `openspec/specs/`, update `Archive Status: ARCHIVED`, and run final `bash scripts/verify-linux.sh` and Windows cross-compile build confirming exit `0`.
