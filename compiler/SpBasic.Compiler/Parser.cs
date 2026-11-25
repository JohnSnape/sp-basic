using System;
using System.Collections.Generic;
using System.Linq;

namespace SpBasic.Compiler
{
    /// <summary>Recursive-descent parser for QuickBASIC 4.5 / QBasic 1.1 (the SPIKE1 subset).</summary>
    public sealed class Parser
    {
        readonly List<Token> t;
        readonly Lexer lex;
        int p;
        readonly Program prog;
        readonly QbType[] defType = Enumerable.Repeat(QbType.Single, 26).ToArray();
        readonly HashSet<string> subNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool pendingNext;      // NEXT j, i: the ", i" closes the enclosing FOR
        bool dynamicArrays;    // $DYNAMIC in effect
        string lastLineNumber = "0"; // for ERL in procedures without line numbers
        Proc currentProc;

        static readonly HashSet<string> Keywords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "PRINT","LPRINT","CLS","COLOR","LOCATE","BEEP","INPUT","LINE","OPEN","CLOSE","WRITE","READ","DATA","RESTORE",
            "DIM","REDIM","CONST","TYPE","DEFINT","DEFLNG","DEFSNG","DEFDBL","DEFSTR","DECLARE","SUB","FUNCTION","DEF",
            "END","EXIT","IF","THEN","ELSE","ELSEIF","FOR","TO","STEP","NEXT","DO","LOOP","WHILE","WEND","UNTIL","SELECT",
            "CASE","GOTO","GOSUB","RETURN","ON","RESUME","CALL","LET","SHARED","STATIC","COMMON","RANDOMIZE","SWAP",
            "SLEEP","SYSTEM","STOP","KILL","ERROR","AND","OR","XOR","EQV","IMP","NOT","MOD","AS","USING","WIDTH","SCREEN",
            "MID$","REM","IS","OUTPUT","APPEND","OPTION","ERASE","CLEAR","CHDIR","MKDIR","RMDIR","NAME","SHELL",
            "POKE","FIELD","LSET","RSET","GET","PUT","RUN","CHAIN","PSET","PRESET","CIRCLE","PAINT","DRAW","PALETTE",
            "VIEW","WINDOW","PCOPY","SOUND","PLAY","OUT","WAIT","KEY","BLOAD","BSAVE","LOCK","UNLOCK","RANDOM","BINARY","ACCESS",
            "$DYNAMIC","$STATIC"
        };

        public Parser(Lexer lexer, string path, string name)
        {
            lex = lexer;
            t = lexer.Tokenize();
            prog = new Program { SourcePath = path, Name = name, Origins = lexer.Origins };
            // pre-scan: SUB names, so "Name arg, arg" is known to be a call
            for (int i = 0; i + 1 < t.Count; i++)
            {
                if (t[i].Kind == Tk.Ident && t[i + 1].Kind == Tk.Ident && t[i].Upper == "SUB" && (i == 0 || t[i - 1].Kind != Tk.Ident || t[i - 1].Upper == "DECLARE"))
                    subNames.Add(t[i + 1].Text);
            }
        }

        // ---------------- token helpers ----------------

        Token Cur => t[p];
        Token Peek(int k = 1) => t[Math.Min(p + k, t.Count - 1)];
        Token Next() => t[p++];
        bool At(string s) => Cur.Is(s);
        bool AtEnd => Cur.Kind == Tk.EOL || Cur.Kind == Tk.EOF || Cur.Is(":");
        bool Accept(string s) { if (At(s)) { p++; return true; } return false; }

        CompileError Err(string msg) => new CompileError(Cur.Line, Cur.Col, msg);
        CompileError Expected(string what) => Err("Expected " + what + " but found " + Cur);

        void Expect(string s) { if (!Accept(s)) throw Expected(s.Length == 1 ? "'" + s + "'" : s); }

        string ExpectIdent()
        {
            if (Cur.Kind != Tk.Ident) throw Expected("a name");
            return Next().Text;
        }

        QbType DefFor(string name)
        {
            char c = char.ToUpperInvariant(name[0]);
            return c >= 'A' && c <= 'Z' ? defType[c - 'A'] : QbType.Single;
        }

        // ---------------- program ----------------

        public Program ParseProgram()
        {
            prog.Module = ParseBlock(() => false, top: true);
            if (Cur.Kind != Tk.EOF) throw Err("Unexpected " + Cur);
            return prog;
        }

        /// <summary>Statements until stop() is true at the start of a statement.</summary>
        List<Stmt> ParseBlock(Func<bool> stop, bool top = false)
        {
            var list = new List<Stmt>();
            while (true)
            {
                // separators, labels at line start
                while (true)
                {
                    if (Cur.Kind == Tk.EOL) { p++; continue; }
                    if (Cur.Is(":") && Cur.Kind == Tk.Op) { p++; continue; }
                    if (Cur.LineStart && Cur.Kind == Tk.Number && !pendingNext)
                    {
                        var lt = Next();
                        AddLabel(list, lt.Text, true, lt.Line);
                        continue;
                    }
                    if (Cur.LineStart && Cur.Kind == Tk.Ident && Peek().Is(":") && Peek().Kind == Tk.Op && !Keywords.Contains(Cur.Text))
                    {
                        var lt = Next(); p++;
                        AddLabel(list, lt.Text, false, lt.Line);
                        continue;
                    }
                    break;
                }
                if (Cur.Kind == Tk.EOF) return list;
                if (pendingNext || stop()) return list;
                var s = ParseStatement(top);
                if (s != null) list.Add(s);
                if (!pendingNext && !AtEnd && !At("ELSE")) throw Err("Expected end of statement but found " + Cur);
            }
        }

        void AddLabel(List<Stmt> list, string label, bool isNumber, int line)
        {
            if (isNumber) lastLineNumber = label;
            string key = label.ToUpperInvariant();
            if (!prog.DataLabels.ContainsKey(key)) prog.DataLabels[key] = prog.Data.Count;
            list.Add(new LabelStmt { Label = key, IsNumber = isNumber, Line = line });
        }

        bool AtEndKw(string what) => At("END") && Peek().Is(what);

        // ---------------- statements ----------------

