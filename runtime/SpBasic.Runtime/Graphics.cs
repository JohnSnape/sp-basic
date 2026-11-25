// Graphics statements: PSET, PRESET, LINE, CIRCLE, PAINT, DRAW, POINT, PMAP, VIEW, WINDOW and
// the graphics GET / PUT.
// Ported from QB64-PE libqb (libqb.cpp: sub_pset, sub_preset, sub_line, qb32_line_ex, fast_line,
// lineclip, qb32_boxfill, sub_circle, sub_paint, sub_draw, draw_num, func_point, func_pmap,
// qbg_sub_view, qbg_sub_window, sub_graphics_get, sub_graphics_put), MIT licence,
// Copyright 2007-2022 Galleon & The QB64 Team, 2022-2023 QB64 Phoenix Edition Team.
// See THIRD-PARTY-NOTICES.md.
//
// The arithmetic follows libqb literally (float where libqb uses float, double where it uses
// double, qbr = round half to even, C casts = truncation) so pictures match QB64-PE pixel for pixel.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Numerics;

namespace SpBasic.Runtime
{
    public sealed partial class QbScreen
    {
        // ---- graphics state (libqb img_struct "apm" fields; one set, as libqb migrates them between pages) ----
        int viewX1, viewY1, viewX2, viewY2;      // viewport, physical pixels, inclusive
        int viewOffX, viewOffY;                  // VIEW (not VIEW SCREEN): coordinates are relative to x1,y1
        float gx, gy;                            // last point referenced (world coordinates)
        int clipScale;                           // 0 = none, 1 = VIEW only, 2 = WINDOW scaling
        float scaleX = 1, scaleY = 1, scaleOffX, scaleOffY;
        float winX1, winY1, winX2, winY2;
        double drawTa, drawScale = 1;
        uint drawColor;

        /// <summary>The page drawing goes to (and POINT / GET read from).</summary>
        byte[] Px => Pages[ActivePage].Pixels;

        uint Mask => (uint)ColorMask;

        int BitsPerPixel => ColorMask == 1 ? 1 : ColorMask == 3 ? 2 : ColorMask == 15 ? 4 : 8;

        partial void ResetGraphics()
        {
            gx = (float)(Width / 2.0);
            gy = (float)(Height / 2.0);
            viewX1 = 0; viewY1 = 0; viewX2 = Width - 1; viewY2 = Height - 1;
            viewOffX = 0; viewOffY = 0;
            clipScale = 0;
            scaleX = 1; scaleY = 1; scaleOffX = 0; scaleOffY = 0;
            winX1 = 0; winY1 = 0; winX2 = viewX2; winY2 = viewY2;
            drawTa = 0; drawScale = 1;
            drawColor = (uint)Fg;
        }

        partial void ResetGraphicsCursor()
        {
            drawTa = 0; drawScale = 1;
            if (clipScale == 2)
            {
                gx = (float)(viewX2 - viewX1 + 1) / scaleX / 2.0f + scaleOffX;
                gy = (float)(viewY2 - viewY1 + 1) / scaleY / 2.0f + scaleOffY;
            }
            else
            {
                gx = (float)(viewX2 - viewX1 + 1) / 2.0f;
                gy = (float)(viewY2 - viewY1 + 1) / 2.0f;
            }
        }

        partial void ClearViewport()
        {
            if (Text) return;
            uint bg = (uint)BackgroundIndex();
            if (clipScale != 0) BoxFill(winX1, winY1, winX2, winY2, bg);
            else { var px = Px; byte b = (byte)bg; for (int i = 0; i < px.Length; i++) px[i] = b; }
            ResetGraphicsCursor();
        }

        // ================= helpers =================

        /// <summary>libqb qbr / qbr_float_to_long: round half to even (the FPU's FISTP).</summary>
        static int Qbr(double d)
        {
            double r = Math.Round(d, MidpointRounding.ToEven);
            if (r >= -2147483648.0 && r <= 2147483647.0) return (int)r;
            return int.MinValue; // FISTP's "integer indefinite"
        }

        static int QbrF(float f) => Qbr(f);

        void NotText() { if (Text) throw new QbError(5); }

        int MapX(float x)
        {
            if (clipScale != 0)
            {
                if (clipScale == 2) return QbrF(x * scaleX + scaleOffX) + viewOffX;
                return QbrF(x) + viewOffX;
            }
            return QbrF(x);
        }

        int MapY(float y)
        {
            if (clipScale != 0)
            {
                if (clipScale == 2) return QbrF(y * scaleY + scaleOffY) + viewOffY;
                return QbrF(y) + viewOffY;
            }
            return QbrF(y);
        }

        void Plot(int x, int y, uint col) => Px[y * Width + x] = (byte)(col & Mask);

        void PlotClip(int x, int y, uint col)
        {
            if (x >= viewX1 && x <= viewX2 && y >= viewY1 && y <= viewY2) Px[y * Width + x] = (byte)(col & Mask);
        }

        // ================= lineclip =================

        bool clipDraw;
        int clipX1, clipY1, clipX2, clipY2, clipSkip;

