## MODIFIED Requirements

### Requirement: Window Ergonomics and Local Preference Persistence
The application MUST support always-on-top (`Ctrl+T` Windows; `Cmd+T` macOS), sampling cadence (`0.5s / 1s / 2s`), and local persistence of normal window bounds, always-on-top state, cadence, and core view mode in `%LocalAppData%\Tessel\settings.json` on Windows (with one-time legacy `%LocalAppData%\TaskMan\settings.json` migration) and `~/Library/Application Support/Tessel/settings.json` on macOS.

#### Scenario: User pins window always-on-top and restarts
- **WHEN** the user presses `Ctrl+T` (Windows) or `Cmd+T` (macOS) to enable always-on-top, resizes the window to a side-monitor strip, closes the app (even while minimized or maximized), and relaunches it
- **THEN** the app restores the last normal window position and size (clamped to visible screen bounds), always-on-top state, core view mode, and sampling cadence from the platform settings file

#### Scenario: First launch migrates legacy TaskMan settings one time non-destructively
- **WHEN** `%LocalAppData%\Tessel\settings.json` does not exist on Windows and a valid `%LocalAppData%\TaskMan\settings.json` exists on load
- **THEN** `SettingsStore` loads and clamps the legacy preferences, writes `%LocalAppData%\Tessel\settings.json` once, leaves `%LocalAppData%\TaskMan\settings.json` unmodified and intact, and uses `%LocalAppData%\Tessel\settings.json` exclusively on subsequent loads

#### Scenario: Legacy TaskMan settings file is corrupt or primary file already exists
- **WHEN** `%LocalAppData%\Tessel\settings.json` already exists (ignoring legacy) or `%LocalAppData%\TaskMan\settings.json` contains invalid JSON when primary is absent
- **THEN** an existing primary file takes strict precedence without consulting legacy, and a corrupt legacy file degrades safely to default `AppSettings` without throwing or overwriting primary

### Requirement: Tessel Brand Identity, Titlebar Wordmark, and Embedded Icon
The application MUST present the **Tessel** identity across window title (`"Tessel"`), a slim 32px/32pt Obsidian titlebar (`TesselLogoMark` + `"TESSEL"` wordmark collapsing in `MiniStrip`, with top-right controls on Windows and top-left traffic lights on macOS), and embedded multi-size icons (`Tessel.ico` on Windows; `AppIcon.icns` on macOS).

#### Scenario: Titlebar displays Tessel vector logo and wordmark at standard width
- **WHEN** the main window is rendered at standard or wide widths (`width >= 380`) on Windows or macOS
- **THEN** the window title is `"Tessel"`, the platform icon is embedded, and the 32px/32pt titlebar displays the `16×16` `TesselLogoMark` vector emblem next to the `"TESSEL"` wordmark

#### Scenario: Narrow MiniStrip collapses titlebar brand group cleanly
- **WHEN** the window width drops below `380` (`IsMiniStrip == true`)
- **THEN** the titlebar brand group containing `TesselLogoMark` and `"TESSEL"` collapses without clipping or horizontal overflow
