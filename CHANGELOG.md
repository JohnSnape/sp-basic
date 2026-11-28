# Changes

## 0.1.0-rc.1 (2026-11-27)

The first release candidate, for testing.

- **Language:** the QuickBASIC 4.5 / QBasic 1.1 language:
  - files: sequential, RANDOM, BINARY, FIELD;
  - error handling: ON ERROR / RESUME;
  - events: ON TIMER / ON KEY;
  - every SCREEN mode, with graphics pixel-identical to QB64-PE;
  - sound: SOUND / PLAY / BEEP;
  - memory and screen access: PEEK/POKE on screen memory, BLOAD/BSAVE.
- **Window:** programs run in a QBasic-style window, or as a plain console program.
- **Build:** the `SpBasic.Sdk` MSBuild SDK and the `dotnet new qbasic` template.
- **Visual Studio 2022/2026:** an editor extension that colours BASIC. In the debugger,
  breakpoints, stepping and Locals work on the BASIC source.
