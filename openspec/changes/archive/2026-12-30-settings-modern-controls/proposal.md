# Proposal: Modern Obsidian Controls in Settings & UI Control-Style Governance

## Why

The Settings modal (`SettingsModal`) currently renders all 19 boolean preferences using unstyled or lightly styled stock platform checkboxes:
- **Windows (`src/Tessel.App/Views/SettingsModal.xaml`)**: `SettingsCheckBoxStyle` sets only typography and margin with no `ControlTemplate`, falling back to WPF's legacy Aero2 (Windows Vista/7-era) white square `CheckBox` on dark Obsidian surfaces and leaving 7 inline `TextBox` inputs without `ObsidianTextBoxStyle`.
- **Linux (`src/Tessel.Linux.App/Views/SettingsModal.axaml`)**: `CheckBox.settingsCheck` sets only foreground, font, and margin, leaving Avalonia's stock `FluentTheme` `CheckBox` template with a chunky square box and hardcoded Fluent blue `SystemAccentColor` instead of Tessel's Obsidian palette and active accent color.
- **macOS (`macos/Sources/TesselAppKit/SettingsModal.swift`)**: Bare SwiftUI `Toggle(...)` views without a custom `ToggleStyle` default on macOS to classic system checkboxes instead of Obsidian-themed switches and toggle chips.

### Why Existing Specs & Verification Did Not Catch This
1. **Spec gap on interactive control anatomy**: `openspec/specs/responsive-dashboard/spec.md` (`Obsidian Telemetry Visual System`) and `openspec/specs/app-settings/spec.md` specified color palettes, theme/accent switching, and functional boolean behavior ("toggles"), but never prohibited unstyled default OS/framework checkboxes or required modern Obsidian toggle switches / toggle chips in Settings.
2. **Missing control geometry tokens in `shared/design-tokens.json`**: The shared truth pack constrained palette colors, severity stops, layout breakpoints, and typography, but contained no `controls` tokens for toggle switches, toggle chips, or grouped settings rows.
3. **Incomplete theme templating**: Platform stylesheets defined custom Obsidian templates for buttons, inputs, tooltips, and scrollbars, but omitted custom templates for boolean controls in Settings.
4. **ViewModel-only test assertions & no Settings visual check**: Automated tests toggled `SettingsViewModel` properties and verified root brush dictionaries without inspecting the `SettingsModal` control tree to reject bare `CheckBox` controls or verify custom Obsidian control templates; headless QA checks also lacked a Settings render inspection.

## What Changes

- **Shared Control Design Tokens (`shared/design-tokens.json`, `src/Tessel.Core`, `macos/Sources/TesselCore`)**:
  - Add a canonical `controls` section (`toggleSwitch`: `34×18` track, `9` corner radius, `12` thumb diameter, `2` inset; `toggleChip`: `5` corner radius, `6` status indicator diameter; `settingsRow`: `6` group card corner radius, `5` row corner radius) synchronized in C# (`ObsidianControlTokens`) and Swift (`ObsidianDesignTokens`), verified by both conformance test suites.
- **Modern Obsidian Settings Controls Across All 3 Desktop Platforms**:
  - **Linux Avalonia (`src/Tessel.Linux.App`)**: Define reusable `ToggleSwitch.obsidianSwitch`, `ToggleButton.obsidianChip`, and grouped settings card styles (`Border.settingsGroup`) in `ObsidianStyles.axaml`; replace all 12 stacked boolean `CheckBox` items across `General`, `Appearance`, `Notifications`, and `Updates & About` with full-width clickable Obsidian pill toggle-switch rows (clean title + muted subtitle on the left, smooth sliding `34×18` capsule switch on the right) inside subtle hairline-bordered surface cards; replace the 7 `Visible Dashboard Tiles` checkboxes in `Telemetry` with selectable Obsidian toggle chips featuring an active accent dot and `NominalFillBrush` highlight; remove legacy `CheckBox.settingsCheck`.
  - **Windows WPF (`src/Tessel.App`)**: Define reusable `ObsidianToggleSwitchStyle`, `ObsidianToggleChipStyle`, and `SettingsGroupCardStyle` in `ObsidianTheme.xaml`; replace all 12 stacked `CheckBox` items in `SettingsModal.xaml` with modern Obsidian toggle-switch rows, replace the 7 tile checkboxes with `ObsidianToggleChipStyle` toggle chips, and apply `ObsidianTextBoxStyle` to the 7 inline `TextBox` inputs in `SettingsModal.xaml` so no legacy Aero2 checkboxes or unstyled square inputs remain.
  - **macOS SwiftUI (`macos/Sources/TesselAppKit`)**: Add `ObsidianToggleSwitchStyle`, `ObsidianToggleChipStyle`, and `ObsidianSettingsGroup` matching `ObsidianDesignTokens` geometry and dynamic `ObsidianTheme` colors; migrate all 12 boolean `Toggle` rows and 7 tile visibility toggles in `SettingsModal.swift` to use these custom styles instead of default macOS checkboxes.
