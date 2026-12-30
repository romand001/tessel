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

## Privilege & Telemetry Transparency

Tessel is a native desktop hardware monitor designed for transparency and minimal attack surface:

- **Zero network telemetry or phone-home:** Tessel does not collect analytics, crash dumps, or usage metrics, and never opens outbound network connections at runtime. (The optional Windows Inno Setup installer only contacts `winget` or `github.com/namazso/PawnIO.Setup` if you explicitly agree to install the PawnIO driver during setup.)
- **Windows elevation & signed PawnIO driver:**
  - `Tessel.exe` declares `requireAdministrator` in `src/Tessel.App/app.manifest` so `LibreHardwareMonitorLib` can query hardware temperatures, package/core wattage, and fan tachometers immediately on launch.
  - Tessel relies on the signed **[PawnIO](https://pawnio.eu/)** kernel driver and **never** ships or uses the legacy unsigned `WinRing0` driver.
  - Read-only in 0.x (beta): Tessel does not terminate processes, modify clocks/voltages, or write to hardware control registers.
- **macOS unprivileged execution:**
  - The native Swift/SwiftUI macOS app runs entirely as a standard user with **no root privileges, no kernel extensions (KEXT/DriverKit), and no privileged helper daemon**.
- **Linux unprivileged execution:**
  - The native .NET 10 / Avalonia Linux desktop app and Rust headless agent run completely unprivileged reading `/proc`, `/sys`, and optional runtime `dlopen` NVIDIA NVML (`libnvidia-ml.so.1`) with **no `sudo`, no `setuid` helpers, and no custom kernel modules**.
  - Remote agent pairing tokens are stored in FreeDesktop Secret Service (`secret-tool`, passed over stdin) with an owner-only (`0600`) AES-256-GCM encrypted fallback (`$XDG_DATA_HOME/tessel/credentials.enc`) — never plaintext in `settings.json`.
- **Local-only settings storage:**
  - Windows: `%LocalAppData%\Tessel\settings.json`
  - macOS: `~/Library/Application Support/Tessel/settings.json`
  - Linux: `$XDG_CONFIG_HOME/tessel/settings.json` (default `~/.config/tessel/settings.json`)

## Verifying Release Integrity

Every GitHub Release includes a `SHA256SUMS.txt` file generated during CI packaging. Before running a downloaded binary, verify its checksum:

**Windows (PowerShell):**
```powershell
Get-FileHash .\Tessel-v0.2.0-Windows-x64-Setup.exe -Algorithm SHA256
# Compare with the matching line in SHA256SUMS.txt
```

**macOS / Linux (Terminal):**
```bash
shasum -a 256 -c SHA256SUMS.txt --ignore-missing
# or on Linux:
sha256sum -c SHA256SUMS.txt --ignore-missing
```

> **Unsigned binaries:** Prebuilt GitHub Release binaries are not currently signed with a commercial Authenticode or Apple Developer ID certificate. Windows SmartScreen and macOS Gatekeeper may warn on first launch; verify `SHA256SUMS.txt` or build directly from source if you prefer full local provenance.
