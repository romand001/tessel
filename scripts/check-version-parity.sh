#!/usr/bin/env bash
set -euo pipefail

# Verifies strict SemVer parity across all Windows, macOS, Linux, and agent manifests plus CHANGELOG.md.

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$REPO_ROOT"

python3 - <<'PY'
import pathlib
import re
import sys

def extract(rel_path: str, pattern: str, flags: int = 0) -> str:
    p = pathlib.Path(rel_path)
    if not p.is_file():
        sys.exit(f"Version Parity Gate failed: missing '{rel_path}'.")
    raw = p.read_text(encoding="utf-8")
    m = re.search(pattern, raw, flags)
    if not m:
        sys.exit(f"Version Parity Gate failed: pattern not found in '{rel_path}'.")
    return m.group(1).strip()

# Resolve canonical SemVer from src/Tessel.App/Tessel.App.csproj
canonical = extract("src/Tessel.App/Tessel.App.csproj", r"<Version>([^<]+)</Version>")
if not re.match(r"^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$", canonical):
    sys.exit(f"Version Parity Gate failed: '{canonical}' is not valid SemVer.")
expected_file_ver = f"{canonical.split('-')[0]}.0"

checks = [
    ("src/Tessel.App/Tessel.App.csproj <FileVersion>", extract("src/Tessel.App/Tessel.App.csproj", r"<FileVersion>([^<]+)</FileVersion>"), expected_file_ver),
    ("src/Tessel.App/app.manifest", extract("src/Tessel.App/app.manifest", r'<assemblyIdentity\s+version="([^"]+)"\s+name="Tessel\.App"\s*/>'), expected_file_ver),
    ("src/Tessel.Linux.App/Tessel.Linux.App.csproj <Version>", extract("src/Tessel.Linux.App/Tessel.Linux.App.csproj", r"<Version>([^<]+)</Version>"), canonical),
    ("src/Tessel.Linux.App/Tessel.Linux.App.csproj <FileVersion>", extract("src/Tessel.Linux.App/Tessel.Linux.App.csproj", r"<FileVersion>([^<]+)</FileVersion>"), expected_file_ver),
    ("src/Tessel.Agent/Tessel.Agent.csproj <Version>", extract("src/Tessel.Agent/Tessel.Agent.csproj", r"<Version>([^<]+)</Version>"), canonical),
    ("src/Tessel.Agent/Tessel.Agent.csproj <FileVersion>", extract("src/Tessel.Agent/Tessel.Agent.csproj", r"<FileVersion>([^<]+)</FileVersion>"), expected_file_ver),
    ("src/Tessel.SensorService/Tessel.SensorService.csproj <Version>", extract("src/Tessel.SensorService/Tessel.SensorService.csproj", r"<Version>([^<]+)</Version>"), canonical),
    ("src/Tessel.SensorService/Tessel.SensorService.csproj <FileVersion>", extract("src/Tessel.SensorService/Tessel.SensorService.csproj", r"<FileVersion>([^<]+)</FileVersion>"), expected_file_ver),
    ("src/Tessel.Core/RemoteAgentDeployer.cs", extract("src/Tessel.Core/RemoteAgentDeployer.cs", r'public const string DefaultAppVersion = "([^"]+)";'), canonical),
    ("macos/Sources/TesselCore/RemoteAgentDeployer.swift", extract("macos/Sources/TesselCore/RemoteAgentDeployer.swift", r'public static let defaultAppVersion = "([^"]+)"'), canonical),
    ("agent/linux/Cargo.toml", extract("agent/linux/Cargo.toml", r'^\[package\]\r?\nname = "tessel-agent"\r?\nversion = "([^"]+)"', re.MULTILINE), canonical),
    ("agent/linux/Cargo.lock", extract("agent/linux/Cargo.lock", r'^\[\[package\]\]\r?\nname = "tessel-agent"\r?\nversion = "([^"]+)"', re.MULTILINE), canonical),
    ("packaging/Tessel.iss", extract("packaging/Tessel.iss", r'#define AppVersion "([^"]+)"'), canonical),
    ("scripts/package.ps1", extract("scripts/package.ps1", r'\$Version = "([^"]+)"'), canonical),
    ("scripts/package-macos.sh", extract("scripts/package-macos.sh", r'VERSION="\$\{VERSION:-([^}]+)\}"'), canonical),
    ("scripts/package-linux.sh", extract("scripts/package-linux.sh", r'VERSION="\$\{VERSION:-([^}]+)\}"'), canonical),
    (".github/workflows/release.yml", extract(".github/workflows/release.yml", r'RAW_VERSION="\$\{RAW_VERSION:-([^}]+)\}"'), canonical),
]

mismatches = [f"  - {label}: found '{actual}', expected '{expected}'" for label, actual, expected in checks if actual != expected]
if mismatches:
    sys.exit(
        f"Version Parity Gate failed (canonical version is {canonical}). Run scripts/bump-version.sh {canonical}:\n"
        + "\n".join(mismatches)
    )

# Verify CHANGELOG.md has both ## [Unreleased] and a heading for the canonical version
changelog = pathlib.Path("CHANGELOG.md").read_text(encoding="utf-8")
if not re.search(r"^## \[Unreleased\]", changelog, re.MULTILINE):
    sys.exit("Version Parity Gate failed: CHANGELOG.md is missing '## [Unreleased]'.")
if not re.search(rf"^## \[{re.escape(canonical)}\]", changelog, re.MULTILINE):
    sys.exit(f"Version Parity Gate failed: CHANGELOG.md is missing a '## [{canonical}]' section.")

print(f"==> Version Parity Gate passed (v{canonical} synchronized across all 14 manifests & CHANGELOG.md).")
PY
