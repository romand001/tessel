# headless-agent Specification

## Purpose

Define the lightweight, platform-native, strictly read-only headless `tessel-agent` daemons for Linux (Rust), Windows (C#), and macOS (Swift), covering demand-driven zero-idle telemetry/process sampling, first-run TLS/token identity bootstrap, and OS service installation.

## Requirements

### Requirement: Platform-Native Lightweight Headless Agents Across Linux, Windows, and macOS
The repository MUST provide dedicated headless `tessel-agent` binaries and service templates for Linux (`agent/linux` in Rust), Windows (`src/Tessel.Agent` in C# reusing Tessel's Windows telemetry providers), and macOS (`macos/Sources/TesselAgent` in Swift reusing `CTesselSensors` and unprivileged macOS telemetry providers), all serving `tessel-wire/1` over TLS 1.3.

#### Scenario: Linux Rust agent collects native telemetry and degrades missing sensors safely
- **WHEN** the Linux `tessel-agent` runs on an x86-64 or ARM64 Linux host (including virtualized CI environments lacking bare-metal `hwmon` thermal diodes, fans, battery, or discrete GPU)
- **THEN** it reads live CPU, per-core load, memory, storage, network, and available `hwmon`/DRM/battery metrics from `/proc` and `/sys`, degrades unavailable sensors cleanly to `null` (`"—"`), and serves valid `tessel-wire/1` snapshots without requiring root or crashing

#### Scenario: Windows and macOS headless agents reuse native hardware sensor stacks
- **WHEN** the Windows `Tessel.Agent` or macOS `tessel-agent` starts and serves a connected Tessel host
- **THEN** the Windows agent reuses Tessel's PawnIO/WMI/PDH hardware & process providers and the macOS agent reuses unprivileged `CTesselSensors` (`Mach`/`sysctl`/`IOKit`/`IOReport`/`IOHID`/`AppleSMC`/`libproc`), exposing full native telemetry over `tessel-wire/1`

### Requirement: Demand-Driven Zero-Idle Sampling and Strictly Read-Only Scope
Every headless agent MUST suspend hardware and process polling when zero authenticated clients are connected, MUST sample process lists only while at least one client holds an active `ProcessSubscribe` subscription, and MUST NOT expose any remote process termination, signaling, or system mutation commands.

#### Scenario: Agent idles with zero connected hosts
- **WHEN** `tessel-agent` is running with zero connected Tessel clients
- **THEN** the agent does not run periodic hardware or process polling loops until a client completes authentication, keeping idle CPU usage near `0%`

#### Scenario: Unauthenticated or unsupported mutation message is rejected
- **WHEN** a client sends an unknown or unsupported message type code to `tessel-agent`
- **THEN** the agent rejects the frame with `Error` (`0x7F`, code `3` = `BadFrame`) and never performs process termination or system state mutation

### Requirement: First-Run Self-Signed TLS Identity, Token Generation, and Service Installation
On first startup without existing credentials, `tessel-agent` MUST generate and persist a self-signed TLS certificate (`cert.pem`/`key.pem`) and random pairing token with owner-only permissions, print its endpoint, SHA-256 fingerprint, and token, support CLI/env overrides (`--bind`, `--port`, `--token`, `--config-dir`, `--no-mdns`), and ship service install scripts for Linux (`systemd`), Windows, and macOS (`launchd`).

#### Scenario: First-run bootstrap persists TLS identity and prints pairing credentials
- **WHEN** `tessel-agent` starts against an empty `--config-dir`
- **THEN** it creates `cert.pem`, `key.pem`, and `config.json` with a randomly generated token, prints the SHA-256 fingerprint and token, and reloads the identical certificate fingerprint and token on subsequent restarts
