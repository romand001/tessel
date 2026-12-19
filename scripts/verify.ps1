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

    Write-Host "==> All verification checks passed." -ForegroundColor Green
}
finally {
    Pop-Location
}