        Stmt ParseStatement(bool top)
        {
            var tok = Cur;
            int line = tok.Line;
            if (tok.Kind != Tk.Ident) throw Err("Syntax error at " + tok);
            string kw = tok.Upper;
            Stmt s;
            switch (kw)
            {
                case "PRINT": case "LPRINT": p++; s = ParsePrint(false); break;
                case "WRITE": p++; s = ParsePrint(true); break;
                case "CLS": p++; s = Builtin("CLS", OptionalArgs()); break;
                case "BEEP": p++; s = Builtin("BEEP", new List<Expr>()); break;
                case "COLOR": p++; s = Builtin("COLOR", OptionalArgs()); break;
                case "LOCATE": p++; s = Builtin("LOCATE", OptionalArgs()); break;
                case "WIDTH": p++; s = Builtin("WIDTH", OptionalArgs()); break;
                case "SCREEN": p++; s = Builtin("SCREEN", OptionalArgs()); break;
                case "RANDOMIZE": p++; s = Builtin("RANDOMIZE", OptionalArgs()); break;
                case "SLEEP": p++; s = Builtin("SLEEP", OptionalArgs()); break;
                case "KILL": p++; s = Builtin("KILL", new List<Expr> { ParseExpr() }); break;
                case "ERROR": p++; s = new ErrorStmt { Code = ParseExpr() }; break;
                case "END":
                    p++;
                    if (AtEnd || At("ELSE")) { s = new EndStmt(); break; }
                    throw Err("END " + Cur + " without a matching block");
                case "SYSTEM": case "STOP": p++; s = new EndStmt(); break;
                case "LET": p++; s = ParseAssign(); break;
                case "IF": p++; s = ParseIf(); break;
                case "FOR": p++; s = ParseFor(); break;
                case "DO": p++; s = ParseDo(); break;
                case "WHILE": p++; s = ParseWhile(); break;
                case "SELECT": p++; s = ParseSelect(); break;
                case "EXIT":
                    p++;
                    string what = Cur.Upper;
                    if (what != "FOR" && what != "DO" && what != "SUB" && what != "FUNCTION" && what != "DEF") throw Expected("FOR, DO, SUB, FUNCTION or DEF");
                    p++;
                    s = new ExitStmt { What = what };
                    break;
                case "GOTO": p++; s = new GotoStmt { Label = ParseLabelRef() }; break;
                case "GOSUB": p++; s = new GotoStmt { Label = ParseLabelRef(), Gosub = true }; break;
                case "RETURN":
                    p++;
                    s = new ReturnStmt { Label = AtEnd || At("ELSE") ? null : ParseLabelRef() };
                    break;
                case "ON": p++; s = ParseOn(); break;
                case "RESUME":
                    p++;
                    if (AtEnd || At("ELSE")) s = new ResumeStmt { Mode = "" };
                    else if (Accept("NEXT")) s = new ResumeStmt { Mode = "NEXT" };
                    else
                    {
                        string l = ParseLabelRef();
                        s = l == "0" ? new ResumeStmt { Mode = "" } : new ResumeStmt { Mode = "LABEL", Label = l };
                    }
                    break;
                case "CALL":
                    if (Peek().Is("ABSOLUTE") || Peek().Is("INTERRUPT") || Peek().Is("INTERRUPTX"))
                    {
                        p++;
                        s = Unsupported("CALL " + Cur.Upper, "runs machine code, which SP Basic can't do");
                        break;
                    }
                    {
                        p++;
                        var c = new CallStmt { Name = ExpectIdent() };
                        if (Accept("("))
                        {
                            if (!At(")")) c.Args = ParseExprList();
                            Expect(")");
                        }
                        s = c;
                        break;
                    }
                case "DIM": p++; s = ParseDim(false); break;
                case "REDIM": p++; s = ParseDim(true); break;
                case "COMMON":
                    {
                        p++;
                        bool shared = Accept("SHARED");
                        if (Accept("/")) { ExpectIdent(); Expect("/"); }
                        var d = new DimStmt { Shared = shared, Common = true };
                        ParseDimItems(d.Items, allowBounds: false);
                        s = d;
                        break;
                    }
                case "SHARED":
                    {
                        p++;
                        if (currentProc == null) throw Err("SHARED is only allowed inside a SUB or FUNCTION");
                        var sh = new SharedStmt();
                        ParseDimItems(sh.Items, allowBounds: false);
                        s = sh;
                        break;
                    }
                case "STATIC":
                    {
                        p++;
                        if (currentProc == null) throw Err("STATIC is only allowed inside a SUB, FUNCTION or DEF FN");
                        var st = new SharedStmt { Static = true };
                        ParseDimItems(st.Items, allowBounds: false);
                        s = st;
                        break;
                    }
                case "$DYNAMIC": p++; dynamicArrays = true; return null;
                case "$STATIC": p++; dynamicArrays = false; return null;
                case "OPTION":
                    {
                        p++;
                        Expect("BASE");
                        if (Cur.Kind != Tk.Number || (Cur.Value != 0 && Cur.Value != 1)) throw Expected("0 or 1 after OPTION BASE");
                        prog.OptionBase = (int)Next().Value;
                        return null;
                    }
                case "ERASE":
                    {
                        p++;
                        var e = new EraseStmt();
                        do { string en = ExpectIdent(); e.Names.Add((en, DefFor(en))); } while (Accept(","));
                        s = e;
                        break;
                    }
                case "CLEAR": p++; OptionalArgs(); s = Builtin("CLEAR", new List<Expr>()); break;
                case "CHDIR": case "MKDIR": case "RMDIR": case "SHELL":
                    p++; s = Builtin(kw, AtEnd || At("ELSE") ? new List<Expr>() : new List<Expr> { ParseExpr() }); break;
                case "NAME":
                    {
                        p++;
                        var from = ParseExpr();
                        Expect("AS");
                        s = Builtin("NAME", new List<Expr> { from, ParseExpr() });
                        break;
                    }
                case "POKE":
                    {
                        p++;
                        var a = ParseExpr();
                        Expect(",");
                        s = Builtin("POKE", new List<Expr> { a, ParseExpr() });
                        break;
                    }
                case "RUN":
                    p++;
                    if (AtEnd || At("ELSE")) { s = Builtin("RUN", new List<Expr>()); break; }
                    p--; s = Unsupported("RUN with a file or line", "is not supported yet"); break;
                case "FIELD": p++; s = ParseField(); break;
                case "LSET": case "RSET":
                    {
                        p++;
                        var target = ParseLValue();
                        Expect("=");
                        s = new SetStmt { Right = kw == "RSET", Target = target, Value = ParseExpr() };
                        break;
                    }
                case "GET": case "PUT":
                    if (Peek().Is("(") || (Peek().Kind == Tk.Ident && Peek().Upper == "STEP")) { p++; s = ParseGfxGetPut(kw == "PUT"); break; }
                    p++; s = ParseGetPut(kw == "PUT"); break;
                case "SEEK":
                    {
                        p++;
                        Accept("#");
                        var n = ParseExpr();
                        Expect(",");
                        s = Builtin("SEEK", new List<Expr> { n, ParseExpr() });
                        break;
                    }
                case "KEY":
                    // KEY ON / KEY OFF / KEY LIST only change the function-key bar: nothing to do
                    if (Peek().Is("ON") || Peek().Is("OFF") || Peek().Is("LIST")) { p += 2; s = Builtin("KEYBAR", new List<Expr>()); break; }
                    p++;
                    if (Accept("("))
                    {
                        // KEY(n) ON / OFF / STOP
                        var kn = ParseExpr();
                        Expect(")");
                        s = new EventStateStmt { Kind = "KEY", Number = kn, State = ParseEventState() };
                        break;
                    }
                    {
                        // KEY n, string$: define a key
                        var kn = ParseExpr();
                        Expect(",");
                        s = Builtin("KEYDEF", new List<Expr> { kn, ParseExpr() });
                        break;
                    }
                case "PSET": case "PRESET":
                    {
                        p++;
                        var g = new GfxStmt { Kind = kw };
                        (g.Step1, g.X1, g.Y1) = ParseCoord();
                        if (Accept(",")) g.Args.Add(ParseExpr());
                        s = g;
                        break;
                    }
                case "CIRCLE":
                    {
                        p++;
                        var g = new GfxStmt { Kind = kw };
                        (g.Step1, g.X1, g.Y1) = ParseCoord();
                        Expect(",");
                        g.Args.Add(ParseExpr());               // radius
                        ParseOptionalTail(g.Args, 4);          // colour, start, end, aspect
                        s = g;
                        break;
                    }
                case "PAINT":
                    {
                        p++;
                        var g = new GfxStmt { Kind = kw };
                        (g.Step1, g.X1, g.Y1) = ParseCoord();
                        ParseOptionalTail(g.Args, 3);          // paint colour or tile$, border, background$
                        s = g;
                        break;
                    }
                case "DRAW": case "PLAY":
                    if (kw == "PLAY" && (Peek().Is("ON") || Peek().Is("OFF") || Peek().Is("STOP")))
                    { s = Unsupported("PLAY ON/OFF/STOP", "ON PLAY event trapping is not supported yet"); break; }
                    p++; s = Builtin(kw, new List<Expr> { ParseExpr() }); break;
                case "PALETTE":
                    {
                        p++;
                        if (Accept("USING"))
                        {
                            s = new GfxStmt { Kind = "PALETTEUSING", Array = ParseLValue() };
                            break;
                        }
                        s = Builtin("PALETTE", OptionalArgs());
                        break;
                    }
                case "VIEW":
                    {
                        p++;
                        if (Accept("PRINT"))
                        {
                            var vp = new List<Expr>();
                            if (!AtEnd && !At("ELSE")) { vp.Add(ParseExpr()); Expect("TO"); vp.Add(ParseExpr()); }
                            s = Builtin("VIEWPRINT", vp);
                            break;
                        }
                        var g = new GfxStmt { Kind = "VIEW" };
                        g.Screen = Accept("SCREEN");
                        if (At("("))
                        {
                            (_, g.X1, g.Y1) = ParseCoord();
                            Expect("-");
                            (_, g.X2, g.Y2) = ParseCoord();
                            ParseOptionalTail(g.Args, 2);       // fill, border
                        }
                        s = g;
                        break;
                    }
                case "WINDOW":
                    {
                        p++;
                        var g = new GfxStmt { Kind = "WINDOW" };
                        g.Screen = Accept("SCREEN");
                        if (At("("))
                        {
                            (_, g.X1, g.Y1) = ParseCoord();
                            Expect("-");
                            (_, g.X2, g.Y2) = ParseCoord();
                        }
                        s = g;
                        break;
                    }
                case "PCOPY":
                    {
                        p++;
                        var a = ParseExpr();
                        Expect(",");
                        s = Builtin("PCOPY", new List<Expr> { a, ParseExpr() });
                        break;
                    }
                case "SOUND": case "OUT":
                    {
                        p++;
                        var a = ParseExpr();
                        Expect(",");
                        s = Builtin(kw, new List<Expr> { a, ParseExpr() });
                        break;
                    }
                case "WAIT":
                    {
                        p++;
                        var a = ParseExpr();
                        Expect(",");
                        var b = ParseExpr();
                        var w = new List<Expr> { a, b };
                        if (Accept(",")) w.Add(ParseExpr());
                        s = Builtin("WAIT", w);
                        break;
                    }
                case "BLOAD": case "BSAVE":
                    p++; s = Builtin(kw, ParseExprList()); break;
                case "CHAIN": case "LOCK": case "UNLOCK":
                    s = Unsupported(kw, "is not supported yet"); break;
                case "CONST": p++; s = ParseConst(); break;
                case "TYPE": p++; ParseType(); return null;
                case "DEFINT": case "DEFLNG": case "DEFSNG": case "DEFDBL": case "DEFSTR": p++; ParseDefType(kw); return null;
                case "DECLARE": p++; ParseDeclare(); return null;
                case "SUB": case "FUNCTION":
                    if (!top || currentProc != null) throw Err(kw + " can't be nested inside another procedure");
                    p++; ParseProc(kw); return null;
                case "DEF":
                    if (Peek().Is("SEG"))
                    {
                        p += 2;
                        var segArgs = new List<Expr>();
                        if (Accept("=")) segArgs.Add(ParseExpr());
                        s = Builtin("DEFSEG", segArgs);
                        break;
                    }
                    if (currentProc != null) throw Err("DEF FN can't be inside a SUB or FUNCTION");
                    p++; ParseDefFn(); return null;
                case "DATA": p++; ParseData(tok); return null;
                case "READ":
                    {
                        p++;
                        var r = new ReadStmt();
                        do r.Targets.Add(ParseLValue()); while (Accept(","));
                        s = r;
                        break;
                    }
                case "RESTORE":
                    p++;
                    s = new RestoreStmt { Label = AtEnd ? null : ParseLabelRef() };
                    break;
                case "OPEN": p++; s = ParseOpen(); break;
                case "CLOSE":
                    {
                        p++;
                        var c = new CloseStmt();
                        while (!AtEnd)
                        {
                            Accept("#");
                            c.Numbers.Add(ParseExpr());
                            if (!Accept(",")) break;
                        }
                        s = c;
                        break;
                    }
                case "INPUT": p++; s = ParseInput(false); break;
                case "LINE":
                    if (!Peek().Is("INPUT")) { p++; s = ParseGfxLine(); break; }
                    p += 2;
                    s = ParseInput(true);
                    break;
                case "SWAP":
                    {
                        p++;
                        var a = ParseLValue();
                        Expect(",");
                        s = new SwapStmt { A = a, B = ParseLValue() };
                        break;
                    }
                case "MID$":
                    {
                        p++;
                        Expect("(");
                        var m = new MidAssignStmt { Target = ParseLValue() };
                        Expect(",");
                        m.Start = ParseExpr();
                        if (Accept(",")) m.Length = ParseExpr();
                        Expect(")");
                        Expect("=");
                        m.Value = ParseExpr();
                        s = m;
                        break;
                    }
                default:
                    if (subNames.Contains(tok.Text) && !Peek().Is("="))
                    {
                        p++;
                        var c = new CallStmt { Name = tok.Text };
                        if (!AtEnd && !At("ELSE")) c.Args = ParseExprList();
                        s = c;
                    }
                    else if (Keywords.Contains(kw))
                    {
                        throw Err("Syntax error: " + tok.Text + " can't start a statement here");
                    }
                    else if (kw == "TIMER" && (Peek().Is("ON") || Peek().Is("OFF") || Peek().Is("STOP")))
                    {
                        p++; s = new EventStateStmt { Kind = "TIMER", State = ParseEventState() };
                    }
                    else if (kw.StartsWith("_"))
                    {
                        s = Unsupported(tok.Text, "is a QB64 extension, not part of QBasic");
                    }
                    else if ((kw == "DATE$" || kw == "TIME$") && Peek().Is("="))
                    {
                        s = Unsupported(kw + " =", "setting the clock is not supported");
                    }
                    else s = ParseAssign();
                    break;
            }
            s.Line = line;
            return s;
        }

