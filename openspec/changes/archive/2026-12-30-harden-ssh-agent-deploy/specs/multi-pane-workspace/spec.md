# multi-pane-workspace Delta Specification

## MODIFIED Requirements

### Requirement: Saved Device Management, Network SSH Install, and Agent Update From App
Both Windows and macOS apps MUST provide UI controls in the Device Selector and pane headers to forget saved devices (with inline two-step confirmation, clearing `settings.json` and OS credentials), re-pair saved devices, discover bare LAN hosts (`_ssh._tcp`) to push-install `tessel-agent` via SSH (verifying `SHA256SUMS.txt` or uploading a local archive, with copyable one-liner fallback), and update outdated agents using live app version comparison.

#### Scenario: User forgets or re-pairs a saved remote device from Device Selector
- **WHEN** the user triggers Forget (`✕` → `Sure?`, or pressing `Delete` twice) on a saved remote device, or clicks `Re-pair` on a saved device (or `RE-PAIR` in an errored pane header)
- **THEN** the first Forget click/keypress arms an inline red `Sure?` confirmation (canceled if selection or query changes) and the second closes any open pane, deletes its token from DPAPI/Keychain, and removes it from `settings.json`; `Re-pair` re-probes its TLS leaf certificate and opens the inline TOFU pairing form while preserving any saved non-secret `SshUsername` / `SshPort` metadata

#### Scenario: User installs or updates tessel-agent on a LAN device via SSH from the app
- **WHEN** the user selects a discovered `_ssh._tcp` LAN host (`INSTALL`), an outdated connected pane (`↑ UPDATE`), or a saved device's `Update` action, provides SSH target credentials (pre-filled from saved `SshUsername`/`SshPort` when available), and confirms
- **THEN** Tessel probes the remote OS over SSH (supporting Linux/macOS POSIX shell and Windows OpenSSH PowerShell targets), deploys the matching `tessel-agent` binary verified against `SHA256SUMS.txt` (surfacing a clear warning if falling back from system service to user-mode background launch), persists optional `SshUsername`/`SshPort`, parses `tessel-agent status` output, and auto-pairs or reconnects the pane while keeping `tessel-wire/1` strictly read-only

#### Scenario: POSIX SSH install script uses LF-only line endings and avoids startup/privilege failures
- **WHEN** Tessel builds and streams a POSIX SSH install/update script (`BuildPosixSshInstallScript`) from any host OS (including Windows) to a Linux or macOS target via `ssh ... sh -s`
- **THEN** the generated script MUST contain strictly LF (`\n`) line endings with zero CR (`\r`) characters, MUST validate `[ -d /run/systemd/system ]` before installing a systemd service, MUST support `root` SSH sessions as well as `(ALL)` and `(root)`-only passwordless `sudo` when executing `tessel-agent status`, MUST execute `tessel-agent status` before starting or restarting the background service across Linux systemd, Linux user-fallback, macOS LaunchAgent, and Windows OpenSSH PowerShell targets so first-run identity files never race, and MUST detect active Linux host firewalls (`ufw`/`firewalld`) blocking the agent TCP port to surface an actionable non-destructive warning in the deployment summary
