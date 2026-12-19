# public-distribution Specification

## Purpose

Defines Tessel's public GitHub repository presentation, open-source MIT licensing, community contribution/security documentation, rendered dashboard screenshots, issue/PR templates, and automated dual-platform GitHub Release pipeline.

## Requirements

### Requirement: Public GitHub Repository Documentation and Licensing
The repository MUST provide public-ready GitHub documentation and open-source licensing at the root and under `.github/` and `docs/screenshots/`, including an MIT `LICENSE`, a visual `README.md` with rendered dashboard screenshots, `CONTRIBUTING.md`, `SECURITY.md`, `CHANGELOG.md`, structured issue/PR templates (including a Hardware Compatibility Report template), and an up-to-date dual-platform `AGENTS.md`.

#### Scenario: New visitor evaluates Tessel on GitHub
- **WHEN** a user opens the repository root on GitHub
- **THEN** `README.md` displays the Tessel brand emblem, CI/license/platform badges, rendered UI screenshots from `docs/screenshots/`, Windows and macOS download/install instructions (including PawnIO, SmartScreen/Gatekeeper, and SHA256 verification), keyboard shortcuts, transparent hardware compatibility and known limitations, build instructions, and MIT `LICENSE` reference

#### Scenario: Contributor or user files an issue or pull request
- **WHEN** an external contributor opens an issue or pull request or reads `CONTRIBUTING.md` / `SECURITY.md`
- **THEN** `.github/ISSUE_TEMPLATE/` provides structured bug, feature, and hardware-compatibility forms, `.github/PULL_REQUEST_TEMPLATE.md` and `CONTRIBUTING.md` document local verification (`scripts/verify.ps1`, `scripts/verify-macos.sh`), `shared/` parity, and `docs/SPEC_PROCESS.md`, and `SECURITY.md` documents responsible disclosure, Windows `requireAdministrator` + signed PawnIO usage, unprivileged macOS telemetry, and zero telemetry collection

### Requirement: Automated Dual-Platform GitHub Release Pipeline (`.github/workflows/release.yml`)
The repository MUST provide `.github/workflows/release.yml` supporting `v*` version tag pushes and manual `workflow_dispatch` runs that execute full Windows and macOS verification, package platform deliverables, generate unified `SHA256SUMS.txt` checksums, and publish a GitHub Release on version tags without requiring committed code-signing secrets.

#### Scenario: Maintainer pushes a semantic version tag (`v*`)
- **WHEN** a tag matching `v*` (such as `v1.0.0`) is pushed to GitHub
- **THEN** `.github/workflows/release.yml` runs `scripts/verify.ps1` and `scripts/package.ps1` on `windows-latest` to produce `Tessel-v<version>-Windows-x64-Setup.exe` and `Tessel-v<version>-Windows-x64-Portable.zip`, runs `scripts/verify-macos.sh` and `scripts/package-macos.sh` on `macos-15` to produce `Tessel-v<version>-macOS-arm64.dmg` and `Tessel-v<version>-macOS-arm64.zip`, generates `SHA256SUMS.txt` covering all packaged binaries, and publishes all assets to the corresponding GitHub Release

#### Scenario: Maintainer triggers a manual dry-run release via `workflow_dispatch`
- **WHEN** `.github/workflows/release.yml` is invoked manually via `workflow_dispatch` with an optional version input
- **THEN** both Windows and macOS verification and packaging jobs execute and upload packaged binaries and `SHA256SUMS.txt` as workflow artifacts without publishing a public GitHub Release