        void LineClip(int x1, int y1, int x2, int y2, int xmin, int ymin, int xmax, int ymax)
        {
            double mx, my, y, x;
            int xdis, ydis;
            clipSkip = 0;

            if (x1 >= xmin && x1 <= xmax && y1 >= ymin && y1 <= ymax)
            {
                if (x1 == x2 && y1 == y2) goto singlepoint;
                goto gotx1y1;
            }

            // (x1,y1) off screen
            if (x1 == x2 && y1 == y2) { clipDraw = false; return; }
            if (x1 < xmin && x2 < xmin) { clipDraw = false; return; }
            if (x1 > xmax && x2 > xmax) { clipDraw = false; return; }
            if (y1 < ymin && y2 < ymin) { clipDraw = false; return; }
            if (y1 > ymax && y2 > ymax) { clipDraw = false; return; }

            mx = (x2 - x1) / Math.Abs((double)(y2 - y1));
            my = (y2 - y1) / Math.Abs((double)(x2 - x1));
            // right wall from right
            if (x1 > xmax && mx < 0)
            {
                y = (double)y1 + ((double)x1 - (double)xmax) * my;
                if (y >= ymin && y <= ymax)
                {
                    xdis = x1; ydis = y1;
                    x1 = xmax; y1 = QbrF((float)y);
                    xdis = Math.Abs(xdis - x1); ydis = Math.Abs(ydis - y1);
                    clipSkip = xdis >= ydis ? xdis : ydis;
                    goto gotx1y1;
                }
            }
            // left wall from left
            if (x1 < xmin && mx > 0)
            {
                y = (double)y1 + ((double)xmin - (double)x1) * my;
                if (y >= ymin && y <= ymax)
                {
                    xdis = x1; ydis = y1;
                    x1 = xmin; y1 = QbrF((float)y);
                    xdis = Math.Abs(xdis - x1); ydis = Math.Abs(ydis - y1);
                    clipSkip = xdis >= ydis ? xdis : ydis;
                    goto gotx1y1;
                }
            }
            // top wall from top
            if (y1 < ymin && my > 0)
            {
                x = (double)x1 + ((double)ymin - (double)y1) * mx;
                if (x >= xmin && x <= xmax)
                {
                    xdis = x1; ydis = y1;
                    x1 = QbrF((float)x); y1 = ymin;
                    xdis = Math.Abs(xdis - x1); ydis = Math.Abs(ydis - y1);
                    clipSkip = xdis >= ydis ? xdis : ydis;
                    goto gotx1y1;
                }
            }
            // bottom wall from bottom
            if (y1 > ymax && my < 0)
            {
                x = (double)x1 + ((double)y1 - (double)ymax) * mx;
                if (x >= xmin && x <= xmax)
                {
                    xdis = x1; ydis = y1;
                    x1 = QbrF((float)x); y1 = ymax;
                    xdis = Math.Abs(xdis - x1); ydis = Math.Abs(ydis - y1);
                    clipSkip = xdis >= ydis ? xdis : ydis;
                    goto gotx1y1;
                }
            }
            clipDraw = false;
            return;

        gotx1y1:
            if (x2 >= xmin && x2 <= xmax && y2 >= ymin && y2 <= ymax) goto singlepoint;

            mx = (x1 - x2) / Math.Abs((double)(y1 - y2));
            my = (y1 - y2) / Math.Abs((double)(x1 - x2));
            if (x2 > xmax && mx < 0)
            {
                y = (double)y2 + ((double)x2 - (double)xmax) * my;
                if (y >= ymin && y <= ymax) { x2 = xmax; y2 = QbrF((float)y); goto singlepoint; }
            }
            if (x2 < xmin && mx > 0)
            {
                y = (double)y2 + ((double)xmin - (double)x2) * my;
                if (y >= ymin && y <= ymax) { x2 = xmin; y2 = QbrF((float)y); goto singlepoint; }
            }
            if (y2 < ymin && my > 0)
            {
                x = (double)x2 + ((double)ymin - (double)y2) * mx;
                if (x >= xmin && x <= xmax) { x2 = QbrF((float)x); y2 = ymin; goto singlepoint; }
            }
            if (y2 > ymax && my < 0)
            {
                x = (double)x2 + ((double)y2 - (double)ymax) * mx;
                if (x >= xmin && x <= xmax) { x2 = QbrF((float)x); y2 = ymax; goto singlepoint; }
            }
            clipDraw = false;
            return;

        singlepoint:
            clipDraw = true;
            clipX1 = x1; clipY1 = y1; clipX2 = x2; clipY2 = y2;
        }

        // ================= lines and boxes =================

        /// <summary>libqb fast_line / qb32_line_ex: physical coordinates, clipped to the viewport.</summary>
        void PixelLine(int x1, int y1, int x2, int y2, uint col, uint style)
        {
            LineClip(x1, y1, x2, y2, viewX1, viewY1, viewX2, viewY2);
            style = (style & 65535) + (style << 16);
            clipSkip &= 15;
            style = BitOperations.RotateLeft(style, clipSkip);
            if (!clipDraw) return;

            int l = Math.Abs(clipX1 - clipX2), l2 = Math.Abs(clipY1 - clipY2), mi = 0;
            float m = 0;
            int lx = clipX1, ly = clipY1;
            if (l > l2)
            {
                float y1f = ly;
                if (l != 0)
                {
                    m = ((float)clipY2 - (float)clipY1) / (float)l;
                    mi = clipX2 >= clipX1 ? 1 : -1;
                }
                l++;
                while (l-- != 0)
                {
                    ly = y1f < 0 ? (int)(y1f - 0.5f) : (int)(y1f + 0.5f);
                    if (((style = BitOperations.RotateLeft(style, 1)) & 1) != 0) Plot(lx, ly, col);
                    lx += mi;
                    y1f += m;
                }
            }
            else
            {
                float x1f = lx;
                if (l2 != 0)
                {
                    m = ((float)clipX2 - (float)clipX1) / (float)l2;
                    mi = clipY2 >= clipY1 ? 1 : -1;
                }
                l2++;
                while (l2-- != 0)
                {
                    lx = x1f < 0 ? (int)(x1f - 0.5f) : (int)(x1f + 0.5f);
                    if (((style = BitOperations.RotateLeft(style, 1)) & 1) != 0) Plot(lx, ly, col);
                    ly += mi;
                    x1f += m;
                }
            }
        }

        void WorldLine(float x1f, float y1f, float x2f, float y2f, uint col, uint style) =>
            PixelLine(MapX(x1f), MapY(y1f), MapX(x2f), MapY(y2f), col, style);

        /// <summary>libqb qb32_boxfill (8-bit pages): world coordinates, clipped to the viewport.</summary>
        void BoxFill(float x1f, float y1f, float x2f, float y2f, uint col)
        {
            int x1 = MapX(x1f), y1 = MapY(y1f), x2 = MapX(x2f), y2 = MapY(y2f), i;
            if (x1 > x2) { i = x1; x1 = x2; x2 = i; }
            if (y1 > y2) { i = y1; y1 = y2; y2 = i; }
            if (x2 < viewX1 || x1 > viewX2 || y2 < viewY1 || y1 > viewY2) return;
            if (x1 < viewX1) x1 = viewX1;
            if (y1 < viewY1) y1 = viewY1;
            if (x1 > viewX2) x1 = viewX2;
            if (y1 > viewY2) y1 = viewY2;
            if (x2 < viewX1) x2 = viewX1;
            if (y2 < viewY1) y2 = viewY1;
            if (x2 > viewX2) x2 = viewX2;
            if (y2 > viewY2) y2 = viewY2;
            byte c = (byte)(col & Mask);
            var px = Px;
            for (int y = y1; y <= y2; y++) Array.Fill(px, c, y * Width + x1, x2 - x1 + 1);
        }

        // ================= PSET / PRESET =================

        public void PSet(bool step, float x, float y, uint col, bool hasColor)
        {
            lock (Sync)
            {
                NotText();
                if (step) { gx += x; gy += y; } else { gx = x; gy = y; }
                if (!hasColor) col = (uint)Fg;
                drawColor = col;
                int x2, y2;
                if (clipScale != 0)
                {
                    if (clipScale == 2)
                    {
                        x2 = Qbr(gx * scaleX + scaleOffX) + viewOffX;
                        y2 = Qbr(gy * scaleY + scaleOffY) + viewOffY;
                    }
                    else
                    {
                        x2 = Qbr(gx) + viewOffX;
                        y2 = Qbr(gy) + viewOffY;
                    }
                    if (x2 >= viewX1 && x2 <= viewX2 && y2 >= viewY1 && y2 <= viewY2) Plot(x2, y2, col);
                }
                else
                {
                    x2 = Qbr(gx);
                    y2 = Qbr(gy);
                    if (x2 >= 0 && x2 < Width && y2 >= 0 && y2 < Height) Plot(x2, y2, col);
                }
                Version++;
            }
        }

