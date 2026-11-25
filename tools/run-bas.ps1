<#
  Compile a QBasic program with SP Basic and run it.
  Usage:  powershell -File tools\run-bas.ps1 PROGRAM.BAS [-Console] [-NoChecks] [-NoRun]
  By default the program runs in the SP Basic window (graphics, colours, INKEY$, sound), as
  QBasic programs expect. -Console builds a plain console program instead (text only).
  -NoChecks: INTEGER/LONG arithmetic wraps around instead of stopping with Overflow, like
  programs compiled with QuickBASIC's BC (without /D). For old demos that only ran compiled.
  The generated C#, project and exe go to D:\spbasic-build\run\NAME\ ; the program runs in the
  folder you started from, so its data files land there.
#>
param([Parameter(Mandatory = $true)][string]$Source, [switch]$Console, [switch]$NoChecks, [switch]$NoRun)

$ErrorActionPreference = 'Stop'
$proj = Split-Path -Parent $PSScriptRoot
$src = (Resolve-Path $Source).Path
$n = [IO.Path]::GetFileNameWithoutExtension($src)
$cls = ($n -replace '[^A-Za-z0-9_]', '_'); if ($cls -match '^\d') { $cls = '_' + $cls }
$work = Join-Path 'D:\spbasic-build\run' $n
New-Item -ItemType Directory -Force $work | Out-Null
$compiler = Join-Path $work '_compiler\spbasic.dll'

$b = dotnet build (Join-Path $proj 'compiler\SpBasic.Compiler\SpBasic.Compiler.csproj') -v q -nologo -o (Join-Path $work '_compiler') 2>&1
if ($LASTEXITCODE -ne 0) { $b | Select-String ' error '; exit 1 }

$flags = @(); if ($NoChecks) { $flags += "--no-checks" }
dotnet $compiler $src $work $flags
if ($LASTEXITCODE -ne 0) { exit 1 }

if ($Console) {
    $ref = Join-Path $proj 'runtime\SpBasic.Runtime\SpBasic.Runtime.csproj'
    @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType><TargetFramework>net9.0</TargetFramework>
    <Nullable>disable</Nullable><ImplicitUsings>disable</ImplicitUsings>
    <AssemblyName>$n</AssemblyName>
    <StartupObject>SpBasicPrograms.${cls}_Program</StartupObject>
  </PropertyGroup>
  <ItemGroup><ProjectReference Include="$ref" /></ItemGroup>
</Project>
"@ | Set-Content -Encoding utf8 (Join-Path $work "$n.csproj")
}
else {
    $ref = Join-Path $proj 'runtime\SpBasic.Forms\SpBasic.Forms.csproj'
    @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>WinExe</OutputType><TargetFramework>net9.0-windows</TargetFramework>
    <UseWindowsForms>true</UseWindowsForms>
    <Nullable>disable</Nullable><ImplicitUsings>disable</ImplicitUsings>
    <AssemblyName>$n</AssemblyName>
    <StartupObject>WinHost</StartupObject>
  </PropertyGroup>
  <ItemGroup><ProjectReference Include="$ref" /></ItemGroup>
</Project>
"@ | Set-Content -Encoding utf8 (Join-Path $work "$n.csproj")
    "static class WinHost { [System.STAThread] static int Main(string[] a) => SpBasic.Forms.FormsHost.Run(() => SpBasicPrograms.${cls}_Program.Main(a), `"$n`"); }" |
        Set-Content -Encoding utf8 (Join-Path $work 'WinHost.cs')
}

$b = dotnet build (Join-Path $work "$n.csproj") -v q -nologo -o (Join-Path $work 'bin') 2>&1
if ($LASTEXITCODE -ne 0) { $b | Select-String ' error '; exit 1 }
$exe = Join-Path $work "bin\$n.exe"
if ($NoRun) { "Built $exe"; exit 0 }
& $exe
exit $LASTEXITCODE
