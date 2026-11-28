# SP Basic inside real Visual Studio (an experimental instance: 2022 by default, -Version 18 for 2026).
#
#   powershell -ExecutionPolicy Bypass -File tools\build-editor.ps1 -Deploy [-Version 18]   # first
#   powershell -ExecutionPolicy Bypass -File editor\vs-test\run-vs-test.ps1 [-Version 18]
#
# Makes a project from the template (dotnet new qbasic), opens it in a Visual Studio window, and
# drives it through DTE automation only (no keystrokes or mouse input, so nothing can be typed
# into another window):
#   - the project builds,
#   - breakpoints set in Program.bas are hit (in the main program and in a SUB), the debugger
#     shows the BASIC file and line, the stack frame is the SUB, the Locals window has the SUB's
#     variables, and a Watch on a module-level variable gives its value,
#   - Step Over moves one BASIC statement at a time.
# Saves a picture of its own Visual Studio window (the editor colors) while stopped in the SUB,
# then closes Visual Studio.
param([int]$Version = 0)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\dte.ps1"

$dir = Join-Path $env:TEMP ('spbasic-vs-test-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
New-Item -ItemType Directory -Force $dir | Out-Null
Push-Location $dir
cmd /c "dotnet new qbasic -o Hello >nul 2>&1"
Pop-Location
if (-not (Test-Path "$dir\Hello\Program.bas")) { throw "dotnet new qbasic failed (run install.ps1 or install the template)" }
cmd /c "dotnet restore `"$dir\Hello\Hello.csproj`" >nul 2>&1"

$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
if ($Version) { $vs = & $vswhere -version "[$Version.0,$($Version + 1).0)" -latest -products * -property installationPath }
else {
    $vs = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VSSDK -property installationPath
    if (-not $vs) { $vs = & $vswhere -version '[17.0,19.0)' -latest -products * -property installationPath }
}
"Visual Studio: $vs"
$p = Start-Process "$vs\Common7\IDE\devenv.exe" -ArgumentList "/rootsuffix Exp `"$dir\Hello\Hello.csproj`"" -PassThru
$fail = 0
Add-Type -AssemblyName System.Drawing
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class Win {
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  public struct RECT { public int L, T, R, B; }
}
"@
function Save-WindowPicture([IntPtr]$h, [string]$path) {
    $r = New-Object Win+RECT
    [Win]::GetWindowRect($h, [ref]$r) | Out-Null
    $bmp = New-Object System.Drawing.Bitmap ($r.R - $r.L), ($r.B - $r.T)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $hdc = $g.GetHdc()
    [Win]::PrintWindow($h, $hdc, 2) | Out-Null    # PW_RENDERFULLCONTENT
    $g.ReleaseHdc($hdc); $g.Dispose()
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
}
function Check($name, [bool]$ok, $detail) {
    if ($ok) { "PASS  $name" } else { $script:fail++; "FAIL  $name`n      $detail" }
}
try {
    $dte = $null
    for ($i = 0; $i -lt 180 -and -not $dte; $i++) { Start-Sleep -Seconds 1; $dte = Get-Dte $p.Id }
    if (-not $dte) { throw "Visual Studio didn't register for automation" }
    for ($i = 0; $i -lt 120; $i++) {
        try { if ($dte.Solution.IsOpen -and $dte.Solution.Projects.Count -gt 0) { break } } catch {}
        Start-Sleep -Seconds 1
    }
    Start-Sleep -Seconds 5

    # ---- the editor
    $src = "$dir\Hello\Program.bas"
    Retry { $dte.ItemOperations.OpenFile($src) | Out-Null }
    Start-Sleep -Seconds 2
    # MEF editors report Language = "Plain Text" through DTE, so the colors are checked by a
    # picture of this Visual Studio window, taken below while stopped in the SUB
    Retry { $dte.MainWindow.WindowState = 1 }    # maximized
    $shot = Join-Path $PSScriptRoot ("editor-vs{0}.png" -f $(if ($Version) { $Version } else { 'latest' }))

    # ---- build
    Retry { $dte.Solution.SolutionBuild.Build($true) }
    $failedProjects = Retry { $dte.Solution.SolutionBuild.LastBuildInfo }
    Check 'the project builds in Visual Studio' ($failedProjects -eq 0) "$failedProjects project(s) failed"

    # ---- debugging
    Retry { $dte.Debugger.Breakpoints.Add('', $src, 12) | Out-Null }   # total = total + i
    Retry { $dte.Debugger.Breakpoints.Add('', $src, 19) | Out-Null }   # PRINT k; "squared is"; k * k
    function Wait-Break {
        for ($i = 0; $i -lt 120; $i++) {
            $m = Retry { $dte.Debugger.CurrentMode }
            if ($m -eq 2) { return $true }     # dbgBreakMode
            if ($m -eq 1 -and $i -gt 10) { return $false }   # design mode again: the program ended
            Start-Sleep -Milliseconds 500
        }
        $false
    }
    function Local($name) {
        Retry { foreach ($l in $dte.Debugger.CurrentStackFrame.Locals) { if ($l.Name -eq $name) { return $l.Value } } }
    }
    function Watch($expr) {
        # right after a break the evaluator can still be starting: ask again for a few seconds
        for ($i = 0; $i -lt 10; $i++) {
            $e = Retry { $dte.Debugger.GetExpression($expr, $true, 1000) }
            if ($e.IsValidValue) { return $e.Value }
            Start-Sleep -Milliseconds 500
        }
        "<invalid: $($e.Value)>"
    }
    function Get-Pos([string]$want) {
        # after a break or a step, wait (up to 10 s) until Visual Studio is in break mode with the
        # source file in front and the caret on the expected line
        for ($i = 0; $i -lt 20; $i++) {
            $pos = try { "{0}:{1}" -f $dte.ActiveDocument.Name, $dte.ActiveDocument.Selection.ActivePoint.Line } catch { ':' }
            $mode = try { $dte.Debugger.CurrentMode } catch { 0 }
            if ($mode -eq 2 -and $pos -ne ':' -and (-not $want -or $pos -eq $want)) { return $pos }
            Start-Sleep -Milliseconds 500
        }
        "$pos (debugger mode $mode)"
    }

    Retry { $dte.Debugger.Go($false) }
    $hit = Wait-Break
    Check 'breakpoint in the main program (Program.bas line 12) is hit' $hit 'no break'
    if ($hit) {
        Check 'the debugger shows Program.bas at line 12' (($pos = Get-Pos 'Program.bas:12') -eq 'Program.bas:12') "at $pos"
        Check 'Watch: i = 1, total = 0 (module-level variables)' ((Watch 'i') -eq '1' -and (Watch 'total') -eq '0') "i = $(Watch 'i'), total = $(Watch 'total')"
        Retry { $dte.Debugger.StepOver($true) }
        Check 'Step Over goes to NEXT i (line 13)' (($pos = Get-Pos 'Program.bas:13') -eq 'Program.bas:13') "at $pos"
        Retry { $dte.Debugger.Breakpoints.Item(1).Delete() }
        Retry { $dte.Debugger.Go($false) }
        $hit = Wait-Break
        Check 'breakpoint in SUB Squares (line 19) is hit' $hit 'no break'
        if ($hit) {
            $fn = Retry { $dte.Debugger.CurrentStackFrame.FunctionName }
            Check 'the debugger shows Program.bas at line 19' (($pos = Get-Pos 'Program.bas:19') -eq 'Program.bas:19') "at $pos"
            Check 'the stack frame is Squares' ($fn -match 'Squares') "function = $fn"
            Check 'Locals: k = 1, n = 5 (a parameter)' ((Local 'k') -eq '1' -and (Local 'n') -eq '5') "k = $(Local 'k'), n = $(Local 'n')"
            Check 'Watch: total = 55 after the loop' ((Watch 'total') -eq '55') "total = $(Watch 'total')"
            Start-Sleep -Seconds 3
            $p.Refresh()
            Save-WindowPicture $p.MainWindowHandle $shot
            Check 'picture of the editor at the breakpoint saved' ((Test-Path $shot) -and (Get-Item $shot).Length -gt 50000) $shot
            Retry { $dte.Debugger.StepOver($true) }
            Check 'Step Over: one F10 for the whole PRINT, to NEXT k (line 20)' (($pos = Get-Pos 'Program.bas:20') -eq 'Program.bas:20') "at $pos"
        }
        Retry { $dte.Debugger.Stop($true) }
    }
}
finally {
    # leave break mode first, or Visual Studio asks "stop debugging?" and Quit hangs
    try { if ($dte.Debugger.CurrentMode -ne 1) { $dte.Debugger.Stop($true) } } catch {}
    # opening a .csproj makes an unsaved solution: close it without saving, or Quit asks
    try { Retry { $dte.Solution.Close($false) } } catch {}
    try { Retry { $dte.Quit() } } catch { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue }
}
"$fail failed"
exit $fail
