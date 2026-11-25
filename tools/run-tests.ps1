<#
  SP Basic regression suite: every tests\NAME.BAS is run two ways and the outputs compared.
    1. QB64-PE (the oracle): $CONSOLE:ONLY is prepended and END becomes SYSTEM, built with
       qb64pe -x, run with stdout redirected. If tests\NAME.qb64.BAS exists it is used instead
       (for programs QB64-PE can't compile, e.g. DEF FN).
    2. ours: spbasic NAME.BAS -> C# -> dotnet build -> run.
  Output must match byte for byte, and data files the program leaves behind must match too.
  Expected output is cached in tests\expected\NAME.out (delete it to regenerate).
  Where QuickBASIC 4.5 and QB64-PE disagree, QB 4.5 wins:
    tests\NAME.qb45      "LINE|text" overrides for single lines, with # comments saying why
    tests\NAME.qb45.out  a complete hand-checked expected output (the oracle isn't used)
  Usage:  powershell -File tools\run-tests.ps1 [NAME ...]
  Work area: D:\spbasic-build\tests (no spaces: QB64-PE's own build needs that).
#>
param([string[]]$Only)

$ErrorActionPreference = 'Stop'
$proj     = Split-Path -Parent $PSScriptRoot
$tests    = Join-Path $proj 'tests'
$expect   = Join-Path $tests 'expected'
$work     = 'D:\spbasic-build\tests'
$qb64     = 'D:\lp-build\qb64pe\qb64pe\qb64pe.exe'
$runtime  = Join-Path $proj 'runtime\SpBasic.Runtime\SpBasic.Runtime.csproj'
$compProj = Join-Path $proj 'compiler\SpBasic.Compiler\SpBasic.Compiler.csproj'
New-Item -ItemType Directory -Force $expect, $work | Out-Null

# build the compiler once
$b = dotnet build $compProj -v q -nologo -o (Join-Path $work '_compiler') 2>&1
if ($LASTEXITCODE -ne 0) { $b | Select-String ' error '; exit 1 }
$spbasic = Join-Path $work '_compiler\spbasic.dll'

$names = Get-ChildItem $tests -Filter *.BAS | Where-Object { $_.Name -notlike '*.qb64.BAS' } | ForEach-Object { $_.BaseName }
if ($Only) { $names = $names | Where-Object { $Only -contains $_ } }

function Same-Bytes($a, $b) { [Convert]::ToBase64String([IO.File]::ReadAllBytes($a)) -eq [Convert]::ToBase64String([IO.File]::ReadAllBytes($b)) }

$pass = 0; $fail = @()
foreach ($n in $names) {
    $dir = Join-Path $work $n
    if (Test-Path $dir) { Remove-Item -Recurse -Force $dir }
    New-Item -ItemType Directory -Force $dir | Out-Null
    $inFile = Join-Path $tests "$n.in"
    $hasIn = Test-Path $inFile
    $exp = Join-Path $expect "$n.out"
    $expFiles = Join-Path $expect $n

    # A hand-checked QB 4.5 answer (tests\NAME.qb45.out) replaces the oracle completely
    $manual = Join-Path $tests "$n.qb45.out"
    if (Test-Path $manual) { $exp = $manual }

    # 1. oracle
    if (-not (Test-Path $exp)) {
        $variant = Join-Path $tests "$n.qb64.BAS"
        $srcText = if (Test-Path $variant) { Get-Content -Raw $variant } else { Get-Content -Raw (Join-Path $tests "$n.BAS") }
        $lines = $srcText -split "`r?`n"
        # END on its own (optionally after a line number) -> SYSTEM, so the console exe doesn't wait for a key
        $lines = $lines | ForEach-Object { $_ -replace '^(\s*\d*\s*)END\s*$', '$1SYSTEM' }
        $qdir = Join-Path $dir 'qb64'
        New-Item -ItemType Directory -Force $qdir | Out-Null
        $qsrc = Join-Path $qdir "$n.BAS"
        [IO.File]::WriteAllText($qsrc, "`$CONSOLE:ONLY`r`n" + ($lines -join "`r`n"))
        Get-ChildItem $tests -Filter *.BI | Copy-Item -Destination $qdir
        # QB64-PE programs switch to their own folder at start, so the exe lives in the run folder
        $qrun = Join-Path $qdir 'run'
        New-Item -ItemType Directory -Force $qrun | Out-Null
        $qexeName = "$($n.ToLower())_q.exe"
        $qexe = Join-Path $qrun $qexeName
        $r = & $qb64 -x $qsrc -o $qexe 2>&1
        if (-not (Test-Path $qexe)) { $fail += "$n (QB64-PE can't compile it, no reference): " + (($r | Select-Object -Last 5) -join ' '); continue }
        Push-Location $qrun
        $redir = if ($hasIn) { " < `"$inFile`"" } else { " < NUL" }
        cmd /c "`"$qexe`"$redir > `"$exp`" 2>&1"
        Pop-Location
        $made = Get-ChildItem $qrun -File | Where-Object { $_.Name -ne $qexeName }
        if ($made) { New-Item -ItemType Directory -Force $expFiles | Out-Null; $made | Copy-Item -Destination $expFiles }
        "NEW   $n  (expected output taken from QB64-PE)"
    }

    # 2. ours
    $net = Join-Path $dir 'net'
    $ErrorActionPreference = "Continue"
    # tests\NAME.flags: extra compiler switches for this test (e.g. --no-checks)
    $flagFile = Join-Path $tests "$n.flags"
    $flags = if (Test-Path $flagFile) { @((Get-Content $flagFile -Raw).Trim() -split '\s+') } else { @() }
    $r = dotnet $spbasic (Join-Path $tests "$n.BAS") $net $flags 2>&1 | ForEach-Object { "$_" }
    $ErrorActionPreference = "Stop"
    if ($LASTEXITCODE -ne 0) { $fail += "$n (spbasic): $r"; continue }
    $csproj = @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType><TargetFramework>net9.0</TargetFramework>
    <Nullable>disable</Nullable><ImplicitUsings>disable</ImplicitUsings>
    <StartupObject>SpBasicPrograms.${n}_Program</StartupObject>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
  </PropertyGroup>
  <ItemGroup><ProjectReference Include="$runtime" /></ItemGroup>
</Project>
"@
    Set-Content -Encoding utf8 (Join-Path $net 'test.csproj') $csproj
    $b = dotnet build (Join-Path $net 'test.csproj') -v q -nologo -o (Join-Path $net 'bin') 2>&1
    if ($LASTEXITCODE -ne 0) {
        $fail += "$n (C# build): " + (($b | Select-String ' error ' | Select-Object -First 5) -join "`n")
        continue
    }
    $runDir = Join-Path $dir 'netrun'
    New-Item -ItemType Directory -Force $runDir | Out-Null
    $out = Join-Path $dir 'net.out'
    Push-Location $runDir
    $redir = if ($hasIn) { " < `"$inFile`"" } else { " < NUL" }
    # safety net: a runaway program ends itself after 60 s or 1 MB of output
    $env:SPBASIC_TIME_LIMIT = "60"; $env:SPBASIC_MAX_OUTPUT = "1000000"; $env:SPBASIC_NO_SOUND = "1"
    cmd /c "dotnet `"$net\bin\test.dll`"$redir > `"$out`" 2>&1"
    Remove-Item Env:SPBASIC_TIME_LIMIT, Env:SPBASIC_MAX_OUTPUT, Env:SPBASIC_NO_SOUND
    Pop-Location

    $diffs = @()
    $theirs = if (Test-Path $expFiles) { @(Get-ChildItem $expFiles -File | ForEach-Object Name) } else { @() }
    $ours = @(Get-ChildItem $runDir -File | ForEach-Object Name)
    foreach ($x in $theirs) {
        if ($ours -notcontains $x) { $diffs += "missing data file $x"; continue }
        if (-not (Same-Bytes (Join-Path $expFiles $x) (Join-Path $runDir $x))) { $diffs += "data file $x differs" }
    }
    # (a hand-checked test has no QB64-PE run, so there are no reference data files to compare)
    if (-not (Test-Path $manual)) { foreach ($x in $ours) { if ($theirs -notcontains $x) { $diffs += "extra data file $x" } } }
    # QB 4.5 overrides (tests\NAME.qb45: "LINE|text") applied to a copy of QB64-PE's output
    $want = $exp
    $over = Join-Path $tests "$n.qb45"
    if (Test-Path $over) {
        $lat = [Text.Encoding]::GetEncoding(28591)
        $lines = [Collections.Generic.List[string]]($lat.GetString([IO.File]::ReadAllBytes($exp)) -split "`r`n")
        foreach ($o in Get-Content $over) {
            if ($o -match '^\s*#' -or $o -notmatch '^(\d+)\|(.*)$') { continue }
            $lines[[int]$Matches[1] - 1] = $Matches[2]
        }
        $want = Join-Path $dir 'expected-qb45.out'
        [IO.File]::WriteAllBytes($want, $lat.GetBytes(($lines -join "`r`n")))
    }
    if (-not (Same-Bytes $want $out)) {
        $d = & C:\msys64\usr\bin\diff.exe -a -u $want $out
        $diffs += "output differs:`n" + ($d -join "`n")
    }
    if ($diffs) { $fail += "$n " + ($diffs -join '; ') } else { $pass++; "PASS  $n" }
}

# ---------- graphics tests: tests\gfx\NAME.BAS, final screen compared pixel by pixel ----------
# QB64-PE runs with $SCREENHIDE and saves its screen with _SAVEIMAGE at END; ours saves the
# screen model (SPBASIC_SCREENSHOT). Expected images are cached in tests\gfx\expected\NAME.bmp.
$gfx = Join-Path $tests 'gfx'
if (Test-Path $gfx) {
    Add-Type -AssemblyName System.Drawing
    $gexp = Join-Path $gfx 'expected'
    New-Item -ItemType Directory -Force $gexp | Out-Null
    $gnames = Get-ChildItem $gfx -Filter *.BAS | ForEach-Object { $_.BaseName }
    if ($Only) { $gnames = $gnames | Where-Object { $Only -contains $_ } }
    foreach ($n in $gnames) {
        $dir = Join-Path $work "gfx_$n"
        if (Test-Path $dir) { Remove-Item -Recurse -Force $dir }
        New-Item -ItemType Directory -Force $dir | Out-Null
        $want = Join-Path $gexp "$n.bmp"
        if (-not (Test-Path $want)) {
            $lines = (Get-Content -Raw (Join-Path $gfx "$n.BAS")) -split "`r?`n"
            $lines = $lines | ForEach-Object { $_ -replace '^(\s*\d*\s*)END\s*$', '$1_SAVEIMAGE "shot.bmp": SYSTEM' }
            $qsrc = Join-Path $dir "$n.BAS"
            [IO.File]::WriteAllText($qsrc, "`$SCREENHIDE`r`n" + ($lines -join "`r`n"))
            $qexe = Join-Path $dir "$($n.ToLower())_q.exe"
            $r = & $qb64 -x $qsrc -o $qexe 2>&1
            if (-not (Test-Path $qexe)) { $fail += "gfx $n (QB64-PE can't compile it): " + (($r | Select-Object -Last 4) -join ' '); continue }
            Push-Location $dir
            cmd /c "`"$qexe`" < NUL > NUL 2>&1"
            Pop-Location
            if (-not (Test-Path (Join-Path $dir 'shot.bmp'))) { $fail += "gfx $n (QB64-PE saved no screenshot)"; continue }
            Copy-Item (Join-Path $dir 'shot.bmp') $want
            "NEW   gfx $n  (expected screen taken from QB64-PE)"
        }
        $net = Join-Path $dir 'net'
        $ErrorActionPreference = 'Continue'
        $r = dotnet $spbasic (Join-Path $gfx "$n.BAS") $net 2>&1 | ForEach-Object { "$_" }
        $ErrorActionPreference = 'Stop'
        if ($LASTEXITCODE -ne 0) { $fail += "gfx $n (spbasic): $r"; continue }
        $cls = ($n -replace '[^A-Za-z0-9_]', '_'); if ($cls -match '^\d') { $cls = '_' + $cls }
        @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType><TargetFramework>net9.0</TargetFramework>
    <Nullable>disable</Nullable><ImplicitUsings>disable</ImplicitUsings>
    <StartupObject>SpBasicPrograms.${cls}_Program</StartupObject>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
  </PropertyGroup>
  <ItemGroup><ProjectReference Include="$runtime" /></ItemGroup>
</Project>
"@ | Set-Content -Encoding utf8 (Join-Path $net 'test.csproj')
        $b = dotnet build (Join-Path $net 'test.csproj') -v q -nologo -o (Join-Path $net 'bin') 2>&1
        if ($LASTEXITCODE -ne 0) { $fail += "gfx $n (C# build): " + (($b | Select-String ' error ' | Select-Object -First 3) -join "`n"); continue }
        $shot = Join-Path $dir 'ours.bmp'
        $env:SPBASIC_SCREENSHOT = $shot; $env:SPBASIC_TIME_LIMIT = '60'; $env:SPBASIC_MAX_OUTPUT = '1000000'; $env:SPBASIC_NO_SOUND = '1'
        Push-Location $dir
        cmd /c "dotnet `"$net\bin\test.dll`" < NUL > `"$dir\net.out`" 2>&1"
        Pop-Location
        Remove-Item Env:SPBASIC_SCREENSHOT, Env:SPBASIC_TIME_LIMIT, Env:SPBASIC_MAX_OUTPUT, Env:SPBASIC_NO_SOUND
        if (-not (Test-Path $shot)) { $fail += "gfx $n (no screenshot): " + (Get-Content -Raw "$dir\net.out"); continue }
        $a = New-Object System.Drawing.Bitmap $want
        $o = New-Object System.Drawing.Bitmap $shot
        $msg = $null
        if ($a.Width -ne $o.Width -or $a.Height -ne $o.Height) { $msg = "size $($o.Width)x$($o.Height), QB64-PE $($a.Width)x$($a.Height)" }
        else {
            $bad = 0; $first = $null
            for ($y = 0; $y -lt $a.Height; $y++) {
                for ($x = 0; $x -lt $a.Width; $x++) {
                    if (($a.GetPixel($x, $y).ToArgb() -band 0xFFFFFF) -ne ($o.GetPixel($x, $y).ToArgb() -band 0xFFFFFF)) {
                        $bad++
                        if (-not $first) { $first = "($x,$y) QB64-PE {0:X6} ours {1:X6}" -f ($a.GetPixel($x, $y).ToArgb() -band 0xFFFFFF), ($o.GetPixel($x, $y).ToArgb() -band 0xFFFFFF) }
                    }
                }
            }
            if ($bad) { $msg = "$bad pixels differ, first at $first" }
        }
        $a.Dispose(); $o.Dispose()
        if ($msg) { $fail += "gfx $n $msg" } else { $pass++; "PASS  gfx $n" }
    }
}

""
"$pass passed, $($fail.Count) failed"
$fail | ForEach-Object { "FAIL  $_"; "" }
if ($fail.Count) { exit 1 }
