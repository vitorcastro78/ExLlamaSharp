#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Full wipe of ExLlamaSharp then silent install from publish\Setup.exe.
#>
[CmdletBinding()]
param(
    [string]$SetupExe = "",
    [switch]$SkipInstall
)

$ErrorActionPreference = "Continue"
$Root = Split-Path -Parent $PSScriptRoot
$Uninstall = Join-Path $PSScriptRoot "Uninstall.ps1"
if ([string]::IsNullOrWhiteSpace($SetupExe)) {
    $SetupExe = Join-Path $Root "publish\ExLlamaSharp-Setup-win-x64.exe"
}

Write-Host "=== Clean uninstall ===" -ForegroundColor Yellow
& powershell -NoProfile -ExecutionPolicy Bypass -File $Uninstall -RemoveData

# Leftovers the uninstall script may miss
Get-Process -Name "ExLlamaSharp.Server", "ExLlamaSharp.Tray" -ErrorAction SilentlyContinue |
    Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Seconds 2

$startup = Join-Path $env:ProgramData "Microsoft\Windows\Start Menu\Programs\StartUp\ExLlamaSharp Tray.lnk"
if (Test-Path $startup) { Remove-Item $startup -Force -ErrorAction SilentlyContinue }
$userStartup = Join-Path $env:APPDATA "Microsoft\Windows\Start Menu\Programs\Startup\ExLlamaSharp Tray.lnk"
if (Test-Path $userStartup) { Remove-Item $userStartup -Force -ErrorAction SilentlyContinue }
Remove-ItemProperty -Path "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run" -Name "ExLlamaSharp.Tray" -ErrorAction SilentlyContinue

foreach ($d in @(
        "$env:ProgramFiles\ExLlamaSharp",
        "${env:ProgramFiles(x86)}\ExLlamaSharp",
        "$env:ProgramData\ExLlamaSharp"
    )) {
    if (Test-Path $d) {
        Write-Host "Force-removing leftover $d" -ForegroundColor Yellow
        cmd /c "rmdir /s /q `"$d`"" | Out-Null
    }
}

Write-Host "Uninstall done." -ForegroundColor Green
Write-Host "PF exists: $(Test-Path "$env:ProgramFiles\ExLlamaSharp")"
Write-Host "PD exists: $(Test-Path "$env:ProgramData\ExLlamaSharp")"
Write-Host "Service: $([bool](Get-Service ExLlamaSharp -ErrorAction SilentlyContinue))"

if ($SkipInstall) { return }

if (-not (Test-Path $SetupExe)) {
    throw "Setup.exe not found: $SetupExe"
}

Write-Host ""
Write-Host "=== Installing $SetupExe ===" -ForegroundColor Cyan
Write-Host "PyTorch will download from pytorch.org (~2-3 GB)." -ForegroundColor DarkYellow
$p = Start-Process -FilePath $SetupExe -ArgumentList "/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/SP-" -Wait -PassThru
Write-Host "Setup exit code: $($p.ExitCode)"
if ($p.ExitCode -ne 0) {
    throw "Setup.exe failed with exit $($p.ExitCode). Log: $env:TEMP\ExLlamaSharp-Install.log"
}

Start-Sleep -Seconds 3
Get-Service ExLlamaSharp -ErrorAction SilentlyContinue | Format-Table Name, Status, StartType
Write-Host "Install dir: $(Test-Path "$env:ProgramFiles\ExLlamaSharp")"
$log = Join-Path $env:TEMP "ExLlamaSharp-Install.log"
if (Test-Path $log) {
    Write-Host "---- install log (tail) ----"
    Get-Content $log -Tail 40
}
