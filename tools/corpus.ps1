<#
  Compile-coverage survey over a folder of QBasic programs (by default QB64-PE's
  tests\qbasic_testcases, which stays where it is: those programs have no stated licence).
  Every .BAS is compiled with --stubs (graphics/sound become run-time "not supported yet"
  errors), then all generated C# is built together as one library. Reports how many programs
  get all the way to IL, and groups the failures by message.
  Usage:  powershell -File tools\corpus.ps1 [-Corpus folder]
#>
param([string]$Corpus = 'D:\CALUDE CODE\language-ports\qbasic\src-download\qb64pe\tests\qbasic_testcases',
      [switch]$Run, [int]$Seconds = 5)
# -Run: also run every program that built, for up to $Seconds with no keyboard input, in a copy
#       of its own folder, and sort the outcomes (ended, still running, stub reached, QB error, crash).

$ErrorActionPreference = 'Stop'
$proj = Split-Path -Parent $PSScriptRoot
$work = 'D:\spbasic-build\corpus'
if (Test-Path $work) { Remove-Item -Recurse -Force $work }
New-Item -ItemType Directory -Force $work | Out-Null

$b = dotnet build (Join-Path $proj 'compiler\SpBasic.Compiler\SpBasic.Compiler.csproj') -v q -nologo -o (Join-Path $work '_compiler') 2>&1
if ($LASTEXITCODE -ne 0) { $b | Select-String ' error '; exit 1 }
$spbasic = Join-Path $work '_compiler\spbasic.dll'

$files = Get-ChildItem $Corpus -Recurse -Include *.bas, *.BAS | Sort-Object FullName
$front = @(); $ok = @{}
$i = 0
foreach ($f in $files) {
    $i++
    $out = Join-Path $work "p$i"
    $ErrorActionPreference = 'Continue'
    $r = dotnet $spbasic $f.FullName $out --stubs 2>&1 | ForEach-Object { "$_" }
    $code = $LASTEXITCODE
    $ErrorActionPreference = 'Stop'
    $rel = $f.FullName.Substring($Corpus.Length + 1)
    if ($code -ne 0) {
        $msg = ($r -join ' ') -replace '^.*error SB\d+: ', ''
        $front += [pscustomobject]@{ File = $rel; Message = $msg }
        continue
    }
    # one namespace per program so the classes can share a project
    $cs = Get-ChildItem $out -Filter *.cs | Select-Object -First 1
    $text = [IO.File]::ReadAllText($cs.FullName) -replace 'namespace SpBasicPrograms', "namespace SpBasicPrograms.P$i"
    [IO.File]::WriteAllText($cs.FullName, $text)
    $ok["p$i"] = $rel
}

$runtime = Join-Path $proj 'runtime\SpBasic.Runtime\SpBasic.Runtime.csproj'
@"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Library</OutputType><TargetFramework>net9.0</TargetFramework>
    <Nullable>disable</Nullable><ImplicitUsings>disable</ImplicitUsings>
    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
  </PropertyGroup>
  <ItemGroup><Compile Include="p*\*.cs" /></ItemGroup>
  <ItemGroup><ProjectReference Include="$runtime" /></ItemGroup>
</Project>
"@ | Set-Content -Encoding utf8 (Join-Path $work 'corpus.csproj')
$ErrorActionPreference = 'Continue'
$build = dotnet build (Join-Path $work 'corpus.csproj') -v q -nologo 2>&1 | ForEach-Object { "$_" }
$ErrorActionPreference = 'Stop'
$csErr = @{}
foreach ($line in $build) {
    if ($line -match '\\(p\d+)\\[^\\]+\.cs\(\d+,\d+\): error (CS\d+): (.*?) \[') {
        if (-not $csErr.ContainsKey($Matches[1])) { $csErr[$Matches[1]] = "$($Matches[2]): $($Matches[3])" }
    }
    elseif ($line -match '\.BAS\(\d+,\d+\): error (CS\d+): (.*?) \[' -or $line -match '\.bas\(\d+,\d+\): error (CS\d+): (.*?) \[') {
        # #line maps C# errors back to the .BAS file; find which program by its path
        foreach ($k in $ok.Keys) { if ($line -like "*$($ok[$k])*") { if (-not $csErr.ContainsKey($k)) { $csErr[$k] = "$($Matches[1]): $($Matches[2])" } } }
    }
}

$total = $files.Count
$toIl = $ok.Count - $csErr.Count
""
"Programs:                 $total"
"Compiled by SP Basic:     $($ok.Count)"
"C# errors:                $($csErr.Count)"
"All the way to IL:        $toIl"
""
"Front-end failures by message:"
$front | ForEach-Object { $_.Message -replace '\s+(but found|in line).*$', '' -replace ': [^:]*$', '' } | Group-Object | Sort-Object Count -Descending | ForEach-Object { "  {0,3}  {1}" -f $_.Count, $_.Name }
""
"Front-end failures by program:"
$front | ForEach-Object { "  $($_.File): $($_.Message)" }
if ($csErr.Count) {
    ""
    "C# build failures:"
    foreach ($k in $csErr.Keys) { "  $($ok[$k]): $($csErr[$k])" }
}

if (-not $Run) { exit 0 }

