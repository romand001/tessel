# cross-platform-conformance Delta Specification

## MODIFIED Requirements

### Requirement: Shared Golden Conformance Test Vectors (`shared/conformance-tests/`)
The repository MUST maintain machine-readable JSON conformance fixtures under `shared/conformance-tests/` covering all shared core domain algorithms, wire framing, split-pane operations, Command Palette search, shortcut/settings rules, notification/updater evaluation, and layered network discovery across C#, Swift, and Rust.

#### Scenario: C# and Swift core engines execute identical golden test vectors
- **WHEN** `dotnet test` (Windows/Linux) and `swift test` (macOS) execute their conformance suites against `shared/conformance-tests/*.json` (including `command-palette.json`, `shortcuts-and-settings.json`, `notifications-and-updates.json`, and `network-discovery.json`)
- **THEN** every fixture produces identical dispositions, tile placements, density tiers, RGB heatmap colors, formatted strings, process sort orders, history arrays, clamped window bounds, canonical CBOR frames, reassembled snapshots, split-pane layouts, Command Palette search rankings, shortcut parsing/conflict results, notification cooldown outcomes, SemVer/`SHA256SUMS.txt` update verification results, and layered network discovery parsing/classification/subnet-enumeration/merge outputs within deterministic tolerances

#### Scenario: Rust Linux agent executes identical remote-protocol wire conformance vectors
- **WHEN** `cargo test` in `agent/linux` executes `shared/conformance-tests/remote-protocol.json`
- **THEN** the Rust codec produces exact byte-identical canonical CBOR frames and decoded protocol structs matching C# and Swift
