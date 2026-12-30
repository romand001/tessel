# Spec Review & Verification Record: `layered-network-discovery`

- **Change ID:** `layered-network-discovery`
- **Spec Author:** Product / Architecture Lead
- **Spec Reviewer:** Independent Spec Reviewer (Stage 2 Reviewer Agent)
- **Spec Review Status:** APPROVED
- **Implementers:** Implementation & Test Engineer
- **Independent Verifier:** Independent QA / Verification Engineer (Stage 4 Verifier Agent)
- **Verification Status:** PASSED
- **Windows Verification:** PASSED (`scripts/verify.ps1` exit 0: `-warnaserror` build 0 warnings / 0 errors in 5.03s; `Tessel.Core.Tests` 365/365 passed in 703 ms; `Tessel.App.Tests` 79/79 STA WPF tests passed in 17 s; `openspec validate --all --strict` 15/15 passed; live LAN smoke check discovered 5 SSH hosts in 883 ms fast pass and 4425 ms `/24` Scan LAN)
- **macOS Verification:** AUDITED (static Swift 6 / conformance audit passed on Windows host; runtime Swift build/test execution pending `macos-15` CI)
- **Archive Status:** ARCHIVED (`openspec/changes/archive/2026-12-30-layered-network-discovery`)

---

## 1. Independent Spec Review Gate (Stage 2)

> Audit `openspec/changes/layered-network-discovery/{proposal.md, design.md, specs/, tasks.md}` and confirm `openspec validate --all --strict` passes before recording `Spec Review Status: APPROVED`.

### Spec Review Notes
- **Decision:** `APPROVED` (no blocking defects found).
- **OpenSpec Strict Validation:** `$env:OPENSPEC_TELEMETRY = "0"; npx.cmd -y @fission-ai/openspec validate --all --strict` passed cleanly (`Totals: 15 passed, 0 failed`, including `✓ change/layered-network-discovery`, exit `0`). Branch `feat/layered-network-discovery` contains only spec/review artifacts with zero premature production code edits, honoring `docs/SPEC_PROCESS.md` separation of duties.
- **Proposal & Out-of-Scope Audit:** `proposal.md` accurately documents the real-world discovery gaps observed in `UdpMdnsDiscoveryService` (single-NIC multicast join and receive-timeout-coupled re-query) and `TryParseEndpoint`, and defines clear `## Out of Scope` boundaries (no idle background subnet sweeps, no Tailscale/cloud plugins, no SNMP/WMI/NetBIOS/UPnP, strictly unauthenticated read-only discovery, and strict isolation from `agent/linux/`, `.github/workflows/`, `README.md`, and existing `shared/conformance-tests/*.json`).
- **Delta Spec & Zero-Drop Audit:** Audited all 3 `MODIFIED` delta specs (`remote-protocol`, `multi-pane-workspace`, `cross-platform-conformance`) line-by-line against living `openspec/specs/`:
  - Exact requirement header matches on all 3 capabilities.
  - Zero unintended silent scenario drops: all 5 existing scenarios across the 3 modified requirements are preserved intact, with new observable, testable `WHEN`/`THEN` scenarios added for layered SSH/LAN discovery, `Ctrl+N`/`Cmd+N` fast refresh + `Scan LAN` + SSH pre-fill + bare-alias fallback, and `network-discovery.json` conformance.
