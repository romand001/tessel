# windows-packaging Specification

## Purpose

Defines the automated Windows 10/11 packaging pipeline (`scripts/package.ps1`) and Inno Setup installer (`Tessel-Setup.exe`) + portable archive (`Tessel-Portable.zip`) deliverables, including `Tessel.ico` branding and non-blocking `PawnIO` kernel driver detection.

## Requirements

### Requirement: Windows Packaging Pipeline (`scripts/package.ps1`)
`scripts/package.ps1` MUST publish `Tessel.exe` and `Tessel.SensorService.exe` (`win-x64`, `net10.0-windows`, Per-Assembly `PublishReadyToRun=true`, `DebuggerSupport=false`, zero WinRT/WinForms DLLs) into a framework-dependent `Tessel-Setup.exe` default and self-contained `Tessel-Portable.zip` default, supporting `-SelfContainedInstaller` and `-FrameworkDependent` overrides.

#### Scenario: Default self-contained packaging run
- **WHEN** `powershell -ExecutionPolicy Bypass -File scripts/package.ps1` is executed with default flags
- **THEN** the script publishes framework-dependent `Tessel.exe` + `Tessel.SensorService.exe` into `Tessel-Setup.exe` and self-contained `Tessel.exe` + `Tessel.SensorService.exe` into `Tessel-Portable.zip` (both with Per-Assembly `PublishReadyToRun=true`, `DebugType=none`, and zero `Microsoft.Windows.SDK.NET.dll`, `WinRT.Runtime.dll`, or `System.Windows.Forms*.dll` files), outputting both non-empty artifacts into the target output directory (`dist` by default)

#### Scenario: Framework-dependent packaging run
- **WHEN** `scripts/package.ps1` is invoked with `-FrameworkDependent`
- **THEN** the script publishes `Tessel.exe` and `Tessel.SensorService.exe` with `--self-contained false` for `win-x64` and produces matching framework-dependent `Tessel-Setup.exe` and `Tessel-Portable.zip` artifacts in the configured output directory

#### Scenario: Self-contained installer override run
- **WHEN** `scripts/package.ps1` is invoked with `-SelfContainedInstaller`
- **THEN** the script packages the self-contained `win-x64` runtime into both `Tessel-Setup.exe` and `Tessel-Portable.zip` with zero WinRT/WinForms assemblies

#### Scenario: Missing Inno Setup compiler falls back to winget
- **WHEN** `ISCC.exe` is not present in `PATH` or standard Inno Setup 6 install directories and `-SkipInnoInstall` is not specified
- **THEN** `scripts/package.ps1` installs `JRSoftware.InnoSetup` via `winget` (using `--scope user` when running non-elevated) before compiling `Tessel-Setup.exe`

### Requirement: Inno Setup Installer Branding, Shortcuts, and Local Install/Uninstall
`Tessel-Setup.exe` (`packaging/Tessel.iss`) MUST apply `Tessel.ico` across installer, unprivileged `Tessel.exe`, shortcuts, and Installed Apps, support `/CURRENTUSER`, manage `TesselSensorService` lifecycle on elevated installs/upgrades/uninstalls (cleaning legacy `TesselAutoStart`), offer `winget` `.NET 10 Desktop Runtime` install when missing, and uninstall cleanly via `unins000.exe`.

#### Scenario: Installer applies Tessel branding and supports clean local install and uninstall
- **WHEN** `Tessel-Setup.exe` is installed (including non-elevated `/VERYSILENT /CURRENTUSER` verification runs, optional unchecked Desktop icon task `desktopicon`, default checked `TesselSensorService` task on elevated installs, or framework-dependent builds detecting `.NET 10 Desktop Runtime (x64)` non-blockingly) and subsequently uninstalled with `unins000.exe`
- **THEN** installation creates unprivileged `Tessel.exe` (`asInvoker`, embedded `Tessel.ico`) and `Tessel.SensorService.exe`, installs and starts `TesselSensorService` on elevated installs (stopping cleanly before upgrade overwrite, cleaning any legacy `TesselAutoStart` scheduled task, and prompting to install `.NET 10 Desktop Runtime` via `winget` `Microsoft.DotNet.DesktopRuntime.10` with download fallback when missing), creates Start Menu shortcut `Tessel.lnk` (plus Desktop shortcut if selected) and Installed Apps registration (`DisplayName = "Tessel"`, `DisplayIcon` pointing to `Tessel.exe`), and uninstallation stops/removes `TesselSensorService` and removes the installed files, shortcuts, and registry entry completely

#### Scenario: In-place upgrade purges stale pre-0.7.0 self-contained runtime artifacts
- **WHEN** `Tessel-Setup.exe` upgrades an existing install directory containing stale self-contained `.NET` runtime artifacts (`hostfxr.dll`, `hostpolicy.dll`, `coreclr.dll`, `Tessel.r2r.dll`, `*.pdb`, `createdump.exe`, and satellite localization folders)
- **THEN** the installer closes running Tessel processes locking `{app}`, deletes all stale `.dll`, `.pdb`, `createdump.exe`, `Tessel*.deps.json`, `Tessel*.runtimeconfig.json`, and legacy localization subdirectories before copying the new payload while preserving Inno Setup's `unins000.*` files, so both `Tessel.exe` and `Tessel.SensorService.exe` resolve the shared `.NET 10 Desktop Runtime` without prompting to reinstall `.NET`

### Requirement: Non-Blocking PawnIO Driver Detection and Prompt During Setup
During installation, `Tessel-Setup.exe` MUST check whether the signed `PawnIO` kernel driver is already installed and, if missing, offer or prompt to install `PawnIO` (or install silently when `/INSTALLPAWNIO` is passed) without blocking or aborting Tessel installation if skipped, cancelled, or offline.

#### Scenario: PawnIO is already installed on the target PC
- **WHEN** `Tessel-Setup.exe` runs on a PC where `PawnIO` service, uninstall entry, or driver files already exist
- **THEN** the installer logs `"PawnIO check: installed"` and completes installation without displaying a redundant `PawnIO` prompt

#### Scenario: PawnIO is missing during interactive installation
- **WHEN** `Tessel-Setup.exe` runs interactively on a PC where `PawnIO` is absent
- **THEN** the installer logs `"PawnIO check: missing"`, prompts to install `PawnIO` (attempting `winget` `namazso.PawnIO` with fallback to the official `PawnIO_setup.exe` release), and completes Tessel installation gracefully even if the user declines or driver setup fails offline
