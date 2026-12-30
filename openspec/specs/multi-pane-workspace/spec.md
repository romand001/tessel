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
- **THEN** each pane renders a `22px`/`22pt` Obsidian header showing device name, OS tag, connection status dot and badge (`LOCAL`, `<N> ms`, `ONLINE`, `CONNECTING`, `RECONNECTING`, `AUTH FAILED`, `CERT MISMATCH`, or `OFFLINE`), maximize/restore control, close control, an active cyan focus border on the focused pane, click-anywhere pane focus, and `4px`/`4pt` draggable splitters clamped to `[0.15, 0.85]`

#### Scenario: Narrow split pane enters MiniStrip without collapsing the window titlebar
- **WHEN** an individual split pane narrows below `380px`/`380pt` while the overall window width remains `>= 380px`/`380pt`
- **THEN** only that narrow pane switches internally to `MiniStripView` while the window-level `IsWindowMiniStrip` flag remains `false` so the main 32px/32pt titlebar brand stays intact

### Requirement: Keyboard-First Pane Navigation, Structural Move, Resize, Maximize, and Close
Both Windows and macOS Tessel apps MUST keep `Ctrl+T`/`Cmd+T` for Always-on-Top and provide keyboard pane controls: `Ctrl+N`/`Cmd+N` (Device Selector), `Alt+Arrows`/`Option+Arrows` (focus), `Alt+Shift+Arrows`/`Option+Shift+Arrows` (structural move/re-split), `Alt+=`/`Alt+-` (`Option+=`/`Option+-`) and splitter drag (resize `[0.15, 0.85]` in `0.05` keyboard steps), `Ctrl+E`/`Cmd+E` (maximize toggle), and `Ctrl+W`/`Cmd+W` (modal-first close with last-pane Local fallback).

#### Scenario: User navigates, structurally moves, resizes, maximizes, and closes panes via keyboard
- **WHEN** panes `[Local | ServerA]` are open side-by-side with `ServerA` focused and the user presses `Alt+Shift+Up` (`Option+Shift+Up`), then `Alt+=` (`Option+=`), then `Ctrl+E` (`Cmd+E`), then `Alt+Down` (`Option+Down`), then `Ctrl+W` (`Cmd+W`)
- **THEN** `Alt+Shift+Up` reorganizes the split vertically into `[ServerA / Local]`, `Alt+=` grows `ServerA` to `0.55`, `Ctrl+E` maximizes `ServerA` while `Local` keeps recording sparkline ticks, `Alt+Down` unmaximizes and focuses `Local`, and `Ctrl+W` closes `Local` leaving `ServerA` (and a subsequent `Ctrl+W` falls back cleanly to `Local` without exiting Tessel)

#### Scenario: macOS accepts physical resize keyCodes and Ctrl aliases for workspace shortcuts
- **WHEN** a macOS user presses `Option+=` or `Option+-` (which produce `≠`/`–` characters on macOS keyboards) or uses `Ctrl` in place of `Cmd` for `T`/`N`/`P`/`W`/`E`
- **THEN** physical keyCode matching (`24`/`69` and `27`/`78`) resizes the focused pane reliably and `Ctrl`-prefixed global shortcuts invoke the same workspace actions as `Cmd`

### Requirement: Searchable Device Selector (`Ctrl+N` / `Cmd+N`) and Inline Pairing Modal
Pressing `Ctrl+N` / `Cmd+N` MUST open a searchable Device Selector listing Local, saved remotes, discovered agents, merged SSH-installable hosts (`~/.ssh/config`, mDNS, on-demand LAN probes), and manual `host[:port]` or bare-alias SSH install entries, MUST trigger fast discovery on open with an explicit `Scan LAN` button and scan status, and MUST support `Shift+Enter`, backdrop/two-step dismissal, and inline TOFU pairing.

#### Scenario: User types a manual Tailscale/LAN host in Ctrl+N and pairs inline
- **WHEN** the user opens `Ctrl+N` / `Cmd+N`, types `"100.64.1.12"` (or `"nas.local:7483"`), presses `Enter` (or `Shift+Enter` to invert the split axis), verifies the displayed SHA-256 certificate fingerprint, enters the agent's pairing token, and confirms
- **THEN** Tessel verifies the token over TLS, pins the fingerprint in persisted device metadata, stores the token in the OS credential store (`ICredentialStore`), opens a live split pane for that device, and reconnects automatically on future sessions without re-prompting

#### Scenario: User cancels inline pairing before closing Device Selector
- **WHEN** the Device Selector is in inline pairing mode and the user presses `Esc` or `Ctrl+W`/`Cmd+W` (or clicks Cancel)
- **THEN** the first dismissal cancels pairing and returns focus to the searchable device list, and a second `Esc`/`Ctrl+W`/`Cmd+W` (or clicking the backdrop scrim) closes the Device Selector modal

