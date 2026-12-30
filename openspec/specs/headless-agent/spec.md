# headless-agent Specification

## Purpose

Define the lightweight, platform-native, strictly read-only headless `tessel-agent` daemons for Linux (Rust), Windows (C#), and macOS (Swift), covering demand-driven zero-idle telemetry/process sampling, first-run TLS/token identity bootstrap, and OS service installation.

## Requirements

### Requirement: Platform-Native Lightweight Headless Agents Across Linux, Windows, and macOS
The repository MUST provide dedicated headless `tessel-agent` binaries and service templates for Linux (`agent/linux` in Rust), Windows (`src/Tessel.Agent` in C# reusing Tessel's Windows telemetry providers), and macOS (`macos/Sources/TesselAgent` in Swift reusing `CTesselSensors` and unprivileged macOS telemetry providers), all serving `tessel-wire/1` over TLS 1.3.

#### Scenario: Linux Rust agent collects native telemetry and degrades missing sensors safely
- **WHEN** the Linux `tessel-agent` runs on an x86-64 or ARM64 Linux host (including desktop GPUs, multi-socket servers, Raspberry Pi / ARM SBCs, or virtualized CI VMs)
- **THEN** it reads live CPU, per-core load/clocks/coretemp, dynamic `sysconf` tick rate and page size, multi-socket RAPL/`amd_energy` power, memory, storage, network, NVIDIA GPUs via runtime `dlopen` NVML (including per-PID GPU %), AMD/Intel DRM+hwmon GPU metrics, `thermal_zone` fallback, battery (`power_now` or `current_now * voltage_now`), and `/sys/class/accel` NPU metrics when exposed, degrading unavailable sensors cleanly to `null` (`"—"`) without requiring root or crashing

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

### Requirement: First-Run TLS Identity Bootstrap, CLI Interface, and Environment Overrides
`tessel-agent` MUST bootstrap and persist a self-signed ECDSA P-256 TLS certificate (`cert.pem`/`key.pem`) and `TESL-XXXX-XXXX-XXXX-XXXX` token in `config.json` (owner-only permissions) in platform default config directories, support `status`, `-h`/`--help`, CLI flags (`--bind`, `--port`, `--token`, `--config-dir`, `--no-mdns`), and `TESSEL_AGENT_PORT`/`TOKEN`/`CONFIG_DIR` env vars (CLI takes precedence; `--token` overrides in memory only).

#### Scenario: First-run bootstrap and status subcommand inspect credentials without binding TCP
- **WHEN** `tessel-agent status` runs against an empty `--config-dir` (or default `%ProgramData%\TesselAgent` on Windows, `~/Library/Application Support/TesselAgent` on macOS, `$XDG_CONFIG_HOME/tessel-agent` → `$HOME/.config/tessel-agent` → `/var/lib/tessel-agent` on Linux)
- **THEN** it creates `cert.pem`, `key.pem`, and `config.json`, prints hostname, agent ID, listen endpoint, SHA-256 fingerprint, and token, exits `0` without starting the network server, and reloads the identical identity on subsequent runs

#### Scenario: Invalid CLI arguments, custom bind, or runtime failures behave consistently across OSes
- **WHEN** `tessel-agent` is invoked on Windows, Linux, or macOS with `--bind <ip>`, `--token`, unknown flags, or invalid ports
- **THEN** all three agents validate and honor `--bind <ip>` (binding only the specified local interface when non-wildcard), return exit code `2` on invalid CLI args, `1` on runtime failure, and `0` on `--help`/`status`, and keep `--token` overrides in memory without overwriting `config.json`

### Requirement: Uniform Auth Failure Throttling and OS Service Installation
All three headless agents (Windows, Linux, and macOS) MUST enforce identical per-IP authentication failure throttling (`>= 5` failures within `60s` applies progressive `500ms × count` backoff capped at `5s`; `>= 10` failures within `60s` returns `Error(RateLimited)` code `4`), and the repository MUST ship OS service definitions and install scripts for Linux (`systemd`), Windows (Scheduled Task), and macOS (`launchd`).

#### Scenario: Repeated failed authentication attempts trigger identical per-IP backoff and RateLimited rejection
- **WHEN** a client IP sends `5..9` invalid `ClientHello` tokens within `60s` (and subsequently `10+` failures within `60s`) to Windows, Linux, or macOS `tessel-agent`
- **THEN** failures `5..9` incur progressive delay (`500ms × count`, max `5s`) before returning `Error(AuthFailed)`, failure `10+` returns `Error(RateLimited)` (code `4`) after backoff without accepting the session, and a valid authentication clears the failure counter

#### Scenario: Service installation scripts register platform daemons and print pairing credentials
- **WHEN** an operator runs `scripts/install-linux-agent.sh` (hardened `systemd` unit `packaging/linux/tessel-agent.service` running as `tessel-agent` with `StateDirectoryMode=0700`, `NoNewPrivileges=true`, `ProtectSystem=strict`, `ProtectHome=true`, `PrivateTmp=true`), `packaging/windows/install-agent.ps1` (`SYSTEM` Scheduled Task `TesselHeadlessAgent`), or `scripts/install-macos-agent.sh` (`launchd` `com.tessel.agent` plist)
- **THEN** the script builds/installs `tessel-agent`, bootstraps and prints the SHA-256 fingerprint and pairing token via `tessel-agent status` before starting or restarting the background service (avoiding first-run identity file races), and registers and starts the background service
