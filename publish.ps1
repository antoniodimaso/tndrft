param(
    [ValidateSet("win-x64", "win-arm64")]
    [string]$Runtime = "win-x64"
)

$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot

$output = Join-Path $PSScriptRoot "artifacts\publish\$Runtime"
dotnet publish .\src\MERD.Wpf\MERD.Wpf.csproj `
    -c Release `
    -r $Runtime `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -o $output

Write-Host "MERD pubblicato in: $output"
