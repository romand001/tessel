# responsive-dashboard Delta Specification

## MODIFIED Requirements

### Requirement: Obsidian Telemetry Visual System
The dashboard and all in-window modals MUST default to the dark-first Obsidian Telemetry theme with restrained functional accents shifting toward amber/coral at elevated ranges, supporting live theme, accent, UI scale, and display toggles from `ThemeCatalog`. All interactive controls across surfaces and modals MUST use custom Obsidian styling bound dynamically to `ThemeCatalog` tokens rather than unstyled default OS/framework form controls.

#### Scenario: Normal vs elevated thermal readout
- **WHEN** a hardware temperature transitions from nominal range into warm or hot thresholds (default `70°C`/`85°C` or user-configured custom thresholds)
- **THEN** the numeric readout and accent indicator shift smoothly from active accent/nominal to amber (warm) or coral (hot) while maintaining high text contrast and tabular alignment

#### Scenario: Unavailable sensor rendering
- **WHEN** a metric in the live snapshot is unavailable (`null`)
- **THEN** the corresponding readout displays `"—"` cleanly without blank errors or layout jitter

#### Scenario: User switches theme preset or accent color live
- **WHEN** the user changes theme preset (`Obsidian Dark`, `Midnight Slate`, `Daylight Light`, `High Contrast`) or accent color (`Cyan`, `Indigo`, `Emerald`, `Amber`, `Rose`) in Settings → Appearance or via the Command Palette
- **THEN** dashboard surfaces, borders, text hierarchy, interactive controls, and nominal accents update immediately across all visible tiles and modals without restarting

#### Scenario: Interactive controls in Settings and modals avoid unstyled framework chrome
- **WHEN** any modal such as Settings, Command Palette, Device Selector, or Process Picker is rendered under any built-in theme preset and accent color
- **THEN** boolean toggles, chip selectors, buttons, and text inputs render exclusively with custom Obsidian Telemetry templates matching `shared/design-tokens.json` geometry and dynamic palette/accent brushes, with zero stock Aero2, uncustomized Fluent, or bare system-checkbox chrome
