# Proposal: Network Remote Telemetry Protocol, Headless Agents, and Multi-Pane Workspace

## Why

Tessel currently monitors only the single local Windows or macOS machine on which the desktop application runs. Engineers, homelab operators, and multi-machine developers routinely run workloads across Linux servers, secondary Windows workstations, and Macs simultaneously and need a low-overhead way to watch live hardware sensors and inspect per-process metrics across multiple networked machines inside one unified Obsidian Telemetry window.

Existing remote monitors force an awkward tradeoff: poll-heavy REST/JSON daemons (Glances) waste CPU and bandwidth at sub-second intervals, full observability stacks (Netdata/Prometheus) impose heavy RAM footprints (~100–350 MB) and web dashboards, and generic cross-platform Go/Python agents sacrifice deep native hardware telemetry (Windows PawnIO temperatures/wattage/Ryzen SMU/NPU and Apple Silicon IOReport/IOHID/AppleSMC sensors).

By designing a minimal, zero-dependency binary wire protocol (`tessel-wire/1`: TLS 1.3 + length-prefixed integer-keyed CBOR frames splitting static hardware manifests from compact numeric ticks and demand-driven read-only process streams), shipping platform-native lightweight headless agents across Linux (Rust), Windows (C#), and macOS (Swift), and introducing a VS Code / tiling-WM binary split-pane workspace inside both native Tessel desktop apps, users can monitor local and networked machines side by side at ~0.3 KB/s per device with zero scrollbars and full keyboard-first navigation.

## What Changes

- **Tessel Remote Protocol (`tessel-wire/1`) & Shared Conformance**:
  - Define canonical length-prefixed framing (`[4B uint32 BE length][1B msgType][CBOR payload]`, 4 MiB frame cap) over raw TLS 1.3 TCP (default port `7483`).
  - Implement a zero-dependency RFC 8949 canonical integer-keyed CBOR codec and `tessel-wire/1` message encoder/decoder identically across `src/Tessel.Core` (C#), `macos/Sources/TesselCore` (Swift), and `agent/linux` (Rust), verified by golden byte vectors in `shared/conformance-tests/remote-protocol.json`.
  - Split static device metadata (`ServerManifest`, sent once on handshake) from compact dynamic numeric ticks (`TelemetryTick`), global cadence updates (`SetCadence`), keepalive latency probes (`Ping`/`Pong`), structured errors (`Error`), and strictly read-only demand-driven process streaming (`ProcessSubscribe` / `ProcessUnsubscribe` → `ProcessListTick` / `SingleProcessTick`).
  - Authenticate every session with TLS 1.3 self-signed certificate SHA-256 fingerprint pinning (TOFU) plus a constant-time verified pre-shared pairing token, paired with `_tessel._tcp.local.` mDNS LAN discovery and manual `host[:port]` connectivity (for VPN/Tailscale/cross-subnet hosts).
- **Platform-Native Headless Agents (`tessel-agent`)**:
  - **Linux (`agent/linux`, Rust)**: Lightweight static binary (`x86-64` and `ARM64`) using `rustls` TLS 1.3, mDNS announcement, `/proc`, `/sys/class/hwmon`, `/sys/class/drm` (plus optional NVML/sysfs GPU telemetry), demand-driven sampling (idle near `0%` CPU with zero clients), `systemd` unit, one-line install script (`scripts/install-linux-agent.sh`), and `scripts/verify-linux-agent.sh`.
  - **Windows (`src/Tessel.Agent`, C# / .NET 10)**: Dedicated headless Windows Service / console host reusing Tessel's `CompositeTelemetryProvider` (PawnIO / `LibreHardwareMonitorLib`) and `ProcessTelemetryProvider` over `tessel-wire/1` with self-signed TLS + token persistence and mDNS announcement.
  - **macOS (`macos/Sources/TesselAgent`, Swift)**: Dedicated headless executable + `launchd` LaunchAgent template reusing `CTesselSensors`, `MacOsTelemetryProvider`, and `MacOsProcessTelemetryProvider` over `Network.framework` TLS 1.3 + Bonjour `_tessel._tcp` announcement.
- **VS Code / Tiling-WM Multi-Pane Workspace (Windows WPF + macOS SwiftUI)**:
  - Implement a pure, deterministic binary split-tree engine (`PaneWorkspaceEngine` / `PaneNode`) in `src/Tessel.Core` and `macos/Sources/TesselCore` validated by `shared/conformance-tests/pane-workspace.json`.
  - Host one device per pane, embedding Tessel's zero-scroll `BentoGridPackingSolver` (`LeftAnchored` / `TopAnchored` / `HorizontalRibbon` / `MiniStrip`) sized to each pane's bounds, with a slim 22px/22pt Obsidian pane header (device name, OS tag, connection dot/latency, maximize & close buttons, active focus accent) that **hides completely when only a single Local pane is open**.
  - Add keyboard-first multi-pane shortcuts across Windows and macOS without breaking existing bindings:
    - `Ctrl+T` / `Cmd+T`: unchanged (**Always-on-Top `PIN`**).
    - `Ctrl+N` / `Cmd+N`: **Device Selector** (`Ctrl+P`-style searchable palette showing Local, mDNS-discovered LAN agents, and saved devices; typing an `ip[:port]` pairs a new remote device inline; selecting an already-open device focuses its existing pane; otherwise auto-splits the focused pane along its longer axis, with `Shift+Enter` flipping split orientation).
    - `Alt+Arrows` / `Option+Arrows`: spatial neighbor pane focus (auto-unmaximizes when maximized).
    - `Alt+Shift+Arrows` / `Option+Shift+Arrows`: i3/tiling-WM structural move (swaps with an adjacent sibling in that direction, or extracts and re-splits along the target edge).
    - `Alt+=` / `Alt+-` (`Option+=` / `Option+-`): grow/shrink the focused pane's split ratio by `5%` clamped to `[0.15, 0.85]` (+ draggable mouse splitters).
    - `Ctrl+E` / `Cmd+E`: toggle maximize/restore on the focused pane while background panes continue receiving ticks so 60s sparkline histories stay continuous.
    - `Ctrl+W` / `Cmd+W`: close active modal first; else close focused pane (focusing sibling); on the last remaining pane, a remote pane falls back to Local and a lone Local pane is a no-op.
    - `Ctrl+P` / `Cmd+P`: opens the Process Picker & read-only Process Detail modal scoped to the **currently focused pane's device** (local or remote).
  - Persist both saved/paired remote devices (tokens protected via Windows DPAPI / macOS Keychain via `ICredentialStore` / `CredentialStoring`) and the open split-pane tree layout across restarts; keep disconnected remote panes open with dimmed last readings, a `RECONNECTING` indicator, and exponential backoff auto-reconnect.
- **Triple-Platform CI Parity**:
  - Extend `.github/workflows/ci.yml` with a `linux-agent-verify` job (`ubuntu-latest`) running `bash scripts/verify-linux-agent.sh` alongside `windows-verify` and `macos-verify`.

## Capabilities

### New Capabilities
- `remote-protocol`: Canonical `tessel-wire/1` TLS 1.3 + length-prefixed integer-keyed CBOR wire protocol, TOFU cert pinning + pre-shared token auth, static manifest / dynamic tick separation, demand-driven read-only process streaming, `_tessel._tcp` mDNS discovery, and C#/Swift/Rust wire conformance vectors.
- `headless-agent`: Dedicated platform-native lightweight headless `tessel-agent` daemons for Linux (Rust), Windows (C#), and macOS (Swift) with demand-driven sampling, strict read-only scope, owner-only token/cert storage, and service/installer scripts.
- `multi-pane-workspace`: Shared binary split-tree pane engine (`PaneWorkspaceEngine`), single-local-pane visual invariance, 22px/22pt Obsidian pane headers, `Ctrl+N`/`Cmd+N` Device Selector & inline pairing modal, `Alt+Arrows`/`Alt+Shift+Arrows`/`Alt+=`/`Alt+-`/`Ctrl+E`/`Ctrl+W` keyboard ergonomics, workspace & device persistence, and dimmed `RECONNECTING` resilience across Windows WPF and macOS SwiftUI.

### Modified Capabilities
- `process-palette`: Scope `Ctrl+P`/`Cmd+P` Process Picker and read-only Process Detail modals to the currently focused pane's device (local or remote), showing the target device name when multi-pane or remote, and streaming remote processes strictly on demand while preserving every existing local process requirement.
- `responsive-dashboard`: Preserve all existing single-device visual, heatmap, zero-scroll packing, and `Ctrl+T`/`Cmd+T` Always-on-Top requirements while extending local preference persistence to save the split-pane workspace layout and paired remote device directory without showing pane header chrome in lone Local mode.
- `cross-platform-conformance`: Add `shared/conformance-tests/remote-protocol.json` and `shared/conformance-tests/pane-workspace.json` validated across C#, Swift, and Rust (protocol vectors), plus `linux-agent-verify` in `.github/workflows/ci.yml`.
- `testing-architecture`: Add DI/test-double seams for remote clients, discovery, and credential stores (`IRemoteAgentClient`, `IDeviceDiscoveryService`, `ICredentialStore`), multi-pane & remote loopback integration tests on Windows and macOS, and Rust unit/loopback/sysfs smoke tests via `scripts/verify-linux-agent.sh`.

## Impact

- **Shared (`shared/`)**: Adds `shared/conformance-tests/remote-protocol.json` and `shared/conformance-tests/pane-workspace.json`; keeps all existing design tokens, conformance fixtures, and mock snapshots intact.
- **Core (`src/Tessel.Core`, `macos/Sources/TesselCore`)**: Adds zero-dependency CBOR codec, `tessel-wire/1` framing/models/mapper, `PaneWorkspaceEngine`, and remote device/workspace settings models while keeping all existing types backward-compatible.
- **Agents (`agent/linux/`, `src/Tessel.Agent/`, `macos/Sources/TesselAgent/`, `scripts/`)**: Adds dedicated Rust Linux agent, C# Windows agent project (registered in `Tessel.sln`), Swift macOS agent executable target (registered in `macos/Package.swift`), and install/verification scripts.
- **Desktop Apps (`src/Tessel.App`, `macos/Sources/TesselAppKit`)**: Wraps the adaptive dashboard surface inside a binary split-pane workspace host, adds `DeviceSelectorModal` (`Ctrl+N`/`Cmd+N`), TLS remote client + mDNS discovery + OS credential store, and routes `Ctrl+P` to the focused pane.
- **CI (`.github/workflows/ci.yml`)**: Adds `linux-agent-verify` alongside `windows-verify` and `macos-verify`.

## Out of Scope

- **Remote Process Control / Killing / Priority Changes**: All remote process inspection remains strictly read-only; no terminate, signal, or renice RPCs exist in `tessel-wire/1`.
- **Reverse-Connect / NAT-Traversal Relay / Cloud Hub**: Connectivity targets direct LAN (mDNS) and direct routable IP/VPN (e.g., Tailscale/WireGuard) `host[:port]` connections; no central cloud broker or outbound agent-push tunnel is included.
- **Tabbed Pane Groups Inside a Single Split**: Each split-tree leaf hosts exactly one device; tabs inside panes are out of scope to preserve zero-scroll vertical density.
- **In-App "Share This Device" Server Mode**: Dedicated headless `tessel-agent` binaries/services serve telemetry in this change; embedding a server toggle inside the desktop viewer app is deferred to a later change.
- **Historical Long-Term Time-Series Database Storage**: Remote panes keep Tessel's live in-memory `60s` rolling sparkline window only; persistent disk TSDB or alerting engines (Prometheus/SQLite/Netdata-style history) are out of scope.
- **WebSocket / HTTP Reverse-Proxy Transport**: `tessel-wire/1` uses raw length-prefixed TLS 1.3 TCP only; WSS/HTTP proxy transport is out of scope.
