#!/usr/bin/env bash
set -euo pipefail

# Deterministic Linux verification harness for Tessel (Desktop Host + Core Conformance + OpenSpec + Linux Agent).
# Runs without root privileges or an X11/Wayland display server (uses Avalonia.Headless.XUnit).

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
SKIP_AGENT=false

while [[ $# -gt 0 ]]; do
  case "$1" in
    --skip-agent)
      SKIP_AGENT=true
      shift
      ;;
    *)
      echo "Unknown option: $1" >&2
      exit 2
      ;;
  esac
done

# Ensure user-installed .NET and Rust toolchains are visible in non-login shells
if [[ -d "$HOME/.dotnet" && ":$PATH:" != *":$HOME/.dotnet:"* ]]; then
  export PATH="$HOME/.dotnet:$PATH"
fi
if [[ -d "$HOME/.cargo/bin" && ":$PATH:" != *":$HOME/.cargo/bin:"* ]]; then
  export PATH="$HOME/.cargo/bin:$PATH"
fi

cd "$REPO_ROOT"

echo "==> Building Linux desktop, telemetry, shared ViewModels, and test projects (-warnaserror)..."
dotnet build src/Tessel.Core/Tessel.Core.csproj --nologo -warnaserror
dotnet build src/Tessel.App.Shared/Tessel.App.Shared.csproj --nologo -warnaserror
dotnet build src/Tessel.Linux.Telemetry/Tessel.Linux.Telemetry.csproj --nologo -warnaserror
dotnet build src/Tessel.Linux.App/Tessel.Linux.App.csproj --nologo -warnaserror
dotnet build tests/Tessel.Core.Tests/Tessel.Core.Tests.csproj --nologo -warnaserror
dotnet build tests/Tessel.Linux.Tests/Tessel.Linux.Tests.csproj --nologo -warnaserror

echo "==> Running Tessel.Core.Tests (domain + shared conformance + TLS loopback)..."
dotnet test tests/Tessel.Core.Tests/Tessel.Core.Tests.csproj --no-build --nologo

echo "==> Running Tessel.Linux.Tests (Avalonia Headless UI + synthetic & live /proc telemetry + services)..."
dotnet test tests/Tessel.Linux.Tests/Tessel.Linux.Tests.csproj --no-build --nologo

echo "==> Validating OpenSpec artifacts..."
OPENSPEC_TELEMETRY=0 npx -y @fission-ai/openspec validate --all --strict

echo "==> Checking Spec Process Gate..."
if [[ ! -f "docs/SPEC_PROCESS.md" ]]; then
  echo "Spec Process Gate failed: docs/SPEC_PROCESS.md is missing." >&2
  exit 1
fi

if [[ -d "openspec/changes" ]]; then
  for change_dir in openspec/changes/*/; do
    [[ -d "$change_dir" ]] || continue
    change_name="$(basename "$change_dir")"
    [[ "$change_name" == "archive" ]] && continue
    tasks_file="$change_dir/tasks.md"
    if [[ -f "$tasks_file" ]] && grep -qE '^\s*-\s*\[[xX]\]' "$tasks_file"; then
      review_file="docs/spec-reviews/${change_name}.md"
      if [[ ! -f "$review_file" ]]; then
        echo "Spec Process Gate failed: active change '$change_name' has completed tasks but is missing '$review_file'." >&2
        exit 1
      fi
    fi
  done
fi

if [[ -d "openspec/changes/archive" ]]; then
  for archive_dir in openspec/changes/archive/*/; do
    [[ -d "$archive_dir" ]] || continue
    raw_name="$(basename "$archive_dir")"
    change_name="$(echo "$raw_name" | sed -E 's/^[0-9]{4}-[0-9]{2}-[0-9]{2}-//')"
    review_file="docs/spec-reviews/${change_name}.md"
    if [[ ! -f "$review_file" ]]; then
      echo "Spec Process Gate failed: archived change '$raw_name' is missing '$review_file'." >&2
      exit 1
    fi
    if ! grep -qE '^[-*[:space:]]*\**Spec Review Status:\**[[:space:]]*APPROVED\b' "$review_file"; then
      echo "Spec Process Gate failed: '$review_file' must record 'Spec Review Status: APPROVED'." >&2
      exit 1
    fi
    if ! grep -qE '^[-*[:space:]]*\**Verification Status:\**[[:space:]]*PASSED\b' "$review_file"; then
      echo "Spec Process Gate failed: '$review_file' must record 'Verification Status: PASSED'." >&2
      exit 1
    fi
  done
fi

echo "==> Checking Version Parity Gate..."
bash "$REPO_ROOT/scripts/check-version-parity.sh"

if [[ "$SKIP_AGENT" == "false" ]]; then
  echo "==> Running Linux headless agent verification harness..."
  bash "$REPO_ROOT/scripts/verify-linux-agent.sh"
fi

echo "==> All Linux verification checks passed."