# ---------- smoke run ----------
$hostDir = Join-Path $work '_host'
New-Item -ItemType Directory -Force $hostDir | Out-Null
@"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType><TargetFramework>net9.0</TargetFramework>
    <Nullable>disable</Nullable><ImplicitUsings>disable</ImplicitUsings>
  </PropertyGroup>
  <ItemGroup><ProjectReference Include="..\corpus.csproj" /></ItemGroup>
</Project>
"@ | Set-Content -Encoding utf8 (Join-Path $hostDir 'host.csproj')
@"
// Runs one program of the corpus library by class name.
static class CorpusHost
{
    static int Main(string[] a)
    {
        var asm = System.Reflection.Assembly.Load("corpus");
        var t = asm.GetType(a[0], true);
        var main = t.GetMethod("Main");
        return (int)main.Invoke(null, new object[] { new string[0] });
    }
}
"@ | Set-Content -Encoding utf8 (Join-Path $hostDir 'Host.cs')
$ErrorActionPreference = 'Continue'
$hb = dotnet build (Join-Path $hostDir 'host.csproj') -v q -nologo -o (Join-Path $hostDir 'bin') 2>&1 | ForEach-Object { "$_" }
$ErrorActionPreference = 'Stop'
if ($LASTEXITCODE -ne 0) { "host build failed:"; $hb | Select-String ' error '; exit 1 }
$hostDll = Join-Path $hostDir 'bin\host.dll'

$results = @()
foreach ($k in ($ok.Keys | Sort-Object { [int]($_.Substring(1)) })) {
    if ($csErr.ContainsKey($k)) { continue }
    $rel = $ok[$k]
    $cs = Get-ChildItem (Join-Path $work $k) -Filter *.cs | Select-Object -First 1
    $cls = ([regex]::Match([IO.File]::ReadAllText($cs.FullName), 'public static class (\w+)')).Groups[1].Value
    $srcDir = Split-Path (Join-Path $Corpus $rel)
    $runDir = Join-Path $work "run\$k"
    New-Item -ItemType Directory -Force $runDir | Out-Null
    # QB64-PE's test copies start with CHDIR ".\programs\samples\...": recreate that folder
    $first = (Get-Content (Join-Path $Corpus $rel) -TotalCount 1)
    $filesDir = $runDir
    if ($first -match '^\s*CHDIR\s+"([^"]+)"') { $filesDir = Join-Path $runDir $Matches[1]; New-Item -ItemType Directory -Force $filesDir | Out-Null }
    Get-ChildItem $srcDir | Copy-Item -Destination $filesDir -Recurse
    $out = Join-Path $work "run\$k.out"
    $env:SPBASIC_TIME_LIMIT = "$Seconds"; $env:SPBASIC_MAX_OUTPUT = "200000"; $env:SPBASIC_NO_SOUND = "1"; $env:SPBASIC_SCREENSHOT = (Join-Path $work "run\$k.bmp")
    Push-Location $runDir
    cmd /c "dotnet `"$hostDll`" SpBasicPrograms.P$($k.Substring(1)).$cls < NUL > `"$out`" 2>&1"
    $code = $LASTEXITCODE
    Pop-Location
    Remove-Item Env:SPBASIC_TIME_LIMIT, Env:SPBASIC_MAX_OUTPUT, Env:SPBASIC_NO_SOUND, Env:SPBASIC_SCREENSHOT
    $text = [IO.File]::ReadAllText($out)
    $last = ($text -split "`r?`n" | Where-Object { $_.Trim() } | Select-Object -Last 1)
    $kind = if ($code -eq 0) { 'ended normally' }
        elseif ($code -eq 124) { "still running after $Seconds s" }
        elseif ($code -eq 125) { 'output limit' }
        elseif ($text -match '\(error 73\)') { 'reached a stub' }
        elseif ($text -match '\(error \d+\)') { 'QB run-time error' }
        else { '.NET crash (SP Basic bug)' }
    $detail = if ($kind -eq 'reached a stub' -or $kind -eq 'QB run-time error') { ($text -split "`r?`n" | Where-Object { $_ -match '\(error \d+\)' } | Select-Object -Last 1) }
              elseif ($kind -like '.NET*') { ($text -split "`r?`n" | Where-Object { $_ -match 'Exception' } | Select-Object -First 2) -join ' / ' }
              else { '' }
    $results += [pscustomobject]@{ File = $rel; Kind = $kind; Detail = $detail }
}
""
"Smoke run ($Seconds s each, no keyboard input):"
$results | Group-Object Kind | Sort-Object Count -Descending | ForEach-Object { "  {0,3}  {1}" -f $_.Count, $_.Name }
""
"Stubs reached:"
$results | Where-Object Kind -eq 'reached a stub' | ForEach-Object { ($_.Detail -replace '^.*Advanced feature unavailable: ', '' -replace ' \(error 73\).*$', '') } | Group-Object | Sort-Object Count -Descending | ForEach-Object { "  {0,3}  {1}" -f $_.Count, $_.Name }
""
"QB run-time errors and crashes:"
$results | Where-Object { $_.Kind -eq 'QB run-time error' -or $_.Kind -like '.NET*' } | ForEach-Object { "  $($_.File): $($_.Detail)" }
