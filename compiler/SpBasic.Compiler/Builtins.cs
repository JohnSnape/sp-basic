using System;
using System.Collections.Generic;
using System.Linq;

namespace SpBasic.Compiler
{
    /// <summary>QBasic's built-in functions: name, argument checking and the C# they become.</summary>
    static class Builtins
    {
        static readonly HashSet<string> Names = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "LEN","LEFT$","RIGHT$","MID$","RTRIM$","LTRIM$","UCASE$","LCASE$","SPACE$","STRING$","CHR$","ASC","INSTR",
            "STR$","VAL","HEX$","OCT$","INT","FIX","ABS","SGN","SQR","SIN","COS","TAN","ATN","LOG","EXP","CINT","CLNG",
            "CSNG","CDBL","EOF","LOF","FREEFILE","ERR","ERL","TIMER","RND","INKEY$","DATE$","TIME$","CSRLIN","POS",
            "LBOUND","UBOUND","COMMAND$","ENVIRON$","MKI$","MKL$","MKS$","MKD$","CVI","CVL","CVS","CVD","INPUT$",
            "LOC","SEEK","PEEK","FRE","POINT","PMAP","INP","STICK","STRIG","PEN","PLAY","VARPTR","VARSEG","SADD",
            "SCREEN","FILEATTR","IOCTL$","ERDEV","ERDEV$","LPOS","SETMEM"
        };

        public static bool IsBuiltin(string name) => Names.Contains(name);

