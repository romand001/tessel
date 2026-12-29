#!/usr/bin/env bash
set -euo pipefail

# Deterministic Linux headless agent verification harness for Tessel.
# Enforces zero Rust compiler warnings, shared remote-protocol.json conformance,
# async TLS 1.3 loopback + TOFU pinning + read-only enforcement + live /proc smoke.

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
AGENT_DIR="$REPO_ROOT/agent/linux"

echo "==> Verifying shared remote-protocol conformance fixture..."
test -f "$REPO_ROOT/shared/conformance-tests/remote-protocol.json"

echo "==> Running cargo test with -D warnings (conformance + TLS loopback + Linux /proc smoke)..."
RUSTFLAGS="-D warnings" cargo test --manifest-path "$AGENT_DIR/Cargo.toml" --all-targets

echo "==> Building release binary with -D warnings..."
RUSTFLAGS="-D warnings" cargo build --manifest-path "$AGENT_DIR/Cargo.toml" --release

echo "==> All Linux agent verification checks passed."
