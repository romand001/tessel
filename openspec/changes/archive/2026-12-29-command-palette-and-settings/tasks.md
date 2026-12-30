# Tasks: Command Palette, Settings Modal, Titlebar Menu, and Full Customization

## 1. Stage 1 & Stage 2 — Spec Submission & Independent Spec Review Gate

- [x] 1.1 Author OpenSpec change `command-palette-and-settings` (`proposal.md`, `design.md`, 2 ADDED + 3 MODIFIED capability specs, `tasks.md`), initialize `docs/spec-reviews/command-palette-and-settings.md` with `PENDING` statuses and Verification Rubric, and confirm `openspec validate --all --strict` exits `0`.
- [x] 1.2 Obtain Independent Spec Review sign-off (`Spec Review Status: APPROVED` in `docs/spec-reviews/command-palette-and-settings.md`) from an Independent Spec Reviewer distinct from the Spec Author before starting implementation tasks.

## 2. Stage 3A — Shared Truth Pack & Cross-Platform Core Engines (`shared/`, `Tessel.Core`, `TesselCore`)

- [x] 2.1 Extend `shared/design-tokens.json` with 4 theme presets (`obsidianDark`, `midnightSlate`, `daylightLight`, `highContrast`) and 5 accent presets (`cyan`, `indigo`, `emerald`, `amber`, `rose`), and add golden conformance fixtures `shared/conformance-tests/command-palette.json`, `shared/conformance-tests/shortcuts-and-settings.json`, and `shared/conformance-tests/notifications-and-updates.json`.
- [x] 2.2 Implement extended `AppSettings`, `ThemeCatalog`, `CommandPaletteEngine`, `ShortcutCatalog`, `NotificationEvaluator`, `ReleaseUpdateEvaluator`, custom unit formatting (`TelemetryFormatter`), configurable history windows (`TelemetryHistoryStore`), custom severity thresholds (`ThermalThresholdClassifier`), tile-visibility packing (`BentoGridPackingSolver.SolveVisible`), and new DI service interfaces in `src/Tessel.Core` (C#) and verify 100% pass rate in `tests/Tessel.Core.Tests`.
- [x] 2.3 Implement exact parity core models, engines, and protocols in `macos/Sources/TesselCore` (Swift) and wire all 3 new conformance fixtures + unit tests into `macos/Tests/TesselCoreTests`.

## 3. Stage 3B — Windows WPF UI, Platform Services & Tests (`src/Tessel.App`, `tests/Tessel.App.Tests`)

- [x] 3.1 Convert `ObsidianTheme.xaml` and WPF views to `DynamicResource` brushes and add `ThemeManager` supporting live theme/accent/UI scale/sparkline-fill/heatmap-glow switching without restart.
- [x] 3.2 Implement Windows platform services (`WindowsTrayAndNotificationService`, `WindowsStartupRegistrationService`, `GitHubReleaseUpdateService` with strict `SHA256SUMS.txt` verification, `WindowsAppLifecycleService`) and wire `SettingsStore` backward-compatible normalization + `DashboardViewModel`/`WorkspaceViewModel` customization, notification evaluation, pause/resume polling, and live shortcut dispatch.
- [x] 3.3 Replace inline titlebar controls in `MainWindow.xaml` with the pressable top-left `TESSEL` dropdown menu button, implement `CommandPaletteModal` (`Ctrl+Shift+P`) and 6-tab left-rail `SettingsModal` (`Ctrl+,`), and wire Close-to-Tray vs explicit Quit behavior.
- [x] 3.4 Update and expand `tests/Tessel.App.Tests` to cover the pressable `TESSEL` titlebar menu, live dynamic theming, Command Palette, 6-tab Settings live-apply, custom shortcuts, notification cooldown, Close-to-Tray, and SHA-256 update verification, confirming zero warnings via `dotnet build -p:EnableWindowsTargeting=true -warnaserror`.

## 4. Stage 3C — macOS SwiftUI UI, Platform Services & Tests (`macos/Sources/TesselAppKit`, `macos/Sources/TesselApp`, `macos/Tests/TesselAppTests`)

- [x] 4.1 Make `ObsidianTheme` reactive via `ThemeManager` (4 themes, 5 accents, UI scale, sparkline fill, heatmap glow) and update `SettingsStore.swift` for backward-compatible persistence of all new `AppSettings` fields.
- [x] 4.2 Implement macOS platform services (`MacTrayService` with `NSStatusItem`, `MacNotificationService` with guarded `UNUserNotificationCenter`, `MacStartupRegistrationService` with `LaunchAgents` plist, `GitHubReleaseUpdateService` with strict `SHA256SUMS.txt` verification and `.dmg` launch, `MacAppLifecycleService`) and wire `DashboardViewModel`/`WorkspaceViewModel` customization, notifications, pause/resume, and custom `NSEvent` shortcut dispatch.
- [x] 4.3 Replace inline titlebar controls in `MainWindowView.swift` with the pressable top-left `TESSEL` dropdown menu button, implement `CommandPaletteModal` (`⌘⇧P`) and 6-tab left-rail `SettingsModal` (`⌘,`), wire Close-to-Tray (`NSWindowDelegate`) vs explicit Quit, and update `TesselMacApp.swift` Menu Bar items.
- [x] 4.4 Update `scripts/verify-macos.sh` to verify the new shared conformance fixtures and expand `macos/Tests/TesselAppTests` covering `CommandPalette`, 6-tab `Settings`, `ThemeManager`, custom shortcuts, notifications, updater SHA-256 checks, and backward-compatible `SettingsStore`.

## 5. Stage 4 & Stage 5 — Independent Verification Gate, Sync & Final Checks

- [x] 5.1 Complete Independent Verification Gate (`Verification Status: PASSED` in `docs/spec-reviews/command-palette-and-settings.md`) auditing all automated tests, builds, OpenSpec validation, and rubric items with honest environment constraint reporting.
- [x] 5.2 Reconcile all checkboxes, sync/archive `command-palette-and-settings` cleanly per `docs/SPEC_PROCESS.md`, and run final verification checks confirming exit `0`.
