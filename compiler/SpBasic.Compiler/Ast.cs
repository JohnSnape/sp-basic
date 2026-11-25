using System.Collections.Generic;

namespace SpBasic.Compiler
{
    public enum QbType { None, Integer, Long, Single, Double, String, Record }

    /// <summary>A variable's full type: a QB type, a fixed string length, or a TYPE record.</summary>
    public sealed class VType
    {
        public QbType Kind;
        public int FixedLen;          // STRING * n
        public TypeDef Rec;           // Kind == Record
        public bool Any;              // DECLARE ... AS ANY

        public static readonly VType Int = new VType { Kind = QbType.Integer };
        public static readonly VType Lng = new VType { Kind = QbType.Long };
        public static readonly VType Sng = new VType { Kind = QbType.Single };
        public static readonly VType Dbl = new VType { Kind = QbType.Double };
        public static readonly VType Str = new VType { Kind = QbType.String };

        public static VType Of(QbType k) => k == QbType.Integer ? Int : k == QbType.Long ? Lng : k == QbType.Single ? Sng : k == QbType.Double ? Dbl : Str;

        public bool IsNumeric => Kind >= QbType.Integer && Kind <= QbType.Double;
        public bool SameAs(VType o) => Kind == o.Kind && Rec == o.Rec && (Kind != QbType.String || FixedLen == o.FixedLen);
        public override string ToString() => Kind == QbType.Record ? Rec.Name : Kind == QbType.String && FixedLen > 0 ? "STRING * " + FixedLen : Kind.ToString().ToUpperInvariant();
    }

    public sealed class TypeDef
    {
        public string Name;
        public List<(string Name, VType Type, int Line)> Fields = new List<(string, VType, int)>();
        public string CsName;
    }

    // ---------------- expressions ----------------

    public abstract class Expr { public int Line, Col; }

    public sealed class NumLit : Expr { public double Value; public QbType Type; public string Text; }
    public sealed class StrLit : Expr { public string Value; }
    public sealed class Paren : Expr { public Expr Inner; }
    public sealed class Unary : Expr { public string Op; public Expr E; }
    public sealed class Binary : Expr { public string Op; public Expr L, R; }
    /// <summary>Emitter-internal: already-generated C# with a known type (SELECT CASE subject).</summary>
    public sealed class RawExpr : Expr { public string Code; public VType Type; }

    /// <summary>A name, maybe with (args) and .member parts: x, x$, a(i), it.Nam, a(i).f, LEFT$(s, 2).</summary>
    public sealed class NameRef : Expr
    {
        public string Name;          // as written, suffix included, may contain dots
        public List<Expr> Args;      // null = no parentheses
        public bool EmptyParens;     // a() used to pass whole arrays
        public List<string> Members = new List<string>();
        public QbType DefType;       // DEFtype in effect at this point
    }

    // ---------------- statements ----------------

    public abstract class Stmt { public int Line; }

    public sealed class LabelStmt : Stmt { public string Label; public bool IsNumber; }
    public sealed class AssignStmt : Stmt { public NameRef Target; public Expr Value; }
    public sealed class MidAssignStmt : Stmt { public NameRef Target; public Expr Start, Length, Value; }

    public sealed class PrintItem { public Expr E; public string Sep; public string Func; } // Func: TAB / SPC
    public sealed class PrintStmt : Stmt
    {
        public Expr Channel;          // null = screen
        public Expr Using;            // PRINT USING format
        public List<PrintItem> Items = new List<PrintItem>();
        public bool Write;            // WRITE statement
    }

    public sealed class IfStmt : Stmt
    {
        public List<(Expr Cond, List<Stmt> Body)> Branches = new List<(Expr, List<Stmt>)>();
        public List<Stmt> Else;
    }

    public sealed class ForStmt : Stmt
    {
        public NameRef Var; public Expr From, To, Step;
        public List<Stmt> Body = new List<Stmt>();
        public int NextLine;
    }

    public sealed class DoStmt : Stmt
    {
        public Expr PreCond; public bool PreUntil;
        public Expr PostCond; public bool PostUntil;
        public List<Stmt> Body = new List<Stmt>();
        public int LoopLine;
        public bool IsWhileWend;
    }

    public sealed class SelectStmt : Stmt
    {
        public Expr Subject;
        public List<(List<CaseTest> Tests, List<Stmt> Body, int Line)> Cases = new List<(List<CaseTest>, List<Stmt>, int)>();
        public List<Stmt> Else; public int ElseLine;
    }
    public sealed class CaseTest { public string Rel; public Expr A, B; } // Rel: null (=), "TO", or "<", "<=" ...

    public sealed class ExitStmt : Stmt { public string What; } // FOR DO SUB FUNCTION DEF
    public sealed class GotoStmt : Stmt { public string Label; public bool Gosub; }
    public sealed class OnGotoStmt : Stmt { public Expr Index; public List<string> Labels; public bool Gosub; }
    public sealed class ReturnStmt : Stmt { public string Label; }
    public sealed class OnErrorStmt : Stmt { public string Label; } // null / "0" = off
    public sealed class ResumeStmt : Stmt { public string Mode; public string Label; } // "", "NEXT", "LABEL"
    public sealed class EndStmt : Stmt { }
    public sealed class ErrorStmt : Stmt { public Expr Code; }