        BuiltinStmt Builtin(string name, List<Expr> args) => new BuiltinStmt { Name = name, Args = args };

        /// <summary>A statement SP Basic can't run yet: skip it (to ':' / ELSE / end of line) and
        /// let the emitter decide between a compile error and a --stubs run-time error.</summary>
        Stmt Unsupported(string what, string why)
        {
            int depth = 0;
            p++;
            while (Cur.Kind != Tk.EOL && Cur.Kind != Tk.EOF)
            {
                if (depth == 0 && (At(":") || At("ELSE"))) break;
                if (At("(")) depth++;
                else if (At(")")) depth--;
                p++;
            }
            return new UnsupportedStmt { What = what, Why = why };
        }

        /// <summary>[STEP] (x, y)</summary>
        (bool Step, Expr X, Expr Y) ParseCoord()
        {
            bool step = Accept("STEP");
            Expect("(");
            var x = ParseExpr();
            Expect(",");
            var y = ParseExpr();
            Expect(")");
            return (step, x, y);
        }

        /// <summary>Up to max more comma-separated arguments, each optional: ", c, , e"</summary>
        void ParseOptionalTail(List<Expr> args, int max)
        {
            int start = args.Count;
            while (args.Count - start < max && Accept(","))
            {
                if (At(",") || AtEnd || At("ELSE")) args.Add(null);
                else args.Add(ParseExpr());
            }
        }

