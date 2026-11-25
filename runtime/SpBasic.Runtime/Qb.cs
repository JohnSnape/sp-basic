// SP Basic runtime: core helpers called by generated code.
// Numeric behaviour (STR$, RND, RANDOMIZE, PRINT USING) is ported from QB64-PE's libqb;
// see THIRD-PARTY-NOTICES.md for its MIT notice.
using System;
using System.Globalization;
using System.Text;

namespace SpBasic.Runtime
{
    /// <summary>A trappable QBasic run-time error (ERR = Code).</summary>
    public sealed class QbError : Exception
    {
        public readonly int Code;
        public QbError(int code) : base(Qb.ErrorText(code)) { Code = code; }
        public QbError(int code, string detail) : base(Qb.ErrorText(code) + ": " + detail) { Code = code; }
    }

    /// <summary>Thrown by END / SYSTEM / STOP to leave the program.</summary>
    public sealed class QbEnd : Exception { }

    public static partial class Qb
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>ERR and ERL as the program sees them.</summary>
        public static short Err;
        public static int Erl;

        /// <summary>ON ERROR GOTO: the active handler (0 = none) and whether it is running now.
        /// Global, as in QB 4.5: an error in any SUB goes to the handler set anywhere.</summary>
        public static int OnErr;
        public static bool InHandler;

        /// <summary>Entry point used by every generated Main.</summary>
        public static int Run(string[] args, Action module, string programName, Action clear = null)
        {
            CommandLine = string.Join(" ", args);
            if (ScreenChannel.ScreenshotFile != null && !Screen.UseModel) Screen.AttachModel();
            // Test safety net: SPBASIC_TIME_LIMIT (seconds) ends a program that runs too long by itself
            if (int.TryParse(Environment.GetEnvironmentVariable("SPBASIC_TIME_LIMIT"), out int limit) && limit > 0)
                new System.Threading.Thread(() =>
                {
                    System.Threading.Thread.Sleep(limit * 1000);
                    lock (Screen)
                    {
                        if (!Screen.UseModel) Screen.Str("\r\n[SP Basic: time limit reached]\r\n");
                        try { Screen.Finish(); } catch (Exception) { }   // saves the screenshot, if one was asked for
                    }
                    Environment.Exit(124);
                }) { IsBackground = true }.Start();
            int rc = 0;
            try
            {
                while (true)
                {
                    try { module(); break; }
                    catch (QbRestart)
                    {
                        // RUN: close files, reset every variable, start again
                        CloseAll();
                        clear?.Invoke();
                        Err = 0; Erl = 0; OnErr = 0; InHandler = false;
                    }
                }
            }
            catch (QbEnd) { }
            catch (QbError e)
            {
                Screen.FlushLine();
                string msg = e.Message + " (error " + e.Code + ")" + WhereInSource(e);
                Screen.Str(msg);
                Screen.NewLine();
                Screen.Echo(msg + "\r\n");
                rc = 1;
            }
            finally
            {
                CloseAll();
                Screen.Finish();
            }
            return rc;
        }

        public static string CommandLine = "";

        /// <summary>" in line N of PROG.BAS", read from the #line information in the debug symbols.</summary>
        static string WhereInSource(Exception e)
        {
            var st = new System.Diagnostics.StackTrace(e, true);
            foreach (var f in st.GetFrames())
            {
                string file = f.GetFileName();
                if (file != null && file.EndsWith(".BAS", StringComparison.OrdinalIgnoreCase) && f.GetFileLineNumber() > 0)
                    return " in line " + f.GetFileLineNumber() + " of " + System.IO.Path.GetFileName(file);
            }
            return "";
        }

        public static void End() => throw new QbEnd();

        public static void Error(int code) => throw new QbError(code);

