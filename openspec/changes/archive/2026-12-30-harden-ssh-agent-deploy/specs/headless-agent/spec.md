# headless-agent Delta Specification

## MODIFIED Requirements

### Requirement: Uniform Auth Failure Throttling and OS Service Installation
All three headless agents (Windows, Linux, and macOS) MUST enforce identical per-IP authentication failure throttling (`>= 5` failures within `60s` applies progressive `500ms × count` backoff capped at `5s`; `>= 10` failures within `60s` returns `Error(RateLimited)` code `4`), and the repository MUST ship OS service definitions and install scripts for Linux (`systemd`), Windows (Scheduled Task), and macOS (`launchd`).

#### Scenario: Repeated failed authentication attempts trigger identical per-IP backoff and RateLimited rejection
- **WHEN** a client IP sends `5..9` invalid `ClientHello` tokens within `60s` (and subsequently `10+` failures within `60s`) to Windows, Linux, or macOS `tessel-agent`
- **THEN** failures `5..9` incur progressive delay (`500ms × count`, max `5s`) before returning `Error(AuthFailed)`, failure `10+` returns `Error(RateLimited)` (code `4`) after backoff without accepting the session, and a valid authentication clears the failure counter

#### Scenario: Service installation scripts register platform daemons and print pairing credentials
- **WHEN** an operator runs `scripts/install-linux-agent.sh` (hardened `systemd` unit `packaging/linux/tessel-agent.service` running as `tessel-agent` with `StateDirectoryMode=0700`, `NoNewPrivileges=true`, `ProtectSystem=strict`, `ProtectHome=true`, `PrivateTmp=true`), `packaging/windows/install-agent.ps1` (`SYSTEM` Scheduled Task `TesselHeadlessAgent`), or `scripts/install-macos-agent.sh` (`launchd` `com.tessel.agent` plist)
- **THEN** the script builds/installs `tessel-agent`, bootstraps and prints the SHA-256 fingerprint and pairing token via `tessel-agent status` before starting or restarting the background service (avoiding first-run identity file races), and registers and starts the background service
