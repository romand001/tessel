# Spec Review & Verification Record: `public-github-release`

- **Change ID:** `public-github-release`
- **Spec Author:** Product / Architecture Lead
- **Spec Reviewer:** Independent Spec Reviewer (Stage 2 Reviewer Agent)
- **Spec Review Status:** APPROVED
- **Implementers:** Implementation & Test Engineer
- **Independent Verifier:** Independent QA / Verification Engineer (Stage 4 Verifier Agent)
- **Verification Status:** PASSED
- **Archive Status:** ARCHIVED

---

## 1. Independent Spec Review Gate (Stage 2)

> Audit `openspec/changes/public-github-release/{proposal.md, design.md, specs/, tasks.md}` and confirm `npx.cmd -y @fission-ai/openspec validate --all --strict` passes before recording `Spec Review Status: APPROVED`.

### Spec Review Notes
- **2026-12-19 (Stage 2 Independent Spec Review — `APPROVED`):**
  - **OpenSpec Strict Validation:** `$env:OPENSPEC_TELEMETRY = "0"; npx.cmd -y @fission-ai/openspec validate --all --strict` passed (`9 passed, 0 failed`: `change/public-github-release` plus all 8 living specs) and `npx.cmd -y @fission-ai/openspec validate public-github-release --strict` passed (`exit 0`).
  - **Scope & Proposal Audit (`proposal.md`):** Clearly frames P1 (public GitHub presentation & docs), P2 (Windows `--mock-snapshot` parity & genuine high-DPI WPF screenshots), and P3 (`.github/workflows/release.yml`), and defines 6 explicit `## Out of Scope` boundaries (retaining Windows `requireAdministrator` manifest, no live provider/driver/PDH localization edits, no `--dump-sensors` or in-app PawnIO banners, no committed Authenticode/Apple signing secrets, no universal macOS/`win-arm64` packages, no macOS Swift or `shared/` conformance edits).
  - **Delta Spec Fidelity & Zero Silent Scenario Drops (`specs/`):**
    - Audited `specs/cross-platform-conformance/spec.md` (`MODIFIED`) line-by-line against `openspec/specs/cross-platform-conformance/spec.md`: preserves the existing `Shared Deterministic Mock Telemetry Snapshots` requirement and its `Both platforms load shared mock snapshots cleanly` scenario verbatim (zero silent scenario drops), while extending it with a concrete, observable `Windows or macOS launches with --mock-snapshot <name-or-path>` scenario that aligns directly with existing `macos/Sources/TesselCore/MockSnapshotLoader.swift` and `macos/Sources/TesselApp/TesselMacApp.swift`.
    - Audited `specs/public-distribution/spec.md` (`ADDED`): defines testable `MUST` requirements and `WHEN`/`THEN` scenarios for public documentation/licensing/templates and the dual-platform `.github/workflows/release.yml` pipeline (covering `v*` tag releases with exact versioned asset names + `SHA256SUMS.txt` and `workflow_dispatch` dry-runs without publishing).
  - **Architecture, Constraints & Test Strategy (`design.md`):** Documents 4 cohesive decisions, 3 explicit risk/tradeoff notes (static YAML validation vs remote GitHub Actions execution, screenshot freshness, Windows UAC `requireAdministrator` interaction), and a 3-tier `## Test Strategy & Design Decisions` honoring existing DI seams (`ITelemetryProvider`, `IProcessTelemetryProvider`, `ISettingsStore`, `autoStartPolling: false`) and honest non-elevated Windows / remote CI reporting per `docs/SPEC_PROCESS.md`.
  - **Process & Gate Tasks (`tasks.md`):** Includes sequential Stage 1–5 gate tasks (`1.1`, Spec Review Gate `1.2` before implementation, automated Windows Core + STA App test tasks `2.1`–`2.2`, screenshot/docs/release tasks `3.1`–`5.2`, Independent Verification Gate `6.1`, and Stage 5 archive + final `scripts/verify.ps1` `6.2`), aligned 1:1 with the 6-item Verification Rubric and `openspec/config.yaml` (no macOS/shared files are modified in this change).
  - **Non-Blocking Implementation Notes:**
    1. **WPF `StartupEventArgs.Args` & Non-Blocking Initial Sample (`App.xaml.cs`):** Iterate all elements of `args` in `MockSnapshotLoader.TryParseMockSnapshotArgument` so it works identically for `StartupEventArgs.Args` (no exe path at index `0`) and `Environment.GetCommandLineArgs()`. Trigger initial mock seeding via `_ = _viewModel.SampleOnceAsync();` before `mainWindow.Show()` (since `StaticMockTelemetryProvider.SampleAsync` completes synchronously via `Task.FromResult`, it populates `ApplyTelemetrySnapshot` immediately without `.GetAwaiter().GetResult()` deadlock risk).
    2. **Fixture Resolution & JSON Parity (`src/Tessel.Core/MockSnapshotLoader.cs`):** Match `macos/Sources/TesselCore/MockSnapshotLoader.swift` lookup order (explicit file path first, then append `.json` if missing and walk up to 8 parent directories from `searchStartDirectory`, `Environment.CurrentDirectory`, and `AppContext.BaseDirectory` looking for `shared/mock-snapshots/<fileName>`), and parse ISO-8601 `timestampUtc` with `CultureInfo.InvariantCulture` + `DateTimeStyles.RoundtripKind` so `DesignTokensAndMockSnapshotsTests.cs` can delegate cleanly to `MockSnapshotLoader`.
    3. **Inno Setup Fallback on `windows-latest` (`release.yml`):** Because `winget` can be unavailable or non-interactive on Windows Server runners, guard `scripts/package.ps1` in `release.yml` with a quick check for `ISCC.exe` and install via `choco install innosetup -y` if absent.
    4. **Version Normalization, Asset Naming, `SHA256SUMS.txt` & Least Privilege (`release.yml`):** Strip any leading `v` from both `github.ref_name` and `workflow_dispatch` version inputs (defaulting cleanly when omitted, e.g., reading `<Version>` from `src/Tessel.App/Tessel.App.csproj` or `1.0.0`) before passing `-Version` to `scripts/package.ps1` / `--version` to `scripts/package-macos.sh` and renaming `Tessel-Setup.exe`, `Tessel-Portable.zip`, `Tessel-macOS.dmg`, and `Tessel-macOS.zip` to the spec-mandated `Tessel-v<ver>-*` filenames. Run `sha256sum Tessel-* > SHA256SUMS.txt` inside the aggregated release-assets directory so checksum entries use bare filenames; set top-level `permissions: contents: read` and elevate `permissions: contents: write` only on the tag-gated `publish-release` job (passing `--prerelease` when the tag contains `-`).
    5. **Repository Slug & Screenshot Integrity Test (`README.md`, `tests/Tessel.App.Tests`):** Use the verified git remote slug `romand001/tessel` for GitHub Actions CI badge (`ci.yml`) and release links, reference `src/Tessel.App/Assets/Tessel.svg` via relative path for the emblem, and validate PNG magic bytes (`89 50 4E 47 0D 0A 1A 0A`) plus `README.md` relative references in the `docs/screenshots/*.png` test.
  - **Decision:** Zero blocking defects. `Spec Review Status: APPROVED` recorded; Stage 3 implementation tasks (`2.1`–`5.2`) are unlocked.