- **Design & Test Strategy Audit:** `design.md` cleanly separates pure cross-platform logic (`NetworkDiscovery.cs` / `NetworkDiscovery.swift`), platform networking upgrades, read-only security posture (max 256-byte SSH greeting read; TLS leaf probe only on port `7483`), additive backward-compatible API extensions, parallel-branch isolation, and a complete `## Test Strategy & Design Decisions` covering shared conformance, loopback TCP/TLS tests, DI-isolated ViewModel/STA tests, and non-scanning CI boundaries.
- **Tasks & Gates Audit:** `tasks.md` includes all required Stage 1/2 Spec Review gates, Stage 3A/3B/3C implementation + test tasks, and Stage 4/5 Independent Verification & Archive gates (`scripts/verify.ps1`).
- **Non-Blocking Implementation Caveats for Windows & macOS Engineers:**
  1. **Port `7483` TLS Probe Verification & Deduplication:** All three Tessel agent platforms (`TesselAgentIdentity`, `MacAgentIdentity`, Linux `identity.rs`) issue certs with `CN=Tessel Agent (<hostname>)`. Validate that CN prefix during TCP `7483` probes to avoid misclassifying unrelated TLS services as Tessel agents, extract `<hostname>` when mDNS is unavailable, and deduplicate port-`7483` probe hits against mDNS `DiscoveredAgent` entries by `host:port` or fingerprint prefix so running agents never appear twice.
  2. **Suppressing Redundant `INSTALL` Rows via Aliases:** When filtering `DiscoveredLanHosts` against saved remotes and discovered agents in `DeviceSelectorViewModel`, match against `Aliases` in addition to `Host`/`Hostname` so an `~/.ssh/config` entry pointing to an already-paired or discovered Tessel agent does not show a duplicate `INSTALL` row.
  3. **Resetting `DeployUsername` Across Hosts:** Currently `BeginDeployStep` / `beginDeployStep` preserves a previously entered `DeployUsername` when `sshUsername` is `null`/empty. When opening deploy for a host without an explicit `SshUsername` after cancelling deploy on a host with a custom `User` (e.g., `root`), reset to `Environment.UserName` / `NSUserName()` so SSH config usernames never leak across unrelated hosts.
  4. **Manual SSH Row Deduplication:** In `RebuildList()` / `rebuildList()`, avoid emitting duplicate `ManualSshInstall` rows when the query satisfies both `RemoteEndpointHelpers.TryParseEndpoint` and `NetworkDiscoveryHelpers.TryParseManualSshTarget` (e.g., `192.168.1.50` or `nas.local:7483`), while preserving `RemoteEndpointHelpers.TryParseEndpoint` unchanged so `remote-protocol.json` stays 100% green.
  5. **Multi-NIC mDNS & Subnet Edge Cases:** On Windows, wrap each per-NIC `JoinMulticastGroup` and outbound multicast send in its own `try/catch` so virtual/tunnel adapters (WSL, Hyper-V, VPN TUN) never abort joining active Ethernet/Wi-Fi interfaces. In `LanSubnetEnumerator`, return empty for `/31`, `/32`, loopback, and APIPA networks, and pin those edge cases plus `CRLF`/`LF` `SshConfigParser` handling in `shared/conformance-tests/network-discovery.json`.
  6. **Workstation Display Names & Scan Concurrency Race Guard:** Strip trailing Avahi MAC suffixes (e.g., `host [aa:bb:cc:dd:ee:ff]`) from `_workstation._tcp` instance names for clean display. Guard overlapping `RefreshDiscoveryAsync` / `refreshDiscovery` calls with a monotonic scan generation counter so cancelling an older scan cannot clear `IsScanning` while a newer scan is still running. Keep `Scan LAN` button clicks from stealing keyboard-first navigation focus in `DeviceSelectorModal`.

---

## 2. Automated Verification Evidence (Stage 3 / Stage 4)

### Windows Verification (`scripts/verify.ps1`)
- **Command:** `powershell -ExecutionPolicy Bypass -File scripts/verify.ps1` — **Exit `0`**
- **Build (`-warnaserror`):** `Build succeeded. 0 Warning(s), 0 Error(s)` (`Time Elapsed 00:00:05.03`).
- **`Tessel.Core.Tests.dll` (`net10.0`):** `Failed: 0, Passed: 365, Skipped: 0, Total: 365, Duration: 703 ms` — covers `shared/conformance-tests/network-discovery.json` (`SshConfigParser`, `SshBannerClassifier`, `ArpTableParser`, `LanSubnetEnumerator`, `TryParseManualSshTarget`, `CleanWorkstationName`, `LanHostMerger`), broadened `_sftp-ssh._tcp` / `_workstation._tcp` mDNS parsing, live loopback SSH banner + `TesselAgentServer` TLS CN probing, and concurrent overlapping `RefreshDiscoveryAsync` safety.
- **`Tessel.App.Tests.dll` (`net10.0-windows10.0.19041.0`, STA WPF):** `Failed: 0, Passed: 79, Skipped: 0, Total: 79, Duration: 17 s` — covers `Ctrl+N` auto fast-refresh, explicit `Scan LAN` trigger, SSH config alias search + `SshUsername`/`SshPort` pre-fill and cross-host reset, bare-alias / `user@host[:port]` manual SSH install fallback without altering `TryParseEndpoint`, alias-aware `INSTALL` row suppression, and live STA `DeviceSelectorModal` rendering (`ScanLanButton` non-focusable, status label).
- **OpenSpec Strict Validation (`openspec validate --all --strict`):** `Totals: 15 passed, 0 failed (15 items)` including `✓ change/layered-network-discovery`; Spec Process Gate passed.

