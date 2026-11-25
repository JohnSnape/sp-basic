// Binary layout of QBasic values for RANDOM/BINARY GET and PUT and for MKI$/CVI and friends:
// INTEGER 2 bytes, LONG 4, SINGLE 4 (IEEE), DOUBLE 8, all little-endian; STRING * n is n bytes;
// TYPE records are their elements in order with no padding, as in QB.
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;

namespace SpBasic.Runtime
{
    /// <summary>Marks a TYPE element declared AS STRING * n.</summary>
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class QbFixedAttribute : Attribute
    {
        public readonly int Length;
        public QbFixedAttribute(int length) { Length = length; }
    }

    public static class QbBinary
    {
        static readonly Dictionary<Type, FieldInfo[]> layouts = new Dictionary<Type, FieldInfo[]>();

        static FieldInfo[] Layout(Type t)
        {
            lock (layouts)
            {
                if (layouts.TryGetValue(t, out var f)) return f;
                var list = new List<FieldInfo>(t.GetFields(BindingFlags.Public | BindingFlags.Instance));
                list.Sort((a, b) => a.MetadataToken.CompareTo(b.MetadataToken)); // declaration order
                f = list.ToArray();
                layouts[t] = f;
                return f;
            }
        }

        static int FixedOf(FieldInfo f) => f.GetCustomAttribute<QbFixedAttribute>()?.Length ?? 0;

        /// <summary>Bytes a value occupies. Variable-length strings: their length in BINARY files,
        /// 2-byte length + text in RANDOM files (QB's layout).</summary>
        public static int Size(object v, Type t, int fixedLen, bool random)
        {
            if (t == typeof(short)) return 2;
            if (t == typeof(int)) return 4;
            if (t == typeof(float)) return 4;
            if (t == typeof(double)) return 8;
            if (t == typeof(string))
            {
                if (fixedLen > 0) return fixedLen;
                int len = ((string)v ?? "").Length;
                return random ? 2 + len : len;
            }
            int total = 0;
            foreach (var f in Layout(t)) total += Size(f.GetValue(v), f.FieldType, FixedOf(f), random);
            return total;
        }

        public static byte[] Write(object v, Type t, int fixedLen, bool random)
        {
            var o = new List<byte>();
            WriteTo(o, v, t, fixedLen, random);
            return o.ToArray();
        }

        static void WriteTo(List<byte> o, object v, Type t, int fixedLen, bool random)
        {
            if (t == typeof(short)) { o.AddRange(BitConverter.GetBytes((short)v)); return; }
            if (t == typeof(int)) { o.AddRange(BitConverter.GetBytes((int)v)); return; }
            if (t == typeof(float)) { o.AddRange(BitConverter.GetBytes((float)v)); return; }
            if (t == typeof(double)) { o.AddRange(BitConverter.GetBytes((double)v)); return; }
            if (t == typeof(string))
            {
                string s = (string)v ?? "";
                if (fixedLen > 0) s = Qb.Fix(s, fixedLen);
                else if (random) o.AddRange(BitConverter.GetBytes((short)s.Length));
                o.AddRange(Encoding.Latin1.GetBytes(s));
                return;
            }
            foreach (var f in Layout(t)) WriteTo(o, f.GetValue(v), f.FieldType, FixedOf(f), random);
        }

        /// <summary>Read a value from b at position at. current gives a variable-length string's
        /// length in BINARY files (GET fills the string as it stands).</summary>
        public static object Read(Type t, byte[] b, ref int at, int fixedLen, bool random, object current)
        {
            if (t == typeof(short)) { var r = BitConverter.ToInt16(b, at); at += 2; return r; }
            if (t == typeof(int)) { var r = BitConverter.ToInt32(b, at); at += 4; return r; }
            if (t == typeof(float)) { var r = BitConverter.ToSingle(b, at); at += 4; return r; }
            if (t == typeof(double)) { var r = BitConverter.ToDouble(b, at); at += 8; return r; }
            if (t == typeof(string))
            {
                int len;
                if (fixedLen > 0) len = fixedLen;
                else if (random)
                {
                    len = BitConverter.ToInt16(b, at); at += 2;
                    if (len < 0 || at + len > b.Length) throw new QbError(59);
                }
                else len = ((string)current ?? "").Length;
                string s = Encoding.Latin1.GetString(b, at, len);
                at += len;
                return s;
            }
            object rec = current ?? Activator.CreateInstance(t);
            foreach (var f in Layout(t))
                f.SetValue(rec, Read(f.FieldType, b, ref at, FixedOf(f), random, f.GetValue(rec)));
            return rec;
        }
    }

    public static partial class Qb
    {
        // ---------- MKI$ / CVI and friends ----------

