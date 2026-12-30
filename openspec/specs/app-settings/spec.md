# app-settings Specification

## Purpose

Defines Tessel's 6-tab Settings modal (vertical left tab rail), instant live-apply persistence, theme & accent catalog, customizable telemetry units/history/thresholds/tile visibility, OS-native notification triggers with cooldown, full click-to-record shortcut remapping, system tray/menu bar and startup lifecycle, and SHA-256-verified in-app GitHub Release updater across Windows and macOS.

## Requirements

### Requirement: Six-Tab Left-Rail Settings Modal with Instant Live-Apply
Both Windows and macOS apps MUST provide an in-window Settings modal opened via `Ctrl+,` / `⌘,` (or user-remapped shortcut), the Command Palette (`Open Settings` or tab-specific commands), or the top-left `TESSEL` dropdown menu, structured with **6 vertical tabs on the left** (`General`, `Appearance`, `Telemetry`, `Notifications`, `Shortcuts`, `Updates & About`) where every change applies live immediately and saves atomically to `settings.json`.

#### Scenario: User switches tabs and modifies settings with instant live-apply
- **WHEN** the user opens Settings, selects a tab in the left vertical rail (e.g., `Appearance` or `Telemetry`), and changes a setting such as theme preset, accent color, temperature unit, or visible tiles
- **THEN** the underlying dashboard updates immediately without requiring a Save button or app restart, and the updated `AppSettings` persists atomically to the platform `settings.json`

#### Scenario: Legacy settings.json files without new fields load cleanly
- **WHEN** Tessel starts with an existing `settings.json` written by an earlier version lacking theme, unit, notification, shortcut, or update fields
- **THEN** `SettingsStore` preserves all previously saved fields (bounds, cadence, Always-on-Top, CoreDisplayMode, remote devices, workspace layout) and initializes all new settings to their documented defaults without error

### Requirement: General Lifecycle Settings (Launch on Startup, System Tray / Menu Bar, Close-to-Tray, Reset)
The `General` tab MUST configure cadence (`0.5s`/`1s`/`2s`), Always-on-Top, workspace restore, Launch on Startup (unprivileged Windows `HKCU\...\Run` cleaning legacy `TesselAutoStart`, macOS LaunchAgent, Linux XDG autostart), Minimize to Tray/Menu Bar (native Win32 `Shell_NotifyIconW` on Windows without WinForms), Windows Sensor Service status/actions (plus conditional `TESSEL` menu entry), and Reset All Settings.

#### Scenario: Close button hides Tessel to System Tray / Menu Bar when enabled
- **WHEN** `MinimizeToTray` is enabled and the user clicks the window Close (`✕`) button
- **THEN** the window hides cleanly to the OS System Tray (native Win32 `Shell_NotifyIconW` tray on Windows, Linux StatusNotifierItem `TrayIcon`) or Menu Bar (macOS `NSStatusItem`) while keeping monitoring and OS notifications active, and invoking `Quit Tessel` from the tray/menu bar, Command Palette, or `TESSEL` dropdown exits the application completely

#### Scenario: User toggles Launch on System Startup
- **WHEN** the user enables or disables `Launch on System Startup` in General settings
- **THEN** Tessel invokes `IStartupRegistrationService` / `StartupRegistrationProviding` to register or remove the platform startup entry (unprivileged Windows `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` while cleaning up any legacy `TesselAutoStart` scheduled task, macOS LaunchAgent plist, or Linux XDG autostart `.desktop` file) without requiring elevation and persists the setting

#### Scenario: User inspects or enables Windows Sensor Service from unprivileged mode
- **WHEN** `Tessel.exe` runs unprivileged on Windows while `TesselSensorService` is not installed or stopped
- **THEN** `Settings → General` displays the current Sensor Service status (`Running` / `Not Installed` / `Elevated In-Process`) alongside contextual **Install / Start Sensor Service** and **Restart as Administrator** actions, the `TESSEL` dropdown menu surfaces a subtle entry to enable hardware sensors only while sensors are unavailable, and once the service starts hardware sensors stream automatically without restarting `Tessel.exe`