---

## 2. Automated Verification Evidence (Stage 3 / Stage 4)

### Stage 4 Independent Verification — Run 1 (`2026-12-19T17:43:05Z` — `FAILED`, 1 Blocking Defect)

- **Environment & Constraints (recorded honestly per `docs/SPEC_PROCESS.md`):**
  - **Windows Host Shell:** Non-elevated (`Elevated=False`). Live elevated `Tessel.exe` UAC/PawnIO execution is not run in this non-elevated session; all Core, Conformance, `--mock-snapshot` startup wiring, and STA WPF tests ran deterministically via `scripts/verify.ps1`.
  - **GitHub Actions Release Workflow:** `.github/workflows/release.yml` cannot be executed end-to-end locally on Windows and was audited statically plus tested against local `gh` CLI behavior; full live execution on `windows-latest`, `macos-15`, and `ubuntu-latest` occurs remotely on GitHub Actions once pushed/tagged.
- **Verification Harness (`powershell -ExecutionPolicy Bypass -File scripts/verify.ps1`):**
  - `dotnet build Tessel.sln --nologo -warnaserror`: **PASSED** (`0 Warning(s), 0 Error(s)`).
  - `dotnet test Tessel.sln --no-build --nologo`: **PASSED** — `Tessel.Core.Tests`: `329/329` passed (`0` failed, `0` skipped); `Tessel.App.Tests`: `65/65` passed (`0` failed, `0` skipped).
  - `npx.cmd -y @fission-ai/openspec validate --all --strict`: **PASSED** (`9 passed, 0 failed`, covering `change/public-github-release` and all 8 living specs).
  - Spec Process Gate: **PASSED** (`exit 0`).
