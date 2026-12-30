# cross-platform-conformance Delta Specification

## MODIFIED Requirements

### Requirement: Shared Machine-Readable Design Tokens (`shared/design-tokens.json`)
The repository MUST maintain `shared/design-tokens.json` as the canonical specification for Obsidian Telemetry default palette colors, 4 theme presets, 5 accent presets, severity colors, Silicon Die heatmap stops, thresholds, Windows/macOS/Linux typography stacks, density-tier layout tokens, and interactive control geometry tokens (`controls.toggleSwitch`, `controls.toggleChip`, `controls.settingsRow`), validated across Windows, macOS, and Linux test suites.

#### Scenario: Windows and macOS suites validate design-token parity
- **WHEN** the Windows (`Tessel.App.Tests` / `Tessel.Core.Tests`) and macOS (`TesselCoreTests`) test suites execute
- **THEN** both suites parse `shared/design-tokens.json` and verify that Obsidian default palette hex colors, all 4 theme presets, all 5 accent presets, thermal/load thresholds, Silicon Die heatmap stops, tile density thresholds, and interactive control geometry tokens (`toggleSwitch`, `toggleChip`, `settingsRow`) match their platform implementation without drift

#### Scenario: Linux suite validates design-token and typography parity
- **WHEN** the Linux (`Tessel.Linux.Tests` / `Tessel.Core.Tests`) test suite executes
- **THEN** it parses `shared/design-tokens.json` and verifies that all 4 theme presets, 5 accent presets, severity colors, Silicon Die stops, density thresholds, interactive control geometry tokens, and `linuxUiFont`/`linuxMonoFont` tokens match the Linux Avalonia theme without drift
