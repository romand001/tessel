# Security Policy

## Supported Versions

| Version | Supported |
| --- | --- |
| `0.x` (Beta) | Yes |

## Reporting a Vulnerability

Please **do not** report security vulnerabilities through public GitHub issues.

Use GitHub's private vulnerability reporting feature:
- Open a private advisory at [github.com/romand001/tessel/security/advisories/new](https://github.com/romand001/tessel/security/advisories/new).

Include as much detail as possible (affected platform, version, reproduction steps, and impact). You should receive an acknowledgement within a few days.

## Privilege, Network & Telemetry Transparency

Tessel is a native hardware and process monitor designed for transparency, read-only safety, and minimal attack surface:

- **Zero analytics or tracking:** Tessel never collects analytics, telemetry, crash dumps, or usage metrics, and never phones home to a cloud backend.
- **Explicit, user-initiated networking only:**
  - **Remote monitoring (`tessel-wire/1`):** Connections to remote `tessel-agent` daemons use **TLS 1.3** (with TLS 1.2 fallback), **Trust-On-First-Use (TOFU) SHA-256 leaf certificate pinning**, constant-time pairing token authentication, and per-IP auth throttling. If a remote certificate fingerprint changes unexpectedly, Tessel aborts the handshake before transmitting the stored token.
  - **LAN discovery:** Optional local-subnet mDNS (`_tessel._tcp.local.`, `_ssh._tcp.local.`) advertises only non-secret device metadata (hostname, OS, protocol version, truncated fingerprint prefix) and **never** broadcasts authentication tokens. On-demand **Scan LAN** runs only when triggered by the user.
  - **One-click SSH agent deploy:** Runs strictly when invoked by the user via system OpenSSH, downloads release archives from GitHub Releases, and verifies `SHA256SUMS.txt` before installing.
  - **Release update checks:** Optional GitHub Releases API check (`Settings → Updates & About`) queries only public release metadata on `github.com/romand001/tessel`.
  - **Optional Windows installer downloads:** The Windows Inno Setup installer only contacts `winget` or `github.com/namazso/PawnIO.Setup` if you opt in to installing `.NET 10 Desktop Runtime` or PawnIO during setup.
- **Strictly read-only by design:** Neither the desktop app nor `tessel-agent` exposes process termination, signaling, shell execution, or hardware register writes in `0.x` (beta). Unknown protocol frames are rejected immediately with `BadFrame`.
- **Windows unprivileged app & local sensor service (`TesselSensorService`):**
  - `Tessel.exe` declares `asInvoker` in `src/Tessel.App/app.manifest` and launches **completely unprivileged** (zero UAC prompts).
  - For hardware temperatures, package/core wattage, and fan tachometers, the optional zero-idle `TesselSensorService` (`LocalSystem`) queries `LibreHardwareMonitorLib` via the signed **[PawnIO](https://pawnio.eu/)** kernel driver (Tessel **never** ships or uses the legacy unsigned `WinRing0` driver) and exposes read-only snapshots over a strictly local Named Pipe (`\\.\pipe\TesselLocalSensors`) hardened with `PIPE_REJECT_REMOTE_CLIENTS` and an explicit local-only ACL.
- **macOS unprivileged execution:**
  - Both the native Swift/SwiftUI macOS app and `tessel-agent` run entirely as a standard user with **no root privileges, no kernel extensions (KEXT/DriverKit), and no privileged helper daemon**.
- **Linux unprivileged execution:**
  - Both the native .NET 10 / Avalonia Linux desktop app and the Rust headless `tessel-agent` run completely unprivileged reading `/proc`, `/sys`, and optional runtime `dlopen` NVIDIA NVML (`libnvidia-ml.so.1`) with **no `sudo`, no `setuid` helpers, and no custom kernel modules**. The shipped `systemd` unit (`packaging/linux/tessel-agent.service`) enforces `NoNewPrivileges=true`, `ProtectSystem=strict`, `ProtectHome=true`, and `PrivateTmp=true`.
- **Secure credential & local settings storage:**
  - Remote agent pairing tokens are **never** stored in plaintext `settings.json`:
    - **Windows:** Windows DPAPI (`ProtectedData`, `CurrentUser` scope)
    - **macOS:** macOS Keychain
    - **Linux:** FreeDesktop Secret Service (`secret-tool`, passed over stdin) with an owner-only (`0600`) AES-256-GCM encrypted fallback (`$XDG_DATA_HOME/tessel/credentials.enc`)
  - Local preferences are stored only on disk:
    - Windows: `%LocalAppData%\Tessel\settings.json`
    - macOS: `~/Library/Application Support/Tessel/settings.json`
    - Linux: `$XDG_CONFIG_HOME/tessel/settings.json` (default `~/.config/tessel/settings.json`)

## Verifying Release Integrity

Every GitHub Release includes a `SHA256SUMS.txt` file generated during CI packaging. Before running a downloaded binary, verify its checksum:

**Windows (PowerShell):**
```powershell
Get-FileHash .\Tessel-v0.7.1-Windows-x64-Setup.exe -Algorithm SHA256
# Compare with the matching line in SHA256SUMS.txt
```

**macOS / Linux (Terminal):**
```bash
shasum -a 256 -c SHA256SUMS.txt --ignore-missing
# or on Linux:
sha256sum -c SHA256SUMS.txt --ignore-missing
```

> **Unsigned binaries:** Prebuilt GitHub Release binaries are not currently signed with a commercial Authenticode or Apple Developer ID certificate. Windows SmartScreen and macOS Gatekeeper may warn on first launch; verify `SHA256SUMS.txt` or build directly from source if you prefer full local provenance.
