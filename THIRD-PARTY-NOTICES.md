# Third-party notices

SP Basic's own code is MIT-licensed (see LICENSE). Parts of the runtime are ported from
QB64 Phoenix Edition's runtime library, libqb:

- `runtime/SpBasic.Runtime/NumFormat.cs`: STR$ for SINGLE/DOUBLE (libqb `qbs_str.cpp`) and the
  PRINT USING engine (libqb `libqb.cpp`, `print_using`)
- `runtime/SpBasic.Runtime/Qb.cs`: RND and RANDOMIZE (libqb `func_rnd`, `sub_randomize`)
- `runtime/SpBasic.Runtime/Data/*.bin`: the 8x8 and 8x16 character sets and the default
  256-colour and 64-colour (EGA) palettes, extracted byte for byte from libqb's embedded tables
- `runtime/SpBasic.Runtime/QbScreen.cs`: SCREEN mode table, default palettes per mode, PALETTE
  colour conversion
- `runtime/SpBasic.Runtime/Graphics.cs`: PSET, LINE, CIRCLE, PAINT, DRAW, POINT, PMAP, VIEW,
  WINDOW and graphics GET/PUT (libqb `sub_pset`, `sub_line`, `sub_circle`, `sub_paint`,
  `sub_draw` and the coordinate mapping)
- `runtime/SpBasic.Runtime/Sound.cs`: the PLAY music-string parser follows QB64-PE's
  `MMLPlayer::Play` (parts/audio/audio.cpp)

Their licence:

```
--------------------------------------------------------------------------------
License of QB64-PE runtime:

Copyright 2007-2022 Galleon & The QB64 Team
Copyright 2022-2023 QB64 Phoenix Edition Team

Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
```