        public void PReset(bool step, float x, float y, uint col, bool hasColor) =>
            PSet(step, x, y, hasColor ? col : (uint)BackgroundIndex(), true);

        // ================= LINE =================

        /// <summary>LINE: box 0 = line, 1 = B, 2 = BF.</summary>
        public void Line(bool hasFrom, bool step1, float x1, float y1, bool step2, float x2, float y2,
                         uint col, bool hasColor, int box, uint style, bool hasStyle)
        {
            lock (Sync)
            {
                NotText();
                if (hasFrom)
                {
                    if (step1) { x1 = gx + x1; y1 = gy + y1; }
                    gx = x1; gy = y1;
                }
                else { x1 = gx; y1 = gy; }
                if (step2) { x2 = gx + x2; y2 = gy + y2; }
                gx = x2; gy = y2;

                if (!hasColor) col = (uint)Fg;
                drawColor = col;
                if (box != 2 && !hasStyle) style = 0xFFFF;
                if (box == 0) WorldLine(x1, y1, x2, y2, col, style);
                else if (box == 1)
                {
                    WorldLine(x1, y1, x2, y1, col, style);
                    WorldLine(x2, y1, x2, y2, col, style);
                    WorldLine(x2, y2, x1, y2, col, style);
                    WorldLine(x1, y2, x1, y1, col, style);
                }
                else BoxFill(x1, y1, x2, y2, col);
                Version++;
            }
        }

        // ================= CIRCLE =================

        const double Pi = 3.1415926535897932, Pi2 = 6.2831853071795865;

        public void Circle(bool step, double x, double y, double r, uint col, bool hasColor,
                           double start, bool hasStart, double end, bool hasEnd, double aspect, bool hasAspect)
        {
            lock (Sync)
            {
                NotText();
                if (!hasStart) start = 0;
                if (!hasEnd) end = Pi2;
                bool lineToStart = false, lineFromEnd = false;
                if (start < 0) { lineToStart = true; start = -start; }
                if (end < 0) { lineFromEnd = true; end = -end; }
                if (start > Pi2) throw new QbError(5);
                if (end > Pi2) throw new QbError(5);

                bool exclusive = false;
                if (end < start)
                {
                    double tmp = start; start = end; end = tmp;
                    bool tb = lineToStart; lineToStart = lineFromEnd; lineFromEnd = tb;
                    exclusive = true;
                }

                if (step) { x = gx + x; y = gy + y; }
                gx = (float)x; gy = (float)y;

                r = x + r;
                if (clipScale != 0)
                {
                    if (clipScale == 2)
                    {
                        x = x * scaleX + scaleOffX + viewOffX;
                        y = y * scaleY + scaleOffY + viewOffY;
                        r = r * scaleX + scaleOffX + viewOffX;
                    }
                    else
                    {
                        x = x + viewOffX;
                        y = y + viewOffY;
                        r = r + viewOffX;
                    }
                }
                int ix = x < 0 ? (int)(x - 0.5) : (int)(x + 0.5);
                int iy = y < 0 ? (int)(y - 0.5) : (int)(y + 0.5);
                r = Math.Abs(r - x);

                double xspan = r, yspan = r;
                if (!hasAspect)
                {
                    switch (Mode)
                    {
                        case 1: case 7: case 13: aspect = 4.0 * (200.0 / 320.0) / 3.0; break;
                        case 2: case 8: aspect = 4.0 * (200.0 / 640.0) / 3.0; break;
                        case 9: case 10: aspect = 4.0 * (350.0 / 640.0) / 3.0; break;
                        case 11: case 12: aspect = 4.0 * (480.0 / 640.0) / 3.0; break;
                        default: aspect = 1; break;
                    }
                }
                if (aspect >= 0)
                {
                    if (aspect < 1) yspan *= aspect;
                    if (aspect > 1) xspan /= aspect;
                }
                else
                {
                    if (aspect > -1) yspan *= (1 + aspect);
                }

                if ((x + xspan + 0.5) < viewX1) return;
                if ((y + yspan + 0.5) < viewY1) return;
                if ((x - xspan - 0.5) > viewX2) return;
                if ((y - yspan - 0.5) > viewY2) return;

                if (!hasColor) col = (uint)Fg;
                drawColor = col;

                double c = Pi2 * r;
                int pixels = (int)(c / 4.0 + 0.5);
                double arc1 = 0, arc2 = Pi, arc3 = Pi, arc4 = Pi2;
                double arcinc = (Pi / 2) / (double)pixels;
                double sinb = Math.Sin(arcinc), cosb = Math.Cos(arcinc);
                int lpx = -1, lpy = 0, lcx = -1, lcy = 0;
                int i = 0, x2, y2;
                double px, py, px2;

                if (lineToStart)
                {
                    px = Math.Cos(start); py = Math.Sin(start);
                    x2 = (int)(px * xspan + 0.5); y2 = (int)(py * yspan - 0.5);
                    PixelLine(ix, iy, ix + x2, iy - y2, col, 0xFFFF);
                }

                px = 1; py = 0;
                while (true)
                {
                    x2 = (int)(px * xspan + 0.5);
                    y2 = (int)(py * yspan - 0.5);
                    bool plot;
                    if (i == 0) { lcx = x2; lcy = y2; plot = true; }
                    else plot = Math.Abs(x2 - lpx) >= 2 || Math.Abs(y2 - lpy) >= 2;
                    if (plot)
                    {
                        Arcs(exclusive, start, end, arc1, arc2, arc3, arc4, ix, iy, lcx, lcy, col);
                        if (i > pixels) break;
                        lpx = lcx; lpy = lcy;
                    }
                    lcx = x2; lcy = y2;
                    if (i <= pixels)
                    {
                        i++;
                        if (i > pixels)
                        {
                            Arcs(exclusive, start, end, arc1, arc2, arc3, arc4, ix, iy, lcx, lcy, col);
                            break;
                        }
                        px2 = px * cosb + py * sinb;
                        py = py * cosb - px * sinb;
                        px = px2;
                        arc1 += arcinc; arc2 -= arcinc; arc3 += arcinc; arc4 -= arcinc;
                        continue;
                    }
                    break;
                }

                if (lineFromEnd)
                {
                    px = Math.Cos(end); py = Math.Sin(end);
                    x2 = (int)(px * xspan + 0.5); y2 = (int)(py * yspan - 0.5);
                    PixelLine(ix, iy, ix + x2, iy - y2, col, 0xFFFF);
                }
                Version++;
            }
        }

        void Arcs(bool exclusive, double start, double end, double arc1, double arc2, double arc3, double arc4,
                  int ix, int iy, int lcx, int lcy, uint col)
        {
            if (exclusive)
            {
                if (arc1 <= start || arc1 >= end) PlotClip(ix + lcx, iy + lcy, col);
                if (arc2 <= start || arc2 >= end) PlotClip(ix - lcx, iy + lcy, col);
                if (arc3 <= start || arc3 >= end) PlotClip(ix - lcx, iy - lcy, col);
                if (arc4 <= start || arc4 >= end) PlotClip(ix + lcx, iy - lcy, col);
            }
            else
            {
                if (arc1 >= start && arc1 <= end) PlotClip(ix + lcx, iy + lcy, col);
                if (arc2 >= start && arc2 <= end) PlotClip(ix - lcx, iy + lcy, col);
                if (arc3 >= start && arc3 <= end) PlotClip(ix - lcx, iy - lcy, col);
                if (arc4 >= start && arc4 <= end) PlotClip(ix + lcx, iy - lcy, col);
            }
        }

