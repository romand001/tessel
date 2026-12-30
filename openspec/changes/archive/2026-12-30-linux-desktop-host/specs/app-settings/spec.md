# app-settings Delta Specification

## MODIFIED Requirements

### Requirement: General Lifecycle Settings (Launch on Startup, System Tray / Menu Bar, Close-to-Tray, Reset)
The `General` tab MUST configure default sampling cadence (`0.5s`/`1s`/`2s`), Always-on-Top, Restore multi-pane workspace layout on launch, Launch on System Startup (Windows Task Scheduler elevated task `/RL HIGHEST`, macOS `~/Library/LaunchAgents/com.tessel.desktop.plist`, or Linux XDG autostart `$XDG_CONFIG_HOME/autostart/tessel.desktop`), Minimize to System Tray / Menu Bar, and Reset All Settings to defaults.

#### Scenario: Close button hides Tessel to System Tray / Menu Bar when enabled
- **WHEN** `MinimizeToTray` is enabled and the user clicks the window Close (`✕`) button
- **THEN** the window hides cleanly to the OS System Tray (Windows `NotifyIcon`, Linux StatusNotifierItem `TrayIcon`) or Menu Bar (macOS `NSStatusItem`) while keeping monitoring and OS notifications active, and invoking `Quit Tessel` from the tray/menu bar, Command Palette, or `TESSEL` dropdown exits the application completely

#### Scenario: User toggles Launch on System Startup
- **WHEN** the user enables or disables `Launch on System Startup` in General settings
- **THEN** Tessel invokes `IStartupRegistrationService` / `StartupRegistrationProviding` to register or remove the platform startup entry (Windows elevated Scheduled Task, macOS LaunchAgent plist, or Linux XDG autostart `.desktop` file) and persists the setting

### Requirement: OS-Native Notifications with Cooldown Evaluation
The `Notifications` tab MUST manage OS-native notifications only (Windows native tray notification, macOS `UNUserNotificationCenter`, and Linux FreeDesktop `notify-send` notifications), exposing master enable, cooldown duration (`10s`–`3600s`, default `60s`), a `Send Test Notification` button, and 3 trigger rules: **Thermal** (CPU/GPU temp >= threshold), **Remote Disconnect**, and **App Update Available**.

#### Scenario: Thermal or remote-disconnect alert respects cooldown and OS delivery
- **WHEN** OS notifications are enabled and a hardware temperature crosses `ThermalAlertTempC` (or a connected remote pane drops to `Reconnecting`/`Disconnected`/`AuthFailed`/`CertificateMismatch`)
- **THEN** `NotificationEvaluator` dispatches an OS-native notification via `INotificationService` / `NotificationProviding` once and suppresses repeat alerts for the same rule and target until the configured cooldown window elapses

### Requirement: Updates & About Tab with SHA-256 Verified In-App GitHub Release Installer
The `Updates & About` tab MUST display version/build info, auto-check on launch toggle, prerelease opt-in toggle, manual `Check for Updates` against GitHub Releases (`romand001/tessel`), release notes preview, `Restart Tessel`, `Open Settings Folder`, `Copy Diagnostics`, and an in-app `Download & Install` flow that strictly verifies SHA-256 against `SHA256SUMS.txt` before launching the Windows Setup `.exe`, macOS `.dmg`, or Linux `.AppImage`.

#### Scenario: Newer GitHub release is downloaded, verified against SHA256SUMS.txt, and launched
- **WHEN** `Check for Updates` discovers a newer SemVer release containing `SHA256SUMS.txt` and the matching platform installer (`Tessel-v{VER}-Windows-x64-Setup.exe`, `Tessel-v{VER}-macOS-arm64.dmg`, `Tessel-v{VER}-Linux-x86_64.AppImage`, or `Tessel-v{VER}-Linux-aarch64.AppImage`) and the user clicks `Download & Install`
- **THEN** Tessel downloads the asset and `SHA256SUMS.txt`, verifies that the downloaded file's SHA-256 matches the expected digest, and launches the verified installer/DMG/AppImage (setting executable permissions `0755` on Linux); if the checksum mismatches or `SHA256SUMS.txt` lacks the asset entry, Tessel deletes the downloaded file, refuses to launch it, and displays a clear verification error

#### Scenario: User triggers Restart Tessel
- **WHEN** the user invokes `Restart Tessel` from Updates & About, the Command Palette, or the `TESSEL` dropdown menu
- **THEN** Tessel saves current settings and window bounds, launches a new instance of the running executable/app bundle/AppImage via `IAppLifecycleService` / `AppLifecycleProviding`, and exits the current instance cleanly
