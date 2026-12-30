# Design: Harden Remote SSH & Local Agent Install Scripts

## Architecture & Key Decisions

### 1. Strict LF Line Endings for POSIX SSH Scripts
- `RemoteAgentDeployer.BuildPosixSshInstallScript` in `src/Tessel.Core/RemoteAgentDeployer.cs` MUST construct its output using explicit `'\n'` line endings (via an array/list joined with `"\n"` + trailing `"\n"`, matching Swift's `RemoteAgentDeployer.swift`) rather than `StringBuilder.AppendLine()`.
- `SshRemoteAgentDeployerService.DeployViaSshAsync` additionally normalizes any `\r\n` or `\r` to `\n` before passing the script as `stdinPayload` to `ssh ... sh -s` as defense-in-depth.

### 2. Deterministic Identity Bootstrap Before Daemon Launch
- All `tessel-agent` binaries support `tessel-agent status --port <port> [--config-dir <dir>]`, which idempotently creates or loads `config.json`, `cert.pem`, and `key.pem` and exits `0` without binding TCP.
- Ordering `status` **before** starting/restarting the daemon guarantees a single writer during first-run identity generation:
  - **Linux systemd**: create `tessel-agent` group & user -> create `/var/lib/tessel-agent` (`0700`) -> write unit file -> run `tessel-agent status` as `tessel-agent` -> `systemctl daemon-reload` -> `systemctl enable tessel-agent` -> `systemctl restart tessel-agent`.
  - **Linux user-fallback**: `mkdir -p "$HOME/.local/bin"` -> `pkill -x tessel-agent 2>/dev/null || true` -> `install -m 0755` -> run `tessel-agent status --port <port>` -> launch `nohup ... >/tmp/tessel-agent.log 2>&1 </dev/null &`.
  - **macOS LaunchAgent**: `launchctl unload` -> `install -m 0755` -> write plist -> run `tessel-agent status --port <port>` -> `launchctl load -w`.
  - **Windows OpenSSH PowerShell**: `Stop-Process` -> `Expand-Archive` -> run `& $exe status --port <port> --config-dir $configDir` -> register/start Scheduled Task (admin) or `Start-Process` (user fallback).
  - **Local repo install scripts**: apply the same status-before-start ordering in `scripts/install-linux-agent.sh` and `scripts/install-macos-agent.sh` (`packaging/windows/install-agent.ps1` already follows this ordering).
- Because the POSIX script runs under `set -eu` and PowerShell runs under `$ErrorActionPreference = 'Stop'`, any failure starting the service still aborts with a non-zero exit code so the deployer reports failure rather than silently pairing to a stopped agent.

### 3. Linux Privilege, Systemd PID 1, Group, and Checksum Hardening
- **Private scratch variable**: Use `WORK_DIR=$(mktemp -d)` and `trap 'rm -rf "$WORK_DIR"' EXIT` so an exported `TMPDIR` is never overwritten.
- **Explicit `SUDO` detection**:
  ```sh
  SUDO=""
  if [ "$(id -u)" -ne 0 ] && command -v sudo >/dev/null 2>&1; then
    SUDO="sudo -n"
  fi
  ```
- **Systemd PID 1 pre-check**: Gate the system install branch on `command -v systemctl >/dev/null 2>&1 && [ -d /run/systemd/system ] && $SUDO install -m 0755 "$BIN" /usr/local/bin/tessel-agent 2>/dev/null` so containers/WSL without systemd cleanly take the user-fallback branch before mutating `/usr/local/bin`.
- **Group + User creation**:
  ```sh
  $SUDO groupadd --system tessel-agent 2>/dev/null || true
  $SUDO useradd --system --gid tessel-agent --no-create-home --shell /usr/sbin/nologin tessel-agent 2>/dev/null || true
  ```
- **Root and `(root)`-only sudoers compatible `status` execution**:
  ```sh
  if [ "$(id -u)" -eq 0 ]; then
    su -s /bin/sh tessel-agent -c "/usr/local/bin/tessel-agent status --port <port> --config-dir /var/lib/tessel-agent"
  elif sudo -n -u tessel-agent true 2>/dev/null; then
    sudo -n -u tessel-agent /usr/local/bin/tessel-agent status --port <port> --config-dir /var/lib/tessel-agent
  else
    $SUDO su -s /bin/sh tessel-agent -c "/usr/local/bin/tessel-agent status --port <port> --config-dir /var/lib/tessel-agent"
  fi
  ```
- **Checksum parsing**: Match exact filename in `SHA256SUMS.txt` using `awk`, stripping `\r` and any leading `*`, and lowercasing both expected and actual SHA-256 digests before comparing.

### 4. Read-Only Host Firewall Detection
- On Linux, after starting the agent, check read-only firewall state without failing the deploy (`|| true`):
  - If `command -v ufw >/dev/null 2>&1`, inspect `$SUDO ufw status 2>/dev/null`: when `Status: active` is present and no line allows `<port>` or `<port>/tcp`, emit `TESSEL_FIREWALL_BLOCKED=ufw`.
  - Else if `command -v firewall-cmd >/dev/null 2>&1` and `$SUDO firewall-cmd --state >/dev/null 2>&1` and `! $SUDO firewall-cmd --query-port=<port>/tcp >/dev/null 2>&1`, emit `TESSEL_FIREWALL_BLOCKED=firewalld`.
- Add pure helper `RemoteAgentDeployer.ParseFirewallWarning(string stdout)` (C#) / `RemoteAgentDeployer.parseFirewallWarning(_ stdout: String) -> String?` (Swift) and append a clear warning note to `RemoteDeployResult.Summary` when detected.

## Test Strategy & Design Decisions

- **Pure C# & Swift Unit Tests (`tests/Tessel.Core.Tests/RemoteLoopbackTests.cs`, `macos/Tests/TesselCoreTests/SharedConformanceTests.swift`)**:
  - Assert `BuildPosixSshInstallScript` contains zero `'\r'` characters (preventing Windows CRLF regressions on all platforms including Windows CI).
  - Assert script structural invariants: `WORK_DIR` (no `TMPDIR=` clobber), `[ -d /run/systemd/system ]` before `/usr/local/bin/tessel-agent`, `groupadd --system tessel-agent`, root-safe `su -s /bin/sh tessel-agent` status fallback, and exact bootstrap-before-start ordering across Linux systemd, Linux user-fallback, macOS LaunchAgent, and Windows PowerShell.
  - Assert `ParseFirewallWarning` / `parseFirewallWarning` parses `TESSEL_FIREWALL_BLOCKED=ufw` and `TESSEL_FIREWALL_BLOCKED=firewalld` cleanly and returns `null`/`nil` when absent.
- **Live POSIX Shell Verification on Unix (`tests/Tessel.Core.Tests/RemoteLoopbackTests.cs`)**:
  - On non-Windows hosts (Linux & macOS CI), pipe `BuildPosixSshInstallScript` directly into `/bin/sh -n` to guarantee valid POSIX shell syntax (`dash`/`sh`).
  - Run a fully sandboxed end-to-end execution test of `BuildPosixSshInstallScript(uploadedArchivePath: ...)` under `/bin/sh -s` with a temporary `$HOME`, a minimal `PATH` excluding `systemctl` (exercising the user-fallback branch), and a fake `tessel-agent` binary inside a real `.tar.gz` archive that logs invocation order (`status` vs daemon launch) and prints valid `tessel-agent status` output — verifying zero errors, `status` executes strictly before daemon startup, and `ParseAgentStatusOutput` parses the resulting stdout cleanly.
- **Platform Verification Boundaries**:
  - Linux verification runs locally via `bash scripts/verify-linux.sh` (`.NET` `-warnaserror` build, `Tessel.Core.Tests`, `Tessel.Linux.Tests`, `openspec validate --all --strict`, Spec Process Gate, and Rust `verify-linux-agent.sh`).
  - Windows WPF (`scripts/verify.ps1`) and macOS Swift (`scripts/verify-macos.sh`) runtime execution remain covered by CI (`windows-latest` and `macos-15`) since this workspace is a Linux host; static C#/Swift parity audit is recorded honestly per `docs/SPEC_PROCESS.md`.