        // ================= PAINT =================

        /// <summary>PAINT with a colour (libqb sub_paint, 8-bit pages).</summary>
        public void Paint(bool step, float x, float y, uint fillcol, bool hasFill, uint bordercol, bool hasBorder, bool hasBackground)
        {
            lock (Sync)
            {
                NotText();
                if (hasBackground) throw new QbError(5);
                PaintCore(step, x, y, fillcol, hasFill, bordercol, hasBorder);
                Version++;
            }
        }

        void PaintCore(bool step, float x, float y, uint fillcol, bool hasFill, uint bordercol, bool hasBorder)
        {
            if (!hasFill) fillcol = (uint)Fg;
            if (!hasBorder) bordercol = fillcol;
            fillcol &= Mask;
            bordercol &= Mask;
            drawColor = fillcol;
            if (step) { gx += x; gy += y; } else { gx = x; gy = y; }
            int ix = MapX(gx), iy = MapY(gy);
            if (ix < viewX1 || iy < viewY1 || ix > viewX2 || iy > viewY2) return;

            var px = Px;
            int w = Width;
            if (px[iy * w + ix] == bordercol) return;
            byte fill = (byte)fillcol;
            var done = new bool[px.Length];
            var a = new List<int>(); var at = new List<byte>();
            var b = new List<int>(); var bt = new List<byte>();
            a.Add(iy * w + ix); at.Add(15);
            px[iy * w + ix] = fill;
            done[iy * w + ix] = true;
            while (true)
            {
                b.Clear(); bt.Clear();
                for (int i = 0; i < a.Count; i++)
                {
                    int t = at[i], cx = a[i] % w, cy = a[i] / w;
                    // left, right, above, below: the same order and node types as libqb
                    if ((t & 1) != 0 && cx - 1 >= viewX1) Visit(cy * w + cx - 1, 13);
                    if ((t & 2) != 0 && cx + 1 <= viewX2) Visit(cy * w + cx + 1, 14);
                    if ((t & 4) != 0 && cy - 1 >= viewY1) Visit((cy - 1) * w + cx, 7);
                    if ((t & 8) != 0 && cy + 1 <= viewY2) Visit((cy + 1) * w + cx, 11);
                }
                if (b.Count == 0) return;
                var s = a; a = b; b = s;
                var st = at; at = bt; bt = st;
            }

            void Visit(int off, byte type)
            {
                if (done[off]) return;
                done[off] = true;
                if (px[off] != bordercol)
                {
                    px[off] = fill;
                    b.Add(off); bt.Add(type);
                }
            }
        }

        /// <summary>PAINT with a tiling string (libqb sub_paint, fillstr version).</summary>
        public void PaintTile(bool step, float x, float y, string fillstr, uint bordercol, bool hasBorder)
        {
            lock (Sync)
            {
                NotText();
                if (fillstr.Length == 0) throw new QbError(5);
                int sx, sy;
                Func<int, int, uint> getcol;
                int len = fillstr.Length;
                switch (BitsPerPixel)
                {
                    case 2:
                        sx = 4; sy = len;
                        getcol = (tx, ty) => (uint)(((byte)fillstr[ty] >> ((3 - tx) << 1)) & 3);
                        break;
                    case 1:
                        sx = 8; sy = len;
                        getcol = (tx, ty) => (uint)(((byte)fillstr[ty] >> (7 - tx)) & 1);
                        break;
                    case 8:
                        sx = 1; sy = len;
                        getcol = (tx, ty) => (byte)fillstr[ty];
                        break;
                    default:
                        sx = 8; sy = len >> 2;
                        if ((sy << 2) < len) ++sy;
                        getcol = (tx, ty) =>
                        {
                            int quadstart = ty << 2;
                            uint clr = 0;
                            for (int k = 0; k < 4; ++k)
                            {
                                int bt = (k + quadstart) >= len ? 0 : (byte)fillstr[k + quadstart];
                                if ((bt & (1 << (7 - tx))) != 0) clr |= (uint)(1 << k);
                            }
                            return clr;
                        };
                        break;
                }
                var tile = new byte[sx, sy];
                for (int tx = 0; tx < sx; ++tx)
                    for (int ty = 0; ty < sy; ++ty)
                        tile[tx, ty] = (byte)getcol(tx, ty);

                bordercol &= Mask;
                if (step) { gx += x; gy += y; } else { gx = x; gy = y; }
                int ix = MapX(gx), iy = MapY(gy);
                if (ix < viewX1 || iy < viewY1 || ix > viewX2 || iy > viewY2) return;

                var px = Px;
                int w = Width;
                byte startingColor = px[iy * w + ix];
                if (hasBorder && px[iy * w + ix] == bordercol) return;

                var done = new bool[px.Length];
                var a = new List<int>(); var at = new List<byte>();
                var b = new List<int>(); var bt2 = new List<byte>();
                a.Add(iy * w + ix); at.Add(15);
                px[iy * w + ix] = tile[ix % sx, iy % sy];
                done[iy * w + ix] = true;
                int[] xdelta = { -1, 1, 0, 0 }, ydelta = { 0, 0, -1, 1 };
                byte[] dirCheckMap = { 1 | 4 | 8, 2 | 4 | 8, 1 | 2 | 4, 1 | 2 | 8 };
                while (true)
                {
                    b.Clear(); bt2.Clear();
                    for (int i = 0; i < a.Count; i++)
                    {
                        int t = at[i], cx = a[i] % w, cy = a[i] / w;
                        for (int k = 0; k < 4; k++)
                        {
                            if ((t & (1 << k)) == 0) continue;
                            int x2 = cx + xdelta[k], y2 = cy + ydelta[k];
                            if (x2 >= viewX1 && x2 <= viewX2 && y2 >= viewY1 && y2 <= viewY2)
                            {
                                int off = y2 * w + x2;
                                if (!done[off])
                                {
                                    done[off] = true;
                                    if ((hasBorder && px[off] != bordercol) || (!hasBorder && px[off] == startingColor))
                                    {
                                        px[off] = tile[x2 % sx, y2 % sy];
                                        b.Add(off); bt2.Add(dirCheckMap[k]);
                                    }
                                }
                            }
                        }
                    }
                    if (b.Count == 0) break;
                    var s = a; a = b; b = s;
                    var st = at; at = bt2; bt2 = st;
                }
                Version++;
            }
        }

        // ================= DRAW =================

        string drawS;
        int drawI;
        bool numInvalid, numUndefined;

