#!/usr/bin/env bash
set -euo pipefail

# Builds and installs the unprivileged macOS headless tessel-agent + launchd LaunchAgent.
REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
BIN_DEST="${BIN_DEST:-/usr/local/bin/tessel-agent}"
PLIST_DEST="$HOME/Library/LaunchAgents/com.tessel.agent.plist"

echo "==> Building tessel-agent (release)..."
swift build --package-path "$REPO_ROOT/macos" -c release --product tessel-agent

echo "==> Installing binary to $BIN_DEST..."
sudo install -m 0755 "$REPO_ROOT/macos/.build/release/tessel-agent" "$BIN_DEST"

mkdir -p "$HOME/Library/LaunchAgents"
launchctl unload "$PLIST_DEST" >/dev/null 2>&1 || true
cp "$REPO_ROOT/packaging/macos/com.tessel.agent.plist" "$PLIST_DEST"

# Bootstrap TLS identity and pairing credentials before launching LaunchAgent to avoid first-run file races
echo "==> Pairing credentials:"
"$BIN_DEST" status

launchctl load -w "$PLIST_DEST"
