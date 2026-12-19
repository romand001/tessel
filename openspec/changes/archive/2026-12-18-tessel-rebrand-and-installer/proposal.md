# Proposal

## Why

TaskMan has matured through its core hardware telemetry, Adaptive Bento Grid layout, and APU sensor polish milestones and now needs a distinct product identity (**Tessel**) along with a standard Windows 10/11 distribution experience. Currently, the codebase, solution/project names, window chrome, icon, and `%LocalAppData%\TaskMan\settings.json` path still use the internal `TaskMan` working name, lack a cohesive Obsidian-themed brand mark and multi-size Windows icon, and have no automated packaging script or installer capable of bundling `Tessel.exe`, registering Start Menu/Installed Apps metadata, and checking for the required `PawnIO` kernel driver.

## What Changes

- **R1 — Complete Rename to Tessel & One-Time Settings Migration:** Rename `TaskMan.sln` to `Tessel.sln`, all four projects and namespaces (`Tessel.Core`, `Tessel.App`, `Tessel.Core.Tests`, `Tessel.App.Tests`), the compiled executable (`Tessel.exe`), window title (`Tessel`), 32px titlebar wordmark (`TESSEL`), pack URIs (`/Tessel;component/...`), `app.manifest`, `AGENTS.md`, `docs/SPEC_PROCESS.md`, `openspec/config.yaml`, `scripts/verify.ps1`, and living `openspec/specs/`. Move settings persistence to `%LocalAppData%\Tessel\settings.json` with a one-time, non-destructive fallback read from `%LocalAppData%\TaskMan\settings.json` when the Tessel settings file does not yet exist.
- **R2 — Obsidian-Aesthetic Tessel Logo (`TesselLogoMark` & `Tessel.ico`):** Design a crisp geometric tessellated Bento/silicon-die emblem in the Obsidian palette (`#0E1014`, `#161920`, `#262B36`, `#38BDF8`, `#818CF8`), delivered as a vector SVG (`src/Tessel.App/Assets/Tessel.svg`), a deterministic generator script (`scripts/generate-icon.ps1`), a 6-frame multi-size Windows icon (`src/Tessel.App/Assets/Tessel.ico`: `16×16`, `24×24`, `32×32`, `48×48`, `64×64`, `256×256`) embedded in `Tessel.exe`, shortcuts, Installed Apps, and the installer, and a matching `TesselLogoMark` WPF vector control in the 32px titlebar.
- **R3 — Windows Packaging & Inno Setup Installer:** Add `scripts/package.ps1` and `packaging/Tessel.iss` to produce both `Tessel-Setup.exe` (via Inno Setup 6, automatically installing `JRSoftware.InnoSetup` via `winget` when absent unless `-SkipInnoInstall` is set) and `Tessel-Portable.zip`. Support self-contained `win-x64` by default and framework-dependent via `-FrameworkDependent`. During installation, detect `PawnIO` and non-blockingly offer/prompt to install it when missing.
- **R4 — OpenSpec & Spec Governance Compliance:** Execute the full `docs/SPEC_PROCESS.md` lifecycle using `openspec/changes/tessel-rebrand-and-installer/`, `docs/spec-reviews/tessel-rebrand-and-installer.md`, `scripts/verify.ps1`, and `openspec-sync-specs` to update living `openspec/specs/` while keeping historical archives intact.

## Out of Scope

- Renaming or moving the outer repository directory path `c:\code\taskman`.
- Modifying historical archived changes in `openspec/changes/archive/` or historical spec review records in `docs/spec-reviews/`.
- Purchasing or configuring an Authenticode code-signing certificate for `Tessel.exe` or `Tessel-Setup.exe`.
- Bundling a binary `PawnIO` kernel driver installer inside the repository or compiled `Tessel-Setup.exe` (installation checks for `PawnIO` and installs/prompts via `winget` or the official release download when missing).
- Changing telemetry sampling semantics, Bento grid packing breakpoints, or keyboard process modal rules beyond the Tessel rebrand and icon/settings updates.

## Capabilities

### New Capabilities

- `windows-packaging`: Automated Windows 10/11 packaging pipeline (`scripts/package.ps1`) producing self-contained (default) or `-FrameworkDependent` `Tessel-Setup.exe` (Inno Setup 6 with `winget` fallback and non-blocking `PawnIO` detection/prompt) and `Tessel-Portable.zip`, with `Tessel.ico` applied across executable, shortcuts, Installed Apps, and installer.

### Modified Capabilities

- `responsive-dashboard`: Update window title to `Tessel`, 32px titlebar brand group to `TesselLogoMark` + `TESSEL` wordmark, embedded `Tessel.ico` window/app icon, and settings persistence to `%LocalAppData%\Tessel\settings.json` with one-time non-destructive fallback from `%LocalAppData%\TaskMan\settings.json`.
- `spec-governance`: Update governed solution/project/executable names (`Tessel.sln`, `Tessel.exe`, `src/Tessel.*`, `tests/Tessel.*.Tests`) and document `openspec-sync-specs` completion when `openspec/changes/archive/` must remain untouched.
- `testing-architecture`: Update project/executable names (`src/Tessel.Core`, `tests/Tessel.Core.Tests`, `tests/Tessel.App.Tests`, `Tessel.exe`) and add automated test requirements for Tessel titlebar branding, `Tessel.ico` multi-size frames, and one-time `SettingsStore` legacy migration.

## Impact

- **Solution & Projects:** `Tessel.sln`, `src/Tessel.Core/`, `src/Tessel.App/`, `tests/Tessel.Core.Tests/`, `tests/Tessel.App.Tests/`, `app.manifest`, and all C#/XAML namespaces and `/Tessel;component/...` pack URIs.
- **Assets & Scripts:** `src/Tessel.App/Assets/Tessel.{svg,ico}`, `src/Tessel.App/Controls/TesselLogoMark.xaml*`, `scripts/generate-icon.ps1`, `scripts/package.ps1`, `scripts/verify.ps1`, `packaging/Tessel.iss`, `.gitignore`.
- **Docs & Specs:** `AGENTS.md`, `docs/SPEC_PROCESS.md`, `openspec/config.yaml`, `docs/spec-reviews/tessel-rebrand-and-installer.md`, and living specs in `openspec/specs/`.
