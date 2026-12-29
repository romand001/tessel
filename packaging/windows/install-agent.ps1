# Installs Tessel Headless Agent as an elevated startup Scheduled Task on Windows 10/11.
param(
    [int]$Port = 7483,
    [string]$InstallDir = "$env:ProgramFiles\TesselAgent",
    [string]$ConfigDir = "$env:ProgramData\TesselAgent"
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)

Write-Host "==> Publishing Tessel.Agent (win-x64)..." -ForegroundColor Cyan
dotnet publish (Join-Path $repoRoot "src\Tessel.Agent\Tessel.Agent.csproj") -c Release -r win-x64 --self-contained true -o $InstallDir --nologo

$exePath = Join-Path $InstallDir "tessel-agent.exe"
if (-not (Test-Path $exePath)) {
    throw "Published binary not found at $exePath"
}

Write-Host "==> Bootstrapping TLS identity & pairing token..." -ForegroundColor Cyan
& $exePath status --config-dir $ConfigDir

$taskName = "TesselHeadlessAgent"
$action = New-ScheduledTaskAction -Execute $exePath -Argument "--bind 0.0.0.0 --port $Port --config-dir `"$ConfigDir`""
$trigger = New-ScheduledTaskTrigger -AtStartup
$principal = New-ScheduledTaskPrincipal -UserId "SYSTEM" -LogonType ServiceAccount -RunLevel Highest
$settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -RestartCount 3 -RestartInterval (New-TimeSpan -Minutes 1)

Register-ScheduledTask -TaskName $taskName -Action $action -Trigger $trigger -Principal $principal -Settings $settings -Force | Out-Null
Start-ScheduledTask -TaskName $taskName
Write-Host "==> Installed and started $taskName on port $Port." -ForegroundColor Green
