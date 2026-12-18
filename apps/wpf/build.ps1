# Atlan Breaker (WPF) release build.
# Publishes a single-file, self-contained win-x64 executable:
#   dotnet publish -c Release -r win-x64 --self-contained -p:PublishSingleFile=true
#
# Usage:
#   powershell -ExecutionPolicy Bypass -File apps/wpf/build.ps1
#   powershell -ExecutionPolicy Bypass -File apps/wpf/build.ps1 -Out "C:\path\AtlanBreaker.exe"
#
# Notes:
# - .NET 10 LTS; Windows 10 1809+ / Windows 11 supported by the runtime.
# - Backdrop: Mica on Windows 11, automatic Acrylic/none fallback on
#   Windows 10 (WPF-UI WindowBackdropType.Mica handles both).
# - Settings/accounts JSON (atlan-breaker.json next to the exe) is
#   byte-compatible with the WinForms build: same keys, same shapes.
param(
    [string]$Out = "",
    [string]$Configuration = "Release"
)
$ErrorActionPreference = "Stop"

$repo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$proj = Join-Path $repo "src\AtlanBreaker.App\AtlanBreaker.App.csproj"
if (-not $Out) { $Out = Join-Path $repo "dist\AtlanBreaker.exe" }
$outDir = Split-Path -Parent $Out
$publishDir = Join-Path $env:TEMP "atlan-wpf-publish"

# Locate dotnet: user-local install first, then PATH, then Program Files.
$dotnet = $null
$candidates = @(
    "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe",
    "C:\Program Files\dotnet\dotnet.exe"
)
foreach ($c in $candidates) { if (Test-Path $c) { $dotnet = $c; break } }
if (-not $dotnet) {
    $cmd = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($cmd) { $dotnet = $cmd.Source }
}
if (-not $dotnet) { throw "dotnet SDK not found. Install .NET 10 SDK user-locally via dotnet-install.ps1 -Channel 10.0." }
$env:DOTNET_ROOT = Split-Path -Parent $dotnet

Write-Host "dotnet: $dotnet"
& $dotnet publish $proj -c $Configuration -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
    -o $publishDir --nologo -v minimal
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }

New-Item -ItemType Directory -Force $outDir | Out-Null
Copy-Item (Join-Path $publishDir "AtlanBreaker.exe") $Out -Force
$size = (Get-Item $Out).Length
Write-Host "Published: $Out ($([math]::Round($size/1MB,1)) MB)"