        public static string Mki(short v) => Encoding.Latin1.GetString(BitConverter.GetBytes(v));
        public static string Mkl(int v) => Encoding.Latin1.GetString(BitConverter.GetBytes(v));
        public static string Mks(float v) => Encoding.Latin1.GetString(BitConverter.GetBytes(v));
        public static string Mkd(double v) => Encoding.Latin1.GetString(BitConverter.GetBytes(v));

        static byte[] Need(string s, int n)
        {
            if (s.Length < n) throw new QbError(5);
            return Encoding.Latin1.GetBytes(s.Substring(0, n));
        }

        public static short Cvi(string s) => BitConverter.ToInt16(Need(s, 2), 0);
        public static int Cvl(string s) => BitConverter.ToInt32(Need(s, 4), 0);
        public static float Cvs(string s) => BitConverter.ToSingle(Need(s, 4), 0);
        public static double Cvd(string s) => BitConverter.ToDouble(Need(s, 8), 0);

        // ---------- DEF SEG / PEEK / POKE: a 1 MB memory image of the PC ----------
        // Nothing is mapped to the screen yet (spike 3 maps B800/A000); reads of unwritten
        // memory give 0, so keyboard-flag PEEKs (0:417) read "no keys held".

        static readonly byte[] memory = new byte[0x100000];
        static int segment;

        public static void DefSeg() => segment = 0x1234; // QB's default data segment: any value of our own
        public static void DefSeg(double seg) => segment = CLng(seg) & 0xFFFF;

        static int Linear(double offset)
        {
            long off = CLng(offset);
            if (off < -32768 || off > 65535) throw new QbError(5);
            return (int)(((long)segment * 16 + (off & 0xFFFF)) & 0xFFFFF);
        }

        // ---------- arrays as memory: VARSEG / VARPTR, so DEF SEG + BLOAD / PEEK / POKE reach them ----------
        // Each array asked about gets a range of made-up segments (from 6000h up), laid out so that
        // its first element is at offset 0, as a QB dynamic array is.

        delegate Span<byte> ByteSource();
        sealed class ArrayBlock { public object Array; public int Seg; public int Size; public ByteSource Bytes; }
        static readonly List<ArrayBlock> arrayBlocks = new List<ArrayBlock>();
        static int nextArraySeg = 0x6000;

        static ArrayBlock Block<T>(QbArray<T> a) where T : unmanaged
        {
            foreach (var b in arrayBlocks) if (ReferenceEquals(b.Array, a)) return b;
            int size = a.BytesFrom(null).Length;
            var blk = new ArrayBlock { Array = a, Seg = nextArraySeg, Size = size, Bytes = () => a.BytesFrom(null) };
            nextArraySeg += (size + 15) / 16 + 1;
            arrayBlocks.Add(blk);
            return blk;
        }

        static int ElementOffset<T>(QbArray<T> a, int[] index) where T : unmanaged =>
            a.BytesFrom(null).Length - a.BytesFrom(index).Length;

        public static int VarSeg<T>(QbArray<T> a, int[] index) where T : unmanaged
        {
            var blk = Block(a);
            return blk.Seg + ElementOffset(a, index) / 16;
        }

        public static int VarPtr<T>(QbArray<T> a, int[] index) where T : unmanaged
        {
            Block(a);
            return ElementOffset(a, index) % 16;
        }

        /// <summary>One byte of memory at DEF SEG:offset: an array, the screen or the memory image.</summary>
        static bool ArrayByte(long seg, long off, out ArrayBlock blk, out int at)
        {
            long lin = seg * 16 + off;
            foreach (var b in arrayBlocks)
            {
                long start = (long)b.Seg * 16;
                if (lin >= start && lin < start + b.Size) { blk = b; at = (int)(lin - start); return true; }
            }
            blk = null; at = 0;
            return false;
        }

        static byte PeekAt(long seg, long off)
        {
            if (ArrayByte(seg, off, out var blk, out int i)) return blk.Bytes()[i];
            int at = (int)((seg * 16 + (off & 0xFFFF)) & 0xFFFFF);
            return Scr.TryPeek(at, out byte v) ? v : memory[at];
        }

        static void PokeAt(long seg, long off, byte v)
        {
            if (ArrayByte(seg, off, out var blk, out int i)) { blk.Bytes()[i] = v; return; }
            int at = (int)((seg * 16 + (off & 0xFFFF)) & 0xFFFFF);
            if (!Scr.TryPoke(at, v)) memory[at] = v;
        }

        static long Off(double offset)
        {
            long off = CLng(offset);
            if (off < -32768 || off > 65535) throw new QbError(5);
            return off & 0xFFFF;
        }

        public static short Peek(double offset) => PeekAt(segment, Off(offset));

        public static void Poke(double offset, double value) =>
            PokeAt(segment, Off(offset), (byte)(CLng(value) & 255));   // QB stores the low byte

