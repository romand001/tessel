# Design

## Context

TaskMan is a native C# / WPF `.NET 10` Windows 11 hardware & process monitor whose manifest sets `requireAdministrator` so `LibreHardwareMonitorLib` can query the signed `PawnIO` kernel driver. Rebranding the product to **Tessel** and shipping a real Windows installer + portable zip introduces several Windows-specific packaging, WPF resource, settings-migration, and non-elevated testability constraints:

1. **WPF Assembly Name vs. Root Namespace:** The output executable must be `Tessel.exe` (`<AssemblyName>Tessel</AssemblyName>`) while C# namespaces use `Tessel.App.*` (`<RootNamespace>Tessel.App</RootNamespace>`). WPF `pack://application:,,,/...` URIs resolve against assembly name, not root namespace.
2. **Legacy User Settings Preservation:** Existing users may already have `%LocalAppData%\TaskMan\settings.json`. Automated tests must never accidentally read or mutate the host user's real `TaskMan` or `Tessel` settings files.
3. **Multi-Size Windows Icon Reliability:** Explorer, Taskbar, Start Menu, Installed Apps, and Inno Setup `ISCC.exe` require standard 32-bit BGRA DIB frames for classic sizes (`16`–`64px`) alongside a `256px` PNG frame for high-DPI rendering.
4. **Privilege & Environment Constraints:** `Tessel.exe` requires Administrator elevation for `PawnIO`, yet CI/dev verification shells may run non-elevated (`Elevated=False`) where `ISCC.exe` is not preinstalled and UAC/UIPI prevents driving elevated GUIs.

## Goals / Non-Goals

**Goals:**
- Complete a clean, warning-free (`-warnaserror`) rename across solution, projects, namespaces, executable, UI chrome, docs, scripts, and living OpenSpec specs while keeping `c:\code\taskman` and `openspec/changes/archive/` untouched.
- Migrate user preferences seamlessly once from `%LocalAppData%\TaskMan\settings.json` to `%LocalAppData%\Tessel\settings.json` without mutating or deleting legacy files, while isolating test instances.
- Ship a cohesive Obsidian Bento/die-tile emblem in both `TesselLogoMark` (XAML) and 6-frame `Tessel.ico` generated deterministically without external graphics toolchains.
- Provide a repeatable `scripts/package.ps1` + `packaging/Tessel.iss` pipeline supporting both default self-contained `win-x64` and `-FrameworkDependent` outputs, automatic `winget` `JRSoftware.InnoSetup` installation, and non-blocking `PawnIO` detection/prompting.

**Non-Goals:**
- Purchasing/applying Authenticode signatures or embedding binary `PawnIO` driver payloads inside the repository or installer.
- Altering hardware sensor extraction, grid packing geometry, thermal thresholds, or process modal interactions.
- Archiving this change into `openspec/changes/archive/` (living specs are synchronized via `openspec-sync-specs` so historical archives remain untouched).

## Decisions

### 1. `<AssemblyName>Tessel</AssemblyName>` with `/Tessel;component/...` Pack URIs
- **Decision:** Configure `src/Tessel.App/Tessel.App.csproj` with `<AssemblyName>Tessel</AssemblyName>` and `<RootNamespace>Tessel.App</RootNamespace>`, and update every absolute WPF pack URI (`MainWindow.xaml.cs`, `MainWindow.xaml`, `StaTestHelper.cs`, `WpfThemeAndLayoutTests.cs`) to `pack://application:,,,/Tessel;component/...`.
- **Rationale:** Produces `Tessel.exe` directly without MSBuild rename hacks while keeping clean `Tessel.App.*` C# namespaces separated from `Tessel.Core.*`.
- **Alternative considered:** Setting `<AssemblyName>Tessel.App</AssemblyName>` and renaming in packaging — rejected because `Tessel.exe` is required directly by `dotnet build`, `verify.ps1`, and `Tessel.App.csproj` metadata.

### 2. One-Time Non-Destructive `SettingsStore` Fallback & Constructor Isolation
- **Decision:** Update `SettingsStore` with three constructors:
  - `SettingsStore()` -> primary `%LocalAppData%\Tessel\settings.json`, legacy fallback `%LocalAppData%\TaskMan\settings.json`.
  - `SettingsStore(string settingsFilePath)` -> `_legacyFallbackFilePath = null` (strictly isolated for existing custom-path tests).
  - `SettingsStore(string settingsFilePath, string? legacyFallbackFilePath)` -> deterministic testing of one-time migration in temp directories.