        /// <summary>LINE [[STEP](x1,y1)]-[STEP](x2,y2) [, [colour] [, [B|BF] [, style]]]</summary>
        Stmt ParseGfxLine()
        {
            var g = new GfxStmt { Kind = "LINE" };
            if (!At("-"))
            {
                g.HasFrom = true;
                (g.Step1, g.X1, g.Y1) = ParseCoord();
            }
            Expect("-");
            (g.Step2, g.X2, g.Y2) = ParseCoord();
            if (Accept(","))
            {
                g.Args.Add(At(",") || AtEnd || At("ELSE") ? null : ParseExpr());
                if (Accept(","))
                {
                    if (At("BF")) { p++; g.Box = 2; }
                    else if (At("B")) { p++; g.Box = 1; }
                    else if (!At(",")) throw Expected("B or BF");
                    if (Accept(",")) g.Args.Add(ParseExpr());   // style
                    else g.Args.Add(null);
                }
            }
            return g;
        }

        /// <summary>GET [STEP](x1,y1)-[STEP](x2,y2), array[(index)]  /  PUT [STEP](x,y), array[(index)] [, action]</summary>
        Stmt ParseGfxGetPut(bool put)
        {
            var g = new GfxStmt { Kind = put ? "PUT" : "GET" };
            (g.Step1, g.X1, g.Y1) = ParseCoord();
            if (!put)
            {
                Expect("-");
                (g.Step2, g.X2, g.Y2) = ParseCoord();
            }
            Expect(",");
            g.Array = ParseLValue();
            if (put && Accept(","))
            {
                string a = ExpectIdent().ToUpperInvariant();
                g.Action = a == "PSET" ? 1 : a == "PRESET" ? 2 : a == "AND" ? 3 : a == "OR" ? 4 : a == "XOR" ? 0 : throw Expected("PSET, PRESET, AND, OR or XOR");
            }
            return g;
        }

        /// <summary>ON / OFF / STOP after TIMER or KEY(n): 1 / 0 / 2</summary>
        int ParseEventState()
        {
            if (Accept("ON")) return 1;
            if (Accept("OFF")) return 0;
            if (Accept("STOP")) return 2;
            throw Expected("ON, OFF or STOP");
        }

        Stmt ParseField()
        {
            var f = new FieldStmt();
            Accept("#");
            f.Number = ParseExpr();
            while (Accept(","))
            {
                var w = ParseExpr();
                Expect("AS");
                f.Fields.Add((w, ParseLValue()));
            }
            return f;
        }

        /// <summary>GET #n [, [pos] [, var]]  /  PUT #n [, [pos] [, var]]</summary>
        Stmt ParseGetPut(bool put)
        {
            var g = new GetPutStmt { Put = put };
            Accept("#");
            g.Number = ParseExpr();
            if (Accept(","))
            {
                if (!At(",")) g.Pos = ParseExpr();
                if (Accept(",")) g.Var = ParseLValue();
            }
            return g;
        }

