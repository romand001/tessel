# remote-protocol Delta Specification

## MODIFIED Requirements

### Requirement: LAN Auto-Discovery (`_tessel._tcp` and `_ssh._tcp`) with Manual Endpoint Fallback
The protocol MUST define zero-secret `_tessel._tcp.local.` mDNS metadata and SRV resolution across active LAN interfaces, SHOULD discover bare SSH-capable hosts via layered `~/.ssh/config` parsing, broadened mDNS (`_ssh._tcp`, `_sftp-ssh._tcp`, `_workstation._tcp`), and on-demand TCP `22`/`7483` probing with read-only 1-line SSH banner OS classification, and MUST support manual `host[:port]` fallback.

#### Scenario: mDNS advertises device metadata safely without leaking credentials
- **WHEN** an agent advertises `_tessel._tcp.local.` on the LAN (including on a custom `--port`)
- **THEN** the TXT record exposes protocol version, OS kind, agent ID, hostname, and truncated fingerprint preview only, never includes the pairing token, both Windows and macOS browsers resolve the advertised host and SRV port accurately across active IPv4 LAN interfaces, and manual `host[:port]` connections remain functional when mDNS is disabled or blocked

#### Scenario: Layered discovery finds SSH-capable hosts without `_ssh._tcp` mDNS broadcasts
- **WHEN** LAN or configured hosts expose SSH on TCP port `22` (or appear as non-wildcard entries in `~/.ssh/config`) without broadcasting `_ssh._tcp.local.` over mDNS, and the user opens the Device Selector or triggers an explicit `Scan LAN` sweep
- **THEN** Tessel parses `~/.ssh/config` (preserving alias display names, `User`, and `Port`), probes local ARP/mDNS candidates (and local `/24` addresses only on explicit `Scan LAN`) on TCP ports `22` and `7483` using bounded concurrency, classifies OS hints (`LINUX`, `WINDOWS`, `MACOS`, or `SSH`) strictly from the unauthenticated 1-line SSH banner, and merges duplicate entries by IP/host/alias cleanly without running background subnet scans while idle
