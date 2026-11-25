// PRINT / WRITE / INPUT targets: the screen (channel 0) and open files.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

namespace SpBasic.Runtime
{
    /// <summary>Anything PRINT can write to. Tracks the column for commas, TAB and SPC.</summary>
    public abstract class QbChannel
    {
        /// <summary>0-based print column.</summary>
        public int Col;
        /// <summary>Line width for wrapping; 0 = never wrap (files).</summary>
        public int Width;

        protected abstract void Raw(string s);

        public void Str(string s)
        {
            if (Width > 0 && Col > 0 && Col + s.Length > Width && s.IndexOf('\n') < 0) NewLine();
            Raw(s);
            int nl = s.LastIndexOf('\n');
            Col = nl >= 0 ? s.Length - nl - 1 : Col + s.Length;
            AfterWrite();
        }

        /// <summary>The screen keeps Col in step with its own cursor (it wraps and scrolls itself).</summary>
        protected virtual void AfterWrite() { }

        // numbers print as STR$ plus one trailing space
        public void Num(short v) => Str(Qb.Str(v) + " ");
        public void Num(int v) => Str(Qb.Str(v) + " ");
        public void Num(float v) => Str(Qb.Str(v) + " ");
        public void Num(double v) => Str(Qb.Str(v) + " ");

        public virtual void NewLine() { Raw("\r\n"); Col = 0; AfterWrite(); }

        /// <summary>PRINT's comma: move to the next 14-column zone.</summary>
        public void Comma()
        {
            int next = (Col / 14 + 1) * 14;
            if (Width > 0 && next >= Width) { NewLine(); return; }
            Raw(new string(' ', next - Col));
            Col = next;
            AfterWrite();
        }

        public void Tab(double n)
        {
            int t = Qb.CLng(n);
            if (t < 1) t = 1;
            if (Width > 0 && t > Width) t = ((t - 1) % Width) + 1;
            if (t - 1 < Col) NewLine();
            if (t - 1 > Col) { Raw(new string(' ', t - 1 - Col)); Col = t - 1; AfterWrite(); }
        }

        public void Spc(double n)
        {
            int k = Qb.CLng(n);
            if (k < 0) k = 0;
            if (Width > 0) k %= Width;
            Str(new string(' ', k));
        }

        public void Using(string format, params object[] items) => Str(NumFormat.Using(format, items));

        // WRITE: strings quoted, numbers without padding, items separated by commas
        public void WriteItem(string s, bool last) => Str("\"" + s + "\"" + (last ? "" : ","));
        public void WriteItem(short v, bool last) => Str(Qb.Str(v).TrimStart(' ') + (last ? "" : ","));
        public void WriteItem(int v, bool last) => Str(Qb.Str(v).TrimStart(' ') + (last ? "" : ","));
        public void WriteItem(float v, bool last) => Str(Qb.Str(v).TrimStart(' ') + (last ? "" : ","));
        public void WriteItem(double v, bool last) => Str(Qb.Str(v).TrimStart(' ') + (last ? "" : ","));
    }

    /// <summary>Channel 0, the screen. Three ways of showing it:
    /// - model: the SP Basic screen (QbScreen), shown by a window host or saved as a screenshot
    ///   (SPBASIC_SCREENSHOT); the full QB screen with graphics;
    /// - console: text on System.Console (no window host, output not redirected);
    /// - stream: output redirected, behaving like QB64-PE's $CONSOLE:ONLY mode (CLS writes a form
    ///   feed, LOCATE and COLOR do nothing): what the text regression tests compare.</summary>
    public sealed class ScreenChannel : QbChannel
    {
        readonly bool redirected;
        readonly TextWriter w;

        /// <summary>Writing into the screen model (window host or screenshot).</summary>
        public bool UseModel { get; private set; }
        public bool StreamOnly => !UseModel;

        /// <summary>SPBASIC_SCREENSHOT=file.bmp: keep the model and save it when the program ends.</summary>
        public static readonly string ScreenshotFile = Environment.GetEnvironmentVariable("SPBASIC_SCREENSHOT");

        public ScreenChannel()
        {
            Width = 80;
            redirected = Console.IsOutputRedirected;
            if (redirected)
            {
                Width = 0;
                w = new StreamWriter(Console.OpenStandardOutput(), Encoding.Latin1) { AutoFlush = false };
            }
            else
            {
                w = Console.Out;
            }
        }

