<#
  Build everything a user needs and zip it:  dist\SpBasic-<version>.zip
    install.ps1, SpBasic.Sdk.<ver>.nupkg, SpBasic.Templates.<ver>.nupkg,
    SpBasic.Editor.vsix, README.md, LICENSE, THIRD-PARTY-NOTICES.md
  Usage: powershell -ExecutionPolicy Bypass -File tools\make-release.ps1 [-NoEditor]
  (-NoEditor: skip the VSIX, for a machine without Visual Studio)
#>
param([switch]$NoEditor)
$ErrorActionPreference = 'Stop'
$proj = Split-Path -Parent $PSScriptRoot
$dist = Join-Path $proj 'dist'
if (Test-Path $dist) { Remove-Item -Recurse -Force $dist }
New-Item -ItemType Directory -Force $dist | Out-Null

& (Join-Path $PSScriptRoot 'package-sdk.ps1')
& (Join-Path $PSScriptRoot 'package-templates.ps1') | Out-Null
if (-not $NoEditor) { & (Join-Path $PSScriptRoot 'build-editor.ps1') }

$ver = ([xml](Get-Content (Join-Path $proj 'sdk\SpBasic.Sdk\SpBasic.Sdk.csproj'))).Project.PropertyGroup.Version
$stage = Join-Path $dist "SpBasic-$ver"
New-Item -ItemType Directory -Force $stage | Out-Null
Copy-Item (Join-Path $dist "feed\SpBasic.Sdk.$ver.nupkg"), (Join-Path $dist "SpBasic.Templates.$ver.nupkg") $stage
if (-not $NoEditor) { Copy-Item (Join-Path $dist 'SpBasic.Editor.vsix') $stage }
Copy-Item (Join-Path $PSScriptRoot 'install.ps1'), (Join-Path $proj 'LICENSE'), (Join-Path $proj 'THIRD-PARTY-NOTICES.md') $stage
Copy-Item (Join-Path $proj 'INSTALL.txt') (Join-Path $stage 'README.txt')
$zip = Join-Path $dist "SpBasic-$ver.zip"
Compress-Archive -Path "$stage\*" -DestinationPath $zip -Force
Get-ChildItem $stage | Select-Object Name, Length | Format-Table -AutoSize | Out-String
"release: $zip"
