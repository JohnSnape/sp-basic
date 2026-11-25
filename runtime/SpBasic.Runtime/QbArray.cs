using System;

namespace SpBasic.Runtime
{
    /// <summary>A QBasic array: any lower bound, up to three dimensions, element access by ref
    /// so BYREF parameters and TYPE fields work on elements in place.</summary>
    public sealed class QbArray<T>
    {
        readonly int[] lo;
        readonly int[] len;
        readonly T[] data;
        readonly Func<T> init;

        /// <summary>bounds = lo1, hi1 [, lo2, hi2 [, lo3, hi3]].</summary>
        public QbArray(Func<T> init, params int[] bounds)
        {
            int dims = bounds.Length / 2;
            lo = new int[dims];
            len = new int[dims];
            long total = 1;
            for (int d = 0; d < dims; d++)
            {
                lo[d] = bounds[2 * d];
                len[d] = bounds[2 * d + 1] - bounds[2 * d] + 1;
                if (len[d] <= 0) throw new QbError(9);
                total *= len[d];
            }
            if (total > int.MaxValue) throw new QbError(7);
            data = new T[total];
            this.init = init;
            if (init != null)
                for (int i = 0; i < data.Length; i++) data[i] = init();
        }

        int Off(int d, int i)
        {
            int k = i - lo[d];
            if ((uint)k >= (uint)len[d]) throw new QbError(9);
            return k;
        }

        public ref T this[int i]
        {
            get { if (lo.Length != 1) throw new QbError(9); return ref data[Off(0, i)]; }
        }

        public ref T this[int i, int j]
        {
            get { if (lo.Length != 2) throw new QbError(9); return ref data[Off(0, i) + len[0] * Off(1, j)]; }
        }

        public ref T this[int i, int j, int k]
        {
            get { if (lo.Length != 3) throw new QbError(9); return ref data[Off(0, i) + len[0] * (Off(1, j) + len[1] * Off(2, k))]; }
        }

        /// <summary>Four or more dimensions (QB allows up to 60).</summary>
        public ref T this[int i, int j, int k, params int[] more]
        {
            get
            {
                if (lo.Length != 3 + more.Length) throw new QbError(9);
                // first subscript varies fastest, as in QB
                long off = 0;
                for (int d = more.Length - 1; d >= 0; d--) off = off * len[3 + d] + Off(3 + d, more[d]);
                off = ((off * len[2] + Off(2, k)) * len[1] + Off(1, j)) * len[0] + Off(0, i);
                return ref data[off];
            }
        }

        /// <summary>ERASE of a static array: every element back to zero / empty.</summary>
        public void Clear()
        {
            for (int i = 0; i < data.Length; i++) data[i] = init != null ? init() : default;
        }

        public int LBound(int dim = 1) { if (dim < 1 || dim > lo.Length) throw new QbError(9); return lo[dim - 1]; }
        public int UBound(int dim = 1) { if (dim < 1 || dim > lo.Length) throw new QbError(9); return lo[dim - 1] + len[dim - 1] - 1; }

        /// <summary>For the debugger: the elements in order.</summary>
        public T[] Elements => data;

        /// <summary>The raw bytes of the elements from the given subscripts (null = the first
        /// element) to the end of the array, for graphics GET / PUT. Numeric element types only.</summary>
        public Span<byte> BytesFrom(int[] index)
        {
            if (System.Runtime.CompilerServices.RuntimeHelpers.IsReferenceOrContainsReferences<T>()) throw new QbError(13);
            int start = 0;
            if (index != null)
            {
                if (index.Length != lo.Length) throw new QbError(9);
                for (int d = lo.Length - 1; d >= 0; d--) start = start * len[d] + Off(d, index[d]); // first subscript fastest
            }
            if (start >= data.Length) return Span<byte>.Empty;
            int size = System.Runtime.CompilerServices.Unsafe.SizeOf<T>();
            return System.Runtime.InteropServices.MemoryMarshal.CreateSpan(
                ref System.Runtime.CompilerServices.Unsafe.As<T, byte>(ref data[start]), (data.Length - start) * size);
        }
    }

    public static partial class Qb
    {
        /// <summary>A dynamic array that may have been ERASEd: error 9 instead of a null reference.</summary>
        public static QbArray<T> A<T>(QbArray<T> a) => a ?? throw new QbError(9);
    }
}
