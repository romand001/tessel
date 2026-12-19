# Spec Review & Verification Record: `tessel-rebrand-and-installer`

- **Change ID:** `tessel-rebrand-and-installer`
- **Spec Author:** Product / Architecture Lead (M1)
- **Spec Reviewer:** Independent Spec Reviewer (M2)
- **Spec Review Status:** APPROVED
- **Implementers:** Implementation & Packaging Engineers (M3 / M4)
- **Independent Verifier:** Independent QA / Verification Engineer (M5)
- **Verification Status:** PASSED
- **Archive Status:** ARCHIVED

---

## 1. Independent Spec Review Gate (Stage 2)

> Audit `openspec/changes/tessel-rebrand-and-installer/{proposal.md, design.md, specs/, tasks.md}` and confirm strict OpenSpec validation passes before recording `Spec Review Status: APPROVED`.

### Spec Review Notes
- **2026-12-19 (M2 Independent Spec Review — `APPROVED`):**
  - **OpenSpec Strict Validation:** `$env:OPENSPEC_TELEMETRY="0"; npx.cmd -y @fission-ai/openspec validate tessel-rebrand-and-installer --type change --strict` exited `0` (`Change 'tessel-rebrand-and-installer' is valid`), and `npx.cmd -y @fission-ai/openspec validate --all --strict` exited `0` (`6 passed, 0 failed`).
  - **Alignment with `ORIGINAL_REQUEST.md` (R1–R4 & Acceptance Criteria):** Confirmed complete coverage of the `Tessel` rename (`Tessel.sln`, `Tessel.Core`, `Tessel.App`, `Tessel.exe`, `Tessel.Core.Tests`, `Tessel.App.Tests`, UI title/wordmark, `/Tessel;component/...` pack URIs, `%LocalAppData%\Tessel\settings.json` with one-time non-destructive fallback from `%LocalAppData%\TaskMan\settings.json`, `AGENTS.md`, `docs/SPEC_PROCESS.md`, `openspec/config.yaml`, `scripts/verify.ps1`, living `openspec/specs/`), untouched `c:\code\taskman` and `openspec/changes/archive/`, Obsidian-palette `TesselLogoMark` and 6-frame `Tessel.ico` (`16/24/32/48/64` BGRA DIB + `256` PNG), `scripts/package.ps1` + `packaging/Tessel.iss` (self-contained `win-x64` default + `-FrameworkDependent`, `Tessel-Setup.exe` with `winget` `JRSoftware.InnoSetup` fallback + `Tessel-Portable.zip`, and non-blocking `PawnIO` detection/install prompt), and `docs/SPEC_PROCESS.md` compliance.
  - **Proposal Out of Scope & Delta Spec Integrity:** `proposal.md` defines 5 explicit `## Out of Scope` items. All 4 delta specs (`responsive-dashboard`, `spec-governance`, `testing-architecture`, `windows-packaging`) use testable `MUST` requirements with `#### Scenario:` (`WHEN`/`THEN`) blocks, and all `MODIFIED Requirements` preserve existing living-spec scenarios without silent drops or contradictions.
  - **Design Tradeoffs & 3-Tier Test Strategy:** `design.md` thoroughly documents `<AssemblyName>Tessel</AssemblyName>` vs `<RootNamespace>Tessel.App</RootNamespace>` pack-URI resolution, 3-constructor `SettingsStore` test isolation + non-destructive migration invariants, Inno Setup `PrivilegesRequired=admin` + `/CURRENTUSER` verification override + `[Run]` `shellexec` for `requireAdministrator`, `openspec-sync-specs` Stage 5 sync preserving `openspec/changes/archive/`, and the 3-tier `## Test Strategy & Design Decisions` (Tier 1 headless `Tessel.Core.Tests`, Tier 2 non-elevated STA `Tessel.App.Tests`, Tier 3 packaging + local `/VERYSILENT /CURRENTUSER` install/uninstall + UAC/UIPI elevation honesty).
  - **Task & Gate Completeness:** `tasks.md` includes the Independent Spec Review Gate (`1.2`) before implementation (`2.1`–`4.2`), automated tests alongside implementation (`2.2`, `3.2`), Independent Verification Gate (`5.1`), and living spec sync + final `scripts/verify.ps1` (`5.2`). Zero blocking gaps; implementation milestones unlocked.

---

## 2. Automated Verification Evidence (Stage 3 / Stage 4)

