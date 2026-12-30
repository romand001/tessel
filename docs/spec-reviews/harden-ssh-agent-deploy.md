# Spec Review & Verification Record: `harden-ssh-agent-deploy`

- **Change ID:** `harden-ssh-agent-deploy`
- **Spec Author:** Product / Architecture Lead
- **Spec Reviewer:** Independent Spec Reviewer (Stage 2)
- **Spec Review Status:** APPROVED
- **Implementers:** Implementation & Test Engineer
- **Independent Verifier:** Independent QA / Verification Engineer (Stage 4)
- **Verification Status:** PASSED
- **Linux Verification:** PASSED (`bash scripts/verify-linux.sh` exit 0: `-warnaserror` 0 warnings / 0 errors; `Tessel.Core.Tests` 378/378 passed including `/bin/sh -n` POSIX syntax check, sandboxed Linux `/bin/sh -s` user-fallback + `ufw` execution, and portable `awk` checksum parse; `Tessel.Linux.Tests` 20/20 passed; `openspec validate --all --strict` 17/17 passed; Spec Process Gate passed; Rust `verify-linux-agent.sh` 5/5 passed + release `-D warnings`)
- **Windows / macOS Verification:** AUDITED (static 112/112 POSIX line parity, PowerShell bootstrap ordering, `ParseFirewallWarning`, `MacSshRemoteAgentDeployerService` CRLF normalization & summary parity, Swift 5.9/6 escaping/`Sendable`/UTF-8 CR assertion verified cleanly on Linux host; runtime `scripts/verify.ps1` on `windows-latest` and `scripts/verify-macos.sh` on `macos-15` deferred to GitHub Actions CI per `docs/SPEC_PROCESS.md`)
- **Archive Status:** ARCHIVED (`openspec/changes/archive/2026-12-30-harden-ssh-agent-deploy`)

---

## 1. Independent Spec Review Gate (Stage 2)

### Spec Review Notes
- **Decision:** `APPROVED` (zero blocking defects).
- **OpenSpec Strict Validation:** `openspec validate harden-ssh-agent-deploy --strict` and `openspec validate --all --strict` exited `0` (`17 passed, 0 failed`).
- **Delta Spec & Zero-Drop Audit:** Line-by-line comparison against living `openspec/specs/{multi-pane-workspace,headless-agent}/spec.md` confirmed exact requirement headers and zero silent scenario drops, with testable `MUST` + `WHEN`/`THEN` obligations for LF-only POSIX scripts, race-free `status`-before-start bootstrap ordering, Linux privilege/init/group hardening, and non-destructive firewall detection.
- **Proposal, Design & Tasks Audit:** Root causes match current C#/Swift/shell code; Out-of-Scope boundaries are explicit; `## Test Strategy & Design Decisions` specifies C#/Swift unit tests, Unix `/bin/sh -n` syntax validation, sandboxed `/bin/sh -s` execution, and honest platform boundaries.
- **Non-Blocking Stage 3 Implementation Caveats Incorporated:**
  1. Gate the Linux systemd branch on explicit privilege availability (`CAN_ELEVATE=1`) in addition to `[ -d /run/systemd/system ]` so non-root users on hosts with user-writable `/usr/local/bin` never enter the systemd branch and fail partway.
  2. Use portable POSIX `awk` (`sub(/\r$/, "")`, `sub(/^\*/, "", f)`, `tolower($1)`) for `SHA256SUMS.txt` matching across `mawk`, `gawk`, and macOS BSD `awk`.
  3. Guard all read-only `ufw`/`firewall-cmd` commands under `set -eu`, match exact TCP allow rules, and fall through to `firewalld` when `ufw` is installed but inactive.
  4. Assign `PLIST` before `launchctl unload` in the macOS SSH branch, and update `scripts/install-linux-agent.sh` to use `groupadd --system` and `systemctl enable` + `systemctl restart` for clean upgrades.
  5. Apply matching defensive `\r\n`/`\r` -> `\n` normalization in Swift `MacSshRemoteAgentDeployerService` before streaming stdin to `/usr/bin/ssh sh -s`.

---

## 2. Automated Verification Evidence (Stage 3 / Stage 4)

### Linux Verification (`scripts/verify-linux.sh`)
- **Command:** `bash scripts/verify-linux.sh` — **Exit `0`**
- **Build (`-warnaserror`):** All 6 Linux/Core/Shared/Test `.NET 10` projects succeeded with `0 Warning(s), 0 Error(s)`.
- **`Tessel.Core.Tests.dll` (`net10.0`):** `Failed: 0, Passed: 378, Skipped: 0, Total: 378` — covers LF-only POSIX script enforcement, `WORK_DIR`, `CAN_ELEVATE`, `[ -d /run/systemd/system ]`, `groupadd --system`, root/`(ALL)`/`(root)`-only `su` status fallback, `status`-before-start ordering across all 4 targets, `ParseFirewallWarning`, live `/bin/sh -n` syntax validation, sandboxed `/bin/sh -s` execution verifying `status` runs strictly before `daemon` and detects active `ufw`, and portable `awk` checksum parsing against CRLF/`*filename`/uppercase hex.
- **`Tessel.Linux.Tests.dll` (`net10.0`):** `Failed: 0, Passed: 20, Skipped: 0, Total: 20`.
- **OpenSpec Strict Validation (`openspec validate --all --strict`):** `Totals: 17 passed, 0 failed`; Spec Process Gate passed.
- **Rust Linux Agent (`scripts/verify-linux-agent.sh`):** `5 passed; 0 failed`, release binary built with `-D warnings`.
- **Local Repo Install Scripts:** `bash -n` and LF-only checks passed on `scripts/install-linux-agent.sh` and `scripts/install-macos-agent.sh`.