        double DrawNum()
        {
            int dp = 0;
            double d = 0, dpMult = 0, sgn = 1;
            numInvalid = false;
            numUndefined = true;
            while (true)
            {
                if (drawI >= drawS.Length) return d * sgn;
                int c = (byte)drawS[drawI];
                if (c == 32 || c == 9) { drawI++; continue; }
                if (c >= 48 && c <= 57)
                {
                    c -= 48;
                    if (dp != 0) { d += ((double)c) * dpMult; dpMult /= 10.0; }
                    else d = (d * 10) + c;
                    numUndefined = false;
                    numInvalid = false;
                    drawI++;
                    continue;
                }
                if (c == 45) // -
                {
                    if (dp != 0 || !numUndefined) return d * sgn;
                    sgn = -sgn;
                    numInvalid = true;
                    drawI++;
                    continue;
                }
                if (c == 43) // +
                {
                    if (dp != 0 || !numUndefined) return d * sgn;
                    numInvalid = true;
                    drawI++;
                    continue;
                }
                if (c == 46) // .
                {
                    if (dp != 0) return d * sgn;
                    dp = 1;
                    dpMult = 0.1;
                    if (!numUndefined) numInvalid = true;
                    drawI++;
                    continue;
                }
                if (c == 61) // = VARPTR$: needs the DOS data block, not supported
                {
                    numInvalid = true;
                    return 0;
                }
                return d * sgn;
            }
        }

        public void Draw(string s)
        {
            lock (Sync)
            {
                NotText();
                try { DrawCore(s); }
                finally { Version++; }
            }
        }

        void DrawCore(string s)
        {
            double r, ir, vx, vy, hx, hy, ex, ey, fx, fy, xx, yy, px, py, px2, py2, d;
            int c;
            bool prefixB = false, prefixN = false;

            double ta = drawTa, scale = drawScale;
            switch (Mode)
            {
                case 1: case 7: case 13: r = 4.0 / ((3.0 / 200.0) * 320.0); break;
                case 2: case 8: r = 4.0 / ((3.0 / 200.0) * 640.0); break;
                case 9: case 10: r = 4.0 / ((3.0 / 350.0) * 640.0); break;
                default: r = 4.0 / ((3.0 / 480.0) * 640.0); break; // 11, 12
            }
            ir = 1 / r;

            vx = 0; vy = -1; ex = r; ey = -1; hx = r; hy = 0; fx = r; fy = 1;
            if (ta != 0) Rotate();

            if (clipScale != 0)
            {
                if (clipScale == 2)
                {
                    px = gx * scaleX + scaleOffX + viewOffX;
                    py = gy * scaleY + scaleOffY + viewOffY;
                }
                else { px = gx + viewOffX; py = gy + viewOffY; }
            }
            else { px = gx; py = gy; }

            uint col = drawColor;
            drawS = s ?? "";
            drawI = 0;

            while (true)
            {
                if (drawI >= drawS.Length)
                {
                    if (clipScale != 0)
                    {
                        if (clipScale == 2)
                        {
                            px = (px - viewOffX - scaleOffX) / scaleX;
                            py = (py - viewOffY - scaleOffY) / scaleY;
                        }
                        else { px = px - viewOffX; py = py - viewOffY; }
                    }
                    gx = (float)px; gy = (float)py;
                    return;
                }
                c = (byte)drawS[drawI];
                if (c >= 97 && c <= 122) c -= 32;

                if (c == 77) // M
                {
                    while (true)
                    {
                        drawI++;
                        if (drawI >= drawS.Length) throw new QbError(5);
                        c = (byte)drawS[drawI];
                        if (c != 32 && c != 9) break;
                    }
                    bool rel = c == 43 || c == 45;
                    px2 = DrawNum();
                    if (numInvalid || numUndefined) throw new QbError(5);
                    if (drawI >= drawS.Length || drawS[drawI] != ',') throw new QbError(5);
                    drawI++;
                    py2 = DrawNum();
                    if (numInvalid || numUndefined) throw new QbError(5);
                    if (rel)
                    {
                        xx = (px2 * ir) * hx - (py2 * ir) * vx;
                        yy = px2 * hy - py2 * vy;
                        px2 = px + xx * scale;
                        py2 = py + yy * scale;
                    }
                    if (!prefixB) PixelLine(Qbr(px), Qbr(py), Qbr(px2), Qbr(py2), col, 0xFFFF);
                    if (!prefixN) { px = px2; py = py2; }
                    prefixB = false; prefixN = false;
                    continue;
                }

                if (c == 84) // TA
                {
                    while (true)
                    {
                        drawI++;
                        if (drawI >= drawS.Length) throw new QbError(5);
                        c = (byte)drawS[drawI];
                        if (c != 32 && c != 9) break;
                    }
                    if (c != 65 && c != 97) throw new QbError(5);
                    drawI++;
                    d = DrawNum();
                    if (numInvalid || numUndefined) throw new QbError(5);
                    ta = d;
                    drawTa = ta;
                    TaEntry();
                    continue;
                }

                switch (c)
                {
                    case 85: xx = vx; yy = vy; Udlr(); continue;      // U
                    case 68: xx = -vx; yy = -vy; Udlr(); continue;    // D
                    case 76: xx = -hx; yy = -hy; Udlr(); continue;    // L
                    case 82: xx = hx; yy = hy; Udlr(); continue;      // R
                    case 69: xx = ex; yy = ey; Udlr(); continue;      // E
                    case 70: xx = fx; yy = fy; Udlr(); continue;      // F
                    case 71: xx = -ex; yy = -ey; Udlr(); continue;    // G
                    case 72: xx = -fx; yy = -fy; Udlr(); continue;    // H
                }

                if (c == 67) // C
                {
                    drawI++;
                    d = DrawNum();
                    if (numInvalid || numUndefined) throw new QbError(5);
                    long c64 = (long)d;
                    if ((double)c64 != d) throw new QbError(5);
                    col = (uint)c64;
                    drawColor = col;
                    continue;
                }
                if (c == 66) { prefixB = true; drawI++; continue; } // B
                if (c == 78) { prefixN = true; drawI++; continue; } // N
                if (c == 83) // S
                {
                    drawI++;
                    d = DrawNum();
                    if (numInvalid || numUndefined) throw new QbError(5);
                    if (d < 0) throw new QbError(5);
                    scale = d / 4.0;
                    drawScale = scale;
                    continue;
                }
                if (c == 80) // P
                {
                    drawI++;
                    d = DrawNum();
                    if (numInvalid || numUndefined) throw new QbError(5);
                    long c64 = (long)d;
                    if ((double)c64 != d) throw new QbError(5);
                    long c64c = c64;
                    if (drawI >= drawS.Length || drawS[drawI] != ',') throw new QbError(5);
                    drawI++;
                    d = DrawNum();
                    if (numInvalid || numUndefined) throw new QbError(5);
                    c64 = (long)d;
                    if ((double)c64 != d) throw new QbError(5);
                    if (clipScale != 0)
                    {
                        if (clipScale == 2)
                        {
                            xx = (px - viewOffX - scaleOffX) / scaleX;
                            yy = (py - viewOffY - scaleOffY) / scaleY;
                        }
                        else { xx = px - viewOffX; yy = py - viewOffY; }
                    }
                    else { xx = px; yy = py; }
                    PaintCore(false, (float)xx, (float)yy, (uint)c64c, true, (uint)c64, true);
                    col = (uint)c64c;
                    continue;
                }
                if (c == 65) // A
                {
                    drawI++;
                    d = DrawNum();
                    if (numInvalid || numUndefined) throw new QbError(5);
                    if (d == 0) ta = 0;
                    else if (d == 1) ta = 90;
                    else if (d == 2) ta = 180;
                    else if (d == 3) ta = 270;
                    else throw new QbError(5);
                    drawTa = ta;
                    TaEntry();
                    continue;
                }
                // X (execute substring via VARPTR$) needs the DOS data block: not supported
                if (c == 32 || c == 9 || c == 59) { drawI++; continue; }
                throw new QbError(5);
            }

            void TaEntry()
            {
                vx = 0; vy = -1; ex = r; ey = -1; hx = r; hy = 0; fx = r; fy = 1;
                Rotate();
            }

            void Rotate()
            {
                double a = ta * 0.0174532925199433;
                double sinTa = Math.Sin(a), cosTa = Math.Cos(a), qx, qy;
                qx = vx; qy = vy; vx = qx * cosTa + qy * sinTa; vy = qy * cosTa - qx * sinTa;
                qx = hx; qy = hy; hx = qx * cosTa + qy * sinTa; hy = qy * cosTa - qx * sinTa;
                qx = ex; qy = ey; ex = qx * cosTa + qy * sinTa; ey = qy * cosTa - qx * sinTa;
                qx = fx; qy = fy; fx = qx * cosTa + qy * sinTa; fy = qy * cosTa - qx * sinTa;
            }

            void Udlr()
            {
                drawI++;
                double n = DrawNum();
                if (numInvalid) throw new QbError(5);
                if (numUndefined) n = 1;
                xx *= n;
                yy *= n;
                xx = xx * ir;
                double qx2 = px + xx * scale;
                double qy2 = py + yy * scale;
                if (!prefixB) PixelLine(Qbr(px), Qbr(py), Qbr(qx2), Qbr(qy2), col, 0xFFFF);
                if (!prefixN) { px = qx2; py = qy2; }
                prefixB = false; prefixN = false;
            }
        }

