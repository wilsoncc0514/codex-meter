param(
    [string]$Runtime = "win-x64"
)

$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $PSScriptRoot
$OutDir = Join-Path $Root "dist\$Runtime"

Push-Location $Root
try {
    dotnet publish "$Root\src\CodexMeter.App\CodexMeter.App.csproj" `
        -c Release `
        -r $Runtime `
        --self-contained true `
        -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -o $OutDir

    Write-Host "Build succeeded: $OutDir\CodexMeter.exe"
} finally {
    Pop-Location
}