        /// <summary>Comma list where items may be omitted: COLOR , 1  /  LOCATE 5</summary>
        List<Expr> OptionalArgs()
        {
            var list = new List<Expr>();
            if (AtEnd || At("ELSE")) return list;
            while (true)
            {
                if (At(",")) list.Add(null);
                else list.Add(ParseExpr());
                if (!Accept(",")) break;
                if (AtEnd) { list.Add(null); break; }
            }
            return list;
        }

        string ParseLabelRef()
        {
            if (Cur.Kind == Tk.Number) return Next().Text;
            if (Cur.Kind == Tk.Ident) return Next().Text.ToUpperInvariant();
            throw Expected("a line number or label");
        }

        Stmt ParseAssign()
        {
            var target = ParseLValue();
            Expect("=");
            return new AssignStmt { Target = target, Value = ParseExpr() };
        }

        NameRef ParseLValue()
        {
            if (Cur.Kind != Tk.Ident || Keywords.Contains(Cur.Text)) throw Expected("a variable");
            var e = ParsePrimary() as NameRef;
            if (e == null) throw Expected("a variable");
            return e;
        }

        // ---------------- PRINT / WRITE ----------------

        Stmt ParsePrint(bool write)
        {
            var ps = new PrintStmt { Write = write };
            if (Accept("#"))
            {
                ps.Channel = ParseExpr();
                Expect(",");
            }
            if (!write && Accept("USING"))
            {
                ps.Using = ParseExpr();
                if (!Accept(";")) Expect(",");
            }
            while (!AtEnd && !At("ELSE"))
            {
                var item = new PrintItem();
                if ((At("TAB") || At("SPC")) && Peek().Is("("))
                {
                    item.Func = Next().Upper;
                    p++;
                    item.E = ParseExpr();
                    Expect(")");
                }
                else if (!At(";") && !At(","))
                {
                    item.E = ParseExpr();
                }
                if (At(";") || At(",")) item.Sep = Next().Text;
                ps.Items.Add(item);
                if (item.Sep == null) break;
            }
            return ps;
        }

        // ---------------- IF ----------------

        Stmt ParseIf()
        {
            var kwTok = t[p - 1];
            var ifs = new IfStmt();
            var cond = ParseExpr();
            if (Accept("GOTO"))
            {
                // IF c GOTO label [ELSE ...]
                var body = new List<Stmt> { new GotoStmt { Label = ParseLabelRef(), Line = Cur.Line } };
                ifs.Branches.Add((cond, body));
                if (Accept("ELSE")) ifs.Else = SingleLineTail();
                return ifs;
            }
            Expect("THEN");
            if (Cur.Kind == Tk.EOL || Cur.Kind == Tk.EOF)
            {
                // block IF
                var body = ParseBlock(() => At("ELSEIF") || At("ELSE") || AtEndKw("IF"));
                ifs.Branches.Add((cond, body));
                while (true)
                {
                    if (Accept("ELSEIF"))
                    {
                        var c = ParseExpr();
                        Expect("THEN");
                        var b = ParseBlock(() => At("ELSEIF") || At("ELSE") || AtEndKw("IF"));
                        ifs.Branches.Add((c, b));
                        continue;
                    }
                    if (Accept("ELSE"))
                    {
                        ifs.Else = ParseBlock(() => AtEndKw("IF"));
                        continue;
                    }
                    if (AtEndKw("IF")) { p += 2; break; }
                    throw new CompileError(kwTok.Line, kwTok.Col, "Block IF without END IF");
                }
                return ifs;
            }
            // single-line IF
            ifs.Branches.Add((cond, SingleLineTail()));
            if (Accept("ELSE")) ifs.Else = SingleLineTail();
            return ifs;
        }

        /// <summary>The statements after THEN / ELSE on one line (a bare number means GOTO).</summary>
        List<Stmt> SingleLineTail()
        {
            var list = new List<Stmt>();
            if (Cur.Kind == Tk.Number)
            {
                list.Add(new GotoStmt { Label = Next().Text, Line = Cur.Line });
                return list;
            }
            while (true)
            {
                if (Cur.Kind == Tk.EOL || Cur.Kind == Tk.EOF || At("ELSE")) return list;
                if (Accept(":")) continue;
                var s = ParseStatement(false);
                if (s != null) list.Add(s);
            }
        }

        // ---------------- loops ----------------

        Stmt ParseFor()
        {
            var kwTok = t[p - 1];
            var f = new ForStmt { Var = ParseLValue() };
            Expect("=");
            f.From = ParseExpr();
            Expect("TO");
            f.To = ParseExpr();
            if (Accept("STEP")) f.Step = ParseExpr();
            f.Body = ParseBlock(() => At("NEXT"));
            if (pendingNext)
            {
                // closed by "NEXT inner, thisvar"
                pendingNext = false;
                f.NextLine = Cur.Line;
                CheckNextVar(f);
            }
            else
            {
                if (!At("NEXT")) throw new CompileError(kwTok.Line, kwTok.Col, "FOR without NEXT");
                f.NextLine = Cur.Line;
                p++;
                if (Cur.Kind == Tk.Ident && !Keywords.Contains(Cur.Text)) CheckNextVar(f);
            }
            if (Accept(",")) pendingNext = true;
            return f;
        }

        void CheckNextVar(ForStmt f)
        {
            var name = Next().Text;
            if (!string.Equals(StripSuffix(name), StripSuffix(f.Var.Name), StringComparison.OrdinalIgnoreCase))
                throw new CompileError(t[p - 1].Line, t[p - 1].Col, "NEXT without FOR: expected NEXT " + f.Var.Name + " but found NEXT " + name);
        }

        static string StripSuffix(string n) => n.TrimEnd('$', '%', '&', '!', '#');

        Stmt ParseDo()
        {
            var kwTok = t[p - 1];
            var d = new DoStmt();
            if (At("WHILE") || At("UNTIL"))
            {
                d.PreUntil = Next().Upper == "UNTIL";
                d.PreCond = ParseExpr();
            }
            d.Body = ParseBlock(() => At("LOOP"));
            if (!At("LOOP")) throw new CompileError(kwTok.Line, kwTok.Col, "DO without LOOP");
            d.LoopLine = Cur.Line;
            p++;
            if (At("WHILE") || At("UNTIL"))
            {
                if (d.PreCond != null) throw Err("A DO loop can't test at both the DO and the LOOP");
                d.PostUntil = Next().Upper == "UNTIL";
                d.PostCond = ParseExpr();
            }
            return d;
        }

