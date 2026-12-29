## MODIFIED Requirements

### Requirement: Shared Golden Conformance Test Vectors (`shared/conformance-tests/`)
The repository MUST maintain machine-readable JSON conformance fixtures under `shared/conformance-tests/` covering layout packing, heatmap mapping, formatting, classifiers, core aggregation, process queries, history storage, window bounds, `tessel-wire/1` framing/reassembly (`remote-protocol.json`), and split-pane operations (`pane-workspace.json`), executed across C#, Swift, and Rust (for `remote-protocol.json`).

#### Scenario: C# and Swift core engines execute identical golden test vectors
- **WHEN** `dotnet test` (Windows) and `swift test` (macOS) execute their conformance suites against `shared/conformance-tests/*.json`
- **THEN** every fixture produces identical dispositions, tile placements, density tiers, RGB heatmap colors, formatted strings, process sort orders, history arrays, clamped window bounds, canonical CBOR frames, reassembled snapshots, and split-pane layouts within deterministic floating-point tolerances

#### Scenario: Rust Linux agent executes identical remote-protocol wire conformance vectors
- **WHEN** `cargo test` in `agent/linux` executes `shared/conformance-tests/remote-protocol.json`
- **THEN** the Rust codec produces exact byte-identical canonical CBOR frames and decoded protocol structs matching C# and Swift

### Requirement: Dual-Platform Continuous Integration Parity Gate (`.github/workflows/ci.yml`)
The repository MUST define `.github/workflows/ci.yml` running `scripts/verify.ps1` on `windows-latest`, `scripts/verify-macos.sh` plus `scripts/package-macos.sh` on `macos-15` (Apple Silicon), and `scripts/verify-linux-agent.sh` on `ubuntu-latest` on pushes and pull requests so cross-platform regressions fail CI automatically.

#### Scenario: Push or pull request triggers Windows and Apple Silicon macOS CI checks
- **WHEN** commits are pushed to a branch or opened as a pull request
- **THEN** GitHub Actions executes both the Windows verification job (`scripts/verify.ps1`) and the Apple Silicon macOS verification job (`scripts/verify-macos.sh` and `scripts/package-macos.sh`) and requires both jobs to pass

#### Scenario: Push or pull request triggers Linux headless agent CI verification
- **WHEN** commits are pushed to a branch or opened as a pull request
- **THEN** GitHub Actions executes `linux-agent-verify` (`bash scripts/verify-linux-agent.sh`) on `ubuntu-latest` and requires it to pass alongside the Windows and macOS jobs
