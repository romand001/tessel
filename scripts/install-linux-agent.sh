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

if ! getent group tessel-agent >/dev/null 2>&1; then
  echo "==> Creating system group tessel-agent..."
  sudo groupadd --system tessel-agent
fi

if ! id -u tessel-agent >/dev/null 2>&1; then
  echo "==> Creating system user tessel-agent..."
  sudo useradd --system --gid tessel-agent --no-create-home --shell /usr/sbin/nologin tessel-agent
fi

sudo install -d -m 0700 -o tessel-agent -g tessel-agent "$CONFIG_DIR"
sudo install -m 0644 "$REPO_ROOT/packaging/linux/tessel-agent.service" "$SERVICE_DEST"

# Bootstrap TLS identity and pairing credentials before starting the daemon to avoid first-run file races
echo "==> Pairing credentials:"
if [[ "$(id -u)" -eq 0 ]]; then
  su -s /bin/sh tessel-agent -c "\"$BIN_DEST\" status --config-dir \"$CONFIG_DIR\""
elif sudo -n -u tessel-agent true 2>/dev/null; then
  sudo -u tessel-agent "$BIN_DEST" status --config-dir "$CONFIG_DIR"
else
  sudo su -s /bin/sh tessel-agent -c "\"$BIN_DEST\" status --config-dir \"$CONFIG_DIR\""
fi

sudo systemctl daemon-reload
sudo systemctl enable tessel-agent
sudo systemctl restart tessel-agent