### Requirement: Appearance Customization (Theme Presets, Accents, UI Scale, Sparkline & Heatmap Toggles)
The `Appearance` tab MUST allow live switching among 4 theme presets (`Obsidian Dark`, `Midnight Slate`, `Daylight Light`, `High Contrast`), 5 accent colors (`Cyan`, `Indigo`, `Emerald`, `Amber`, `Rose`), UI scale (`Compact`, `Standard`, `Comfortable`), Sparkline fill visibility, and Silicon Die Heatmap glow visibility, synchronized with `shared/design-tokens.json`.

#### Scenario: User switches theme preset and accent color at runtime
- **WHEN** the user selects `Daylight Light` or `High Contrast` and changes the accent color to `Emerald` in the `Appearance` tab (or via Command Palette)
- **THEN** all dashboard cards, titlebar, dropdown menu, modals, and borders update immediately to the resolved palette from `ThemeCatalog` without restarting the app

### Requirement: Telemetry Units, History Window, Custom Thresholds, and Dashboard Tile Visibility
The `Telemetry` tab MUST configure Temperature Unit (`°C`/`°F`), Network Speed Unit (`bits/s` vs `bytes/s`), History Window (`30s`/`60s`/`120s`/`300s`), default CPU core mode (`Physical`/`Logical`), custom Warm/Hot thermal and load thresholds, and global show/hide toggles for dashboard tiles while enforcing that at least 1 tile remains visible.

#### Scenario: User switches units, history window, thresholds, and hides tiles
- **WHEN** the user switches temperature to `°F`, network rate to `bytes/s`, history window to `120s`, adjusts Warm/Hot thresholds, and hides `Storage` and `Network` tiles
- **THEN** all temperature readouts render in `°F`, network throughput renders in `B/s`–`GB/s`, `TelemetryHistoryStore` resizes rolling ring buffers to `120s / intervalMs` samples, severity indicators use the custom thresholds, and `BentoGridPackingSolver` repacks the remaining visible tiles across `100%` of the viewport with zero orphan holes (and refuses to hide the final remaining visible tile)

### Requirement: OS-Native Notifications with Cooldown Evaluation
The `Notifications` tab MUST manage OS-native notifications only (Windows native tray notification, macOS `UNUserNotificationCenter`, and Linux FreeDesktop `notify-send` notifications), exposing master enable, cooldown duration (`10s`–`3600s`, default `60s`), a `Send Test Notification` button, and 3 trigger rules: **Thermal** (CPU/GPU temp >= threshold), **Remote Disconnect**, and **App Update Available**.

#### Scenario: Thermal or remote-disconnect alert respects cooldown and OS delivery
- **WHEN** OS notifications are enabled and a hardware temperature crosses `ThermalAlertTempC` (or a connected remote pane drops to `Reconnecting`/`Disconnected`/`AuthFailed`/`CertificateMismatch`)
- **THEN** `NotificationEvaluator` dispatches an OS-native notification via `INotificationService` / `NotificationProviding` once and suppresses repeat alerts for the same rule and target until the configured cooldown window elapses

### Requirement: Full Click-to-Record Customizable Keyboard Shortcuts
The `Shortcuts` tab MUST display a searchable table of all shortcuttable commands with click-to-record rebinding, conflict detection, optional unbinding, per-command reset, and reset-all-defaults, persisting bindings with platform-neutral `Primary` modifier (`Ctrl` on Windows, `⌘` on macOS) and reflecting custom shortcuts live across global key handling, the Command Palette, and the `TESSEL` dropdown menu.

