# Tasks: Harden Remote SSH & Local Agent Install Scripts

## Stage 1 — Spec Submission
- [x] Author `proposal.md`, `design.md` (with `## Test Strategy & Design Decisions`), delta specs (`multi-pane-workspace`, `headless-agent`), and `tasks.md` under `openspec/changes/harden-ssh-agent-deploy/`.
- [x] Initialize `docs/spec-reviews/harden-ssh-agent-deploy.md` with Verification Rubric (`PENDING`) and verify `openspec validate --change harden-ssh-agent-deploy --strict` exits `0`.

## Stage 2 — Independent Spec Review Gate
- [x] Complete Independent Spec Review audit and record `Spec Review Status: APPROVED` in `docs/spec-reviews/harden-ssh-agent-deploy.md` before modifying production code.

## Stage 3 — Implementation & Automated Tests
- [x] Fix `RemoteAgentDeployer.cs` (`BuildPosixSshInstallScript`, `BuildWindowsSshPowerShellScript`, `ParseFirewallWarning`, `SshRemoteAgentDeployerService`) to enforce LF-only POSIX scripts, race-free `status`-before-start bootstrap ordering, root/sudo/systemd-PID1/groupadd hardening, robust `SHA256SUMS.txt` matching, and non-destructive firewall warning parsing.
- [x] Apply matching parity updates in macOS Swift (`macos/Sources/TesselCore/RemoteAgentDeployer.swift` and `macos/Sources/TesselMacTelemetry/MacRemoteNetworking.swift`).
- [x] Update local repo service install scripts (`scripts/install-linux-agent.sh` and `scripts/install-macos-agent.sh`) to bootstrap identity via `status` before starting/restarting the daemon and ensure `tessel-agent` group creation on Linux.
- [x] Add C# regression tests in `tests/Tessel.Core.Tests/RemoteLoopbackTests.cs` (LF-only assertion, ordering invariants, firewall warning parsing, Unix `/bin/sh -n` syntax validation, and sandboxed `/bin/sh -s` end-to-end execution) and Swift parity tests in `macos/Tests/TesselCoreTests/SharedConformanceTests.swift`.

## Stage 4 — Independent Verification Gate
- [x] Run `bash scripts/verify-linux.sh` and confirm zero warnings, all C#/Linux/Rust tests passing, `openspec validate --all --strict` passing, and Spec Process Gate green.
- [x] Complete Independent QA / Verification audit (including static Swift parity audit) and record `Verification Status: PASSED` in `docs/spec-reviews/harden-ssh-agent-deploy.md`.

## Stage 5 — Sync & Archive
- [x] Reconcile remaining checkboxes, archive `openspec/changes/harden-ssh-agent-deploy` to `openspec/changes/archive/`, sync delta specs into `openspec/specs/`, update `Archive Status: ARCHIVED` in `docs/spec-reviews/harden-ssh-agent-deploy.md`, and re-run `bash scripts/verify-linux.sh`.
