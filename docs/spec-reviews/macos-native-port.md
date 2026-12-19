# Spec Review & Verification Record: `macos-native-port`

- **Change ID:** `macos-native-port`
- **Spec Author:** Product / Architecture Lead
- **Spec Reviewer:** Independent Spec Reviewer (Stage 2 Reviewer Agent)
- **Spec Review Status:** APPROVED
- **Implementers:** Implementation & Test Engineer
- **Independent Verifier:** Pending Independent QA / Verification
- **Verification Status:** PENDING
- **Windows Verification:** PENDING
- **macOS Verification:** PENDING
- **Archive Status:** ACTIVE

---

## 1. Independent Spec Review Gate (Stage 2)

> Audit `openspec/changes/macos-native-port/{proposal.md, design.md, specs/, tasks.md}` and confirm `npx.cmd -y @fission-ai/openspec validate --all --strict` passes before recording `Spec Review Status: APPROVED`.

### Spec Review Notes
- **2026-12-19 (Stage 2 Independent Spec Review — `APPROVED`):**
  - **OpenSpec Strict Validation:** `$env:OPENSPEC_TELEMETRY = "0"; npx.cmd -y @fission-ai/openspec validate --all --strict` passed (`7 passed, 0 failed`: `change/macos-native-port` plus all 6 living specs) and single-change validation `openspec validate macos-native-port --strict` passed (`exit 0`).
  - **Scope & Proposal Audit:** `proposal.md` states the dual-platform parity motivation clearly and defines 6 explicit `## Out of Scope` boundaries (no Mac App Store App Sandbox build, no committed Apple Developer ID/notarization secrets, no macOS KEXT/DriverKit or privileged helper daemon, strictly read-only Process Detail in v1, no Linux port or Avalonia rewrite, no Intel Mac MSR kernel drivers).
  - **Delta Spec Fidelity & Zero Silent Scenario Drops:** Audited all 5 MODIFIED delta specs (`hardware-telemetry`, `process-palette`, `responsive-dashboard`, `spec-governance`, `testing-architecture`) line-by-line against `openspec/specs/` plus both ADDED capability specs (`cross-platform-conformance`, `macos-platform`), confirming zero silent scenario drops, zero contradictions with `windows-packaging`, and clean separation of shared contracts from platform-specific mechanics (Windows elevated PawnIO / `Ctrl+` / `%LocalAppData%` / `Tessel.ico` vs macOS unprivileged Mach+IOKit+`dlopen` / `Cmd+`+`Option+` / `~/Library/Application Support` / `AppIcon.icns`). Every requirement uses concrete, observable `MUST` + `WHEN`/`THEN` scenarios.
  - **Architecture, Constraints & Test Strategy (`design.md`):** Documents 5 architectural decisions, 3 explicit risk mitigations (virtualized `macos-15` missing physical sensors, C#/Swift rounding parity, `NSEvent` local monitor for SwiftUI modal shortcuts while `TextField` has focus), and a comprehensive 5-tier `## Test Strategy & Design Decisions` section honoring DI seams (`ITelemetryProvider`/`TelemetryProviding`, `IProcessTelemetryProvider`/`ProcessTelemetryProviding`, `ISettingsStore`/`SettingsStoring`) and honest non-elevated Windows / virtualized macOS CI hardware reporting per `docs/SPEC_PROCESS.md`.
  - **Process & Gate Tasks (`tasks.md`):** Contains sequential Stage 1–5 gate tasks (`1.1`, `1.2`, paired implementation + automated test tasks `2.1`–`6.2`, Independent Verification Gate `7.1`, and Stage 5 Archive + final local `scripts/verify.ps1` and dual-platform CI confirmation `7.2`), aligned 1:1 with the 6-item Verification Rubric in this review record.
  - **Non-Blocking Implementation Notes:**
    1. **C# vs Swift Rounding & Formatting Parity (`TelemetryFormatter`, `SiliconDieHeatmapMapper`):** In .NET 10, `Math.Round(double)` (`LinearToSrgbChannel`, `Temperature`, `Rpm`) uses `MidpointRounding.ToEven`, whereas .NET numeric format strings (`F0`, `0`, `0.0`, `0.00` in `Percent`, `Watts`, `FrequencyMHz`, `Bytes`, `Megabytes`, `BytesPerSec`, `NetworkRate`) use `MidpointRounding.AwayFromZero`—while Swift `String(format:)` / `printf` defaults to round-half-to-even. Match each method's exact rounding mode in Swift, handle `-0.0` identically, and use `en_US_POSIX` comma thousands grouping (`1,850 RPM`) in `Rpm`.
    2. **Ordinal Case-Insensitive Sort Parity (`ProcessQueryEngine`):** C# `FilterAndSort` uses `StringComparer.OrdinalIgnoreCase` (case-folded code-unit comparison, not ICU locale collation); implement Swift name sorting with ordinal case-insensitive comparison rather than `localizedCaseInsensitiveCompare` to match `shared/conformance-tests/process-query.json` exactly.
    3. **`IntegratedGpuClassifier` Cross-Platform Sync (`ApuTelemetryHelpers.cs`):** Current `src/Tessel.Core/ApuTelemetryHelpers.cs` only matches AMD and Intel integrated patterns; add the non-breaking Apple Silicon pattern (`Apple M*` / `Apple GPU`) described in `design.md` Decision 3 to both C# `Tessel.Core` and Swift `TesselCore` so `classifiers-and-layout.json` tests Apple Silicon strings identically on both platforms without affecting Windows GPUs.
    4. **Design Token Alpha Disambiguation (`ObsidianTheme.xaml` vs `ObsidianBrushes`):** `ObsidianTheme.xaml` uses alpha `0x24` for translucent fill brushes (`NominalFillBrush`/`WarmFillBrush`/`HotFillBrush`), whereas `ObsidianBrushes` (`DashboardConverters.cs`) uses `0x28` for `NominalFill`/`WarmFill`/`HotFill` and `0x20` for `UnknownFill`. Represent these explicitly in `shared/design-tokens.json` (and distinguish `#RRGGBB` + alpha vs WPF `#AARRGGBB`) so Windows and macOS design-token validation tests stay unambiguous.
    5. **Apple Silicon `arm64` `dlopen`/`dlsym` ABI & Mach Memory Safety (`CTesselSensors`):** Cast every dynamically resolved symbol to its exact non-variadic C prototype (notably `IOHIDEventGetFloatValue` returns `double` / `IOHIDFloat` on 64-bit macOS, not `float`), always call `vm_deallocate(mach_task_self(), ...)` on the buffer returned by `host_processor_info`, and release IOKit/CF handles deterministically on every tick.
    6. **Headless CI `AppIcon.icns` Rendering (`scripts/package-macos.sh`):** Rasterize `src/Tessel.App/Assets/Tessel.svg`'s `32×32` vector geometry into `.iconset` PNGs via headless-safe CoreGraphics/Swift drawing (or `rsvg-convert`) before `iconutil -c icns`, rather than relying on `qlmanage` which can fail without a WindowServer on CI runners.
    7. **SwiftPM `TesselAppTests` Target Linking:** Use `@main` (never `main.swift`) on the `TesselApp` entry point—or expose UI/ViewModel/Provider types via a testable library target—so `TesselAppTests` links cleanly on `macos-15` without duplicate `_main` symbols.
  - **Decision:** Zero blocking gaps. `Spec Review Status: APPROVED` recorded; Stage 3 implementation tasks (`2.1`–`6.2`) are unlocked.

---

## 2. Automated Verification Evidence (Stage 3 / Stage 4)

- Pending implementation and verification runs.

---

## 3. Verification Rubric

- [ ] **1. Dual-Platform Spec Architecture & Governance**: `openspec/config.yaml`, `docs/SPEC_PROCESS.md`, and all delta specs cleanly separate shared behavior from platform-specific rules while preserving existing Windows requirements (`openspec validate --all --strict` passes).
- [ ] **2. Shared Truth Pack (`shared/`) & Windows Parity Tests**: `shared/design-tokens.json`, `shared/conformance-tests/*.json`, and `shared/mock-snapshots/*.json` exist and pass both `tests/Tessel.Core.Tests` and `tests/Tessel.App.Tests` alongside existing Windows tests (`scripts/verify.ps1` exits `0` with `0` warnings).
- [ ] **3. macOS Swift Core & Conformance Parity**: `macos/Sources/TesselCore` builds cleanly and `TesselCoreTests` passes 100% of `shared/design-tokens.json` and `shared/conformance-tests/*.json` on Apple Silicon (`macos-15`).
- [ ] **4. macOS SwiftUI Views, Modals, Persistence & Mock Mode**: `TesselApp` implements Obsidian Telemetry, `BentoPackingLayout`, `SiliconDieHeatmap`, `SparklineView`, `CoreSpectrumView`, `ProcessPickerModal`, `ProcessDetailModal`, native macOS shortcuts (`Cmd+P`/`Cmd+T`/`Cmd+W`/`Option+Left/Right`/`Esc`), `~/Library/Application Support/Tessel/settings.json` persistence, and `--mock-snapshot <name>` mode, verified via `TesselAppTests`.
- [ ] **5. Unprivileged macOS Telemetry (`CTesselSensors`) & Defensive Degradation**: `CTesselSensors`, `MacOsTelemetryProvider`, and `MacOsProcessTelemetryProvider` build with standard public Xcode SDKs (runtime `dlopen` for private Apple Silicon channels) and pass non-root smoke tests on `macos-15` without crashing when VM hardware sensors are absent.
- [ ] **6. macOS Verification, Packaging & Dual-Platform CI**: `scripts/verify-macos.sh`, `scripts/package-macos.sh` (producing `Tessel.app` with `AppIcon.icns`, `Tessel-macOS.zip`, `Tessel-macOS.dmg`), and `.github/workflows/ci.yml` (`windows-latest` + `macos-15`) all succeed green on GitHub Actions, with non-elevated Windows / virtualized macOS CI hardware limits documented honestly.

---

## 4. Sign-Off History

| Stage | Date / Timestamp (UTC) | Role | Outcome | Notes |
|---|---|---|---|---|
| Spec Submission | 2026-12-18 | Product / Architecture Lead | Submitted | Created OpenSpec change `macos-native-port` with dual-platform specs, shared conformance architecture, and native Swift/SwiftUI macOS design. |
| Independent Spec Review | 2026-12-19T03:36:47Z | Independent Spec Reviewer (Stage 2 Reviewer Agent) | APPROVED | Zero blocking gaps; `openspec validate --all --strict` (`7/7`), 5 MODIFIED delta-vs-living spec audits, 2 ADDED capability specs, `design.md` test strategy, `tasks.md` gates, and codebase alignment verified with 7 non-blocking implementation notes. |
