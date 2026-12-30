# testing-architecture Delta Specification

## MODIFIED Requirements

### Requirement: Pure Headless Core Domain Test Suite
All pure domain logic in `src/Tessel.Core` (C#) and `macos/Sources/TesselCore` (Swift) MUST be covered by deterministic headless unit tests (`tests/Tessel.Core.Tests` and `macos/Tests/TesselCoreTests`) plus shared JSON conformance vectors (`shared/conformance-tests/*.json` and `shared/design-tokens.json`) with zero UI or hardware driver dependencies.

#### Scenario: Core unit tests execute in a non-elevated CLI shell
- **WHEN** `dotnet test tests/Tessel.Core.Tests` runs on Windows/Linux and `swift test` runs on macOS without Administrator/root elevation or a display session
- **THEN** both domain suites execute deterministically and pass without skipping or hardware dependencies, verifying `100%` viewport coverage (full and custom tile subsets), zero overlap, zero orphan holes, strictly monotonic heatmap luminance with `>= 4.5:1` contrast, `Full`/`Compact`/`Micro` density thresholds, Command Palette fuzzy/MRU search, shortcut parsing/conflict resolution, notification cooldown evaluation, GitHub Release SemVer & `SHA256SUMS.txt` verification, and 100% of `shared/conformance-tests/*.json` and `shared/design-tokens.json`

### Requirement: Non-Elevated STA WPF and ViewModel Test Suite
The solution MUST include an automated STA WPF test suite (`tests/Tessel.App.Tests`) running without elevation or interactive dialogs to verify live dynamic themes, zero-scroll synchronous layout, Silicon Die toggling, Thermals & Power rendering, pressable `TESSEL` titlebar menu, Command Palette, 6-tab Settings modal, keyboard navigation, branding, and isolated settings migration.

#### Scenario: Zero-scroll layout, Silicon Die, and modal workflows are tested without elevation
- **WHEN** `tests/Tessel.App.Tests` instantiates `MainWindow`, `BentoGridView`, `MiniStripView`, `CoreMatrixControl`, `CommandPaletteModal`, `SettingsModal`, and process/device modals using injected test doubles across wide (`LeftAnchored`), square/tall (`TopAnchored`), short-wide (`HorizontalRibbon`), and narrow (`MiniStrip`) viewports with both `6`-tile and `7`-tile NPU configurations
- **THEN** all views measure and arrange with zero vertical or horizontal scrollbars, zero tile overlap, zero viewport overflow, responsive `Physical`/`Logical` and `Full`/`Compact`/`Micro` transitions, live theme/accent switching, `Ctrl+Shift+P` Command Palette execution, `Ctrl+,` 6-tab Settings live-apply, `Ctrl+T`/`0.5s`/`1s`/`2s` switching, and deterministic `Ctrl+P`/`Alt+Left`/`Alt+Right`/`Enter`/`Esc`/`Ctrl+W` modal flows

#### Scenario: Tessel branding, 6-frame icon, dynamic titlebar chrome, and isolated settings migration are verified
- **WHEN** `tests/Tessel.App.Tests` inspects `MainWindow`, `Tessel.ico`, and `SettingsStore` inside isolated temp directories across wide, narrow non-MiniStrip, and MiniStrip widths
- **THEN** `MainWindow` shows `Title == "Tessel"`, the pressable top-left `TESSEL` dropdown menu button (`TesselLogoMark` + `"TESSEL"` collapsing wordmark text in `MiniStrip` while keeping the logo clickable) with `Minimize`, `Maximize`, and `Close` visible and unclipped inside window bounds across all widths down to `240px`, `Tessel.ico` contains valid `16/24/32/48/64/256` icon frames, and `SettingsStore` verifies one-time non-destructive legacy fallback and backward-compatible schema migration without touching real user `%LocalAppData%` files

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
