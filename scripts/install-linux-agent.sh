#!/usr/bin/env bash
set -euo pipefail

# Installs tessel-agent from source or local release binary and configures systemd service.
REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
BIN_DEST="${BIN_DEST:-/usr/local/bin/tessel-agent}"
SERVICE_DEST="/etc/systemd/system/tessel-agent.service"
CONFIG_DIR="${TESSEL_AGENT_CONFIG_DIR:-/var/lib/tessel-agent}"

echo "==> Building tessel-agent (release)..."
cargo build --manifest-path "$REPO_ROOT/agent/linux/Cargo.toml" --release

echo "==> Installing binary to $BIN_DEST..."
sudo install -m 0755 "$REPO_ROOT/agent/linux/target/release/tessel-agent" "$BIN_DEST"

if ! id -u tessel-agent >/dev/null 2>&1; then
  echo "==> Creating system user tessel-agent..."
  sudo useradd --system --no-create-home --shell /usr/sbin/nologin tessel-agent
fi

sudo install -d -m 0700 -o tessel-agent -g tessel-agent "$CONFIG_DIR"
sudo install -m 0644 "$REPO_ROOT/packaging/linux/tessel-agent.service" "$SERVICE_DEST"
sudo systemctl daemon-reload
sudo systemctl enable --now tessel-agent

echo "==> Pairing credentials:"
sudo -u tessel-agent "$BIN_DEST" status --config-dir "$CONFIG_DIR"
