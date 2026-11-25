using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace SpBasic.Compiler
{
    public enum Tk { Ident, Number, String, Op, EOL, EOF }

    public sealed class Token
    {
        public Tk Kind;
        public string Text;      // identifier as written (with suffix), operator, string contents
        public int Line;         // 1-based source line
        public int Col;          // 0-based column in that line
        public int EndCol;       // column just after the token
        public bool LineStart;   // first token on its source line
        public double Value;     // numbers
        public QbType NumType;   // numbers: INTEGER/LONG/SINGLE/DOUBLE

        public string Upper => Text.ToUpperInvariant();
        public bool Is(string op) => (Kind == Tk.Op || Kind == Tk.Ident) && string.Equals(Text, op, StringComparison.OrdinalIgnoreCase);
        public override string ToString() => Kind == Tk.EOL ? "end of line" : Kind == Tk.EOF ? "end of file" : Kind == Tk.String ? "\"" + Text + "\"" : Text;
    }

    public sealed class CompileError : Exception
    {
        public readonly int Line, Col;
        public CompileError(int line, int col, string msg) : base(msg) { Line = line; Col = col; }
    }

    /// <summary>Turns QBasic source into tokens. Comments (' and REM) are dropped here; DATA keeps
    /// its raw text, which the parser reads back from the source line.</summary>
    public sealed class Lexer
    {
        /// <summary>All source lines after $INCLUDE expansion and _ continuation; token line
        /// numbers index this (1-based). Origins says which file and line each came from.</summary>
        public readonly string[] Lines;
        public readonly List<(string Path, int Line)> Origins = new List<(string, int)>();

        public Lexer(string path)
        {
            var lines = new List<string>();
            Load(System.IO.Path.GetFullPath(path), lines, 0);
            Lines = lines.ToArray();
        }

        public string Where(int line) => line >= 1 && line <= Origins.Count ? Origins[line - 1].Path + "(" + Origins[line - 1].Line + ")" : "";

        void Load(string path, List<string> lines, int depth)
        {
            if (depth > 16) throw new CompileError(lines.Count, 0, "$INCLUDE files nested too deeply (is a file including itself?)");
            string text;
            try { text = System.IO.File.ReadAllText(path, Encoding.Latin1); }
            catch (System.IO.IOException) { throw new CompileError(lines.Count, 0, "$INCLUDE file not found: " + path); }
            var raw = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            for (int i = 0; i < raw.Length; i++)
            {
                string s = raw[i];
                int origin = i + 1;
                // QB64-style continuation: a line ending in " _" joins the next one
                while (EndsWithContinuation(s) && i + 1 < raw.Length)
                {
                    s = s.TrimEnd(' ', '\t');
                    s = s.Substring(0, s.Length - 1) + " " + raw[++i].TrimStart(' ', '\t');
                }
                string inc = IncludeName(s);
                if (inc != null)
                {
                    string dir = System.IO.Path.GetDirectoryName(path);
                    string full = System.IO.Path.IsPathRooted(inc) ? inc : System.IO.Path.Combine(dir, inc);
                    if (!System.IO.File.Exists(full)) full = System.IO.Path.GetFullPath(inc);
                    if (!System.IO.File.Exists(full))
                    {
                        lines.Add(s); Origins.Add((path, origin));
                        throw new CompileError(lines.Count, 0, "$INCLUDE file not found: " + inc);
                    }
                    Load(full, lines, depth + 1);
                    continue;
                }
                lines.Add(s);
                Origins.Add((path, origin));
            }
        }

        static bool EndsWithContinuation(string s)
        {
            string t = s.TrimEnd(' ', '\t');
            if (!t.EndsWith("_")) return false;
            if (t.Length >= 2 && !(t[t.Length - 2] == ' ' || t[t.Length - 2] == '\t')) return false;
            // not inside a comment or string
            bool inStr = false;
            for (int k = 0; k < t.Length - 1; k++)
            {
                if (t[k] == '"') inStr = !inStr;
                else if (!inStr && t[k] == '\'') return false;
            }
            return !inStr;
        }

        /// <summary>'$INCLUDE: 'file'  or  REM $INCLUDE: 'file' (the whole line).</summary>
        static string IncludeName(string s)
        {
            string t = s.Trim();
            int k = t.IndexOf("$INCLUDE", StringComparison.OrdinalIgnoreCase);
            if (k < 0) return null;
            string before = t.Substring(0, k).Trim();
            if (!(before == "'" || before.Equals("REM", StringComparison.OrdinalIgnoreCase))) return null;
            int q1 = t.IndexOf('\'', k);
            int q2 = q1 >= 0 ? t.IndexOf('\'', q1 + 1) : -1;
            if (q1 < 0 || q2 < 0) return null;
            return t.Substring(q1 + 1, q2 - q1 - 1).Trim();
        }

        /// <summary>A $DYNAMIC / $STATIC metacommand in a comment, if any.</summary>
        static string Meta(string comment)
        {
            string c = comment.TrimStart();
            if (c.StartsWith("$DYNAMIC", StringComparison.OrdinalIgnoreCase)) return "$DYNAMIC";
            if (c.StartsWith("$STATIC", StringComparison.OrdinalIgnoreCase)) return "$STATIC";
            return null;
        }

        public List<Token> Tokenize()
        {
            var list = new List<Token>();
            for (int ln = 0; ln < Lines.Length; ln++)
            {
                string s = Lines[ln];
                int i = 0;
                bool first = true;
                while (true)
                {
                    // blanks, and control characters outside strings (old editors left them; Ctrl-Z ends the file)
                    while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || (s[i] < 32 && s[i] != '\x1A'))) i++;
                    if (i < s.Length && s[i] == '\x1A') { ln = Lines.Length - 1; break; }
                    if (i >= s.Length) break;
                    char c = s[i];
                    int start = i;
                    var t = new Token { Line = ln + 1, Col = i, LineStart = first };
                    if (c == '\'') { AddMeta(list, s.Substring(i + 1), ln, i, ref first); break; } // comment to end of line
                    if (char.IsLetter(c) || (c == '_' && i + 1 < s.Length && char.IsLetter(s[i + 1])))
                    {
                        if (c == '_') i++;
                        // letters, digits and dots (QB); underscores too, as in QB64 sources
                        while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] == '.' || (s[i] == '_' && i + 1 < s.Length && char.IsLetterOrDigit(s[i + 1])))) i++;
                        if (i < s.Length && "$%&!#".IndexOf(s[i]) >= 0)
                        {
                            // && suffix is _INTEGER64 in QB64; QB only has the single-char ones
                            i++;
                        }
                        t.Kind = Tk.Ident;
                        t.Text = s.Substring(start, i - start);
                        // a trailing dot belongs to the name in QB (rare); keep it
                        string up = t.Text.ToUpperInvariant();
                        if (up == "REM") { AddMeta(list, s.Substring(i), ln, start, ref first); break; }
                        t.EndCol = i;
                        list.Add(t);
                        first = false;
                        if (up == "DATA")
                        {
                            // DATA takes the rest of the line raw
                            i = s.Length;
                        }
                        continue;
                    }
                    if (char.IsDigit(c) || (c == '.' && i + 1 < s.Length && char.IsDigit(s[i + 1])))
                    {
                        LexNumber(s, ref i, t);
                    }
                    else if (c == '&' && i + 1 < s.Length && "HhOo".IndexOf(s[i + 1]) >= 0)
                    {
                        LexRadix(s, ref i, t);
                    }
                    else if (c == '"')
                    {
                        i++;
                        int q = s.IndexOf('"', i);
                        if (q < 0) q = s.Length; // QB closes an unterminated string at end of line
                        t.Kind = Tk.String;
                        t.Text = s.Substring(i, q - i);
                        i = Math.Min(q + 1, s.Length);
                    }
                    else
                    {
                        t.Kind = Tk.Op;
                        string two = i + 1 < s.Length ? s.Substring(i, 2) : "";
                        if (two == "<=" || two == ">=" || two == "<>" || two == "=<" || two == "=>" || two == "><")
                        {
                            t.Text = two == "=<" ? "<=" : two == "=>" ? ">=" : two == "><" ? "<>" : two;
                            i += 2;
                        }
                        else if ("+-*/\\^=<>(),;:#.".IndexOf(c) >= 0)
                        {
                            t.Text = c.ToString();
                            i++;
                        }
                        else if (c == '?')
                        {
                            t.Kind = Tk.Ident; t.Text = "PRINT"; i++;
                        }
                        else
                        {
                            throw new CompileError(ln + 1, i, "Syntax error: unexpected character '" + c + "'");
                        }
                    }
                    t.EndCol = i;
                    list.Add(t);
                    first = false;
                }
                list.Add(new Token { Kind = Tk.EOL, Line = ln + 1, Col = s.Length, EndCol = s.Length, Text = "" });
            }
            list.Add(new Token { Kind = Tk.EOF, Line = Lines.Length, Text = "" });
            return list;
        }

        /// <summary>A comment holding $DYNAMIC / $STATIC becomes its own statement.</summary>
        static void AddMeta(List<Token> list, string comment, int ln, int col, ref bool first)
        {
            string meta = Meta(comment);
            if (meta == null) return;
            if (!first) list.Add(new Token { Kind = Tk.Op, Text = ":", Line = ln + 1, Col = col, EndCol = col });
            list.Add(new Token { Kind = Tk.Ident, Text = meta, Line = ln + 1, Col = col, EndCol = col, LineStart = first });
            first = false;
        }

        static void LexNumber(string s, ref int i, Token t)
        {
            int start = i;
            bool dot = false, exp = false, dExp = false;
            while (i < s.Length && char.IsDigit(s[i])) i++;
            if (i < s.Length && s[i] == '.') { dot = true; i++; while (i < s.Length && char.IsDigit(s[i])) i++; }
            if (i < s.Length && "EeDd".IndexOf(s[i]) >= 0)
            {
                int j = i + 1;
                if (j < s.Length && (s[j] == '+' || s[j] == '-')) j++;
                if (j < s.Length && char.IsDigit(s[j]))
                {
                    exp = true;
                    dExp = s[i] == 'D' || s[i] == 'd';
                    i = j;
                    while (i < s.Length && char.IsDigit(s[i])) i++;
                }
            }
            string text = s.Substring(start, i - start);
            t.Kind = Tk.Number;
            t.Value = double.Parse(text.Replace('d', 'e').Replace('D', 'E'), NumberStyles.Float, CultureInfo.InvariantCulture);
            char suffix = i < s.Length ? s[i] : '\0';
            if ("%&!#".IndexOf(suffix) >= 0 && suffix != '\0')
            {
                i++;
                t.NumType = suffix == '%' ? QbType.Integer : suffix == '&' ? QbType.Long : suffix == '!' ? QbType.Single : QbType.Double;
            }
            else if (dExp) t.NumType = QbType.Double;
            else if (!dot && !exp)
            {
                t.NumType = t.Value <= 32767 ? QbType.Integer : t.Value <= 2147483647 ? QbType.Long : SingleOrDouble(text);
            }
            else t.NumType = SingleOrDouble(text);
            t.Text = s.Substring(start, i - start);
        }

        // QB keeps a constant SINGLE when it has 7 significant digits or fewer
        static QbType SingleOrDouble(string text)
        {
            string mant = text;
            int e = mant.IndexOfAny(new[] { 'E', 'e', 'D', 'd' });
            if (e >= 0) mant = mant.Substring(0, e);
            mant = mant.Replace(".", "").TrimStart('0');
            return mant.Length > 7 ? QbType.Double : QbType.Single;
        }

        static void LexRadix(string s, ref int i, Token t)
        {
            int start = i;
            int radix = char.ToUpperInvariant(s[i + 1]) == 'H' ? 16 : 8;
            i += 2;
            long v = 0;
            while (i < s.Length && Uri.IsHexDigit(s[i]) && Convert.ToInt32(s[i].ToString(), 16) < radix)
            {
                v = v * radix + Convert.ToInt32(s[i].ToString(), 16);
                i++;
            }
            QbType type;
            if (i < s.Length && s[i] == '&') { i++; type = QbType.Long; if (v > 0x7FFFFFFF && v <= 0xFFFFFFFF) v -= 0x100000000; }
            else if (i < s.Length && s[i] == '%') { i++; type = QbType.Integer; if (v > 0x7FFF && v <= 0xFFFF) v -= 0x10000; }
            else if (v <= 0xFFFF) { type = QbType.Integer; if (v > 0x7FFF) v -= 0x10000; }
            else { type = QbType.Long; if (v > 0x7FFFFFFF && v <= 0xFFFFFFFF) v -= 0x100000000; }
            t.Kind = Tk.Number;
            t.Value = v;
            t.NumType = type;
            t.Text = s.Substring(start, i - start);
        }
    }
}
