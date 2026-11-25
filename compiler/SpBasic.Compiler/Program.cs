using System;
using System.IO;

namespace SpBasic.Compiler
{
    /// <summary>spbasic PROG.BAS OUTDIR [--stubs]: writes OUTDIR\PROG.cs. Errors go to stderr in the
    /// "file(line,col): error SB0001: message" form that Visual Studio understands.
    /// --no-checks: INTEGER and LONG arithmetic wraps around instead of raising Overflow, as
    /// programs compiled with QuickBASIC's BC (without /D) behaved. Array bounds stay checked.
    /// --stubs: statements that aren't implemented yet (graphics, sound) compile to a run-time
    /// "not supported yet" error instead of stopping the compile (used to survey test programs).</summary>
    static class Driver
    {
        public static bool Stubs;
        /// <summary>--no-checks: INTEGER/LONG arithmetic wraps instead of raising Overflow (BC without /D).</summary>
        public static bool NoChecks;

        static int Main(string[] args)
        {
            var rest = new System.Collections.Generic.List<string>();
            foreach (var a in args)
            {
                if (a == "--stubs") Stubs = true;
                else if (a == "--no-checks") NoChecks = true;
                else rest.Add(a);
            }
            if (rest.Count < 2)
            {
                Console.Error.WriteLine("usage: spbasic PROGRAM.BAS OUTPUT-FOLDER [--stubs] [--no-checks]");
                return 2;
            }
            string src = Path.GetFullPath(rest[0]);
            string outDir = Path.GetFullPath(rest[1]);
            if (!File.Exists(src))
            {
                Console.Error.WriteLine(src + ": error SB0002: file not found");
                return 1;
            }
            string name = Path.GetFileNameWithoutExtension(src);
            Lexer lexer = null;
            try
            {
                lexer = new Lexer(src);
                var prog = new Parser(lexer, src, name).ParseProgram();
                string cs = new Emitter(prog).Emit();
                Directory.CreateDirectory(outDir);
                File.WriteAllText(Path.Combine(outDir, name + ".cs"), cs);
                return 0;
            }
            catch (CompileError e)
            {
                string file = src;
                int line = Math.Max(e.Line, 1);
                if (lexer != null && e.Line >= 1 && e.Line <= lexer.Origins.Count)
                    (file, line) = lexer.Origins[e.Line - 1];
                Console.Error.WriteLine(file + "(" + line + "," + (e.Col + 1) + "): error SB0001: " + e.Message);
                return 1;
            }
        }
    }
}