#### Scenario: User opens Device Selector and sees SSH config and nearby LAN hosts or clicks Scan LAN
- **WHEN** the user opens `Ctrl+N` / `Cmd+N` with `~/.ssh/config` hosts or nearby SSH-reachable LAN machines (or clicks `Scan LAN`, or types a bare alias like `"pve"` or `"admin@nas:2222"`)
- **THEN** Tessel triggers a fast non-blocking neighbor/config discovery refresh on open, merges SSH config aliases/usernames/ports with probed LAN OS tags into deduplicated `INSTALL` rows that pre-fill `SSH USER` and `SSH PORT` when activated, runs a bounded `/24` subnet sweep only when `Scan LAN` is clicked while showing scanning status, and offers a manual SSH install row for bare aliases or `user@host[:port]` inputs without altering `host[:port]` endpoint parsing

### Requirement: Workspace Persistence, Disconnected Resilience, and Permanent Auth/Pin Errors
Tessel MUST persist saved remote device metadata (storing tokens in OS credential stores rather than plaintext JSON) and split-pane layout across restarts. Transient remote disconnects MUST keep the pane open at dimmed (`0.45`) opacity with a `RECONNECTING` badge and exponential backoff, while permanent failures (`AUTH FAILED`, `CERT MISMATCH`, or missing stored token) MUST halt automatic retries and display the specific error badge.

#### Scenario: Remote server reboots while monitored in a split pane
- **WHEN** an active remote pane loses its TCP/TLS connection while the user is monitoring it
- **THEN** the pane stays in its exact split position, dims its last known telemetry values (`0.45` opacity), displays a `RECONNECTING` status indicator, retries with exponential backoff in the background, and resumes live telemetry automatically once the agent returns online

#### Scenario: Remote pane encounters certificate mismatch or invalid token
- **WHEN** a saved remote pane fails to connect with `CertificateMismatch`, `AuthFailed`, or a missing stored credential token
- **THEN** the pane remains dimmed displaying `CERT MISMATCH` or `AUTH FAILED`, stops automatic background reconnection retries instead of looping indefinitely, and exposes an inline `RE-PAIR` action in the pane header (and `Re-pair` / `Forget` controls in the Device Selector) so the user can update the pinned fingerprint/token or remove the saved device cleanly

### Requirement: Saved Device Management, Network SSH Install, and Agent Update From App
Both Windows and macOS apps MUST provide UI controls in the Device Selector and pane headers to forget saved devices (with inline two-step confirmation, clearing `settings.json` and OS credentials), re-pair saved devices, discover bare LAN hosts (`_ssh._tcp`) to push-install `tessel-agent` via SSH (verifying `SHA256SUMS.txt` or uploading a local archive, with copyable one-liner fallback), and update outdated agents using live app version comparison.

#### Scenario: User forgets or re-pairs a saved remote device from Device Selector
- **WHEN** the user triggers Forget (`✕` → `Sure?`, or pressing `Delete` twice) on a saved remote device, or clicks `Re-pair` on a saved device (or `RE-PAIR` in an errored pane header)
- **THEN** the first Forget click/keypress arms an inline red `Sure?` confirmation (canceled if selection or query changes) and the second closes any open pane, deletes its token from DPAPI/Keychain, and removes it from `settings.json`; `Re-pair` re-probes its TLS leaf certificate and opens the inline TOFU pairing form while preserving any saved non-secret `SshUsername` / `SshPort` metadata

#### Scenario: User installs or updates tessel-agent on a LAN device via SSH from the app
- **WHEN** the user selects a discovered `_ssh._tcp` LAN host (`INSTALL`), an outdated connected pane (`↑ UPDATE`), or a saved device's `Update` action, provides SSH target credentials (pre-filled from saved `SshUsername`/`SshPort` when available), and confirms
- **THEN** Tessel probes the remote OS over SSH (supporting Linux/macOS POSIX shell and Windows OpenSSH PowerShell targets), deploys the matching `tessel-agent` binary verified against `SHA256SUMS.txt` (surfacing a clear warning if falling back from system service to user-mode background launch), persists optional `SshUsername`/`SshPort`, parses `tessel-agent status` output, and auto-pairs or reconnects the pane while keeping `tessel-wire/1` strictly read-only

#### Scenario: POSIX SSH install script uses LF-only line endings and avoids startup/privilege failures
- **WHEN** Tessel builds and streams a POSIX SSH install/update script (`BuildPosixSshInstallScript`) from any host OS (including Windows) to a Linux or macOS target via `ssh ... sh -s`
- **THEN** the generated script MUST contain strictly LF (`\n`) line endings with zero CR (`\r`) characters, MUST validate `[ -d /run/systemd/system ]` before installing a systemd service, MUST support `root` SSH sessions as well as `(ALL)` and `(root)`-only passwordless `sudo` when executing `tessel-agent status`, MUST execute `tessel-agent status` before starting or restarting the background service across Linux systemd, Linux user-fallback, macOS LaunchAgent, and Windows OpenSSH PowerShell targets so first-run identity files never race, and MUST detect active Linux host firewalls (`ufw`/`firewalld`) blocking the agent TCP port to surface an actionable non-destructive warning in the deployment summary