        /// <summary>From now on the screen is the model (called by the window host before the program starts).</summary>
        public void AttachModel()
        {
            UseModel = true;
            Width = Qb.Scr.Cols;
            Col = Qb.Scr.CurCol - 1;
        }

        public void ModeChanged() { if (UseModel) { Width = Qb.Scr.Cols; SyncFromModel(); } }

        public void SyncFromModel() { if (UseModel) Col = Math.Min(Qb.Scr.CurCol - 1, Qb.Scr.Cols); }

        protected override void AfterWrite() { if (UseModel) Col = Math.Min(Qb.Scr.CurCol - 1, Qb.Scr.Cols); }

        /// <summary>Test safety net: SPBASIC_MAX_OUTPUT (bytes) ends a runaway program by itself.</summary>
        static readonly long maxOutput = long.TryParse(Environment.GetEnvironmentVariable("SPBASIC_MAX_OUTPUT"), out var mo) ? mo : 0;
        long written;

        protected override void Raw(string s)
        {
            if (UseModel)
            {
                Qb.Scr.Write(s);
                if (maxOutput > 0 && (written += s.Length) > maxOutput) { Flush(); Environment.Exit(125); }
                return;
            }
            w.Write(s);
            if (maxOutput > 0 && (written += s.Length) > maxOutput)
            {
                w.Write("\r\n[SP Basic: output limit reached]\r\n");
                w.Flush();
                Environment.Exit(125);
            }
        }

        public void Flush()
        {
            if (UseModel) { Qb.Present(); return; }
            w.Flush();
        }

        /// <summary>Program end: save the screenshot if one was asked for.</summary>
        public void Finish()
        {
            if (ScreenshotFile != null) Qb.Scr.SaveBmp(ScreenshotFile);
            Flush();
            if (UseModel && redirected) w.Flush();
        }

        /// <summary>Before an error message: start a fresh line if the cursor isn't at column 1.</summary>
        public void FlushLine() { if (Col != 0) NewLine(); }

        /// <summary>Text also sent to redirected output in model mode (error messages, for the test logs).</summary>
        public void Echo(string s) { if (UseModel && redirected) w.Write(s); }

        public void Cls(int what = -1)
        {
            if (UseModel) { Qb.Scr.Cls(what); Col = 0; Qb.Present(); return; }
            if (redirected) { Raw("\f"); Col = 0; return; }
            Console.Clear();
            Col = 0;
        }

        public void Locate(int row, int col, int cursor = -1)
        {
            if (UseModel) { Qb.Scr.Locate(row, col, cursor); Col = Qb.Scr.CurCol - 1; return; }
            if (redirected) return;
            try
            {
                int r = row > 0 ? row - 1 : Console.CursorTop;
                int c = col > 0 ? col - 1 : Console.CursorLeft;
                Console.SetCursorPosition(c, r);
                Col = c;
            }
            catch (ArgumentOutOfRangeException) { throw new QbError(5); }
        }

        public void Color(int fg, int bg)
        {
            if (UseModel) { Qb.Scr.Color(fg, bg); return; }
            if (redirected) return;
            if (fg >= 0) Console.ForegroundColor = (ConsoleColor)(fg & 15);
            if (bg >= 0) Console.BackgroundColor = (ConsoleColor)(bg & 7);
        }

        public int CsrLin => UseModel ? Qb.Scr.CurRow : redirected ? 1 : Console.CursorTop + 1;
        public int Pos => UseModel ? Math.Min(Qb.Scr.CurCol, Qb.Scr.Cols) : Col + 1;
    }

    /// <summary>One FIELD #n entry: a width and the string variable bound to it.</summary>
    public sealed class QbField
    {
        public readonly int Width;
        public readonly Func<string> Get;
        public readonly Action<string> Set;
        public QbField(double width, Func<string> get, Action<string> set) { Width = Qb.CLng(width); Get = get; Set = set; }
    }

    /// <summary>A file opened FOR INPUT / OUTPUT / APPEND / RANDOM / BINARY.</summary>
    public sealed class FileChannel : QbChannel
    {
        public readonly char Mode; // I, O, A, R, B
        readonly FileStream fs;
        readonly byte[] inData;
        int inPos;
        public readonly int RecLen;
        long lastRec;              // RANDOM: record number of the last GET/PUT
        bool pastEnd;              // RANDOM/BINARY: the last GET ran off the end
        QbField[] fields;

