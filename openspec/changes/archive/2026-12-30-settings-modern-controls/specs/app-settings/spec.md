# app-settings Delta Specification

## ADDED Requirements

### Requirement: Obsidian-Themed Modern Interactive Controls in Settings
All Settings modal controls across Windows, macOS, and Linux MUST use custom Obsidian Telemetry templates bound dynamically to `ThemeCatalog` palette and accent tokens—prohibiting unstyled default OS/framework checkboxes. Stacked boolean settings MUST render as clickable Obsidian pill toggle-switch rows inside hairline-bordered surface groups; dashboard tile visibility selectors MUST render as Obsidian toggle chips; and inline Settings text inputs MUST use the rounded Obsidian input style.

#### Scenario: Boolean Settings controls render as Obsidian toggle switches and toggle chips without legacy checkboxes
- **WHEN** the user opens the Settings modal on Windows, macOS, or Linux and navigates across `General`, `Appearance`, `Telemetry`, `Notifications`, and `Updates & About`
- **THEN** zero unstyled default `CheckBox` controls are rendered; all 12 stacked boolean preferences render as custom Obsidian pill toggle switches (`34×18` capsule track, `12×12` circular thumb, `2px` inset) inside grouped hairline-bordered rows, all 7 visible-tile selectors render as Obsidian toggle chips with active accent status indicators, and all inline Settings text inputs use the custom rounded Obsidian input style

#### Scenario: Toggle switches and toggle chips adapt live to all theme presets and accent colors
- **WHEN** the user switches between `Obsidian Dark`, `Midnight Slate`, `Daylight Light`, and `High Contrast` themes or changes the accent preset (`Cyan`, `Indigo`, `Emerald`, `Amber`, `Rose`) while Settings is open
- **THEN** every toggle switch track/thumb, toggle chip active border/dot/tint, grouped setting container, and input focus border updates immediately to the active `ThemeCatalog` colors with legible contrast and zero app restart