        public static string ErrorText(int code)
        {
            switch (code)
            {
                case 2: return "Syntax error";
                case 3: return "RETURN without GOSUB";
                case 4: return "Out of DATA";
                case 5: return "Illegal function call";
                case 6: return "Overflow";
                case 7: return "Out of memory";
                case 9: return "Subscript out of range";
                case 10: return "Duplicate definition";
                case 11: return "Division by zero";
                case 13: return "Type mismatch";
                case 19: return "No RESUME";
                case 20: return "RESUME without error";
                case 50: return "FIELD overflow";
                case 58: return "File already exists";
                case 59: return "Bad record length";
                case 63: return "Bad record number";
                case 67: return "Too many files";
                case 73: return "Advanced feature unavailable";
                case 52: return "Bad file name or number";
                case 53: return "File not found";
                case 54: return "Bad file mode";
                case 55: return "File already open";
                case 61: return "Disk full";
                case 62: return "Input past end of file";
                case 64: return "Bad file name";
                case 70: return "Permission denied";
                case 75: return "Path/File access error";
                case 76: return "Path not found";
                default: return "Unprintable error";
            }
        }

        // ---------- conversions (QB rounds half to even, overflow is error 6) ----------

        public static short CInt(double d)
        {
            double r = Math.Round(d, MidpointRounding.ToEven);
            if (!(r >= -32768 && r <= 32767)) throw new QbError(6);
            return (short)r;
        }

        public static int CLng(double d)
        {
            double r = Math.Round(d, MidpointRounding.ToEven);
            if (!(r >= -2147483648.0 && r <= 2147483647.0)) throw new QbError(6);
            return (int)r;
        }

        public static float CSng(double d)
        {
            float f = (float)d;
            if (float.IsInfinity(f) && !double.IsInfinity(d)) throw new QbError(6);
            return f;
        }

        /// <summary>INTEGER arithmetic result (computed in int) back to INTEGER.</summary>
        public static short I16(int v)
        {
            if (v < -32768 || v > 32767) throw new QbError(6);
            return (short)v;
        }

        /// <summary>LONG arithmetic result (computed in long) back to LONG.</summary>
        public static int I32(long v)
        {
            if (v < int.MinValue || v > int.MaxValue) throw new QbError(6);
            return (int)v;
        }

        public static float F(float v)
        {
            if (float.IsInfinity(v)) throw new QbError(6);
            return v;
        }

        public static double D(double v)
        {
            if (double.IsInfinity(v)) throw new QbError(6);
            return v;
        }

        public static short B(bool b) => b ? (short)-1 : (short)0;

        // ---------- arithmetic needing checks ----------

        public static float DivF(float a, float b)
        {
            if (b == 0) throw new QbError(11);
            return F(a / b);
        }

        public static double DivD(double a, double b)
        {
            if (b == 0) throw new QbError(11);
            return D(a / b);
        }

        public static short IDiv(short a, short b)
        {
            if (b == 0) throw new QbError(11);
            return I16(a / b);
        }

        public static int IDiv(int a, int b)
        {
            if (b == 0) throw new QbError(11);
            return I32((long)a / b);
        }

        public static short Mod(short a, short b)
        {
            if (b == 0) throw new QbError(11);
            return (short)(a % b);
        }

        public static int Mod(int a, int b)
        {
            if (b == 0) throw new QbError(11);
            return (int)((long)a % b);
        }

        public static float PowF(float a, float b) => F((float)Math.Pow(a, b));
        public static double PowD(double a, double b) => D(Math.Pow(a, b));

        public static int Idx(double d) => CLng(d);

        // ---------- strings ----------

        public static int Cmp(string a, string b) => string.CompareOrdinal(a, b);

        /// <summary>Assign into a STRING * n: pad with spaces or cut.</summary>
        public static string Fix(string s, int n)
        {
            if (s.Length == n) return s;
            if (s.Length > n) return s.Substring(0, n);
            return s + new string(' ', n - s.Length);
        }

        /// <summary>Initial value of a STRING * n variable or TYPE element.</summary>
        public static string Blank(int n) => new string(BlankChar, n);

