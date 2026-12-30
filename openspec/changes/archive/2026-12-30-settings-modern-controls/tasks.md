# Tasks: Modern Obsidian Controls in Settings & UI Control-Style Governance

## 1. Stage 1 & Stage 2 — Spec Submission & Independent Spec Review Gate

- [x] 1.1 Author OpenSpec change `settings-modern-controls` (`proposal.md`, `design.md` with `## Test Strategy & Design Decisions`, 4 MODIFIED capability specs, `tasks.md`), initialize `docs/spec-reviews/settings-modern-controls.md` with `PENDING` statuses and Verification Rubric, and confirm `openspec validate --all --strict` exits `0`.
- [x] 1.2 Obtain Independent Spec Review sign-off (`Spec Review Status: APPROVED` in `docs/spec-reviews/settings-modern-controls.md`) from an Independent Spec Reviewer distinct from the Spec Author before starting implementation tasks.

## 2. Stage 3A — Shared Control Design Tokens & Core Conformance

- [x] 2.1 Add canonical `controls` geometry tokens (`toggleSwitch`, `toggleChip`, `settingsRow`) to `shared/design-tokens.json`, mirror them in `src/Tessel.Core/ThemeCatalog.cs` (`ObsidianControlTokens`) and `macos/Sources/TesselCore/DesignTokens.swift` (`ObsidianDesignTokens`), and add conformance assertions in `tests/Tessel.Core.Tests/CustomizationAndConformanceTests.cs` and `macos/Tests/TesselCoreTests/SharedConformanceTests.swift`.

## 3. Stage 3B — Modern Obsidian Settings Controls Across All Three Platforms

- [x] 3.1 Linux Avalonia (`src/Tessel.Linux.App`): Add `ToggleButton.obsidianSwitch`, `ToggleButton.obsidianChip`, and `Border.settingsGroup` styles to `Themes/ObsidianStyles.axaml`, remove legacy `CheckBox.settingsCheck`, and migrate all 12 boolean switch rows and 7 tile visibility toggles in `Views/SettingsModal.axaml` to grouped modern Obsidian toggle switches and toggle chips.
- [x] 3.2 Windows WPF (`src/Tessel.App`): Add `ObsidianToggleSwitchStyle`, `ObsidianToggleChipStyle`, and `SettingsGroupCardStyle` to `Themes/ObsidianTheme.xaml`, remove `SettingsCheckBoxStyle`, migrate all 12 boolean switch rows and 7 tile visibility toggles in `Views/SettingsModal.xaml`, and apply `ObsidianTextBoxStyle` to all 7 inline Settings `TextBox` inputs.
- [x] 3.3 macOS SwiftUI (`macos/Sources/TesselAppKit`): Add `ObsidianToggleSwitchStyle`, `ObsidianToggleChipStyle`, and `ObsidianSettingsGroup` backed by `ObsidianDesignTokens` and dynamic `ObsidianTheme` colors, and migrate all 12 boolean switches and 7 tile visibility toggles in `SettingsModal.swift`.

## 4. Stage 3C — Automated UI Control-Style Tests & Visual Render Verification

- [x] 4.1 Extend `tests/Tessel.Linux.Tests/AvaloniaHeadlessUiTests.cs` and `tests/Tessel.App.Tests/{WpfThemeAndLayoutTests,CommandPaletteAndSettingsTests}.cs` to assert zero `CheckBox` controls in `SettingsModal`, exact switch/chip counts, custom Obsidian control templates matching `ObsidianControlTokens` geometry, interactive toggling + tile-guard snapback, live theme/accent updates, and Windows `ObsidianTextBoxStyle` usage.
- [x] 4.2 Run `bash scripts/verify-linux.sh` and `dotnet build Tessel.sln -p:EnableWindowsTargeting=true -warnaserror`, and capture/inspect offscreen Skia PNG renders of Linux `SettingsModal` across tabs and light/dark themes to verify visual polish.

## 5. Stage 4 & Stage 5 — Independent Verification Gate, Archive & Final Checks

- [x] 5.1 Complete Independent Verification Gate (`Verification Status: PASSED` in `docs/spec-reviews/settings-modern-controls.md`) auditing all automated verification suites, cross-platform builds/diffs, control-tree assertions, and Verification Rubric items with honest environment reporting.
- [x] 5.2 Reconcile all checkboxes, archive `settings-modern-controls` cleanly into `openspec/changes/archive/` syncing delta specs into `openspec/specs/`, and run final `bash scripts/verify-linux.sh` and Windows cross-target build checks confirming exit `0`.
