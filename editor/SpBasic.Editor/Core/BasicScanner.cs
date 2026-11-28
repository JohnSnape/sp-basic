// Splits one line of QuickBASIC 4.5 / QBasic source into colored tokens. No Visual Studio types
// here, so the tests can run it without Visual Studio (editor\SpBasic.Editor.Tests).
//
//   10 PRINT "HI": GOTO 10          line number, keyword, string, operator, keyword, number
//   Start: x% = LEN(a$) ' count     label, identifier, built-in function, comment
//   '$INCLUDE: 'QB.BI'              metacommand (a comment the compiler reads)
//
// Each line is scanned on its own: BASIC has no statements or comments that span lines.
using System;
using System.Collections.Generic;

namespace SpBasic.Editor.Core
{
    public enum TokenKind { Comment, Metacommand, Keyword, Function, String, Number, Label, Operator, Identifier }

    public struct Token
    {
        public int Start, Length;
        public TokenKind Kind;
        public Token(int start, int length, TokenKind kind) { Start = start; Length = length; Kind = kind; }
        public override string ToString() => Kind + "@" + Start + "+" + Length;
    }

    public static class BasicScanner
    {
        /// <summary>Statement and other reserved words (the operator words AND, MOD ... too).</summary>
        public static readonly HashSet<string> Keywords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "ACCESS","ALIAS","AND","ANY","APPEND","AS","BASE","BEEP","BINARY","BLOAD","BSAVE","BYVAL","CALL","CALLS",
            "CASE","CDECL","CHAIN","CHDIR","CIRCLE","CLEAR","CLOSE","CLS","COLOR","COM","COMMON","CONST","DATA",
            "DECLARE","DEF","DEFDBL","DEFINT","DEFLNG","DEFSNG","DEFSTR","DIM","DO","DOUBLE","DRAW","ELSE","ELSEIF",
            "END","ENVIRON","EQV","ERASE","ERROR","EXIT","FIELD","FILES","FOR","FUNCTION","GET","GOSUB","GOTO","IF",
            "IMP","INPUT","INTEGER","IOCTL","IS","KEY","KILL","LET","LINE","LIST","LOCATE","LOCK","LONG","LOOP",
            "LPRINT","LSET","MKDIR","MOD","NAME","NEXT","NOT","OFF","ON","OPEN","OPTION","OR","OUT","OUTPUT","PAINT",
            "PALETTE","PCOPY","POKE","PRESET","PRINT","PSET","PUT","RANDOM","RANDOMIZE","READ","REDIM","REM","RESET",
            "RESTORE","RESUME","RETURN","RMDIR","RSET","RUN","SEG","SELECT","SHARED","SHELL","SINGLE","SLEEP","SOUND",
            "STATIC","STEP","STOP","STRING","SUB","SWAP","SYSTEM","THEN","TO","TROFF","TRON","TYPE","UEVENT","UNLOCK",
            "UNTIL","USING","VIEW","WAIT","WEND","WHILE","WIDTH","WINDOW","WRITE","XOR",
        };

