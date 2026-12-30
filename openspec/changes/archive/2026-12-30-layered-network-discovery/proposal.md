# Proposal: Layered Network Device Discovery & On-Demand LAN Scanning

## Why

Tessel currently discovers bare network hosts eligible for one-click SSH `tessel-agent` installation exclusively by listening for `_ssh._tcp.local.` mDNS announcements. In real-world home, lab, and developer networks, almost no Linux, Proxmox, Home Assistant, or Windows machine broadcasts `_ssh._tcp.local.` by default (Linux `avahi-daemon` typically advertises `_workstation._tcp` instead, and Windows OpenSSH never advertises over mDNS). As a result, users opening `Ctrl+N` / `Cmd+N` see zero installable devices even when multiple SSH-reachable machines sit on the same LAN and are already configured in `~/.ssh/config`.

Additionally, on Windows, `UdpMdnsDiscoveryService` joins multicast only on the single default route interface and triggers its periodic 20-second re-query only after a 5-second quiet receive timeout—meaning multi-homed laptops and chatty LANs miss discoveries. Typing a bare SSH alias like `pve` or `compute` into the Device Selector also fails to offer manual SSH installation because `TryParseEndpoint` intentionally requires a dot or `:port`.

## What Changes

- **Layer 1 — `~/.ssh/config` Ingestion (Windows + macOS)**:
  - Parse non-wildcard `Host` entries from the user's `~/.ssh/config` (`Host`, `HostName`, `User`, `Port`, and aliases) using a shared deterministic parser in `Tessel.Core` (C#) and `TesselCore` (Swift).
  - Surface configured SSH hosts immediately in the `Ctrl+N` / `Cmd+N` Device Selector and pre-fill `SSH USER` and `SSH PORT` automatically when opening the inline SSH install form.
- **Layer 2 — Multi-Interface, Broadened, Reliable mDNS Discovery**:
  - Fix Windows `UdpMdnsDiscoveryService` to join `224.0.0.251:5353` and send queries across every active non-loopback, non-APIPA IPv4 LAN interface, decouple periodic re-queries from `ReceiveAsync` timeouts, and burst fresh queries when `Ctrl+N` / `Cmd+N` opens.
  - Extend mDNS browsing on Windows and macOS to listen for `_sftp-ssh._tcp.local.` and `_workstation._tcp.local.` alongside `_tessel._tcp.local.` and `_ssh._tcp.local.`, probing `_workstation._tcp` candidates on TCP port `22` before listing them as installable SSH hosts.
- **Layer 3 — On-Demand Neighbor & Subnet Probing with SSH Banner OS Detection**:
  - On `Ctrl+N` / `Cmd+N` open, automatically run a fast (~300ms), zero-broadcast-storm probe of candidate IPs from the OS ARP/neighbor cache, mDNS candidates, and `~/.ssh/config` hosts on TCP port `22` (plus configured SSH ports) and TCP port `7483` (to find running `tessel-agent` instances even when mDNS is blocked).
  - On SSH port connect, read only the 1-line unauthenticated SSH identification banner (`SSH-2.0-...`) and close immediately to infer OS badges (`LINUX`, `WINDOWS`, `MACOS`, or `SSH`).
  - Add an explicit **`Scan LAN`** button and live scanning status indicator in `DeviceSelectorModal` (Windows WPF + macOS SwiftUI) that runs a bounded, user-triggered `/24` local subnet sweep (capped at 254 targets per active LAN interface) without ever running background subnet scans while idle.
- **Unified Deduplication & Manual Short-Host Install Fallback**:
  - Merge discovered hosts across `SSH Config`, `mDNS`, and `LAN` probes by normalized host/IP and aliases—preserving friendly names, `SshUsername`, `SshPort`, and probed OS tags while avoiding duplicate rows.
  - Allow typing bare hostnames or `user@host[:port]` targets (e.g., `pve`, `darie@compute`, `nas:2222`) into `Ctrl+N` / `Cmd+N` to show an inline `Install Tessel Agent on <host> via SSH...` option without altering `RemoteEndpointHelpers.TryParseEndpoint` semantics.
