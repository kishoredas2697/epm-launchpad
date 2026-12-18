# Builds EPM Launchpad as one self-contained exe in .\publish
# Usage:  .\build.ps1            (exe only)
#         .\build.ps1 -Installer (exe + Inno Setup installer, needs Inno Setup 6)
param([switch]$Installer)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path

dotnet publish "$root\src\EpmLaunchpad\EpmLaunchpad.csproj" -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
  -o "$root\publish"
Write-Host "Built $root\publish\EpmLaunchpad.exe" -ForegroundColor Green

if ($Installer) {
  $iscc = @("${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe", "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe") |
          Where-Object { Test-Path $_ } | Select-Object -First 1
  if (-not $iscc) { throw "Inno Setup 6 not found. Install it from https://jrsoftware.org/isinfo.php" }
  & $iscc "$root\installer\EpmLaunchpad.iss"
  Write-Host "Installer written to $root\publish" -ForegroundColor Green
}
