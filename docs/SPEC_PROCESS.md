# Tessel Simulated-Company Spec Process

This repository follows a structured, repeatable specification-submission and verification workflow modeled after a small engineering organization with separation of duties between specification authoring, specification review, implementation/testing, and independent verification.

## 1. Organization Roles & Separation of Duties

| Role | Responsibilities | Separation Rule |
|---|---|---|
| **Product / Architecture Lead (Spec Author)** | Authors `proposal.md`, delta `specs/`, `design.md` (including `## Test Strategy & Design Decisions`), and `tasks.md` under `openspec/changes/<change-id>/`, and initializes `docs/spec-reviews/<change-id>.md`. | Does not self-approve the Spec Review Gate. |
| **Independent Spec Reviewer** | Validates `openspec validate --change <change-id> --strict`, checks `SHALL`/`MUST` testability, Out-of-Scope clarity, and `## Test Strategy & Design Decisions`, and records `Spec Review Status: APPROVED` in `docs/spec-reviews/<change-id>.md`. | Must be distinct from the Spec Author. |
| **Implementation & Test Engineers** | Execute approved tasks in `tasks.md`, write production code and automated tests according to `design.md`, and mark completed tasks `[x]` sequentially. | Must work from an `APPROVED` spec review record. |
| **Independent QA / Verification Engineer** | Executes `scripts/verify.ps1` and the change's Verification Rubric (including elevated Windows 11 live verification when required), records evidence and `Verification Status` in `docs/spec-reviews/<change-id>.md`, and authorizes archive. | Must be distinct from the Implementation Engineers. |

## 2. Five-Stage Change Lifecycle

1. **Stage 1 — Spec Submission**
   - Create or update an OpenSpec change under `openspec/changes/<change-id>/` (`proposal.md`, `specs/<capability>/spec.md`, `design.md`, `tasks.md`).
   - Create `docs/spec-reviews/<change-id>.md` with `Spec Review Status: PENDING` and `Verification Status: PENDING`, including the change's concrete Verification Rubric checklist.
   - Confirm `npx.cmd -y @fission-ai/openspec validate --change <change-id> --strict` exits `0`.

2. **Stage 2 — Independent Spec Review Gate**
   - An **Independent Spec Reviewer** audits the submitted OpenSpec artifacts for:
     - Explicit **Out of Scope** items in `proposal.md`.
     - Observable, testable `SHALL`/`MUST` requirements and `#### Scenario:` (`WHEN`/`THEN`) blocks in `specs/`.
     - Architectural tradeoffs, constraints, and `## Test Strategy & Design Decisions` in `design.md`.
     - Gate tasks (Spec Review Gate, test development tasks, Independent Verification Gate, `scripts/verify.ps1`) in `tasks.md`.
   - When satisfied, the reviewer updates `docs/spec-reviews/<change-id>.md` to `Spec Review Status: APPROVED` with reviewer notes. Implementation milestones MUST NOT begin until `Spec Review Status: APPROVED` is recorded.

3. **Stage 3 — Implementation & Automated Tests**
   - Engineers implement the change in small, milestone-aligned increments, placing pure domain logic in `src/Tessel.Core` and Windows/WPF code in `src/Tessel.App` (`Tessel.exe`).
   - Automated tests are built alongside production code per `design.md` (`tests/Tessel.Core.Tests` for headless domain logic and `tests/Tessel.App.Tests` for STA WPF/ViewModel/layout/settings/provider smoke tests).
   - `powershell -ExecutionPolicy Bypass -File scripts/verify.ps1` must remain green (`exit 0`).

