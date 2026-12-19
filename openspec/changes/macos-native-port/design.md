# Design: Native macOS Port and Cross-Platform Conformance Architecture

## Context

Tessel is currently a pure native Windows 11 desktop monitor (`src/Tessel.Core` + `src/Tessel.App`, C# / WPF / .NET 10) with strict spec governance (`openspec/`, `docs/SPEC_PROCESS.md`, `scripts/verify.ps1`). We are introducing a pure native macOS 13+ port (`macos/`, Swift / SwiftUI / AppKit + lightweight C sensor bridge) in the same monorepo while keeping the Windows WPF application completely native and untouched in UX/architecture.

Maintaining two native codebases requires mechanical parity enforcement—not manual memory—so visual styling, layout math, heatmap luminance/contrast, formatting, process filtering/sorting, and rolling history stay identical on Day 1 and on every future feature change.

## Goals / Non-Goals

### Goals
- Keep Windows (`src/`, `tests/`) and macOS (`macos/`) side by side in one monorepo governed by shared OpenSpec specs (`openspec/specs/`).
- Eliminate behavioral and visual drift using machine-readable `shared/` truth artifacts (`shared/design-tokens.json`, `shared/conformance-tests/*.json`, `shared/mock-snapshots/*.json`) executed identically by both `dotnet test` (C#) and `swift test` (Swift).
- Deliver a pure native macOS SwiftUI app with 1:1 visual and functional parity: Obsidian Telemetry theme, zero-scroll synchronous `BentoPackingLayout`, Luminous Intensity Heatmap ("Silicon Die" grid), unified `Thermals & Power` tile, `Full`/`Compact`/`Micro` density tiers, `MiniStrip` mode, `Cmd+P` Process Picker (`Option+Left/Right` sort cycle), `Enter` read-only Process Detail modal, `Cmd+T` Always-on-Top, `0.5s / 1s / 2s` cadence, and `~/Library/Application Support/Tessel/settings.json` persistence.
- Collect live macOS hardware and process telemetry **without requiring root privileges or kernel extensions**, degrading unavailable sensors safely to `nil` (`"—"`).
- Verify both platforms automatically via GitHub Actions (`.github/workflows/ci.yml`) on `windows-latest` and `macos-15` (Apple Silicon), and provide macOS `.app`/`.zip`/`.dmg` packaging (`scripts/package-macos.sh`).

### Non-Goals
- No Mac App Store (App Sandbox) target, no kernel extensions (KEXT / DriverKit), and no privileged helper daemon.
- No Apple Developer ID signing secrets committed to git (`scripts/package-macos.sh` defaults to ad-hoc signing with opt-in Developer ID env vars).
- No Avalonia migration or modification to Windows WPF visual behavior.

## Architectural Decisions

### Decision 1: Monorepo Layout & Shared Truth Pack (`shared/`)
Repository structure:
- `src/` & `tests/`: Existing Windows C# / WPF solution (`Tessel.sln`), plus new conformance & design-token validation tests in `tests/Tessel.Core.Tests` and `tests/Tessel.App.Tests`.
- `shared/`:
  - `shared/design-tokens.json`: Canonical palette hex values, severity colors & translucent fills, Silicon Die gradient stops & idle colors, thermal/load thresholds, tile density thresholds, and density padding/margin tables.
  - `shared/conformance-tests/`: Version-controlled JSON fixtures exported deterministically from `Tessel.Core`:
    - `bento-packing.json` (36+ viewport / NPU / `allowMiniStrip` cases covering `LeftAnchored`, `TopAnchored` wide & narrow, `HorizontalRibbon`, `MiniStrip`, and invalid/collapsed bounds)
    - `silicon-die-heatmap.json` (load curve `0..100`, out-of-range clamping, `null`, WCAG contrast >= 4.5, and `ComputeGrid` aspect/orphan cases)
    - `telemetry-formatter.json` (every formatter including `Percent`, `Temperature`, `Watts`, `GpuPower` shared APU vs discrete, `FrequencyMHz`, `Bytes`, `Megabytes`, `BytesPerSec`, `NetworkRate`, `Rpm`, `Uptime`, `CoreTooltipFormatter`)
    - `classifiers-and-layout.json` (`LayoutModeResolver`, `ThermalThresholdClassifier`, `TileDensityResolver`, `IntegratedGpuClassifier`, `AppSettings.NormalizeSamplingIntervalMs`)
    - `core-aggregator.json` (non-SMT, 2× SMT, hybrid asymmetric splits, per-core clocks/temps/SMU power averaging)
    - `process-query.json` (`CycleSort`, `IsDescendingByDefault`, `ColumnLabel`, `FilterAndSort` across all 6 sort columns and tie-breakers)
    - `history-store.json` (`RingBuffer` wrap-around/resize, `HistoryWindowCalculator`, `TelemetryHistoryStore` snapshot recording + cadence switch `1000 -> 500 -> 2000`)
    - `window-bounds.json` (`WindowBoundsClamper` centering, clamping, off-screen recovery, minimum bounds)
  - `shared/mock-snapshots/`: Deterministic JSON telemetry + process snapshots (`nominal-desktop.json`, `peak-npu-load.json`, `missing-sensors.json`, `apple-silicon-unified.json`) loadable by both apps and test suites.
- `macos/`: Standalone Swift Package (`Package.swift`, macOS 13.0+) containing:
  - `Sources/CTesselSensors`: Pure C/Objective-C low-level sensor & process shim.
  - `Sources/TesselCore`: Pure Swift domain models, protocols, packing solver, heatmap mapper, formatters, ring buffer, history store, process query engine, settings models, and mock snapshot loader (zero AppKit/SwiftUI/IOKit imports).
  - `Sources/TesselApp`: SwiftUI + AppKit application, `DashboardViewModel`, `ProcessPickerViewModel`, `ProcessDetailViewModel`, `BentoPackingLayout` (SwiftUI `Layout` protocol), `SparklineView` (`Canvas`), `CoreSpectrumView` (`Canvas`), `CoreMatrixView`, `BentoGridView`, `MiniStripView`, `ProcessPickerModal`, `ProcessDetailModal`, `TesselLogoMark`, `ObsidianTheme`, `SettingsStore`, `MacOsTelemetryProvider`, `MacOsProcessTelemetryProvider`, and `--mock-snapshot <name>` launcher.
  - `Tests/TesselCoreTests`: Swift Testing / XCTest suite verifying all `shared/design-tokens.json` and `shared/conformance-tests/*.json` fixtures plus Swift-native edge cases.
  - `Tests/TesselAppTests`: Headless Swift test suite covering `DashboardViewModel`, `ProcessPickerViewModel`, `ProcessDetailViewModel`, `SettingsStore` atomic persistence in temp directories, `shared/mock-snapshots/*.json` loading, and defensive non-root `MacOsTelemetryProvider` + `MacOsProcessTelemetryProvider` smoke execution.

### Decision 2: Runtime-Resolved (`dlopen`) Private Apple Silicon Telemetry in `CTesselSensors`
Rather than hard-linking private `.tbd` stubs (which break across Xcode/SDK versions and fail on CI images), `CTesselSensors` uses:
1. **Standard Public Frameworks (linked directly)**: `Foundation` / `CoreFoundation`, `IOKit` (`IOAccelerator`, `IOBlockStorageDriver`, `IOPowerSources`, `AppleSmartBattery`, `AppleSMC` user client), Mach (`host_processor_info`, `host_statistics64`, `mach_timebase_info`), `sysctlbyname`, `getifaddrs`, and `libproc` (`proc_listallpids`, `proc_pidinfo`, `proc_pid_rusage`).
2. **Dynamic `dlopen` / `dlsym` Resolution (graceful runtime fallback)**:
   - `/usr/lib/libIOReport.dylib`: Dynamically resolves `IOReportCopyChannelsInGroup`, `IOReportMergeChannels`, `IOReportCreateSubscription`, `IOReportCreateSamples`, `IOReportCreateSamplesDelta`, `IOReportIterate`, `IOReportSimpleGetIntegerValue`, `IOReportStateGetCount`, `IOReportStateGetInTransitions`, `IOReportStateGetDutyCycle`, `IOReportChannelGetGroup`, `IOReportChannelGetSubGroup`, `IOReportChannelGetChannelName`, `IOReportChannelGetUnitLabel` to extract Apple Silicon CPU/GPU/ANE/DRAM energy (Watts) and active P/E/GPU residency frequencies without root!
   - `IOKit` `IOHIDEventSystemClient` (`IOHIDEventSystemClientCreate`, `IOHIDEventSystemClientSetMatching`, `IOHIDEventSystemClientCopyServices`, `IOHIDServiceClientCopyProperty`, `IOHIDServiceClientCopyEvent`, `IOHIDEventGetFloatValue`): Dynamically resolves thermal die/GPU/NAND/battery temperature sensors on Apple Silicon without root.
   - Read-only `AppleSMC` `IOServiceOpen` (`SMCReadKey`): Reads fan count/RPM (`FNum`, `F0Ac`...), total system power (`PSTR`), and Intel/Apple Silicon thermal fallback keys safely without root.
   - If any symbol, service, or channel is unavailable (e.g., inside a virtualized Apple Silicon GitHub Actions runner or on fanless hardware), the C bridge returns cleanly with `has_* = false` / `NAN`, and `TesselApp` maps unavailable metrics to `nil` (`"—"`).

### Decision 3: Apple Silicon Semantic Alignment Without Breaking Cross-Platform Contracts
- **P-Core / E-Core Labeling & No-SMT**: When `PhysicalCoreCount == LogicalThreadCount` (Apple Silicon), `CoreAggregator` preserves 1:1 physical core samples; `MacOsTelemetryProvider` attaches P-core (`P0..Pn`) and E-core (`E0..Em`) labels using `hw.perflevel0.physicalcpu` / `hw.perflevel1.physicalcpu` when available, while `CoreAggregator` conformance behavior stays 100% identical to Windows (`C0..Cn`).
- **Unified Memory**: On Apple Silicon, `IOAccelerator` `PerformanceStatistics` exposes `In use system memory` and `Alloc system memory`, mapped cleanly into `GpuTelemetry.SharedMemoryUsedMB` / `VramUsedMB` while `IntegratedGpuClassifier` recognizes `Apple M*` / `Apple GPU` strings alongside AMD/Intel integrated GPUs (only flagging `IsSharedPackagePower = true` when independent GPU watts are `nil` while CPU package watts are active).
- **ANE / NPU**: When `IOReport` exposes an active ANE energy channel (`ANE` / `ANE0`) on Apple Silicon, `NpuTelemetry.IsAvailable` is set to `true` (`Name: "Apple Neural Engine"`), deriving normalized utilization from observed ANE watts against conservative SoC peak thermal envelope (or exposing `nil` % when inactive/unavailable on VMs).
- **Unprivileged `libproc` Degradation**: `MacOsProcessTelemetryProvider` enumerates all PIDs via `proc_listallpids`, reads basic BSD info (`proc_pidinfo(PROC_PIDTBSDINFO)`) and detailed task/rusage info (`PROC_PIDTASKALLINFO`, `proc_pid_rusage(RUSAGE_INFO_V4)`), reads optional per-PID GPU accumulated time from `IOAccelerator` `AppUsage` IORegistry dictionaries, validates `(pid, createTimeUtc)` against PID reuse, and degrades restricted root/system process metrics cleanly to `0` or `nil` without failing.

### Decision 4: Native SwiftUI Layout & Ergonomics Matching Windows Pixel-for-Pixel
- **`BentoPackingLayout` (`SwiftUI.Layout`)**: Directly invokes `BentoGridPackingSolver.solve(viewportWidth:viewportHeight:includeNpu:allowMiniStrip:)` during `sizeThatFits` / `placeSubviews`—giving synchronous 1:1 resize tracking with zero scrollbars, zero overlap, and zero orphan holes, passing each tile's resolved `TileDensityTier` via SwiftUI environment/container wrapper.
- **`SparklineView` & `CoreSpectrumView` (`SwiftUI.Canvas`)**: Lightweight GPU-accelerated vector drawing preserving horizontal time alignment across `nil` gaps, matching `SparklineControl.cs` and `CoreSpectrumControl.cs`.
- **macOS Chrome & Shortcuts**:
  - Frameless dark Obsidian window (`NSWindow.StyleMask` with `.fullSizeContentView`, hidden titlebar background, standard top-left traffic lights inside the 32pt Obsidian titlebar, subtle 1pt hairline border).
  - Always-on-Top toggles `NSWindow.level = .floating` vs `.normal` (`Cmd+T`).
  - Shortcuts: `Cmd+P` (Process Picker), `Cmd+T` (Always-on-Top), `Cmd+W` / `Esc` (close active modal), `Option+Left` / `Option+Right` (cycle Process Picker sort column), `Up` / `Down` / `Enter` (navigate and inspect process).
  - Settings persist atomically via temp-file replace to `~/Library/Application Support/Tessel/settings.json` (never `~/.local/share`).

### Decision 5: Dual-Platform Governance & CI
- Update `openspec/config.yaml` and `docs/SPEC_PROCESS.md` to reflect Windows + macOS dual-platform native governance and shared conformance truth pack updates.
- Add `scripts/verify-macos.sh` (runs `swift build` and `swift test` in `macos/` with strict checks) and `scripts/package-macos.sh` (builds release binary, generates `AppIcon.icns`, packages `Tessel.app`, `Tessel-macOS.zip`, and `Tessel-macOS.dmg`).
- Add `.github/workflows/ci.yml` with two required jobs:
  - `windows-verify` on `windows-latest`: executes `powershell -ExecutionPolicy Bypass -File scripts/verify.ps1`.
  - `macos-verify` on `macos-15` (Apple Silicon): executes `bash scripts/verify-macos.sh` and `bash scripts/package-macos.sh --output-dir dist-macos` and verifies generated bundle artifacts.

## Risks / Trade-offs

- **Risk: Virtualized GitHub Actions `macos-15` runner lacks physical SMC / IOReport / battery sensors.**
  - *Mitigation:* `CTesselSensors` dynamically resolves private symbols and wraps every IOKit/SMC/IOReport/IOHID lookup defensively so missing hardware degrades cleanly to `nil` (`"—"`). `TesselAppTests` asserts non-crashing smoke execution on VMs while verifying full sensor formatting and UI behavior via deterministic injected providers and `shared/mock-snapshots/*.json`. Bare-metal live sensor verification is documented honestly per `docs/SPEC_PROCESS.md`.
- **Risk: Floating-point rounding differences between C# `Math.Round` (banker's rounding / `MidpointRounding.ToEven`) and Swift `rounded()` (away-from-zero).**
  - *Mitigation:* Implement explicit `rounded(.toNearestOrEven)` in Swift `SiliconDieHeatmapMapper` and `TelemetryFormatter` so sRGB channel quantization and formatted integer rounding match C# identically across every conformance vector!
- **Risk: SwiftUI keyboard shortcut routing while TextField has focus in `ProcessPickerModal`.**
  - *Mitigation:* Install a lightweight local `NSEvent.addLocalMonitorForEvents(matching: .keyDown)` in `TesselApp` (torn down cleanly on window close) to reliably intercept `Cmd+P`, `Cmd+T`, `Cmd+W`, `Esc`, `Option+Left/Right`, `Up/Down`, and `Enter` even while the search `TextField` holds first responder.

## Test Strategy & Design Decisions

### Tier 1 — Shared Truth Pack & Windows Core (`tests/Tessel.Core.Tests`, `net10.0`)
- Existing 300+ unit tests remain intact.
- Add `SharedConformanceTests.cs` reading `shared/design-tokens.json`, `shared/conformance-tests/*.json`, and `shared/mock-snapshots/*.json` directly from repo root and asserting exact agreement with `Tessel.Core` (packing, heatmap RGB/luminance/contrast/grid, formatters, classifiers, aggregator, process query, history store, window bounds).

### Tier 2 — Windows STA WPF & Design Token Parity (`tests/Tessel.App.Tests`, `net10.0-windows10.0.19041.0`)
- Existing STA WPF tests remain intact.
- Add `DesignTokensAndMockSnapshotsTests.cs` validating `ObsidianTheme.xaml` and `ObsidianBrushes` against `shared/design-tokens.json` and verifying `MainWindow` / `DashboardViewModel` render all `shared/mock-snapshots/*.json` fixtures cleanly with zero scrollbars and expected 6-tile vs 7-tile packing.

### Tier 3 — macOS Swift Core & Shared Conformance (`macos/Tests/TesselCoreTests`)
- Headless `swift test` suite loading the exact same `shared/design-tokens.json` and `shared/conformance-tests/*.json` files and asserting 100% identical outputs to C# `Tessel.Core` (exact dispositions, tile rectangles within `1e-6`, exact RGB triples, exact formatted strings, exact PID sort orders, exact ring buffer history arrays, exact clamped bounds).

### Tier 4 — macOS Swift App, ViewModel, Persistence & Live Provider Smoke (`macos/Tests/TesselAppTests`)
- Headless `swift test` suite verifying:
  - `DashboardViewModel`, `ProcessPickerViewModel`, `ProcessDetailViewModel` using injected mock protocols (`TelemetryProviding`, `ProcessTelemetryProviding`, `SettingsStoring`), covering cadence switches, Always-on-Top, Physical/Logical toggling, 6-tile vs 7-tile NPU packing, shared APU labels, adaptive core tooltips, and modal state transitions (`Cmd+P` / `Option+Left/Right` / `Enter` / `EXITED` / `Esc` / `Cmd+W`).
  - `SettingsStore` atomic persistence, clamping, and corrupt-JSON recovery inside isolated temporary directories (never touching real `~/Library/Application Support`).
  - `MockSnapshotLoader` deserializing all `shared/mock-snapshots/*.json` fixtures cleanly.
  - Non-root defensive smoke sampling of live `MacOsTelemetryProvider` and `MacOsProcessTelemetryProvider` on the macOS runner without throwing or crashing.

### Tier 5 — Dual-Platform CI & Independent Verification Gate
- GitHub Actions (`.github/workflows/ci.yml`) runs both `scripts/verify.ps1` (`windows-latest`) and `scripts/verify-macos.sh` + `scripts/package-macos.sh` (`macos-15` Apple Silicon).
- Per `docs/SPEC_PROCESS.md`, non-elevated Windows shell constraints (`Elevated=False`) and virtualized macOS CI VM hardware constraints (no physical SMC/battery/IOReport sensors) are documented honestly in `docs/spec-reviews/macos-native-port.md` without fabricating bare-metal sensor measurements.
