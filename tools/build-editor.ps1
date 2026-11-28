# Build the BASIC editor extension (VSIX) and run its scanner tests.
#
#   powershell -ExecutionPolicy Bypass -File tools\build-editor.ps1            # build + test
#   powershell -ExecutionPolicy Bypass -File tools\build-editor.ps1 -Deploy    # also install into the
#                                                                             # experimental instance
# Output: dist\SpBasic.Editor.vsix
param([switch]$Deploy, [string]$Configuration = 'Release', [int]$Version = 0)   # -Version 18: build/deploy with VS 2026
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent

# scanner tests first (no Visual Studio needed); also sweeps QB64-PE's test programs if they are there
$corpus = 'D:\CALUDE CODE\language-ports\qbasic\src-download\qb64pe\tests'
$extra = @(); if (Test-Path $corpus) { $extra = @($corpus) }
dotnet run --project "$root\editor\SpBasic.Editor.Tests" -c Release -- $root $extra
if ($LASTEXITCODE -ne 0) { throw "editor scanner tests failed" }

# a VSIX needs Visual Studio's MSBuild (the one with the VS SDK workload, else any 2022+)
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
if ($Version) { $vs = & $vswhere -version "[$Version.0,$($Version + 1).0)" -latest -products * -property installationPath }
else {
    $vs = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VSSDK -property installationPath
    if (-not $vs) { $vs = & $vswhere -version '[17.0,19.0)' -latest -products * -property installationPath }
}
$msbuild = Join-Path $vs 'MSBuild\Current\Bin\MSBuild.exe'
Write-Host "MSBuild: $msbuild"

$deployArg = if ($Deploy) { '-p:DeployExtension=true' } else { '-p:DeployExtension=false' }
& $msbuild "$root\editor\SpBasic.Editor\SpBasic.Editor.csproj" -restore -nologo -v:m `
    "-p:Configuration=$Configuration" $deployArg
if ($LASTEXITCODE -ne 0) { throw "VSIX build failed" }

New-Item -ItemType Directory -Force "$root\dist" | Out-Null
$vsix = Get-ChildItem "$root\editor\SpBasic.Editor\bin\$Configuration" -Recurse -Filter *.vsix | Select-Object -First 1
Copy-Item $vsix.FullName "$root\dist\SpBasic.Editor.vsix" -Force
Write-Host "VSIX: $root\dist\SpBasic.Editor.vsix"
