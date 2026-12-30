## MODIFIED Requirements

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