        // ================= POINT / PMAP =================

        /// <summary>POINT(x, y): the colour, or -1 outside the viewport.</summary>
        public int Point(float x, float y)
        {
            lock (Sync)
            {
                NotText();
                int x2 = MapX(x), y2 = MapY(y);
                if (x2 >= viewX1 && x2 <= viewX2 && y2 >= viewY1 && y2 <= viewY2)
                    return (int)(Px[y2 * Width + x2] & Mask);
                return -1;
            }
        }

        /// <summary>POINT(n): 0/1 = physical x/y of the last point, 2/3 = world x/y.</summary>
        public float PointFn(float n)
        {
            lock (Sync)
            {
                NotText();
                int i = QbrF(n);
                switch (i)
                {
                    case 0: return clipScale == 2 ? QbrF(gx * scaleX + scaleOffX) : QbrF(gx);
                    case 1: return clipScale == 2 ? QbrF(gy * scaleY + scaleOffY) : QbrF(gy);
                    case 2: return gx;
                    case 3: return gy;
                    default: throw new QbError(5);
                }
            }
        }

        public float PMap(float val, int option)
        {
            lock (Sync)
            {
                NotText();
                switch (option)
                {
                    case 0: return QbrF(val * scaleX + scaleOffX);
                    case 1: return QbrF(val * scaleY + scaleOffY);
                    case 2: return (float)((((double)QbrF(val)) - scaleOffX) / scaleX);
                    case 3: return (float)((((double)QbrF(val)) - scaleOffY) / scaleY);
                    default: throw new QbError(5);
                }
            }
        }

        // ================= VIEW / WINDOW =================

        /// <summary>VIEW [SCREEN] (x1,y1)-(x2,y2) [, fill [, border]]; hasCoords false = plain VIEW.</summary>
        public void View(bool hasCoords, bool screen, int x1, int y1, int x2, int y2, uint fill, bool hasFill, uint border, bool hasBorder)
        {
            lock (Sync)
            {
                if (hasCoords)
                {
                    NotText();
                    if (x1 < 0 || x1 >= Width || y1 < 0 || y1 >= Height || x2 < 0 || x2 >= Width || y2 < 0 || y2 >= Height)
                        throw new QbError(5);
                }
                else if (screen || hasFill || hasBorder) throw new QbError(5);

                drawTa = 0.0;
                drawScale = 1.0;
                int i;
                if (hasCoords)
                {
                    if (x2 < x1) { i = x1; x1 = x2; x2 = i; }
                    if (y2 < y1) { i = y1; y1 = y2; y2 = i; }
                    viewX1 = x1; viewY1 = y1; viewX2 = x2; viewY2 = y2;
                    if (!screen) { viewOffX = x1; viewOffY = y1; }
                    else { viewOffX = 0; viewOffY = 0; }
                    if (clipScale == 0) clipScale = 1;
                }
                else
                {
                    viewX1 = 0; viewY1 = 0; viewX2 = Width - 1; viewY2 = Height - 1;
                    viewOffX = 0; viewOffY = 0;
                    if (clipScale == 1) clipScale = 0;
                }

                if (hasFill) BoxFill(winX1, winY1, winX2, winY2, fill);

                if (hasBorder)
                {
                    int bx, by;
                    by = viewY1 - 1;
                    if (by >= 0 && by < Height)
                        for (bx = viewX1 - 1; bx <= viewX2; bx++)
                            if (bx >= 0 && bx < Width) Plot(bx, by, border);
                    by = viewY2 + 1;
                    if (by >= 0 && by < Height)
                        for (bx = viewX1 - 1; bx <= viewX2; bx++)
                            if (bx >= 0 && bx < Width) Plot(bx, by, border);
                    bx = viewX1 - 1;
                    if (bx >= 0 && bx < Width)
                        for (by = viewY1 - 1; by <= viewY2; by++)
                            if (by >= 0 && by < Height) Plot(bx, by, border);
                    bx = viewX2 + 1;
                    if (bx >= 0 && bx < Width)
                        for (by = viewY1 - 1; by <= viewY2 + 1; by++)
                            if (by >= 0 && by < Height) Plot(bx, by, border);
                }
                Version++;
            }
        }

