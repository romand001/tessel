#!/usr/bin/env bash
set -euo pipefail

# Single deterministic macOS verification harness for Tessel.
# Runs Swift release/debug build, TesselCoreTests (including shared JSON conformance vectors),
# and TesselAppTests (ViewModel, SettingsStore, mock snapshots, and unprivileged provider smoke).

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
MACOS_DIR="$REPO_ROOT/macos"

echo "==> Verifying shared truth pack presence..."
test -f "$REPO_ROOT/shared/design-tokens.json"
test -f "$REPO_ROOT/shared/conformance-tests/bento-packing.json"
test -f "$REPO_ROOT/shared/conformance-tests/silicon-die-heatmap.json"
test -f "$REPO_ROOT/shared/mock-snapshots/apple-silicon-unified.json"

echo "==> Building TesselMac (Swift Package)..."
swift build --package-path "$MACOS_DIR"

echo "==> Running TesselCoreTests + TesselAppTests (including shared conformance suite)..."
swift test --package-path "$MACOS_DIR" --verbose

echo "==> All macOS verification checks passed."
