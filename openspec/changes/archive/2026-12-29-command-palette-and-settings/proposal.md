# Proposal: Command Palette, Settings Modal, Titlebar Menu, and Full Customization

## Why

Tessel currently exposes only a handful of fixed controls on its 32px/32pt titlebar (`0.5s | 1s | 2s`, `Devices`, `Processes`, `PIN`) and has no unified way to discover commands, customize themes/accents/units/thresholds/visible tiles, remap keyboard shortcuts, receive OS notifications for thermal or remote-device events, run cleanly from the system tray/menu bar or at system startup, or check and install new GitHub releases from inside the app.

As Tessel grows into a dual-platform daily-driver hardware and multi-pane monitor, crowding the slim 32px titlebar with more buttons violates its Obsidian minimalism and narrow-window ergonomics. Replacing inline titlebar controls with a single pressable `TESSEL` top-left dropdown menu, introducing a VS Code-style Command Palette (`Ctrl+Shift+P` / `⌘⇧P`), and adding a structured 6-tab Settings modal (`Ctrl+,` / `⌘,`) gives power users and casual users alike complete discoverability and customization while making the titlebar cleaner than ever.

## What Changes

- **Minimalist Pressable `TESSEL` Titlebar Menu (Windows WPF + macOS SwiftUI)**:
  - Turn the top-left `TESSEL` logo + wordmark button (right after macOS traffic lights; compact logo mark button in Mini-Strip `< 380px`) into a pressable dropdown menu containing Command Palette, Settings, Devices, Processes, Always on Top, Sampling Cadence (`0.5s`/`1s`/`2s`), Check for Updates, Restart Tessel, and Quit Tessel — each showing its live (customizable) keyboard shortcut hint.
  - Remove the inline cadence pill, `Devices`, `Processes`, and `PIN` buttons from the titlebar so the 32px/32pt titlebar stays visually empty aside from the top-left `TESSEL` menu button (plus macOS traffic lights on the left / Windows caption buttons on the right).
- **Command Palette (`Ctrl+Shift+P` / `⌘⇧P`)**:
  - Add an in-window modal Command Palette with a flat fuzzy-searchable list, category badges, live customizable shortcut badges, keyboard navigation (`Up`/`Down`/`Enter`/`Esc`), and MRU/recent command boosting when the query is empty.
  - Include all 5 command groups: **Settings & App** (`Open Settings` + direct tab jumps for all 6 tabs, `Toggle Always on Top`, `Check for Updates`, `Restart Tessel`, `Quit Tessel`), **Navigation & Tools** (`Open Device Selector`, `Open Process Picker`, `Refresh Local & Remote Sensors`, `Copy System Telemetry Snapshot`, `Open Settings File in Explorer / Finder`), **Workspace & Panes** (`Toggle Maximize Focused Pane`, `Close Focused Pane`, `Reset Workspace to Single Local Pane`, `Reset Window Size & Position`, `Focus Pane: Left/Right/Up/Down`), and **Telemetry & Display** (`Sampling Cadence: 0.5s/1s/2s`, `Toggle CPU Cores: Physical/Logical`, `Toggle Temperature Unit (°C/°F)`, `Clear Telemetry History Graphs`, `Pause / Resume Live Polling`, `Switch Theme: Obsidian Dark / Midnight Slate / Daylight Light / High Contrast`).
- **6-Tab Settings Modal (`Ctrl+,` / `⌘,`) with Instant Live-Apply & Auto-Save**:
  - In-window modal overlay with **6 vertical tabs on the left**:
    1. **General**: Default sampling cadence (`0.5s`/`1s`/`2s`), Always on Top, Restore multi-pane workspace layout on launch, Launch on System Startup (Windows Task Scheduler elevated task / macOS `~/Library/LaunchAgents`), Minimize to System Tray / Menu Bar (when enabled, clicking Close `✕` hides Tessel to the tray/menu bar; exit via Tray → Quit, Command Palette → Quit, or `TESSEL` menu → Quit), and Reset All Settings.
    2. **Appearance**: 4 Theme presets (`Obsidian Dark`, `Midnight Slate`, `Daylight Light`, `High Contrast`), 5 Accent color overrides (`Cyan`, `Indigo`, `Emerald`, `Amber`, `Rose`), UI scale / density preference (`Compact`, `Standard`, `Comfortable`), Sparkline fill toggle, and Silicon Die Heatmap glow toggle — applied live without restarting.
    3. **Telemetry**: Temperature unit (`°C`/`°F`), Network speed unit (`bits/s` vs `bytes/s`), History window duration (`30s`/`60s`/`120s`/`300s`), Default CPU cores (`Physical`/`Logical`), Custom Warm/Hot thermal & load thresholds, and Global show/hide toggles for dashboard tiles (enforcing at least 1 visible tile).
    4. **Notifications**: OS native notifications only (Windows tray balloon/toast + macOS `UNUserNotificationCenter`), master enable toggle, configurable cooldown window, Send Test Notification button, and 3 trigger rules: **Thermal** (CPU/GPU temperature exceeds Hot or custom threshold), **Remote Disconnect**, and **App Update Available**.
    5. **Shortcuts**: Full click-to-record custom keybinding remapping for all shortcuttable commands, conflict detection, optional unbind, per-item & reset-all defaults, stored in `settings.json` using platform-neutral `Primary` modifier (`Ctrl` on Windows / `⌘` on macOS).
    6. **Updates & About**: Version & build info, auto-check on launch + prerelease opt-in, manual **Check for Updates** querying GitHub Releases (`romand001/tessel`), release notes preview, **in-app download + strict SHA-256 verification against `SHA256SUMS.txt` + launch installer/DMG** (`Tessel-v{VER}-Windows-x64-Setup.exe` / `Tessel-v{VER}-macOS-arm64.dmg`), plus Restart Tessel, Open Settings Folder, and Copy Diagnostics.