        Stmt ParseWhile()
        {
            var kwTok = t[p - 1];
            var d = new DoStmt { PreCond = ParseExpr(), IsWhileWend = true };
            d.Body = ParseBlock(() => At("WEND"));
            if (!At("WEND")) throw new CompileError(kwTok.Line, kwTok.Col, "WHILE without WEND");
            d.LoopLine = Cur.Line;
            p++;
            return d;
        }

        Stmt ParseSelect()
        {
            Expect("CASE");
            var sel = new SelectStmt { Subject = ParseExpr() };
            // skip to the first CASE
            while (Cur.Kind == Tk.EOL || At(":")) p++;
            while (true)
            {
                if (AtEndKw("SELECT")) { p += 2; break; }
                if (!At("CASE")) throw Err("Expected CASE or END SELECT but found " + Cur);
                int caseLine = Cur.Line;
                p++;
                if (Accept("ELSE"))
                {
                    sel.ElseLine = caseLine;
                    sel.Else = ParseBlock(() => At("CASE") || AtEndKw("SELECT"));
                    continue;
                }
                var tests = new List<CaseTest>();
                do
                {
                    var ct = new CaseTest();
                    if (Accept("IS") || At("<") || At(">") || At("=") || At("<>") || At("<=") || At(">="))
                    {
                        ct.Rel = Next().Text;
                        if (ct.Rel != "<" && ct.Rel != ">" && ct.Rel != "=" && ct.Rel != "<>" && ct.Rel != "<=" && ct.Rel != ">=")
                            throw Expected("a comparison after CASE IS");
                        ct.A = ParseExpr();
                    }
                    else
                    {
                        ct.A = ParseExpr();
                        if (Accept("TO")) { ct.Rel = "TO"; ct.B = ParseExpr(); }
                    }
                    tests.Add(ct);
                } while (Accept(","));
                var body = ParseBlock(() => At("CASE") || AtEndKw("SELECT"));
                sel.Cases.Add((tests, body, caseLine));
            }
            return sel;
        }

        // ---------------- ON ----------------

        Stmt ParseOn()
        {
            if (At("KEY") || At("TIMER"))
            {
                // ON TIMER(n) GOSUB label / ON KEY(n) GOSUB label
                var ev = new OnEventStmt { Kind = Next().Upper };
                Expect("(");
                ev.Number = ParseExpr();
                Expect(")");
                Expect("GOSUB");
                ev.Label = ParseLabelRef();
                return ev;
            }
            if (At("PLAY") || At("COM") || At("STRIG") || At("PEN"))
            {
                p--;
                return Unsupported("ON " + Peek().Upper, "event trapping is not supported yet");
            }
            if (Accept("ERROR"))
            {
                Expect("GOTO");
                string l = ParseLabelRef();
                return new OnErrorStmt { Label = l == "0" ? null : l };
            }
            var idx = ParseExpr();
            bool gosub;
            if (Accept("GOTO")) gosub = false;
            else if (Accept("GOSUB")) gosub = true;
            else throw Expected("GOTO or GOSUB");
            var labels = new List<string>();
            do labels.Add(ParseLabelRef()); while (Accept(","));
            return new OnGotoStmt { Index = idx, Labels = labels, Gosub = gosub };
        }

        // ---------------- declarations ----------------

        void ParseDefType(string kw)
        {
            QbType ty = kw == "DEFINT" ? QbType.Integer : kw == "DEFLNG" ? QbType.Long : kw == "DEFSNG" ? QbType.Single : kw == "DEFDBL" ? QbType.Double : QbType.String;
            do
            {
                char a = char.ToUpperInvariant(ExpectIdent()[0]);
                char b = a;
                if (Accept("-")) b = char.ToUpperInvariant(ExpectIdent()[0]);
                for (char c = a; c <= b; c++) defType[c - 'A'] = ty;
            } while (Accept(","));
        }

        VType ParseAsType(bool allowAny = false)
        {
            string tn = ExpectIdent().ToUpperInvariant();
            switch (tn)
            {
                case "INTEGER": return VType.Int;
                case "LONG": return VType.Lng;
                case "SINGLE": return VType.Sng;
                case "DOUBLE": return VType.Dbl;
                case "STRING":
                    if (Accept("*"))
                    {
                        if (Cur.Kind != Tk.Number) throw Expected("a length after STRING *");
                        int n = (int)Next().Value;
                        if (n < 1 || n > 32767) throw Err("Fixed-length string length must be 1 to 32767");
                        return new VType { Kind = QbType.String, FixedLen = n };
                    }
                    return VType.Str;
                case "ANY":
                    if (!allowAny) throw Err("AS ANY is only allowed in DECLARE");
                    return new VType { Kind = QbType.None, Any = true };
                default:
                    if (prog.Types.TryGetValue(tn, out var td)) return new VType { Kind = QbType.Record, Rec = td };
                    throw new CompileError(t[p - 1].Line, t[p - 1].Col, "Unknown type " + tn + " (define it with TYPE ... END TYPE first)");
            }
        }

        void ParseType()
        {
            int line = Cur.Line;
            string name = ExpectIdent();
            var td = new TypeDef { Name = name };
            if (prog.Types.ContainsKey(name.ToUpperInvariant())) throw Err("Duplicate definition: TYPE " + name);
            while (true)
            {
                while (Cur.Kind == Tk.EOL || At(":")) p++;
                if (AtEndKw("TYPE")) { p += 2; break; }
                if (Cur.Kind == Tk.EOF) throw new CompileError(line, 0, "TYPE without END TYPE");
                int fl = Cur.Line;
                string fname = ExpectIdent();
                Expect("AS");
                var ft = ParseAsType();
                if (ft.Kind == QbType.String && ft.FixedLen == 0) throw Err("Strings inside a TYPE need a length: AS STRING * n");
                td.Fields.Add((fname, ft, fl));
            }
            prog.Types[name.ToUpperInvariant()] = td;
        }

