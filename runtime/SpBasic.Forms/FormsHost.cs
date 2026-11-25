// The SP Basic window: shows the runtime's screen (QbScreen) and feeds keys to the program.
// The program runs on its own thread; this window only reads the screen model and redraws
// when it changes, so the program behaves exactly as it would anywhere else.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using SpBasic.Runtime;

namespace SpBasic.Forms
{
    public static class FormsHost
    {
        /// <summary>Run a compiled SP Basic program in a window. main is the program's Main.</summary>
        public static int Run(Func<int> main, string title)
        {
            Application.SetHighDpiMode(HighDpiMode.SystemAware);
            Application.EnableVisualStyles();
            var form = new QbWindow(title);
            Qb.Screen.AttachModel();
            Qb.Host = form;
            int rc = 0;
            var worker = new Thread(() =>
            {
                try { rc = main(); }
                catch (Exception e) { rc = 3; ShowCrash(form, e); }
                form.ProgramEnded();
            }) { IsBackground = true, Name = "SP Basic program" };
            form.Shown += (s, e) => worker.Start();
            Application.Run(form);
            return rc;
        }

        static void ShowCrash(QbWindow form, Exception e)
        {
            // an SP Basic bug, not a QB error: show it in the window instead of vanishing
            Qb.Scr.Write("\r\nSP Basic internal error: " + e.GetType().Name + ": " + e.Message + "\r\n");
        }
    }

    sealed class QbWindow : Form, IQbHost
    {
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 16 };
        Bitmap frame;
        int shownVersion = -1;
        bool ended, cursorOn;
        int blink;

        public QbWindow(string title)
        {
            Text = title + " - SP Basic";
            BackColor = Color.Black;
            DoubleBuffered = true;
            KeyPreview = true;
            FormBorderStyle = FormBorderStyle.Sizable;
            ClientSize = new Size(640 + 16, 400 + 16);
            StartPosition = FormStartPosition.CenterScreen;
            timer.Tick += (s, e) => Tick();
            timer.Start();
        }

        public void Present() { /* the timer polls the screen's Version */ }

        /// <summary>The program returned: QB's "Press any key to continue", then close.</summary>
        public void ProgramEnded()
        {
            var scr = Qb.Scr;
            lock (scr.Sync)
            {
                scr.Fg = scr.Mode == 0 ? 7 : scr.ColorMask >= 15 ? 15 : scr.ColorMask;
                scr.CurRow = scr.Rows;
                scr.CurCol = 1;
                string msg = "Press any key to continue";
                for (int i = 0; i < msg.Length && i < scr.Cols; i++) scr.PutChar(scr.Rows, i + 1, msg[i]);
                scr.Version++;
            }
            while (Qb.Keys.TryTake(out _)) { }
            ended = true;
        }

        void Tick()
        {
            var scr = Qb.Scr;
            blink++;
            bool cursor = scr.Mode == 0 && (scr.CursorVisible) && (blink / 16) % 2 == 0;
            if (scr.Version == shownVersion && cursor == cursorOn) return;
            cursorOn = cursor;
            shownVersion = scr.Version;
            var rgb = scr.RenderRgb(out int w, out int h);
            if (frame == null || frame.Width != w || frame.Height != h)
            {
                frame?.Dispose();
                frame = new Bitmap(w, h, PixelFormat.Format32bppRgb);
                FitWindow(w, h);
            }
            var data = frame.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
            var ints = new int[w * h];
            for (int i = 0; i < ints.Length; i++) ints[i] = (int)rgb[i];
            if (cursor)
            {
                // underline cursor on the last two lines of the cell
                int cw = 8, ch = h / scr.Rows, x0 = (scr.CurCol - 1) * cw, y0 = (scr.CurRow - 1) * ch;
                if (scr.CurCol <= scr.Cols)
                    for (int y = ch - 2; y < ch; y++)
                        for (int x = 0; x < cw; x++) ints[(y0 + y) * w + x0 + x] = (int)scr.Pal[7];
            }
            Marshal.Copy(ints, 0, data.Scan0, ints.Length);
            frame.UnlockBits(data);
            Invalidate();
        }

        /// <summary>Pixel-aspect for the mode: 320x200 and 640x200 modes are shown 4:3.</summary>
        Size DisplaySize(int w, int h)
        {
            int sx = w < 640 ? 2 : 1;
            int sy = h <= 200 ? (w < 640 ? 2 : 2) : 1;
            return new Size(w * sx, h * sy);
        }

        void FitWindow(int w, int h)
        {
            var want = DisplaySize(w, h);
            if (WindowState == FormWindowState.Normal) ClientSize = want;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (frame == null) return;
            var want = DisplaySize(frame.Width, frame.Height);
            // keep the aspect ratio, centred
            double scale = Math.Min((double)ClientSize.Width / want.Width, (double)ClientSize.Height / want.Height);
            int dw = (int)(want.Width * scale), dh = (int)(want.Height * scale);
            int dx = (ClientSize.Width - dw) / 2, dy = (ClientSize.Height - dh) / 2;
            e.Graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
            e.Graphics.PixelOffsetMode = PixelOffsetMode.Half;
            e.Graphics.DrawImage(frame, new Rectangle(dx, dy, dw, dh));
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); Invalidate(); }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            Environment.Exit(0);
        }

        // ---------- keyboard ----------

        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            if (ended) { Close(); return; }
            Qb.KeyPressed(e.KeyChar.ToString());
            e.Handled = true;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Cancel || (e.Control && e.KeyCode == Keys.Pause)) { Environment.Exit(0); return; }
            int sc = Extended(e.KeyCode, e.Shift, e.Control, e.Alt);
            if (sc != 0)
            {
                if (ended) { Close(); return; }
                Qb.KeyPressed("\0" + (char)sc);
                e.Handled = true;
            }
        }

        protected override bool ProcessDialogKey(Keys keyData)
        {
            // arrows and Tab belong to the program, not to form navigation
            Keys k = keyData & Keys.KeyCode;
            if (k == Keys.Left || k == Keys.Right || k == Keys.Up || k == Keys.Down || k == Keys.Tab) return false;
            return base.ProcessDialogKey(keyData);
        }

        protected override bool IsInputKey(Keys keyData) => true;

        /// <summary>QB extended key codes (INKEY$ = CHR$(0) + CHR$(code)).</summary>
        static int Extended(Keys k, bool shift, bool ctrl, bool alt)
        {
            switch (k)
            {
                case Keys.Up: return 72;
                case Keys.Down: return 80;
                case Keys.Left: return ctrl ? 115 : 75;
                case Keys.Right: return ctrl ? 116 : 77;
                case Keys.Home: return ctrl ? 119 : 71;
                case Keys.End: return ctrl ? 117 : 79;
                case Keys.PageUp: return ctrl ? 132 : 73;
                case Keys.PageDown: return ctrl ? 118 : 81;
                case Keys.Insert: return 82;
                case Keys.Delete: return 83;
                case Keys.F11: return 133;
                case Keys.F12: return 134;
            }
            if (k >= Keys.F1 && k <= Keys.F10)
            {
                int n = k - Keys.F1;
                return alt ? 104 + n : ctrl ? 94 + n : shift ? 84 + n : 59 + n;
            }
            return 0;
        }
    }
}
