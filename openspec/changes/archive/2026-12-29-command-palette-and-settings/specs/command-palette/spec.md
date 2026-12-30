# command-palette Specification

## Purpose

Defines Tessel's VS Code-style `Ctrl+Shift+P` / `⌘⇧P` Command Palette overlay, fuzzy search and MRU ranking engine, canonical command catalog across Settings/App/Navigation/Workspace/Telemetry/Updates, and live customizable shortcut display across Windows WPF and macOS SwiftUI.

## ADDED Requirements

### Requirement: Command Palette Modal Overlay and Keyboard Ergonomics
Both Windows (`src/Tessel.App`) and macOS (`macos/Sources/TesselAppKit`) apps MUST provide an in-window Command Palette modal opened by `Ctrl+Shift+P` (Windows) or `⌘⇧P` (macOS, or the user's remapped shortcut) and from the top-left `TESSEL` dropdown menu, supporting immediate search input focus, `Up`/`Down` list navigation, `Enter` execution, `Esc` or backdrop-click dismissal, and modal mutual exclusivity.

#### Scenario: User opens Command Palette with Ctrl+Shift+P / Cmd+Shift+P and executes a command
- **WHEN** the user presses `Ctrl+Shift+P` (Windows) or `⌘⇧P` (macOS), types a fuzzy query such as `"noti"`, and presses `Enter`
- **THEN** the Command Palette focuses its search box immediately on open, filters matching commands live (ranking `"Settings: Notifications"` at the top), closes the palette on `Enter`, executes the selected command (opening Settings directly on the Notifications tab), and records that command at the front of the MRU recent list

#### Scenario: Empty search query ranks recently used commands first
- **WHEN** the user opens the Command Palette with an empty search query after previously executing commands
- **THEN** the most recently executed commands appear at the top of the list in MRU order followed by the remaining commands in canonical order, each showing its category badge and live formatted keyboard shortcut hint

### Requirement: Comprehensive Canonical Command Catalog
The Command Palette MUST expose a flat, fuzzy-searchable catalog across Settings & App, Navigation & Tools, Workspace & Panes, and Telemetry & Display commands identically on Windows and macOS.

#### Scenario: Command catalog includes all core customization, workspace, telemetry, and app lifecycle actions
- **WHEN** the Command Palette is queried or inspected on Windows or macOS
- **THEN** it provides executable commands for `Open Settings` plus direct jumps to all 6 Settings tabs (`General`, `Appearance`, `Telemetry`, `Notifications`, `Shortcuts`, `Updates & About`), `Toggle Always on Top`, `Check for Updates`, `Restart Tessel`, `Quit Tessel`, `Open Device Selector`, `Open Process Picker`, `Refresh Local & Remote Sensors`, `Copy System Telemetry Snapshot`, `Open Settings File in Explorer / Finder`, `Toggle Maximize Focused Pane`, `Close Focused Pane`, `Reset Workspace to Single Local Pane`, `Reset Window Size & Position`, `Focus Pane: Left / Right / Up / Down`, `Sampling Cadence: 0.5s / 1s / 2s`, `Toggle CPU Cores: Physical / Logical`, `Toggle Temperature Unit (°C / °F)`, `Clear Telemetry History Graphs`, `Pause / Resume Live Polling`, and `Switch Theme` for all 4 theme presets

### Requirement: Deterministic Cross-Platform Fuzzy Matching (`CommandPaletteEngine`)
Both `src/Tessel.Core` (C#) and `macos/Sources/TesselCore` (Swift) MUST implement a pure deterministic `CommandPaletteEngine` passing 100% of `shared/conformance-tests/command-palette.json`, matching case-insensitively across command title, category, and keywords while respecting MRU boosts and deterministic tie-breaking.

#### Scenario: C# and Swift produce identical ranked results for fuzzy queries
- **WHEN** `CommandPaletteEngine.Search(query, recentIds)` runs in C# and Swift for empty queries, prefix queries, word-boundary acronyms, keyword queries, and non-matching queries
- **THEN** both platforms return the exact same ordered list of command IDs matching `shared/conformance-tests/command-palette.json`
