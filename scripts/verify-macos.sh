#!/usr/bin/env bash
set -euo pipefail

# Single deterministic macOS verification harness for Tessel.
# Runs Swift build (Tessel + tessel-agent), TesselCoreTests (including shared JSON conformance vectors),
# and TesselAppTests (ViewModel, Workspace, SettingsStore, mock snapshots, TLS loopback, and provider smoke).

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
MACOS_DIR="$REPO_ROOT/macos"

echo "==> Verifying shared truth pack presence..."
test -f "$REPO_ROOT/shared/design-tokens.json"
test -f "$REPO_ROOT/shared/conformance-tests/bento-packing.json"
test -f "$REPO_ROOT/shared/conformance-tests/silicon-die-heatmap.json"
test -f "$REPO_ROOT/shared/conformance-tests/remote-protocol.json"
test -f "$REPO_ROOT/shared/conformance-tests/pane-workspace.json"
test -f "$REPO_ROOT/shared/conformance-tests/agent-deployment.json"
test -f "$REPO_ROOT/shared/conformance-tests/command-palette.json"
test -f "$REPO_ROOT/shared/conformance-tests/shortcuts-and-settings.json"
test -f "$REPO_ROOT/shared/conformance-tests/notifications-and-updates.json"
test -f "$REPO_ROOT/shared/mock-snapshots/apple-silicon-unified.json"

echo "==> Building TesselMac (Tessel + tessel-agent Swift Package)..."
swift build --package-path "$MACOS_DIR"
swift build --package-path "$MACOS_DIR" --product tessel-agent

echo "==> Running TesselCoreTests + TesselAppTests (including shared conformance & TLS loopback)..."
swift test --package-path "$MACOS_DIR" --verbose

echo "==> Checking Version Parity Gate..."
bash "$REPO_ROOT/scripts/check-version-parity.sh"

echo "==> All macOS verification checks passed."
