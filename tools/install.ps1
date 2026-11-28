<#
  SP Basic installer for Windows.

    powershell -ExecutionPolicy Bypass -File install.ps1                       # in the unzipped release
    powershell -ExecutionPolicy Bypass -File tools\install.ps1                 # from this repo's dist folder
    powershell -ExecutionPolicy Bypass -File install.ps1 -From C:\Downloads\sp-basic

  What it does:
    1. puts SpBasic.Sdk.*.nupkg (compiler + build support) in %LOCALAPPDATA%\SP Basic\feed,
       the folder every new SP Basic project looks in (its nuget.config says so);
    2. installs the project template (dotnet new qbasic, and Visual Studio's New Project dialog);
    3. starts the Visual Studio editor extension's installer (colors for .bas and .bi
       files), if Visual Studio 2022 or 2026 is present (skip with -NoEditor).
  Needs the .NET 9 SDK (https://dot.net). Nothing goes outside your user profile except what the
  Visual Studio extension installer itself does.
  Build the files first with tools\package-sdk.ps1, tools\package-templates.ps1, tools\build-editor.ps1.
#>
param([string]$From, [switch]$NoEditor)
$ErrorActionPreference = 'Stop'

$sdks = @(& dotnet --list-sdks 2>$null)
if (-not ($sdks | Where-Object { [int]($_.Split('.')[0]) -ge 9 })) {
    throw "SP Basic needs the .NET 9 SDK (or later). Get it from https://dot.net, then run this again."
}
if (-not $From) {
    # the release zip has the packages next to this script; a source checkout has them in dist\
    $From = if (Get-ChildItem $PSScriptRoot -Filter 'SpBasic.Sdk.*.nupkg' -ErrorAction SilentlyContinue) { $PSScriptRoot }
            else { Join-Path (Split-Path -Parent $PSScriptRoot) 'dist' }
}
function Find-File([string]$Pattern) {
    Get-ChildItem $From -Recurse -Filter $Pattern | Sort-Object LastWriteTime | Select-Object -Last 1
}
$sdkPkg = Find-File 'SpBasic.Sdk.*.nupkg'
$tplPkg = Find-File 'SpBasic.Templates.*.nupkg'
$editor = Find-File 'SpBasic.Editor.vsix'
if (-not $sdkPkg) { throw "No SpBasic.Sdk.*.nupkg in $From" }
if (-not $tplPkg) { throw "No SpBasic.Templates.*.nupkg in $From" }

# 1. the package folder every SP Basic project reads
$feed = Join-Path $env:LOCALAPPDATA 'SP Basic\feed'
New-Item -ItemType Directory -Force $feed | Out-Null
Copy-Item $sdkPkg.FullName $feed -Force
if ($sdkPkg.Name -match '^SpBasic\.Sdk\.(.+)\.nupkg$') {
    # a re-install of the same version must replace NuGet's cached copy
    $cache = Join-Path $env:USERPROFILE ".nuget\packages\spbasic.sdk\$($Matches[1])"
    if (Test-Path $cache) { Remove-Item -Recurse -Force $cache }
}
Write-Host "Compiler package: $feed\$($sdkPkg.Name)"

# 2. template (remove an earlier copy first, or two registrations make 'dotnet new qbasic' fail)
for ($i = 0; $i -lt 5; $i++) {
    cmd /c "dotnet new uninstall SpBasic.Templates >nul 2>&1"
    if ($LASTEXITCODE -ne 0) { break }
}
$tplDir = Join-Path $env:LOCALAPPDATA 'SP Basic\templates'
New-Item -ItemType Directory -Force $tplDir | Out-Null
Copy-Item $tplPkg.FullName $tplDir -Force
& dotnet new install (Join-Path $tplDir $tplPkg.Name) | Out-Null
if ($LASTEXITCODE -ne 0) { throw "Installing the project template failed" }
Write-Host "Project template installed (dotnet new qbasic; 'QBasic App' in Visual Studio)"

# 3. Visual Studio editor extension (one installer run covers every 2022 and 2026 installation)
if (-not $NoEditor -and $editor) {
    $vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
    $vs = if (Test-Path $vswhere) { & $vswhere -version '[17.0,19.0)' -latest -products * -property installationPath } else { $null }
    if ($vs) {
        Write-Host "Starting the Visual Studio extension installer (close Visual Studio first)..."
        Start-Process (Join-Path $vs 'Common7\IDE\VSIXInstaller.exe') -ArgumentList "`"$($editor.FullName)`"" -Wait
    } else {
        Write-Host "Visual Studio 2022/2026 not found; skipped the editor extension."
    }
}
