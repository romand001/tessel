# remote-protocol Specification

## Purpose

Define the `tessel-wire/1` remote telemetry wire protocol over TLS 1.3 TCP, including 5-byte length-prefixed framing, zero-dependency RFC 8949 canonical integer-keyed CBOR encoding, `ServerManifest`/`TelemetryTick` split reassembly, demand-driven read-only process subscriptions, SHA-256 TOFU certificate pinning, constant-time pairing token authentication, and zero-secret `_tessel._tcp` mDNS discovery.

## Requirements

### Requirement: Length-Prefixed Binary Framing Over TLS 1.3 (`tessel-wire/1`)
The remote telemetry protocol (`tessel-wire/1`) MUST transport messages over a persistent TLS 1.3 TCP connection (default port `7483`) using a 5-byte binary frame envelope (`[4-byte uint32 big-endian payload length][1-byte message type][payload]`) enforcing a maximum payload length of `4,194,304` bytes (`4 MiB`).

#### Scenario: Valid binary frame round-trips identically across implementations
- **WHEN** a `tessel-wire/1` encoder in C#, Swift, or Rust frames a message payload of length `L <= 4,194,304` with message type `T`
- **THEN** the resulting byte stream begins with big-endian `uint32(L)` followed by byte `T` and exact payload bytes, and every decoder extracts `(T, payload)` identically without loss

#### Scenario: Oversized or truncated frame is rejected safely
- **WHEN** a peer sends a frame header declaring payload length `> 4,194,304` bytes or closes the stream mid-frame
- **THEN** the receiver aborts frame decoding with a structured protocol error and closes the connection without allocating unbounded memory or crashing

### Requirement: Zero-Dependency Canonical Integer-Keyed CBOR Wire Codec
All `tessel-wire/1` message payloads MUST be encoded as RFC 8949 canonical integer-keyed CBOR maps (`uint` keys `0, 1, 2, ...` sorted in canonical ascending key order), implemented without third-party serialization dependencies in `Tessel.Core`, `TesselCore`, and the Linux Rust agent, ignoring unknown integer keys during decoding for forward compatibility.

#### Scenario: C#, Swift, and Rust produce byte-identical CBOR frames
- **WHEN** C#, Swift, and Rust conformance suites encode and decode every message type defined in `shared/conformance-tests/remote-protocol.json`
- **THEN** all three implementations emit exact byte-for-byte identical canonical CBOR wire bytes and decode every field identically, skipping unknown extension keys cleanly without error

### Requirement: TOFU Certificate Pinning and Constant-Time Token Authentication
Every `tessel-wire/1` connection MUST authenticate the remote agent via leaf X.509 certificate SHA-256 DER fingerprint verification (Trust-On-First-Use pinning) during the TLS handshake and MUST authenticate the Tessel host via a pre-shared pairing token sent in `ClientHello` (`0x01`) verified in constant time by the agent.

#### Scenario: Paired host connects with matching fingerprint and valid token
- **WHEN** a Tessel host connects to a paired agent whose TLS leaf certificate SHA-256 fingerprint matches the pinned fingerprint and sends a valid `ClientHello` token
- **THEN** the agent accepts the session and replies immediately with `ServerManifest` (`0x02`) followed by `TelemetryTick` (`0x04`) updates at the requested cadence

#### Scenario: Certificate fingerprint mismatch aborts connection before sending token
- **WHEN** a remote endpoint presents a leaf certificate whose SHA-256 fingerprint differs from the device's pinned fingerprint
- **THEN** the Tessel host terminates the TLS handshake immediately with a certificate-mismatch error and MUST NOT transmit the stored authentication token

#### Scenario: Invalid authentication token is rejected
- **WHEN** a client sends `ClientHello` (`0x01`) with an invalid or empty token
- **THEN** the agent responds with `Error` (`0x7F`, code `1` = `AuthFailed`) and closes the connection without sending hardware or process telemetry

### Requirement: Static Manifest, Dynamic Telemetry Ticks, and On-Demand Read-Only Process Streaming
The protocol MUST send static device metadata once per session in `ServerManifest` (`0x02`), stream changing metrics in compact `TelemetryTick` (`0x04`) frames reassembled into `SystemTelemetrySnapshot`, support runtime cadence changes (`SetCadence` `0x03`) and latency probes (`Ping`/`Pong`), and stream strictly read-only process telemetry (`0x07`/`0x08`) only between `ProcessSubscribe` (`0x05`) and `ProcessUnsubscribe` (`0x06`).

#### Scenario: Manifest and dynamic tick reassemble into a full SystemTelemetrySnapshot
- **WHEN** `RemoteSnapshotReassembler` receives a `ServerManifest` followed by a `TelemetryTick`
- **THEN** it produces a complete `SystemTelemetrySnapshot` matching the remote device's CPU/GPU/Memory/Temperatures/PowerCooling/Storage/Network/NPU metrics with unavailable optional fields preserved cleanly as `null`/`nil`

#### Scenario: Host opens and closes remote Process Picker
- **WHEN** the user opens `Ctrl+P` / `Cmd+P` on a remote pane, selects a process for Process Detail, and later closes the modal
- **THEN** the host sends `ProcessSubscribe(All)` when opening the picker, `ProcessSubscribe(Single, pid)` when inspecting a PID, and `ProcessUnsubscribe` when closing the modal so process sampling stops immediately on the agent

### Requirement: LAN Auto-Discovery (`_tessel._tcp`) with Manual Endpoint Fallback
The protocol MUST define `_tessel._tcp.local.` mDNS/DNS-SD discovery metadata (`v`, `os`, `id`, `fp` prefix, `host`) without ever broadcasting authentication tokens, and MUST support manual `host[:port]` (defaulting to port `7483`) connections when mDNS is unavailable or crossing subnets/VPNs.

#### Scenario: mDNS advertises device metadata safely without leaking credentials
- **WHEN** an agent advertises `_tessel._tcp.local.` on the LAN
- **THEN** the TXT record exposes protocol version, OS kind, agent ID, hostname, and truncated fingerprint preview only, never includes the pairing token, and manual `host[:port]` connections remain functional when mDNS is disabled or blocked
