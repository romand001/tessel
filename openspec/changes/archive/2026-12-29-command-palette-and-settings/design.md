# Design: Command Palette, Settings Modal, Titlebar Menu, and Full Customization

## Context

Tessel is a dual-platform native hardware and multi-pane monitor (Windows 10/11 C#/WPF + macOS 13+ Swift/SwiftUI) synchronized via `shared/design-tokens.json` and `shared/conformance-tests/*.json`. Currently:
- `AppSettings` persists only window bounds, `AlwaysOnTop`, `SamplingIntervalMs`, `CoreDisplayMode`, `SavedRemoteDevices`, and `WorkspaceLayout`.
- `MainWindow.xaml` and `MainWindowView.swift` place cadence pills, `Devices`, `Processes`, and `PIN` directly on the 32px/32pt titlebar.
- `ObsidianTheme.xaml` uses `{StaticResource ...}` brushes and `ObsidianTheme.swift` uses static `Color` constants, preventing live theme/accent switching.
- `TelemetryFormatter` hardcodes `°C` and decimal `bits/s` network rates; `TelemetryHistoryStore` hardcodes a `60s` window; `ThermalThresholdClassifier` hardcodes `70°C/85°C` and `70%/90%`; `BentoGridPackingSolver` packs a fixed set of `6` or `7` tiles.
- Keyboard shortcuts are hardcoded inside `MainWindow.xaml.cs` and `MainWindowView.swift`.

## Goals / Non-Goals

### Goals
- Keep all pure business logic (fuzzy command matching + MRU ordering, shortcut parsing/normalization/conflict detection, theme & accent token catalog, notification trigger & cooldown evaluation, GitHub Release SemVer matching + `SHA256SUMS.txt` parsing, custom unit formatting, configurable history windows, custom severity thresholds, and dynamic tile-visibility packing) identically implemented in `src/Tessel.Core` (C#) and `macos/Sources/TesselCore` (Swift), validated by `shared/conformance-tests/*.json`.
- Replace inline titlebar controls with a clean pressable `TESSEL` top-left dropdown menu on both Windows and macOS.
- Deliver an instant-apply, zero-restart Settings modal (6 vertical tabs on the left) and a fast fuzzy-searchable Command Palette (`Ctrl+Shift+P` / `⌘⇧P`).
- Support real OS-level ergonomics cleanly and safely: Windows Task Scheduler elevated startup / macOS `LaunchAgent`, Windows `NotifyIcon` / macOS `NSStatusItem` tray + Close-to-Tray behavior, OS-native notifications, SHA-256-verified in-app GitHub Release download & installer/DMG launch, and clean app restart.

### Non-Goals
- No third-party UI libraries, webviews, or external NuGet/SwiftPM packages.
- No silent/unattended self-replacing auto-updater (always explicit download, SHA-256 verification against `SHA256SUMS.txt`, and interactive installer/DMG launch).
- No in-app overlay toast banner system (OS native notifications only).
- No breaking changes to existing `settings.json` files or `tessel-wire/1` protocol compatibility.

## Key Architectural Decisions

### 1. Backward-Compatible `AppSettings` Schema & Instant Live-Apply
Extend `AppSettings` in both C# (`src/Tessel.Core/AppSettings.cs`) and Swift (`macos/Sources/TesselCore/AppSettings.swift`) with defaulted, backward-compatible properties (using `decodeIfPresent` in Swift and safe normalization in `SettingsStore` on both platforms so existing `settings.json` and legacy Windows `TaskMan` files migrate seamlessly):
- **General**: `RestoreWorkspaceLayout` (`bool`, default `true`), `LaunchOnStartup` (`bool`, default `false`), `MinimizeToTray` (`bool`, default `false`).
- **Appearance**: `ThemeId` (`ThemePresetId`: `ObsidianDark` [default], `MidnightSlate`, `DaylightLight`, `HighContrast`), `AccentId` (`AccentPresetId`: `Cyan` [default], `Indigo`, `Emerald`, `Amber`, `Rose`), `UiScale` (`UiScalePreset`: `Compact` `0.90`, `Standard` `1.00` [default], `Comfortable` `1.10`), `ShowSparklineFill` (`bool`, default `true`), `ShowHeatmapGlow` (`bool`, default `true`).
- **Telemetry**: `TemperatureUnit` (`TemperatureUnit`: `Celsius` [default], `Fahrenheit`), `NetworkUnit` (`NetworkUnit`: `BitsPerSecond` [default], `BytesPerSecond`), `HistoryWindowSeconds` (`int`, normalized to `30`, `60` [default], `120`, `300`), `WarmTempC` (`double`, default `70.0`), `HotTempC` (`double`, default `85.0`), `WarmLoadPercent` (`double`, default `70.0`), `HotLoadPercent` (`double`, default `90.0`), `HiddenTiles` (`List<DashboardTileId>` / `[DashboardTileId]`, normalized so at least 1 core tile always remains visible).
- **Notifications**: `NotificationsEnabled` (`bool`, default `false`), `NotificationCooldownSeconds` (`int`, default `60`, clamped `[10, 3600]`), `NotifyOnThermalAlert` (`bool`, default `true`), `ThermalAlertTempC` (`double`, default `85.0`, clamped `[40.0, 115.0]`), `NotifyOnRemoteDisconnect` (`bool`, default `true`), `NotifyOnAppUpdate` (`bool`, default `true`).
- **Shortcuts**: `CustomShortcuts` (`Dictionary<string, string>` mapping `CommandId` → normalized chord string such as `"Primary+Shift+P"`, `"Alt+Left"`, or `""` for unbound).
- **Updates**: `AutoCheckUpdates` (`bool`, default `true`), `IncludePrereleases` (`bool`, default `false`).
- **Command Palette**: `RecentCommandIds` (`List<string>`, capped at `10` entries for MRU ranking).

Every change in `SettingsViewModel` mutates the active `AppSettings` immediately, updates live runtime state (theme brushes, formatters, history ring-buffer capacity, tile visibility, startup registration, tray visibility, shortcut table), and calls `ISettingsStore.Save(...)` atomically.

### 2. Shared Theme & Accent Catalog + Live Dynamic Theming
- Extend `shared/design-tokens.json` with `themes` (`obsidianDark`, `midnightSlate`, `daylightLight`, `highContrast`) and `accents` (`cyan`, `indigo`, `emerald`, `amber`, `rose`) while preserving all existing top-level keys (`palette`, `severity`, `thresholds`, `siliconDieHeatmap`, etc.) unchanged so existing conformance tests remain 100% green.
- **C# (`ThemeCatalog`) & Swift (`ThemeCatalog`)**: Resolve any `(ThemePresetId, AccentPresetId)` pair into a concrete `ResolvedThemePalette` (canvas, cardSurface, secondarySurface, elevatedSurface, hairlineBorder, activeBorder, primaryText, secondaryText, mutedText, modalScrim, accent, accentFill, severityWarm, severityHot, secondaryAccent, emeraldAccent, isLightTheme).
- **Windows WPF**: Update `ObsidianTheme.xaml` and XAML views (`MainWindow`, `BentoGridView`, `MiniStripView`, `DeviceSelectorModal`, `ProcessPickerModal`, `ProcessDetailModal`, `WorkspacePaneHost`, and new modals) to resolve palette/accent brushes via `{DynamicResource ...}` (keeping `{StaticResource ...}` fallback-compatible resource keys identical in name). `ThemeManager.Apply(ResourceDictionary, ResolvedThemePalette)` swaps frozen `SolidColorBrush` instances in `Application.Current.Resources` (and window resources when running isolated in STA tests) in-place with zero restart.
- **macOS SwiftUI**: Make `ThemeManager` an `@MainActor ObservableObject` holding the active `ResolvedThemePalette`, `UiScalePreset`, `showSparklineFill`, and `showHeatmapGlow`, updating `ObsidianTheme` computed colors dynamically and switching `.preferredColorScheme(theme.isLightTheme ? .light : .dark)`.

### 3. Pressable Top-Left `TESSEL` Titlebar Dropdown Menu
- Replace the inline cadence pill, `Devices`, `Processes`, and `PIN` controls on the 32px/32pt titlebar with a single pressable `TESSEL` button on the top-left (positioned after macOS traffic lights on macOS; collapsing the `"TESSEL"` text in Mini-Strip `< 380px` while keeping the `16×16` `TesselLogoMark` button pressable).
- Clicking the `TESSEL` button opens a themed dropdown menu exposing:
  - Command Palette (`Ctrl+Shift+P` / `⌘⇧P`)
  - Settings (`Ctrl+,` / `⌘,`)
  - Separator
  - Devices (`Ctrl+N` / `⌘N`)
  - Processes (`Ctrl+P` / `⌘P`)
  - Always on Top checkbox (`Ctrl+T` / `⌘T`)
  - Sampling Cadence submenu / radio items (`0.5s`, `1s`, `2s`)
  - Separator
  - Check for Updates
  - Restart Tessel
  - Quit Tessel
- Every menu item reads its live formatted shortcut label from `ShortcutCatalog` so custom user remappings appear automatically.

### 4. Command Palette (`CommandPaletteEngine`) & Shortcut Engine (`ShortcutCatalog`)
- **Command Catalog**: Canonical list of 30+ commands across 4 UI categories (`Settings & App`, `Navigation & Tools`, `Workspace & Panes`, `Telemetry & Display`) defined identically in C# and Swift with stable kebab-case `CommandId`s (e.g., `app.open-settings`, `settings.tab-general`, `app.toggle-always-on-top`, `app.check-updates`, `app.restart`, `app.quit`, `nav.open-devices`, `nav.open-processes`, `nav.refresh-sensors`, `nav.copy-snapshot`, `nav.open-settings-folder`, `pane.toggle-maximize`, `pane.close`, `pane.reset-single`, `window.reset-bounds`, `pane.focus-left/right/up/down`, `telemetry.cadence-500/1000/2000`, `telemetry.toggle-cores`, `telemetry.toggle-temp-unit`, `telemetry.clear-history`, `telemetry.toggle-pause`, `theme.obsidian-dark/midnight-slate/daylight-light/high-contrast`).
- **Fuzzy Search + MRU Ranking**: Deterministic scoring function in `TesselCore`:
  - Empty query: commands in `RecentCommandIds` appear first in MRU order, followed by remaining commands in canonical order.
  - Non-empty query: case-insensitive subsequence / word-boundary / prefix / substring scoring across `Title`, `Category`, and `Keywords`, returning deterministic ranked matches.
- **Shortcut Engine (`ShortcutChord` & `ShortcutCatalog`)**:
  - Canonical serialized format uses platform-neutral `Primary` (`Ctrl` on Windows, `⌘` on macOS), `Alt` (`Alt` / `⌥`), `Shift` (`Shift` / `⇧`), plus canonical key token (`A`–`Z`, `0`–`9`, `F1`–`F12`, `Comma`, `Plus`, `Minus`, `Left`, `Right`, `Up`, `Down`, `Space`, `Enter`, `Escape`).
  - Default bindings preserve all existing shortcuts (`Primary+N`, `Primary+P`, `Primary+T`, `Primary+E`, `Primary+W`, `Alt+Left/Right/Up/Down`, `Alt+Shift+Left/Right/Up/Down`, `Alt+Plus`, `Alt+Minus`) and add `Primary+Shift+P` (`app.open-command-palette`) and `Primary+Comma` (`app.open-settings`).
  - Conflict detection (`FindConflict(commandId, chord)`) prevents silent duplicate bindings and lets the UI either warn or offer reassigning cleanly.
  - On recording in Settings → Shortcuts: pressing `Escape` cancels recording without closing the Settings modal; pressing `Backspace`/`Delete` unbinds the command; pressing any valid chord with modifier (or F-key) checks conflicts and saves immediately.

### 5. Configurable Telemetry Units, History Window, Thresholds & Tile Visibility
- **`TelemetryFormatter`**: Keep existing zero-argument signatures intact for backward compatibility and conformance tests, and add overloads accepting `TemperatureUnit` (`°C` vs `°F = C * 9/5 + 32`) and `NetworkUnit` (`BitsPerSecond` vs `BytesPerSecond` using binary `B/s`, `KB/s`, `MB/s`, `GB/s`).
- **`TelemetryHistoryStore`**: Support configurable window durations (`30s`, `60s`, `120s`, `300s`) alongside cadence (`500ms`, `1000ms`, `2000ms`) via `ResizeForWindow(int historyWindowSeconds, int samplingIntervalMs)`.
- **`ThermalThresholdClassifier`**: Keep default constants (`70°C/85°C`, `70%/90%`) and add `ClassifyTemperature(double? tempC, double warmC, double hotC)` and `ClassifyLoad(double? percent, double warmPct, double hotPct)` overloads.
- **`BentoGridPackingSolver`**: Keep existing `Solve(w, h, includeNpu, allowMiniStrip)` untouched for full 6/7-tile golden conformance, and add `SolveVisible(w, h, IReadOnlyCollection<DashboardTileId> visibleTiles, bool allowMiniStrip)` that deterministically packs any non-empty subset of tiles (`1..7`) with 100% viewport coverage, zero overlap, and zero orphan holes (using the exact canonical solver whenever all 6 or 7 tiles are visible).

### 6. OS-Native Notifications, Tray/Menu Bar, Launch on Startup, Updater & Restart
- **Notifications (`NotificationEvaluator` in Core + OS adapters)**:
  - Pure `NotificationEvaluator` tracks per-rule cooldown timestamps (`DateTimeOffset` / `Date`), evaluates:
    1. **Thermal**: CPU package temp or GPU temp `>= ThermalAlertTempC` (with hysteresis / cooldown).
    2. **Remote Disconnect**: transition of a remote pane from `Connected` to `Reconnecting`/`Disconnected`/`AuthFailed`/`CertificateMismatch`.
    3. **App Update**: newer release discovered during auto-check or manual check.
  - **Windows Adapter (`WindowsTrayAndNotificationService`)**: Uses `System.Windows.Forms.NotifyIcon` (via `<UseWindowsForms>true</UseWindowsForms>` with WinForms/Drawing implicit usings excluded to keep WPF namespaces clean) with Tessel's embedded `Tessel.ico`, context menu (`Show Tessel`, `Command Palette`, `Settings`, `Always on Top`, `Restart`, `Quit`), and `NotifyIcon.ShowBalloonTip(...)` for reliable native Windows notifications in both installed and portable EXE modes without MSIX/AUMID crashes.
  - **macOS Adapter (`MacTrayService` + `MacNotificationService`)**: Uses `NSStatusBar.system.statusItem` with Tessel icon and menu (`Show Tessel`, `Command Palette`, `Settings`, `Always on Top`, `Restart`, `Quit`), and `UNUserNotificationCenter` (guarded by `Bundle.main.bundleIdentifier != nil` so headless `swift test` never crashes).
- **Close-to-Tray Lifecycle**:
  - When `MinimizeToTray == true`, clicking window Close (`✕`) cancels the close and hides the window to the system tray / menu bar while keeping telemetry & notification monitoring alive. Explicit `Quit Tessel` (from Tray menu, `TESSEL` menu, or Command Palette) sets an `isExplicitQuit` flag and terminates cleanly.
- **Launch on Startup**:
  - **Windows (`WindowsStartupRegistrationService`)**: Creates/removes a Windows Scheduled Task (`\TesselAutoStart`) via `schtasks.exe` with `/RL HIGHEST /SC ONLOGON` so elevated Tessel starts cleanly on logon without failing silently under `HKCU\...\Run`.
  - **macOS (`MacStartupRegistrationService`)**: Writes/removes `~/Library/LaunchAgents/com.tessel.desktop.plist` pointing to the running app bundle/executable.
- **GitHub Release Updater (`ReleaseUpdateEvaluator` in Core + HTTP Downloader)**:
  - Queries `https://api.github.com/repos/romand001/tessel/releases/latest` (or `/releases` when `IncludePrereleases == true`), parses tag version, compares SemVer cleanly (`0.2.0 < 0.3.0`, prerelease precedence), selects the exact platform asset (`Tessel-v{VER}-Windows-x64-Setup.exe` on Windows; `Tessel-v{VER}-macOS-arm64.dmg` on macOS) and `SHA256SUMS.txt`.
  - On user click ("Download & Install"), downloads both `SHA256SUMS.txt` and the target installer/DMG to a dedicated temp directory with progress reporting, computes the downloaded file's SHA-256 hash, **aborts and deletes the file if checksum does not match**, and launches the verified installer (`Process.Start` with `UseShellExecute = true` on Windows; `open <dmg>` / `NSWorkspace.shared.open` on macOS).
- **Restart Tessel (`IAppLifecycleService`)**:
  - Saves settings & bounds, spawns a fresh instance of the current executable/bundle, and exits cleanly.

## Risks / Trade-offs

- **WPF `{StaticResource}` → `{DynamicResource}` sweep**: Missing a single `{StaticResource}` on a theme brush leaves stale colors in Daylight Light or High Contrast themes. *Mitigation*: Audit every `.xaml` file in `src/Tessel.App` and add an STA test that switches through all 4 themes and 5 accents and verifies root/card brushes update dynamically.
- **Existing titlebar tests**: Removing inline `Devices`/`Processes`/`PIN`/cadence buttons from the titlebar supersedes earlier assertions that checked those inline titlebar buttons. *Mitigation*: Update the delta spec (`responsive-dashboard`) and migrate titlebar STA tests to verify the new pressable `TESSEL` dropdown menu, its Mini-Strip collapse to compact logo button, and unclipped caption buttons at all widths down to `240px`.
- **WinForms `NotifyIcon` / macOS `UNUserNotificationCenter` in headless CI tests**: OS tray icons, scheduled tasks, and notification APIs must never touch live OS state during unit/STA tests. *Mitigation*: Isolate all OS adapters behind DI interfaces with in-memory/recording test doubles injected in all automated tests.
- **Local Linux verification boundary**: This Linux workstation has `.NET 10 SDK` (able to run `Tessel.Core.Tests` and cross-compile `Tessel.App`/`Tessel.App.Tests` with `-p:EnableWindowsTargeting=true -warnaserror`) and `Node 22` (`openspec validate`), while Windows STA execution (`Tessel.App.Tests`) and Swift compilation/testing (`scripts/verify-macos.sh`) require Windows/macOS runners (or GitHub Actions CI).

## Test Strategy & Design Decisions

1. **Tier 1 — Shared Truth Pack & Conformance (`shared/`, `Tessel.Core.Tests`, `TesselCoreTests`)**:
   - Extend `shared/design-tokens.json` with all 4 theme palettes + 5 accent presets and verify parity in both C# and Swift tests.
   - Add 3 golden conformance fixtures:
     - `shared/conformance-tests/command-palette.json`: fuzzy search ranking, category/keyword matching, empty-query MRU ordering, and tie-breaking.
     - `shared/conformance-tests/shortcuts-and-settings.json`: chord parsing, Windows/macOS formatting (`Primary` → `Ctrl` / `⌘`), conflict detection, tile-visibility subset packing (`1..7` tiles covering 100% viewport with zero overlap), `°F` / `bytes/s` formatting, and custom thermal/load threshold classification.
     - `shared/conformance-tests/notifications-and-updates.json`: SemVer comparison (stable & prerelease), `SHA256SUMS.txt` parsing & checksum matching, platform release asset selection, and notification rule triggering + cooldown suppression.
2. **Tier 2 — Headless Core & ViewModel Unit Tests (`tests/Tessel.Core.Tests`, `tests/Tessel.App.Tests`, `macos/Tests/TesselAppTests`)**:
   - Inject test doubles for `INotificationService`, `IStartupRegistrationService`, `ITrayIconService`, `IAppUpdateService`, `IAppLifecycleService`, `ISettingsStore`, `ITelemetryProvider`, and `IProcessTelemetryProvider` (and Swift equivalents) so zero real OS notifications, scheduled tasks, LaunchAgents, tray icons, HTTP calls, or process restarts occur during tests.
   - Verify instant-apply persistence round-trips, backward-compatible loading of legacy `settings.json` lacking new fields, shortcut recording/conflict/unbind/reset, Command Palette execution of all command categories, Settings tab switching, Close-to-Tray vs explicit Quit behavior, and Updater SHA-256 mismatch rejection.
3. **Tier 3 — Windows STA WPF & macOS UI Smoke Verification**:
   - Windows STA tests verify `MainWindow` pressable `TESSEL` dropdown menu at `1240px`, `460px`, and `240px` (`MiniStrip`), `CommandPaletteModal` (`Ctrl+Shift+P`), `SettingsModal` (`Ctrl+,` + all 6 left vertical tabs), live `DynamicResource` switching across all 4 themes & 5 accents, and custom shortcut routing.
   - macOS `TesselAppTests` verify `WorkspaceViewModel` + `CommandPaletteViewModel` + `SettingsViewModel` + `ThemeManager` + `SettingsStore` backward-compatibility + `UpdateService` SHA-256 verification.
4. **Tier 4 — Environment & CI Reporting**:
   - Per `docs/SPEC_PROCESS.md`, record exact observed commands and distinguish headless/cross-compiled checks from Windows-runner STA / macOS Apple Silicon runner / bare-metal interactive checks honestly in `docs/spec-reviews/command-palette-and-settings.md`.
