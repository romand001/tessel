## MODIFIED Requirements

### Requirement: Window Ergonomics and Local Preference Persistence
The application MUST support an always-on-top toggle (`Ctrl+T`), sampling rate switching (`0.5s / 1s / 2s`), and automatic persistence of normal window bounds (`RestoreBounds`), always-on-top state, sampling interval, and core view mode in `%LocalAppData%\Tessel\settings.json` across restarts without overwriting saved bounds with minimized geometry, performing a one-time non-destructive fallback read from `%LocalAppData%\TaskMan\settings.json` when the Tessel settings file does not yet exist.

#### Scenario: User pins window always-on-top and restarts
- **WHEN** the user presses `Ctrl+T` to enable always-on-top, resizes the window to a side-monitor strip, closes the app (even while minimized or maximized), and relaunches it
- **THEN** the app restores the last normal window position and size (clamped to visible screen bounds), always-on-top state, core view mode, and sampling cadence from `%LocalAppData%\Tessel\settings.json`

#### Scenario: First launch migrates legacy TaskMan settings one time non-destructively
- **WHEN** `%LocalAppData%\Tessel\settings.json` does not exist and a valid `%LocalAppData%\TaskMan\settings.json` exists on load
- **THEN** `SettingsStore` loads and clamps the legacy preferences, writes `%LocalAppData%\Tessel\settings.json` once, leaves `%LocalAppData%\TaskMan\settings.json` unmodified and intact, and uses `%LocalAppData%\Tessel\settings.json` exclusively on subsequent loads

#### Scenario: Legacy TaskMan settings file is corrupt or primary file already exists
- **WHEN** `%LocalAppData%\Tessel\settings.json` already exists (ignoring legacy) or `%LocalAppData%\TaskMan\settings.json` contains invalid JSON when primary is absent
- **THEN** an existing primary file takes strict precedence without consulting legacy, and a corrupt legacy file degrades safely to default `AppSettings` without throwing or overwriting primary

## ADDED Requirements

### Requirement: Tessel Brand Identity, Titlebar Wordmark, and Embedded Icon
The application MUST present the **Tessel** identity across window title (`"Tessel"`), 32px titlebar chrome (geometric `TesselLogoMark` vector emblem alongside `"TESSEL"` wordmark using Obsidian palette colors, collapsing cleanly in `MiniStrip` mode), and a 6-frame multi-size `Tessel.ico` (`16×16`, `24×24`, `32×32`, `48×48`, `64×64`, `256×256`) embedded into `Tessel.exe` and `MainWindow.Icon`.

#### Scenario: Titlebar displays Tessel vector logo and wordmark at standard width
- **WHEN** `MainWindow` is rendered at standard or wide widths (`width >= 380px`)
- **THEN** the window `Title` is `"Tessel"`, `MainWindow.Icon` is populated from `/Tessel;component/Assets/Tessel.ico`, and the 32px titlebar displays the `16×16` `TesselLogoMark` vector emblem next to the `"TESSEL"` wordmark

#### Scenario: Narrow MiniStrip collapses titlebar brand group cleanly
- **WHEN** the window width drops below `380px` (`IsMiniStrip == true`)
- **THEN** the titlebar brand group containing `TesselLogoMark` and `"TESSEL"` collapses without clipping or horizontal overflow
