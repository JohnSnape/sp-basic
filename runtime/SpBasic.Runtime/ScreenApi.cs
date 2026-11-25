// SCREEN, WIDTH, PCOPY, VIEW PRINT, PALETTE, SCREEN(), ports and the host connection.
using System;
using System.Collections.Concurrent;
using System.Threading;

namespace SpBasic.Runtime
{
    /// <summary>A window (or other host) that shows the screen and supplies keys.</summary>
    public interface IQbHost
    {
        /// <summary>Called from the program thread when it wants the latest frame shown now.</summary>
        void Present();
    }

    public static partial class Qb
    {
        /// <summary>The screen every program draws on.</summary>
        public static readonly QbScreen Scr = new QbScreen();

        /// <summary>The window host, if the program runs in one (set by SpBasic.Forms).</summary>
        public static IQbHost Host;

        // ================= keyboard =================

        /// <summary>Keys typed in the window, as INKEY$ strings (one char, or CHR$(0) + scan code).</summary>
        public static readonly BlockingCollection<string> Keys = new BlockingCollection<string>(new ConcurrentQueue<string>());

        /// <summary>Called by a host for each key press.</summary>
        public static void KeyPressed(string key)
        {
            if (key == "\u0003" && CtrlBreakEnds) { Environment.Exit(0); }
            OnKeyEvent(key);
            if (Keys.Count < 64) Keys.Add(key);
        }

        public static bool CtrlBreakEnds = true;

        // ================= SCREEN / WIDTH / PCOPY / VIEW PRINT =================

        /// <summary>SCREEN mode, colorswitch, apage, vpage (NaN = omitted).</summary>
        public static void ScreenMode(double mode, double colorSwitch, double apage, double vpage)
        {
            if (!double.IsNaN(mode))
            {
                int m = CLng(mode);
                if (m != 0 && m != 1 && m != 2 && (m < 7 || m > 13)) throw new QbError(5);
                if (m != 0 && Screen.StreamOnly) throw new QbError(73, "graphics need the SP Basic window (build without -Console)");
                // only a real mode change clears the screen (SCREEN 0,,1,0 in text mode keeps WIDTH)
                if (m != Scr.Mode) { Scr.SetMode(m); Screen.ModeChanged(); }
            }
            Scr.SetPages(double.IsNaN(apage) ? -1 : CLng(apage), double.IsNaN(vpage) ? (double.IsNaN(apage) ? -1 : CLng(apage)) : CLng(vpage));
            Present();
        }

        /// <summary>WIDTH columns, rows (screen).</summary>
        public static void Width(double cols, double rows)
        {
            if (Screen.StreamOnly) return; // a console keeps its size
            int c = double.IsNaN(cols) ? Scr.Cols : CLng(cols);
            int r = double.IsNaN(rows) ? Scr.Rows : CLng(rows);
            if (Scr.Mode == 0)
            {
                if ((c != 40 && c != 80) || (r != 25 && r != 43 && r != 50)) throw new QbError(5);
                if (c != Scr.Cols || r != Scr.Rows) Scr.SetMode(0, c, r);
            }
            else
            {
                // graphics: WIDTH 40/80 switches SCREEN 1<->2 and 7<->8, as in QB;
                // SCREEN 9/10 take 25 or 43 rows, 11/12 take 30 or 60 (an 8x8 font)
                int m = Scr.Mode;
                if (c != Scr.Cols)
                {
                    if (c == 80 && (m == 1 || m == 7)) Scr.SetMode(m == 1 ? 2 : 8);
                    else if (c == 40 && (m == 2 || m == 8)) Scr.SetMode(m == 2 ? 1 : 7);
                    else throw new QbError(5);
                }
                if (r != Scr.Rows)
                {
                    int font = (m == 9 || m == 10) ? (r == 25 ? 14 : r == 43 ? 8 : 0)
                             : (m == 11 || m == 12) ? (r == 30 ? 16 : r == 60 ? 8 : 0) : 0;
                    if (font == 0) throw new QbError(5);
                    Scr.SetTextRows(r, font);
                }
            }
            Screen.ModeChanged();
            Present();
        }

