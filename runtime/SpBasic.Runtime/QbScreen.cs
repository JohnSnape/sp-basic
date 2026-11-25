// The screen model: SCREEN modes, pages, text cells and graphics pixels, palettes, PRINT on
// the screen, CLS / COLOR / LOCATE / VIEW PRINT / PALETTE / PCOPY.
// Mode table, default palettes and the 8x8 / 8x16 fonts come from QB64-PE's libqb (MIT,
// see THIRD-PARTY-NOTICES.md); the fonts and palettes are the files in Data\.
//
// The runtime owns the screen: a host (window, screenshot) only shows RenderRgb() and feeds
// keys in. So a program behaves the same however it is shown.
using System;
using System.IO;
using System.Reflection;

namespace SpBasic.Runtime
{
    /// <summary>One screen page: text cells (SCREEN 0) or palette-index pixels (graphics).</summary>
    public sealed class QbPage
    {
        public byte[] Pixels;   // graphics: one byte per pixel, a palette index
        public ushort[] Cells;  // text: character | attribute << 8
    }

    public sealed partial class QbScreen
    {
        public readonly object Sync = new object();

        public int Mode;               // 0, 1, 2, 7, 8, 9, 10, 11, 12, 13
        public int Width, Height;      // graphics: pixels; text: columns and rows
        public int Cols, Rows;         // text grid
        public int FontH;              // 8, 14 or 16
        public int ColorMask;          // highest palette index of the mode
        public QbPage[] Pages;
        public int ActivePage, VisualPage;
        public readonly uint[] Pal = new uint[256];   // 0xRRGGBB per attribute

        // text cursor (1-based), VIEW PRINT range, colours
        public int CurRow = 1, CurCol = 1;
        public int TopRow = 1, BottomRow = 25;
        public int Fg = 7, Bg = 0;
        public bool CursorVisible;

        /// <summary>Bumped on every change, so a host knows when to repaint.</summary>
        public volatile int Version;

        static readonly byte[] font8 = Load("charset8x8.bin");
        static readonly byte[] font16 = Load("charset8x16.bin");
        static readonly uint[] palette256 = LoadPal("palette256.bin");
        static readonly uint[] palette64 = LoadPal("palette64.bin");

        static byte[] Load(string name)
        {
            var asm = typeof(QbScreen).Assembly;
            using (var s = asm.GetManifestResourceStream("SpBasic.Runtime.Data." + name))
            {
                var ms = new MemoryStream();
                s.CopyTo(ms);
                return ms.ToArray();
            }
        }

        static uint[] LoadPal(string name)
        {
            var b = Load(name);
            var p = new uint[b.Length / 4];
            for (int i = 0; i < p.Length; i++) p[i] = BitConverter.ToUInt32(b, i * 4) & 0xFFFFFF;
            return p;
        }

        public QbScreen() { SetMode(0, 80, 25); }

        public bool Text => Mode == 0;
        QbPage Page => Pages[ActivePage];

        // ================= modes =================

