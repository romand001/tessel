## MODIFIED Requirements

### Requirement: Organization Role Separation and Spec Lifecycle
The repository MUST maintain `docs/SPEC_PROCESS.md` defining distinct Spec Author, Independent Spec Reviewer, Implementation Engineer, and Independent Verification Engineer roles across a five-stage lifecycle covering Windows (`Tessel.sln`), macOS (`macos/`), and shared conformance artifacts (`shared/`), supporting Stage 5 `openspec-sync-specs` when `openspec/changes/archive/` must remain untouched.

#### Scenario: New feature change or amendment enters the spec process
- **WHEN** a contributor proposes a new feature or amends an existing change
- **THEN** the change is authored or updated under `openspec/changes/<change-id>/` (explicitly scoping shared, Windows, and macOS tasks plus `shared/` conformance updates when applicable) with an accompanying review record in `docs/spec-reviews/<change-id>.md` initialized to `PENDING` review and verification statuses

#### Scenario: Change completes via living spec sync when historical archive is frozen
- **WHEN** a verified change (`Spec Review Status: APPROVED` and `Verification Status: PASSED`) must preserve `openspec/changes/archive/` untouched
- **THEN** Stage 5 syncs delta specs into `openspec/specs/` via `openspec-sync-specs`, records `Archive Status: NOT_ARCHIVED_PER_SCOPE` in `docs/spec-reviews/<change-id>.md`, and passes `scripts/verify.ps1`

### Requirement: Independent Verification Gate and Elevated UAC Protocol
An Independent Verification Engineer distinct from implementers MUST verify completed changes against `scripts/verify.ps1` (Windows), `scripts/verify-macos.sh` / macOS CI evidence (when macOS or shared behavior changes), and the Verification Rubric before Stage 5 completion, honoring Windows UAC/UIPI and virtualized macOS CI hardware limits without faking live sensor results.

#### Scenario: Live elevated verification runs in an elevated session
- **WHEN** the Independent Verification Engineer executes all automated checks and every live Verification Rubric item inside an elevated Windows 11 session (and bare-metal Apple Silicon when verifying live macOS sensors)
- **THEN** the verifier records observed evidence and `Verification Status: PASSED` in `docs/spec-reviews/<change-id>.md`, authorizing Stage 5 completion

#### Scenario: Execution shell runs non-elevated with full automated verification passing
- **WHEN** the Windows shell runs non-elevated (`Elevated=False`) or macOS verification runs on an Apple Silicon CI VM lacking physical SMC/IOReport sensors, and all automated build, Core, Conformance, App smoke, and `openspec validate --all --strict` checks pass completely across applicable platforms
- **THEN** the verifier MUST NOT fake elevated or bare-metal live results, MUST record the exact environment constraints honestly in `docs/spec-reviews/<change-id>.md` alongside `Verification Status: PASSED` (noting manual live checks remain user-run), and may authorize Stage 5 sync or archive