### Live Local LAN Observational Smoke Check (Windows Host)
- Executed `UdpMdnsDiscoveryService` via scratch probe against the local `192.168.2.x` LAN:
  - **Fast Pass (`fullSubnetScan: false`, `883 ms`):** Discovered 5 SSH-reachable hosts (`192.168.2.225` `[LINUX]` `LAN`; `compute.local` `192.168.2.228:22` `[LINUX]` `user=darie` `SSH Config • LAN`; `haos` `192.168.2.172:22` `[SSH]` `user=admin` `SSH Config • LAN`; `pve` `192.168.2.50:22` `[LINUX]` `user=root` `SSH Config • LAN`; `respeaker` `192.168.2.165:22` `[LINUX]` `user=darie` `SSH Config • LAN`), 0 agents.
  - **Explicit Scan LAN (`fullSubnetScan: true`, `4425 ms`):** Bounded `/24` sweep completed cleanly with the same 5 deduplicated hosts and 0 false-positive agents.

### Independent Code & macOS Swift Audit (Stage 4 — Two-Pass Verification)
- **Initial Stage 4 Audit Caught & Remediated:**
  1. Ambiguous zero-arg `BonjourDeviceDiscoveryService.init()` vs defaulted `init(sshConfigPath:enableArpLookup:)` (`MacRemoteNetworking.swift` / `TesselMacApp.swift`) — fixed via `public convenience override init()` delegating to `public init(sshConfigPath: String?, enableArpLookup: Bool = true)`.
  2. Multi-statement `Task.detached { ... }.value` closure return type inference and variadic `Darwin.fcntl` usage (`MacRemoteNetworking.swift`) — replaced `probeSshBanner` / `probeTesselAgent` with pure `Network.framework` `NWConnection` and explicitly typed `{ () -> [String] in` in `readArpNeighbors`.
  3. Missing `SecTrustEvaluateWithError` fallback in `probeTesselAgent` (`MacRemoteNetworking.swift`) — added `extractLeafCertificate(_:)` mirroring `MacRemoteAgentClient.extractLeafFingerprint`.
  4. Premature `_activeScanCts.Dispose()` race on overlapping `RefreshDiscoveryAsync` / `Stop()` (`RemoteNetworking.cs`) — fixed so callers only `Cancel()`, each scan disposes its own `linkedCts` after `Task.WhenAll(probeTasks)` settles, and added an overlapping refresh regression assertion in `NetworkDiscoveryTests.cs`.
  5. Hardened `extractTesselAgentSubjectHostname` (`NetworkDiscovery.swift`) to use `range(of:options:.caseInsensitive)` directly on `subject`, added stale-task cancellation in `refreshDiscovery`, and added step 6 alias-aware suppression coverage in `TesselAppTests.swift`.
- **macOS Host Boundary Note (Honest Reporting per `docs/SPEC_PROCESS.md`):** Verification ran on a Windows 11 host without an Apple macOS Swift toolchain; all macOS Swift files (`NetworkDiscovery.swift`, `Protocols.swift`, `RemoteAgentDeployer.swift`, `MacRemoteNetworking.swift`, `WorkspaceViewModel.swift`, `DeviceSelectorModal.swift`, `MainWindowView.swift`, `SharedConformanceTests.swift`, `TesselAppTests.swift`) passed thorough static Swift 5.9/6 concurrency, type-signature, and conformance-parity audit. Runtime `swift build` / `swift test` execution remains pending on the GitHub Actions `macos-15` CI runner.
- **Parallel-Branch Isolation Verified (`git status -s` & `git diff --name-status main`):** Zero edits to `agent/linux/`, `.github/workflows/`, `README.md`, `AGENTS.md`, `CHANGELOG.md`, `scripts/`, `shared/design-tokens.json`, or any pre-existing `shared/conformance-tests/*.json` files.

---

## 3. Verification Rubric