        /// <summary>SCREEN mode (and WIDTH for text). Clears the screen and resets colours.</summary>
        public void SetMode(int mode, int textCols = 0, int textRows = 0)
        {
            lock (Sync)
            {
                int pages;
                switch (mode)
                {
                    case 0:
                        Cols = textCols > 0 ? textCols : 80;
                        Rows = textRows > 0 ? textRows : 25;
                        Width = Cols; Height = Rows;
                        FontH = Rows >= 43 ? 8 : 16;
                        ColorMask = 15; pages = Cols == 40 ? 8 : 4; Fg = 7; break;
                    case 1: Width = 320; Height = 200; FontH = 8; ColorMask = 3; pages = 1; Fg = 3; break;
                    case 2: Width = 640; Height = 200; FontH = 8; ColorMask = 1; pages = 1; Fg = 1; break;
                    case 7: Width = 320; Height = 200; FontH = 8; ColorMask = 15; pages = 8; Fg = 15; break;
                    case 8: Width = 640; Height = 200; FontH = 8; ColorMask = 15; pages = 4; Fg = 15; break;
                    case 9: Width = 640; Height = 350; FontH = 14; ColorMask = 15; pages = 2; Fg = 15; break;
                    case 10: Width = 640; Height = 350; FontH = 14; ColorMask = 3; pages = 2; Fg = 3; break;
                    case 11: Width = 640; Height = 480; FontH = 16; ColorMask = 1; pages = 1; Fg = 1; break;
                    case 12: Width = 640; Height = 480; FontH = 16; ColorMask = 15; pages = 1; Fg = 15; break;
                    case 13: Width = 320; Height = 200; FontH = 8; ColorMask = 255; pages = 1; Fg = 15; break;
                    default: throw new QbError(5);
                }
                if (mode != 0)
                {
                    Cols = Width / 8;
                    Rows = Height / FontH;
                }
                Mode = mode;
                Bg = 0;
                Pages = new QbPage[pages];
                for (int i = 0; i < pages; i++)
                {
                    Pages[i] = new QbPage();
                    if (mode == 0)
                    {
                        Pages[i].Cells = new ushort[Cols * Rows];
                        for (int k = 0; k < Pages[i].Cells.Length; k++) Pages[i].Cells[k] = 0x0720;
                    }
                    else Pages[i].Pixels = new byte[Width * Height];
                }
                ActivePage = VisualPage = 0;
                RestorePalette();
                TopRow = 1; BottomRow = Rows;
                CurRow = 1; CurCol = 1;
                ResetGraphics();
                Version++;
            }
        }

        /// <summary>WIDTH , rows in SCREEN 9-12: a smaller font, more text rows; clears the screen.</summary>
        public void SetTextRows(int rows, int fontH)
        {
            lock (Sync)
            {
                FontH = fontH;
                Rows = rows;
                foreach (var pg in Pages) Array.Clear(pg.Pixels, 0, pg.Pixels.Length);
                TopRow = 1; BottomRow = Rows; CurRow = 1; CurCol = 1;
                Version++;
            }
        }

        /// <summary>SCREEN mode, colorswitch, apage, vpage: page selection without a mode change.</summary>
        public void SetPages(int active, int visual)
        {
            lock (Sync)
            {
                if (active >= 0) { if (active >= Pages.Length) throw new QbError(5); ActivePage = active; }
                if (visual >= 0) { if (visual >= Pages.Length) throw new QbError(5); VisualPage = visual; }
                Version++;
            }
        }

        public void PCopy(int src, int dst)
        {
            lock (Sync)
            {
                if (src < 0 || dst < 0 || src >= Pages.Length || dst >= Pages.Length) throw new QbError(5);
                if (Text) Array.Copy(Pages[src].Cells, Pages[dst].Cells, Pages[src].Cells.Length);
                else Array.Copy(Pages[src].Pixels, Pages[dst].Pixels, Pages[src].Pixels.Length);
                Version++;
            }
        }

        // ================= palette =================

        public void RestorePalette()
        {
            Array.Clear(Pal, 0, Pal.Length);
            switch (Mode)
            {
                case 1: Pal[0] = palette256[0]; Pal[1] = palette256[3]; Pal[2] = palette256[5]; Pal[3] = palette256[7]; break;
                case 2: case 11: Pal[0] = 0; Pal[1] = 0xFFFFFF; break;
                case 9:
                    {
                        int[] ega = { 0, 1, 2, 3, 4, 5, 20, 7, 56, 57, 58, 59, 60, 61, 62, 63 };
                        for (int i = 0; i < 16; i++) Pal[i] = palette64[ega[i]];
                        break;
                    }
                case 10: Pal[0] = 0; Pal[1] = 0x808080; Pal[2] = 0x808080; Pal[3] = 0xFFFFFF; break;
                case 13: Array.Copy(palette256, Pal, 256); break;
                default: Array.Copy(palette256, Pal, 16); break;
            }
            Version++;
        }

