# Atlan Breaker (Windows) build — single csc invocation, no project file.
# Usage: powershell -File build.ps1 [-Out AtlanBreaker.exe]
param(
    [string]$Out = "AtlanBreaker.exe"
)

$ErrorActionPreference = "Stop"
$dir = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) { throw "csc.exe not found at $csc" }

$outPath = if ([System.IO.Path]::IsPathRooted($Out)) { $Out } else { Join-Path $dir $Out }
$cscArgs = @(
    "/nologo",
    "/codepage:65001",
    "/target:winexe",
    "/out:$outPath",
    "/reference:System.dll",
    "/reference:System.Drawing.dll",
    "/reference:System.Windows.Forms.dll",
    "/reference:System.Web.dll",
    "/resource:$(Join-Path $dir 'Vazirmatn.ttf'),AtlanFont.ttf",
    "/resource:$(Join-Path $dir 'assets\logo-on-dark.png'),LogoOnDark.png",
    "/resource:$(Join-Path $dir 'assets\logo-on-light.png'),LogoOnLight.png",
    "/resource:$(Join-Path $dir 'assets\logo-mono-on-dark.png'),LogoMonoOnDark.png",
    "/resource:$(Join-Path $dir 'assets\logo-mono-on-light.png'),LogoMonoOnLight.png"
)
if (Test-Path (Join-Path $dir "icon.ico")) {
    $cscArgs += "/win32icon:$(Join-Path $dir 'icon.ico')"
}
$cscArgs += @(
    (Join-Path $dir "breaker.cs"),
    (Join-Path $dir "theme.cs")
)

Write-Host "csc $($cscArgs -join ' ')"
& $csc @cscArgs
if ($LASTEXITCODE -ne 0) { throw "csc failed with exit code $LASTEXITCODE" }

$item = Get-Item $outPath
Write-Host "Built: $($item.FullName)"
Write-Host ("Size: {0:N0} bytes" -f $item.Length)