- **Load Invariant:**
  1. If primary `_filePath` exists, read and `NormalizeAndClamp` it directly (never consult legacy).
  2. Else if `_legacyFallbackFilePath` exists, attempt read + deserialize + `NormalizeAndClamp`. If invalid/corrupt JSON or I/O failure, return `new AppSettings()` defaults without throwing or writing primary. If valid, perform a best-effort atomic write-through (`temp + File.Move(..., overwrite: true)`) to `_filePath` and return normalized settings without modifying or deleting `_legacyFallbackFilePath`.
  3. Subsequent `Load()` calls hit step (1), guaranteeing strictly one-time migration while letting Tessel settings diverge independently.

### 3. Shared Geometric `TesselLogoMark` & 6-Frame DIB/PNG `Tessel.ico`
- **Decision:** Define a single `32×32` coordinate grid for an asymmetric Bento/silicon-die emblem using exact Obsidian colors (`#0E1014` substrate, `#262B36` border, `#161920` left tall tile with `#38BDF8` border & `#1E3A4C` inner silicon accent, `#38BDF8` top-right tile, `#818CF8` bottom-right tile).
  - Render in WPF via `src/Tessel.App/Controls/TesselLogoMark.xaml` (`Viewbox` over `32×32` `Canvas` with `SnapsToDevicePixels="True"`) inside `MainWindow.xaml`'s 32px titlebar (`16×16` left of `TESSEL`, collapsing in `MiniStrip`).
  - Commit source vector `src/Tessel.App/Assets/Tessel.svg` and deterministic generator `scripts/generate-icon.ps1` (using built-in .NET/WPF/GDI+ rendering) outputting `src/Tessel.App/Assets/Tessel.ico` with 6 frames: `16×16`, `24×24`, `32×32`, `48×48`, `64×64` as 32-bit BGRA DIBs (`BITMAPINFOHEADER` + pixels + 1-bpp AND mask) and `256×256` as PNG.
- **Rationale:** Ensures pixel-crisp alignment on 16px titlebars/taskbars and universal compatibility with Win32 `LoadIcon`, Explorer, Installed Apps, and Inno Setup `ISCC.exe`.

### 4. Inno Setup Privilege Model, `winget` Discovery & Non-Blocking `PawnIO` Check
- **Decision:**
  - `scripts/package.ps1` publishes `win-x64` self-contained by default (or framework-dependent with `-FrameworkDependent`), builds `<OutputDir>\Tessel-Portable.zip`, probes `ISCC.exe` across `PATH`, `ProgramFiles(x86)`, `ProgramFiles`, and `%LocalAppData%\Programs\Inno Setup 6\`, installs `JRSoftware.InnoSetup` via `winget` (`--scope user` when non-elevated) if missing (unless `-SkipInnoInstall`), resolves absolute `/DPublishDir` and `/DOutputDir` paths, and compiles `<OutputDir>\Tessel-Setup.exe`.
  - `packaging/Tessel.iss` sets `PrivilegesRequired=admin` and `PrivilegesRequiredOverridesAllowed=commandline`, `SetupIconFile=..\src\Tessel.App\Assets\Tessel.ico`, `UninstallDisplayIcon={app}\Tessel.exe`, `WizardStyle=modern`, and `[Run]` with `shellexec` (required for `requireAdministrator` `Tessel.exe`).
  - `[Code]` Pascal Script implements `IsPawnIOInstalled()` checking `HKLM\SYSTEM\CurrentControlSet\Services\PawnIO`, `HKLM64`/`HKLM32` Uninstall keys (`PawnIO` or `DisplayName` matching `PawnIO`), and `PawnIOLib.dll` / `PawnIOUtil.exe` / `PawnIO.sys`. Logs `"PawnIO check: installed"` or `"PawnIO check: missing"`. When missing in interactive mode (or `/INSTALLPAWNIO` in silent mode), prompts/offers installation via `winget install --id namazso.PawnIO`, falling back to downloading `PawnIO_setup.exe` from GitHub releases (`https://github.com/namazso/PawnIO.Setup/releases/latest/download/PawnIO_setup.exe`). Failures or user cancellation remain non-fatal so Tessel still installs cleanly and degrades unavailable sensors to `"—"`.
- **Rationale:** Gives end users full admin install + PawnIO onboarding while letting non-elevated CI/QA runs verify full install/uninstall via `/CURRENTUSER /VERYSILENT`.

### 5. Living Spec Sync Without Touching `openspec/changes/archive/`
- **Decision:** Complete Stage 5 using `openspec-sync-specs` to merge delta specs into `openspec/specs/` while keeping `openspec/changes/tessel-rebrand-and-installer/` active (`Spec Review Status: APPROVED`, `Verification Status: PASSED`, `Archive Status: NOT_ARCHIVED_PER_SCOPE`), and document this explicitly in `docs/SPEC_PROCESS.md` §2.5 and `spec-governance`.
- **Rationale:** Satisfies R1/R4's hard constraint to leave `openspec/changes/archive/` completely untouched while keeping `openspec/specs/` up to date and `scripts/verify.ps1` green.

