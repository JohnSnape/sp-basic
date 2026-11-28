# SP Basic

QuickBASIC 4.5 / QBasic 1.1 for .NET. Build and run your `.BAS` programs with the .NET SDK, in
a QBasic-style window with graphics, colours, sound and INKEY$. Debug them in Visual Studio 2022
or 2026: breakpoints, stepping and Locals work on the BASIC source, not on generated code.

It is a sister project of [SP COBOL](https://github.com/JohnSnape/sp-cobol) and
[SP Fortran](https://github.com/JohnSnape/sp-fortran).

**Status: release candidate 0.1.0-rc.1.** Please try your own programs on it and
[report what goes wrong](https://github.com/JohnSnape/sp-basic/issues): a program that won't
compile, behaves differently from QuickBASIC or QBasic, or crashes.

## How well it works

- **The language:** all of QuickBASIC 4.5 / QBasic 1.1:
  - SUBs, FUNCTIONs, DEF FN and user TYPEs;
  - sequential, RANDOM and BINARY files, FIELD;
  - ON ERROR / RESUME (global, as in QB 4.5);
  - ON TIMER / ON KEY;
  - `$INCLUDE`, `$DYNAMIC` arrays, PRINT USING.
- **Graphics:** every SCREEN mode, with PSET, LINE, CIRCLE, PAINT, DRAW, GET/PUT, VIEW and
  WINDOW, palettes and pages. The output is pixel-identical to QB64-PE.
- **Sound:** SOUND, PLAY and BEEP.
- **DOS-era tricks:** PEEK/POKE on screen memory, BLOAD/BSAVE, and the VGA ports.
- **Agreement with QuickBASIC:**
  - Text output matches QB64-PE byte for byte. Where QB64-PE and QuickBASIC 4.5 differ,
    QuickBASIC wins.
  - Of the 143 test programs that come with QB64-PE, 139 compile (the other 4 use QB64-only
    features) and none crash.
- **Visual Studio:** the editor extension colours BASIC: keywords, built-in functions, strings,
  numbers, line numbers and labels, comments and `'$` metacommands.

## Install

You need Windows 10 or 11 and the [.NET 9 SDK](https://dot.net). Visual Studio 2022 or 2026 is
optional.

1. Download `SpBasic-0.1.0-rc.1.zip` from the
   [Releases page](https://github.com/JohnSnape/sp-basic/releases) and unzip it.
2. Close Visual Studio, then run:

   ```
   powershell -ExecutionPolicy Bypass -File install.ps1
   ```

   It puts the compiler package in `%LOCALAPPDATA%\SP Basic\feed`, installs the project
   template, and starts Visual Studio's extension installer, which asks before installing.
   Add `-NoEditor` to skip the Visual Studio part.

## Your first program

```
dotnet new qbasic -o Hello
cd Hello
dotnet run
```

In Visual Studio, use File > New > Project > **QBasic App**. F5 runs the program, and you set
breakpoints by clicking in the margin of the `.bas` file.

To run an old program, make a project and replace `Program.bas` with your file. Keep its data
files in the project folder, because that's where the program runs. `.BI` files next to it
are `$INCLUDE` files. You can set these options in a `<PropertyGroup>` in the project file:

| Option | Effect |
|---|---|
| `<BasicConsole>true</BasicConsole>` | a plain console program (text only) instead of the SP Basic window |
| `<BasicNoChecks>true</BasicNoChecks>` | INTEGER/LONG overflow wraps around, as in programs compiled with QuickBASIC's BC (without `/D`); for old demos that only ever ran compiled |
| `<BasicMain>GAME.BAS</BasicMain>` | which `.bas` is the program, if the folder has several |

## Known limits

- **Not supported:**
  - ON PLAY, ON COM, ON PEN and ON STRIG;
  - joysticks and the light pen;
  - CALL ABSOLUTE and CALL INTERRUPT (so no mouse);
  - VARSEG/VARPTR/SADD of plain variables and strings;
  - QB64's `_` keywords.
- **Events inside SUBs:** ON TIMER and ON KEY events are handled between module-level
  statements, so an event waits while a SUB runs.
- **One module per program:** a program is one `.bas` file plus its `$INCLUDE` files.
  QuickBASIC programs made of several separately compiled modules aren't supported yet.
- **In the debugger:**
  - Module-level variables don't appear in Locals; use Watch, Autos or hover over them.
  - Locals also shows compiler temporaries whose names start with `__`.
  - Watch uses C# syntax, so array element `A(3)` is `A[3]`.
- **No IntelliSense.**
- **Testing:** keyboard play in the window hasn't had much testing by people yet. It has been
  tested on Windows only.

## Building from source

- `tools\make-release.ps1` builds the SDK package, the template and the VSIX into `dist\`, and
  zips them.
- `tools\run-bas.ps1 PROGRAM.BAS` compiles and runs a program straight from the source tree.
  Its switches are `-Console`, `-NoChecks` and `-NoRun`.
- `tools\run-tests.ps1` runs the regression suite against QB64 Phoenix Edition, the reference.
  It needs `qb64pe.exe` under `D:\lp-build\qb64pe\qb64pe`.
- `tools\corpus.ps1 [-Run]` compiles (and runs) a folder of programs.
- `editor\vs-test\run-vs-test.ps1 [-Version 18]` drives a Visual Studio experimental instance.

How it was built is described in [SPIKE1.md](SPIKE1.md) through [SPIKE4.md](SPIKE4.md), and
design decisions are logged in [DECISIONS.md](DECISIONS.md).

## Licence

MIT (see [LICENSE](LICENSE)). Parts of the runtime are ported from QB64-PE's libqb, also under
MIT. See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
