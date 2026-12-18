# Atlan Breaker (Linux/Avalonia) release build.
# Publishes a single-file, self-contained linux-x64 executable:
#   dotnet publish -c Release -r linux-x64 --self-contained -p:PublishSingleFile=true
#                  -p:EnableCompressionInSingleFile=true
# Output: dist/linux/AtlanBreaker (no extension).
#
# Usage:
#   powershell -ExecutionPolicy Bypass -File apps/linux/build.ps1
#   powershell -ExecutionPolicy Bypass -File apps/linux/build.ps1 -OutDir "C:\path\out"
#
# Notes:
# - Changing system DNS needs NetworkManager (nmcli) and root; run via pkexec/sudo.
# - Settings/accounts/log files live next to the binary (atlan-breaker.json etc.).
param(
    [string]$OutDir = "",
    [string]$Configuration = "Release"
)
$ErrorActionPreference = "Stop"

$repo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$proj = Join-Path $PSScriptRoot "AtlanBreaker.Linux\AtlanBreaker.Linux.csproj"
if (-not $OutDir) { $OutDir = Join-Path $repo "dist\linux" }
$publishDir = Join-Path $env:TEMP "atlan-linux-publish"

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
& $dotnet publish $proj -c $Configuration -r linux-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
    -o $publishDir --nologo -v minimal
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }

New-Item -ItemType Directory -Force $OutDir | Out-Null
Copy-Item (Join-Path $publishDir "AtlanBreaker") (Join-Path $OutDir "AtlanBreaker") -Force
$size = (Get-Item (Join-Path $OutDir "AtlanBreaker")).Length
Write-Host "Published: $(Join-Path $OutDir 'AtlanBreaker') ($([math]::Round($size/1MB,1)) MB)"
