# Proposal: Harden Remote SSH & Local Agent Install Scripts

## Why

A real-world SSH agent deployment from the Windows Tessel desktop app to a Linux host (`compute.local` / Ubuntu 24.04) failed immediately during `ssh ... sh -s` with zero files written. Forensic investigation of the remote SSH journal and `RemoteAgentDeployer` uncovered four concrete defects blocking or destabilizing remote and local `tessel-agent` installations:

1. **Windows CRLF (`\r\n`) breaks POSIX `sh -s` on line 1**: `RemoteAgentDeployer.BuildPosixSshInstallScript` (C#) builds its POSIX shell script via `StringBuilder.AppendLine()`, emitting `\r\n` on Windows hosts. Piping `set -eu\r\n` into Linux `/bin/sh` (`dash`) aborts immediately with `sh: 1: set: Illegal option -` (exit code 2).
2. **First-run identity bootstrap race**: The SSH install scripts (Linux systemd, Linux user-fallback, macOS LaunchAgent, and Windows PowerShell) and local repository install scripts (`scripts/install-linux-agent.sh`, `scripts/install-macos-agent.sh`) start/restart the background `tessel-agent` daemon *before* invoking `tessel-agent status`. On a fresh install, both processes concurrently create `config.json`, `cert.pem`, and `key.pem`, risking truncated JSON/PEM reads or mismatched pairing credentials/fingerprints.
3. **Linux privilege, init-system, and group edge cases**:
   - When deploying over SSH as `root` (`id -u == 0`), `SUDO` is empty, causing `$SUDO -u tessel-agent ...` to execute `-u tessel-agent ...` (`-u: not found`).
   - When sudoers permits only `(root) NOPASSWD: ALL` (not `(ALL)`), `sudo -n -u tessel-agent` fails even though `sudo -n su -s /bin/sh tessel-agent -c ...` succeeds.
   - Checking `command -v systemctl` after `$SUDO install` (and without checking `[ -d /run/systemd/system ]`) can write `/usr/local/bin/tessel-agent` and fail in containers/WSL where `systemctl` exists on disk but systemd is not PID 1.
   - Distros with `USERGROUPS_ENAB no` may not automatically create a `tessel-agent` group during `useradd --system`, causing `install -g tessel-agent` and `Group=tessel-agent` in the systemd unit to fail.
   - Reassigning `TMPDIR=$(mktemp -d)` can clobber an exported `TMPDIR` environment variable on macOS/Linux.
   - `grep " $ASSET"` checksum lookup can mis-handle CRLF `SHA256SUMS.txt`, binary `*filename` prefixes, uppercase hex, or filename prefix collisions.
4. **Silent host firewall blocks**: Active Linux host firewalls (`ufw` / `firewalld`) blocking TCP port `7483` cause post-install auto-pairing to time out with no indication during deployment that the host firewall blocked the port.

## What Changes

- **Strict LF POSIX script generation & defensive normalization**: Emit `\n` (LF) exclusively in C# `RemoteAgentDeployer.BuildPosixSshInstallScript` (matching Swift parity) and normalize `\r\n`/`\r` defensively before streaming stdin to `sh -s`.
- **Race-free identity bootstrap before daemon start**: Run `tessel-agent status` to initialize/read TLS credentials *before* starting or restarting the background service across all SSH deploy targets (Linux systemd, Linux user-fallback, macOS LaunchAgent, Windows PowerShell) in both C# and Swift, as well as `scripts/install-linux-agent.sh` and `scripts/install-macos-agent.sh`.
- **Hardened Linux privileged & fallback deployment**:
  - Replace `TMPDIR` with `WORK_DIR`, use explicit `if` guards under `set -eu`, and parse `SHA256SUMS.txt` via exact-match `awk` (stripping `\r` and leading `*`, case-insensitive hex).
  - Verify `command -v systemctl >/dev/null 2>&1 && [ -d /run/systemd/system ]` *before* attempting `/usr/local/bin/tessel-agent` install.
  - Ensure group `tessel-agent` exists (`groupadd --system`) before `useradd --system --gid tessel-agent`.
  - Support `root` SSH login, `(ALL)` passwordless sudo, and `(root)`-only passwordless sudo via `su -s /bin/sh tessel-agent -c ...` fallback when invoking `tessel-agent status`.
  - Use `systemctl enable tessel-agent` + `systemctl restart tessel-agent` (avoiding double-start on fresh installs).
  - Stop any existing user-mode `tessel-agent` *before* overwriting `$HOME/.local/bin/tessel-agent`.
- **Non-destructive Linux firewall diagnostic**: Perform a read-only check for active `ufw` or `firewalld` blocking the configured TCP port, emit `TESSEL_FIREWALL_BLOCKED=<firewall>`, and surface an actionable warning in `RemoteDeployResult.Summary` (both C# and Swift) without mutating host firewall policy automatically.
- **Specs & Regression Tests**: Tighten `multi-pane-workspace` and `headless-agent` OpenSpec requirements and add C# (`Tessel.Core.Tests`) and Swift (`TesselCoreTests`) regression tests — including `/bin/sh -n` syntax validation and live sandboxed POSIX `sh -s` execution on Unix.

## Out of Scope

- Automatically mutating or opening remote host firewall rules (`ufw allow` / `firewall-cmd --add-port`) inside the automated SSH deploy script (host firewall changes remain explicit operator actions so internet-facing machines are never exposed unexpectedly).
- Adding interactive password/sudo TTY prompts or changing `tessel-wire/1` read-only wire protocol semantics.
- Changing Windows `Tessel.Agent` or macOS/Linux telemetry collection logic.
- Modifying `shared/design-tokens.json` or pre-existing `shared/conformance-tests/*.json` files.