4. **Stage 4 — Independent Verification Gate**
   - An **Independent QA / Verification Engineer** runs `scripts/verify.ps1` and executes the change's Verification Rubric on the built application.
   - **Elevated Windows 11 UAC / UIPI Protocol**: When a change requires Administrator privileges (`requireAdministrator` for PawnIO sensors) and Windows UIPI prevents non-elevated automation from driving the elevated window, live rubric checks MUST be executed in an elevated Windows 11 session (or via interactive UAC launch). The verifier MUST NOT fake elevated live results. If the execution shell runs non-elevated (`Elevated=False`, `Win32Exception 740` / UIPI blocking elevated launch) while all automated Tier 1 Core and Tier 2 STA WPF verification (`scripts/verify.ps1`) passes completely, the verifier records the exact non-elevated shell constraint honestly in `docs/spec-reviews/<change-id>.md` alongside `Verification Status: PASSED` (noting manual elevated live checks remain user-run) so the change can archive cleanly; otherwise, if automated verification is incomplete or manual elevation is explicitly required before sign-off, record `Verification Status: PENDING_ELEVATED_VERIFICATION`.
   - Once verified with observed evidence, the verifier records `Verification Status: PASSED` in `docs/spec-reviews/<change-id>.md`.

5. **Stage 5 — Sync & Archive**
   - Reconcile all remaining checkboxes in `openspec/changes/<change-id>/tasks.md`.
   - Archive the verified change via `openspec-archive-change` (moving it to `openspec/changes/archive/YYYY-MM-DD-<change-id>/` and syncing delta specs into `openspec/specs/`), and update `Archive Status: ARCHIVED` in `docs/spec-reviews/<change-id>.md`.
   - Alternatively, when `openspec/changes/archive/` must remain untouched (e.g., preserving historical archives), sync delta specs into `openspec/specs/` via `openspec-sync-specs` while keeping the change active with `Spec Review Status: APPROVED`, `Verification Status: PASSED`, and `Archive Status: NOT_ARCHIVED_PER_SCOPE` in `docs/spec-reviews/<change-id>.md`.
   - Run `powershell -ExecutionPolicy Bypass -File scripts/verify.ps1` one final time and confirm exit `0`.

## 3. Documenting Test Development & Design Decisions in OpenSpec

- **In `design.md` (`## Test Strategy & Design Decisions`)**:
  - Every change MUST document why each test suite exists, what it covers, what runs headlessly vs. in WPF STA vs. in an elevated live session, what DI/test-double seams isolate hardware/OS dependencies (e.g., `ITelemetryProvider`, `IProcessTelemetryProvider`, `ISettingsStore`), and how UAC/UIPI or hardware constraints are handled safely.
- **In `specs/<capability>/spec.md`**:
  - Express verifiable testing and governance behavior as capability requirements (`SHALL`/`MUST`) and `#### Scenario:` contracts so they become living source-of-truth specs in `openspec/specs/` upon archive.
- **In `docs/spec-reviews/<change-id>.md`**:
  - Store review sign-offs, verification rubrics, observed test/command evidence, and elevated live-app verification results outside `openspec/changes/<change-id>/` so `openspec validate --all --strict` and `openspec archive` remain strictly compliant with the `spec-driven` OpenSpec schema.

## 4. Automated Spec Process Gate (`scripts/verify.ps1`)

`scripts/verify.ps1` enforces the process deterministically on every run:
1. Builds `Tessel.sln` (`-warnaserror`) and runs all automated tests (`dotnet test Tessel.sln --no-build --nologo`) when `Tessel.sln` exists.
2. Runs `npx.cmd -y @fission-ai/openspec validate --all --strict`.
3. Verifies `docs/SPEC_PROCESS.md` exists.
4. Checks every active change directory in `openspec/changes/` (excluding `archive`): if `tasks.md` has any completed (`[x]`) task, requires a matching `docs/spec-reviews/<change-id>.md`.
5. Checks every archived change directory in `openspec/changes/archive/` (stripping any leading `YYYY-MM-DD-` prefix): requires `docs/spec-reviews/<change-id>.md` to exist and contain both `Spec Review Status: APPROVED` and `Verification Status: PASSED`.
