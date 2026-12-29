## MODIFIED Requirements

### Requirement: Dependency Injection Seams for Testability
Dashboard, workspace, remote networking, and modal presentation components MUST accept injected telemetry, process-telemetry, settings-store, remote-client, discovery, and credential-store abstractions (`ITelemetryProvider`, `IProcessTelemetryProvider`, `ISettingsStore`, `IRemoteAgentClient`, `IDeviceDiscoveryService`, `ICredentialStore` on Windows and their Swift protocol equivalents on macOS) and support suppressing automatic background polling or network loops during automated tests.

#### Scenario: Test doubles simulate unavailable sensors and dynamic NPU visibility
- **WHEN** an automated test injects a stub telemetry provider emitting `null` sensors or toggling NPU availability
- **THEN** the UI and ViewModels render `"—"` fallbacks and update `6`-tile vs `7`-tile NPU packing deterministically without touching live kernel drivers

#### Scenario: Test doubles simulate remote discovery, pairing, and disconnect recovery
- **WHEN** an automated test injects stub `IDeviceDiscoveryService`, `ICredentialStore`, and `IRemoteAgentClient` implementations
- **THEN** multi-pane workspace tests verify `Ctrl+N` / `Cmd+N` filtering, inline pairing, `Ctrl+P` / `Cmd+P` focused-pane scoping, `Alt+Arrows` / `Alt+Shift+Arrows` / `Alt+=` / `Ctrl+E` / `Ctrl+W` flows, and `RECONNECTING` state recovery deterministically without requiring LAN multicast or external servers

## ADDED Requirements

### Requirement: Headless Agent Loopback and Linux Agent Verification Suite
The repository MUST provide automated TLS 1.3 loopback tests verifying `tessel-wire/1` handshake, TOFU fingerprint pinning, constant-time token authentication, telemetry streaming, and on-demand read-only process streaming, plus `scripts/verify-linux-agent.sh` running Rust build, CBOR conformance, TLS loopback, and non-root `/proc`/`sysfs` smoke tests for `agent/linux`.

#### Scenario: Linux agent verification script runs on Ubuntu CI without root
- **WHEN** `bash scripts/verify-linux-agent.sh` executes on a standard non-root Linux host or `ubuntu-latest` CI runner
- **THEN** `cargo test` validates 100% of `shared/conformance-tests/remote-protocol.json`, passes async TLS 1.3 loopback authentication/streaming/error tests, completes live `/proc` telemetry and process smoke checks with safe `None` degradation for absent sensors, and builds the Linux `tessel-agent` binary with zero warnings