        static uint Vga6(int v) => (uint)Math.Round(v * 4.063492f - 0.4999999f, MidpointRounding.ToEven);

        /// <summary>PALETTE attribute, colour (colour as each mode reads it).</summary>
        public void Palette(int attribute, long color)
        {
            lock (Sync)
            {
                attribute &= 255;
                switch (Mode)
                {
                    case 13: case 12: case 11:
                        if (Mode == 12 && attribute > 15) throw new QbError(5);
                        if (Mode == 11 && attribute > 1) throw new QbError(5);
                        if ((color & 0xFFC0C0C0) != 0 || color < 0) throw new QbError(5);
                        uint r = Vga6((int)(color & 63)), g = Vga6((int)((color >> 8) & 63)), b = Vga6((int)((color >> 16) & 63));
                        Pal[attribute] = (r << 16) | (g << 8) | b;
                        break;
                    case 1: case 2:
                        if (attribute > ColorMask || color < 0 || color > 15) throw new QbError(5);
                        Pal[attribute] = palette256[color];
                        break;
                    default:
                        // EGA-style modes (0, 7, 8, 9): colour is one of the 64 EGA colours
                        if (attribute > 15 || color < 0 || color > 63) throw new QbError(5);
                        Pal[attribute] = Mode == 9 || Mode == 0 ? palette64[color] : palette64[Ega16To64(color)];
                        break;
                }
                Version++;
            }
        }

        // modes 7 and 8 take PALETTE colours 0-15 in the 16-colour CGA meaning
        static int Ega16To64(long c) { int[] map = { 0, 1, 2, 3, 4, 5, 20, 7, 56, 57, 58, 59, 60, 61, 62, 63 }; return c < 16 ? map[c] : (int)c; }

        /// <summary>VGA DAC (OUT &amp;H3C8 / &amp;H3C9): set one entry from 6-bit components.</summary>
        public void SetDac(int index, int r6, int g6, int b6)
        {
            lock (Sync)
            {
                Pal[index & 255] = (Vga6(r6 & 63) << 16) | (Vga6(g6 & 63) << 8) | Vga6(b6 & 63);
                Version++;
            }
        }

        public void GetDac(int index, out int r6, out int g6, out int b6)
        {
            uint c = Pal[index & 255];
            r6 = (int)((c >> 16) & 255) >> 2; g6 = (int)((c >> 8) & 255) >> 2; b6 = (int)(c & 255) >> 2;
        }

        // ================= COLOR / CLS / LOCATE =================

        public void Color(int fg, int bg)
        {
            lock (Sync)
            {
                switch (Mode)
                {
                    case 0:
                        if (fg >= 0) { if (fg > 31) throw new QbError(5); Fg = fg; }
                        if (bg >= 0) { if (bg > 15) throw new QbError(5); Bg = bg & 7; }
                        break;
                    case 1:
                        // COLOR background, palette
                        if (fg >= 0) { if (fg > 255) throw new QbError(5); Pal[0] = palette256[fg & 15]; }
                        if (bg >= 0)
                        {
                            if ((bg & 1) == 0) { Pal[1] = palette256[2]; Pal[2] = palette256[4]; Pal[3] = palette256[6]; }
                            else { Pal[1] = palette256[3]; Pal[2] = palette256[5]; Pal[3] = palette256[7]; }
                        }
                        break;
                    case 2: case 11:
                        throw new QbError(5);
                    case 7: case 8: case 9:
                        if (fg >= 0) { if (fg > 15) throw new QbError(5); Fg = fg; }
                        if (bg >= 0) { if (bg > 15) throw new QbError(5); Bg = bg; }
                        break;
                    case 10:
                        if (fg >= 0) { if (fg > 3) throw new QbError(5); Fg = fg; }
                        if (bg >= 0) { if (bg > 8) throw new QbError(5); Bg = bg; }
                        break;
                    default: // 12, 13
                        if (fg >= 0) { if (fg > ColorMask) throw new QbError(5); Fg = fg; }
                        if (bg >= 0) { if (bg > ColorMask) throw new QbError(5); Bg = bg; }
                        break;
                }
                Version++;
            }
        }