> **Stage 4 Independent QA Verification Recorded (2026-12-19T01:12Z, `Elevated=False` — `PASSED`):**

- **Verification Harness (`powershell -ExecutionPolicy Bypass -File scripts/verify.ps1`):** **PASSED (`exit 0`)**
  - `dotnet build Tessel.sln --nologo -warnaserror`: **PASSED (`0 Warning(s), 0 Error(s)`)** across `Tessel.Core`, `Tessel.App` (`Tessel.dll`/`Tessel.exe`), `Tessel.Core.Tests`, and `Tessel.App.Tests`.
  - `dotnet test Tessel.sln --no-build --nologo`: **PASSED**
    - `Tessel.Core.Tests` (`net10.0`): `304 passed, 0 failed, 0 skipped (304 total)`.
    - `Tessel.App.Tests` (`net10.0-windows10.0.19041.0`): `58 passed, 0 failed, 0 skipped (58 total)`.
  - `npx.cmd -y @fission-ai/openspec validate --all --strict`: **PASSED (`7 passed, 0 failed`)** across `change/tessel-rebrand-and-installer` and all 6 living specs (`hardware-telemetry`, `process-palette`, `responsive-dashboard`, `spec-governance`, `testing-architecture`, `windows-packaging`).
  - `Spec Process Gate`: **PASSED**.
- **Packaging Outputs & PE Resource Inspection:**
  - Self-contained (`dist/`): `Tessel-Setup.exe` (`50,569,187` bytes) and `Tessel-Portable.zip` (`71,046,682` bytes, `414` entries, root `Tessel.exe` present).
  - Framework-dependent (`dist-fd/`): `Tessel-Setup.exe` (`7,814,914` bytes) and `Tessel-Portable.zip` (`9,027,304` bytes, `25` entries, root `Tessel.exe` present).
  - PE Inspection of `Tessel.exe` (`FileVersionInfo`: `ProductName=Tessel`, `FileDescription=Tessel`, `FileVersion=1.0.0.0`, `ProductVersion=1.0.0`): `RT_MANIFEST` `#1` embeds `assemblyIdentity name="Tessel.App"`, `requestedExecutionLevel level="requireAdministrator"`, and `dpiAwareness=PerMonitorV2`; `RT_GROUP_ICON` embeds `#32512` (`Tessel.ico`); `dist\Tessel-Setup.exe` embeds `RT_GROUP_ICON` `MAINICON` (`32x32` associated icon verified).
- **Clean Local Install & Uninstall Pass (`dist\Tessel-Setup.exe`, `Elevated=False`):**
  - Install: `dist\Tessel-Setup.exe /VERYSILENT /CURRENTUSER /SUPPRESSMSGBOXES /NORESTART /DIR="%LOCALAPPDATA%\Programs\Tessel-Verify-QA" /LOG="%TEMP%\tessel-qa-install.log"` exited `0`.
  - Observed post-install: `Tessel.exe` and `unins000.exe` created in target directory; Start Menu shortcut `%APPDATA%\Microsoft\Windows\Start Menu\Programs\Tessel.lnk` (`TargetPath` and `IconLocation` pointing to installed `Tessel.exe,0`); Uninstall registry key `HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{8D4F6E2A-9B3C-4E1D-A7F5-2C8B6D1E9A04}_is1` (`DisplayName=Tessel`, `DisplayIcon=...Tessel.exe`, `DisplayVersion=1.0.0`); install log recorded `Setup version: Inno Setup version 6.7.3`, `Installation process succeeded.`, and `PawnIO check: installed`.
  - Uninstall: `unins000.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LOG="%TEMP%\tessel-qa-uninstall.log"` exited `0` and logged `Uninstallation process succeeded.`; install directory, Start Menu shortcut, and Uninstall registry key were all removed (`Exists=False`), and temporary install/uninstall logs were cleaned up.
- **Boundary & Living Specs Audit:**
  - Outer repo path `c:\code\taskman`, historical `openspec/changes/archive/` (`2026-12-18-v1-core-task-manager`, `2026-12-18-apu-telemetry-and-core-tooltip-polish`, `.gitkeep`), and historical `docs/spec-reviews/` (`v1-core-task-manager.md`, `apu-telemetry-and-core-tooltip-polish.md`) remain completely untouched.
  - Living `openspec/specs/` audit confirmed zero stale `TaskMan` project/solution/executable references across all 6 specs (`responsive-dashboard/spec.md` lines 81, 87–89, 91–92 intentionally retain `%LocalAppData%\TaskMan\settings.json` for one-time legacy migration).