### Independent Stage 4 QA Two-Pass Audit
- **Initial Pass Caught & Remediated (2 test-only defects):**
  1. Swift `String.contains("\r")` in `macos/Tests/TesselCoreTests/SharedConformanceTests.swift` would miss `\r\n` because Swift treats `\r\n` as a single Extended Grapheme Cluster — fixed to `XCTAssertFalse(posixScript.utf8.contains(UInt8(ascii: "\r")))`.
  2. Sandboxed Linux user-fallback execution in `tests/Tessel.Core.Tests/RemoteLoopbackTests.cs` needed `OperatingSystem.IsLinux()` gating so macOS hosts running `dotnet test` do not enter the `Darwin` `launchctl` branch while still running `/bin/sh -n` and portable `awk` checks on all Unix hosts.
- **Second Pass Verdict:** `PASSED` (5/5 rubric items satisfied; 112/112 POSIX script lines verified in strict C#/Swift parity; runtime Windows/macOS execution honestly noted as CI-covered on `windows-latest` / `macos-15`).

---

## 3. Verification Rubric

- [x] **1. OpenSpec Strict Validation & Governance**: `openspec validate --all --strict` exits `0`; delta specs (`multi-pane-workspace`, `headless-agent`) preserve all existing living scenarios without silent drops, Out-of-Scope boundaries are explicit, and `docs/SPEC_PROCESS.md` gates are respected.
- [x] **2. Strict LF POSIX Script Generation**: `RemoteAgentDeployer.BuildPosixSshInstallScript` (C#) and `RemoteAgentDeployer.buildPosixSshInstallScript` (Swift) emit strictly LF (`\n`) line endings with zero CR (`\r`) characters, verified by automated tests (including Swift UTF-8 byte check) and `/bin/sh -n` POSIX syntax validation.
- [x] **3. Race-Free Identity Bootstrap Ordering**: `tessel-agent status` executes strictly before daemon startup/restart across Linux systemd, Linux user-fallback, macOS LaunchAgent, Windows PowerShell SSH scripts, and local repo install scripts (`scripts/install-linux-agent.sh`, `scripts/install-macos-agent.sh`), verified by both structural assertions and a live sandboxed `/bin/sh -s` execution test.
- [x] **4. Linux Privilege, Systemd PID 1, Group, Checksum, and Firewall Hardening**: POSIX scripts avoid `TMPDIR` clobber (`WORK_DIR`), check `CAN_ELEVATE` and `[ -d /run/systemd/system ]` before `/usr/local/bin` install, ensure `tessel-agent` group exists, support `root` SSH login and `(ALL)`/`(root)`-only passwordless sudo, parse `SHA256SUMS.txt` cleanly via portable `awk`, and detect active `ufw`/`firewalld` blocking the agent port without mutating firewall rules.
- [x] **5. Full Linux Verification Harness & Cross-Platform Parity**: `bash scripts/verify-linux.sh` exits `0` (`-warnaserror`, all `Tessel.Core.Tests`, `Tessel.Linux.Tests`, OpenSpec strict validation, Spec Process Gate, and Rust `verify-linux-agent.sh`), and macOS Swift / Windows C# parity is audited cleanly.

---

## 4. Sign-Off History

| Stage | Date / Timestamp (UTC) | Role | Outcome | Notes |
|---|---|---|---|---|
| Spec Submission | 2026-12-30 | Product / Architecture Lead | Submitted | Created OpenSpec change `harden-ssh-agent-deploy` addressing Windows CRLF POSIX script breakage, first-run identity bootstrap races, Linux root/sudo/systemd/group edge cases, and non-destructive active firewall detection. |
| Independent Spec Review | 2026-12-30 | Independent Spec Reviewer (Stage 2) | APPROVED | Audited `proposal.md`, `design.md`, 2 `MODIFIED` delta specs vs living `openspec/specs/`, `tasks.md`, and Verification Rubric; confirmed `openspec validate --all --strict` (`17 passed, 0 failed`), zero silent scenario drops, and recorded 5 non-blocking Stage 3 hardening caveats. |
| Independent Verification | 2026-12-30 | Independent QA / Verification Engineer (Stage 4) | PASSED | Initial audit caught 2 test-only defects (Swift grapheme-cluster CRLF check and macOS gating of Linux sandbox test); after remediation, re-verified all 5 rubric items, `scripts/verify-linux.sh` exit `0` (`378/378` Core, `20/20` Linux, `17/17` OpenSpec, `5/5` Rust agent), and 112/112 C#/Swift line parity. |
| Sync & Archive | 2026-12-30 | Product / Architecture Lead | ARCHIVED | Archived `harden-ssh-agent-deploy` to `openspec/changes/archive/2026-12-30-harden-ssh-agent-deploy/`, synced updated `multi-pane-workspace` and `headless-agent` specs into `openspec/specs/`, and verified final `bash scripts/verify-linux.sh` exits `0`. |