        /// <summary>CLS [n]: -1 = everything (and VIEW), 0 = whole screen, 1 = graphics viewport, 2 = text window.</summary>
        public void Cls(int what = -1)
        {
            lock (Sync)
            {
                if (Text || what == 2)
                {
                    ClearTextRows(what == 2 || (Text && what != 0) ? TopRow : 1, what == 2 || (Text && what != 0) ? BottomRow : Rows);
                    if (Text && what == 0) { TopRow = 1; BottomRow = Rows; }
                    CurRow = what == 2 || Text ? TopRow : 1; CurCol = 1;
                }
                else if (what == 1 || (what == -1 && ViewportSet()))
                {
                    // CLS 1, or plain CLS while a graphics VIEW is set: only the viewport (as QB)
                    ClearViewport();
                }
                else
                {
                    var px = Page.Pixels;
                    byte bg = (byte)BackgroundIndex();
                    for (int i = 0; i < px.Length; i++) px[i] = bg;
                    CurRow = TopRow; CurCol = 1;
                    ResetGraphicsCursor();
                }
                Version++;
            }
        }

        /// <summary>Is a graphics VIEW smaller than the whole screen in force?</summary>
        bool ViewportSet() => !Text && (viewX1 != 0 || viewY1 != 0 || viewX2 != Width - 1 || viewY2 != Height - 1);

        /// <summary>The palette index used to fill backgrounds in graphics modes.</summary>
        int BackgroundIndex() => Mode == 7 || Mode == 8 || Mode == 9 || Mode == 12 || Mode == 13 ? Bg & ColorMask : 0;

        public void Locate(int row, int col, int cursor)
        {
            lock (Sync)
            {
                if (row >= 0)
                {
                    if (row < 1 || row > Rows) throw new QbError(5);
                    CurRow = row;
                }
                if (col >= 0)
                {
                    if (col < 1 || col > Cols) throw new QbError(5);
                    CurCol = col;
                }
                if (cursor >= 0) CursorVisible = cursor != 0;
                Version++;
            }
        }

        /// <summary>VIEW PRINT [top TO bottom]</summary>
        public void ViewPrint(int top, int bottom)
        {
            lock (Sync)
            {
                if (top < 0) { TopRow = 1; BottomRow = Rows; }
                else
                {
                    if (top < 1 || bottom > Rows || top > bottom) throw new QbError(5);
                    TopRow = top; BottomRow = bottom;
                }
                CurRow = TopRow; CurCol = 1;
            }
        }

        // ================= text output =================

        /// <summary>Write PRINT output at the cursor: CR/LF move, other characters are drawn.</summary>
        public void Write(string s)
        {
            lock (Sync)
            {
                for (int i = 0; i < s.Length; i++)
                {
                    char c = s[i];
                    if (c == '\r')
                    {
                        NewLine();
                        if (i + 1 < s.Length && s[i + 1] == '\n') i++;
                        continue;
                    }
                    if (c == '\n') { NewLine(); continue; }
                    if (c == '\f') { Cls(); continue; }
                    if (CurCol > Cols) NewLine();
                    PutChar(CurRow, CurCol, c);
                    CurCol++;
                }
                Version++;
            }
        }

        public void NewLine()
        {
            CurCol = 1;
            if (CurRow < BottomRow) CurRow++;
            else if (CurRow == BottomRow) ScrollUp();
            else CurRow = Math.Min(CurRow + 1, Rows);
        }