    public sealed class CallStmt : Stmt { public string Name; public List<Expr> Args = new List<Expr>(); }

    public sealed class DimItem
    {
        public string Name; public List<(Expr Lo, Expr Hi)> Bounds; public VType AsType; public QbType DefType; public int Line;
    }
    public sealed class DimStmt : Stmt { public bool Shared; public bool Redim; public bool Common; public bool Dynamic; public List<DimItem> Items = new List<DimItem>(); }
    public sealed class SharedStmt : Stmt { public bool Static; public List<DimItem> Items = new List<DimItem>(); }
    public sealed class EraseStmt : Stmt { public List<(string Name, QbType DefType)> Names = new List<(string, QbType)>(); }
    public sealed class FieldStmt : Stmt { public Expr Number; public List<(Expr Width, NameRef Var)> Fields = new List<(Expr, NameRef)>(); }
    public sealed class SetStmt : Stmt { public bool Right; public NameRef Target; public Expr Value; } // LSET / RSET
    public sealed class GetPutStmt : Stmt { public bool Put; public Expr Number, Pos; public NameRef Var; }
    public sealed class UnsupportedStmt : Stmt { public string What, Why; }

    /// <summary>PSET, PRESET, LINE, CIRCLE, PAINT, VIEW, WINDOW, GET / PUT (graphics), PALETTE USING.</summary>
    public sealed class GfxStmt : Stmt
    {
        public string Kind;
        public bool HasFrom, Step1, Step2, Screen;
        public Expr X1, Y1, X2, Y2;
        public List<Expr> Args = new List<Expr>();   // the optional arguments in order; null = omitted
        public int Box;                              // LINE: 1 = B, 2 = BF
        public int Action;                           // PUT: 0 XOR, 1 PSET, 2 PRESET, 3 AND, 4 OR
        public NameRef Array;                        // GET / PUT / PALETTE USING
    }

    public sealed class OnEventStmt : Stmt { public string Kind; public Expr Number; public string Label; }       // ON TIMER(n) / ON KEY(n) GOSUB
    public sealed class EventStateStmt : Stmt { public string Kind; public Expr Number; public int State; }      // TIMER ON, KEY(n) OFF ...
    public sealed class ConstStmt : Stmt { public List<(string Name, Expr Value, QbType DefType)> Items = new List<(string, Expr, QbType)>(); }

    public sealed class OpenStmt : Stmt { public Expr File; public char Mode; public Expr Number; public Expr RecLen; }
    public sealed class CloseStmt : Stmt { public List<Expr> Numbers = new List<Expr>(); }
    public sealed class InputStmt : Stmt
    {
        public Expr Channel; public Expr Prompt; public bool QuestionMark = true; public bool IsLine;
        public List<NameRef> Targets = new List<NameRef>();
    }
    public sealed class ReadStmt : Stmt { public List<NameRef> Targets = new List<NameRef>(); }
    public sealed class RestoreStmt : Stmt { public string Label; }
    public sealed class SwapStmt : Stmt { public NameRef A, B; }

    /// <summary>Simple runtime statements: CLS, COLOR, LOCATE, BEEP, RANDOMIZE, SLEEP, KILL ...</summary>
    public sealed class BuiltinStmt : Stmt { public string Name; public List<Expr> Args = new List<Expr>(); }

    // ---------------- procedures and program ----------------

    public sealed class Param { public string Name; public VType Type; public bool IsArray; public QbType DefType; public bool HasAs; }

    public sealed class Proc
    {
        public string Kind;            // SUB, FUNCTION, DEF
        public string Name;            // as written (FUNCTION keeps suffix)
        public List<Param> Params = new List<Param>();
        public VType ReturnType;       // FUNCTION / DEF FN
        public bool Static;
        public List<Stmt> Body = new List<Stmt>();
        public int Line;
        public Expr SingleLineExpr;    // DEF FNx(a) = expr
        public string LineNoBefore = "0"; // last line number above the procedure (ERL)
    }

    public sealed class DeclareInfo { public string Kind; public string Name; public List<Param> Params; public VType ReturnType; }

    public sealed class Program
    {
        public string SourcePath;
        public string Name;
        public List<Stmt> Module = new List<Stmt>();
        public List<Proc> Procs = new List<Proc>();
        public Dictionary<string, TypeDef> Types = new Dictionary<string, TypeDef>();
        public Dictionary<string, DeclareInfo> Declares = new Dictionary<string, DeclareInfo>();
        public List<(string Text, bool Quoted)> Data = new List<(string, bool)>();
        public Dictionary<string, int> DataLabels = new Dictionary<string, int>();
        public List<(string Path, int Line)> Origins = new List<(string, int)>();
        public int OptionBase;
    }
}