## Risks / Trade-offs

- **[Risk] `ISCC.exe` not preinstalled on build hosts** -> Mitigation: `scripts/package.ps1` auto-installs `JRSoftware.InnoSetup` via `winget` (`--scope user` when non-elevated) and supports `-SkipInnoInstall` for offline fail-fast CI.
- **[Risk] Non-elevated test runner or offline install during `PawnIO` setup** -> Mitigation: `PrivilegesRequiredOverridesAllowed=commandline` supports `/CURRENTUSER` verification without UAC, and `PawnIO` installation failure or cancellation logs cleanly and never aborts Tessel setup.
- **[Risk] Relative path resolution in Inno Setup (`packaging\Tessel.iss` vs caller CWD)** -> Mitigation: `scripts/package.ps1` converts `$publishDir` and `$OutputDir` with `[System.IO.Path]::GetFullPath(...)` before passing `/DPublishDir` and `/DOutputDir` to `ISCC.exe`.

## Test Strategy & Design Decisions

### Tier 1 — Headless Core Unit Tests (`tests/Tessel.Core.Tests`)
- **Why:** Confirms all pure domain logic (layout packing, Silicon Die heatmap math, process filtering/sorting, telemetry models, bounds clamping, APU classifiers) survives the `TaskMan.Core` -> `Tessel.Core` rename with zero regressions or WPF/Win32 dependencies.
- **Coverage:** Full existing `TaskMan.Core.Tests` suite migrated to `Tessel.Core.Tests` passing `dotnet test` headlessly without elevation.

### Tier 2 — Non-Elevated STA WPF, Branding, Icon & Settings Fallback Tests (`tests/Tessel.App.Tests`)
- **Why:** Validates WPF resource pack URIs (`/Tessel;component/...`), UI branding, embedded multi-size `Tessel.ico` asset integrity, and isolated `SettingsStore` migration without elevation or mutating real user `%LocalAppData%` files.
- **Seams:** Uses `ITelemetryProvider`, `IProcessTelemetryProvider`, `ISettingsStore`, and temp-directory `SettingsStore(primaryPath, legacyPath)` / `SettingsStore(primaryPath)` constructors.
- **Coverage:**
  - `MainWindow` renders `Title == "Tessel"`, visible `TESSEL` wordmark and `TesselLogoMark` (`16×16`) at normal widths, collapses both in `MiniStrip` (`width < 380px`), and resolves `MainWindow.Icon != null`.
  - `Tessel.ico` binary resource/header parser asserts presence of all 6 expected icon frames (`16`, `24`, `32`, `48`, `64`, `256`).
  - `SettingsStore` tests verify: (a) 1-arg constructor never reads legacy path; (b) primary missing + valid legacy reads, normalizes, writes primary once, and leaves legacy untouched; (c) primary exists ignores legacy; (d) corrupt/empty legacy returns defaults without writing primary or throwing.

### Tier 3 — Packaging, Local Install/Uninstall & UAC/UIPI Elevation Protocol
- **Why:** Verifies `scripts/package.ps1` end-to-end across both default self-contained and `-FrameworkDependent` modes, and validates real Windows Installer behavior via `Tessel-Setup.exe` + `unins000.exe` and `Tessel-Portable.zip`.
- **Execution Protocol:**
  - Run `scripts/package.ps1` (self-contained) and `scripts/package.ps1 -FrameworkDependent -OutputDir dist-fd`, confirming both `Tessel-Setup.exe` and `Tessel-Portable.zip` are non-empty.
  - Execute clean `/VERYSILENT /CURRENTUSER /SUPPRESSMSGBOXES /NORESTART /DIR="..." /LOG="..."` install and `unins000.exe` uninstall pass when shell `Elevated=False`, verifying `Tessel.exe`, `RT_MANIFEST` (`requireAdministrator`, `PerMonitorV2`), `RT_GROUP_ICON`, Start Menu shortcut, Uninstall registry (`DisplayName=Tessel`, `DisplayIcon`), `"PawnIO check: ..."` log entry, and full removal on uninstall.
  - **Elevation Honesty:** Launching `Tessel.exe` directly or testing interactive UAC prompts from an `Elevated=False` shell triggers `Win32Exception 740` / UIPI; per `docs/SPEC_PROCESS.md` §2.4, non-elevated constraints are recorded honestly in `docs/spec-reviews/tessel-rebrand-and-installer.md` without fabricating elevated GUI checks.
