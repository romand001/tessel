# Packaging script for Tessel (PowerShell 5.1 compatible).
# Default: builds framework-dependent Inno Setup installer (Tessel-Setup.exe, ~5-15 MB using Microsoft-signed
# .NET 10 Desktop Runtime) and self-contained portable archive (Tessel-Portable.zip), both sharing Tessel.exe +
# Tessel.SensorService.exe with Per-Assembly ReadyToRun and zero WinRT/WinForms/debugger bloat.

param(
    [switch]$FrameworkDependent,
    [switch]$SelfContainedInstaller,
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

function Publish-TesselBundle {
    param(
        [string]$AppCsproj,
        [string]$ServiceCsproj,
        [string]$TargetDir,
        [bool]$SelfContained,
        [string]$Config,
        [string]$Rid,
        [string]$Ver
    )

    if (Test-Path $TargetDir) {
        Remove-Item -Path $TargetDir -Recurse -Force
    }
    New-Item -ItemType Directory -Path $TargetDir -Force | Out-Null

    $scFlag = if ($SelfContained) { "true" } else { "false" }
    $label = if ($SelfContained) { "self-contained" } else { "framework-dependent" }
    Write-Host "==> Publishing Tessel.App + Tessel.SensorService ($label, Per-Assembly R2R)..." -ForegroundColor Cyan

    # Publish Tessel.SensorService first and Tessel.App second into one shared output folder so runtime & telemetry DLLs are shared and Tessel.App's WPF R2R bindings stay intact
    foreach ($proj in @($ServiceCsproj, $AppCsproj)) {
        $publishArgs = @(
            "publish", $proj,
            "-c", $Config,
            "-r", $Rid,
            "--self-contained", $scFlag,
            "-o", $TargetDir,
            "/p:Version=$Ver",
            "/p:PublishReadyToRun=true",
            "/p:DebuggerSupport=false",
            "/p:DebugType=none",
            "/p:DebugSymbols=false",
            "--nologo"
        )
        & dotnet @publishArgs
        if ($LASTEXITCODE -ne 0) {
            throw "dotnet publish failed for '$proj' ($label) with exit code $LASTEXITCODE."
        }
    }

    # Verify required executables exist and zero dead WinRT/WinForms assemblies leaked into the payload
    foreach ($reqExe in @("Tessel.exe", "Tessel.SensorService.exe")) {
        $exePath = Join-Path $TargetDir $reqExe
        if (-not (Test-Path $exePath)) {
            throw "Expected executable not found after publish: $exePath"
        }
    }

    $forbidden = Get-ChildItem -Path $TargetDir -Recurse -File | Where-Object {
        $_.Name -match '^(Microsoft\.Windows\.SDK\.NET|WinRT\.Runtime|System\.Windows\.Forms).*\.dll$'
    }
    if ($forbidden.Count -gt 0) {
        $names = ($forbidden | Select-Object -ExpandProperty Name) -join ", "
        throw "Windows binary hygiene check failed ($label): forbidden WinRT/WinForms assemblies found: $names"
    }
}

$repoRoot = Split-Path -Parent $PSScriptRoot
$csprojPath = Join-Path $repoRoot "src\Tessel.App\Tessel.App.csproj"
$serviceCsprojPath = Join-Path $repoRoot "src\Tessel.SensorService\Tessel.SensorService.csproj"
$iconPath = Join-Path $repoRoot "src\Tessel.App\Assets\Tessel.ico"
$issPath = Join-Path $repoRoot "packaging\Tessel.iss"

foreach ($required in @($csprojPath, $serviceCsprojPath, $iconPath, $issPath)) {
    if (-not (Test-Path $required)) {
        throw "Required file not found: $required"
    }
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
        $Version = "0.7.1"
    }
}

if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $outputDirFull = [System.IO.Path]::GetFullPath((Join-Path $repoRoot "dist"))
}
else {
    $outputDirFull = Resolve-AbsolutePath -PathValue $OutputDir
}

$stagingDirFull = [System.IO.Path]::GetFullPath((Join-Path $outputDirFull "_staging"))
$installerPublishDir = [System.IO.Path]::GetFullPath((Join-Path $stagingDirFull "publish-installer"))
$portablePublishDir = [System.IO.Path]::GetFullPath((Join-Path $stagingDirFull "publish-portable"))

# Determine installer and portable runtime modes:
# Default: framework-dependent installer + self-contained portable zip.
# -FrameworkDependent: both framework-dependent.
# -SelfContainedInstaller: both self-contained.
$installerSelfContained = $false
$portableSelfContained = $true
if ($SelfContainedInstaller) {
    $installerSelfContained = $true
    $portableSelfContained = $true
}
elseif ($FrameworkDependent) {
    $installerSelfContained = $false
    $portableSelfContained = $false
}

$isFdInstallerFlag = if ($installerSelfContained) { 0 } else { 1 }
$modeSummary = "installer=$(if ($installerSelfContained) { 'self-contained' } else { 'framework-dependent' }), portable=$(if ($portableSelfContained) { 'self-contained' } else { 'framework-dependent' })"

Write-Host "==> Packaging Tessel v$Version ($Runtime, $Configuration, $modeSummary)" -ForegroundColor Cyan
Write-Host "    OutputDir : $outputDirFull"

if (Test-Path $stagingDirFull) {
    Remove-Item -Path $stagingDirFull -Recurse -Force
}
New-Item -ItemType Directory -Path $outputDirFull -Force | Out-Null
New-Item -ItemType Directory -Path $stagingDirFull -Force | Out-Null

try {
    # Step 1: Publish installer bundle (and reuse when portable shares the same runtime mode)
    Publish-TesselBundle -AppCsproj $csprojPath -ServiceCsproj $serviceCsprojPath -TargetDir $installerPublishDir -SelfContained $installerSelfContained -Config $Configuration -Rid $Runtime -Ver $Version

    if ($portableSelfContained -eq $installerSelfContained) {
        $portableSourceDir = $installerPublishDir
    }
    else {
        Publish-TesselBundle -AppCsproj $csprojPath -ServiceCsproj $serviceCsprojPath -TargetDir $portablePublishDir -SelfContained $portableSelfContained -Config $Configuration -Rid $Runtime -Ver $Version
        $portableSourceDir = $portablePublishDir
    }

    # Step 2: Create Tessel-Portable.zip with Tessel.exe & Tessel.SensorService.exe at archive root
    $zipPath = Join-Path $outputDirFull "Tessel-Portable.zip"
    if (Test-Path $zipPath) {
        Remove-Item -Path $zipPath -Force
    }
    Write-Host "==> Creating portable archive: $zipPath" -ForegroundColor Cyan
    Compress-Archive -Path (Join-Path $portableSourceDir "*") -DestinationPath $zipPath -Force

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

    & $isccPath "/DAppVersion=$Version" "/DPublishDir=$installerPublishDir" "/DOutputDir=$outputDirFull" "/DIsFrameworkDependent=$isFdInstallerFlag" $issPath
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
    Write-Host "==> Packaging complete ($modeSummary):" -ForegroundColor Green
    Write-Host ("    Installer : {0} ({1:N0} bytes / {2:N2} MB)" -f $setupInfo.FullName, $setupInfo.Length, ($setupInfo.Length / 1MB))
    Write-Host ("    Portable  : {0} ({1:N0} bytes / {2:N2} MB)" -f $zipInfo.FullName, $zipInfo.Length, ($zipInfo.Length / 1MB))
}
finally {
    if (Test-Path $stagingDirFull) {
        Remove-Item -Path $stagingDirFull -Recurse -Force -ErrorAction SilentlyContinue
    }
}