- **Living Spec & Test Governance Hardening**:
  - Strengthen `app-settings`, `responsive-dashboard`, `cross-platform-conformance`, and `testing-architecture` specs to explicitly require custom Obsidian-themed interactive controls, prohibit unstyled default framework checkboxes in Settings, and require automated control-tree conformance tests.
  - Add automated assertions in `tests/Tessel.Core.Tests`, `tests/Tessel.Linux.Tests`, `tests/Tessel.App.Tests`, and `macos/Tests/TesselCoreTests` verifying `shared/design-tokens.json` `controls` parity, zero `CheckBox` controls in `SettingsModal`, custom Obsidian toggle-switch and toggle-chip templating/dimensions, interactive click toggling, and live theme/accent adaptation.

## Capabilities

### New Capabilities
*(None — strengthens existing capabilities.)*

### Modified Capabilities
- `app-settings`: Add requirement mandating modern Obsidian pill toggle switches (inside grouped setting rows), Obsidian toggle chips for dashboard tile visibility, and custom Obsidian text inputs across Windows, macOS, and Linux Settings modals with zero unstyled default framework checkboxes.
- `responsive-dashboard`: Strengthen `Obsidian Telemetry Visual System` to explicitly prohibit unstyled default OS/framework chrome (such as stock Aero2/Fluent/classic checkboxes) in Tessel surfaces and modals.
- `cross-platform-conformance`: Extend `shared/design-tokens.json` validation across C# and Swift to cover canonical `controls` geometry tokens (`toggleSwitch`, `toggleChip`, `settingsRow`).
- `testing-architecture`: Require automated Windows STA and Linux Headless UI test suites to inspect `SettingsModal` control trees and assert zero bare `CheckBox` controls alongside custom Obsidian toggle switch/chip styles and interactive toggling.

## Impact

- **Shared & Core (`shared/design-tokens.json`, `src/Tessel.Core/ThemeCatalog.cs`, `macos/Sources/TesselCore/DesignTokens.swift`)**: Additive, backward-compatible `controls` token definitions.
- **Desktop UI (`src/Tessel.Linux.App`, `src/Tessel.App`, `macos/Sources/TesselAppKit`)**: Visual upgrade of `SettingsModal` boolean controls, grouped rows, and Windows inline Settings text inputs using 100% existing `SettingsViewModel` bindings (zero ViewModel or `AppSettings` schema changes).
- **Automated Tests (`tests/Tessel.Core.Tests`, `tests/Tessel.Linux.Tests`, `tests/Tessel.App.Tests`, `macos/Tests/TesselCoreTests`)**: Stronger conformance and UI-tree enforcement preventing visual regressions back to unstyled default checkboxes.

## Out of Scope

- Changes to `SettingsViewModel` business logic, `AppSettings` JSON schema, settings persistence paths, or keyboard shortcuts.
- Redesigning dashboard telemetry tiles, titlebar dropdown menu, Command Palette, Device Selector, or Process modals.
- Introducing third-party UI widget packages or themes (all controls remain pure native Avalonia / WPF / SwiftUI).
- Modifying `agent/linux/`, packaging scripts, or CI/release workflows.
