# testing-architecture Specification

## Purpose

Defines the three-tier automated and independent verification architecture, dependency-injection boundaries, and deterministic non-elevated test execution guarantees for Tessel.

## Requirements

### Requirement: Pure Headless Core Domain Test Suite
All pure domain logic in `src/Tessel.Core` (C#) and `macos/Sources/TesselCore` (Swift) MUST be covered by deterministic headless unit tests (`tests/Tessel.Core.Tests` and `macos/Tests/TesselCoreTests`) plus shared JSON conformance vectors (`shared/conformance-tests/*.json` and `shared/design-tokens.json`) with zero UI or hardware driver dependencies.

#### Scenario: Core unit tests execute in a non-elevated CLI shell
- **WHEN** `dotnet test tests/Tessel.Core.Tests` runs on Windows/Linux and `swift test` runs on macOS without Administrator/root elevation or a display session
- **THEN** both domain suites execute deterministically and pass without skipping or hardware dependencies, verifying `100%` viewport coverage (full and custom tile subsets), zero overlap, zero orphan holes, strictly monotonic heatmap luminance with `>= 4.5:1` contrast, `Full`/`Compact`/`Micro` density thresholds, Command Palette fuzzy/MRU search, shortcut parsing/conflict resolution, notification cooldown evaluation, GitHub Release SemVer & `SHA256SUMS.txt` verification, and 100% of `shared/conformance-tests/*.json` and `shared/design-tokens.json`

### Requirement: Non-Elevated STA WPF and ViewModel Test Suite
The solution MUST include an automated STA WPF test suite (`tests/Tessel.App.Tests`) running without elevation or interactive dialogs to verify live dynamic themes, zero-scroll synchronous layout, Silicon Die toggling, Thermals & Power rendering, pressable `TESSEL` titlebar menu, Command Palette, 6-tab Settings modal (including custom Obsidian interactive control styles), keyboard navigation, branding, and isolated settings migration.

#### Scenario: Zero-scroll layout, Silicon Die, and modal workflows are tested without elevation
- **WHEN** `tests/Tessel.App.Tests` instantiates `MainWindow`, `BentoGridView`, `MiniStripView`, `CoreMatrixControl`, `CommandPaletteModal`, `SettingsModal`, and process/device modals using injected test doubles across wide (`LeftAnchored`), square/tall (`TopAnchored`), short-wide (`HorizontalRibbon`), and narrow (`MiniStrip`) viewports with both `6`-tile and `7`-tile NPU configurations
- **THEN** all views measure and arrange with zero vertical or horizontal scrollbars, zero tile overlap, zero viewport overflow, responsive `Physical`/`Logical` and `Full`/`Compact`/`Micro` transitions, live theme/accent switching, `Ctrl+Shift+P` Command Palette execution, `Ctrl+,` 6-tab Settings live-apply, `Ctrl+T`/`0.5s`/`1s`/`2s` switching, and deterministic `Ctrl+P`/`Alt+Left`/`Alt+Right`/`Enter`/`Esc`/`Ctrl+W` modal flows

#### Scenario: Tessel branding, 6-frame icon, dynamic titlebar chrome, and isolated settings migration are verified
- **WHEN** `tests/Tessel.App.Tests` inspects `MainWindow`, `Tessel.ico`, and `SettingsStore` inside isolated temp directories across wide, narrow non-MiniStrip, and MiniStrip widths
- **THEN** `MainWindow` shows `Title == "Tessel"`, the pressable top-left `TESSEL` dropdown menu button (`TesselLogoMark` + `"TESSEL"` collapsing wordmark text in `MiniStrip` while keeping the logo clickable) with `Minimize`, `Maximize`, and `Close` visible and unclipped inside window bounds across all widths down to `240px`, `Tessel.ico` contains valid `16/24/32/48/64/256` icon frames, and `SettingsStore` verifies one-time non-destructive legacy fallback and backward-compatible schema migration without touching real user `%LocalAppData%` files

#### Scenario: Settings modal control styles and zero legacy checkboxes are verified
- **WHEN** `tests/Tessel.App.Tests` inspects `ObsidianTheme.xaml` and the instantiated `SettingsModal` control tree
- **THEN** `ObsidianTheme.xaml` exposes `ObsidianToggleSwitchStyle`, `ObsidianToggleChipStyle`, and `SettingsGroupCardStyle`, `SettingsModal` contains zero `CheckBox` elements, all 12 boolean switch controls use `ObsidianToggleSwitchStyle`, all 7 tile-visibility controls use `ObsidianToggleChipStyle`, and all Settings `TextBox` inputs use `ObsidianTextBoxStyle`

### Requirement: Dependency Injection Seams for Testability
Dashboard, workspace, remote networking, customization, notification, startup, tray, updater, and lifecycle components MUST accept injected abstractions (`ITelemetryProvider`, `IProcessTelemetryProvider`, `ISettingsStore`, `IRemoteAgentClient`, `IDeviceDiscoveryService`, `ICredentialStore`, `INotificationService`, `IStartupRegistrationService`, `ITrayIconService`, `IAppUpdateService`, `IAppLifecycleService` and Swift equivalents) and suppress background loops in tests.

#### Scenario: Test doubles simulate unavailable sensors and dynamic NPU visibility
- **WHEN** an automated test injects a stub telemetry provider emitting `null` sensors or toggling NPU availability
- **THEN** the UI and ViewModels render `"—"` fallbacks and update `6`-tile vs `7`-tile NPU packing deterministically without touching live kernel drivers

#### Scenario: Test doubles simulate remote discovery, pairing, and disconnect recovery
- **WHEN** an automated test injects stub `IDeviceDiscoveryService`, `ICredentialStore`, and `IRemoteAgentClient` implementations
- **THEN** multi-pane workspace tests verify `Ctrl+N` / `Cmd+N` filtering, inline pairing, `Ctrl+P` / `Cmd+P` focused-pane scoping, `Alt+Arrows` / `Alt+Shift+Arrows` / `Alt+=` / `Ctrl+E` / `Ctrl+W` flows, and `RECONNECTING` state recovery deterministically without requiring LAN multicast or external servers

#### Scenario: Test doubles isolate OS notifications, startup tasks, tray icons, updates, and restarts
- **WHEN** an automated test injects stub notification, startup, tray, update, and lifecycle services
- **THEN** tests verify thermal/disconnect/update notification dispatch & cooldown, Launch-on-Startup registration calls, Close-to-Tray vs explicit Quit behavior, SHA-256 checksum match/mismatch rejection, and Restart Tessel invocation deterministically without touching live OS APIs or external network hosts

### Requirement: Defensive Non-Elevated Telemetry Provider Smoke Verification
Windows, macOS, and Linux hardware and process telemetry providers MUST support defensive unprivileged smoke execution inside `tests/Tessel.App.Tests`, `macos/Tests/TesselAppTests`, and `tests/Tessel.Linux.Tests`, degrading restricted or missing sensors to `null`/`nil` without throwing unhandled exceptions.

#### Scenario: Providers are sampled under a non-elevated session
- **WHEN** `tests/Tessel.App.Tests` invokes Windows providers under `Elevated=False`, `macos/Tests/TesselAppTests` invokes macOS providers unprivileged, or `tests/Tessel.Linux.Tests` invokes `LinuxTelemetryProvider` and `LinuxProcessTelemetryProvider` unprivileged (both against synthetic `/proc`/`/sys` fixtures and live host `/proc` on Linux)
- **THEN** each provider completes and returns `null`/`nil` or partial metrics cleanly without crashing the test host

### Requirement: Documented Test Decisions and Live Verification Rubric
Every OpenSpec change MUST document its testing tiers, isolation seams, and verification constraints in `design.md` (`## Test Strategy & Design Decisions`) and provide an executable live verification rubric in `docs/spec-reviews/<change-id>.md`.

#### Scenario: Independent verifier audits automated and live verification evidence
- **WHEN** the Independent Verification Engineer runs `scripts/verify.ps1` and evaluates the rubric for `Tessel.exe` (and installer packages when applicable)
- **THEN** every hardware telemetry panel, Silicon Die heatmap, zero-scroll dynamic packing regime, unified Thermals & Power tile, persistence behavior, keyboard process workflow, and branding/packaging check is audited against explicit pass/fail criteria with honest environment status recorded

### Requirement: Headless Agent Loopback and Linux Agent Verification Suite
The repository MUST provide automated TLS 1.3 loopback tests verifying `tessel-wire/1` handshake, TOFU fingerprint pinning, constant-time token authentication, telemetry streaming, and on-demand read-only process streaming, plus `scripts/verify-linux-agent.sh` running Rust build, CBOR conformance, TLS loopback, and non-root `/proc`/`sysfs` smoke tests for `agent/linux`.

#### Scenario: Linux agent verification script runs on Ubuntu CI without root
- **WHEN** `bash scripts/verify-linux-agent.sh` executes on a standard non-root Linux host or `ubuntu-latest` CI runner
- **THEN** `cargo test` validates 100% of `shared/conformance-tests/remote-protocol.json`, passes async TLS 1.3 loopback authentication/streaming/error tests, completes live `/proc` telemetry and process smoke checks with safe `None` degradation for absent sensors, and builds the Linux `tessel-agent` binary with zero warnings

### Requirement: Headless Linux Avalonia UI, Telemetry, and Verification Suite (`tests/Tessel.Linux.Tests`)
The solution MUST include an automated Linux test suite (`tests/Tessel.Linux.Tests`) powered by `Avalonia.Headless.XUnit` running without root privileges or a display server to verify Linux Avalonia UI layout, themes, modals (including custom Obsidian Settings control styling), multi-pane workspace workflows, branding, synthetic and live `/proc`/`/sys` telemetry, and Linux XDG/credential/updater platform services, executed deterministically by `scripts/verify-linux.sh`.

#### Scenario: Linux desktop UI, telemetry, and service tests run headlessly in CI
- **WHEN** `bash scripts/verify-linux.sh` runs on Ubuntu/Linux (or `dotnet test tests/Tessel.Linux.Tests` runs on Windows/Linux) without an active X11/Wayland compositor
- **THEN** `Avalonia.Headless.XUnit` verifies zero-scroll `BentoPackingPanel` and `MainWindow` across `LeftAnchored`, `TopAnchored`, `HorizontalRibbon`, and `MiniStrip` (`240×320`) with `6`/`7`-tile and custom tile subsets, custom Skia controls, pressable `TESSEL` titlebar menu, live 4-theme / 5-accent switching, `Ctrl+Shift+P` Command Palette, 6-tab `SettingsModal`, `Ctrl+N` Device Selector, `Ctrl+P` Process Picker/Detail, synthetic & live Linux `/proc`/`/sys` telemetry, and Linux platform services with zero errors and zero warnings

#### Scenario: Linux Settings modal enforces modern Obsidian toggle controls and visual parity
- **WHEN** `tests/Tessel.Linux.Tests` renders `SettingsModal` across all tabs and theme/accent combinations in `Avalonia.Headless.XUnit`
- **THEN** the test asserts zero `CheckBox` controls exist in `SettingsModal`, verifies all 12 `ToggleButton.obsidianSwitch` controls match `ObsidianControlTokens` track dimensions (`34×18`) and all 7 `ToggleButton.obsidianChip` tile toggles update `SettingsViewModel` and respect the `>= 1` visible-tile guard, and confirms live theme/accent changes update rendered switch and chip brushes with zero layout-cycle warnings

### Requirement: Startup Performance Structural and Benchmark Regression Guards
Automated test suites across `tests/Tessel.Core.Tests`, `tests/Tessel.Linux.Tests`, `tests/Tessel.App.Tests`, and `macos/Tests/TesselAppTests` MUST enforce deterministic structural, security, packaging, and interactive-latency regression guards for startup, lazy views/tabs, frozen brushes, direct PDH, `<= 50 ms` `Ctrl+P`, `asInvoker` binary hygiene, `TesselSensorService` Named Pipe security, and single-instance wake.

#### Scenario: Structural startup regression tests execute in CI verification suites
- **WHEN** `bash scripts/verify-linux.sh`, `scripts/verify.ps1`, or `bash scripts/verify-macos.sh` runs automated tests across Core, Linux Headless, Windows STA, and macOS suites
- **THEN** automated tests confirm `AppSettingsJsonContext` round-trips full settings with string enums, `StartupProfiler` parses `--benchmark-startup` variants and formats valid JSON, `MainWindow` instantiates zero modals, zero `MiniStripView` (outside `MiniStrip`), zero eager `TesselMenuPopup` items, and zero tray icons at initial paint and pre-warms all 5 hidden modals cleanly on idle, `SettingsModal` lazily materializes only the active tab on Windows and Linux, `ObsidianTheme.xaml` freezes all brushes and `ThemeManager` swaps a single detached dictionary, `app.manifest` uses `asInvoker` and Windows projects target `net10.0-windows` without `UseWindowsForms`, telemetry providers contain zero `GetCategories()`/`Exists("GPU Engine")` Perflib scans and return first `SampleProcessesAsync()` in `<= 50 ms`, `LocalSensorPipeServer` enforces `PIPE_REJECT_REMOTE_CLIENTS` and rejects mutating/oversized commands, `SingleInstanceCoordinator` wakes an existing instance in `<= 50 ms` while bypassing `--benchmark-startup`/`--mock-snapshot`, a `1,200 ms` delayed telemetry provider cannot delay Linux headless first frame past `500 ms`, and `scripts/package-linux.sh` and `scripts/package.ps1` enforce their documented ReadyToRun and binary-hygiene packaging flags
