# Design: Layered Network Device Discovery & On-Demand LAN Scanning

## Context & Problem Statement

Tessel's `Ctrl+N` / `Cmd+N` Device Selector currently discovers bare hosts eligible for SSH `tessel-agent` deployment exclusively via `_ssh._tcp.local.` mDNS records. Most Linux servers, Raspberry Pis, Proxmox hosts, Home Assistant boxes, and Windows machines do not advertise `_ssh._tcp.local.` by default. Meanwhile, users frequently maintain `~/.ssh/config` with their exact servers, usernames, and ports, and their OS already maintains a live ARP/neighbor table of active LAN peers.

## Architecture & Design Decisions

### 1. Strict 3-Layer Discovery Model

```
Layer 1: Local ~/.ssh/config (instant, 0ms, zero network traffic, works across VLANs/VPNs)
   +
Layer 2: Multi-interface mDNS / Bonjour (_tessel._tcp, _ssh._tcp, _sftp-ssh._tcp, _workstation._tcp)
   +
Layer 3: On-Demand Probing (ONLY when Device Selector opens or user clicks "Scan LAN")
   - Fast Pass (auto on Ctrl+N open): ARP/neighbor table + mDNS candidates + SSH config IPs
   - Full Pass (manual "Scan LAN" click): bounded /24 local LAN sweep (<= 254 IPs/NIC)
   - Probes TCP 7483 (TLS leaf probe -> DiscoveredAgent if valid agent) & TCP 22 (1-line SSH banner -> OS hint)
   ↓
LanHostMerger (pure, deterministic dedupe/enrichment across C# and Swift)
```

### 2. Pure Cross-Platform Logic (`NetworkDiscovery.cs` / `NetworkDiscovery.swift`)
All parsing, filtering, enumeration, and merging algorithms are placed in new standalone pure core files with zero UI or OS-driver dependencies:
- **`SshConfigParser`**: Parses OpenSSH `config` syntax (`Host`, `HostName`, `User`, `Port`, comments `#`, `Key=Value` or whitespace-delimited tokens, quoted values). Skips wildcard (`*`, `?`) and negated (`!`) host tokens and `Match` blocks; honors OpenSSH first-match-wins semantics within each `Host` block; preserves all concrete aliases for search and deduplication.
- **`SshBannerClassifier`**: Classifies a single UTF-8/ASCII SSH server greeting line (`SSH-2.0-...`) into `WINDOWS`, `LINUX`, `MACOS`, or `SSH` without parsing binary SSH packets or attempting authentication.
- **`ArpTableParser`**: Parses Windows (`arp -a`) and macOS/BSD (`arp -an`) IPv4 neighbor output, filtering out loopback (`127.0.0.0/8`), APIPA (`169.254.0.0/16`), multicast/reserved (`>= 224.0.0.0`), broadcast/incomplete entries (`ff-ff-ff-ff-ff-ff`, `ff:ff:ff:ff:ff:ff`, `(incomplete)`), and returning sorted unique unicast IPv4 strings.
- **`LanSubnetEnumerator`**: Given a local IPv4 address and subnet mask, enumerates peer host IPv4 addresses within the local `/24` window (clamped to the actual subnet if narrower than `/24`), excluding network address, broadcast address, and the local address itself, capped at `254` targets per interface.
- **`NetworkDiscoveryHelpers.TryParseManualSshTarget`**: Accepts bare aliases (`pve`, `compute`), `user@host`, `user@host:2222`, and `host:2222` without modifying `RemoteEndpointHelpers.TryParseEndpoint` (preserving 100% compatibility with `shared/conformance-tests/remote-protocol.json`).
- **`LanHostMerger`**: Deduplicates entries by matching IP/host/alias (case-insensitive), merging `SSH Config` metadata (`Hostname` display label, `SshUsername`, `SshPort`, `Aliases`) with probed OS hints (`LINUX` / `WINDOWS` / `MACOS`) and composite source labels (`SSH Config`, `mDNS`, `LAN`, `SSH Config • LAN`).