- **Isolated Shared Conformance Fixture (`shared/conformance-tests/network-discovery.json`)**:
  - Add a new, self-contained golden conformance fixture validating `~/.ssh/config` parsing, SSH banner OS classification, ARP output parsing, `/24` subnet target enumeration, manual SSH target parsing, and multi-source host merging identically in C# and Swift without modifying existing conformance fixtures.

## Capabilities

### New Capabilities
- *(None — extends existing remote discovery, Device Selector, and conformance capabilities.)*

### Modified Capabilities
- `remote-protocol`: Extend LAN discovery requirements to cover multi-interface mDNS (`_tessel._tcp`, `_ssh._tcp`, `_sftp-ssh._tcp`, `_workstation._tcp`), `~/.ssh/config` ingestion, on-demand ARP/subnet port `22`/`7483` probing with read-only 1-line SSH banner OS classification, and deterministic multi-source deduplication.
- `multi-pane-workspace`: Extend the `Ctrl+N` / `Cmd+N` Device Selector to trigger fast on-demand discovery on open, expose an explicit `Scan LAN` action and live scanning status indicator, pre-fill `SSH USER` / `SSH PORT` from merged `~/.ssh/config` metadata, and support manual bare-alias / `user@host[:port]` SSH install rows.
- `cross-platform-conformance`: Add the standalone `shared/conformance-tests/network-discovery.json` golden fixture validated identically by C# (`Tessel.Core.Tests`) and Swift (`TesselCoreTests`).

## Impact

- **Shared (`shared/`)**: Adds `shared/conformance-tests/network-discovery.json` only (leaves all existing JSON files untouched for clean parallel development).
- **Core (`src/Tessel.Core`, `macos/Sources/TesselCore`)**: Adds `NetworkDiscovery.cs` / `NetworkDiscovery.swift` and additive default fields/methods on `DiscoveredLanHost` and `IDeviceDiscoveryService` / `DeviceDiscoveryProviding`.
- **Networking (`src/Tessel.Core/RemoteNetworking.cs`, `macos/Sources/TesselMacTelemetry/MacRemoteNetworking.swift`)**: Upgrades `UdpMdnsDiscoveryService` and `BonjourDeviceDiscoveryService` with multi-NIC mDNS, `~/.ssh/config` loading, ARP parsing, bounded TCP `22`/`7483` probing, SSH banner OS classification, and on-demand `/24` scanning.
- **UI & ViewModels (`src/Tessel.App`, `macos/Sources/TesselAppKit`)**: Updates `DeviceSelectorViewModel`, `WorkspaceViewModel`, `DeviceSelectorModal`, and `MainWindow` / `MainWindowView` with `Scan LAN`, scan status, merged SSH username pre-fill, and manual SSH alias fallback.
- **Tests (`tests/Tessel.Core.Tests`, `tests/Tessel.App.Tests`, `macos/Tests/`)**: Adds dedicated unit, conformance, and UI/ViewModel tests covering all 3 discovery layers.

## Out of Scope

- **Continuous Background Subnet Scanning**: Full `/24` sweeps run strictly on explicit user click (`Scan LAN`) so Tessel maintains near-0% idle CPU usage and never triggers IDS/port-scan alerts on corporate or shared networks.
- **Tailscale / ZeroTier / Kubernetes / Cloud Inventory Plugins**: Overlay mesh CLI or cloud API discovery is deferred to a future change; `~/.ssh/config` and manual endpoints already handle Tailscale and routed hosts cleanly.
- **SNMP, WMI, NetBIOS, or UPnP/SSDP Discovery**: Platform-specific legacy discovery protocols are out of scope.
- **SSH Authentication or Key Probing During Discovery**: Discovery performs strictly unauthenticated TCP connect and 1-line server identification banner reads—never attempting SSH login, key exchange, or remote command execution until the user explicitly confirms install/update.
- **Linux Desktop GUI**: Linux desktop UI porting is handled independently in parallel; this change touches zero files under `agent/linux/`, `.github/workflows/`, `README.md`, or existing `shared/conformance-tests/*.json` files.