        List<Param> ParseParams(bool declare)
        {
            var ps = new List<Param>();
            if (!Accept("(")) return ps;
            if (Accept(")")) return ps;
            do
            {
                Accept("BYVAL");
                var pr = new Param { Name = ExpectIdent() };
                pr.DefType = DefFor(pr.Name);
                if (Accept("(")) { Expect(")"); pr.IsArray = true; }
                if (Accept("AS")) pr.Type = ParseAsType(allowAny: declare);
                ps.Add(pr);
            } while (Accept(","));
            Expect(")");
            return ps;
        }

        void ParseDeclare()
        {
            string kind = ExpectIdent().ToUpperInvariant();
            if (kind != "SUB" && kind != "FUNCTION") throw Expected("SUB or FUNCTION after DECLARE");
            string name = ExpectIdent();
            var d = new DeclareInfo { Kind = kind, Name = name, Params = ParseParams(true) };
            if (kind == "FUNCTION") d.ReturnType = SuffixType(name) ?? VType.Of(DefFor(name));
            if (kind == "SUB") subNames.Add(name);
            prog.Declares[StripSuffix(name).ToUpperInvariant()] = d;
        }

        public static VType SuffixType(string name)
        {
            char c = name[name.Length - 1];
            switch (c)
            {
                case '%': return VType.Int;
                case '&': return VType.Lng;
                case '!': return VType.Sng;
                case '#': return VType.Dbl;
                case '$': return VType.Str;
                default: return null;
            }
        }

        void ParseProc(string kind)
        {
            var pr = new Proc { Kind = kind, Line = t[p - 1].Line, Name = ExpectIdent() };
            pr.LineNoBefore = lastLineNumber;
            pr.Params = ParseParams(false);
            if (Accept("STATIC")) pr.Static = true;
            if (kind == "FUNCTION") pr.ReturnType = SuffixType(pr.Name) ?? VType.Of(DefFor(pr.Name));
            if (kind == "SUB") subNames.Add(pr.Name);
            currentProc = pr;
            pr.Body = ParseBlock(() => AtEndKw(kind));
            if (!AtEndKw(kind)) throw new CompileError(pr.Line, 0, kind + " " + pr.Name + " has no END " + kind);
            p += 2;
            currentProc = null;
            prog.Procs.Add(pr);
        }

        void ParseDefFn()
        {
            int line = t[p - 1].Line;
            string name = ExpectIdent();
            if (!name.StartsWith("FN", StringComparison.OrdinalIgnoreCase)) throw Err("DEF function names must start with FN");
            var pr = new Proc { Kind = "DEF", Name = name, Line = line };
            pr.Params = ParseParams(false);
            pr.ReturnType = SuffixType(name) ?? VType.Of(DefFor(name));
            if (Accept("="))
            {
                pr.SingleLineExpr = ParseExpr();
            }
            else
            {
                currentProc = pr;
                pr.Body = ParseBlock(() => AtEndKw("DEF"));
                if (!AtEndKw("DEF")) throw new CompileError(line, 0, "DEF " + name + " has no END DEF");
                p += 2;
                currentProc = null;
            }
            prog.Procs.Add(pr);
        }

        void ParseDimItems(List<DimItem> items, bool allowBounds)
        {
            do
            {
                var it = new DimItem { Line = Cur.Line, Name = ExpectIdent() };
                it.DefType = DefFor(it.Name);
                if (Accept("("))
                {
                    it.Bounds = new List<(Expr, Expr)>();
                    if (!At(")"))
                    {
                        if (!allowBounds) throw Err("Array bounds aren't allowed here; use " + it.Name + "()");
                        do
                        {
                            var a = ParseExpr();
                            if (Accept("TO")) it.Bounds.Add((a, ParseExpr()));
                            else it.Bounds.Add((null, a));
                        } while (Accept(","));
                    }
                    Expect(")");
                }
                if (Accept("AS")) it.AsType = ParseAsType();
                items.Add(it);
            } while (Accept(","));
        }

        Stmt ParseDim(bool redim)
        {
            var d = new DimStmt { Redim = redim, Dynamic = redim || dynamicArrays };
            if (Accept("SHARED")) d.Shared = true;
            ParseDimItems(d.Items, allowBounds: true);
            return d;
        }

        Stmt ParseConst()
        {
            var c = new ConstStmt();
            do
            {
                string name = ExpectIdent();
                Expect("=");
                c.Items.Add((name, ParseExpr(), DefFor(name)));
            } while (Accept(","));
            return c;
        }

        void ParseData(Token dataTok)
        {
            string line = lex.Lines[dataTok.Line - 1];
            string raw = line.Substring(dataTok.EndCol);
            int i = 0;
            while (true)
            {
                while (i < raw.Length && (raw[i] == ' ' || raw[i] == '\t')) i++;
                if (i < raw.Length && raw[i] == '"')
                {
                    int q = raw.IndexOf('"', i + 1);
                    if (q < 0) q = raw.Length;
                    prog.Data.Add((raw.Substring(i + 1, q - i - 1), true));
                    i = q + 1;
                    while (i < raw.Length && raw[i] != ',') i++;
                }
                else
                {
                    int c = raw.IndexOf(',', i);
                    if (c < 0) c = raw.Length;
                    prog.Data.Add((raw.Substring(i, c - i).Trim(' ', '\t'), false));
                    i = c;
                }
                if (i >= raw.Length) break;
                i++;
            }
            // the lexer already skipped the rest of the line
        }

        // ---------------- files / input ----------------

        Stmt ParseOpen()
        {
            var o = new OpenStmt();
            var first = ParseExpr();
            if (Accept(","))
            {
                // OPEN "O", #1, "file" [, reclen]
                if (!(first is StrLit sl) || sl.Value.Length == 0) throw Err("Old-style OPEN needs a mode string like \"O\"");
                char m = char.ToUpperInvariant(sl.Value[0]);
                if ("IOARB".IndexOf(m) < 0) throw Err("OPEN mode must be I, O, A, R or B");
                o.Mode = m;
                Accept("#");
                o.Number = ParseExpr();
                Expect(",");
                o.File = ParseExpr();
                if (Accept(",")) o.RecLen = ParseExpr();
                return o;
            }
            o.File = first;
            o.Mode = 'R'; // QB: no FOR clause means RANDOM
            if (Accept("FOR"))
            {
                string mode = ExpectIdent().ToUpperInvariant();
                o.Mode = mode == "INPUT" ? 'I' : mode == "OUTPUT" ? 'O' : mode == "APPEND" ? 'A' : mode == "RANDOM" ? 'R' : mode == "BINARY" ? 'B' : '?';
                if (o.Mode == '?') throw Err("Unknown OPEN mode " + mode + " (INPUT, OUTPUT, APPEND, RANDOM or BINARY)");
            }
            if (Accept("ACCESS"))
            {
                // ACCESS READ / WRITE / READ WRITE: recorded but files are always opened as the mode needs
                Accept("READ"); Accept("WRITE");
            }
            if (At("SHARED") || At("LOCK"))
            {
                if (Accept("SHARED")) { }
                else { p++; Accept("READ"); Accept("WRITE"); }
            }
            Expect("AS");
            Accept("#");
            o.Number = ParseExpr();
            if (Accept("LEN"))
            {
                Expect("=");
                o.RecLen = ParseExpr();
            }
            return o;
        }

