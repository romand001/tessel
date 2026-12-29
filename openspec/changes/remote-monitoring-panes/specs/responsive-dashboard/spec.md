## MODIFIED Requirements

### Requirement: Window Ergonomics and Local Preference Persistence
The application MUST support always-on-top (`Ctrl+T`/`Cmd+T`), global sampling cadence (`0.5s / 1s / 2s`), and local persistence of normal window bounds, always-on-top state, cadence, core view mode, saved remote device metadata (excluding plaintext tokens), and split-pane layout in `%LocalAppData%\Tessel\settings.json` (with one-time legacy `TaskMan` migration) on Windows and `~/Library/Application Support/Tessel/settings.json` on macOS.

#### Scenario: User pins window always-on-top and restarts
- **WHEN** the user presses `Ctrl+T` (Windows) or `Cmd+T` (macOS) to enable always-on-top, resizes the window to a side-monitor strip, closes the app (even while minimized or maximized), and relaunches it
- **THEN** the app restores the last normal window position and size (clamped to visible screen bounds), always-on-top state, core view mode, sampling cadence, saved remote devices, and open split-pane layout from the platform settings file

#### Scenario: First launch migrates legacy TaskMan settings one time non-destructively
- **WHEN** `%LocalAppData%\Tessel\settings.json` does not exist on Windows and a valid `%LocalAppData%\TaskMan\settings.json` exists on load
- **THEN** `SettingsStore` loads and clamps the legacy preferences, writes `%LocalAppData%\Tessel\settings.json` once, leaves `%LocalAppData%\TaskMan\settings.json` unmodified and intact, and uses `%LocalAppData%\Tessel\settings.json` exclusively on subsequent loads

#### Scenario: Legacy TaskMan settings file is corrupt or primary file already exists
- **WHEN** `%LocalAppData%\Tessel\settings.json` already exists (ignoring legacy) or `%LocalAppData%\TaskMan\settings.json` contains invalid JSON when primary is absent
- **THEN** an existing primary file takes strict precedence without consulting legacy, and a corrupt legacy file degrades safely to default `AppSettings` without throwing or overwriting primary
