# remote-protocol Delta Specification

## MODIFIED Requirements

### Requirement: OS-Backed Credential Storage Without Plaintext Secrets
Tessel hosts MUST store remote agent pairing tokens exclusively in OS-protected or encrypted credential storage (Windows DPAPI, macOS Keychain, or Linux FreeDesktop Secret Service with `0600` AES-256-GCM XDG fallback) and MUST NEVER write plaintext tokens to `settings.json`.

#### Scenario: Paired remote device persists token securely outside settings.json
- **WHEN** a user completes inline TOFU pairing on Windows, macOS, or Linux
- **THEN** `settings.json` stores only non-secret device metadata (`DeviceId`, `DisplayName`, `Host`, `Port`, `CertificateFingerprintSha256`, `OsKind`) while the pairing token is stored in Windows DPAPI (`%LocalAppData%\Tessel\credentials.bin.json`), macOS Keychain (`com.tessel.remote-agent.tokens`), or Linux FreeDesktop Secret Service (`secret-tool`) with `0600` AES-256-GCM `$XDG_DATA_HOME/tessel/credentials.enc` fallback