        void ScrollUp()
        {
            if (Text)
            {
                var cells = Page.Cells;
                Array.Copy(cells, TopRow * Cols, cells, (TopRow - 1) * Cols, (BottomRow - TopRow) * Cols);
                ClearTextRows(BottomRow, BottomRow);
            }
            else
            {
                var px = Page.Pixels;
                int top = (TopRow - 1) * FontH, bottom = BottomRow * FontH;
                Array.Copy(px, (top + FontH) * Width, px, top * Width, (bottom - top - FontH) * Width);
                byte bg = (byte)BackgroundIndex();
                for (int i = (bottom - FontH) * Width; i < bottom * Width; i++) px[i] = bg;
            }
        }

        void ClearTextRows(int from, int to)
        {
            if (Text)
            {
                ushort blank = (ushort)(' ' | (((Bg & 7) << 4 | (Fg & 15)) << 8));
                var cells = Page.Cells;
                for (int i = (from - 1) * Cols; i < to * Cols; i++) cells[i] = blank;
            }
            else
            {
                var px = Page.Pixels;
                byte bg = (byte)BackgroundIndex();
                for (int i = (from - 1) * FontH * Width; i < Math.Min(to * FontH, Height) * Width; i++) px[i] = bg;
            }
        }

        /// <summary>Draw one character in a text cell (graphics modes: with the mode's font).</summary>
        public void PutChar(int row, int col, char ch)
        {
            int code = ch & 255;
            if (Text)
            {
                int attr = (Fg & 15) | ((Bg & 7) << 4) | ((Fg & 16) != 0 ? 0x80 : 0);
                Page.Cells[(row - 1) * Cols + col - 1] = (ushort)(code | attr << 8);
                return;
            }
            var px = Page.Pixels;
            int x0 = (col - 1) * 8, y0 = (row - 1) * FontH;
            byte fg = (byte)(Fg & ColorMask), bg = (byte)BackgroundIndex();
            for (int y = 0; y < FontH && y0 + y < Height; y++)
            {
                int glyphRow = Glyph(code, y);
                int o = (y0 + y) * Width + x0;
                for (int x = 0; x < 8; x++) px[o + x] = GlyphBit(code, glyphRow, x) ? fg : bg;
            }
        }

        // 8-high fonts use charset8x8; 16 uses charset8x16 rows 0-15; 14 uses rows 1-14
        int Glyph(int code, int y) => FontH == 14 ? y + 1 : y;
        bool GlyphBit(int code, int row, int x) => FontH == 8 ? font8[code * 64 + row * 8 + x] != 0 : font16[code * 128 + row * 8 + x] != 0;

        /// <summary>SCREEN(row, col [, 1]): character code, or with 1 its colour attribute.</summary>
        public int ScreenFunc(int row, int col, bool attribute)
        {
            lock (Sync)
            {
                if (row < 1 || row > Rows || col < 1 || col > Cols) throw new QbError(5);
                if (Text)
                {
                    ushort c = Page.Cells[(row - 1) * Cols + col - 1];
                    return attribute ? c >> 8 : c & 255;
                }
                if (attribute) return 0;
                // graphics: find the character whose glyph matches the cell's pixels
                var px = Page.Pixels;
                int x0 = (col - 1) * 8, y0 = (row - 1) * FontH;
                byte bg = (byte)BackgroundIndex();
                for (int code = 0; code < 256; code++)
                {
                    bool ok = true;
                    for (int y = 0; y < FontH && ok; y++)
                        for (int x = 0; x < 8 && ok; x++)
                            if ((px[(y0 + y) * Width + x0 + x] != bg) != GlyphBit(code, Glyph(code, y), x)) ok = false;
                    if (ok) return code;
                }
                return 0;
            }
        }

        // ================= screen memory (B800 text, A000 mode 13) =================

        public bool TryPeek(int linear, out byte value)
        {
            value = 0;
            if (Text && linear >= 0xB8000 && linear < 0xB8000 + Cols * Rows * 2)
            {
                int k = (linear - 0xB8000) >> 1;
                ushort c = Page.Cells[k];
                value = (byte)((linear & 1) == 0 ? c & 255 : c >> 8);
                return true;
            }
            if (Mode == 13 && linear >= 0xA0000 && linear < 0xA0000 + 64000)
            {
                value = Page.Pixels[linear - 0xA0000];
                return true;
            }
            return false;
        }

