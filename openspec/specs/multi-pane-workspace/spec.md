# multi-pane-workspace Specification

## Purpose

Define Tessel's VS Code / tiling-WM binary split-tree multi-pane workspace across Windows WPF and macOS SwiftUI, including `PaneWorkspaceEngine`, single-local-pane visual invariance, `Ctrl+N`/`Cmd+N` Device Selector with inline TOFU pairing, keyboard navigation/move/resize/maximize/close shortcuts, focused-pane process scoping, persistence, and resilient offline reconnect behavior.

## Requirements

### Requirement: Shared Binary Split-Tree Pane Engine (`PaneWorkspaceEngine`)
Both `src/Tessel.Core` (C#) and `macos/Sources/TesselCore` (Swift) MUST implement a deterministic binary split-tree workspace engine (`PaneWorkspaceEngine`) mapping one device per leaf pane, embedding Tessel's zero-scroll `BentoGridPackingSolver` inside each pane's allocated rectangle, and passing 100% of `shared/conformance-tests/pane-workspace.json`.

#### Scenario: Opening a new device auto-splits the focused pane along its longer axis
- **WHEN** the focused pane rectangle has `width >= height` (or `height > width`) and the user opens a new device via `Ctrl+N` / `Cmd+N`
- **THEN** `PaneWorkspaceEngine` splits the focused leaf horizontally (`Horizontal`, side-by-side) when `width >= height` or vertically (`Vertical`, stacked) when `height > width` at ratio `0.5` (inverting axis if `Shift+Enter` is pressed), focuses the new leaf, and every leaf fills its rectangle with zero scrollbars and zero overlap

#### Scenario: Selecting an already-open device focuses its existing pane without duplicating it
- **WHEN** the user selects a device in the Device Selector that is already open in the workspace tree
- **THEN** `PaneWorkspaceEngine` moves focus to that device's existing pane (unmaximizing if another pane was maximized) without creating a duplicate pane or duplicate network connection

### Requirement: Single-Local-Pane Visual Invariance and Slim Obsidian Pane Headers
When the workspace contains only a single Local device pane, the application MUST hide pane header chrome so the dashboard renders identically to single-device Tessel. Whenever multiple panes are open or a remote device is shown, each pane MUST render a slim `22px`/`22pt` Obsidian header bar displaying device name, OS tag, connection status indicator/latency, active focus border accent, maximize toggle, and close button.

#### Scenario: Lone local pane hides pane chrome
- **WHEN** the workspace root is a single leaf with `DeviceId == "local"`
- **THEN** `ShowPaneHeaders` evaluates to `false` and the dashboard renders directly beneath the 32px/32pt window titlebar with zero pane header overhead

#### Scenario: Multi-pane or remote workspace displays slim Obsidian pane headers
- **WHEN** two or more panes are open, or a single remote device pane is displayed
- **THEN** each pane renders a `22px`/`22pt` Obsidian header showing device name, connection status dot/latency (or `RECONNECTING`), maximize/restore control, close control, and an active cyan focus border on the focused pane

### Requirement: Keyboard-First Pane Navigation, Structural Move, Resize, Maximize, and Close
Both Windows and macOS Tessel apps MUST keep `Ctrl+T`/`Cmd+T` for Always-on-Top and provide keyboard pane controls: `Ctrl+N`/`Cmd+N` (Device Selector), `Alt+Arrows`/`Option+Arrows` (focus), `Alt+Shift+Arrows`/`Option+Shift+Arrows` (structural move/re-split), `Alt+=`/`Alt+-` (`Option+=`/`Option+-`) and splitter drag (resize `[0.15, 0.85]`), `Ctrl+E`/`Cmd+E` (maximize toggle), and `Ctrl+W`/`Cmd+W` (modal-first close with last-pane Local fallback).

#### Scenario: User navigates, structurally moves, resizes, maximizes, and closes panes via keyboard
- **WHEN** panes `[Local | ServerA]` are open side-by-side with `ServerA` focused and the user presses `Alt+Shift+Up` (`Option+Shift+Up`), then `Alt+=` (`Option+=`), then `Ctrl+E` (`Cmd+E`), then `Alt+Down` (`Option+Down`), then `Ctrl+W` (`Cmd+W`)
- **THEN** `Alt+Shift+Up` reorganizes the split vertically into `[ServerA / Local]`, `Alt+=` grows `ServerA` to `0.55`, `Ctrl+E` maximizes `ServerA` while `Local` keeps recording sparkline ticks, `Alt+Down` unmaximizes and focuses `Local`, and `Ctrl+W` closes `Local` leaving `ServerA` (and a subsequent `Ctrl+W` falls back cleanly to `Local` without exiting Tessel)

### Requirement: Searchable Device Selector (`Ctrl+N` / `Cmd+N`) and Inline Pairing Modal
Pressing `Ctrl+N` (Windows) or `Cmd+N` (macOS) MUST open a `Ctrl+P`-style searchable Device Selector overlay listing `This Device (Local)`, mDNS-discovered LAN agents, and saved remote devices, supporting direct `host[:port]` entry in the search box and inline TOFU SHA-256 certificate fingerprint verification and token entry when pairing a new remote device.

#### Scenario: User types a manual Tailscale/LAN host in Ctrl+N and pairs inline
- **WHEN** the user opens `Ctrl+N` / `Cmd+N`, types `"100.64.1.12"` (or `"nas.local:7483"`), presses `Enter`, verifies the displayed SHA-256 certificate fingerprint, enters the agent's pairing token, and confirms
- **THEN** Tessel verifies the token over TLS 1.3, pins the fingerprint in persisted device metadata, stores the token in the OS credential store (`ICredentialStore`), opens a live split pane for that device, and reconnects automatically on future sessions without re-prompting

### Requirement: Workspace Persistence and Disconnected Remote Pane Resilience
Tessel MUST persist both the saved/paired remote device directory (storing tokens in Windows DPAPI / macOS Keychain rather than plaintext JSON) and the open split-pane tree layout in platform settings across restarts. When a remote agent disconnects or is unreachable at startup, its pane MUST stay open displaying dimmed last-known readings (or waiting placeholder), a `RECONNECTING` badge, and automatic exponential-backoff reconnection.

#### Scenario: Remote server reboots while monitored in a split pane
- **WHEN** an active remote pane loses its TCP/TLS connection while the user is monitoring it
- **THEN** the pane stays in its exact split position, dims its last known telemetry values, displays a `RECONNECTING` status indicator, retries with exponential backoff in the background, and resumes live telemetry automatically once the agent returns online