- [x] **1. OpenSpec Strict Validation & Governance**: `openspec validate --all --strict` exits `0`; all 3 MODIFIED delta specs preserve existing living requirements cleanly, Out-of-Scope boundaries are explicit, and `docs/SPEC_PROCESS.md` separation of duties is honored.
- [x] **2. Isolated Shared Conformance Pack Parity (`network-discovery.json`)**: Standalone `shared/conformance-tests/network-discovery.json` validates `~/.ssh/config` parsing, SSH banner OS classification, Windows/macOS ARP parsing, `/24` subnet enumeration, manual SSH target parsing, and multi-source host merging in both C# (`Tessel.Core.Tests`) and Swift (`TesselCoreTests`), with zero edits to existing conformance JSON files.
- [x] **3. Multi-Interface mDNS & On-Demand Probing**: Windows `UdpMdnsDiscoveryService` joins/queries all active IPv4 LAN interfaces with a decoupled re-query timer, parses `_sftp-ssh._tcp` & `_workstation._tcp`, ingests `~/.ssh/config`, runs fast on-demand ARP/candidate TCP `22`/`7483` probing with read-only 1-line SSH banner OS detection, and limits `/24` sweeps strictly to explicit `Scan LAN` triggers; macOS `BonjourDeviceDiscoveryService` implements exact parity.
- [x] **4. Device Selector UX & Pre-Filled SSH Deploy**: `Ctrl+N` / `Cmd+N` triggers fast discovery refresh on open, exposes `Scan LAN` and live scanning status, merges duplicate hosts across sources while pre-filling `SshUsername` / `SshPort` in the deploy form, and offers manual SSH install rows for bare hostnames and `user@host[:port]` inputs without altering `TryParseEndpoint`.
- [x] **5. Zero-Warning Build, Automated Tests & Parallel-Branch Isolation**: `powershell -ExecutionPolicy Bypass -File scripts/verify.ps1` exits `0` (`-warnaserror`, all Core + STA WPF tests passing), live LAN smoke check verifies real SSH host discovery on the local network, macOS Swift code is audited cleanly with honest reporting of Windows-host runner boundaries, and zero Linux-port files (`agent/linux/`, `.github/workflows/`, `README.md`, existing `shared/conformance-tests/*.json`) were modified.

---

## 4. Sign-Off History

| Stage | Date / Timestamp (UTC) | Role | Outcome | Notes |
|---|---|---|---|---|
| Spec Submission | 2026-12-30 | Product / Architecture Lead | Submitted | Created OpenSpec change `layered-network-discovery` with 3-layer discovery (`~/.ssh/config`, multi-NIC broadened mDNS, on-demand ARP + manual `/24` Scan LAN with 1-line SSH banner OS detection) and standalone `network-discovery.json` conformance fixture. |
| Independent Spec Review | 2026-12-30 | Independent Spec Reviewer (Stage 2 Reviewer Agent) | APPROVED | Audited `proposal.md`, `design.md`, 3 `MODIFIED` delta specs vs living `openspec/specs/`, and `tasks.md`; verified `openspec validate --all --strict` (`15 passed, 0 failed`), zero silent scenario drops, explicit Out-of-Scope & parallel-branch isolation, complete Test Strategy, and recorded non-blocking implementation caveats. |
| Independent Verification | 2026-12-30 | Independent QA / Verification Engineer (Stage 4 Verifier Agent) | PASSED | Initial Stage 4 audit flagged 4 blocking defects (Swift `BonjourDeviceDiscoveryService.init()` ambiguity, `Task.detached` return inference / `Darwin.fcntl`, missing `SecTrustEvaluateWithError` fallback in `probeTesselAgent`, and C# `_activeScanCts` dispose race) plus 3 hardening items; after remediation, re-verified all fixes line-by-line, confirmed `scripts/verify.ps1` exit `0` (`0 warnings`, `365/365` Core, `79/79` STA App, `15/15` OpenSpec), live LAN smoke check (`5` SSH hosts in `883 ms` fast / `4425 ms` `/24`), strict parallel-branch isolation, and static macOS Swift audit (runtime Swift tests pending `macos-15` CI). |
| Sync & Archive | 2026-12-30 | Product / Architecture Lead | ARCHIVED | Archived `layered-network-discovery` to `openspec/changes/archive/2026-12-30-layered-network-discovery/`, synced 3 updated capability specs (`remote-protocol`, `multi-pane-workspace`, `cross-platform-conformance`) into `openspec/specs/`, and verified final `scripts/verify.ps1` exits `0`. |
