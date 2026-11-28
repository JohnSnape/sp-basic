<#
  Pack the project template into dist\SpBasic.Templates.<ver>.nupkg.
  Install it with tools\install.ps1, or by hand:  dotnet new install SpBasic.Templates.<ver>.nupkg
#>
$ErrorActionPreference = 'Stop'
$proj = Split-Path -Parent $PSScriptRoot
$dist = Join-Path $proj 'dist'
dotnet pack (Join-Path $proj 'templates\SpBasic.Templates.csproj') -o $dist -v q -nologo | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'template pack failed' }
Get-ChildItem $dist -Filter 'SpBasic.Templates.*.nupkg' | Select-Object Name, Length | Format-Table -AutoSize | Out-String