- **Non-Elevated Shell Constraint Observed (`docs/SPEC_PROCESS.md` §2.4):**
  - `[Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()` reported `IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator) == False` (`Elevated=False`). Because `Tessel.exe` embeds `requireAdministrator` (`app.manifest`) for PawnIO sensor access, Windows UAC / UIPI (`Win32Exception 740`) prevents non-elevated automation from launching or driving an elevated `Tessel.exe` window or testing interactive UAC prompts. All Tier 1 Core (`304/304`), Tier 2 STA WPF (`58/58`), packaging, and `/VERYSILENT /CURRENTUSER` install/uninstall verification passed completely; elevated live-app GUI and interactive `PawnIO`-missing dialog inspection remain user-run and are not fabricated.

---

## 3. Verification Rubric

- [x] **1. R1 Complete Rename & Untouched Boundaries**: `Tessel.sln`, `src/Tessel.Core`, `src/Tessel.App` (`Tessel.exe`), `tests/Tessel.Core.Tests`, `tests/Tessel.App.Tests`, `/Tessel;component/...` pack URIs, `app.manifest`, `AGENTS.md`, `docs/SPEC_PROCESS.md`, `openspec/config.yaml`, `scripts/verify.ps1`, and living `openspec/specs/` are updated cleanly with zero warnings (`-warnaserror`), while outer `c:\code\taskman` and `openspec/changes/archive/` remain completely untouched.
  - *Observed (`PASSED`):* `scripts/verify.ps1` built `Tessel.sln` (`0 Warning(s), 0 Error(s)`), ran `Tessel.Core.Tests` (`304/304`) and `Tessel.App.Tests` (`58/58`), and verified untouched `c:\code\taskman`, `openspec/changes/archive/`, and historical `docs/spec-reviews/`.
- [x] **2. R1 UI Branding & One-Time Settings Migration**: `MainWindow` displays `Title="Tessel"` and 32px titlebar `"TESSEL"` wordmark (collapsing in `MiniStrip`), primary settings persist to `%LocalAppData%\Tessel\settings.json`, and automated tests verify one-time non-destructive fallback from `%LocalAppData%\TaskMan\settings.json` plus corrupt-legacy safety without touching real user `%LocalAppData%` files.
  - *Observed (`PASSED`):* Verified in `src/Tessel.App/MainWindow.xaml` (L8, L53–64), `src/Tessel.App/Services/SettingsStore.cs`, `WpfThemeAndLayoutTests.MainWindow_ResizesAcrossAllBreakpointsAndTogglesMiniStripTitlebarAndViews`, and `SettingsAndProviderSmokeTests` (4 migration/precedence/isolation test methods passing in `Tessel.App.Tests`).
- [x] **3. R2 Obsidian Logo & Multi-Size `Tessel.ico`**: `src/Tessel.App/Assets/Tessel.svg`, `scripts/generate-icon.ps1`, 6-frame `Tessel.ico` (`16/24/32/48/64` BGRA DIB + `256` PNG), and `TesselLogoMark` WPF control match the Obsidian palette (`#0E1014`, `#161920`, `#262B36`, `#38BDF8`, `#818CF8`), and automated tests verify all 6 icon frames, `MainWindow.Icon`, and titlebar emblem rendering.
  - *Observed (`PASSED`):* Verified palette and 32×32 geometry across `Tessel.svg`, `scripts/generate-icon.ps1`, and `Controls/TesselLogoMark.xaml`, and `WpfThemeAndLayoutTests.TesselIcon_EmbeddedResourceContainsAllSixFramesAndTesselLogoMarkRenders` (`Tessel.App.Tests` `58/58`).
- [x] **4. R3 Packaging Dual-Mode (`scripts/package.ps1` & `packaging/Tessel.iss`)**: `scripts/package.ps1` builds both `Tessel-Setup.exe` (via Inno Setup 6 with `winget` fallback) and `Tessel-Portable.zip` in default self-contained `win-x64` mode and with `-FrameworkDependent`, applying `Tessel.ico` across the installer, `Tessel.exe`, shortcuts, and Installed Apps entry.
  - *Observed (`PASSED`):* Verified non-empty `dist\Tessel-Setup.exe` (`50,569,187` bytes) & `dist\Tessel-Portable.zip` (`71,046,682` bytes), `dist-fd\Tessel-Setup.exe` (`7,814,914` bytes) & `dist-fd\Tessel-Portable.zip` (`9,027,304` bytes), `RT_GROUP_ICON` (`MAINICON` on Setup, `#32512` on `Tessel.exe`), and `packaging/Tessel.iss` / `scripts/package.ps1` implementation.
