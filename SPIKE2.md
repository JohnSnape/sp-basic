# SP Basic spike 2: the rest of the non-graphics language

Done 2026-11-25. Goal (from the feasibility plan): STATIC, COMMON SHARED, arrays/$DYNAMIC, files
including FIELD, the full ON ERROR model, and a survey of QB64-PE's test programs.

## Result

**10 regression tests pass** (`tools\run-tests.ps1`), 4 of them new:

| Test | What it covers | Reference |
|---|---|---|
| FILES2 | RANDOM files with FIELD / LSET / RSET / GET / PUT, RANDOM with a TYPE variable, BINARY GET/PUT of INTEGER/LONG/SINGLE/DOUBLE/strings, SEEK, LOC, LOF, EOF, INPUT$ from a file, MKI$/MKL$/MKS$/MKD$ and CVI/CVL/CVS/CVD, MKDIR/CHDIR/NAME/KILL/RMDIR | QB64-PE: screen output **and the three data files byte-identical** |
| STATICS | SUB ... STATIC, STATIC statement (scalars and strings), OPTION BASE 1, ERASE of static and dynamic arrays, REDIM, `$DYNAMIC`, CLEAR, `$INCLUDE`, RESUME NEXT inside IF and loops | QB64-PE, 3 lines overridden for QB 4.5 |
| HANDLERS | ON ERROR set inside a SUB pointing at a module-level handler; RESUME NEXT continuing inside the SUB, also two calls deep | QB64-PE |
| LOCALERR | a handler label inside the SUB itself (QB 7.1-style extension) | hand-written |

ERRORS was reworked for the new error model (see below).

### The QB64-PE corpus (143 real programs, compile-only test set, kept local)

`tools\corpus.ps1 -Run` compiles every program with `--stubs`, builds all the C# as one library,
then runs each program for 5 seconds with no keyboard:

| | Spike 1 | Spike 2 |
|---|---|---|
| Get through the SP Basic compiler | 25 | **139** |
| Build to IL | not measured | **139** |
| .NET crash when run (an SP Basic bug) | not measured | **0** |

The 4 that don't compile: 3 use QB64-only syntax (`_UNSIGNED`, `&&`), and 1 declares `Y AS
INTEGER` and then uses `Y$`, which QB 4.5 also rejects.

What the 139 do in 5 seconds with no keyboard:

| Outcome | Programs |
|---|---|
| stopped at a stubbed feature (74 at SCREEN graphics, 10 VARSEG, 5 sound, 2 other graphics, 1 setting TIME$) | 92 |
| stopped with error 62 because they asked for keyboard INPUT | 20 |
| still running at 5 s (games waiting for keys, long calculations) | 14 |
| ended normally | 6 |
| hit the 200 KB output limit (fast text animations) | 5 |
| other QB errors | 2: a missing data folder (harness, now copied) and a missing settings file |

**Graphics are now clearly the biggest gap:** two-thirds of real programs reach SCREEN 7/12/13
within seconds. That's spike 3.

## What was built

- **Source handling:** `$INCLUDE` (nested, each file keeps its own `#line` path), `$DYNAMIC` /
  `$STATIC`, QB64-style ` _` line continuation, underscores inside names, control characters and
  the DOS Ctrl-Z end-of-file marker ignored.
- **STATIC:** `SUB x STATIC` and the STATIC statement make the variables class fields named
  `Proc_var`, so they keep their values between calls and show in the debugger.
- **Arrays:** REDIM, ERASE (static arrays are zeroed, dynamic ones freed and then error 9 if used),
  OPTION BASE, any number of dimensions, LBOUND/UBOUND.
- **CLEAR and RUN:** a generated `__Clear()` resets every variable; RUN restarts the program.
- **Files:** OPEN FOR RANDOM / BINARY (and the old `OPEN "R", #1, f$, 64` form), LEN =, ACCESS /
  LOCK / SHARED clauses accepted, FIELD, LSET/RSET, GET/PUT of the record buffer or of any
  variable including TYPE records (`[QbFixed(n)]` marks STRING * n elements so the runtime lays
  records out exactly like QB), SEEK statement and function, LOC, INPUT$ (keyboard and file),
  MKx$/CVx, LEN(variable) in bytes.
- **DOS:** CHDIR, MKDIR, RMDIR, NAME ... AS, SHELL, KILL.
- **Memory:** DEF SEG / PEEK / POKE on a 1 MB emulated memory image (nothing mapped to the
  screen yet; spike 3 maps B800/A000). FRE, SETMEM, LPOS answer plausible constants.
- **`--stubs`:** graphics, sound, ports, event trapping, CALL ABSOLUTE and QB64 `_KEYWORDS`
  compile to a run-time error 73 "Advanced feature unavailable: PSET graphics come in spike 3"
  instead of stopping the compile. Without the switch they're compile errors with the same text.
- **Test safety net:** `SPBASIC_TIME_LIMIT` / `SPBASIC_MAX_OUTPUT` make a program end itself;
  the test runner and the corpus run set them (added after a runaway test wrote 1.7 GB).

## The error-handling model changed

QB 4.5 has **one** active error handler for the whole program, and handler code must be at
module level. An error inside a SUB runs that handler, and RESUME NEXT continues **inside the
SUB**. Spike 1 unwound the SUB instead, so RESUME NEXT went back to the module. Now:

- `ON ERROR GOTO x` sets `Qb.OnErr` (global), whichever procedure runs it.
- Every procedure gets its own copy of each module-level handler block (compiled with the
  module's variables). A trapped error jumps to the copy inside the procedure's own frame, so
  RESUME, RESUME NEXT and ERR/ERL behave as in QB.
- `RESUME line` and `GOTO line` from a copy unwind to the module (`QbResumeAt`), which jumps there.
- A handler label inside the same SUB (QB 7.1 / later) works too, as an extension.
- ERL in a procedure without line numbers is the nearest line number above it in the source.

QB64-PE confirms the main behaviour (HANDLERS test). Two finer points are my reading of QB 4.5,
not checked on a real copy: ERL inside SUBs, and RESUME NEXT after an error in an IF condition
going on into the THEN branch (QB64-PE does that).

## Still not done

- Graphics, sound, ON KEY / ON TIMER event trapping, the ScreenGrid and WinForms host: spike 3.
- VS IDE check (breakpoints on `.BAS` lines, Locals): still not tried.
- FIELD on array elements or TYPE elements, INPUT # / LINE INPUT # on BINARY files, CHAIN,
  VARPTR/VARSEG/SADD, COMMON between chained programs.
- A STATIC SUB's `DIM` of an array runs once; QB64-PE reports "Duplicate definition" on the
  second call. QB 4.5's behaviour wasn't checked.
