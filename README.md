# SP Basic

QuickBASIC 4.5 / QBasic 1.1 programs compiled to .NET: `.BAS` → C# (with `#line`, so the debugger
shows your BASIC) → IL. A sister project of SP COBOL.

Status: **spike 3**: the whole QuickBASIC 4.5 language including graphics (pixel-identical to QB64-PE),
sound and events, in a window. 139 of 143 QB64-PE test programs compile; none crash. See `SPIKE1.md`,
`SPIKE2.md` and `SPIKE3.md`
for what works and what's next, and `DECISIONS.md` for every design choice.

```
powershell -File tools\run-bas.ps1 tests\CONTROL.BAS     # compile and run a program
powershell -File tools\run-tests.ps1                     # regression suite against QB64-PE
powershell -File tools\run-bas.ps1 OLDDEMO.BAS -NoChecks # INTEGER overflow wraps, like QuickBASIC's BC without /D
powershell -File tools\corpus.ps1 -Run                   # compile + 5-second run of a folder of programs
```

Requires the .NET 9 SDK. The test suite also needs QB64 Phoenix Edition as the reference
(`D:\lp-build\qb64pe\qb64pe\qb64pe.exe`).

Licence: MIT (`LICENSE`). Parts of the runtime are ported from QB64-PE's libqb, also MIT; see
`THIRD-PARTY-NOTICES.md`.
