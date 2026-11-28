<#
  Build the SpBasic.Sdk NuGet package into dist\feed (a local package source).
    1. the runtime + window host (Release) -> stage\sbrt   (SpBasic.Runtime.dll, SpBasic.Forms.dll)
    2. the compiler (Release)              -> stage\tools  (spbasic.exe + spbasic.dll; needs the .NET 9 runtime)
    3. dotnet pack                         -> dist\feed\SpBasic.Sdk.<ver>.nupkg
  The package also goes to %LOCALAPPDATA%\SP Basic\feed, the folder new projects read (the
  template's nuget.config), and the copy in the NuGet cache is removed so the next restore
  picks up the new build.
#>
$ErrorActionPreference = 'Stop'
$proj  = Split-Path -Parent $PSScriptRoot
$sdk   = Join-Path $proj 'sdk\SpBasic.Sdk'
$stage = Join-Path $sdk 'stage'
$feed  = Join-Path $proj 'dist\feed'

if (Test-Path $stage) { Remove-Item -Recurse -Force $stage }
New-Item -ItemType Directory -Force "$stage\sbrt", "$stage\tools", $feed | Out-Null

dotnet build (Join-Path $proj 'runtime\SpBasic.Forms\SpBasic.Forms.csproj') -c Release -v q -nologo -o "$stage\sbrt" | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'runtime build failed' }
Get-ChildItem "$stage\sbrt" | Where-Object { $_.Name -notmatch '^SpBasic\.(Runtime|Forms)\.(dll|pdb|xml)$' } | Remove-Item -Force -Recurse
dotnet build (Join-Path $proj 'compiler\SpBasic.Compiler\SpBasic.Compiler.csproj') -c Release -v q -nologo -o "$stage\tools" | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'compiler build failed' }
Get-ChildItem "$stage\tools" | Where-Object { $_.Name -notmatch '^spbasic\.(exe|dll|runtimeconfig\.json|deps\.json)$' } | Remove-Item -Force -Recurse
Copy-Item (Join-Path $proj 'LICENSE'), (Join-Path $proj 'THIRD-PARTY-NOTICES.md') "$stage\tools"

$ver = ([xml](Get-Content (Join-Path $sdk 'SpBasic.Sdk.csproj'))).Project.PropertyGroup.Version
dotnet pack (Join-Path $sdk 'SpBasic.Sdk.csproj') -o $feed -v q -nologo | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'pack failed' }
$userFeed = Join-Path $env:LOCALAPPDATA 'SP Basic\feed'
New-Item -ItemType Directory -Force $userFeed | Out-Null
Copy-Item (Join-Path $feed "SpBasic.Sdk.$ver.nupkg") $userFeed -Force
$cache = Join-Path $env:USERPROFILE ".nuget\packages\spbasic.sdk\$ver"
if (Test-Path $cache) { Remove-Item -Recurse -Force $cache }
"packed SpBasic.Sdk $ver -> $feed and $userFeed"