        public static (string Code, VType Type) Emit(Emitter e, NameRef r)
        {
            string name = r.Name.ToUpperInvariant();
            var a = r.Args ?? new List<Expr>();
            void Count(int min, int max)
            {
                if (a.Count < min || a.Count > max)
                    throw e.Error(r, "Argument-count mismatch: " + name + " takes " + (min == max ? min.ToString() : min + " to " + max) + " argument" + (max == 1 ? "" : "s"));
            }
            // numeric argument keeping its own type (INT, ABS, SIN ...)
            (string Code, VType Type) Num(int i)
            {
                var x = e.Expr(a[i]);
                if (!x.Type.IsNumeric) throw e.Error(a[i], "Type mismatch: " + name + " needs a number");
                return x;
            }
            // functions returning SINGLE unless given a DOUBLE
            (string, VType) Math1(string fn)
            {
                Count(1, 1);
                var x = Num(0);
                if (x.Type.Kind == QbType.Double) return ("System.Math." + fn + "(" + x.Code + ")", VType.Dbl);
                return ("(float)System.Math." + fn + "(" + e.ConvTo(a[0], VType.Sng) + ")", VType.Sng);
            }

            switch (name)
            {
                case "LEN":
                    {
                        Count(1, 1);
                        var x = e.Expr(a[0]);
                        if (x.Type.Kind == QbType.String) return ("Qb.Len(" + x.Code + ")", VType.Lng);
                        return (Emitter.SizeOf(x.Type).ToString(), VType.Lng); // bytes, as in QB
                    }
                case "LEFT$": Count(2, 2); return ("Qb.Left(" + e.Str(a[0]) + ", " + e.Dbl(a[1]) + ")", VType.Str);
                case "RIGHT$": Count(2, 2); return ("Qb.Right(" + e.Str(a[0]) + ", " + e.Dbl(a[1]) + ")", VType.Str);
                case "MID$":
                    Count(2, 3);
                    return ("Qb.Mid(" + e.Str(a[0]) + ", " + e.Dbl(a[1]) + (a.Count == 3 ? ", " + e.Dbl(a[2]) : "") + ")", VType.Str);
                case "RTRIM$": Count(1, 1); return ("Qb.RTrim(" + e.Str(a[0]) + ")", VType.Str);
                case "LTRIM$": Count(1, 1); return ("Qb.LTrim(" + e.Str(a[0]) + ")", VType.Str);
                case "UCASE$": Count(1, 1); return ("Qb.UCase(" + e.Str(a[0]) + ")", VType.Str);
                case "LCASE$": Count(1, 1); return ("Qb.LCase(" + e.Str(a[0]) + ")", VType.Str);
                case "SPACE$": Count(1, 1); return ("Qb.Space(" + e.Dbl(a[0]) + ")", VType.Str);
                case "STRING$":
                    {
                        Count(2, 2);
                        var second = e.Expr(a[1]);
                        return ("Qb.StringOf(" + e.Dbl(a[0]) + ", " + (second.Type.Kind == QbType.String ? second.Code : e.Dbl(a[1])) + ")", VType.Str);
                    }
                case "CHR$": Count(1, 1); return ("Qb.Chr(" + e.Dbl(a[0]) + ")", VType.Str);
                case "ASC": Count(1, 1); return ("Qb.Asc(" + e.Str(a[0]) + ")", VType.Int);
                case "INSTR":
                    Count(2, 3);
                    if (a.Count == 2) return ("Qb.InStr(" + e.Str(a[0]) + ", " + e.Str(a[1]) + ")", VType.Int);
                    return ("Qb.InStr(" + e.Dbl(a[0]) + ", " + e.Str(a[1]) + ", " + e.Str(a[2]) + ")", VType.Int);
                case "STR$": { Count(1, 1); var x = Num(0); return ("Qb.Str(" + x.Code + ")", VType.Str); }
                case "VAL": Count(1, 1); return ("Qb.Val(" + e.Str(a[0]) + ")", VType.Dbl);
                case "HEX$": Count(1, 1); return ("Qb.Hex(" + e.Dbl(a[0]) + ")", VType.Str);
                case "OCT$": Count(1, 1); return ("Qb.Oct(" + e.Dbl(a[0]) + ")", VType.Str);
                case "INT":
                case "FIX":
                    {
                        Count(1, 1);
                        var x = Num(0);
                        string fn = name == "INT" ? "Floor" : "Truncate";
                        if (x.Type.Kind == QbType.Integer || x.Type.Kind == QbType.Long) return (x.Code, x.Type);
                        if (x.Type.Kind == QbType.Single) return ("(float)System.Math." + fn + "(" + x.Code + ")", VType.Sng);
                        return ("System.Math." + fn + "(" + x.Code + ")", VType.Dbl);
                    }
                case "ABS":
                    {
                        Count(1, 1);
                        var x = Num(0);
                        if (x.Type.Kind == QbType.Integer) return (Emitter.Int16Op("System.Math.Abs((int)(" + x.Code + "))"), VType.Int);
                        if (x.Type.Kind == QbType.Long) return (Emitter.Int32Op("System.Math.Abs((long)(" + x.Code + "))"), VType.Lng);
                        return ("System.Math.Abs(" + x.Code + ")", x.Type);
                    }
                case "SGN": Count(1, 1); return ("Qb.Sgn(" + e.Dbl(a[0]) + ")", VType.Int);
                case "SQR":
                case "LOG":
                    {
                        Count(1, 1);
                        var x = Num(0);
                        string fn = name == "SQR" ? "Qb.Sqr" : "Qb.Log";
                        if (x.Type.Kind == QbType.Double) return (fn + "(" + x.Code + ")", VType.Dbl);
                        return (fn + "(" + e.ConvTo(a[0], VType.Sng) + ")", VType.Sng);
                    }
                case "SIN": return Math1("Sin");
                case "COS": return Math1("Cos");
                case "TAN": return Math1("Tan");
                case "ATN": return Math1("Atan");
                case "EXP": return Math1("Exp");
                case "CINT": Count(1, 1); return (e.ConvTo(a[0], VType.Int), VType.Int);
                case "CLNG": Count(1, 1); return (e.ConvTo(a[0], VType.Lng), VType.Lng);
                case "CSNG": Count(1, 1); return (e.ConvTo(a[0], VType.Sng), VType.Sng);
                case "CDBL": Count(1, 1); return (e.ConvTo(a[0], VType.Dbl), VType.Dbl);
                case "EOF": Count(1, 1); return ("Qb.Eof(" + e.Dbl(a[0]) + ")", VType.Int);
                case "LOF": Count(1, 1); return ("Qb.Lof(" + e.Dbl(a[0]) + ")", VType.Lng);
                case "FREEFILE": Count(0, 0); return ("Qb.FreeFile()", VType.Int);
                case "ERR": Count(0, 0); return ("Qb.Err", VType.Int);
                case "ERL": Count(0, 0); return ("Qb.Erl", VType.Lng);
                case "TIMER": Count(0, 0); return ("Qb.Timer()", VType.Sng);
                case "RND":
                    Count(0, 1);
                    return (a.Count == 0 ? "Qb.Rnd()" : "Qb.Rnd(" + e.ConvTo(a[0], VType.Sng) + ")", VType.Sng);
                case "INKEY$": Count(0, 0); return ("Qb.Inkey()", VType.Str);
                case "DATE$": Count(0, 0); return ("Qb.Date()", VType.Str);
                case "TIME$": Count(0, 0); return ("Qb.Time()", VType.Str);
                case "CSRLIN": Count(0, 0); return ("Qb.CsrLin()", VType.Int);
                case "POS": Count(1, 1); return ("Qb.Pos(" + e.Dbl(a[0]) + ")", VType.Int);
                case "COMMAND$": Count(0, 0); return ("Qb.CommandLine", VType.Str);
                case "ENVIRON$": Count(1, 1); return ("(System.Environment.GetEnvironmentVariable(" + e.Str(a[0]) + ") ?? \"\")", VType.Str);
                case "LBOUND":
                case "UBOUND":
                    {
                        Count(1, 2);
                        var arr = e.ArrayArg(a[0]);
                        string dim = a.Count == 2 ? e.ConvTo(a[1], VType.Lng) : "1";
                        return (arr.CsName + "." + (name == "LBOUND" ? "LBound" : "UBound") + "(" + dim + ")", VType.Lng);
                    }
                case "MKI$": Count(1, 1); return ("Qb.Mki(" + e.ConvTo(a[0], VType.Int) + ")", VType.Str);
                case "MKL$": Count(1, 1); return ("Qb.Mkl(" + e.ConvTo(a[0], VType.Lng) + ")", VType.Str);
                case "MKS$": Count(1, 1); return ("Qb.Mks(" + e.ConvTo(a[0], VType.Sng) + ")", VType.Str);
                case "MKD$": Count(1, 1); return ("Qb.Mkd(" + e.ConvTo(a[0], VType.Dbl) + ")", VType.Str);
                case "CVI": Count(1, 1); return ("Qb.Cvi(" + e.Str(a[0]) + ")", VType.Int);
                case "CVL": Count(1, 1); return ("Qb.Cvl(" + e.Str(a[0]) + ")", VType.Lng);
                case "CVS": Count(1, 1); return ("Qb.Cvs(" + e.Str(a[0]) + ")", VType.Sng);
                case "CVD": Count(1, 1); return ("Qb.Cvd(" + e.Str(a[0]) + ")", VType.Dbl);
                case "INPUT$":
                    Count(1, 2);
                    return (a.Count == 1 ? "Qb.InputChars(" + e.Dbl(a[0]) + ")" : "Qb.InputChars(" + e.Dbl(a[0]) + ", " + e.Dbl(a[1]) + ")", VType.Str);
                case "LOC": Count(1, 1); return ("Qb.Loc(" + e.Dbl(a[0]) + ")", VType.Lng);
                case "SEEK": Count(1, 1); return ("Qb.Seek(" + e.Dbl(a[0]) + ")", VType.Lng);
                case "PEEK": Count(1, 1); return ("Qb.Peek(" + e.Dbl(a[0]) + ")", VType.Int);
                case "FRE": Count(1, 1); e.Expr(a[0]); return ("60000", VType.Lng); // free memory: plenty
                case "LPOS": Count(1, 1); return ("(short)0", VType.Int);
                case "SETMEM": Count(1, 1); return ("655360", VType.Lng);
                case "POINT":
                    Count(1, 2);
                    if (a.Count == 2) return ("Qb.Point(" + e.Dbl(a[0]) + ", " + e.Dbl(a[1]) + ")", VType.Int);
                    return ("Qb.PointFn(" + e.Dbl(a[0]) + ")", VType.Sng);
                case "PMAP": Count(2, 2); return ("Qb.PMap(" + e.Dbl(a[0]) + ", " + e.Dbl(a[1]) + ")", VType.Sng);
                case "SCREEN":
                    Count(2, 3);
                    return ("Qb.ScreenChar(" + e.Dbl(a[0]) + ", " + e.Dbl(a[1]) + ", " + (a.Count == 3 ? e.Dbl(a[2]) : "double.NaN") + ")", VType.Int);
                case "INP": Count(1, 1); return ("Qb.Inp(" + e.Dbl(a[0]) + ")", VType.Int);
                case "VARSEG":
                case "VARPTR":
                    {
                        // an array element: a made-up segment/offset that PEEK, POKE and BLOAD understand
                        Count(1, 1);
                        if (a[0] is NameRef nr && nr.Args != null && !nr.EmptyParens && nr.Members.Count == 0)
                        {
                            var (arrCode, idx, t) = e.ArrayElement(nr);
                            if (t != null)
                                return ("Qb." + (name == "VARSEG" ? "VarSeg" : "VarPtr") + "<" + t + ">(" + arrCode + ", " + idx + ")", VType.Lng);
                        }
                        break;   // variables and strings: below
                    }
                case "PLAY": Count(1, 1); return ("Qb.PlayCount(" + e.Dbl(a[0]) + ")", VType.Int);
            }
            // functions that need graphics, hardware or real-mode memory: spike 3 or later
            string why = name == "POINT" || name == "PMAP" || name == "SCREEN" ? "graphics come in spike 3"
                : name == "PLAY" ? "sound comes in spike 3"
                : name == "INP" || name == "STICK" || name == "STRIG" || name == "PEN" ? "hardware input comes in spike 3"
                : "is not supported";
            if (!Driver.Stubs) throw e.Error(r, name + " " + why);
            foreach (var x in a) e.Expr(x);
            bool str = name.EndsWith("$");
            return ((str ? "Qb.UnsupportedStr(" : "Qb.UnsupportedNum(") + Emitter.CsString(name) + ", " + Emitter.CsString(why) + ")", str ? VType.Str : VType.Sng);
        }

    }
}