        public bool TryPoke(int linear, byte value)
        {
            if (Text && linear >= 0xB8000 && linear < 0xB8000 + Cols * Rows * 2)
            {
                int k = (linear - 0xB8000) >> 1;
                ushort c = Page.Cells[k];
                Page.Cells[k] = (linear & 1) == 0 ? (ushort)((c & 0xFF00) | value) : (ushort)((c & 0x00FF) | value << 8);
                Version++;
                return true;
            }
            if (Mode == 13 && linear >= 0xA0000 && linear < 0xA0000 + 64000)
            {
                Page.Pixels[linear - 0xA0000] = value;
                Version++;
                return true;
            }
            return false;
        }

        // ================= hooks for the graphics part (Graphics.cs) =================

        /// <summary>After a mode change: VIEW, WINDOW, last point, DRAW state back to defaults.</summary>
        partial void ResetGraphics();
        /// <summary>After CLS: the last point goes back to the centre of the viewport.</summary>
        partial void ResetGraphicsCursor();
        /// <summary>CLS 1: clear only the graphics viewport.</summary>
        partial void ClearViewport();

        // ================= rendering =================

        /// <summary>The visible page as 0xRRGGBB pixels. Text modes use the 8x16 (or 8x8) font,
        /// so 80x25 is 640x400, as in QB64-PE.</summary>
        public uint[] RenderRgb(out int w, out int h)
        {
            lock (Sync)
            {
                var page = Pages[VisualPage];
                if (!Text)
                {
                    w = Width; h = Height;
                    var o = new uint[w * h];
                    var px = page.Pixels;
                    if (Mode == 10)
                        for (int i = 0; i < o.Length; i++) o[i] = Pal[px[i] & 3];
                    else
                        for (int i = 0; i < o.Length; i++) o[i] = Pal[px[i]];
                    return o;
                }
                w = Cols * 8; h = Rows * FontH;
                var rgb = new uint[w * h];
                for (int r = 0; r < Rows; r++)
                    for (int c = 0; c < Cols; c++)
                    {
                        ushort cell = page.Cells[r * Cols + c];
                        int code = cell & 255, attr = cell >> 8;
                        uint fg = Pal[attr & 15], bg = Pal[(attr >> 4) & 7];
                        for (int y = 0; y < FontH; y++)
                        {
                            int o = (r * FontH + y) * w + c * 8;
                            for (int x = 0; x < 8; x++) rgb[o + x] = GlyphBit(code, y, x) ? fg : bg;
                        }
                    }
                return rgb;
            }
        }

        /// <summary>Save the visible page as a 24-bit BMP (tests and screenshots).</summary>
        public void SaveBmp(string path)
        {
            var rgb = RenderRgb(out int w, out int h);
            int stride = (w * 3 + 3) & ~3;
            var b = new byte[54 + stride * h];
            b[0] = (byte)'B'; b[1] = (byte)'M';
            BitConverter.GetBytes(b.Length).CopyTo(b, 2);
            BitConverter.GetBytes(54).CopyTo(b, 10);
            BitConverter.GetBytes(40).CopyTo(b, 14);
            BitConverter.GetBytes(w).CopyTo(b, 18);
            BitConverter.GetBytes(h).CopyTo(b, 22);
            BitConverter.GetBytes((short)1).CopyTo(b, 26);
            BitConverter.GetBytes((short)24).CopyTo(b, 28);
            for (int y = 0; y < h; y++)
            {
                int o = 54 + (h - 1 - y) * stride;
                for (int x = 0; x < w; x++)
                {
                    uint c = rgb[y * w + x];
                    b[o++] = (byte)c; b[o++] = (byte)(c >> 8); b[o++] = (byte)(c >> 16);
                }
            }
            File.WriteAllBytes(path, b);
        }
    }
}