        /// <summary>What a fresh fixed-length string is filled with (checked against QB64-PE).</summary>
        public const char BlankChar = '\0';

        public static string Left(string s, double n)
        {
            int k = CLng(n);
            if (k < 0) throw new QbError(5);
            return k >= s.Length ? s : s.Substring(0, k);
        }

        public static string Right(string s, double n)
        {
            int k = CLng(n);
            if (k < 0) throw new QbError(5);
            return k >= s.Length ? s : s.Substring(s.Length - k);
        }

        public static string Mid(string s, double start) => Mid(s, start, int.MaxValue);

        public static string Mid(string s, double start, double len)
        {
            int st = CLng(start), n = len >= int.MaxValue ? int.MaxValue : CLng(len);
            if (st < 1 || n < 0) throw new QbError(5);
            if (st > s.Length) return "";
            int avail = s.Length - st + 1;
            return s.Substring(st - 1, Math.Min(avail, n));
        }

        /// <summary>MID$(v$, start[, len]) = r$ statement.</summary>
        public static string MidSet(string s, double start, double len, string r)
        {
            int st = CLng(start), n = CLng(len);
            if (st < 1 || st > s.Length || n < 0) throw new QbError(5);
            n = Math.Min(Math.Min(n, r.Length), s.Length - st + 1);
            return s.Substring(0, st - 1) + r.Substring(0, n) + s.Substring(st - 1 + n);
        }

        public static string LTrim(string s) => s.TrimStart(' ');
        public static string RTrim(string s) => s.TrimEnd(' ');
        public static string UCase(string s) => s.ToUpperInvariant();
        public static string LCase(string s) => s.ToLowerInvariant();

        public static string Space(double n)
        {
            int k = CLng(n);
            if (k < 0) throw new QbError(5);
            return new string(' ', k);
        }

        public static string StringOf(double n, double code)
        {
            int k = CLng(n), c = CLng(code);
            if (k < 0 || c < 0 || c > 255) throw new QbError(5);
            return new string((char)c, k);
        }

        public static string StringOf(double n, string s)
        {
            if (s.Length == 0) throw new QbError(5);
            return StringOf(n, s[0]);
        }

        public static string Chr(double code)
        {
            int c = CLng(code);
            if (c < 0 || c > 255) throw new QbError(5);
            return ((char)c).ToString();
        }

        public static short Asc(string s)
        {
            if (s.Length == 0) throw new QbError(5);
            return (short)(s[0] & 0xFF);
        }

        public static short InStr(string s, string find) => InStr(1, s, find);

        public static short InStr(double start, string s, string find)
        {
            int st = CLng(start);
            if (st < 1) throw new QbError(5);
            if (st > s.Length) return 0;
            if (find.Length == 0) return (short)st;
            int i = s.IndexOf(find, st - 1, StringComparison.Ordinal);
            return (short)(i + 1);
        }

        public static int Len(string s) => s.Length;

        public static string Hex(double v) => CLng(v).ToString("X");
        public static string Oct(double v) => Convert.ToString(CLng(v), 8);

        // ---------- STR$ and VAL ----------

        public static string Str(short v) => (v < 0 ? "" : " ") + v.ToString(Inv);
        public static string Str(int v) => (v < 0 ? "" : " ") + v.ToString(Inv);
        public static string Str(float v) => NumFormat.Single(v);
        public static string Str(double v) => NumFormat.Double(v);

