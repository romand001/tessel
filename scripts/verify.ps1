# Single deterministic verification harness for Tessel.
# Runs .NET build, unit tests, OpenSpec validation, and Spec Process Gate.

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
Push-Location $repoRoot

try {
    # Ensure dotnet SDK is visible even in shells started before installation
    $dotnetDir = "C:\Program Files\dotnet"
    if (($env:Path -notlike "*$dotnetDir*") -and (Test-Path $dotnetDir)) {
        $env:Path = "$dotnetDir;$env:Path"
    }

    # Step 1: Build and test .NET solution if it has registered projects
    $hasSolutionProjects = (Test-Path "Tessel.sln") -and ((Get-Content -Path "Tessel.sln" -Raw) -match '(?m)^Project\(')
    if ($hasSolutionProjects) {
        Write-Host "==> Building Tessel.sln..." -ForegroundColor Cyan
        dotnet build Tessel.sln --nologo -warnaserror
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

        Write-Host "==> Running unit tests..." -ForegroundColor Cyan
        dotnet test Tessel.sln --no-build --nologo
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    } else {
        Write-Host "==> Skipping dotnet build/test (Tessel.sln has no registered projects yet)" -ForegroundColor Yellow
    }

    # Step 2: Validate OpenSpec specs and active changes
    Write-Host "==> Validating OpenSpec artifacts..." -ForegroundColor Cyan
    $env:OPENSPEC_TELEMETRY = "0"
    npx.cmd -y @fission-ai/openspec validate --all --strict
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    # Step 3: Spec Process Gate (simulated-company governance checks)
    Write-Host "==> Checking Spec Process Gate..." -ForegroundColor Cyan
    if (-not (Test-Path "docs/SPEC_PROCESS.md")) {
        Write-Error "Spec Process Gate failed: docs/SPEC_PROCESS.md is missing."
        exit 1
    }

    if (Test-Path "openspec/changes") {
        $activeChanges = Get-ChildItem -Path "openspec/changes" -Directory | Where-Object { $_.Name -ne "archive" }
        foreach ($changeDir in $activeChanges) {
            $tasksPath = Join-Path $changeDir.FullName "tasks.md"
            if (Test-Path $tasksPath) {
                $tasksContent = Get-Content -Path $tasksPath -Raw
                if ($tasksContent -match "(?m)^\s*-\s*\[[xX]\]") {
                    $reviewPath = Join-Path "docs/spec-reviews" "$($changeDir.Name).md"
                    if (-not (Test-Path $reviewPath)) {
                        Write-Error "Spec Process Gate failed: active change '$($changeDir.Name)' has completed tasks but is missing '$reviewPath'."
                        exit 1
                    }
                }
            }
        }
    }

    $archiveRoot = "openspec/changes/archive"
    if (Test-Path $archiveRoot) {
        $archivedChanges = Get-ChildItem -Path $archiveRoot -Directory
        foreach ($archiveDir in $archivedChanges) {
            $changeName = $archiveDir.Name -replace '^\d{4}-\d{2}-\d{2}-', ''
            $reviewPath = Join-Path "docs/spec-reviews" "$changeName.md"
            if (-not (Test-Path $reviewPath)) {
                Write-Error "Spec Process Gate failed: archived change '$($archiveDir.Name)' is missing '$reviewPath'."
                exit 1
            }

            $reviewContent = Get-Content -Path $reviewPath -Raw
            if ($reviewContent -notmatch "(?m)^[\-\*\s]*\**Spec Review Status:\**\s*APPROVED\b") {
                Write-Error "Spec Process Gate failed: '$reviewPath' must record 'Spec Review Status: APPROVED'."
                exit 1
            }
            if ($reviewContent -notmatch "(?m)^[\-\*\s]*\**Verification Status:\**\s*PASSED\b") {
                Write-Error "Spec Process Gate failed: '$reviewPath' must record 'Verification Status: PASSED'."
                exit 1
            }
        }
    }

    Write-Host "==> Checking Version Parity Gate..." -ForegroundColor Cyan
    function Get-VersionMatch {
        param([string]$RelPath, [string]$Pattern)
        if (-not (Test-Path $RelPath)) {
            Write-Error "Version Parity Gate failed: missing '$RelPath'."
            exit 1
        }
        $raw = [System.IO.File]::ReadAllText((Resolve-Path $RelPath))
        $m = [regex]::Match($raw, $Pattern)
        if (-not $m.Success) {
            Write-Error "Version Parity Gate failed: pattern not found in '$RelPath'."
            exit 1
        }
        return $m.Groups[1].Value.Trim()
    }

    $canonicalVer = Get-VersionMatch "src/Tessel.App/Tessel.App.csproj" '<Version>([^<]+)</Version>'
    if ($canonicalVer -notmatch '^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$') {
        Write-Error "Version Parity Gate failed: '$canonicalVer' is not valid SemVer."
        exit 1
    }
    $expectedFileVer = "$(($canonicalVer -split '-')[0]).0"

    $versionChecks = @(
        @("src/Tessel.App/Tessel.App.csproj <FileVersion>", (Get-VersionMatch "src/Tessel.App/Tessel.App.csproj" '<FileVersion>([^<]+)</FileVersion>'), $expectedFileVer),
        @("src/Tessel.App/app.manifest", (Get-VersionMatch "src/Tessel.App/app.manifest" '<assemblyIdentity\s+version="([^"]+)"\s+name="Tessel\.App"\s*/>'), $expectedFileVer),
        @("src/Tessel.Linux.App/Tessel.Linux.App.csproj <Version>", (Get-VersionMatch "src/Tessel.Linux.App/Tessel.Linux.App.csproj" '<Version>([^<]+)</Version>'), $canonicalVer),
        @("src/Tessel.Linux.App/Tessel.Linux.App.csproj <FileVersion>", (Get-VersionMatch "src/Tessel.Linux.App/Tessel.Linux.App.csproj" '<FileVersion>([^<]+)</FileVersion>'), $expectedFileVer),
        @("src/Tessel.Agent/Tessel.Agent.csproj <Version>", (Get-VersionMatch "src/Tessel.Agent/Tessel.Agent.csproj" '<Version>([^<]+)</Version>'), $canonicalVer),
        @("src/Tessel.Agent/Tessel.Agent.csproj <FileVersion>", (Get-VersionMatch "src/Tessel.Agent/Tessel.Agent.csproj" '<FileVersion>([^<]+)</FileVersion>'), $expectedFileVer),
        @("src/Tessel.SensorService/Tessel.SensorService.csproj <Version>", (Get-VersionMatch "src/Tessel.SensorService/Tessel.SensorService.csproj" '<Version>([^<]+)</Version>'), $canonicalVer),
        @("src/Tessel.SensorService/Tessel.SensorService.csproj <FileVersion>", (Get-VersionMatch "src/Tessel.SensorService/Tessel.SensorService.csproj" '<FileVersion>([^<]+)</FileVersion>'), $expectedFileVer),
        @("src/Tessel.Core/RemoteAgentDeployer.cs", (Get-VersionMatch "src/Tessel.Core/RemoteAgentDeployer.cs" 'public const string DefaultAppVersion = "([^"]+)";'), $canonicalVer),
        @("macos/Sources/TesselCore/RemoteAgentDeployer.swift", (Get-VersionMatch "macos/Sources/TesselCore/RemoteAgentDeployer.swift" 'public static let defaultAppVersion = "([^"]+)"'), $canonicalVer),
        @("agent/linux/Cargo.toml", (Get-VersionMatch "agent/linux/Cargo.toml" '(?m)^\[package\]\r?\nname = "tessel-agent"\r?\nversion = "([^"]+)"'), $canonicalVer),
        @("agent/linux/Cargo.lock", (Get-VersionMatch "agent/linux/Cargo.lock" '(?m)^\[\[package\]\]\r?\nname = "tessel-agent"\r?\nversion = "([^"]+)"'), $canonicalVer),
        @("packaging/Tessel.iss", (Get-VersionMatch "packaging/Tessel.iss" '#define AppVersion "([^"]+)"'), $canonicalVer),
        @("scripts/package.ps1", (Get-VersionMatch "scripts/package.ps1" '\$Version = "([^"]+)"'), $canonicalVer),
        @("scripts/package-macos.sh", (Get-VersionMatch "scripts/package-macos.sh" 'VERSION="\$\{VERSION:-([^}]+)\}"'), $canonicalVer),
        @("scripts/package-linux.sh", (Get-VersionMatch "scripts/package-linux.sh" 'VERSION="\$\{VERSION:-([^}]+)\}"'), $canonicalVer),
        @(".github/workflows/release.yml", (Get-VersionMatch ".github/workflows/release.yml" 'RAW_VERSION="\$\{RAW_VERSION:-([^}]+)\}"'), $canonicalVer)
    )

    $versionMismatches = @()
    foreach ($chk in $versionChecks) {
        if ($chk[1] -ne $chk[2]) {
            $versionMismatches += "  - $($chk[0]): found '$($chk[1])', expected '$($chk[2])'"
        }
    }
    if ($versionMismatches.Count -gt 0) {
        Write-Error ("Version Parity Gate failed (canonical version is $canonicalVer). Run scripts/bump-version.ps1 ${canonicalVer}:`n" + ($versionMismatches -join "`n"))
        exit 1
    }

    $changelogRaw = [System.IO.File]::ReadAllText((Resolve-Path "CHANGELOG.md"))
    if ($changelogRaw -notmatch '(?m)^## \[Unreleased\]') {
        Write-Error "Version Parity Gate failed: CHANGELOG.md is missing '## [Unreleased]'."
        exit 1
    }
    $escapedVer = [regex]::Escape($canonicalVer)
    if ($changelogRaw -notmatch "(?m)^## \[$escapedVer\]") {
        Write-Error "Version Parity Gate failed: CHANGELOG.md is missing a '## [$canonicalVer]' section."
        exit 1
    }
    Write-Host "==> Version Parity Gate passed (v$canonicalVer synchronized across all 14 manifests & CHANGELOG.md)." -ForegroundColor Green

    Write-Host "==> All verification checks passed." -ForegroundColor Green
}
finally {
    Pop-Location
}
