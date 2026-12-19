# spec-governance Specification

## Purpose

Establishes a repeatable simulated-company specification submission, independent review, and verification sign-off workflow integrated with OpenSpec and the repository verification harness.

## Requirements

### Requirement: Organization Role Separation and Spec Lifecycle
The repository MUST maintain a documented specification governance process (`docs/SPEC_PROCESS.md`) defining distinct roles for Spec Author, Independent Spec Reviewer, Implementation Engineers, and Independent Verification Engineer across a five-stage lifecycle for `Tessel` (`Tessel.sln`, `src/Tessel.Core`, `src/Tessel.App`, `tests/Tessel.Core.Tests`, `tests/Tessel.App.Tests`, `Tessel.exe`), supporting Stage 5 `openspec-sync-specs` when `openspec/changes/archive/` must remain untouched.

#### Scenario: New feature change or amendment enters the spec process
- **WHEN** a contributor proposes a new feature or amends an existing change
- **THEN** the change is authored or updated under `openspec/changes/<change-id>/` with an accompanying review record in `docs/spec-reviews/<change-id>.md` reset/initialized to `PENDING` review and verification statuses

#### Scenario: Change completes via living spec sync when historical archive is frozen
- **WHEN** a verified change (`Spec Review Status: APPROVED` and `Verification Status: PASSED`) must preserve `openspec/changes/archive/` untouched
- **THEN** Stage 5 syncs delta specs into `openspec/specs/` via `openspec-sync-specs`, records `Archive Status: NOT_ARCHIVED_PER_SCOPE` in `docs/spec-reviews/<change-id>.md`, and passes `scripts/verify.ps1`

### Requirement: Independent Spec Review Gate Before Implementation
Every change or spec amendment MUST pass an independent review verifying strict OpenSpec validation, explicit Out of Scope boundaries, testable scenarios, and documented test design decisions (`## Test Strategy & Design Decisions` in `design.md`) before implementation milestones begin.

#### Scenario: Independent Spec Reviewer approves a change
- **WHEN** the Independent Spec Reviewer confirms `openspec validate --change <change-id> --strict` passes and all review criteria are satisfied
- **THEN** the reviewer records `Spec Review Status: APPROVED` in `docs/spec-reviews/<change-id>.md`, unlocking implementation tasks

### Requirement: Independent Verification Gate and Elevated UAC Protocol
An Independent Verification Engineer distinct from the implementers MUST verify the completed change against `scripts/verify.ps1`, all automated Core and STA WPF suites, and the live Verification Rubric before Stage 5 completion, honoring Windows UAC/UIPI elevation boundaries without faking live elevated results.

#### Scenario: Live elevated verification runs in an elevated session
- **WHEN** the Independent Verification Engineer executes all automated checks and every live Verification Rubric item inside an elevated Windows 11 session
- **THEN** the verifier records observed evidence and `Verification Status: PASSED` in `docs/spec-reviews/<change-id>.md`, authorizing Stage 5 completion

#### Scenario: Execution shell runs non-elevated with full automated verification passing
- **WHEN** the execution shell runs non-elevated (`Elevated=False`, where `requireAdministrator` / Windows UIPI prevents launching or automating an elevated `Tessel.exe`) and all Tier 1 Core and Tier 2 STA WPF automated tests, `-warnaserror` build, and `openspec validate --all --strict` pass completely
- **THEN** the verifier MUST NOT fake elevated live results, MUST record the exact non-elevated shell constraint (`Elevated=False`, `Win32Exception 740` / UIPI) honestly in `docs/spec-reviews/<change-id>.md` alongside `Verification Status: PASSED` (noting manual elevated live checks remain user-run), and may authorize Stage 5 sync or archive

### Requirement: Deterministic Spec Process Gate Enforcement
The repository verification script (`scripts/verify.ps1`) MUST enforce specification governance alongside `Tessel.sln` build (`-warnaserror`), test, and OpenSpec strict validation so incomplete or unapproved archives fail deterministically.

#### Scenario: Archived change lacks approved review or passed verification
- **WHEN** `scripts/verify.ps1` runs with an archived change directory whose `docs/spec-reviews/<change-id>.md` is missing or lacks `Spec Review Status: APPROVED` and `Verification Status: PASSED`
- **THEN** `scripts/verify.ps1` exits with a non-zero error code explaining the missing sign-off

#### Scenario: Active change with completed tasks has a review record
- **WHEN** an active change has completed (`[x]`) tasks in `tasks.md` and a matching `docs/spec-reviews/<change-id>.md` exists alongside `docs/SPEC_PROCESS.md` and passing `Tessel.sln` build/test/OpenSpec checks
- **THEN** `scripts/verify.ps1` exits with code `0`
