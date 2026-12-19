# Tasks: Public GitHub Presentation & Dual-Platform Release Pipeline

## 1. Stage 1 & Stage 2 — Spec Submission & Independent Spec Review Gate

- [x] 1.1 Validate OpenSpec change `public-github-release` strictly (`openspec validate --all --strict`) and initialize `docs/spec-reviews/public-github-release.md` with Verification Rubric and `PENDING` statuses.
- [x] 1.2 Obtain Independent Spec Review sign-off (`Spec Review Status: APPROVED` in `docs/spec-reviews/public-github-release.md`) before starting implementation tasks.

## 2. Stage 3A — Windows `--mock-snapshot` Parity & Automated Tests

- [x] 2.1 Implement `src/Tessel.Core/MockSnapshotLoader.cs` (`MockSnapshotFixture`, JSON loader/parser, fixture path resolution, and `--mock-snapshot` argument parsing) with comprehensive headless xUnit tests in `tests/Tessel.Core.Tests/MockSnapshotLoaderTests.cs`.
- [x] 2.2 Implement `src/Tessel.App/Services/StaticMockProviders.cs` and wire `--mock-snapshot <name-or-path>` startup handling in `src/Tessel.App/App.xaml.cs`, plus STA/startup tests in `tests/Tessel.App.Tests/DesignTokensAndMockSnapshotsTests.cs`.

## 3. Stage 3B — Genuine High-DPI Dashboard Screenshots (`docs/screenshots/`)

- [x] 3.1 Render high-DPI screenshots of the real WPF Obsidian UI from `shared/mock-snapshots/*.json` into `docs/screenshots/` (`dashboard-wide.png`, `dashboard-npu-load.png`, `ministrip.png`, `process-picker.png`) and visually inspect every PNG for zero clipping and visual polish.

## 4. Stage 3C — Public GitHub Docs, License, Community Templates & Agent Guide

- [x] 4.1 Create root `LICENSE` (MIT), `README.md` (with emblem, badges, embedded screenshots, install/PawnIO/Gatekeeper/SHA256 guides, shortcuts, hardware compatibility/known gaps, build/test, and architecture), `CONTRIBUTING.md`, `SECURITY.md`, `CHANGELOG.md`, and update `AGENTS.md` for dual-platform coverage.
- [x] 4.2 Create `.github/ISSUE_TEMPLATE/` (`bug_report.yml`, `hardware_compatibility.yml`, `feature_request.yml`, `config.yml`) and `.github/PULL_REQUEST_TEMPLATE.md`.

## 5. Stage 3D — Automated Dual-Platform GitHub Release Workflow

- [x] 5.1 Create `.github/workflows/release.yml` supporting `v*` tag releases and `workflow_dispatch` dry-runs across `windows-latest` (`scripts/verify.ps1` + `scripts/package.ps1`) and `macos-15` (`scripts/verify-macos.sh` + `scripts/package-macos.sh`) with `SHA256SUMS.txt` generation and GitHub Release publishing via `gh`.
- [x] 5.2 Run `powershell -ExecutionPolicy Bypass -File scripts/verify.ps1` locally and validate all YAML files, relative markdown links, and zero build/test warnings.

## 6. Stage 4 & Stage 5 — Independent Verification Gate, Archive & Final Check

- [x] 6.1 Complete Independent Verification Gate (`Verification Status: PASSED` in `docs/spec-reviews/public-github-release.md`) auditing `scripts/verify.ps1`, rendered screenshots, public docs, YAML workflows, and all Verification Rubric items.
- [x] 6.2 Reconcile all task checkboxes, archive `public-github-release` via `openspec-archive-change` (syncing delta specs into `openspec/specs/`), and run `powershell -ExecutionPolicy Bypass -File scripts/verify.ps1` one final time confirming exit `0`.