- **Shared Truth Pack & Cross-Platform Conformance (`shared/`)**:
  - Extend `shared/design-tokens.json` with all 4 theme palettes and 5 accent presets.
  - Add machine-readable conformance fixtures under `shared/conformance-tests/` covering Command Palette fuzzy search & MRU ordering, shortcut parsing/formatting/conflict resolution, SemVer & `SHA256SUMS.txt` release update matching, notification trigger/cooldown evaluation, extended telemetry formatting (`°F`, `bytes/s` network), and tile-visibility packing.

## Capabilities

### New Capabilities
- `command-palette`: Fuzzy-searchable `Ctrl+Shift+P` / `⌘⇧P` Command Palette overlay, MRU history ranking, flat category-badged command catalog across Settings/App/Navigation/Workspace/Telemetry/Updates, live shortcut hints, and customizable command dispatch across Windows WPF and macOS SwiftUI.
- `app-settings`: 6-tab left-rail Settings modal (`General`, `Appearance`, `Telemetry`, `Notifications`, `Shortcuts`, `Updates & About`) with instant live-apply persistence, theme & accent catalog, customizable units/history/thresholds/visible tiles, OS-native thermal/remote-disconnect/update notifications with cooldown, full click-to-record shortcut remapping, system tray/menu bar + launch-at-startup lifecycle, and SHA-256-verified in-app GitHub Release updater + app restart.

### Modified Capabilities
- `responsive-dashboard`: Replace inline titlebar buttons with a single pressable top-left `TESSEL` dropdown menu button (keeping the titlebar empty), support dynamic theme/accent/scale/sparkline/heatmap appearance settings, configurable `°C`/`°F` and `bits/s`/`bytes/s` units, variable `30s`/`60s`/`120s`/`300s` history windows, custom severity thresholds, and global dashboard tile show/hide packing while preserving zero-scroll layout invariants and backward-compatible settings persistence.
- `cross-platform-conformance`: Extend `shared/design-tokens.json` with theme and accent catalogs and add shared conformance fixtures (`command-palette.json`, `shortcuts-and-settings.json`, `notifications-and-updates.json`) validated identically in C# and Swift test suites.
- `testing-architecture`: Add DI seams (`INotificationService`, `IStartupRegistrationService`, `ITrayIconService`, `IAppUpdateService`, `IAppLifecycleService` and Swift protocol equivalents) plus automated headless Core, Windows STA WPF, and macOS `TesselAppTests` coverage for Command Palette, Settings, Themes, Notifications, Shortcuts, and Updater verification.

## Impact

- **Shared (`shared/`)**: Updates `shared/design-tokens.json` (backward-compatible top-level additions) and adds new golden conformance test vectors under `shared/conformance-tests/`.
- **Core (`src/Tessel.Core`, `macos/Sources/TesselCore`)**: Extends `AppSettings`, `TelemetryFormatter`, `TelemetryHistoryStore`, `ThermalThresholdClassifier`, and `BentoGridPackingSolver`, and adds `ThemeCatalog`, `CommandPaletteEngine`, `ShortcutCatalog`, `NotificationEvaluator`, and `ReleaseUpdateEvaluator`.
- **Windows App (`src/Tessel.App`, `tests/Tessel.App.Tests`)**: Converts `ObsidianTheme.xaml` and views to `DynamicResource`, updates `MainWindow` titlebar to the pressable `TESSEL` dropdown menu, adds `CommandPaletteModal` and `SettingsModal`, implements tray/notifications/Task-Scheduler startup/GitHub updater/restart services, and updates/expands STA tests.
- **macOS App (`macos/Sources/TesselAppKit`, `macos/Sources/TesselApp`, `macos/Tests/`)**: Makes `ObsidianTheme` reactive to selected theme/accent/scale, updates `MainWindowView` titlebar to the pressable `TESSEL` dropdown menu, adds `CommandPaletteModal` and `SettingsModal`, implements `NSStatusItem` tray, `UNUserNotificationCenter` alerts, LaunchAgent startup, DMG updater, and restart handler, plus `TesselCoreTests` and `TesselAppTests`.

## Out of Scope

- **In-App Floating Toast Banners**: Notifications are strictly OS-native (Windows tray/toast and macOS Notification Center) so the live telemetry grid remains uncluttered; in-app overlay toast queues are out of scope.
- **Per-Pane Independent Themes or Per-Pane Tile Visibility**: Theme, accent, units, thresholds, and visible tile toggles apply globally across the Tessel window and all panes rather than per individual remote pane.
- **Silent Background Auto-Installing / Auto-Restarting Updates**: The in-app updater downloads and verifies the SHA-256 checksum of the platform installer/DMG on explicit user request and launches it interactively; silent unattended binary self-patching is out of scope.
- **Custom User-Defined Theme Editor or CSS/JSON Theme Import**: Users choose from the 4 built-in theme presets and 5 built-in accent colors; arbitrary hex palette editors or plugin themes are out of scope.
- **Cloud Settings Sync Across Machines**: Settings remain persisted strictly locally in `%LocalAppData%\Tessel\settings.json` (Windows) and `~/Library/Application Support/Tessel/settings.json` (macOS).
- **Linux Desktop GUI**: Linux remains a headless `tessel-agent` target; desktop Command Palette and Settings UI apply to Windows and macOS only.
