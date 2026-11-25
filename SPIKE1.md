# SP Basic spike 1: QBasic → C# → .NET

Done 2026-11-25. Goal (from `language-ports\qbasic\QBASIC-FEASIBILITY.md`): `TESTQB.BAS`,
DEF FN included, compiles to C# and runs with output byte-identical to QB64-PE, with `#line`
mapping back to the `.BAS` file.

## Result

**Met.** Six regression tests pass (`tools\run-tests.ps1`):

| Test | What it covers | Reference |
|---|---|---|
| TESTQB | the spike program: TYPE, DIM SHARED, COMMON SHARED, DEF FN, GOSUB, SUB/FUNCTION with BYREF record and field arguments, PRINT USING, files, READ/DATA/RESTORE, ON ERROR/RESUME NEXT | QB64-PE, byte-identical screen output **and** TESTQB.DAT |
| NUMFMT | STR$ / PRINT of INTEGER, LONG, SINGLE, DOUBLE (exponents, `D` notation, `.5`), PRINT USING (`$$`, `**$`, `,`, `^^^^`, `+`, trailing `-`, `&`, `!`, `\ \`, `%` overflow, format reuse), RND after RANDOMIZE, string functions, WRITE, relational/logical operators | QB64-PE, one line overridden for QB 4.5 (`PRINT 1 / 3`) |
| CONTROL | SELECT CASE (lists, ranges, IS, strings), DO WHILE/UNTIL at either end, WHILE/WEND, `NEXT j, i`, STEP -3, EXIT FOR/DO, ON n GOTO/GOSUB, GOSUB inside a SUB, recursion, SWAP, CONST, SHARED, 2-D arrays, single-line IF/ELSE IF | QB64-PE |
| ERRORS | ERR/ERL, RESUME NEXT / RESUME line / RESUME (retry), an error inside a SUB caught by the module's handler, ERROR n, file errors 53 and 62, subscript 9, overflow 6 | hand-checked QB 4.5 (`ERRORS.qb45.out`) |
| DIVZERO | `\`, MOD and `/` by zero trapped as error 11 | hand-written QB 4.5 |
| UNHANDLED | an untrapped error reports "File not found (error 53) in line 9 of UNHANDLED.BAS", read from the PDB, which proves the `#line` mapping | hand-written |

## What was built

```
sp-basic\
  compiler\SpBasic.Compiler   spbasic.exe PROG.BAS OUTDIR  → OUTDIR\PROG.cs
     Lexer.cs     tokens; DATA kept raw, REM/' dropped, QB literal typing (7-digit SINGLE rule, &H, suffixes)
     Parser.cs    recursive descent: blocks, single-line IF, labels, DEFtype applied at parse time
     Ast.cs       syntax tree
     Emitter.cs   binding (scopes, SHARED, AS types, implicit arrays) + flat C# with #line
     Builtins.cs  48 built-in functions
  runtime\SpBasic.Runtime     the library every program references
     Qb.cs        conversions (half-even CINT, overflow 6), strings, VAL, RND, errors, Run()
     NumFormat.cs STR$ and PRINT USING, ported from libqb (MIT, see THIRD-PARTY-NOTICES.md)
     Channels.cs  PRINT/WRITE/INPUT to screen and files, keyboard INPUT with "Redo from start"
     QbArray.cs   arrays with QB bounds and ref element access
     Data.cs      READ / DATA / RESTORE
  tests\         *.BAS, expected\ (QB64-PE output cache), *.qb45 / *.qb45.out (QB 4.5 corrections)
  tools\run-tests.ps1   the oracle-compared suite
  tools\run-bas.ps1     compile and run one program
```

About 4,500 lines of C# and PowerShell: compiler, runtime and the two tool scripts.

## How a program becomes C#

- Each SUB, FUNCTION and DEF FN is a static method; module code is `MainModule()`.
- Everything inside a method is **flat**: labels and `goto` for loops, IF and SELECT. C# can't
  jump into a block, QB can jump anywhere, so the generated code has no blocks to jump into.
- GOSUB pushes a return number and RETURN jumps back through a `switch`. ON ERROR wraps the body in
  `for (;;) try { switch (__pc) ... } catch (QbError)`; RESUME re-enters through the same switch.
- BASIC names survive: `Items(i).Qty` is `Items[i].Qty`, `Count` is `Count`, `TYPE ItemRec` is
  `struct ItemRec`.

## Not done in spike 1 (next spikes)

- **Not checked in the Visual Studio IDE.** The PDB maps to `.BAS` lines (UNHANDLED proves it),
  but breaking on a `.BAS` line and the Locals window weren't tried. Module-level variables are
  static fields, so they show in Watch, not Locals. This belongs with the VS integration spike
  (SP COBOL's DTE test harness can be reused).
- STATIC, REDIM PRESERVE / ERASE, `$DYNAMIC`, `$INCLUDE`, CHAIN, RANDOM/BINARY files and FIELD,
  GET/PUT, INPUT$, LINE INPUT keyboard editing, ON KEY/TIMER, PEEK/POKE, SOUND/PLAY, graphics.
- PRINT comma zones and TAB aren't oracle-tested yet (QB64-PE's console mode hangs on them).
- The screen is System.Console; spike 3 moves it to SP COBOL's ScreenGrid with the WinForms renderer.
- RESUME NEXT after an error in an IF condition resumes at the first statement of the THEN
  branch; QB resumes after the IF. Rare, not handled yet.

## Running it

```
powershell -File tools\run-tests.ps1            # all tests (QB64-PE at D:\lp-build\qb64pe)
powershell -File tools\run-bas.ps1 tests\CONTROL.BAS
```
