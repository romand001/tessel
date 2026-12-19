# Tasks

## 1. Spec Submission & Independent Review Gate

- [x] 1.1 Validate `tessel-rebrand-and-installer` via `$env:OPENSPEC_TELEMETRY="0"; npx.cmd -y @fission-ai/openspec validate --change tessel-rebrand-and-installer --strict` and `npx.cmd -y @fission-ai/openspec validate --all --strict`, and initialize `docs/spec-reviews/tessel-rebrand-and-installer.md` (`Spec Review Status: PENDING`, `Verification Status: PENDING`).
- [x] 1.2 Obtain Independent Spec Review sign-off (`Spec Review Status: APPROVED` in `docs/spec-reviews/tessel-rebrand-and-installer.md`) before starting implementation milestones.

## 2. R1 — Complete Rename to Tessel & One-Time Settings Migration

- [x] 2.1 Rename `TaskMan.sln` -> `Tessel.sln`, `src/TaskMan.Core` -> `src/Tessel.Core`, `src/TaskMan.App` -> `src/Tessel.App` (`AssemblyName=Tessel`, `RootNamespace=Tessel.App`, `/Tessel;component/...` pack URIs, `app.manifest`), `tests/TaskMan.Core.Tests` -> `tests/Tessel.Core.Tests`, `tests/TaskMan.App.Tests` -> `tests/Tessel.App.Tests`, and update `scripts/verify.ps1`, `AGENTS.md`, `docs/SPEC_PROCESS.md` (§2.5 `openspec-sync-specs` active-change path), and `openspec/config.yaml`, leaving `c:\code\taskman` and `openspec/changes/archive/` untouched.
- [x] 2.2 Update `SettingsStore` to primary `%LocalAppData%\Tessel\settings.json` with one-time non-destructive fallback from `%LocalAppData%\TaskMan\settings.json` and isolated test constructors; add unit/STA tests covering primary precedence, one-time migration, non-destruction of legacy files, and corrupt legacy handling.

## 3. R2 — Obsidian-Aesthetic Tessel Logo, `Tessel.ico`, and Titlebar Chrome

- [x] 3.1 Author `src/Tessel.App/Assets/Tessel.svg` and deterministic `scripts/generate-icon.ps1` producing 6-frame `src/Tessel.App/Assets/Tessel.ico` (`16`, `24`, `32`, `48`, `64` BGRA DIB + `256` PNG); add `Controls/TesselLogoMark.xaml` and update `MainWindow.xaml` (`Title="Tessel"`, `Icon="/Tessel;component/Assets/Tessel.ico"`, `TesselLogoMark` + `TESSEL` wordmark in 32px titlebar collapsing in `MiniStrip`).
- [x] 3.2 Add STA WPF & asset tests in `tests/Tessel.App.Tests` verifying `MainWindow` title/wordmark/`TesselLogoMark` visibility + `MiniStrip` collapse, `MainWindow.Icon != null`, and all 6 frames inside `Tessel.ico`; confirm `powershell -ExecutionPolicy Bypass -File scripts/verify.ps1` exits `0` (`-warnaserror`).

## 4. R3 — Windows Packaging Script & Inno Setup Installer

- [x] 4.1 Create `scripts/package.ps1` supporting default self-contained `win-x64` and `-FrameworkDependent`, building `<OutputDir>\Tessel-Portable.zip` and `<OutputDir>\Tessel-Setup.exe` with `winget` `JRSoftware.InnoSetup` fallback (`--scope user` when non-elevated) and `-SkipInnoInstall`, plus `.gitignore` entries for `dist/`, `dist-fd/`, `artifacts/`, and `packaging/Output/`.
- [x] 4.2 Create `packaging/Tessel.iss` (`PrivilegesRequired=admin`, `PrivilegesRequiredOverridesAllowed=commandline`, `Tessel.ico` branding on installer/shortcuts/Installed Apps, `[Run]` `shellexec`, framework-dependent runtime check, and non-blocking `PawnIO` detection & `winget`/release install prompt); verify both default (`dist/`) and `-FrameworkDependent` (`dist-fd/`) packaging runs succeed and `scripts/verify.ps1` exits `0`.

## 5. Independent Verification Gate, Local Install/Uninstall & Living Specs Sync

- [x] 5.1 Complete Independent QA Verification against the rubric in `docs/spec-reviews/tessel-rebrand-and-installer.md`: execute `scripts/verify.ps1`, validate both packaging modes, execute a clean local `/CURRENTUSER` install & `unins000.exe` uninstall pass of `Tessel-Setup.exe` + `Tessel-Portable.zip` inspection (recording UAC/UIPI non-elevated constraints honestly per `docs/SPEC_PROCESS.md`), confirm `c:\code\taskman` and `openspec/changes/archive/` are untouched, and record `Verification Status: PASSED`.
- [x] 5.2 Sync delta specs into `openspec/specs/` via `openspec-sync-specs` (creating `openspec/specs/windows-packaging/spec.md` and updating `responsive-dashboard`, `spec-governance`, `testing-architecture`, verifying zero stale `TaskMan` project/exe references across all living specs while preserving `openspec/changes/archive/` untouched), reconcile final checkboxes, and run `powershell -ExecutionPolicy Bypass -File scripts/verify.ps1` confirming exit `0`.