        public static void PCopy(double src, double dst) { Scr.PCopy(CLng(src), CLng(dst)); Present(); }

        public static void ViewPrint(double top, double bottom)
        {
            Scr.ViewPrint(double.IsNaN(top) ? -1 : CLng(top), double.IsNaN(bottom) ? -1 : CLng(bottom));
            Screen.SyncFromModel();
        }

        public static void Palette(double attribute, double color)
        {
            if (double.IsNaN(attribute)) Scr.RestorePalette();
            else Scr.Palette(CLng(attribute), (long)color);
            Present();
        }

        /// <summary>PALETTE USING array(start): one entry per attribute; -1 keeps an entry.</summary>
        public static void PaletteUsing<T>(QbArray<T> arr, int[] index) where T : unmanaged
        {
            var values = arr.ValuesFrom(index);
            int n = Scr.Mode == 13 ? 256 : Scr.ColorMask + 1;
            for (int i = 0; i < n && i < values.Length; i++)
                if (values[i] != -1) Scr.Palette(i, values[i]);
            Present();
        }

        /// <summary>SCREEN(row, column [, colorflag])</summary>
        public static short ScreenChar(double row, double col, double flag) =>
            (short)Scr.ScreenFunc(CLng(row), CLng(col), !double.IsNaN(flag) && flag != 0);

        // ================= ports: VGA DAC, retrace, PC speaker =================

        static int dacWrite, dacRead, dacComponent;
        static readonly int[] dacRgb = new int[3];

        public static void Out(double port, double value)
        {
            int p = CLng(port), v = CLng(value) & 255;
            switch (p)
            {
                case 0x3C8: dacWrite = v; dacComponent = 0; break;
                case 0x3C7: dacRead = v; dacComponent = 0; break;
                case 0x3C9:
                    dacRgb[dacComponent++] = v;
                    if (dacComponent == 3)
                    {
                        Scr.SetDac(dacWrite, dacRgb[0], dacRgb[1], dacRgb[2]);
                        dacComponent = 0; dacWrite = (dacWrite + 1) & 255;
                        dacDirty = true;
                    }
                    break;
                // other ports (speaker 61h, timer 42h/43h, ...) are accepted and ignored
            }
        }

        static bool dacDirty;
        static long retraceTicks;

        public static short Inp(double port)
        {
            int p = CLng(port);
            switch (p)
            {
                case 0x3C9:
                    {
                        Scr.GetDac(dacRead, out int r, out int g, out int b);
                        int v = dacComponent == 0 ? r : dacComponent == 1 ? g : b;
                        if (++dacComponent == 3) { dacComponent = 0; dacRead = (dacRead + 1) & 255; }
                        return (short)v;
                    }
                case 0x3DA:
                    {
                        // vertical retrace (bit 3) on for 1/10 of each 1/70 s frame, as on a VGA
                        long t = Environment.TickCount64 * 70;
                        bool inRetrace = (t % 1000) < 100;
                        if (inRetrace) PresentIfDirty();
                        return (short)(inRetrace ? 8 : 0);
                    }
                case 0x60: return 0;
                default: return 0;
            }
        }

        /// <summary>WAIT port, and [, xor]: waits until (INP(port) XOR xor) AND and is non-zero.</summary>
        public static void Wait(double port, double and, double xor)
        {
            int a = CLng(and), x = double.IsNaN(xor) ? 0 : CLng(xor);
            if (TestMode) return;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (((Inp(port) ^ x) & a) == 0)
            {
                if (sw.ElapsedMilliseconds > 100) break; // a port we don't emulate never changes
                Thread.Sleep(1);
            }
            retraceTicks++;
        }

        // ================= showing the screen =================

        /// <summary>Test tools run programs with SPBASIC_TIME_LIMIT; waits are skipped then.</summary>
        public static readonly bool TestMode = Environment.GetEnvironmentVariable("SPBASIC_TIME_LIMIT") != null;

        static int presentedVersion;

        public static void Present()
        {
            var h = Host;
            if (h == null) return;
            presentedVersion = Scr.Version;
            dacDirty = false;
            h.Present();
        }

        static void PresentIfDirty()
        {
            if (Scr.Version != presentedVersion || dacDirty) Present();
        }
    }
}