        Stmt ParseInput(bool lineInput)
        {
            var s = new InputStmt { IsLine = lineInput };
            if (Accept("#"))
            {
                s.Channel = ParseExpr();
                Expect(",");
            }
            else
            {
                Accept(";"); // keep the cursor on the line: same output here
                if (Cur.Kind == Tk.String)
                {
                    s.Prompt = new StrLit { Value = Next().Text };
                    if (Accept(",")) s.QuestionMark = false;
                    else Expect(";");
                }
                if (lineInput) s.QuestionMark = false;
            }
            do s.Targets.Add(ParseLValue()); while (!lineInput && Accept(","));
            return s;
        }

        // ---------------- expressions ----------------

        List<Expr> ParseExprList()
        {
            var list = new List<Expr>();
            do list.Add(ParseExpr()); while (Accept(","));
            return list;
        }

        public Expr ParseExpr() => ParseImp();

        Expr Bin(string op, Expr l, Expr r) => new Binary { Op = op, L = l, R = r, Line = l.Line, Col = l.Col };

        Expr ParseImp() { var l = ParseEqv(); while (At("IMP")) { p++; l = Bin("IMP", l, ParseEqv()); } return l; }
        Expr ParseEqv() { var l = ParseXor(); while (At("EQV")) { p++; l = Bin("EQV", l, ParseXor()); } return l; }
        Expr ParseXor() { var l = ParseOr(); while (At("XOR")) { p++; l = Bin("XOR", l, ParseOr()); } return l; }
        Expr ParseOr() { var l = ParseAnd(); while (At("OR")) { p++; l = Bin("OR", l, ParseAnd()); } return l; }
        Expr ParseAnd() { var l = ParseNot(); while (At("AND")) { p++; l = Bin("AND", l, ParseNot()); } return l; }

        Expr ParseNot()
        {
            if (At("NOT")) { var tk = Next(); return new Unary { Op = "NOT", E = ParseNot(), Line = tk.Line, Col = tk.Col }; }
            return ParseRel();
        }

        Expr ParseRel()
        {
            var l = ParseAdd();
            while (Cur.Kind == Tk.Op && (At("=") || At("<>") || At("<") || At(">") || At("<=") || At(">=")))
            {
                string op = Next().Text;
                l = Bin(op, l, ParseAdd());
            }
            return l;
        }

        Expr ParseAdd()
        {
            var l = ParseMod();
            while (Cur.Kind == Tk.Op && (At("+") || At("-"))) { string op = Next().Text; l = Bin(op, l, ParseMod()); }
            return l;
        }

        Expr ParseMod() { var l = ParseIDiv(); while (At("MOD")) { p++; l = Bin("MOD", l, ParseIDiv()); } return l; }
        Expr ParseIDiv() { var l = ParseMul(); while (Cur.Kind == Tk.Op && At("\\")) { p++; l = Bin("\\", l, ParseMul()); } return l; }

        Expr ParseMul()
        {
            var l = ParseNeg();
            while (Cur.Kind == Tk.Op && (At("*") || At("/"))) { string op = Next().Text; l = Bin(op, l, ParseNeg()); }
            return l;
        }

        Expr ParseNeg()
        {
            if (Cur.Kind == Tk.Op && At("-")) { var tk = Next(); return new Unary { Op = "-", E = ParseNeg(), Line = tk.Line, Col = tk.Col }; }
            if (Cur.Kind == Tk.Op && At("+")) { p++; return ParseNeg(); }
            return ParsePow();
        }

        Expr ParsePow()
        {
            var l = ParsePrimary();
            while (Cur.Kind == Tk.Op && At("^"))
            {
                p++;
                Expr r;
                if (Cur.Kind == Tk.Op && At("-")) { var tk = Next(); r = new Unary { Op = "-", E = ParsePrimary(), Line = tk.Line, Col = tk.Col }; }
                else r = ParsePrimary();
                l = Bin("^", l, r);
            }
            return l;
        }

        Expr ParsePrimary()
        {
            var tk = Cur;
            switch (tk.Kind)
            {
                case Tk.Number:
                    p++;
                    return new NumLit { Value = tk.Value, Type = tk.NumType, Text = tk.Text, Line = tk.Line, Col = tk.Col };
                case Tk.String:
                    p++;
                    return new StrLit { Value = tk.Text, Line = tk.Line, Col = tk.Col };
                case Tk.Op:
                    if (tk.Is("("))
                    {
                        p++;
                        var e = ParseExpr();
                        Expect(")");
                        return new Paren { Inner = e, Line = tk.Line, Col = tk.Col };
                    }
                    break;
                case Tk.Ident:
                    {
                        if (Keywords.Contains(tk.Text) && tk.Upper != "MID$" && !(Builtins.IsBuiltin(tk.Text) && Peek().Is("("))) break;
                        p++;
                        var n = new NameRef { Name = tk.Text, Line = tk.Line, Col = tk.Col, DefType = DefFor(tk.Text) };
                        if (Cur.Kind == Tk.Op && At("(") )
                        {
                            p++;
                            n.Args = new List<Expr>();
                            if (At(")")) n.EmptyParens = true;
                            else
                            {
                                do { Accept("#"); n.Args.Add(ParseExpr()); } while (Accept(","));
                            }
                            Expect(")");
                        }
                        while (Cur.Kind == Tk.Op && At(".") && Peek().Kind == Tk.Ident)
                        {
                            p++;
                            n.Members.Add(Next().Text);
                        }
                        return n;
                    }
            }
            throw Err("Expected an expression but found " + tk);
        }
    }
}
