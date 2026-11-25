# SP Basic spike 3: the screen, graphics, sound and events

Done 2026-11-25. Goal: everything the QB64-PE corpus stopped at in spike 2 (two-thirds of real
programs reached SCREEN 7/12/13 within seconds): a real screen, the graphics statements, the
keyboard in a window, sound, ON TIMER / ON KEY, and the old hardware tricks.

## Result

**18 regression tests pass** (`tools\run-tests.ps1`): the 13 text tests (EVENTS and DIMELSE new)
and **6 graphics tests compared pixel by pixel with QB64-PE's own screen**:

| Graphics test | What it covers |
|---|---|
| TEXT80 | text mode as a picture: 16 colours on 8 backgrounds, LOCATE, comma zones, TAB/SPC, line wrap, VIEW PRINT scrolling, CP437 box characters (640x400, QB64-PE's 8x16 font) |
| GFX13 | SCREEN 13: all 256 colours, LINE/B/BF/STEP, CIRCLE with aspect, PAINT, PSET, PALETTE, VGA DAC via OUT &H3C8/&H3C9, POKE into A000, text in graphics, POINT |
| GFX12 | SCREEN 12: line styles, arcs and radius lines, PAINT with a tile, VIEW + WINDOW, DRAW |
| PAGES7 | SCREEN 7 page flipping: draw on page 1, PCOPY to page 0 |
| GETPUT | GET and PUT with PSET / PRESET / AND / OR / XOR |
| BLOADSPR | DEF SEG = VARSEG(array) with BSAVE and BLOAD, PEEK into an array, a whole SCREEN 13 picture BSAVEd from A000 and loaded back |

Beyond those, the graphics agent compared 8 primitive suites in SCREEN 13, 12, 7, 1, 9 and 2
against QB64-PE: all pixel-identical, except SCREEN 1/10 GET at widths that aren't a multiple of
4, where QB64-PE pads with a stale value and we keep the real pixels.

### The QB64-PE corpus (143 programs), 5 seconds each, no keyboard

| | Spike 2 | Spike 3 |
|---|---|---|
| compile to IL | 139 | 139 |
| .NET crash (an SP Basic bug) | 0 | **0** |
| stopped at a stub | 92 | **8** (5 VARSEG of a plain variable or string, 2 CALL ABSOLUTE, 1 setting TIME$) |
| still running at 5 s (games waiting for keys, demos) | 14 | **65** |
| ended normally | 6 | 9 |
| hit the output limit (fast text animations) | 5 | 15 |
| QB run-time error | 22 | 42: 31 asked for keyboard INPUT (none in the smoke run), 6 BLOAD data files that another corpus program creates first, 2 genuine QB errors in the program, 2 INTEGER overflows (see below), 1 missing folder |

Every program leaves a screenshot (`D:\spbasic-build\corpus\run\pN.bmp`); a contact sheet of them
shows Sokoban, a photo-like forest, plasma and Mandelbrot demos, game title screens and menus
drawn correctly.

## What was built

- **QbScreen** (the runtime owns the screen): every QB SCREEN mode, pages, text cells and
  palette-index pixels, default palettes, COLOR rules per mode, CLS 0/1/2, LOCATE with cursor,
  VIEW PRINT and scrolling, WIDTH (including 1<->2 and 7<->8 switches and 43/50/60-row modes),
  PCOPY, PALETTE and PALETTE USING, SCREEN(row, col), text drawn into graphics modes with the
  8x8 / 8x14 / 8x16 fonts, screen memory at B800 and A000, BMP screenshots.
- **Graphics.cs** (agent, ported from libqb): PSET, PRESET, LINE, CIRCLE, PAINT (colour and
  tile), DRAW, POINT, PMAP, VIEW, WINDOW, GET and PUT.
- **SpBasic.Forms**: the window. Runs the program on its own thread, shows the screen 4:3, keys to
  INKEY$ / INPUT$ / a line editor for INPUT and LINE INPUT, "Press any key to continue".
  `run-bas.ps1` builds windowed programs by default, `-Console` for text-only console programs.
- **Sound.cs** (agent): SOUND, PLAY (full MML, foreground and background), BEEP, PLAY(n); square
  wave through winmm waveOut; silent and instant with `SPBASIC_NO_SOUND`.
- **Events**: ON TIMER(n) GOSUB, ON KEY(n) GOSUB, TIMER and KEY(n) ON / OFF / STOP, KEY n, def$.
- **Hardware**: VGA DAC ports, retrace port 3DA and WAIT, DEF SEG / PEEK / POKE on screen memory,
  VARSEG / VARPTR of array elements, BLOAD / BSAVE (QB's 7-byte header format).
- **Language fixes found by the corpus**: static arrays exist from the start (DIM with constant
  bounds is a declaration, not a statement, so a DIM in an untaken ELSE still works); POKE stores
  the low byte; SCREEN 0,,apage,vpage doesn't reset WIDTH; arrays are stored first-subscript-
  fastest like QB's.

## Open questions and not done

- **Overflow checking: done (user's call).** `--no-checks` (`run-bas.ps1 -NoChecks`) makes INTEGER/LONG
  arithmetic wrap like BC without `/D`; `qbdemo.bas` now runs. See DECISIONS.md.
- ON TIMER / ON KEY are only checked in module-level code; events wait while a SUB runs.
- ON PLAY / ON COM / ON PEN / ON STRIG, joystick (STICK/STRIG), light pen, the mouse via
  CALL ABSOLUTE / INTERRUPT (QB64-era programs use `_MOUSE` instead).
- VARSEG / VARPTR / SADD of plain variables and strings.
- The window host is checked by running it (opens, draws, closes itself at a time limit) but
  keyboard play in the window was not exercised by a person yet; the VS IDE debugging check is
  still not done either.