- **Stage 2 Non-Blocking Implementation Notes Audit:**
  1. `App.xaml.cs` `StartupEventArgs.Args` iteration & non-blocking `_ = _viewModel.SampleOnceAsync();` before `mainWindow.Show()`: **PASSED**.
  2. `src/Tessel.Core/MockSnapshotLoader.cs` fixture resolution order (explicit path → up to 8 parent levels from `searchStartDirectory`, `Environment.CurrentDirectory`, `AppContext.BaseDirectory`) & invariant roundtrip ISO-8601 parsing matching `macos/Sources/TesselCore/MockSnapshotLoader.swift`, plus `DesignTokensAndMockSnapshotsTests.cs` delegation: **PASSED**.
  3. Inno Setup fallback on `windows-latest` (`ISCC.exe` check + `choco install innosetup -y --no-progress` + `-SkipInnoInstall`): **PASSED** (PowerShell check snippet verified locally under `$ErrorActionPreference = "Stop"`).
  4. `release.yml` version normalization, asset naming (`Tessel-v<ver>-Windows-x64-Setup.exe`, `Tessel-v<ver>-Windows-x64-Portable.zip`, `Tessel-v<ver>-macOS-arm64.dmg`, `Tessel-v<ver>-macOS-arm64.zip`), bare-filename `SHA256SUMS.txt`, least-privilege `contents: read` / `contents: write` scoping, and `--prerelease` handling: **PARTIAL — BLOCKING DEFECT** (see below).
  5. Verified git remote slug `romand001/tessel`, relative `src/Tessel.App/Assets/Tessel.svg` emblem reference, and PNG magic-header + `README.md` integrity test (`PublicReadmeAndRenderedScreenshots_ExistAndHaveValidPngHeaders`): **PASSED**.
- **Visual Screenshot Audit (`docs/screenshots/`):**
  - Visually inspected all 4 PNGs via `read_file` (+ cropped 1:1 inspection of Process Picker `8 / 8` badge) and checked metadata:
    - `dashboard-wide.png`: `2520×1480`, 192 DPI, 311,601 bytes, canvas `#0E1014`, 6-tile `nominal-desktop` view — crisp, zero clipping.
    - `dashboard-npu-load.png`: `2520×1480`, 192 DPI, 332,156 bytes, canvas `#0E1014`, 7-tile `peak-npu-load` view with `Shared (APU)` / `APU` and active `NPU 74%` — crisp, zero clipping.
    - `ministrip.png`: `620×1320`, 192 DPI, 63,861 bytes, canvas `#0E1014`, narrow 7-tile `MiniStrip` (`peak-npu-load`) view — crisp, zero clipping (non-blocking note: `design.md` mentions `nominal-desktop` for MiniStrip, while actual capture renders `peak-npu-load`, showcasing all 7 tiles cleanly).
    - `process-picker.png`: `2520×1480`, 192 DPI, 309,325 bytes, canvas `#0E1014`, `Ctrl+P` Process Picker overlay (`8 / 8`, `CPU ▼`, 8 realistic desktop processes) — crisp, zero clipping.
- **YAML & Relative Link Audit:**
  - Python `yaml.safe_load` passed on all `6/6` `.github/**/*.yml` files (`bug_report.yml`, `config.yml`, `feature_request.yml`, `hardware_compatibility.yml`, `ci.yml`, `release.yml`).
  - Relative link check across `README.md`, `CONTRIBUTING.md`, `SECURITY.md`, `CHANGELOG.md`, `AGENTS.md`, and `.github/PULL_REQUEST_TEMPLATE.md`: `15/15` relative links resolved (`0` broken).
  - Documented Windows & macOS shortcuts, settings paths (`%LocalAppData%\Tessel\settings.json`, `~/Library/Application Support/Tessel/settings.json`), and PawnIO `winget` ID (`namazso.PawnIO`) verified against source code.