        /// <summary>WINDOW [SCREEN] (x1,y1)-(x2,y2); hasCoords false = plain WINDOW (back to pixels).</summary>
        public void Window(bool hasCoords, bool screen, float x1, float y1, float x2, float y2)
        {
            lock (Sync)
            {
                NotText();
                if (!hasCoords && screen) throw new QbError(5);
                float i, oldX, oldY;
                if (clipScale == 2)
                {
                    oldX = gx * scaleX + scaleOffX;
                    oldY = gy * scaleY + scaleOffY;
                }
                else { oldX = gx; oldY = gy; }

                if (hasCoords)
                {
                    if (x1 == x2) throw new QbError(5);
                    if (y1 == y2) throw new QbError(5);
                    if (x1 > x2) { i = x1; x1 = x2; x2 = i; }
                    if (y1 > y2) { i = y1; y1 = y2; y2 = i; }
                    if (!screen) { i = y1; y1 = y2; y2 = i; }
                    clipScale = 2;
                    if (screen || (viewOffX == viewX1 && viewOffY == viewY1))
                    {
                        scaleX = ((float)(viewX2 - viewX1)) / (x2 - x1);
                        scaleY = ((float)(viewY2 - viewY1)) / (y2 - y1);
                        scaleOffX = viewX1 - viewOffX - x1 * scaleX;
                        scaleOffY = viewY1 - viewOffY - y1 * scaleY;
                    }
                    else
                    {
                        // VIEW SCREEN keeps window coordinates screen-based
                        scaleX = ((float)(Width - 1)) / (x2 - x1);
                        scaleY = ((float)(Height - 1)) / (y2 - y1);
                        scaleOffX = -x1 * scaleX;
                        scaleOffY = -y1 * scaleY;
                    }
                    winX1 = x1; winX2 = x2; winY1 = y1; winY2 = y2;

                    if (!(x1 == 0 && y1 == 0 && x2 == Width - 1 && y2 == Height - 1 && scaleX == 1 && scaleY == 1 && scaleOffX == 0 && scaleOffY == 0))
                    {
                        gx = (oldX - scaleOffX) / scaleX;
                        gy = (oldY - scaleOffY) / scaleY;
                        Version++;
                        return;
                    }
                }

                // restore default WINDOW coordinates
                clipScale = 1;
                scaleX = 1; scaleY = 1; scaleOffX = 0; scaleOffY = 0;
                winX1 = 0; winX2 = Width - 1; winY1 = 0; winY2 = Height - 1;
                if (viewX1 == 0 && viewY1 == 0 && viewX2 == Width - 1 && viewY2 == Height - 1 && viewOffX == 0 && viewOffY == 0)
                    clipScale = 0;
                gx = oldX; gy = oldY;
                Version++;
            }
        }

        // ================= graphics GET / PUT =================

        /// <summary>GET (x1,y1)-(x2,y2), array: the libqb (QB-compatible) planar image layout.</summary>
        public void GraphicsGet(bool step1, float x1f, float y1f, bool step2, float x2f, float y2f, Span<byte> ele)
        {
            lock (Sync)
            {
                NotText();
                if (step1) { x1f = gx + x1f; y1f = gy + y1f; }
                gx = x1f; gy = y1f;
                if (step2) { x2f = gx + x2f; y2f = gy + y2f; }
                gx = x2f; gy = y2f;

                int x1 = MapX(x1f), y1 = MapY(y1f), x2 = MapX(x2f), y2 = MapY(y2f), z;
                if (x2 < x1) { z = x1; x1 = x2; x2 = z; }
                if (y2 < y1) { z = y1; y1 = y2; y2 = z; }
                int sx = Width, sy = Height;
                if (x1 < 0 || y1 < 0 || x2 >= sx || y2 >= sy) throw new QbError(5);

                var px = Px;
                int w = x2 - x1 + 1, h = y2 - y1 + 1, bits = BitsPerPixel, cp = 4, bytes;
                switch (bits)
                {
                    case 1:
                        z = (w + 7) >> 3;
                        bytes = z * h + 4;
                        if (bytes > ele.Length) throw new QbError(5);
                        PutDims(ele, w, h);
                        for (int y = y1; y <= y2; y++)
                        {
                            int z2 = 128, col2 = 0, off = y * sx + x1;
                            for (int x = x1; x <= x2; x++)
                            {
                                if (px[off] != 0) col2 |= z2;
                                z2 >>= 1;
                                if (z2 == 0) { z2 = 128; ele[cp++] = (byte)col2; col2 = 0; }
                                off++;
                            }
                            if (z2 != 128) ele[cp++] = (byte)col2;
                        }
                        break;
                    case 2:
                        // libqb checks (w + 7) >> 3 bytes per row and pads a partial last byte with a
                        // stale value; this uses QB's true row size and pads with the shifted pixels.
                        z = (w * 2 + 7) >> 3;
                        bytes = z * h + 4;
                        if (bytes > ele.Length) throw new QbError(5);
                        PutDims(ele, w * 2, h);
                        for (int y = y1; y <= y2; y++)
                        {
                            int bt = 0, x3 = 0, off = y * sx + x1;
                            for (int x = x1; x <= x2; x++)
                            {
                                bt = (bt << 2) | px[off];
                                if ((x3 & 3) == 3) { ele[cp++] = (byte)bt; bt = 0; }
                                x3++;
                                off++;
                            }
                            if ((x3 & 3) != 0) ele[cp++] = (byte)(bt << ((4 - (x3 & 3)) << 1));
                        }
                        break;
                    case 4:
                        {
                            z = (w + 7) >> 3;
                            bytes = z * 4 * h + 4;
                            if (bytes > ele.Length) throw new QbError(5);
                            PutDims(ele, w, h);
                            int y3 = 0;
                            for (int y = y1; y <= y2; y++)
                            {
                                int z2 = 128, off = y * sx + x1;
                                int cp1 = cp + y3 * z * 4, cp2 = cp1 + z, cp3 = cp1 + z * 2, cp4 = cp1 + z * 3;
                                int c1 = 0, c2 = 0, c3 = 0, c4 = 0;
                                for (int x = x1; x <= x2; x++)
                                {
                                    int col = px[off];
                                    if ((col & 1) != 0) c1 |= z2;
                                    if ((col & 2) != 0) c2 |= z2;
                                    if ((col & 4) != 0) c3 |= z2;
                                    if ((col & 8) != 0) c4 |= z2;
                                    z2 >>= 1;
                                    if (z2 == 0)
                                    {
                                        z2 = 128;
                                        ele[cp1++] = (byte)c1; ele[cp2++] = (byte)c2; ele[cp3++] = (byte)c3; ele[cp4++] = (byte)c4;
                                        c1 = c2 = c3 = c4 = 0;
                                    }
                                    off++;
                                }
                                if (z2 != 128) { ele[cp1] = (byte)c1; ele[cp2] = (byte)c2; ele[cp3] = (byte)c3; ele[cp4] = (byte)c4; }
                                y3++;
                            }
                            break;
                        }
                    default:
                        bytes = w * h + 4;
                        if (bytes > ele.Length) throw new QbError(5);
                        PutDims(ele, w * 8, h);
                        for (int y = y1; y <= y2; y++)
                        {
                            px.AsSpan(y * sx + x1, w).CopyTo(ele.Slice(cp));
                            cp += w;
                        }
                        break;
                }
            }
        }

