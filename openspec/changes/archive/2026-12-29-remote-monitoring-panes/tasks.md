# Tasks: Network Remote Telemetry Protocol, Headless Agents, and Multi-Pane Workspace

## 1. Stage 1 & Stage 2 — Spec Submission & Independent Spec Review Gate

- [x] 1.1 Author OpenSpec change `remote-monitoring-panes` (`proposal.md`, `design.md`, 3 ADDED + 4 MODIFIED capability specs, `tasks.md`), initialize `docs/spec-reviews/remote-monitoring-panes.md` with `PENDING` statuses and Verification Rubric, and confirm `openspec validate --all --strict` exits `0`.
- [x] 1.2 Obtain Independent Spec Review sign-off (`Spec Review Status: APPROVED` in `docs/spec-reviews/remote-monitoring-panes.md`) from an Independent Spec Reviewer distinct from the Spec Author before starting implementation tasks.

## 2. Stage 3A — Shared Wire Protocol (`tessel-wire/1`), Binary Split-Tree Core & Conformance Fixtures

- [x] 2.1 Implement zero-dependency RFC 8949 canonical CBOR codec, `tessel-wire/1` frame & message codec, `RemoteSnapshotReassembler`, `PaneWorkspaceEngine`, and remote device / workspace settings models in `src/Tessel.Core` (C#) and `macos/Sources/TesselCore` (Swift).
- [x] 2.2 Create golden conformance fixtures `shared/conformance-tests/remote-protocol.json` and `shared/conformance-tests/pane-workspace.json`, and wire them into `tests/Tessel.Core.Tests` and `macos/Tests/TesselCoreTests` with comprehensive unit tests.

## 3. Stage 3B — Platform-Native Headless Agents (Linux Rust, Windows C#, macOS Swift)

- [x] 3.1 Implement the lightweight Rust Linux headless agent under `agent/linux/` (`tessel-wire/1` canonical CBOR + TLS 1.3 via `rustls` + TOFU self-signed cert & constant-time token bootstrap + mDNS `_tessel._tcp` + demand-driven `/proc`/`sysfs`/`hwmon`/`drm` hardware & read-only process collectors + `systemd` unit + `scripts/install-linux-agent.sh` + `scripts/verify-linux-agent.sh`), verified against `shared/conformance-tests/remote-protocol.json` and async TLS loopback tests.
- [x] 3.2 Implement the Windows headless agent (`src/Tessel.Agent/` + shared Windows telemetry project if factored, registered in `Tessel.sln`) reusing Tessel's `CompositeTelemetryProvider` and `ProcessTelemetryProvider` over `tessel-wire/1` TLS 1.3 + mDNS, plus `packaging/windows/install-agent.ps1` and automated TLS loopback tests.
- [x] 3.3 Implement the macOS headless agent (`macos/Sources/TesselAgent/`, registered in `macos/Package.swift` alongside UI-free `TesselMacTelemetry` reusing `CTesselSensors`) over TLS 1.3 + Bonjour `_tessel._tcp`, plus `packaging/macos/com.tessel.agent.plist`, `scripts/install-macos-agent.sh`, and automated tests.

## 4. Stage 3C — Multi-Pane Workspace, Remote Networking & Device Selector (Windows WPF + macOS SwiftUI)

- [x] 4.1 Implement Windows remote client (`RemoteAgentClient` with TLS 1.3 TOFU pinning, token auth, demand-driven process subscription, and exponential-backoff auto-reconnect), UDP `_tessel._tcp` mDNS discovery, DPAPI `CredentialStore`, `WorkspaceViewModel`, `DeviceSelectorViewModel` / `DeviceSelectorModal` (`Ctrl+N`), `WorkspacePaneHost` (binary split tree with draggable splitters and conditional 22px pane headers hidden in lone Local mode), focused-pane `Ctrl+P` routing, and full shortcut routing (`Ctrl+N`, `Alt+Arrows`, `Alt+Shift+Arrows`, `Alt+=`/`Alt+-`, `Ctrl+E`, `Ctrl+W`, unchanged `Ctrl+T`) in `src/Tessel.App`.
- [x] 4.2 Add Windows STA WPF, ViewModel, persistence, offline reconnect, and live TLS loopback integration tests in `tests/Tessel.App.Tests` without regressing any existing tests.
- [x] 4.3 Implement macOS remote client (`RemoteAgentClient` with `Network.framework` TLS 1.3 TOFU pinning + reconnect backoff), `NWBrowser` `_tessel._tcp` discovery, Keychain `CredentialStore`, `WorkspaceViewModel`, `DeviceSelectorModal` (`Cmd+N`), SwiftUI binary split-pane workspace with draggable splitters and conditional 22pt pane headers, focused-pane `Cmd+P` routing, and `NSEvent` shortcut routing (`Cmd+N`, `Option+Arrows`, `Option+Shift+Arrows`, `Option+=`/`Option+-`, `Cmd+E`, `Cmd+W`, unchanged `Cmd+T`) in `macos/Sources/TesselAppKit` and `macos/Sources/TesselApp`.
- [x] 4.4 Add macOS `TesselAppTests` covering `WorkspaceViewModel`, `DeviceSelectorViewModel`, persistence, reconnect handling, shortcut routing, and remote protocol loopback behavior.

## 5. Stage 3D — Triple-Platform Verification & CI Integration

- [x] 5.1 Update `.github/workflows/ci.yml` to add `linux-agent-verify` (`ubuntu-latest` running `bash scripts/verify-linux-agent.sh`) alongside `windows-verify` and `macos-verify`, and update `scripts/verify-macos.sh` to verify the new shared conformance fixtures and `tessel-agent` build.
- [x] 5.2 Run local Linux verification (`dotnet test tests/Tessel.Core.Tests`, `bash scripts/verify-linux-agent.sh`, `openspec validate --all --strict`) and push `feat/remote-monitoring-panes` to verify all three GitHub Actions CI jobs (`windows-verify`, `macos-verify`, `linux-agent-verify`) pass completely with zero warnings or failures.

## 6. Stage 4 & Stage 5 — Independent Verification Gate, Archive & Final Check

- [x] 6.1 Complete Independent Verification Gate (`Verification Status: PASSED` in `docs/spec-reviews/remote-monitoring-panes.md`) with an Independent QA / Verification Engineer auditing all automated Linux, Windows CI, and macOS CI logs against the Verification Rubric.
- [x] 6.2 Archive `remote-monitoring-panes` via `openspec-archive-change` (merging delta specs into `openspec/specs/`), update `Archive Status: ARCHIVED` in `docs/spec-reviews/remote-monitoring-panes.md`, and confirm final `openspec validate --all --strict`, local verification, and triple-platform CI exit `0`.
