# remote-protocol Specification

## Purpose

Define the `tessel-wire/1` remote telemetry wire protocol over TLS (TLS 1.3 preferred with TLS 1.2 fallback for Windows 10 SChannel compatibility), including 5-byte length-prefixed framing, zero-dependency RFC 8949 canonical integer-keyed CBOR encoding, `ServerManifest`/`TelemetryTick` split reassembly, demand-driven read-only process subscriptions, SHA-256 TOFU certificate pinning, constant-time pairing token authentication, OS-backed credential storage, and zero-secret `_tessel._tcp` mDNS discovery.

## Requirements

### Requirement: Length-Prefixed Binary Framing Over TLS (`tessel-wire/1`)
The remote telemetry protocol (`tessel-wire/1`) MUST transport messages over a persistent TLS TCP connection (`TCP_NODELAY`, TLS 1.3 preferred with TLS 1.2 compatibility fallback for Windows 10 SChannel, default port `7483`, `10s` handshake and `ClientHello` timeout) using a 5-byte frame envelope (`[4-byte uint32 big-endian payload length][1-byte message type][payload]`) capped at `4,194,304` bytes (`4 MiB`) and structured `Error` (`0x7F`) codes (`1..5`).

#### Scenario: Valid binary frame round-trips identically across implementations
- **WHEN** a `tessel-wire/1` encoder in C#, Swift, or Rust frames a message payload of length `L <= 4,194,304` with message type `T`
- **THEN** the resulting byte stream begins with big-endian `uint32(L)` followed by byte `T` and exact payload bytes, and every decoder extracts `(T, payload)` identically without loss

#### Scenario: Oversized, malformed, or stalled handshake frame is rejected safely
- **WHEN** a peer sends a frame header declaring payload length `> 4,194,304` bytes, closes mid-frame, sends an unsupported protocol version, or stalls past the `10s` handshake/`ClientHello` timeout
- **THEN** the receiver aborts safely with the corresponding structured `Error` code (`2=UnsupportedVersion`, `3=BadFrame`, `1=AuthFailed`, `4=RateLimited`, `5=Internal`) or timeout teardown and closes the connection without unbounded memory allocation

### Requirement: Zero-Dependency Canonical Integer-Keyed CBOR Wire Codec
All `tessel-wire/1` payloads MUST use a zero-dependency RFC 8949 canonical integer-keyed CBOR codec (`uint` keys sorted strictly ascending, IEEE 754 float64 normalizing `-0.0 → +0.0`, max nesting depth `16`, strict UTF-8), rejecting non-finite floats, indefinite lengths, duplicate/non-uint map keys, and trailing bytes while ignoring unknown integer keys for forward compatibility.

#### Scenario: C#, Swift, and Rust produce byte-identical CBOR frames
- **WHEN** C#, Swift, and Rust conformance suites encode and decode every message type defined in `shared/conformance-tests/remote-protocol.json`
- **THEN** all three implementations emit exact byte-for-byte identical canonical CBOR wire bytes, reject malformed/non-finite/deeply-nested (`> 16`) inputs, and skip unknown extension keys cleanly without error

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

### Requirement: Session Keepalive Latency Probes and Bounded Reconnect Backoff
Connected Tessel hosts MUST send periodic `Ping` (`0x09`) probes every `5s` to compute live round-trip latency from `Pong` (`0x0A`) (clamped to `[0, 60_000] ms`) and MUST retry transient network drops using bounded exponential backoff while stopping immediately on permanent authentication or certificate-pin failures.

#### Scenario: Connected client tracks live RTT and recovers from transient drops
- **WHEN** a remote session is active and later experiences a transient TCP drop
- **THEN** `Ping`/`Pong` updates the pane latency readout every `5s` while connected, and upon disconnect the client retries with bounded exponential backoff until reconnected (without retrying `AuthFailed` or `CertificateMismatch` errors)

### Requirement: OS-Backed Credential Storage Without Plaintext Secrets
Tessel hosts MUST store remote agent pairing tokens exclusively in OS-protected or encrypted credential storage (Windows DPAPI, macOS Keychain, or Linux FreeDesktop Secret Service with `0600` AES-256-GCM XDG fallback) and MUST NEVER write plaintext tokens to `settings.json`.

#### Scenario: Paired remote device persists token securely outside settings.json
- **WHEN** a user completes inline TOFU pairing on Windows, macOS, or Linux
- **THEN** `settings.json` stores only non-secret device metadata (`DeviceId`, `DisplayName`, `Host`, `Port`, `CertificateFingerprintSha256`, `OsKind`) while the pairing token is stored in Windows DPAPI (`%LocalAppData%\Tessel\credentials.bin.json`), macOS Keychain (`com.tessel.remote-agent.tokens`), or Linux FreeDesktop Secret Service (`secret-tool`) with `0600` AES-256-GCM `$XDG_DATA_HOME/tessel/credentials.enc` fallback

### Requirement: LAN Auto-Discovery (`_tessel._tcp` and `_ssh._tcp`) with Manual Endpoint Fallback
The protocol MUST define zero-secret `_tessel._tcp.local.` mDNS metadata and SRV resolution across active LAN interfaces, SHOULD discover bare SSH-capable hosts via layered `~/.ssh/config` parsing, broadened mDNS (`_ssh._tcp`, `_sftp-ssh._tcp`, `_workstation._tcp`), and on-demand TCP `22`/`7483` probing with read-only 1-line SSH banner OS classification, and MUST support manual `host[:port]` fallback.

#### Scenario: mDNS advertises device metadata safely without leaking credentials
- **WHEN** an agent advertises `_tessel._tcp.local.` on the LAN (including on a custom `--port`)
- **THEN** the TXT record exposes protocol version, OS kind, agent ID, hostname, and truncated fingerprint preview only, never includes the pairing token, both Windows and macOS browsers resolve the advertised host and SRV port accurately across active IPv4 LAN interfaces, and manual `host[:port]` connections remain functional when mDNS is disabled or blocked

#### Scenario: Layered discovery finds SSH-capable hosts without `_ssh._tcp` mDNS broadcasts
- **WHEN** LAN or configured hosts expose SSH on TCP port `22` (or appear as non-wildcard entries in `~/.ssh/config`) without broadcasting `_ssh._tcp.local.` over mDNS, and the user opens the Device Selector or triggers an explicit `Scan LAN` sweep
- **THEN** Tessel parses `~/.ssh/config` (preserving alias display names, `User`, and `Port`), probes local ARP/mDNS candidates (and local `/24` addresses only on explicit `Scan LAN`) on TCP ports `22` and `7483` using bounded concurrency, classifies OS hints (`LINUX`, `WINDOWS`, `MACOS`, or `SSH`) strictly from the unauthenticated 1-line SSH banner, and merges duplicate entries by IP/host/alias cleanly without running background subnet scans while idle
