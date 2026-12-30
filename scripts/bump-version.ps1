<#
.SYNOPSIS
Bumps the Tessel SemVer version across all Windows, macOS, Linux, and agent manifests and promotes CHANGELOG.md.

.EXAMPLE
powershell -ExecutionPolicy Bypass -File scripts/bump-version.ps1 patch
powershell -ExecutionPolicy Bypass -File scripts/bump-version.ps1 minor
powershell -ExecutionPolicy Bypass -File scripts/bump-version.ps1 0.7.0
#>
param(
    [Parameter(Mandatory = $true, Position = 0)]
    [string]$Target,

    [switch]$SkipChangelog
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
Push-Location $repoRoot

try {
    # Read the current canonical version from Tessel.App.csproj
    $appCsproj = Resolve-Path "src/Tessel.App/Tessel.App.csproj"
    $csprojRaw = [System.IO.File]::ReadAllText($appCsproj)
    if ($csprojRaw -notmatch '<Version>([^<]+)</Version>') {
        throw "Could not find <Version> in src/Tessel.App/Tessel.App.csproj"
    }
    $currentVersion = $Matches[1].Trim()

    # Resolve target SemVer (supports patch, minor, major, or explicit X.Y.Z[-prerelease])
    $cleanTarget = $Target.Trim().TrimStart('v', 'V')
    if ($cleanTarget -in @("patch", "minor", "major")) {
        if ($currentVersion -notmatch '^(\d+)\.(\d+)\.(\d+)') {
            throw "Current version '$currentVersion' is not valid SemVer."
        }
        $maj = [int]$Matches[1]
        $min = [int]$Matches[2]
        $pat = [int]$Matches[3]
        switch ($cleanTarget) {
            "major" { $newVersion = "$($maj + 1).0.0" }
            "minor" { $newVersion = "$maj.$($min + 1).0" }
            "patch" { $newVersion = "$maj.$min.$($pat + 1)" }
        }
    } else {
        $newVersion = $cleanTarget
    }

    if ($newVersion -notmatch '^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$') {
        throw "Invalid SemVer '$newVersion' (expected X.Y.Z or X.Y.Z-prerelease)."
    }

    $numericBase = ($newVersion -split '-')[0]
    $fileVersion = "$numericBase.0"
    Write-Host "==> Bumping Tessel version: $currentVersion -> $newVersion (FileVersion $fileVersion)" -ForegroundColor Cyan

    # Helper to replace a regex pattern in a UTF-8 file while preserving existing line endings
    function Update-VersionFile {
        param([string]$RelPath, [string]$Pattern, [string]$Replacement)
        $fullPath = Resolve-Path $RelPath
        $raw = [System.IO.File]::ReadAllText($fullPath)
        $updated = [regex]::Replace($raw, $Pattern, $Replacement)
        if ($updated -eq $raw -and $currentVersion -ne $newVersion) {
            throw "Pattern did not match in '$RelPath': $Pattern"
        }
        [System.IO.File]::WriteAllText($fullPath, $updated, (New-Object System.Text.UTF8Encoding($false)))
    }

    # Update .NET project manifests
    foreach ($csproj in @(
        "src/Tessel.App/Tessel.App.csproj",
        "src/Tessel.Linux.App/Tessel.Linux.App.csproj",
        "src/Tessel.Agent/Tessel.Agent.csproj",
        "src/Tessel.SensorService/Tessel.SensorService.csproj"
    )) {
        Update-VersionFile $csproj '<Version>[^<]+</Version>' "<Version>$newVersion</Version>"
        Update-VersionFile $csproj '<FileVersion>[^<]+</FileVersion>' "<FileVersion>$fileVersion</FileVersion>"
    }

    # Update Windows manifest, C#/Swift default versions, Rust agent manifests, Inno Setup, and script defaults
    Update-VersionFile "src/Tessel.App/app.manifest" '(<assemblyIdentity\s+version=")[^"]+("\s+name="Tessel\.App"\s*/>)' "`${1}$fileVersion`${2}"
    Update-VersionFile "src/Tessel.Core/RemoteAgentDeployer.cs" '(public const string DefaultAppVersion = ")[^"]+(";)' "`${1}$newVersion`${2}"
    Update-VersionFile "macos/Sources/TesselCore/RemoteAgentDeployer.swift" '(public static let defaultAppVersion = ")[^"]+(")' "`${1}$newVersion`${2}"
    Update-VersionFile "agent/linux/Cargo.toml" '(?m)^(\[package\]\r?\nname = "tessel-agent"\r?\nversion = ")[^"]+(")' "`${1}$newVersion`${2}"
    Update-VersionFile "agent/linux/Cargo.lock" '(?m)^(\[\[package\]\]\r?\nname = "tessel-agent"\r?\nversion = ")[^"]+(")' "`${1}$newVersion`${2}"
    Update-VersionFile "packaging/Tessel.iss" '(#define AppVersion ")[^"]+(")' "`${1}$newVersion`${2}"
    Update-VersionFile "scripts/package.ps1" '(\$Version = ")[^"]+(")' "`${1}$newVersion`${2}"
    Update-VersionFile "scripts/package-macos.sh" '(VERSION="\$\{VERSION:-)[^}]+(\}")' "`${1}$newVersion`${2}"
    Update-VersionFile "scripts/package-linux.sh" '(VERSION="\$\{VERSION:-)[^}]+(\}")' "`${1}$newVersion`${2}"
    Update-VersionFile ".github/workflows/release.yml" '(RAW_VERSION="\$\{RAW_VERSION:-)[^}]+(\}")' "`${1}$newVersion`${2}"

    # Promote ## [Unreleased] entries into ## [newVersion] - YYYY-MM-DD in CHANGELOG.md
    if (-not $SkipChangelog) {
        $changelogPath = Resolve-Path "CHANGELOG.md"
        $changelogRaw = [System.IO.File]::ReadAllText($changelogPath)
        $escapedVer = [regex]::Escape($newVersion)
        if ($changelogRaw -notmatch "(?m)^## \[$escapedVer\]") {
            $today = (Get-Date).ToString("yyyy-MM-dd")
            $eol = if ($changelogRaw.Contains("`r`n")) { "`r`n" } else { "`n" }
            $header = "## [Unreleased]$eol$eol## [$newVersion] - $today"
            $updatedChangelog = [regex]::Replace(
                $changelogRaw,
                '(?m)^## \[Unreleased\]',
                [System.Text.RegularExpressions.MatchEvaluator]{ param($m) $header },
                1
            )
            [System.IO.File]::WriteAllText($changelogPath, $updatedChangelog, (New-Object System.Text.UTF8Encoding($false)))
            Write-Host "==> Promoted CHANGELOG.md section: ## [$newVersion] - $today" -ForegroundColor Green
        }
    }

    Write-Host "==> Version bump complete ($newVersion). Review CHANGELOG.md, run verify, commit, and tag v$newVersion." -ForegroundColor Green
}
finally {
    Pop-Location
}
