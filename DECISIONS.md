# SP Basic: decisions log

Every design decision and trade-off, newest last. **User's call** marks decisions the user made;
the rest are engineering calls made during the spikes and can be revisited.

## 2026-11-25: before spike 1

- **User's call:** port QBasic after the feasibility checks of Harbour, Fortran and QBasic
  (reports in `D:\CALUDE CODE\language-ports`).
- **User's call:** check licences before writing any code. Result (`language-ports\qbasic\LICENSES.md`):
  our compiler is new MIT code; the runtime ports parts of QB64-PE's libqb (MIT, notice kept in
  `THIRD-PARTY-NOTICES.md`); QB64-PE's compiler is used only as a test oracle (its licence is not
  formally stated); FreeBASIC code is not used (GPL/LGPL); QB64-PE's test programs are not copied.
- **User's call:** the product is named **SP Basic** for GitHub. Code names are `SpBasic.*`.
- No existing BASIC front end is reused: FreeBASIC's `-lang qb` misses too much of QB 4.5 and
  QB64-PE writes C++ while it parses. The compiler is a new C# lexer + recursive-descent parser.

## Spike 1

- **Flat control flow everywhere.** Every procedure is emitted as one C# method in which all QB
  labels, loops and IF branches become top-level C# labels and `goto`s. Reason: C# can't `goto`
  into a block (SP COBOL spike 1's wall), and QB programs GOTO into and out of loops, GOSUB
  anywhere and RESUME NEXT to any statement. One lowering handles all of it. Stepping in VS is
  still per BASIC statement because every statement carries a `#line`. Structured C# for
  "clean" procedures can come later if it helps readability of the generated code.
- **GOSUB/RETURN and ON ERROR** use a dispatch `switch (__pc)` at the top of the method. A
  procedure with ON ERROR wraps its body in `for (;;) try { ... } catch (QbError) when (handler
  set)`; each statement records `__st = k`, so RESUME / RESUME NEXT jump back through the switch.
  Errors in a SUB without its own handler unwind to the caller's handler, as in QB.
- **Variables keep their BASIC names** in C#: module-level variables are static fields, SUB and
  FUNCTION variables are locals, TYPEs are C# structs with the same element names. `n$` and `n%`
  are different QB variables; when two collide the C# names get a type tag (`n_s`, `n_i`).
- **BYREF arguments** are C# `ref` parameters. An argument that isn't a variable of exactly the
  parameter's type is passed through `Qb.Tmp()` (a fresh cell), so the caller's value is safe,
  as in QB. Fixed-length strings are never passed by reference (they would lose their length).
- **Arrays** are `QbArray<T>` with QB bounds and a `ref` indexer, so `ShowItem Items(i)` passes
  the element itself and `Items(i).Qty = 5` writes in place. Up to 3 dimensions for now.
- **Number formatting is libqb's**, ported literally (STR$, PRINT of numbers, PRINT USING), and so
  are RND/RANDOMIZE. Results match QB64-PE byte for byte.
- **Fixed-length strings start as CHR$(0) bytes**, matching QB64-PE (`ASC` of a fresh
  `STRING * 4` is 0).
- **Redirected output behaves like QB64-PE's `$CONSOLE:ONLY`:** CLS writes a form feed, LOCATE and
  COLOR do nothing, no line wrapping. This is what makes the oracle comparison possible. On a
  real console CLS/LOCATE/COLOR work through System.Console (spike 3 moves to the ScreenGrid).
- **Test oracle:** QB64-PE 4.7.0 with `$CONSOLE:ONLY` prepended and END turned into SYSTEM.
  Where QB 4.5 and QB64-PE disagree, QB 4.5 wins, recorded per test in `tests\NAME.qb45`
  (line overrides with the reason). First case: `PRINT 1 / 3` is `.3333333` in QB 4.5 (INTEGER /
  INTEGER is SINGLE) but 16 digits in QB64-PE.
- **QB64-PE oracle limitation:** in `$CONSOLE:ONLY` mode with redirected output, PRINT with a
  comma zone loops forever writing spaces. Comma/TAB tests wait for spike 3's screen tests.
- **RANDOMIZE without an argument** seeds from TIMER instead of prompting for a seed as QB does.
- **DEF FN** is supported (QB64-PE doesn't support it, so `tests\TESTQB.qb64.BAS` rewrites it as a
  FUNCTION for the oracle only).
- **A name followed by a colon at the start of a line is a label**, even if a SUB has that name
  (`Counter: Counter` defines label Counter, then calls it once). That's QB 4.5's rule; QB64-PE
  treats it as a call. Tests use `CALL` to stay unambiguous.
- **`SHARED x` in a SUB links to the module's `x` even when the module declared it `AS LONG`**
  (QB 4.5 rule). QB64-PE makes a separate variable there. Tests write `SHARED x AS LONG`.
- **More QB 4.5 vs QB64-PE differences, decided for QB 4.5** (each recorded next to its test):
  division by zero is trappable error 11 (QB64-PE: fatal); `MID$(s, 0)` is error 5 (QB64-PE:
  allowed); INTEGER overflow is error 6 (QB64-PE: wraps).
- **Untrapped errors name the `.BAS` line**, found through the `#line` data in the PDB:
  "File not found (error 53) in line 9 of UNHANDLED.BAS". Friendlier than QB's "at address".
- **Compile errors use Visual Studio's format** (`file(line,col): error SB0001: message`) and QB's
  wording where QB has one ("FOR without NEXT", "Label not defined", "Argument-count mismatch").

## Spike 2

- **One global error handler, copied into every procedure.** QB 4.5 allows ON ERROR handlers only
  at module level and keeps one active handler for the whole program; RESUME NEXT after an error
  in a SUB continues inside the SUB. To do that without unwinding the SUB, each procedure
  carries a copy of every module-level handler block, compiled against module variables. RESUME
  or GOTO to a module line from a copy throws `QbResumeAt`, which the module catches. Costs some
  code size; gives QB's behaviour exactly (HANDLERS test, confirmed by QB64-PE).
- **Handler labels inside a SUB are allowed** (QB 7.1 style) even though QB 4.5 and QB64-PE reject
  them: they cost nothing extra and old PDS programs use them.
- **RESUME NEXT continues right after the failing statement's own code.** For IF/FOR/DO/SELECT that
  is after the header, so an error in an IF condition goes on into the THEN branch (QB64-PE
  agrees; QB 4.5 not checked). A statement that raises an error is abandoned; QB64-PE instead
  finishes an assignment with a default value (recorded in STATICS.qb45).
- **ERL in a procedure without line numbers** is the nearest line number above it in the source
  (QB's "closest preceding line" rule as I read it; not checked on a real QB 4.5).
- **`--stubs` compiler switch** for surveys: unsupported statements become run-time error 73
  ("Advanced feature unavailable"), QB's own number for it. Normal builds still refuse them at
  compile time, so a user never ships a program that silently can't draw.
- **Things QB 4.5 rejects stay rejected** even where QB64-PE accepts them: `DIM SHARED` inside a
  SUB, using `x$` after `x AS INTEGER`, DECLARE-less duplicate names. **Things QB 4.5 accepts that
  we were stricter about were relaxed:** a DECLARE with no matching SUB is fine until it's called.
- **QB64-isms accepted where harmless:** ` _` line continuation and underscores inside names
  (QB64 test programs use both). `_KEYWORDS` get a clear "QB64 extension" message.
- **Fixed-length strings in TYPEs carry `[QbFixed(n)]`**, and RANDOM/BINARY GET/PUT lay records out
  by reflection over the struct fields in declaration order. Variable-length strings in RANDOM
  records get QB's 2-byte length prefix. All checked byte for byte against QB64-PE (FILES2).
- **DEF SEG / PEEK / POKE** work on a 1 MB emulated memory image; unwritten memory reads 0, so
  keyboard-flag PEEKs see "no keys held". Screen memory mapping waits for the ScreenGrid.
- **Test safety net:** after a looping test wrote 1.7 GB, programs started by the test tools get
  `SPBASIC_TIME_LIMIT` and `SPBASIC_MAX_OUTPUT` and end themselves (exit codes 124 / 125). The
  tools never kill processes.
- **QB64-PE quirks met as an oracle:** it treats a comment that mentions `$INCLUDE` as the
  metacommand, needs `'$INCLUDE:'file'` with no space, and reports "Duplicate definition" when a
  STATIC SUB's DIM runs twice. Tests avoid all three.

## Spike 3

- **The runtime owns the screen** (`QbScreen`): SCREEN 0/1/2/7/8/9/10/11/12/13, pages, text cells
  and palette-index pixels, palettes, cursor, VIEW PRINT. A host only shows `RenderRgb()` and feeds
  keys, so a program behaves the same in the window, in a screenshot test or anywhere else
  (the SP COBOL rule, carried over).
- **Programs run in a window by default** (`SpBasic.Forms`, WinForms), like QBasic and QB64: the
  real 8x16 / 8x14 / 8x8 fonts, 320-wide and 200-line modes shown 4:3, "Press any key to continue"
  at the end. `run-bas.ps1 -Console` still builds a text-only console program. Redirected output
  without a screenshot request stays QB64-PE `$CONSOLE:ONLY`-compatible, so the text tests are
  unchanged.
- **Fonts and default palettes are QB64-PE's** (libqb tables, MIT), extracted byte for byte into
  `Data\*.bin` and embedded. That is why text and graphics screenshots match QB64-PE exactly.
- **Graphics are ported literally from libqb** (by an agent; Graphics.cs): every primitive is
  pixel-identical to QB64-PE in SCREEN 13, 12, 7, 1, 9 and 2, except SCREEN 1/10 GET at widths
  that are not a multiple of 4, where QB64-PE pads with a stale value and we keep the real pixels.
- **Arrays are stored first-subscript-fastest**, as in QB, so GET/PUT sprite tables like
  `sprites(0, i)` and PALETTE USING lay out exactly as old programs expect.
- **Graphics oracle:** QB64-PE runs each `tests\gfx` program with `$SCREENHIDE` and saves its
  screen with `_SAVEIMAGE` at END; ours saves the screen model (`SPBASIC_SCREENSHOT`); the runner
  compares every pixel. Hidden window, nothing appears on screen.
- **Hardware the old programs poke is emulated where it's common:** VGA DAC ports 3C7/3C8/3C9,
  retrace status 3DA (70 Hz; WAIT &H3DA shows the frame), screen memory at B800 (text) and A000
  (SCREEN 13) for PEEK/POKE. Other ports are accepted and ignored.
- **Sound** (by an agent; Sound.cs): square wave through winmm waveOut, QB's MML with QB 4.5
  limits (O 0-6, T 32-255, L 1-64, N 0-84). Two calls that differ from QB64-PE: N n uses the
  same scale as the note letters (N34 = 440 Hz; QB64-PE is 11 semitones higher, looks like a
  bug), and each dot multiplies the length by 1.5. `SPBASIC_NO_SOUND` makes sound silent and
  instant for tests; PLAY(n) then counts down so `DO WHILE PLAY(0)` loops still end.
- **ON TIMER / ON KEY** are checked between module-level statements and on every loop's way back;
  while a SUB runs, events wait until it returns to module code (simpler than copying event
  handlers into every SUB the way error handlers are; QB checks inside SUBs too). The handler's
  RETURN re-enables the event. ON PLAY / ON COM / ON PEN / ON STRIG are not supported.
- **CLS with a graphics VIEW set clears only the viewport**, as in QB.
- **User's call (2026-11-25): a BC-style `--no-checks` switch.** The QBasic editor stops with
  Overflow (error 6) on INTEGER/LONG arithmetic overflow, and that stays the default. Programs
  compiled with QuickBASIC's BC without `/D` never checked, and QB64-PE never checks, so some old
  demos (`qbdemo.bas`: `y320 = y * 320`) only ever ran that way. `spbasic --no-checks` /
  `run-bas.ps1 -NoChecks` makes INTEGER and LONG arithmetic (+, -, *, unary minus, ABS) wrap
  around. Deliberately still checked: array bounds (in BC that meant writing over memory; here it
  stays error 9) and conversions such as assigning 40000.5 to an INTEGER. A FOR counter that would
  step past its type's range ends the loop instead of wrapping back into it, as in QB64-PE.
  Tests pass switches through `tests\NAME.flags` (NOCHECKS test, compared with QB64-PE).

## Spike 4 (Visual Studio), 2026-11-27

- **User's call (2026-11-27): give SP Basic the Visual Studio treatment SP Fortran had.**
- **Same shape as SP COBOL and SP Fortran.** The parts are:
  - an MSBuild SDK package (`<Project Sdk="SpBasic.Sdk/0.1.0-rc.1" />`) in a local feed,
    `%LOCALAPPDATA%\SP Basic\feed`;
  - a `dotnet new qbasic` template;
  - a MEF-only VSIX;
  - `tools\install.ps1`;
  - `tools\make-release.ps1`, which builds a zip of all of them.
- **Version 0.1.0-rc.1** on both packages, and the template's project file pins that SDK
  version. The VSIX is 0.1.0, because VSIX versions must be numeric.
- **One program per project.** The program is the only `.bas` file, else `Program.bas`, else
  the one named like the folder, else `<BasicMain>`. Anything else is an error that says what
  to do. QuickBASIC programs made of several modules aren't supported (the compiler takes one
  file plus `$INCLUDE`s).
- **The window is the default** (net9.0-windows WinExe referencing SpBasic.Forms), as with
  `run-bas.ps1`: QBasic programs expect a screen. `<BasicConsole>true</BasicConsole>` gives a
  net9.0 console exe. The window's start-up class is generated by the compile task, so the
  project holds only BASIC. Sdk.props defaults OutputType to Exe; otherwise the .NET SDK makes
  it Library before Sdk.targets can choose WinExe.
- **The template's launch profile runs in the project folder**, so OPEN finds data files kept
  next to the program.
- **`#line` changes in the compiler:**
  - only a BASIC statement's first C# statement is a stepping point;
  - a leading `{` is hidden;
  - the span form gives the highlight the BASIC line's columns.

  The regression suite (19/19) and the corpus (139/143 to IL) are unchanged.
- **The editor's keyword list is its own copy**, taken from QB 4.5's reserved words rather than
  the parser's list, because the editor also colours words the parser treats as names or
  built-ins.