        /// <summary>Built-in functions (some are statements too: MID$, SCREEN, PLAY, TIMER ...).</summary>
        public static readonly HashSet<string> Functions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "ABS","ASC","ATN","CDBL","CHR$","CINT","CLNG","COMMAND$","COS","CSNG","CSRLIN","CVD","CVDMBF","CVI","CVL",
            "CVS","CVSMBF","DATE$","ENVIRON$","EOF","ERDEV","ERDEV$","ERL","ERR","EXP","FILEATTR","FIX","FRE",
            "FREEFILE","HEX$","INKEY$","INP","INPUT$","INSTR","INT","IOCTL$","LBOUND","LCASE$","LEFT$","LEN","LOC",
            "LOF","LOG","LPOS","LTRIM$","MID$","MKD$","MKDMBF$","MKI$","MKL$","MKS$","MKSMBF$","OCT$","PEEK","PEN",
            "PLAY","PMAP","POINT","POS","RIGHT$","RND","RTRIM$","SADD","SCREEN","SEEK","SETMEM","SGN","SIN","SPACE$",
            "SPC","SQR","STICK","STR$","STRIG","STRING$","TAB","TAN","TIME$","TIMER","UBOUND","UCASE$","VAL",
            "VARPTR","VARPTR$","VARSEG",
        };

        public static List<Token> ScanLine(string text)
        {
            var tokens = new List<Token>();
            int n = text.Length, i = 0;
            bool statementStart = true, lineStart = true;
            while (i < n)
            {
                char c = text[i];
                if (c == ' ' || c == '\t') { i++; continue; }

                // a line number (only first on the line)
                if (lineStart && char.IsDigit(c))
                {
                    int s = i;
                    while (i < n && char.IsDigit(text[i])) i++;
                    tokens.Add(new Token(s, i - s, TokenKind.Label));
                    lineStart = false; statementStart = true;
                    continue;
                }

                // comments: ' and REM; '$ / REM $ are metacommands
                if (c == '\'')
                {
                    tokens.Add(new Token(i, n - i, IsMeta(text, i + 1) ? TokenKind.Metacommand : TokenKind.Comment));
                    break;
                }

                if (c == '"')
                {
                    int s = i++;
                    while (i < n && text[i] != '"') i++;
                    if (i < n) i++;                       // the closing quote (a string may run to the end of the line)
                    tokens.Add(new Token(s, i - s, TokenKind.String));
                    lineStart = statementStart = false;
                    continue;
                }

                if (char.IsDigit(c) || (c == '.' && i + 1 < n && char.IsDigit(text[i + 1])) || (c == '&' && i + 1 < n && "HhOo".IndexOf(text[i + 1]) >= 0))
                {
                    int s = i;
                    i = ScanNumber(text, i);
                    tokens.Add(new Token(s, i - s, TokenKind.Number));
                    lineStart = statementStart = false;
                    continue;
                }

                if (char.IsLetter(c))
                {
                    int s = i;
                    while (i < n && (char.IsLetterOrDigit(text[i]) || text[i] == '.')) i++;
                    if (i < n && "$%&!#".IndexOf(text[i]) >= 0) i++;
                    string word = text.Substring(s, i - s);

                    if (word.Equals("REM", StringComparison.OrdinalIgnoreCase) && statementStart)
                    {
                        tokens.Add(new Token(s, 3, TokenKind.Keyword));
                        if (i < n) tokens.Add(new Token(i, n - i, IsMeta(text, i) ? TokenKind.Metacommand : TokenKind.Comment));
                        break;
                    }
                    // a label: a name followed by a colon, first on the line
                    if (lineStart && i < n && text[i] == ':' && !Keywords.Contains(word) && !Functions.Contains(word))
                    {
                        tokens.Add(new Token(s, i - s + 1, TokenKind.Label));
                        i++;
                        lineStart = false; statementStart = true;
                        continue;
                    }
                    TokenKind kind = Keywords.Contains(word) ? TokenKind.Keyword
                                   : Functions.Contains(word) ? TokenKind.Function
                                   : TokenKind.Identifier;
                    tokens.Add(new Token(s, i - s, kind));
                    lineStart = false;
                    // after THEN / ELSE a new statement starts (IF X THEN REM ...)
                    statementStart = kind == TokenKind.Keyword && (word.Equals("THEN", StringComparison.OrdinalIgnoreCase) || word.Equals("ELSE", StringComparison.OrdinalIgnoreCase));
                    // DATA: the rest of the statement is data, not code
                    if (kind == TokenKind.Keyword && word.Equals("DATA", StringComparison.OrdinalIgnoreCase)) i = ScanData(text, i, tokens);
                    continue;
                }

                // operators and punctuation
                if ("+-*/\\^=<>(),;:.#".IndexOf(c) >= 0)
                {
                    int s = i++;
                    if ((c == '<' || c == '>') && i < n && (text[i] == '=' || (c == '<' && text[i] == '>'))) i++;
                    tokens.Add(new Token(s, i - s, TokenKind.Operator));
                    lineStart = false;
                    statementStart = c == ':';
                    continue;
                }
                i++;                                      // anything else is left uncolored
                lineStart = statementStart = false;
            }
            return tokens;
        }

        /// <summary>A comment that holds a metacommand: optional blanks, then $NAME.</summary>
        static bool IsMeta(string text, int i)
        {
            while (i < text.Length && (text[i] == ' ' || text[i] == '\t')) i++;
            return i + 1 < text.Length && text[i] == '$' && char.IsLetter(text[i + 1]);
        }

        static int ScanNumber(string text, int i)
        {
            int n = text.Length;
            if (text[i] == '&')
            {
                bool hex = text[i + 1] == 'H' || text[i + 1] == 'h';
                i += 2;
                while (i < n && (hex ? Uri.IsHexDigit(text[i]) : text[i] >= '0' && text[i] <= '7')) i++;
                if (i < n && (text[i] == '&' || text[i] == '%')) i++;
                return i;
            }
            while (i < n && char.IsDigit(text[i])) i++;
            if (i < n && text[i] == '.') { i++; while (i < n && char.IsDigit(text[i])) i++; }
            if (i < n && "EeDd".IndexOf(text[i]) >= 0)
            {
                int j = i + 1;
                if (j < n && (text[j] == '+' || text[j] == '-')) j++;
                if (j < n && char.IsDigit(text[j])) { i = j; while (i < n && char.IsDigit(text[i])) i++; }
            }
            if (i < n && "!#%&".IndexOf(text[i]) >= 0) i++;
            return i;
        }

        /// <summary>DATA items: quoted strings are strings, numbers are numbers, unquoted text is a
        /// string too. Stops at a colon outside quotes (the next statement).</summary>
        static int ScanData(string text, int i, List<Token> tokens)
        {
            int n = text.Length;
            while (i < n)
            {
                while (i < n && (text[i] == ' ' || text[i] == '\t')) i++;
                if (i >= n) break;
                if (text[i] == ':') return i;
                if (text[i] == ',') { tokens.Add(new Token(i, 1, TokenKind.Operator)); i++; continue; }
                int s = i;
                if (text[i] == '"')
                {
                    i++;
                    while (i < n && text[i] != '"') i++;
                    if (i < n) i++;
                    tokens.Add(new Token(s, i - s, TokenKind.String));
                    continue;
                }
                while (i < n && text[i] != ',' && text[i] != ':') i++;
                int e = i;
                while (e > s && (text[e - 1] == ' ' || text[e - 1] == '\t')) e--;
                string item = text.Substring(s, e - s);
                bool number = item.Length > 0 && ScanNumberAt(item);
                tokens.Add(new Token(s, e - s, number ? TokenKind.Number : TokenKind.String));
            }
            return i;
        }

        static bool ScanNumberAt(string item)
        {
            int k = 0;
            if (item[0] == '-' || item[0] == '+') k = 1;
            if (k >= item.Length) return false;
            if (!(char.IsDigit(item[k]) || item[k] == '.' || item[k] == '&')) return false;
            if (item[k] == '&' && (k + 1 >= item.Length || "HhOo".IndexOf(item[k + 1]) < 0)) return false;
            return ScanNumber(item, k) == item.Length;
        }
    }
}
