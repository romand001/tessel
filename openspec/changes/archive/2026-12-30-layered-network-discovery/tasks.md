# Tasks: Layered Network Device Discovery & On-Demand LAN Scanning

## 1. Stage 1 & Stage 2 — Spec Submission & Independent Spec Review Gate

- [x] 1.1 Author OpenSpec change `layered-network-discovery` (`proposal.md`, `design.md`, 3 MODIFIED capability specs, `tasks.md`), initialize `docs/spec-reviews/layered-network-discovery.md` with `PENDING` statuses and Verification Rubric, and confirm `openspec validate --all --strict` exits `0`.
- [x] 1.2 Obtain Independent Spec Review sign-off (`Spec Review Status: APPROVED` in `docs/spec-reviews/layered-network-discovery.md`) from an Independent Spec Reviewer distinct from the Spec Author before starting implementation tasks.

## 2. Stage 3A — Shared Conformance Pack & Pure Core Engines (`shared/`, `Tessel.Core`, `TesselCore`)

- [x] 2.1 Add standalone golden conformance fixture `shared/conformance-tests/network-discovery.json` covering `~/.ssh/config` parsing, SSH banner OS classification, Windows/macOS ARP output parsing, `/24` LAN subnet target enumeration, manual SSH target parsing, and multi-source LAN host merging (without modifying existing conformance JSON files).
- [x] 2.2 Implement `src/Tessel.Core/NetworkDiscovery.cs` and additive backward-compatible extensions on `DiscoveredLanHost` and `IDeviceDiscoveryService` in `src/Tessel.Core/Interfaces.cs`, plus headless conformance and loopback tests in `tests/Tessel.Core.Tests/NetworkDiscoveryTests.cs`.
- [x] 2.3 Implement exact parity pure core engine in `macos/Sources/TesselCore/NetworkDiscovery.swift`, additive defaults on `DiscoveredLanHost` (`RemoteAgentDeployer.swift`) and `DeviceDiscoveryProviding` (`Protocols.swift`), and wire `network-discovery.json` conformance tests into `macos/Tests/TesselCoreTests/SharedConformanceTests.swift`.

## 3. Stage 3B — Windows Discovery Service, ViewModels, UI & Tests (`src/Tessel.Core`, `src/Tessel.App`, `tests/Tessel.App.Tests`)

- [x] 3.1 Upgrade `MdnsPacketHelper` and `UdpMdnsDiscoveryService` in `src/Tessel.Core/RemoteNetworking.cs` with multi-interface IPv4 multicast join/send, decoupled periodic re-query timer, `_sftp-ssh._tcp` & `_workstation._tcp` parsing, `~/.ssh/config` loading, on-demand ARP/candidate port `22`/`7483` probing with 1-line SSH banner OS detection, and explicit `/24` Scan LAN sweep.
- [x] 3.2 Update `DeviceSelectorViewModel.cs`, `WorkspaceViewModel.cs`, `DeviceSelectorModal.xaml`, `DeviceSelectorModal.xaml.cs`, and `MainWindow.xaml.cs` to trigger fast discovery on `Ctrl+N` open, expose the `Scan LAN` button and scanning status indicator, pre-fill `SshUsername` / `SshPort` from discovered SSH hosts, match aliases, and support bare-alias / `user@host[:port]` manual SSH install rows.
- [x] 3.3 Add `tests/Tessel.App.Tests/NetworkDiscoveryViewModelTests.cs` covering fast refresh on open, explicit `Scan LAN`, SSH config username/port pre-fill, bare-alias manual SSH install, and STA modal rendering, and verify `powershell -ExecutionPolicy Bypass -File scripts/verify.ps1` exits `0`.

## 4. Stage 3C — macOS Discovery Service, ViewModels, UI & Tests (`macos/Sources/TesselMacTelemetry`, `macos/Sources/TesselAppKit`, `macos/Tests/TesselAppTests`)

- [x] 4.1 Upgrade `BonjourDeviceDiscoveryService` in `macos/Sources/TesselMacTelemetry/MacRemoteNetworking.swift` to browse `_sftp-ssh._tcp` and `_workstation._tcp`, ingest `~/.ssh/config`, parse `/usr/sbin/arp -an`, run bounded TCP `22` (+ 1-line SSH banner) and `7483` probes on demand, and support explicit `/24` Scan LAN sweeps via `getifaddrs`.
- [x] 4.2 Update `WorkspaceViewModel.swift`, `DeviceSelectorModal.swift`, and `MainWindowView.swift` for exact parity (`Scan LAN` button, scan status indicator, fast refresh on `Cmd+N`, SSH username/port pre-fill, alias search, bare-alias manual SSH install) and expand `macos/Tests/TesselAppTests/TesselAppTests.swift`.

## 5. Stage 4 & Stage 5 — Independent Verification Gate, Sync & Final Checks

- [x] 5.1 Complete Independent Verification Gate (`Verification Status: PASSED` in `docs/spec-reviews/layered-network-discovery.md`) running `scripts/verify.ps1`, live local LAN discovery smoke verification, and full Swift/C# code audit with honest reporting of non-macOS runner constraints.
- [x] 5.2 Reconcile all checkboxes, archive `layered-network-discovery` cleanly per `docs/SPEC_PROCESS.md`, and run final `powershell -ExecutionPolicy Bypass -File scripts/verify.ps1` confirming exit `0`.