        /// <summary>BLOAD file$ [, offset]: a BSAVE file (7-byte header FD seg off len) into memory.</summary>
        public static void BLoad(string path, double offset)
        {
            byte[] f;
            try { f = System.IO.File.ReadAllBytes(path); }
            catch (System.IO.FileNotFoundException) { throw new QbError(53); }
            catch (System.IO.DirectoryNotFoundException) { throw new QbError(76); }
            if (f.Length < 7 || f[0] != 0xFD) throw new QbError(5);
            int hSeg = f[1] | f[2] << 8, hOff = f[3] | f[4] << 8, len = f[5] | f[6] << 8;
            len = Math.Min(len, f.Length - 7);
            long seg = double.IsNaN(offset) ? hSeg : segment;
            long off = double.IsNaN(offset) ? hOff : Off(offset);
            for (int i = 0; i < len; i++) PokeAt(seg, off + i, f[7 + i]);
            Scr.Version++;
        }

        /// <summary>BSAVE file$, offset, length</summary>
        public static void BSave(string path, double offset, double length)
        {
            long off = Off(offset);
            int len = CLng(length);
            if (len < 0 || len > 65535) throw new QbError(5);
            var f = new byte[7 + len];
            f[0] = 0xFD; f[1] = (byte)segment; f[2] = (byte)(segment >> 8);
            f[3] = (byte)off; f[4] = (byte)(off >> 8); f[5] = (byte)len; f[6] = (byte)(len >> 8);
            for (int i = 0; i < len; i++) f[7 + i] = PeekAt(segment, off + i);
            try { System.IO.File.WriteAllBytes(path, f); }
            catch (System.IO.DirectoryNotFoundException) { throw new QbError(76); }
            catch (UnauthorizedAccessException) { throw new QbError(75); }
        }

        // ---------- DOS commands ----------

        static T FileOp<T>(Func<T> op)
        {
            try { return op(); }
            catch (System.IO.FileNotFoundException) { throw new QbError(53); }
            catch (System.IO.DirectoryNotFoundException) { throw new QbError(76); }
            catch (UnauthorizedAccessException) { throw new QbError(75); }
            catch (System.IO.IOException) { throw new QbError(75); }
            catch (ArgumentException) { throw new QbError(64); }
        }

        public static void ChDir(string path) => FileOp(() => { System.IO.Directory.SetCurrentDirectory(path); return 0; });
        public static void MkDir(string path) => FileOp(() =>
        {
            if (System.IO.Directory.Exists(path) || System.IO.File.Exists(path)) throw new QbError(75);
            System.IO.Directory.CreateDirectory(path); return 0;
        });
        public static void RmDir(string path) => FileOp(() => { System.IO.Directory.Delete(path); return 0; });

        public static void Name(string from, string to) => FileOp(() =>
        {
            if (!System.IO.File.Exists(from) && !System.IO.Directory.Exists(from)) throw new QbError(53);
            if (System.IO.File.Exists(to) || System.IO.Directory.Exists(to)) throw new QbError(58);
            if (System.IO.Directory.Exists(from)) System.IO.Directory.Move(from, to);
            else System.IO.File.Move(from, to);
            return 0;
        });

        /// <summary>SHELL [command]: runs it through cmd.exe in this console and waits.</summary>
        public static void Shell(string command)
        {
            Screen.Flush();
            var psi = new System.Diagnostics.ProcessStartInfo("cmd.exe", command.Length > 0 ? "/c " + command : "")
            { UseShellExecute = false };
            try { using (var p = System.Diagnostics.Process.Start(psi)) p.WaitForExit(); }
            catch (System.ComponentModel.Win32Exception) { throw new QbError(53); }
        }

        public static void Shell() => Shell("");

        // ---------- things SP Basic can't do yet ----------

        /// <summary>A statement compiled with --stubs: QB's error 73, "Advanced feature unavailable".</summary>
        public static void Unsupported(string what, string why)
        {
            throw new QbError(73, what + " " + why);
        }

        public static float UnsupportedNum(string what, string why) { Unsupported(what, why); return 0; }
        public static string UnsupportedStr(string what, string why) { Unsupported(what, why); return ""; }

        /// <summary>RUN with no arguments: start the program again.</summary>
        public static void Restart() => throw new QbRestart();
    }

    public sealed class QbRestart : Exception { }

    /// <summary>RESUME line from an error handler running inside a SUB: unwinds to the module,
    /// which continues at that line (Id is the module's dispatch number for it).</summary>
    public sealed class QbResumeAt : Exception
    {
        public readonly int Id;
        public readonly bool Goto;   // GOTO out of the handler: QB stays in handler mode
        public QbResumeAt(int id, bool isGoto = false) { Id = id; Goto = isGoto; }
    }
}