- **Blocking Defect Found (Rubric Item 5 — `.github/workflows/release.yml`):**
  - **Location:** `.github/workflows/release.yml`, job `publish-release` (lines 166–236), step `Publish GitHub Release on version tag` (lines 216–236).
  - **Defect:** Job `publish-release` does not run `actions/checkout@v4` and does **not** pass `GH_REPO: ${{ github.repository }}` (or `--repo "$GITHUB_REPOSITORY"`) to `gh release view` / `gh release upload` / `gh release create`. GitHub Actions sets `GITHUB_REPOSITORY`, which `gh` CLI does not read (verified via `gh help environment`). Running `gh release view v0.0.0` in an empty non-git directory reproduces the exact runtime failure: `failed to run git: fatal: not a git repository (or any of the parent directories): .git` (`EXIT=1`). Consequently, pushing any `v*` tag to GitHub will deterministically fail when publishing the release.
  - **Required Remediation:** Add `GH_REPO: ${{ github.repository }}` to `env:` in step `Publish GitHub Release on version tag` (empirically verified: `GH_REPO=romand001/tessel gh release view v0.0.0` resolves the repository via the GitHub API without needing a local `.git` checkout), then re-submit for Stage 4 re-verification.

### Stage 4 Independent Re-Verification — Run 2 (`2026-12-19T17:45:04Z` — `PASSED`)

- **Defect Remediation Verified:**
  - Confirmed `.github/workflows/release.yml` step `Publish GitHub Release on version tag` (lines 216–237) now sets `GH_REPO: ${{ github.repository }}` alongside `GH_TOKEN: ${{ github.token }}`, resolving the `gh release view/upload/create` non-git checkout failure without needing `actions/checkout` in `publish-release`.
  - Confirmed `openspec/changes/public-github-release/design.md` line 25 now aligns with `docs/screenshots/ministrip.png` (`peak-npu-load` 7-tile `MiniStrip` layout).
- **Re-Run Checks (`Elevated=False`):**
  - Python `yaml.safe_load`: `6/6` `.github/**/*.yml` files valid (`release.yml`, `ci.yml`, `ISSUE_TEMPLATE/{bug_report,config,feature_request,hardware_compatibility}.yml`).
  - `powershell -ExecutionPolicy Bypass -File scripts/verify.ps1`: **PASSED (`exit 0`)** — `dotnet build Tessel.sln --nologo -warnaserror` (`0 Warning(s), 0 Error(s)`), `Tessel.Core.Tests` (`329/329`), `Tessel.App.Tests` (`65/65`), `openspec validate --all --strict` (`9 passed, 0 failed`), Spec Process Gate passed.
- **Honest Environment Constraints Retained:**
  - Windows verification ran in a non-elevated shell (`Elevated=False`); live elevated UAC/PawnIO execution remains manual/user-run per `docs/SPEC_PROCESS.md`.
  - `.github/workflows/release.yml` was audited statically (YAML validity, script CLI flags, PowerShell Inno Setup check, `GH_REPO` resolution); full live end-to-end execution across `windows-latest`, `macos-15`, and `ubuntu-latest` occurs remotely on GitHub Actions once pushed/tagged.
- **Decision:** All 6 Verification Rubric items satisfied with zero remaining blocking defects. `Verification Status: PASSED` recorded; Stage 5 archive (`6.2`) is authorized.

---

## 3. Verification Rubric

