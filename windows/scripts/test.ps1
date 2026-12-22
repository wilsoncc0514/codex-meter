$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $PSScriptRoot
Push-Location $Root
try {
    dotnet test "$Root\CodexMeter.sln" -c Release
} finally {
    Pop-Location
}
