# testing-architecture Delta Specification

## MODIFIED Requirements

### Requirement: Non-Elevated STA WPF and ViewModel Test Suite
The solution MUST include an automated STA WPF test suite (`tests/Tessel.App.Tests`) running without elevation or interactive dialogs to verify live dynamic themes, zero-scroll synchronous layout, Silicon Die toggling, Thermals & Power rendering, pressable `TESSEL` titlebar menu, Command Palette, 6-tab Settings modal (including custom Obsidian interactive control styles), keyboard navigation, branding, and isolated settings migration.

#### Scenario: Zero-scroll layout, Silicon Die, and modal workflows are tested without elevation
- **WHEN** `tests/Tessel.App.Tests` instantiates `MainWindow`, `BentoGridView`, `MiniStripView`, `CoreMatrixControl`, `CommandPaletteModal`, `SettingsModal`, and process/device modals using injected test doubles across wide (`LeftAnchored`), square/tall (`TopAnchored`), short-wide (`HorizontalRibbon`), and narrow (`MiniStrip`) viewports with both `6`-tile and `7`-tile NPU configurations
- **THEN** all views measure and arrange with zero vertical or horizontal scrollbars, zero tile overlap, zero viewport overflow, responsive `Physical`/`Logical` and `Full`/`Compact`/`Micro` transitions, live theme/accent switching, `Ctrl+Shift+P` Command Palette execution, `Ctrl+,` 6-tab Settings live-apply, `Ctrl+T`/`0.5s`/`1s`/`2s` switching, and deterministic `Ctrl+P`/`Alt+Left`/`Alt+Right`/`Enter`/`Esc`/`Ctrl+W` modal flows

#### Scenario: Tessel branding, 6-frame icon, dynamic titlebar chrome, and isolated settings migration are verified
- **WHEN** `tests/Tessel.App.Tests` inspects `MainWindow`, `Tessel.ico`, and `SettingsStore` inside isolated temp directories across wide, narrow non-MiniStrip, and MiniStrip widths
- **THEN** `MainWindow` shows `Title == "Tessel"`, the pressable top-left `TESSEL` dropdown menu button (`TesselLogoMark` + `"TESSEL"` collapsing wordmark text in `MiniStrip` while keeping the logo clickable) with `Minimize`, `Maximize`, and `Close` visible and unclipped inside window bounds across all widths down to `240px`, `Tessel.ico` contains valid `16/24/32/48/64/256` icon frames, and `SettingsStore` verifies one-time non-destructive legacy fallback and backward-compatible schema migration without touching real user `%LocalAppData%` files

#### Scenario: Settings modal control styles and zero legacy checkboxes are verified
- **WHEN** `tests/Tessel.App.Tests` inspects `ObsidianTheme.xaml` and the instantiated `SettingsModal` control tree
- **THEN** `ObsidianTheme.xaml` exposes `ObsidianToggleSwitchStyle`, `ObsidianToggleChipStyle`, and `SettingsGroupCardStyle`, `SettingsModal` contains zero `CheckBox` elements, all 12 boolean switch controls use `ObsidianToggleSwitchStyle`, all 7 tile-visibility controls use `ObsidianToggleChipStyle`, and all Settings `TextBox` inputs use `ObsidianTextBoxStyle`

### Requirement: Headless Linux Avalonia UI, Telemetry, and Verification Suite (`tests/Tessel.Linux.Tests`)
The solution MUST include an automated Linux test suite (`tests/Tessel.Linux.Tests`) powered by `Avalonia.Headless.XUnit` running without root privileges or a display server to verify Linux Avalonia UI layout, themes, modals (including custom Obsidian Settings control styling), multi-pane workspace workflows, branding, synthetic and live `/proc`/`/sys` telemetry, and Linux XDG/credential/updater platform services, executed deterministically by `scripts/verify-linux.sh`.

#### Scenario: Linux desktop UI, telemetry, and service tests run headlessly in CI
- **WHEN** `bash scripts/verify-linux.sh` runs on Ubuntu/Linux (or `dotnet test tests/Tessel.Linux.Tests` runs on Windows/Linux) without an active X11/Wayland compositor
- **THEN** `Avalonia.Headless.XUnit` verifies zero-scroll `BentoPackingPanel` and `MainWindow` across `LeftAnchored`, `TopAnchored`, `HorizontalRibbon`, and `MiniStrip` (`240×320`) with `6`/`7`-tile and custom tile subsets, custom Skia controls, pressable `TESSEL` titlebar menu, live 4-theme / 5-accent switching, `Ctrl+Shift+P` Command Palette, 6-tab `SettingsModal`, `Ctrl+N` Device Selector, `Ctrl+P` Process Picker/Detail, synthetic & live Linux `/proc`/`/sys` telemetry, and Linux platform services with zero errors and zero warnings

#### Scenario: Linux Settings modal enforces modern Obsidian toggle controls and visual parity
- **WHEN** `tests/Tessel.Linux.Tests` renders `SettingsModal` across all tabs and theme/accent combinations in `Avalonia.Headless.XUnit`
- **THEN** the test asserts zero `CheckBox` controls exist in `SettingsModal`, verifies all 12 `ToggleButton.obsidianSwitch` controls match `ObsidianControlTokens` track dimensions (`34×18`) and all 7 `ToggleButton.obsidianChip` tile toggles update `SettingsViewModel` and respect the `>= 1` visible-tile guard, and confirms live theme/accent changes update rendered switch and chip brushes with zero layout-cycle warnings