#### Scenario: User remaps a shortcut with conflict protection and cancels with Escape
- **WHEN** the user clicks a command's shortcut in the `Shortcuts` tab, presses a new chord (or `Escape` to cancel recording, or `Backspace`/`Delete` to unbind)
- **THEN** pressing `Escape` exits recording mode without closing Settings, pressing an already-bound chord surfaces the conflicting command clearly and prevents silent collisions, and saving a valid chord updates global shortcut dispatch, the Command Palette badges, and the `TESSEL` menu immediately

### Requirement: Updates & About Tab with SHA-256 Verified In-App GitHub Release Installer
The `Updates & About` tab MUST display version/build info, auto-check on launch toggle, prerelease opt-in toggle, manual `Check for Updates` against GitHub Releases (`romand001/tessel`), release notes preview, `Restart Tessel`, `Open Settings Folder`, `Copy Diagnostics`, and an in-app `Download & Install` flow that strictly verifies SHA-256 against `SHA256SUMS.txt` before launching the Windows Setup `.exe`, macOS `.dmg`, or Linux `.AppImage`.

#### Scenario: Newer GitHub release is downloaded, verified against SHA256SUMS.txt, and launched
- **WHEN** `Check for Updates` discovers a newer SemVer release containing `SHA256SUMS.txt` and the matching platform installer (`Tessel-v{VER}-Windows-x64-Setup.exe`, `Tessel-v{VER}-macOS-arm64.dmg`, `Tessel-v{VER}-Linux-x86_64.AppImage`, or `Tessel-v{VER}-Linux-aarch64.AppImage`) and the user clicks `Download & Install`
- **THEN** Tessel downloads the asset and `SHA256SUMS.txt`, verifies that the downloaded file's SHA-256 matches the expected digest, and launches the verified installer/DMG/AppImage (setting executable permissions `0755` on Linux); if the checksum mismatches or `SHA256SUMS.txt` lacks the asset entry, Tessel deletes the downloaded file, refuses to launch it, and displays a clear verification error

#### Scenario: User triggers Restart Tessel
- **WHEN** the user invokes `Restart Tessel` from Updates & About, the Command Palette, or the `TESSEL` dropdown menu
- **THEN** Tessel saves current settings and window bounds, launches a new instance of the running executable/app bundle/AppImage via `IAppLifecycleService` / `AppLifecycleProviding`, and exits the current instance cleanly

### Requirement: Obsidian-Themed Modern Interactive Controls in Settings
All Settings modal controls across Windows, macOS, and Linux MUST use custom Obsidian Telemetry templates bound dynamically to `ThemeCatalog` palette and accent tokens—prohibiting unstyled default OS/framework checkboxes. Stacked boolean settings MUST render as clickable Obsidian pill toggle-switch rows inside hairline-bordered surface groups; dashboard tile visibility selectors MUST render as Obsidian toggle chips; and inline Settings text inputs MUST use the rounded Obsidian input style.

#### Scenario: Boolean Settings controls render as Obsidian toggle switches and toggle chips without legacy checkboxes
- **WHEN** the user opens the Settings modal on Windows, macOS, or Linux and navigates across `General`, `Appearance`, `Telemetry`, `Notifications`, and `Updates & About`
- **THEN** zero unstyled default `CheckBox` controls are rendered; all 12 stacked boolean preferences render as custom Obsidian pill toggle switches (`34×18` capsule track, `12×12` circular thumb, `2px` inset) inside grouped hairline-bordered rows, all 7 visible-tile selectors render as Obsidian toggle chips with active accent status indicators, and all inline Settings text inputs use the custom rounded Obsidian input style

#### Scenario: Toggle switches and toggle chips adapt live to all theme presets and accent colors
- **WHEN** the user switches between `Obsidian Dark`, `Midnight Slate`, `Daylight Light`, and `High Contrast` themes or changes the accent preset (`Cyan`, `Indigo`, `Emerald`, `Amber`, `Rose`) while Settings is open
- **THEN** every toggle switch track/thumb, toggle chip active border/dot/tint, grouped setting container, and input focus border updates immediately to the active `ThemeCatalog` colors with legible contrast and zero app restart
