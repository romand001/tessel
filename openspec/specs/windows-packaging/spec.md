# windows-packaging Specification

## Purpose

Defines the automated Windows 10/11 packaging pipeline (`scripts/package.ps1`) and Inno Setup installer (`Tessel-Setup.exe`) + portable archive (`Tessel-Portable.zip`) deliverables, including `Tessel.ico` branding and non-blocking `PawnIO` kernel driver detection.

## Requirements

### Requirement: Windows Packaging Pipeline (`scripts/package.ps1`)
The repository MUST provide `scripts/package.ps1` to publish `Tessel` for Windows 10/11 (`win-x64`) and produce both an Inno Setup installer (`Tessel-Setup.exe`) and a portable archive (`Tessel-Portable.zip`), defaulting to self-contained deployment while supporting `-FrameworkDependent`.

#### Scenario: Default self-contained packaging run
- **WHEN** `powershell -ExecutionPolicy Bypass -File scripts/package.ps1` is executed without `-FrameworkDependent`
- **THEN** the script publishes `src/Tessel.App/Tessel.App.csproj` with `--self-contained true` for `win-x64` and outputs non-empty `Tessel-Setup.exe` and `Tessel-Portable.zip` into the target output directory (`dist` by default)

#### Scenario: Framework-dependent packaging run
- **WHEN** `scripts/package.ps1` is invoked with `-FrameworkDependent`
- **THEN** the script publishes `Tessel.exe` with `--self-contained false` for `win-x64` and produces matching `Tessel-Setup.exe` and `Tessel-Portable.zip` artifacts in the configured output directory

#### Scenario: Missing Inno Setup compiler falls back to winget
- **WHEN** `ISCC.exe` is not present in `PATH` or standard Inno Setup 6 install directories and `-SkipInnoInstall` is not specified
- **THEN** `scripts/package.ps1` installs `JRSoftware.InnoSetup` via `winget` (using `--scope user` when running non-elevated) before compiling `Tessel-Setup.exe`

### Requirement: Inno Setup Installer Branding, Shortcuts, and Local Install/Uninstall
`Tessel-Setup.exe` (compiled from `packaging/Tessel.iss`) MUST apply `Tessel.ico` across the installer executable, installed `Tessel.exe`, Start Menu/Desktop shortcuts, and Windows Installed Apps (`DisplayIcon` / `DisplayName = "Tessel"`), support default Administrator installation with CLI `/CURRENTUSER` override support, and uninstall cleanly via `unins000.exe`.

#### Scenario: Installer applies Tessel branding and supports clean local install and uninstall
- **WHEN** `Tessel-Setup.exe` is installed (including non-elevated `/VERYSILENT /CURRENTUSER` verification runs, optional unchecked Desktop icon task `desktopicon`, or `-FrameworkDependent` builds checking for `.NET 10 Desktop Runtime` non-blockingly) and subsequently uninstalled with `unins000.exe`
- **THEN** installation creates `Tessel.exe` with embedded `Tessel.ico` and `requireAdministrator` manifest, Start Menu shortcut `Tessel.lnk` (plus Desktop shortcut if selected), and Installed Apps registration (`DisplayName = "Tessel"`, `DisplayIcon` pointing to `Tessel.exe`), and uninstallation removes the installed files, shortcuts, and registry entry completely

### Requirement: Non-Blocking PawnIO Driver Detection and Prompt During Setup
During installation, `Tessel-Setup.exe` MUST check whether the signed `PawnIO` kernel driver is already installed and, if missing, offer or prompt to install `PawnIO` (or install silently when `/INSTALLPAWNIO` is passed) without blocking or aborting Tessel installation if skipped, cancelled, or offline.

#### Scenario: PawnIO is already installed on the target PC
- **WHEN** `Tessel-Setup.exe` runs on a PC where `PawnIO` service, uninstall entry, or driver files already exist
- **THEN** the installer logs `"PawnIO check: installed"` and completes installation without displaying a redundant `PawnIO` prompt

#### Scenario: PawnIO is missing during interactive installation
- **WHEN** `Tessel-Setup.exe` runs interactively on a PC where `PawnIO` is absent
- **THEN** the installer logs `"PawnIO check: missing"`, prompts to install `PawnIO` (attempting `winget` `namazso.PawnIO` with fallback to the official `PawnIO_setup.exe` release), and completes Tessel installation gracefully even if the user declines or driver setup fails offline
