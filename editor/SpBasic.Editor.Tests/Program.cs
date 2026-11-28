// Headless tests of the editor's scanner (no Visual Studio needed).
//   dotnet run --project editor\SpBasic.Editor.Tests -- [PROJECT-ROOT] [MORE-SOURCE-FOLDERS...]
// Checks hand-picked lines, then sweeps every .BAS/.BI file in the folders for well-formed tokens
// (in order, not overlapping, inside the line) and no exceptions.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SpBasic.Editor.Core;
using static SpBasic.Editor.Core.TokenKind;

static class Tests
{
    static int pass, fail;
    const TokenKind Str = TokenKind.String;

    static void Check(bool ok, string what)
    {
        if (ok) pass++;
        else { fail++; Console.WriteLine("FAIL " + what); }
    }

    static List<(string text, TokenKind kind)> Scan(string line) =>
        BasicScanner.ScanLine(line).Select(t => (line.Substring(t.Start, t.Length), t.Kind)).ToList();

    static string Show(List<(string text, TokenKind kind)> got) => string.Join(" ", got.Select(g => g.kind + ":'" + g.text + "'"));

    static void Expect(string line, params (string text, TokenKind kind)[] want)
    {
        var got = Scan(line);
        foreach (var w in want)
            Check(got.Contains(w), "[" + line + "] should have " + w.kind + " '" + w.text + "'; got " + Show(got));
    }

    static void Only(string line, params (string text, TokenKind kind)[] want)
    {
        var got = Scan(line);
        Check(got.SequenceEqual(want), "[" + line + "] should be " + Show(want.ToList()) + "; got " + Show(got));
    }

    static int Main(string[] args)
    {
        // comments and metacommands
        Only("' a comment", ("' a comment", Comment));
        Only("REM a comment", ("REM", Keyword), (" a comment", Comment));
        Only("rem", ("rem", Keyword));
        Only("'$INCLUDE: 'QB.BI'", ("'$INCLUDE: 'QB.BI'", Metacommand));
        Only("' $DYNAMIC", ("' $DYNAMIC", Metacommand));
        Only("REM $STATIC", ("REM", Keyword), (" $STATIC", Metacommand));
        Expect("PRINT x ' total", ("' total", Comment));
        Expect("IF a THEN REM skip", ("REM", Keyword), (" skip", Comment));
        Expect("PRINT REMARK", ("REMARK", Identifier));
        Expect("x = 1: REM done", ("REM", Keyword), (" done", Comment));

        // strings
        Expect("PRINT \"HELLO, 'WORLD'\"", ("PRINT", Keyword), ("\"HELLO, 'WORLD'\"", Str));
        Expect("PRINT \"unterminated", ("\"unterminated", Str));
        Expect("a$ = \"REM not a comment\"", ("\"REM not a comment\"", Str));

        // numbers
        Expect("x = 3.14", ("3.14", Number));
        Expect("x = .5", (".5", Number));
        Expect("x = 1E+10", ("1E+10", Number));
        Expect("x = 2.5D-3", ("2.5D-3", Number));
        Expect("x = &HFF + &O17", ("&HFF", Number), ("&O17", Number));
        Expect("x = &H7FFF&", ("&H7FFF&", Number));
        Expect("x% = 32767%", ("32767%", Number));
        Expect("x# = 1#", ("1#", Number));

        // keywords, functions, identifiers
        Expect("FOR i = 1 TO 10 STEP 2", ("FOR", Keyword), ("TO", Keyword), ("STEP", Keyword), ("i", Identifier));
        Expect("for i = 1 to 10", ("for", Keyword), ("to", Keyword));
        Expect("x$ = LEFT$(a$, 3) + MID$(b$, 2)", ("LEFT$", Function), ("MID$", Function), ("x$", Identifier), ("a$", Identifier));
        Expect("IF a AND NOT b OR c MOD 2 THEN", ("AND", Keyword), ("NOT", Keyword), ("MOD", Keyword));
        Expect("DIM a(10) AS INTEGER, b AS STRING * 20", ("AS", Keyword), ("INTEGER", Keyword), ("STRING", Keyword));
        Expect("k$ = INKEY$", ("INKEY$", Function));
        Expect("my.var = 1", ("my.var", Identifier));
        Expect("printer = 1", ("printer", Identifier));
        Expect("SCREEN 12: LINE (0, 0)-(639, 479), 4, BF", ("SCREEN", Function), ("LINE", Keyword), ("BF", Identifier));
        Expect("PRINT #1, x", ("#", Operator), ("1", Number));
        Expect("IF a <> b AND c >= d THEN", ("<>", Operator), (">=", Operator));

        // line numbers and labels
        Only("10 PRINT", ("10", Label), ("PRINT", Keyword));
        Expect("100 GOTO 10", ("100", Label), ("GOTO", Keyword), ("10", Number));
        Expect("Start: PRINT", ("Start:", Label));
        Expect("  Again:", ("Again:", Label));
        Expect("ErrHandler: RESUME NEXT", ("ErrHandler:", Label), ("RESUME", Keyword));
        Expect("CLS: PRINT", ("CLS", Keyword), (":", Operator));
        Expect("GOSUB Start", ("Start", Identifier));

        // DATA
        Expect("DATA 1, -2.5, \"a,b\", hello world", ("1", Number), ("-2.5", Number), ("\"a,b\"", Str), ("hello world", Str));
        Expect("DATA 1, 2: PRINT", ("PRINT", Keyword));
        Expect("DATA &HFF, REM", ("&HFF", Number), ("REM", Str));

        // sweep
        var folders = new List<string>();
        if (args.Length > 0) { folders.Add(Path.Combine(args[0], "tests")); folders.Add(Path.Combine(args[0], "templates")); }
        folders.AddRange(args.Skip(1));
        int files = 0, lines = 0;
        foreach (var folder in folders.Where(Directory.Exists))
            foreach (var f in Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
                                       .Where(p => p.EndsWith(".bas", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".bi", StringComparison.OrdinalIgnoreCase)))
            {
                files++;
                foreach (var line in File.ReadAllLines(f))
                {
                    lines++;
                    List<Token> toks;
                    try { toks = BasicScanner.ScanLine(line); }
                    catch (Exception e) { Check(false, f + ": exception on [" + line + "]: " + e.Message); continue; }
                    int end = 0;
                    foreach (var t in toks)
                    {
                        if (!(t.Start >= end && t.Length > 0 && t.Start + t.Length <= line.Length))
                        { Check(false, Path.GetFileName(f) + ": bad token " + t + " in [" + line + "]"); break; }
                        end = t.Start + t.Length;
                    }
                }
            }
        Check(files > 0, "found source files to sweep");
        Console.WriteLine($"swept {lines} lines in {files} files");
        Console.WriteLine($"{pass} passed, {fail} failed");
        return fail == 0 ? 0 : 1;
    }
}