- [x] **5. R3 Local Install/Uninstall & PawnIO Check**: Clean local install/uninstall pass of `Tessel-Setup.exe` (using `/VERYSILENT /CURRENTUSER` when `Elevated=False`) verifies `Tessel.exe` (`RT_MANIFEST` `requireAdministrator`/`PerMonitorV2` + `RT_GROUP_ICON`), Start Menu shortcut `Tessel.lnk`, Installed Apps `DisplayName=Tessel` + `DisplayIcon`, `"PawnIO check: ..."` log entry, clean `unins000.exe` removal, and `Tessel-Portable.zip` contents, recording any UAC/UIPI non-elevated constraints honestly.
  - *Observed (`PASSED`):* Verified `/VERYSILENT /CURRENTUSER` install (`exit 0`), `Tessel.lnk`, HKCU Uninstall entry (`DisplayName=Tessel`, `DisplayIcon=...Tessel.exe`), `"PawnIO check: installed"` log, clean `unins000.exe` uninstall (`exit 0`, all files/shortcut/registry removed), ZIP root `Tessel.exe`, `RT_MANIFEST` (`requireAdministrator`, `PerMonitorV2`), and `Elevated=False` UAC/UIPI constraint recorded honestly above.
- [x] **6. R4 Full Verification & Living Spec Sync**: `openspec-sync-specs` merges delta specs into `openspec/specs/` without touching `openspec/changes/archive/`, `openspec validate --all --strict` exits `0`, and `powershell -ExecutionPolicy Bypass -File scripts/verify.ps1` exits `0`.
  - *Observed (`PASSED`):* Living specs under `openspec/specs/` (`windows-packaging`, `responsive-dashboard`, `spec-governance`, `testing-architecture`, `hardware-telemetry`, `process-palette`) synced with zero stale `TaskMan` project/exe references; `openspec validate --all --strict` passed (`7/7`) and final `scripts/verify.ps1` exited `0` with `openspec/changes/archive/` untouched.

---

## 4. Sign-Off History

| Stage | Date / Timestamp (UTC) | Role | Outcome | Notes |
|---|---|---|---|---|
| Spec Submission | 2026-12-19 | Product / Architecture Lead (M1) | Submitted | Authored `openspec/changes/tessel-rebrand-and-installer/` and initialized `docs/spec-reviews/tessel-rebrand-and-installer.md`. |
| Independent Spec Review | 2026-12-19 | Independent Spec Reviewer (M2) | APPROVED | Validated strict OpenSpec (`--strict` exit 0), R1–R4 alignment, Out of Scope boundaries, preserved living-spec scenarios, `design.md` tradeoffs/3-tier test strategy, and `tasks.md` gate ordering. |
| Independent Verification | 2026-12-19T01:12Z | Independent QA / Verification Engineer (M5) | PASSED | Verified `scripts/verify.ps1` (`exit 0`, `0` warnings, Core `304/304`, App `58/58`, OpenSpec `7/7`, Spec Process Gate passed), dual-mode packaging (`dist/` & `dist-fd/`), PE resources, clean `/VERYSILENT /CURRENTUSER` install/uninstall + `PawnIO check: installed` log, untouched boundaries, and `Elevated=False` UAC/UIPI constraint documented honestly per `docs/SPEC_PROCESS.md` §2.4. |
| Living Spec Sync (Stage 5) | 2026-12-19 | Independent QA / Verification Engineer (M5) | SYNCED (`NOT_ARCHIVED_PER_SCOPE`) | Audited synced `openspec/specs/` (`windows-packaging`, `responsive-dashboard`, `spec-governance`, `testing-architecture`), marked `tasks.md` `5.1`–`5.2` `[x]` while keeping `openspec/changes/archive/` untouched, and confirmed final `scripts/verify.ps1` exits `0`. |
| Archive | 2026-12-19 | OpenSpec Archive | ARCHIVED | User-requested archive: moved `openspec/changes/tessel-rebrand-and-installer/` to `openspec/changes/archive/2026-12-18-tessel-rebrand-and-installer/` (all 4 delta specs already synced to `openspec/specs/`) and verified via `scripts/verify.ps1`. |