        public FileChannel(string path, char mode, int recLen)
        {
            Mode = mode;
            RecLen = recLen > 0 ? recLen : 128;
            try
            {
                switch (mode)
                {
                    case 'I': inData = File.ReadAllBytes(path); break;
                    case 'O': fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read); break;
                    case 'A': fs = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read); break;
                    default: fs = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite); break;
                }
            }
            catch (FileNotFoundException) { throw new QbError(53); }
            catch (DirectoryNotFoundException) { throw new QbError(76); }
            catch (UnauthorizedAccessException) { throw new QbError(75); }
            catch (IOException) { throw new QbError(75); }
        }

        protected override void Raw(string s)
        {
            if (fs == null || Mode == 'R') throw new QbError(54);
            byte[] b = Encoding.Latin1.GetBytes(s);
            fs.Write(b, 0, b.Length);
        }

        public void Close() { fs?.Dispose(); }

        public bool Eof
        {
            get
            {
                if (inData != null) return inPos >= inData.Length || inData[inPos] == 26;
                if (Mode == 'R' || Mode == 'B') return pastEnd;
                return true;
            }
        }

        public long Lof => inData != null ? inData.Length : fs.Length;

        /// <summary>LOC: last record (RANDOM), current byte position (BINARY), position / 128 (sequential).</summary>
        public int Loc
        {
            get
            {
                if (Mode == 'R') return (int)lastRec;
                if (Mode == 'B') return (int)fs.Position;
                long pos = inData != null ? inPos : fs.Position;
                return (int)((pos + 127) / 128);
            }
        }

        /// <summary>SEEK(n): the next record (RANDOM) or byte (others), counting from 1.</summary>
        public int SeekPos => Mode == 'R' ? (int)lastRec + 1 : (int)((inData != null ? inPos : fs.Position) + 1);

        /// <summary>SEEK #n, pos</summary>
        public void SeekTo(double pos)
        {
            long p = Qb.CLng(pos);
            if (p < 1) throw new QbError(63);
            if (Mode == 'R') { lastRec = p - 1; fs.Position = (p - 1) * RecLen; }
            else if (inData != null) inPos = (int)Math.Min(p - 1, inData.Length);
            else fs.Position = p - 1;
        }

        // ---------- RANDOM: FIELD / GET / PUT of the record buffer ----------

        public void Field(QbField[] list)
        {
            if (Mode != 'R') throw new QbError(54);
            int total = 0;
            foreach (var f in list) total += f.Width;
            if (total > RecLen) throw new QbError(50);
            fields = list;
            foreach (var f in list) f.Set(new string(' ', f.Width));
        }

        long RecordNumber(double pos)
        {
            long rec = double.IsNaN(pos) ? lastRec + 1 : Qb.CLng(pos);
            if (rec < 1) throw new QbError(63);
            return rec;
        }

        byte[] ReadAt(long offset, int count)
        {
            var b = new byte[count];
            fs.Position = offset;
            int got = 0;
            while (got < count)
            {
                int n = fs.Read(b, got, count - got);
                if (n <= 0) break;
                got += n;
            }
            pastEnd = got < count;
            return b;
        }

        public void GetRecord(double pos)
        {
            if (Mode != 'R') throw new QbError(54);
            long rec = RecordNumber(pos);
            byte[] b = ReadAt((rec - 1) * RecLen, RecLen);
            lastRec = rec;
            if (fields == null) return;
            int at = 0;
            foreach (var f in fields) { f.Set(Encoding.Latin1.GetString(b, at, f.Width)); at += f.Width; }
        }

        public void PutRecord(double pos)
        {
            if (Mode != 'R') throw new QbError(54);
            long rec = RecordNumber(pos);
            var b = new byte[RecLen];
            if (fields != null)
            {
                int at = 0;
                foreach (var f in fields)
                {
                    string v = Qb.Fix(f.Get(), f.Width);
                    Encoding.Latin1.GetBytes(v, 0, f.Width, b, at);
                    at += f.Width;
                }
            }
            fs.Position = (rec - 1) * RecLen;
            fs.Write(b, 0, b.Length);
            lastRec = rec;
        }

        // ---------- GET / PUT of a variable (RANDOM record or BINARY byte position) ----------

        public void Get<T>(double pos, ref T v, int fixedLen)
        {
            if (Mode == 'R')
            {
                long rec = RecordNumber(pos);
                byte[] b = ReadAt((rec - 1) * RecLen, RecLen);
                lastRec = rec;
                int at = 0;
                v = (T)QbBinary.Read(typeof(T), b, ref at, fixedLen, true, v);
                return;
            }
            if (Mode != 'B') throw new QbError(54);
            if (!double.IsNaN(pos)) SeekTo(pos);
            int size = QbBinary.Size(v, typeof(T), fixedLen, false);
            byte[] d = ReadAt(fs.Position, size);
            int k = 0;
            v = (T)QbBinary.Read(typeof(T), d, ref k, fixedLen, false, v);
        }

        public void Put<T>(double pos, T v, int fixedLen)
        {
            if (Mode == 'R')
            {
                long rec = RecordNumber(pos);
                byte[] data = QbBinary.Write(v, typeof(T), fixedLen, true);
                if (data.Length > RecLen) throw new QbError(59);
                var b = new byte[RecLen];
                Array.Copy(data, b, data.Length);
                fs.Position = (rec - 1) * RecLen;
                fs.Write(b, 0, b.Length);
                lastRec = rec;
                return;
            }
            if (Mode != 'B') throw new QbError(54);
            if (!double.IsNaN(pos)) SeekTo(pos);
            byte[] d = QbBinary.Write(v, typeof(T), fixedLen, false);
            fs.Write(d, 0, d.Length);
        }

        /// <summary>INPUT$(n, #f)</summary>
        public string ReadChars(int n)
        {
            if (n < 0) throw new QbError(5);
            if (inData != null)
            {
                if (inPos + n > inData.Length) throw new QbError(62);
                string s = Encoding.Latin1.GetString(inData, inPos, n);
                inPos += n;
                return s;
            }
            if (Mode != 'B') throw new QbError(54);
            byte[] b = ReadAt(fs.Position, n);
            if (pastEnd) throw new QbError(62);
            return Encoding.Latin1.GetString(b);
        }

        int Peek() => inPos < inData.Length ? inData[inPos] : -1;

        void NeedInput()
        {
            if (inData == null) throw new QbError(54);
            if (Eof) throw new QbError(62);
        }

        void SkipSpaces() { while (Peek() == ' ' || Peek() == '\t') inPos++; }

        void EndOfItem()
        {
            SkipSpaces();
            int c = Peek();
            if (c == ',') { inPos++; return; }
            if (c == '\r') { inPos++; if (Peek() == '\n') inPos++; return; }
            if (c == '\n') { inPos++; }
        }

        /// <summary>INPUT # into a string variable.</summary>
        public string InputStr()
        {
            NeedInput();
            while (Peek() == ' ' || Peek() == '\t' || Peek() == '\r' || Peek() == '\n') inPos++;
            if (Eof) throw new QbError(62);
            var sb = new StringBuilder();
            if (Peek() == '"')
            {
                inPos++;
                while (Peek() >= 0 && Peek() != '"' && Peek() != '\r' && Peek() != '\n') sb.Append((char)inData[inPos++]);
                if (Peek() == '"') inPos++;
                // anything after the closing quote up to the delimiter is ignored
                while (Peek() >= 0 && Peek() != ',' && Peek() != '\r' && Peek() != '\n') inPos++;
                EndOfItem();
                return sb.ToString();
            }
            while (Peek() >= 0 && Peek() != ',' && Peek() != '\r' && Peek() != '\n' && Peek() != 26) sb.Append((char)inData[inPos++]);
            EndOfItem();
            return sb.ToString().TrimEnd(' ', '\t');
        }

        /// <summary>INPUT # into a numeric variable.</summary>
        public double InputNum()
        {
            NeedInput();
            while (Peek() == ' ' || Peek() == '\t' || Peek() == '\r' || Peek() == '\n') inPos++;
            if (Eof) throw new QbError(62);
            var sb = new StringBuilder();
            while (Peek() >= 0 && Peek() != ',' && Peek() != ' ' && Peek() != '\t' && Peek() != '\r' && Peek() != '\n' && Peek() != 26)
                sb.Append((char)inData[inPos++]);
            EndOfItem();
            return Qb.Val(sb.ToString());
        }

        /// <summary>LINE INPUT #.</summary>
        public string LineInput()
        {
            NeedInput();
            var sb = new StringBuilder();
            while (Peek() >= 0 && Peek() != '\r' && Peek() != '\n' && Peek() != 26) sb.Append((char)inData[inPos++]);
            if (Peek() == '\r') inPos++;
            if (Peek() == '\n') inPos++;
            return sb.ToString();
        }
    }

    public static partial class Qb
    {
        public static readonly ScreenChannel Screen = new ScreenChannel();
        static readonly Dictionary<int, FileChannel> files = new Dictionary<int, FileChannel>();

        public static FileChannel File(double number)
        {
            int n = CLng(number);
            if (!files.TryGetValue(n, out var f)) throw new QbError(52);
            return f;
        }

        /// <summary>OPEN path FOR mode AS #n [LEN = recLen]. mode: I, O, A, R, B.</summary>
        public static void Open(string path, char mode, double number, double recLen = 0)
        {
            int n = CLng(number);
            if (n < 1 || n > 255) throw new QbError(52);
            if (files.ContainsKey(n)) throw new QbError(55);
            if (path.Length == 0) throw new QbError(64);
            int len = CLng(recLen);
            if (len < 0 || len > 32767) throw new QbError(5);
            files[n] = new FileChannel(path, mode, len);
        }

        public static int Loc(double number) => File(number).Loc;
        public static int Seek(double number) => File(number).SeekPos;
        public static void Seek(double number, double pos) => File(number).SeekTo(pos);

        /// <summary>INPUT$(n): n keys from the keyboard, not echoed.</summary>
        public static string InputChars(double count)
        {
            int n = CLng(count);
            if (n < 1 || n > 32767) throw new QbError(5);
            Screen.Flush();
            var sb = new StringBuilder();
            while (sb.Length < n)
            {
                if (Host != null)
                {
                    sb.Append(Keys.Take());
                    continue;
                }
                if (Console.IsInputRedirected)
                {
                    int c = Console.In.Read();
                    if (c < 0) throw new QbError(62);
                    sb.Append((char)c);
                }
                else
                {
                    var k = Console.ReadKey(true);
                    sb.Append(k.KeyChar != '\0' ? k.KeyChar.ToString() : "\0" + (char)ExtendedCode(k.Key));
                }
            }
            return sb.ToString(0, n);
        }

        public static string InputChars(double count, double number) => File(number).ReadChars(CLng(count));

        /// <summary>LSET: left-justify into the variable's current length (FIELD and fixed strings).</summary>
        public static string LSet(string target, string value)
        {
            int n = target.Length;
            return value.Length >= n ? value.Substring(0, n) : value + new string(' ', n - value.Length);
        }

        /// <summary>RSET: right-justify into the variable's current length.</summary>
        public static string RSet(string target, string value)
        {
            int n = target.Length;
            return value.Length >= n ? value.Substring(0, n) : new string(' ', n - value.Length) + value;
        }

        public static void Close(double number)
        {
            int n = CLng(number);
            if (files.TryGetValue(n, out var f)) { f.Close(); files.Remove(n); }
        }

        public static void CloseAll()
        {
            foreach (var f in files.Values) f.Close();
            files.Clear();
        }

        public static short Eof(double number) => B(File(number).Eof);
        public static int Lof(double number) => (int)File(number).Lof;

        public static short FreeFile()
        {
            for (short i = 1; i < 256; i++) if (!files.ContainsKey(i)) return i;
            throw new QbError(67);
        }

        public static void Kill(string path)
        {
            if (!System.IO.File.Exists(path)) throw new QbError(53);
            System.IO.File.Delete(path);
        }

        // omitted arguments arrive as NaN (older generated code passes -1)
        static int Opt(double v) => double.IsNaN(v) || v < 0 ? -1 : CLng(v);

        public static void Cls() => Screen.Cls();
        public static void Cls(double what) => Screen.Cls(Opt(what));
        public static void Locate(double row, double col) => Screen.Locate(Opt(row), Opt(col));
        public static void Locate(double row, double col, double cursor) => Screen.Locate(Opt(row), Opt(col), Opt(cursor));
        public static void Color(double fg, double bg) => Screen.Color(Opt(fg), Opt(bg));
        public static short CsrLin() => (short)Screen.CsrLin;
        public static short Pos(double dummy) => (short)Screen.Pos;

        // ---------- keyboard INPUT ----------

        /// <summary>One line typed by the user: in the window, edited on the SP Basic screen;
        /// otherwise from standard input (echoed onto the screen model if there is one).</summary>
        static string ReadUserLine()
        {
            Screen.Flush();
            if (Host != null)
            {
                var sb = new StringBuilder();
                bool cursor = Scr.CursorVisible;
                Scr.CursorVisible = true;
                try
                {
                    while (true)
                    {
                        Present();
                        string k = Keys.Take();
                        if (k == "\r") break;
                        if (k == "\b")
                        {
                            if (sb.Length == 0) continue;
                            sb.Length--;
                            if (Scr.CurCol > 1) Scr.CurCol--;
                            Scr.PutChar(Scr.CurRow, Scr.CurCol, ' ');
                            Scr.Version++;
                            Screen.SyncFromModel();
                            continue;
                        }
                        if (k.Length != 1 || k[0] < 32 || sb.Length >= 255) continue;
                        sb.Append(k);
                        Screen.Str(k);
                    }
                }
                finally { Scr.CursorVisible = cursor; }
                return sb.ToString();
            }
            string line = Console.In.ReadLine();
            if (line == null) throw new QbError(62);
            if (Screen.UseModel || (Console.IsInputRedirected && !Console.IsOutputRedirected)) Screen.Str(line);
            return line;
        }

        /// <summary>INPUT [prompt] vars: reads one line and splits it into the expected number of
        /// fields, re-asking with "Redo from start" when the count or a number is wrong.</summary>
        public static string[] InputFields(string prompt, bool questionMark, bool[] numeric)
        {
            while (true)
            {
                Screen.Str(prompt + (questionMark ? "? " : ""));
                string line = ReadUserLine();
                Screen.NewLine();
                var fields = SplitInput(line);
                bool ok = fields.Count == numeric.Length;
                for (int i = 0; ok && i < fields.Count; i++)
                    if (numeric[i] && !LooksNumeric(fields[i])) ok = false;
                if (ok) return fields.ToArray();
                Screen.Str("Redo from start");
                Screen.NewLine();
            }
        }

        public static string LineInputKeyboard(string prompt)
        {
            Screen.Str(prompt);
            string line = ReadUserLine();
            Screen.NewLine();
            return line;
        }

        static List<string> SplitInput(string line)
        {
            var list = new List<string>();
            int i = 0;
            while (true)
            {
                while (i < line.Length && line[i] == ' ') i++;
                var sb = new StringBuilder();
                if (i < line.Length && line[i] == '"')
                {
                    i++;
                    while (i < line.Length && line[i] != '"') sb.Append(line[i++]);
                    if (i < line.Length) i++;
                    while (i < line.Length && line[i] != ',') i++;
                    list.Add(sb.ToString());
                }
                else
                {
                    while (i < line.Length && line[i] != ',') sb.Append(line[i++]);
                    list.Add(sb.ToString().TrimEnd(' '));
                }
                if (i >= line.Length) break;
                i++; // comma
            }
            return list;
        }

        static bool LooksNumeric(string s)
        {
            s = s.Trim();
            if (s.Length == 0) return true;
            if (s.StartsWith("&")) return true;
            return double.TryParse(s.Replace('d', 'e').Replace('D', 'E'), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out _);
        }

        static long inkeyPolls;

        public static string Inkey()
        {
            if (Host != null)
            {
                // games poll INKEY$ in their main loop: show the latest frame, give the CPU a breath
                PresentIfDirty();
                if (Keys.TryTake(out var key)) return key;
                inkeyPolls++;
                if ((inkeyPolls & 63) == 0) Thread.Sleep(1);
                return "";
            }
            if (Console.IsInputRedirected) return "";
            if (!Console.KeyAvailable) return "";
            var k = Console.ReadKey(true);
            if (k.KeyChar != '\0') return k.KeyChar.ToString();
            return "\0" + (char)ExtendedCode(k.Key);
        }

        static int ExtendedCode(ConsoleKey key)
        {
            switch (key)
            {
                case ConsoleKey.UpArrow: return 72;
                case ConsoleKey.DownArrow: return 80;
                case ConsoleKey.LeftArrow: return 75;
                case ConsoleKey.RightArrow: return 77;
                case ConsoleKey.Home: return 71;
                case ConsoleKey.End: return 79;
                case ConsoleKey.PageUp: return 73;
                case ConsoleKey.PageDown: return 81;
                case ConsoleKey.Insert: return 82;
                case ConsoleKey.Delete: return 83;
                default:
                    if (key >= ConsoleKey.F1 && key <= ConsoleKey.F10) return 59 + (key - ConsoleKey.F1);
                    return 0;
            }
        }
    }
}