        static void PutDims(Span<byte> ele, int w, int h)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(ele, (ushort)w);
            BinaryPrimitives.WriteUInt16LittleEndian(ele.Slice(2), (ushort)h);
        }

        /// <summary>PUT (x,y), array [, action]: 0 XOR, 1 PSET, 2 PRESET, 3 AND, 4 OR.</summary>
        public void GraphicsPut(bool step, float x1f, float y1f, ReadOnlySpan<byte> ele, int option)
        {
            lock (Sync)
            {
                NotText();
                if (step)
                {
                    x1f += gx; y1f += gy;
                    gx = x1f; gy = y1f;
                }
                int x1 = MapX(x1f), y1 = MapY(y1f);
                int sx = Width, sy = Height, bits = BitsPerPixel;
                if (4 > ele.Length) throw new QbError(5);
                int w = BinaryPrimitives.ReadUInt16LittleEndian(ele), h = BinaryPrimitives.ReadUInt16LittleEndian(ele.Slice(2));
                int z = w;
                if (bits == 2) { if ((w & 1) != 0) throw new QbError(5); w >>= 1; }
                if (bits == 8) { if ((w & 7) != 0) throw new QbError(5); w >>= 3; }
                int x2 = x1 + w - 1, y2 = y1 + h - 1;
                if (x1 < 0 || y1 < 0 || x2 >= sx || y2 >= sy) throw new QbError(5);
                z = (z + 7) >> 3;
                int bytes = h * z;
                if (bits == 4) bytes *= 4;
                if (bytes + 4 > ele.Length) throw new QbError(5);

                uint pixelmask = Mask;
                var px = Px;
                int cp = 4;
                for (int y = y1, y3 = 0; y <= y2; y++, y3++)
                {
                    int offp = y * sx + x1, x3 = 0;
                    int cp1 = cp + y3 * z * 4, cp2 = cp1 + z, cp3 = cp1 + z * 2, cp4 = cp1 + z * 3;
                    uint c1 = 0, c2 = 0, c3 = 0, c4 = 0;
                    for (int x = x1; x <= x2; x++)
                    {
                        uint col;
                        switch (bits)
                        {
                            case 1:
                                if (x3-- == 0) { x3 = 7; c2 = ele[cp++]; }
                                col = (c2 >> x3) & 1;
                                break;
                            case 2:
                                if (x3-- == 0) { x3 = 3; c2 = ele[cp++]; }
                                col = (c2 >> (x3 << 1)) & 3;
                                break;
                            case 4:
                                if (x3-- == 0)
                                {
                                    x3 = 7;
                                    c1 = ele[cp1++]; c2 = (uint)ele[cp2++] << 1; c3 = (uint)ele[cp3++] << 2; c4 = (uint)ele[cp4++] << 3;
                                }
                                col = ((c1 >> x3) & 1) | ((c2 >> x3) & 2) | ((c3 >> x3) & 4) | ((c4 >> x3) & 8);
                                break;
                            default:
                                col = ele[cp++];
                                break;
                        }
                        switch (option)
                        {
                            case 1: px[offp] = (byte)col; break;
                            case 2: px[offp] = (byte)(~col & pixelmask); break;
                            case 3: px[offp] &= (byte)col; break;
                            case 4: px[offp] |= (byte)col; break;
                            default: px[offp] ^= (byte)col; break;
                        }
                        offp++;
                    }
                }
                Version++;
            }
        }
    }

    public static partial class Qb
    {
        static bool Given(double d) => !double.IsNaN(d);

        /// <summary>A colour / attribute argument as libqb receives it (uint32 from a rounded value).</summary>
        static uint GCol(double d)
        {
            if (double.IsNaN(d)) return 0;
            double r = Math.Round(d, MidpointRounding.ToEven);
            if (r < -2147483648.0 || r > 4294967295.0) throw new QbError(6);
            return r < 0 ? (uint)(int)r : (uint)r;
        }

        public static void PSet(bool step, double x, double y, double color) =>
            Scr.PSet(step, (float)x, (float)y, GCol(color), Given(color));

        public static void PReset(bool step, double x, double y, double color) =>
            Scr.PReset(step, (float)x, (float)y, GCol(color), Given(color));

        /// <summary>LINE [[STEP](x1,y1)]-[STEP](x2,y2) [,[color] [,[B|BF] [,style]]]; box 0 none, 1 B, 2 BF.</summary>
        public static void Line(bool hasFrom, bool step1, double x1, double y1, bool step2, double x2, double y2, double color, int box, double style) =>
            Scr.Line(hasFrom, step1, (float)x1, (float)y1, step2, (float)x2, (float)y2, GCol(color), Given(color), box, GCol(style), Given(style));

        public static void Circle(bool step, double x, double y, double radius, double color, double start, double end, double aspect) =>
            Scr.Circle(step, x, y, radius, GCol(color), Given(color), start, Given(start), end, Given(end), aspect, Given(aspect));

        /// <summary>PAINT [STEP](x,y) [,[color|tile$] [,[border] [,background$]]].</summary>
        public static void Paint(bool step, double x, double y, double paintColor, string tile, double border, string background)
        {
            if (tile != null) Scr.PaintTile(step, (float)x, (float)y, tile, GCol(border), Given(border));
            else Scr.Paint(step, (float)x, (float)y, GCol(paintColor), Given(paintColor), GCol(border), Given(border), background != null);
        }

        public static void Draw(string commands) => Scr.Draw(commands);

        public static short Point(double x, double y) => (short)Scr.Point((float)x, (float)y);

        public static float PointFn(double n) => Scr.PointFn((float)n);

        public static float PMap(double coord, double n) => Scr.PMap((float)coord, CLng(n));

        public static void View(bool screen, double x1, double y1, double x2, double y2, double fill, double border) =>
            Scr.View(true, screen, CLng(x1), CLng(y1), CLng(x2), CLng(y2), GCol(fill), Given(fill), GCol(border), Given(border));

        public static void ViewOff() => Scr.View(false, false, 0, 0, 0, 0, 0, false, 0, false);

        public static void Window(bool screen, double x1, double y1, double x2, double y2) =>
            Scr.Window(true, screen, (float)x1, (float)y1, (float)x2, (float)y2);

        public static void WindowOff() => Scr.Window(false, false, 0, 0, 0, 0);

        /// <summary>GET (x1,y1)-(x2,y2), array[(index)]: index null = the first element.</summary>
        public static void GraphicsGet<T>(bool step1, double x1, double y1, bool step2, double x2, double y2, QbArray<T> array, int[] index) where T : unmanaged =>
            Scr.GraphicsGet(step1, (float)x1, (float)y1, step2, (float)x2, (float)y2, A(array).BytesFrom(index));

        /// <summary>PUT (x,y), array[(index)] [, action]: 0 XOR (default), 1 PSET, 2 PRESET, 3 AND, 4 OR.</summary>
        public static void GraphicsPut<T>(bool step, double x, double y, QbArray<T> array, int[] index, int action) where T : unmanaged =>
            Scr.GraphicsPut(step, (float)x, (float)y, A(array).BytesFrom(index), action);
    }
}
