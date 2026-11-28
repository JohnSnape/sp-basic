# SP Basic spike 4: Visual Studio

Done 2026-11-27. The goal was to write, build, run and debug QuickBASIC programs in Visual Studio
2022 and 2026, with nothing in the project but `.bas` files. The pieces (SDK, template, VSIX,
in-VS test, installer, release zip) come from SP Fortran's spike 4, adapted for BASIC.

## What a project looks like

```
dotnet new qbasic -o MyProg           (or File > New > Project > "QBasic App")
MyProg\MyProg.csproj                  <Project Sdk="SpBasic.Sdk/0.1.0-rc.1" />
MyProg\Program.bas                    the program
MyProg\nuget.config                   where SpBasic.Sdk comes from: %LOCALAPPDATA%\SP Basic\feed
```

- **The program.** The project's `.bas` file is the program. With several, the program is
  `Program.bas`, the one named like the folder, or `<BasicMain>`.
- **Include files.** `.bi` files are `$INCLUDE` files, and a change to one triggers a rebuild.
- **Where it runs.** By default the program runs in the SP Basic window (graphics, colours,
  sound, INKEY$). `<BasicConsole>true</BasicConsole>` makes it a plain console program instead.
- **Overflow.** `<BasicNoChecks>true</BasicNoChecks>` is the BC-without-/D switch: INTEGER and
  LONG overflow wraps around.
- **Running and debugging.** F5 runs the program in the project folder, so its data files are
  found there. Breakpoints go in the `.bas` file.

## The pieces

| Piece | Where | Built by |
|---|---|---|
| **SpBasic.Sdk**: an MSBuild SDK package with Sdk.props/targets, the `BasicCompile` task, `spbasic.exe`, `SpBasic.Runtime.dll` and `SpBasic.Forms.dll` | `sdk\SpBasic.Sdk` | `tools\package-sdk.ps1` → `dist\feed` and `%LOCALAPPDATA%\SP Basic\feed` |
| **SpBasic.Templates** (`dotnet new qbasic`) | `templates\qbasic-app` | `tools\package-templates.ps1` → `dist` |
| **SP Basic Editor**: a VSIX of MEF components only | `editor\SpBasic.Editor` | `tools\build-editor.ps1` → `dist\SpBasic.Editor.vsix` |
| installer and release zip | `tools\install.ps1`, `tools\make-release.ps1` | `dist\SpBasic-<version>.zip` |

### The compile task

- It runs `spbasic.exe` on the program before the C# compiler runs.
- For the window, it also writes the small start-up class that opens the SP Basic window and
  runs the program in it.
- Compiler messages become Error List entries at the BASIC file, line and column. A few common
  mistakes get a plain-English hint.
- It is skipped when nothing has changed.

### The editor

- It colours comments (`'` and REM), metacommands (`'$INCLUDE`, `REM $DYNAMIC`), keywords
  (including the operator words AND, MOD, ...), built-in functions (in italics), strings,
  numbers (`&H`, `&O`, `1.5D+3`, type suffixes), line numbers and labels (in bold), and DATA
  items.
- Every colour can be changed in Tools > Options > Fonts and Colors, under the entries starting
  with "QBasic".

### Debugging fixes made on the way, in the compiler's `#line` output

- **One F10 is one BASIC statement.** A PRINT becomes a C# block with one call per item, and a
  FOR sets three variables. Only the first C# statement is now a stepping point; the block's own
  opening brace is hidden too, since it was a stopping point of its own.
- **The yellow highlight covers the BASIC line's code.** The `#line (line, col) - (line, col)`
  span runs from the first character of the code to the last, without a trailing `'` comment.

## Verified

- **Headless.** `editor\SpBasic.Editor.Tests` checks the scanner on 70 cases. It also sweeps
  125,494 lines (719 files: the test programs, the template, and QB64-PE's tests folder) for
  well-formed tokens.
- **Regression and corpus.** The regression suite still passes 19/19. The corpus is unchanged:
  139 of 143 QB64-PE programs reach IL, and the other 4 use QB64-only features.
- **Clean install from the zip.** The template builds and runs, both in the window and on the
  console. A test program dropped into a project in place of `Program.bas` prints exactly its
  expected output. A syntax error is reported as `Program.bas(22,11): error SB0001: ...`.
- **Inside Visual Studio.** `editor\vs-test\run-vs-test.ps1 [-Version 18]` drives the
  experimental instance by DTE automation only. All 12 checks pass in **both Visual Studio 2022
  (17.14) and 2026 (18.0)**:
  - the project builds;
  - a breakpoint in the main program is hit at the right line;
  - a Watch on the module-level `i` and `total` gives their values;
  - Step Over goes to the next statement;
  - a breakpoint in the SUB is hit, and the stack frame is `Squares`;
  - the Locals window has `k` and the parameter `n`;
  - one F10 steps over a whole PRINT.

  The test saves a picture of its own window: `editor\vs-test\editor-vs18.png`.

Two things learned for the test script:
- Right after a break, Visual Studio can be slow to move the caret and start the expression
  evaluator, so the script waits for the expected line and a valid value.
- A busy Visual Studio sometimes returns nothing instead of an error, so `Retry` treats a null
  result as busy.

## Not done

- **Not installed into your own Visual Studio.** `install.ps1` does that. The tests used the
  experimental instances.
- **Module-level variables don't appear in the Locals window.** They are fields of the program
  class, so you see them through Watch, Autos, or by hovering over them.
- **Compiler temporaries are visible.** Locals shows names starting with `__` (FOR limits, the
  PRINT channel). Hiding them is a later job.
- **Watch uses C# syntax.** `A(3)` is `A[3]` on a QbArray. A BASIC expression evaluator is a
  larger project.
- **No multi-module programs.** QuickBASIC programs made of several separately compiled modules
  aren't supported: one `.bas` plus `$INCLUDE` files.
- **No IntelliSense**, and no QB-editor-style automatic capitalisation of keywords.
