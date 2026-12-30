# public-distribution Specification

## Purpose

Defines Tessel's public GitHub repository presentation, open-source MIT licensing, community contribution/security documentation, rendered dashboard screenshots, issue/PR templates, and automated dual-platform GitHub Release pipeline.

## Requirements

### Requirement: Public GitHub Repository Documentation and Licensing
The repository MUST provide public-ready GitHub documentation and open-source licensing at the root and under `.github/` and `docs/screenshots/`, including an MIT `LICENSE`, a visual `README.md` with rendered dashboard screenshots, `CONTRIBUTING.md`, `SECURITY.md`, `CHANGELOG.md`, structured issue/PR templates (including a Hardware Compatibility Report template), and an up-to-date triple-platform `AGENTS.md`.

#### Scenario: New visitor evaluates Tessel on GitHub
- **WHEN** a user opens the repository root on GitHub
- **THEN** `README.md` displays the Tessel brand emblem, CI/license/platform badges for Windows, macOS, and Linux desktop apps + headless agents, rendered UI screenshots from `docs/screenshots/`, download/install instructions for Windows (PawnIO, SmartScreen), macOS (Gatekeeper), and Linux (`.AppImage`, `.deb`, `.tar.gz`, unprivileged `/proc`/`/sys`/NVML), keyboard shortcuts, transparent hardware compatibility and known limitations, build instructions, and MIT `LICENSE` reference

#### Scenario: Contributor or user files an issue or pull request
- **WHEN** an external contributor opens an issue or pull request or reads `CONTRIBUTING.md` / `SECURITY.md`
- **THEN** `.github/ISSUE_TEMPLATE/` provides structured bug, feature, and hardware-compatibility forms covering Windows, macOS, and Linux (desktop host and `tessel-agent`), `.github/PULL_REQUEST_TEMPLATE.md` and `CONTRIBUTING.md` document local verification (`scripts/verify.ps1`, `scripts/verify-macos.sh`, `scripts/verify-linux.sh`, `scripts/verify-linux-agent.sh`), `shared/` parity, and `docs/SPEC_PROCESS.md`, and `SECURITY.md` documents responsible disclosure, Windows `requireAdministrator` + signed PawnIO usage, unprivileged macOS and Linux desktop telemetry, and zero telemetry collection

### Requirement: Automated Triple-Platform GitHub Release Pipeline (`.github/workflows/release.yml`)
The repository MUST provide `.github/workflows/release.yml` supporting `v*` version tag pushes and manual `workflow_dispatch` runs that execute full Windows, macOS, and Linux desktop + agent verification, package desktop apps and standalone headless `tessel-agent` binaries for all three platforms, generate unified `SHA256SUMS.txt` checksums, and publish a GitHub Release on version tags without requiring committed code-signing secrets.

#### Scenario: Maintainer pushes a semantic version tag (`v*`)
- **WHEN** a tag matching `v*` (such as `v1.0.0` or prerelease `v1.1.0-beta.1`) is pushed to GitHub
- **THEN** `.github/workflows/release.yml` validates SemVer format (marking `-` versions as prereleases), verifies and packages Windows (`Tessel-v<ver>-Windows-x64-Setup.exe`, `Tessel-v<ver>-Windows-x64-Portable.zip`, `tessel-agent-v<ver>-Windows-x64.zip`), macOS (`Tessel-v<ver>-macOS-arm64.dmg`, `Tessel-v<ver>-macOS-arm64.zip`, `tessel-agent-v<ver>-macOS-arm64.tar.gz`), Linux desktop (`Tessel-v<ver>-Linux-x86_64.tar.gz`, `Tessel-v<ver>-Linux-x86_64.deb`, `Tessel-v<ver>-Linux-x86_64.AppImage`, `Tessel-v<ver>-Linux-aarch64.tar.gz`, `Tessel-v<ver>-Linux-aarch64.deb`, `Tessel-v<ver>-Linux-aarch64.AppImage`), and Linux headless agent (`tessel-agent-v<ver>-Linux-x86_64.tar.gz`, `tessel-agent-v<ver>-Linux-aarch64.tar.gz`), generates `SHA256SUMS.txt` covering all 14 assets, and publishes them to the GitHub Release

#### Scenario: Maintainer triggers a manual dry-run release via `workflow_dispatch`
- **WHEN** `.github/workflows/release.yml` is invoked manually via `workflow_dispatch` with an optional version input
- **THEN** Windows, macOS, and Linux desktop + agent verification and packaging jobs execute and upload packaged binaries and `SHA256SUMS.txt` as workflow artifacts without publishing a public GitHub Release
