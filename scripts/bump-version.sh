#!/usr/bin/env bash
set -euo pipefail

# Bumps the Tessel SemVer version across all Windows, macOS, Linux, and agent manifests and promotes CHANGELOG.md.
# Usage: bash scripts/bump-version.sh <patch|minor|major|X.Y.Z[-prerelease]> [--skip-changelog]

if [[ $# -lt 1 ]]; then
  echo "Usage: bash scripts/bump-version.sh <patch|minor|major|X.Y.Z[-prerelease]> [--skip-changelog]" >&2
  exit 2
fi

TARGET="$1"
SKIP_CHANGELOG="false"
if [[ "${2:-}" == "--skip-changelog" ]]; then
  SKIP_CHANGELOG="true"
fi

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$REPO_ROOT"

python3 - "$TARGET" "$SKIP_CHANGELOG" <<'PY'
import datetime
import pathlib
import re
import sys

target = sys.argv[1].strip().lstrip("vV")
skip_changelog = sys.argv[2] == "true"

# Read canonical current version from Tessel.App.csproj
app_csproj = pathlib.Path("src/Tessel.App/Tessel.App.csproj").read_text(encoding="utf-8")
m = re.search(r"<Version>([^<]+)</Version>", app_csproj)
if not m:
    sys.exit("Could not find <Version> in src/Tessel.App/Tessel.App.csproj")
current = m.group(1).strip()

if target in ("patch", "minor", "major"):
    cm = re.match(r"^(\d+)\.(\d+)\.(\d+)", current)
    if not cm:
        sys.exit(f"Current version '{current}' is not valid SemVer.")
    maj, min_, pat = map(int, cm.groups())
    if target == "major":
        new_ver = f"{maj + 1}.0.0"
    elif target == "minor":
        new_ver = f"{maj}.{min_ + 1}.0"
    else:
        new_ver = f"{maj}.{min_}.{pat + 1}"
else:
    new_ver = target

if not re.match(r"^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$", new_ver):
    sys.exit(f"Invalid SemVer '{new_ver}' (expected X.Y.Z or X.Y.Z-prerelease).")

file_ver = f"{new_ver.split('-')[0]}.0"
print(f"==> Bumping Tessel version: {current} -> {new_ver} (FileVersion {file_ver})")

def replace_in_file(rel_path: str, pattern: str, replacement: str, flags: int = 0) -> None:
    p = pathlib.Path(rel_path)
    raw = p.read_text(encoding="utf-8")
    updated, count = re.subn(pattern, replacement, raw, flags=flags)
    if count == 0:
        sys.exit(f"Pattern did not match in '{rel_path}': {pattern}")
    p.write_text(updated, encoding="utf-8", newline="")

for csproj in (
    "src/Tessel.App/Tessel.App.csproj",
    "src/Tessel.Linux.App/Tessel.Linux.App.csproj",
    "src/Tessel.Agent/Tessel.Agent.csproj",
    "src/Tessel.SensorService/Tessel.SensorService.csproj",
):
    replace_in_file(csproj, r"<Version>[^<]+</Version>", f"<Version>{new_ver}</Version>")
    replace_in_file(csproj, r"<FileVersion>[^<]+</FileVersion>", f"<FileVersion>{file_ver}</FileVersion>")

replace_in_file("src/Tessel.App/app.manifest", r'(<assemblyIdentity\s+version=")[^"]+("\s+name="Tessel\.App"\s*/>)', rf"\g<1>{file_ver}\g<2>")
replace_in_file("src/Tessel.Core/RemoteAgentDeployer.cs", r'(public const string DefaultAppVersion = ")[^"]+(";)', rf"\g<1>{new_ver}\g<2>")
replace_in_file("macos/Sources/TesselCore/RemoteAgentDeployer.swift", r'(public static let defaultAppVersion = ")[^"]+(")', rf"\g<1>{new_ver}\g<2>")
replace_in_file("agent/linux/Cargo.toml", r'^(\[package\]\r?\nname = "tessel-agent"\r?\nversion = ")[^"]+(")', rf"\g<1>{new_ver}\g<2>", re.MULTILINE)
replace_in_file("agent/linux/Cargo.lock", r'^(\[\[package\]\]\r?\nname = "tessel-agent"\r?\nversion = ")[^"]+(")', rf"\g<1>{new_ver}\g<2>", re.MULTILINE)
replace_in_file("packaging/Tessel.iss", r'(#define AppVersion ")[^"]+(")', rf"\g<1>{new_ver}\g<2>")
replace_in_file("scripts/package.ps1", r'(\$Version = ")[^"]+(")', rf"\g<1>{new_ver}\g<2>")
replace_in_file("scripts/package-macos.sh", r'(VERSION="\$\{VERSION:-)[^}]+(\}")', rf"\g<1>{new_ver}\g<2>")
replace_in_file("scripts/package-linux.sh", r'(VERSION="\$\{VERSION:-)[^}]+(\}")', rf"\g<1>{new_ver}\g<2>")
replace_in_file(".github/workflows/release.yml", r'(RAW_VERSION="\$\{RAW_VERSION:-)[^}]+(\}")', rf"\g<1>{new_ver}\g<2>")

if not skip_changelog:
    cl = pathlib.Path("CHANGELOG.md")
    raw = cl.read_text(encoding="utf-8")
    if not re.search(rf"^## \[{re.escape(new_ver)}\]", raw, re.MULTILINE):
        today = datetime.date.today().isoformat()
        eol = "\r\n" if "\r\n" in raw else "\n"
        updated = re.sub(
            r"^## \[Unreleased\]",
            f"## [Unreleased]{eol}{eol}## [{new_ver}] - {today}",
            raw,
            count=1,
            flags=re.MULTILINE,
        )
        cl.write_text(updated, encoding="utf-8", newline="")
        print(f"==> Promoted CHANGELOG.md section: ## [{new_ver}] - {today}")

print(f"==> Version bump complete ({new_ver}). Review CHANGELOG.md, run verify, commit, and tag v{new_ver}.")
PY
