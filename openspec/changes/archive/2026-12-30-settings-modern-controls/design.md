# Design: Modern Obsidian Controls in Settings & UI Control-Style Governance

## Context

Tessel synchronizes its Obsidian Telemetry visual system across three native desktop hosts—Windows (WPF), Linux (Avalonia 11.3), and macOS (SwiftUI)—via `shared/design-tokens.json` and OpenSpec capability specs. While cards, sparklines, the Silicon Die heatmap, buttons, and search inputs all use custom Obsidian templates bound to dynamic theme/accent brushes (`ObsidianDark`, `MidnightSlate`, `DaylightLight`, `HighContrast` × `Cyan`, `Indigo`, `Emerald`, `Amber`, `Rose`), boolean settings in `SettingsModal` were left on stock framework `CheckBox` / default macOS `.checkbox` `Toggle` templates.

## Goals / Non-Goals

### Goals
- Replace every legacy checkbox in `SettingsModal` across Linux, Windows, and macOS with cohesive, modern Obsidian Telemetry controls:
  1. **Obsidian Pill Toggle Switches** for the 12 boolean on/off settings (`General` [4], `Appearance` [2], `Notifications` [4], `Updates & About` [2]), rendered inside full-width clickable rows grouped within clean `SecondarySurfaceBrush` hairline-bordered cards with separated title and muted description typography.
  2. **Obsidian Selectable Toggle Chips** for the 7 multi-select **Visible Dashboard Tiles** in `Telemetry`, matching the adjacent Settings option-pill language with an active accent status dot, accent border, and `NominalFillBrush` tint.
  3. **Custom Obsidian Text Inputs** for the 7 inline `TextBox` inputs in Windows `SettingsModal.xaml` (matching Linux's existing `obsidianInput` styling).
- Codify canonical control dimensions in `shared/design-tokens.json` (`controls`) and validate them identically in C# and Swift.
- Close the spec and test gaps permanently so unstyled framework checkboxes cannot re-enter Settings silently.

### Non-Goals
- No changes to `SettingsViewModel`, `AppSettings`, telemetry providers, or `tessel-wire/1`.
- No third-party UI libraries or custom native Win32/GTK widgets.
- No changes to non-Settings modals or main dashboard tile layouts.

## Key Architectural Decisions

### 1. Canonical Interactive Control Geometry (`shared/design-tokens.json` `controls`)
Add an additive `controls` object to `shared/design-tokens.json` mirrored by `ObsidianControlTokens` in `src/Tessel.Core/ThemeCatalog.cs` and `ObsidianDesignTokens` in `macos/Sources/TesselCore/DesignTokens.swift`:
- **`toggleSwitch`**:
  - `trackWidth`: `34.0`
  - `trackHeight`: `18.0`
  - `trackCornerRadius`: `9.0` (exact capsule `trackHeight / 2`)
  - `thumbDiameter`: `12.0`
  - `thumbInset`: `2.0` (with `1px` track border: `1 + 2 + 12 + 2 + 1 = 18px` exact vertical centering; horizontal travel = `34 - 2*1 - 2*2 - 12 = 16px` exact!)
- **`toggleChip`**:
  - `cornerRadius`: `5.0`
  - `indicatorDiameter`: `6.0`
- **`settingsRow`**:
  - `groupCornerRadius`: `6.0`
  - `rowCornerRadius`: `5.0`

### 2. High-Contrast Dynamic Brush Mapping Across All 4 Themes × 5 Accents
Every visual part binds dynamically to existing `ThemeCatalog` palette resources (zero new theme color keys required):
- **Settings Group Card (`Border.settingsGroup` / `SettingsGroupCardStyle` / `ObsidianSettingsGroup`)**:
  - `Background`: `SecondarySurfaceBrush`
  - `BorderBrush`: `HairlineBorderBrush` (`1px`)
  - `CornerRadius`: `6`
  - Internal dividers: `1px` `HairlineBorderBrush`
  - Row hover: `ElevatedSurfaceBrush`
- **Obsidian Pill Toggle Switch**:
  - **Unchecked**: track `CanvasBrush`, border `ActiveBorderBrush` (`1px`), thumb `MutedTextBrush` (brightens to `SecondaryTextBrush` on hover), thumb offset `0px`.
  - **Checked**: track `SeverityNominalBrush` (active accent), border `SeverityNominalBrush`, thumb `CardSurfaceBrush` (deep obsidian `#161920`/`#111827`/`#0A0A0A` on dark/high-contrast themes where accents are luminous; pure white `#FFFFFF` on `DaylightLight` where accents are deep saturated tones), thumb offset `+16px`.
  - **Focus / Accessibility**: keyboard focusable with crisp `SeverityNominalBrush` focus indicator and Space/Enter toggling; `IsChecked` remains two-way bound directly to `SettingsViewModel` boolean properties.
- **Obsidian Toggle Chip (Visible Dashboard Tiles)**:
  - **Unchecked (Hidden)**: background `SecondarySurfaceBrush`, border `HairlineBorderBrush`, `6×6` status dot `ActiveBorderBrush` (subtle ring/muted dot), text `MutedTextBrush`.
  - **Checked (Visible)**: background `NominalFillBrush`, border `SeverityNominalBrush`, `6×6` status dot `SeverityNominalBrush`, text `PrimaryTextBrush` (high legibility on both dark and light themes).
  - **Hover**: background `ElevatedSurfaceBrush`, text `PrimaryTextBrush`.

### 3. Native Platform Implementations (Zero External Dependencies)
- **Linux Avalonia (`src/Tessel.Linux.App`)**:
  - Define `ToggleSwitch.obsidianSwitch`, `ToggleButton.obsidianChip`, and `Border.settingsGroup` in `Themes/ObsidianStyles.axaml`.
  - `ToggleSwitch.obsidianSwitch` supplies a full custom `ControlTemplate` replacing Fluent's stock switch/checkbox chrome with the full-row clickable layout (title + optional `Tag`/subtitle or structured `Content` on left, `34×18` animated capsule switch on right with `0.14s` `CubicEaseOut` thumb transform and track brush transitions). Removing `CheckBox.settingsCheck` and all `<CheckBox>` elements from `SettingsModal.axaml` ensures zero unstyled checkboxes exist.
  - `ToggleButton.obsidianChip` supplies a custom `ControlTemplate` with the `6×6` status ellipse + content presenter inside a `CornerRadius="5"` rounded pill.
- **Windows WPF (`src/Tessel.App`)**:
  - Define `ObsidianToggleSwitchStyle` (`TargetType="ToggleButton"`), `ObsidianToggleChipStyle` (`TargetType="ToggleButton"`), and `SettingsGroupCardStyle` (`TargetType="Border"`) in `Themes/ObsidianTheme.xaml` using pure frozen-brush `DynamicResource` bindings and `ControlTemplate.Triggers`.
  - Replace all 12 `<CheckBox>` rows in `SettingsModal.xaml` with `<ToggleButton Style="{StaticResource ObsidianToggleSwitchStyle}" ... />` inside grouped cards, replace the 7 tile `<CheckBox>` items with `<ToggleButton Style="{StaticResource ObsidianToggleChipStyle}" ... />`, remove `SettingsCheckBoxStyle`, and apply `Style="{StaticResource ObsidianTextBoxStyle}"` (with compact padding/font-size) to all 7 inline `TextBox` inputs in `SettingsModal.xaml`.
- **macOS SwiftUI (`macos/Sources/TesselAppKit`)**:
  - Add `ObsidianToggleSwitchStyle: ToggleStyle`, `ObsidianToggleChipStyle: ToggleStyle`, and a lightweight `obsidianSettingsGroup` container helper in `SettingsModal.swift` (or `CustomControls.swift`), sourcing dimensions directly from `ObsidianDesignTokens` (`toggleSwitchTrackWidth`, etc.) and colors from `ObsidianTheme` with `.animation(.easeOut(duration: 0.14), value: configuration.isOn)`.
  - Apply `.toggleStyle(ObsidianToggleSwitchStyle())` to all 12 stacked boolean `Toggle` rows (with clean title + subtitle labels inside grouped cards) and `.toggleStyle(ObsidianToggleChipStyle())` to the 7 tile visibility `Toggle`s in a wrapping/adaptive grid.

## Risks / Tradeoffs

- **Tile-Visibility Guard Visual Sync**: When the user tries to disable the last remaining visible core tile, `SettingsViewModel` rejects the change and re-raises `PropertyChanged` with `true`. Both Avalonia `ToggleButton` and WPF `ToggleButton` bind `IsChecked` two-way (`Mode=TwoWay` by default on `ToggleButton.IsChecked`), so rejecting the setter in `SettingsViewModel` snaps the chip visually back to checked just like `CheckBox` did. *Mitigation*: Explicitly verify clicking the last visible tile chip in headless UI tests keeps `IsChecked == true` and surfaces `TileGuardMessage`.
- **Avalonia `ToggleSwitch` vs `ToggleButton` Template Parts**: Avalonia's built-in `ToggleSwitch` expects specific optional template parts (`PART_SwitchKnob`, `PART_MovingKnobs`) if drag-to-toggle is used, whereas a custom-templated `ToggleButton` (or `ToggleSwitch` with standard click toggling) is simpler, has zero internal knob-positioning side effects, and matches WPF `ToggleButton` 1:1. Using `ToggleButton.obsidianSwitch` with `AutomationProperties` / `ToggleButton` native `IsChecked` semantics (or `ToggleSwitch.obsidianSwitch` without conflicting part names) keeps behavior deterministic and bug-free in both live and headless runs. Let's use `ToggleButton` (`ToggleButton.obsidianSwitch` and `ToggleButton.obsidianChip`) on both Avalonia and WPF so click/Space/Enter toggling, two-way `IsChecked` guard snapping, and template transitions are 100% deterministic with zero framework knob overrides!
- **Platform Runner Boundaries**: Local verification runs on Linux (`dotnet build/test` for Core, Linux Headless Avalonia, and cross-compiled Windows `Tessel.sln -p:EnableWindowsTargeting=true -warnaserror`; plus offscreen Skia PNG render verification of Linux `SettingsModal`). Live Windows STA runtime execution and Apple Silicon Swift runtime execution are audited statically here and verified automatically on GitHub Actions CI (`windows-latest`, `macos-15`).

## Test Strategy & Design Decisions

1. **Tier 1 — Shared Control Design-Token Conformance (`tests/Tessel.Core.Tests`, `macos/Tests/TesselCoreTests`)**:
   - Parse `shared/design-tokens.json` `"controls"` in both C# (`CustomizationAndConformanceTests`) and Swift (`SharedConformanceTests`) and assert exact equality with `ObsidianControlTokens` / `ObsidianDesignTokens` (`trackWidth=34`, `trackHeight=18`, `trackCornerRadius=9`, `thumbDiameter=12`, `thumbInset=2`, `chipCornerRadius=5`, `chipIndicatorDiameter=6`, `groupCornerRadius=6`, `rowCornerRadius=5`).
2. **Tier 2 — Linux Avalonia Headless UI Control-Tree & Theme Tests (`tests/Tessel.Linux.Tests`)**:
   - Open `SettingsModal` across all 6 tabs in `AvaloniaHeadlessUiTests` using DI test doubles (`InMemorySettingsStore`, `FakeTelemetryProvider`, recording platform services) and assert:
     - **Zero `CheckBox` controls** exist anywhere in the `SettingsModal` visual/logical tree.
     - All **12** stacked boolean settings render as `ToggleButton` controls with class `obsidianSwitch`, non-null custom template, and `Border#SwitchTrack` matching `ObsidianControlTokens` (`34×18`).
     - All **7** dashboard tile visibility controls render as `ToggleButton` controls with class `obsidianChip`.
     - Programmatically toggling switches and chips updates `SettingsViewModel` live and enforces the `>= 1` visible tile guard (snapping the last chip back to checked).
     - Live theme/accent switching (`DaylightLight` + `Emerald`, `HighContrast` + `Rose`, `ObsidianDark` + `Cyan`) updates switch track and chip brushes dynamically with zero layout-cycle warnings.
   - Visually verify rendered Skia PNG snapshots of Linux `SettingsModal` (`General`, `Appearance`, `Telemetry`, `Notifications` tabs in `Obsidian Dark` and `Daylight Light`) to confirm modern aesthetic polish, alignment, and contrast.
3. **Tier 3 — Windows WPF STA UI Control-Tree Tests (`tests/Tessel.App.Tests`)**:
   - Extend `WpfThemeAndLayoutTests` / `CommandPaletteAndSettingsTests` to assert `ObsidianTheme.xaml` exposes `ObsidianToggleSwitchStyle`, `ObsidianToggleChipStyle`, and `SettingsGroupCardStyle`, and verify `SettingsModal` contains **zero `CheckBox` controls**, **12 `ToggleButton` switches** with `ObsidianToggleSwitchStyle`, **7 `ToggleButton` chips** with `ObsidianToggleChipStyle`, and that all Settings `TextBox` inputs use `ObsidianTextBoxStyle`.
   - Cross-compile `Tessel.sln -p:EnableWindowsTargeting=true -warnaserror` locally (zero warnings, zero errors) to guarantee Windows compilation parity.
4. **Tier 4 — macOS Swift Parity & Honest Reporting**:
   - Audit `macos/Sources/TesselCore/DesignTokens.swift`, `macos/Sources/TesselAppKit/SettingsModal.swift`, and `macos/Tests/TesselCoreTests/SharedConformanceTests.swift` for exact Swift syntax, token parity, and zero bare `.checkbox` `Toggle` calls in `SettingsModal.swift`; record exact Linux-host vs CI runner execution boundaries honestly in `docs/spec-reviews/settings-modern-controls.md`.