        /// <summary>VAL: leading number of a string (spaces ignored, &amp;H/&amp;O, D or E exponent).</summary>
        public static double Val(string s)
        {
            var sb = new StringBuilder();
            int i = 0;
            // &H / &O
            string t = s.Replace(" ", "").Replace("\t", "");
            if (t.Length >= 2 && t[0] == '&')
            {
                char k = char.ToUpperInvariant(t[1]);
                int radix = k == 'H' ? 16 : k == 'O' ? 8 : 0;
                int j = 2;
                if (radix == 0 && char.IsDigit(t[1])) { radix = 8; j = 1; }
                if (radix == 0) return 0;
                long acc = 0;
                for (; j < t.Length; j++)
                {
                    int dv = Uri.IsHexDigit(t[j]) ? Convert.ToInt32(t[j].ToString(), 16) : 99;
                    if (dv >= radix) break;
                    acc = acc * radix + dv;
                }
                // 16-bit values are signed, like QB
                if (acc <= 0xFFFF && acc > 0x7FFF) acc -= 0x10000;
                return acc;
            }
            if (i < t.Length && (t[i] == '+' || t[i] == '-')) sb.Append(t[i++]);
            bool digits = false, dot = false;
            for (; i < t.Length; i++)
            {
                char c = t[i];
                if (char.IsDigit(c)) { sb.Append(c); digits = true; }
                else if (c == '.' && !dot) { sb.Append(c); dot = true; }
                else break;
            }
            if (digits && i < t.Length && "EeDd".IndexOf(t[i]) >= 0)
            {
                int save = sb.Length;
                var ex = new StringBuilder("E");
                int j = i + 1;
                if (j < t.Length && (t[j] == '+' || t[j] == '-')) ex.Append(t[j++]);
                bool expDigits = false;
                while (j < t.Length && char.IsDigit(t[j])) { ex.Append(t[j++]); expDigits = true; }
                if (expDigits) sb.Append(ex);
                else sb.Length = save;
            }
            if (!digits) return 0;
            return double.Parse(sb.ToString(), NumberStyles.Float, Inv);
        }

        // ---------- math ----------

        public static short Sgn(double v) => (short)(v > 0 ? 1 : v < 0 ? -1 : 0);
        public static float Sqr(float v) { if (v < 0) throw new QbError(5); return (float)Math.Sqrt(v); }
        public static double Sqr(double v) { if (v < 0) throw new QbError(5); return Math.Sqrt(v); }
        public static float Log(float v) { if (v <= 0) throw new QbError(5); return (float)Math.Log(v); }
        public static double Log(double v) { if (v <= 0) throw new QbError(5); return Math.Log(v); }

        // ---------- RND / RANDOMIZE (libqb's generator, same as QBasic's) ----------

        static uint rndSeed = 327680;

        public static float Rnd() => Rnd(1f);

        public static float Rnd(float n)
        {
            if (n != 0)
            {
                if (n < 0)
                {
                    uint m = BitConverter.SingleToUInt32Bits(n);
                    rndSeed = (m & 0xFFFFFF) + ((m & 0xFF000000) >> 24);
                }
                rndSeed = (rndSeed * 16598013 + 12820163) & 0xFFFFFF;
            }
            return (float)((double)rndSeed / 0x1000000);
        }

        public static void Randomize(double seed)
        {
            uint m = (uint)(BitConverter.DoubleToUInt64Bits(seed) >> 32);
            m ^= m >> 16;
            rndSeed = ((m & 0xffff) << 8) | (rndSeed & 0xff);
        }

        public static float Timer()
        {
            var now = DateTime.Now;
            return (float)(now - now.Date).TotalSeconds;
        }

        public static string Date() => DateTime.Now.ToString("MM-dd-yyyy", Inv);
        public static string Time() => DateTime.Now.ToString("HH:mm:ss", Inv);

        /// <summary>Pass a value to a BYREF parameter when the argument isn't a variable.</summary>
        public static ref T Tmp<T>(T value)
        {
            var box = new T[1];
            box[0] = value;
            return ref box[0];
        }

        public static void Swap<T>(ref T a, ref T b) { T t = a; a = b; b = t; }

        public static void Sleep(double seconds)
        {
            Screen.Flush();
            if (seconds > 0) System.Threading.Thread.Sleep((int)(seconds * 1000));
        }
    }
}
