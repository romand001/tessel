# Packaging script for Tessel (PowerShell 5.1 compatible).
# Builds portable .zip and Inno Setup installer (Tessel-Setup.exe) for Windows 10/11 (win-x64).

param(
    [switch]$FrameworkDependent,
    [string]$Configuration = "Release",
    [string]$Runtime = "win-x64",
    [string]$OutputDir = "",
    [string]$Version = "",
    [switch]$SkipInnoInstall
)

$ErrorActionPreference = "Stop"

function Resolve-AbsolutePath {
    param([string]$PathValue)
    if ([System.IO.Path]::IsPathRooted($PathValue)) {
        return [System.IO.Path]::GetFullPath($PathValue)
    }
    return [System.IO.Path]::GetFullPath((Join-Path (Get-Location).Path $PathValue))
}

function Find-IsccExecutable {
    $cmd = Get-Command "ISCC.exe" -ErrorAction SilentlyContinue
    if ($null -ne $cmd -and -not [string]::IsNullOrWhiteSpace($cmd.Source) -and (Test-Path $cmd.Source)) {
        return $cmd.Source
    }

    $candidates = @()
    if (-not [string]::IsNullOrWhiteSpace(${env:ProgramFiles(x86)})) {
        $candidates += (Join-Path ${env:ProgramFiles(x86)} "Inno Setup 6\ISCC.exe")
    }
    if (-not [string]::IsNullOrWhiteSpace(${env:ProgramFiles})) {
        $candidates += (Join-Path ${env:ProgramFiles} "Inno Setup 6\ISCC.exe")
    }
    if (-not [string]::IsNullOrWhiteSpace(${env:LOCALAPPDATA})) {
        $candidates += (Join-Path ${env:LOCALAPPDATA} "Programs\Inno Setup 6\ISCC.exe")
    }

    foreach ($candidate in $candidates) {
        if (Test-Path $candidate) {
            return $candidate
        }
    }

    return $null
}

$repoRoot = Split-Path -Parent $PSScriptRoot
$csprojPath = Join-Path $repoRoot "src\Tessel.App\Tessel.App.csproj"
$iconPath = Join-Path $repoRoot "src\Tessel.App\Assets\Tessel.ico"
$issPath = Join-Path $repoRoot "packaging\Tessel.iss"

if (-not (Test-Path $csprojPath)) {
    throw "Project file not found: $csprojPath"
}
if (-not (Test-Path $iconPath)) {
    throw "Required icon asset not found: $iconPath"
}
if (-not (Test-Path $issPath)) {
    throw "Inno Setup script not found: $issPath"
}

# Ensure dotnet SDK is visible even in shells started before installation
$dotnetDir = "C:\Program Files\dotnet"
if (($env:Path -notlike "*$dotnetDir*") -and (Test-Path $dotnetDir)) {
    $env:Path = "$dotnetDir;$env:Path"
}

if ([string]::IsNullOrWhiteSpace($Version)) {
    [xml]$csprojXml = Get-Content -Path $csprojPath -Raw
    foreach ($pg in $csprojXml.Project.PropertyGroup) {
        if ($null -ne $pg.Version -and -not [string]::IsNullOrWhiteSpace([string]$pg.Version)) {
            $Version = ([string]$pg.Version).Trim()
            break
        }
    }
    if ([string]::IsNullOrWhiteSpace($Version)) {
        $Version = "0.6.1"
    }
}

if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $outputDirFull = [System.IO.Path]::GetFullPath((Join-Path $repoRoot "dist"))
}
else {
    $outputDirFull = Resolve-AbsolutePath -PathValue $OutputDir
}

$stagingDirFull = [System.IO.Path]::GetFullPath((Join-Path $outputDirFull "_staging"))
$publishDirFull = [System.IO.Path]::GetFullPath((Join-Path $stagingDirFull "publish"))

$selfContainedFlag = "true"
$isFdFlag = 0
$modeLabel = "self-contained"
if ($FrameworkDependent) {
    $selfContainedFlag = "false"
    $isFdFlag = 1
    $modeLabel = "framework-dependent"
}

Write-Host "==> Packaging Tessel v$Version ($Runtime, $Configuration, $modeLabel)" -ForegroundColor Cyan
Write-Host "    OutputDir : $outputDirFull"

if (Test-Path $stagingDirFull) {
    Remove-Item -Path $stagingDirFull -Recurse -Force
}
New-Item -ItemType Directory -Path $outputDirFull -Force | Out-Null
New-Item -ItemType Directory -Path $publishDirFull -Force | Out-Null

