# cross-platform-conformance Delta Specification

## MODIFIED Requirements

### Requirement: Shared Machine-Readable Design Tokens (`shared/design-tokens.json`)
The repository MUST maintain `shared/design-tokens.json` as the canonical specification for Obsidian Telemetry default palette colors, all 4 theme presets (`obsidianDark`, `midnightSlate`, `daylightLight`, `highContrast`), all 5 accent color overrides (`cyan`, `indigo`, `emerald`, `amber`, `rose`), severity colors, Silicon Die heatmap gradient stops, severity thresholds, and density-tier layout tokens, validated by both Windows and macOS test suites.

#### Scenario: Windows and macOS suites validate design-token parity
- **WHEN** the Windows (`Tessel.App.Tests` / `Tessel.Core.Tests`) and macOS (`TesselCoreTests`) test suites execute
- **THEN** both suites parse `shared/design-tokens.json` and verify that Obsidian default palette hex colors, all 4 theme presets, all 5 accent presets, thermal/load thresholds, Silicon Die heatmap stops, and tile density thresholds match their platform implementation without drift

### Requirement: Shared Golden Conformance Test Vectors (`shared/conformance-tests/`)
The repository MUST maintain machine-readable JSON conformance fixtures under `shared/conformance-tests/` covering all shared core domain algorithms, wire framing, split-pane operations, Command Palette search, shortcut/settings rules, and notification/updater evaluation across C#, Swift, and Rust.

#### Scenario: C# and Swift core engines execute identical golden test vectors
- **WHEN** `dotnet test` (Windows/Linux) and `swift test` (macOS) execute their conformance suites against `shared/conformance-tests/*.json` (including `command-palette.json`, `shortcuts-and-settings.json`, and `notifications-and-updates.json`)
- **THEN** every fixture produces identical dispositions, tile placements, density tiers, RGB heatmap colors, formatted strings, process sort orders, history arrays, clamped window bounds, canonical CBOR frames, reassembled snapshots, split-pane layouts, Command Palette search rankings, shortcut parsing/conflict results, notification cooldown outcomes, and SemVer/`SHA256SUMS.txt` update verification results within deterministic tolerances

#### Scenario: Rust Linux agent executes identical remote-protocol wire conformance vectors
- **WHEN** `cargo test` in `agent/linux` executes `shared/conformance-tests/remote-protocol.json`
- **THEN** the Rust codec produces exact byte-identical canonical CBOR frames and decoded protocol structs matching C# and Swift
