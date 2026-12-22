$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $PSScriptRoot
$ExePath = Join-Path $Root "dist\win-x64\CodexMeter.exe"

if (-not (Test-Path $ExePath)) {
    & (Join-Path $PSScriptRoot "build.ps1")
}

Get-Process -Name "CodexMeter" -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Process -FilePath $ExePath