try {
    # Step 1: Publish Tessel.App (enable Composite ReadyToRun for self-contained builds to eliminate cold JIT startup lag)
    Write-Host "==> Publishing Tessel.App..." -ForegroundColor Cyan
    $publishArgs = @(
        "publish", $csprojPath,
        "-c", $Configuration,
        "-r", $Runtime,
        "--self-contained", $selfContainedFlag,
        "-o", $publishDirFull,
        "/p:Version=$Version",
        "--nologo"
    )
    if (-not $FrameworkDependent) {
        $publishArgs += "/p:PublishReadyToRun=true"
        $publishArgs += "/p:PublishReadyToRunComposite=true"
    }
    & dotnet @publishArgs
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed with exit code $LASTEXITCODE."
    }

    $publishedExe = Join-Path $publishDirFull "Tessel.exe"
    if (-not (Test-Path $publishedExe)) {
        throw "Expected executable not found after publish: $publishedExe"
    }

    # Step 2: Create Tessel-Portable.zip with Tessel.exe at archive root
    $zipPath = Join-Path $outputDirFull "Tessel-Portable.zip"
    if (Test-Path $zipPath) {
        Remove-Item -Path $zipPath -Force
    }
    Write-Host "==> Creating portable archive: $zipPath" -ForegroundColor Cyan
    Compress-Archive -Path (Join-Path $publishDirFull "*") -DestinationPath $zipPath -Force

    # Step 3: Discover ISCC.exe or install via winget
    $isccPath = Find-IsccExecutable
    if ([string]::IsNullOrWhiteSpace($isccPath)) {
        if ($SkipInnoInstall) {
            throw "ISCC.exe (Inno Setup 6) was not found in PATH or standard directories, and -SkipInnoInstall was specified."
        }

        $wingetCmd = Get-Command "winget.exe" -ErrorAction SilentlyContinue
        if ($null -eq $wingetCmd) {
            throw "ISCC.exe was not found and winget.exe is unavailable to install JRSoftware.InnoSetup."
        }

        $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
        $principal = New-Object Security.Principal.WindowsPrincipal($identity)
        $isElevated = $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)

        $wingetArgs = @(
            "install",
            "--id", "JRSoftware.InnoSetup",
            "--exact",
            "--silent",
            "--accept-package-agreements",
            "--accept-source-agreements"
        )
        if (-not $isElevated) {
            $wingetArgs += @("--scope", "user")
        }

        Write-Host "==> ISCC.exe not found; installing JRSoftware.InnoSetup via winget..." -ForegroundColor Yellow
        & $wingetCmd.Source @wingetArgs
        if ($LASTEXITCODE -ne 0) {
            throw "winget install JRSoftware.InnoSetup failed with exit code $LASTEXITCODE."
        }

        $isccPath = Find-IsccExecutable
        if ([string]::IsNullOrWhiteSpace($isccPath)) {
            throw "JRSoftware.InnoSetup installation finished, but ISCC.exe still could not be located in standard paths."
        }
    }

    Write-Host "==> Using Inno Setup Compiler: $isccPath" -ForegroundColor Cyan

    # Step 4: Compile Inno Setup installer
    $setupExePath = Join-Path $outputDirFull "Tessel-Setup.exe"
    if (Test-Path $setupExePath) {
        Remove-Item -Path $setupExePath -Force
    }

    & $isccPath "/DAppVersion=$Version" "/DPublishDir=$publishDirFull" "/DOutputDir=$outputDirFull" "/DIsFrameworkDependent=$isFdFlag" $issPath
    if ($LASTEXITCODE -ne 0) {
        throw "ISCC.exe failed with exit code $LASTEXITCODE."
    }

    # Step 5: Verify outputs
    if (-not (Test-Path $setupExePath)) {
        throw "Expected installer was not created: $setupExePath"
    }
    if (-not (Test-Path $zipPath)) {
        throw "Expected portable archive was not created: $zipPath"
    }

    $setupInfo = Get-Item $setupExePath
    $zipInfo = Get-Item $zipPath
    if ($setupInfo.Length -le 0) {
        throw "Installer is empty: $setupExePath"
    }
    if ($zipInfo.Length -le 0) {
        throw "Portable archive is empty: $zipPath"
    }

    Write-Host ""
    Write-Host "==> Packaging complete ($modeLabel):" -ForegroundColor Green
    Write-Host ("    Installer : {0} ({1:N0} bytes / {2:N2} MB)" -f $setupInfo.FullName, $setupInfo.Length, ($setupInfo.Length / 1MB))
    Write-Host ("    Portable  : {0} ({1:N0} bytes / {2:N2} MB)" -f $zipInfo.FullName, $zipInfo.Length, ($zipInfo.Length / 1MB))
}
finally {
    if (Test-Path $stagingDirFull) {
        Remove-Item -Path $stagingDirFull -Recurse -Force -ErrorAction SilentlyContinue
    }
}
