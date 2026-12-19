# spec-governance Specification

## Purpose

Establishes a repeatable simulated-company specification submission, independent review, and verification sign-off workflow integrated with OpenSpec and the repository verification harness.

## Requirements

### Requirement: Organization Role Separation and Spec Lifecycle
The repository MUST maintain `docs/SPEC_PROCESS.md` defining distinct Spec Author, Independent Spec Reviewer, Implementation Engineer, and Independent Verification Engineer roles across a five-stage lifecycle covering Windows (`Tessel.sln`), macOS (`macos/`), and shared conformance artifacts (`shared/`), supporting Stage 5 `openspec-sync-specs` when `openspec/changes/archive/` must remain untouched.

#### Scenario: New feature change or amendment enters the spec process
- **WHEN** a contributor proposes a new feature or amends an existing change
- **THEN** the change is authored or updated under `openspec/changes/<change-id>/` (explicitly scoping shared, Windows, and macOS tasks plus `shared/` conformance updates when applicable) with an accompanying review record in `docs/spec-reviews/<change-id>.md` initialized to `PENDING` review and verification statuses

#### Scenario: Change completes via living spec sync when historical archive is frozen
- **WHEN** a verified change (`Spec Review Status: APPROVED` and `Verification Status: PASSED`) must preserve `openspec/changes/archive/` untouched
- **THEN** Stage 5 syncs delta specs into `openspec/specs/` via `openspec-sync-specs`, records `Archive Status: NOT_ARCHIVED_PER_SCOPE` in `docs/spec-reviews/<change-id>.md`, and passes `scripts/verify.ps1`

### Requirement: Independent Spec Review Gate Before Implementation
Every change or spec amendment MUST pass an independent review verifying strict OpenSpec validation, explicit Out of Scope boundaries, testable scenarios, and documented test design decisions (`## Test Strategy & Design Decisions` in `design.md`) before implementation milestones begin.

#### Scenario: Independent Spec Reviewer approves a change
- **WHEN** the Independent Spec Reviewer confirms `openspec validate --change <change-id> --strict` passes and all review criteria are satisfied
- **THEN** the reviewer records `Spec Review Status: APPROVED` in `docs/spec-reviews/<change-id>.md`, unlocking implementation tasks

### Requirement: Independent Verification Gate and Elevated UAC Protocol
An Independent Verification Engineer distinct from implementers MUST verify completed changes against `scripts/verify.ps1` (Windows), `scripts/verify-macos.sh` / macOS CI evidence (when macOS or shared behavior changes), and the Verification Rubric before Stage 5 completion, honoring Windows UAC/UIPI and virtualized macOS CI hardware limits without faking live sensor results.

#### Scenario: Live elevated verification runs in an elevated session
- **WHEN** the Independent Verification Engineer executes all automated checks and every live Verification Rubric item inside an elevated Windows 11 session (and bare-metal Apple Silicon when verifying live macOS sensors)
- **THEN** the verifier records observed evidence and `Verification Status: PASSED` in `docs/spec-reviews/<change-id>.md`, authorizing Stage 5 completion

#### Scenario: Execution shell runs non-elevated with full automated verification passing
- **WHEN** the Windows shell runs non-elevated (`Elevated=False`) or macOS verification runs on an Apple Silicon CI VM lacking physical SMC/IOReport sensors, and all automated build, Core, Conformance, App smoke, and `openspec validate --all --strict` checks pass completely across applicable platforms
- **THEN** the verifier MUST NOT fake elevated or bare-metal live results, MUST record the exact environment constraints honestly in `docs/spec-reviews/<change-id>.md` alongside `Verification Status: PASSED` (noting manual live checks remain user-run), and may authorize Stage 5 sync or archive

### Requirement: Deterministic Spec Process Gate Enforcement
The repository verification script (`scripts/verify.ps1`) MUST enforce specification governance alongside `Tessel.sln` build (`-warnaserror`), test, and OpenSpec strict validation so incomplete or unapproved archives fail deterministically.

#### Scenario: Archived change lacks approved review or passed verification
- **WHEN** `scripts/verify.ps1` runs with an archived change directory whose `docs/spec-reviews/<change-id>.md` is missing or lacks `Spec Review Status: APPROVED` and `Verification Status: PASSED`
- **THEN** `scripts/verify.ps1` exits with a non-zero error code explaining the missing sign-off

#### Scenario: Active change with completed tasks has a review record
- **WHEN** an active change has completed (`[x]`) tasks in `tasks.md` and a matching `docs/spec-reviews/<change-id>.md` exists alongside `docs/SPEC_PROCESS.md` and passing `Tessel.sln` build/test/OpenSpec checks
- **THEN** `scripts/verify.ps1` exits with code `0`