- [x] **1. OpenSpec Strict Validation & Governance:** `openspec validate --all --strict` exits `0` with zero schema/scenario errors and clean delta specs (`cross-platform-conformance` modified without silent scenario drops, `public-distribution` added).
- [x] **2. Windows `--mock-snapshot` Parity & Automated Tests:** `Tessel.Core.MockSnapshotLoader` and `Tessel.App` static mock startup wiring parse `--mock-snapshot <name-or-path>`, load all 4 `shared/mock-snapshots/*.json` fixtures cleanly, degrade safely on missing/corrupt inputs, and pass all `Tessel.Core.Tests` and `Tessel.App.Tests` with `-warnaserror` (`0` warnings).
- [x] **3. Visual Screenshot Quality (`docs/screenshots/`):** All rendered PNGs (`dashboard-wide.png`, `dashboard-npu-load.png`, `ministrip.png`, `process-picker.png`) exist, are non-empty, render genuine Obsidian Telemetry views without clipping/overlap/layout glitches, and load cleanly via `README.md` relative links.
- [x] **4. Public GitHub Docs, License & Templates:** `LICENSE` (MIT), `README.md`, `CONTRIBUTING.md`, `SECURITY.md`, `CHANGELOG.md`, `AGENTS.md`, `.github/ISSUE_TEMPLATE/*`, and `.github/PULL_REQUEST_TEMPLATE.md` are accurate, consistent with the actual codebase/commands/specs, free of broken relative links, and transparently document PawnIO, SmartScreen/Gatekeeper, and hardware compatibility/known gaps.
- [x] **5. Automated Dual-Platform Release Workflow (`.github/workflows/release.yml`):** Valid YAML syntax; supports `v*` tags and `workflow_dispatch` dry-runs; invokes `scripts/verify.ps1`, `scripts/package.ps1`, `scripts/verify-macos.sh`, and `scripts/package-macos.sh` with matching CLI flags; computes `SHA256SUMS.txt`; and publishes a GitHub Release on tags with least-privilege permissions (`GH_REPO: ${{ github.repository }}` wired in Run 2) and no committed signing secrets.
- [x] **6. Final Verification Harness (`scripts/verify.ps1`):** `powershell -ExecutionPolicy Bypass -File scripts/verify.ps1` exits `0` with all tests, OpenSpec validation, and Spec Process Gate checks passing, with non-elevated local / remote GitHub Actions release constraints documented honestly.

---

## 4. Sign-Off History

| Stage | Date / Timestamp (UTC) | Role | Outcome | Notes |
|---|---|---|---|---|
| Spec Submission | 2026-12-19 | Product / Architecture Lead | Submitted | Created OpenSpec change `public-github-release` covering public GitHub presentation, Windows `--mock-snapshot` parity, high-DPI UI screenshots, and dual-platform release workflow. |
| Independent Spec Review | 2026-12-19T17:30:47Z | Independent Spec Reviewer (Stage 2 Reviewer Agent) | APPROVED | Zero blocking defects; strict OpenSpec validation (`9/9`), zero silent scenario drops in `cross-platform-conformance`, new `public-distribution` spec, `design.md` test strategy, `tasks.md` gates, and codebase alignment verified with 5 non-blocking implementation notes. |
| Independent Verification (Run 1) | 2026-12-19T17:43:05Z | Independent QA / Verification Engineer (Stage 4 Verifier Agent) | FAILED | Rubric items 1, 2, 3, 4, and 6 passed (`scripts/verify.ps1` exit `0`, `329/329` Core + `65/65` App tests, `9/9` OpenSpec, `6/6` YAML, `15/15` relative links, all 4 192-DPI screenshots verified crisp). Blocking defect in Rubric item 5: `.github/workflows/release.yml` `publish-release` job omits both `actions/checkout` and `GH_REPO: ${{ github.repository }}` / `--repo`, causing `gh release view/create/upload` to fail with `not a git repository` on `v*` tag pushes. |
| Independent Verification (Run 2) | 2026-12-19T17:45:04Z | Independent QA / Verification Engineer (Stage 4 Verifier Agent) | PASSED | Verified `GH_REPO: ${{ github.repository }}` fix in `.github/workflows/release.yml` (`publish-release`) and `design.md` alignment for `ministrip.png`; re-ran YAML validation (`6/6`) and `scripts/verify.ps1` (`exit 0`, `329/329` Core + `65/65` App tests, `9/9` OpenSpec, `Elevated=False`). All 6/6 Verification Rubric items passed; authorized Stage 5 archive. |
| Archive | 2026-12-19 | Product / Architecture Lead | ARCHIVED | Synced `cross-platform-conformance` and new `public-distribution` delta specs into `openspec/specs/`, archived change to `openspec/changes/archive/2026-12-19-public-github-release`, and verified final `scripts/verify.ps1` exit `0`. |