### 3. Windows & macOS Networking Tradeoffs
- **Multi-NIC mDNS on Windows**: Joining `224.0.0.251` with `JoinMulticastGroup(mcast)` binds only the single default interface. `UdpMdnsDiscoveryService` enumerates `NetworkInterface.GetAllNetworkInterfaces()` for `OperationalStatus.Up` non-loopback interfaces with non-APIPA IPv4 unicast addresses, joins multicast on each interface, and sends outbound queries via each interface (falling back gracefully to default multicast if interface enumeration fails).
- **Decoupled Re-query Timer**: Instead of re-querying only inside the 5-second `ReceiveAsync` timeout `catch`, `BrowseLoopAsync` checks `DateTimeOffset.UtcNow - lastQuery > 20s` on every iteration and responds to an explicit refresh signal when `Ctrl+N` opens.
- **On-Demand Bounded Concurrency**: Fast neighbor probes and manual `/24` scans use a bounded `SemaphoreSlim(48)` (C#) / bounded task group (Swift) with `350ms` connect timeout and `300ms` banner-read timeout, cancelling any in-flight scan cleanly if a newer scan starts or the app disposes.
- **Backward Compatibility & Parallel-Branch Isolation**:
  - `DiscoveredLanHost` and `IDeviceDiscoveryService` / `DeviceDiscoveryProviding` use additive optional parameters / default interface methods so existing test doubles (`NullDeviceDiscoveryService`, `StubDiscoveryService`) compile without modification.
  - New golden conformance vectors live in a dedicated new file `shared/conformance-tests/network-discovery.json` rather than editing `remote-protocol.json` or `agent-deployment.json`, eliminating merge conflicts with parallel platform ports.

### 4. Security & Read-Only Posture
- Discovery NEVER reads SSH private keys, NEVER transmits credentials or pairing tokens, and NEVER executes commands on remote hosts.
- TCP port `22` probing opens a socket, reads at most 256 bytes of the server's initial unauthenticated `SSH-2.0-...` identification string, and immediately closes the connection.
- TCP port `7483` probing performs only an unauthenticated TLS handshake (`ProbeCertificateAsync`) to confirm a Tessel TLS endpoint and extract its leaf fingerprint prefix—still requiring explicit user TOFU approval and pairing token entry before streaming telemetry.

## Test Strategy & Design Decisions

1. **Shared Cross-Platform Conformance (`shared/conformance-tests/network-discovery.json`)**:
   - Executed identically by `tests/Tessel.Core.Tests/NetworkDiscoveryTests.cs` (C#) and `macos/Tests/TesselCoreTests/SharedConformanceTests.swift` (Swift).
   - Covers `SshConfigParser` (multi-alias hosts, `HostName`/`User`/`Port`, comments, wildcards, `Match` blocks, quoted values), `SshBannerClassifier`, `ArpTableParser` (Windows + macOS `arp` formats and multicast/broadcast/APIPA filtering), `LanSubnetEnumerator` (`/24`, `/26`, `/16` clamping, APIPA/loopback rejection), `TryParseManualSshTarget`, and `LanHostMerger` deduplication & metadata enrichment.
2. **Headless Core & Loopback Networking Tests (`tests/Tessel.Core.Tests/NetworkDiscoveryTests.cs`)**:
   - Tests broadened `MdnsPacketHelper` parsing for `_sftp-ssh._tcp.local.` and `_workstation._tcp.local.` packets.
   - Runs a real local loopback TCP listener emitting a fake `SSH-2.0-OpenSSH_9.6p1 Ubuntu-3ubuntu13` banner to verify live `UdpMdnsDiscoveryService` banner probing and OS hint classification without touching external LAN hosts.
   - Runs a real local loopback `TesselAgentServer` to verify port-probing discovery detects a running TLS agent even when mDNS announcements are disabled (`--no-mdns`).
3. **Windows ViewModel & STA WPF Tests (`tests/Tessel.App.Tests/NetworkDiscoveryViewModelTests.cs`)**:
   - Uses an injected `IDeviceDiscoveryService` test double (`RefreshDiscoveryAsync`, `IsScanning`, `ScanStatusText`, `DiscoveredLanHosts` with `SshUsername`/`Aliases`/`Source`) to verify:
     - Opening `Ctrl+N` triggers fast on-demand discovery (`fullSubnetScan: false`).
     - Clicking `Scan LAN` triggers full subnet scan (`fullSubnetScan: true`) and updates scanning status bindings.
     - Selecting an `~/.ssh/config`-backed `DiscoveredLanHost` pre-fills `DeployUsername`, `DeploySshPortText`, and `DeployHost`.
     - Typing bare aliases (`pve`) and `user@host:2222` surfaces `ManualSshInstall` with parsed user/port while preserving `RemoteEndpointHelpers.TryParseEndpoint` behavior.
     - STA rendering of `DeviceSelectorModal` confirms the `Scan LAN` button and status label render cleanly without WPF binding errors.
4. **macOS Unit & App Tests (`macos/Tests/TesselCoreTests`, `macos/Tests/TesselAppTests`)**:
   - Mirrors the exact conformance suite (`network-discovery.json`) and `DeviceSelectorViewModel` / `WorkspaceViewModel` tests for fast refresh on `Cmd+N`, explicit `Scan LAN`, SSH username pre-fill, and bare-alias manual SSH install.
5. **Environment Boundaries**:
   - Automated unit/STA tests never scan external LANs during CI (they inject deterministic stub/loopback providers); live LAN discovery against physical hardware (`192.168.2.x`) is exercised separately as an observational smoke check during verification.
