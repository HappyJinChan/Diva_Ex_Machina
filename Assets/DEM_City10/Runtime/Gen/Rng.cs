// Diva Ex Machina - 10 m 積木城市生成器（C# 移植）
// 對應 Python：DEM_Gen.py 的 Rng（PCG32 + FNV-1a fork）。同一個種子，兩邊抽出來的數字完全一樣。
// 這一層不用 UnityEngine，可以在 Unity 外面用 .NET 編譯、跟 Python 比對。
using System;
using System.Collections.Generic;
using System.Text;

namespace DivaExMachina.City10
{
    public sealed class Rng
    {
        const ulong PcgMult = 6364136223846793005UL;
        public readonly ulong Seed;
        public readonly ulong Stream;
        ulong state;
        readonly ulong inc;

        public Rng(ulong seed, ulong stream = 54)
        {
            Seed = seed;
            Stream = stream;
            state = 0;
            inc = (stream << 1) | 1UL;
            NextU32();
            state = unchecked(state + seed);
            NextU32();
        }

        public Rng(long seed) : this(unchecked((ulong)seed)) { }

        public static ulong Fnv1a64(string text)
        {
            ulong h = 0xCBF29CE484222325UL;
            foreach (byte b in Encoding.UTF8.GetBytes(text))
            {
                h ^= b;
                h = unchecked(h * 0x100000001B3UL);
            }
            return h;
        }

        public uint NextU32()
        {
            ulong old = state;
            state = unchecked(old * PcgMult + inc);
            uint xorshifted = (uint)(((old >> 18) ^ old) >> 27);
            int rot = (int)(old >> 59);
            return (xorshifted >> rot) | (xorshifted << ((-rot) & 31));
        }

        /// <summary>子亂數：種子只由「父種子 + 名稱」決定，跟父亂數抽了幾次無關。</summary>
        public Rng Fork(string name)
        {
            return new Rng(Fnv1a64(Seed.ToString() + ":" + Stream.ToString() + ":" + name), Stream);
        }

        /// <summary>[0, n) 的整數，沒有偏差（拒絕取樣）。</summary>
        public int Below(int n)
        {
            if (n <= 0) throw new ArgumentException("n 要大於 0");
            uint threshold = (uint)((4294967296UL - (ulong)n) % (ulong)n);
            while (true)
            {
                uint r = NextU32();
                if (r >= threshold) return (int)(r % (uint)n);
            }
        }

        /// <summary>[lo, hi] 的整數（兩端都包含）。</summary>
        public int Range(int lo, int hi) { return lo + Below(hi - lo + 1); }

        public double Unit() { return NextU32() / 4294967296.0; }

        public bool Chance(double p) { return Unit() < p; }

        public T Choice<T>(IList<T> seq) { return seq[Below(seq.Count)]; }

        public T Weighted<T>(IList<(T item, int w)> pairs)
        {
            int total = 0;
            foreach (var p in pairs) total += p.w;
            int r = Below(total);
            foreach (var p in pairs)
            {
                if (r < p.w) return p.item;
                r -= p.w;
            }
            throw new InvalidOperationException();
        }

        /// <summary>Fisher-Yates，原地打亂，從尾巴往前（跟 Python 版一樣）。</summary>
        public List<T> Shuffle<T>(List<T> seq)
        {
            for (int i = seq.Count - 1; i > 0; i--)
            {
                int j = Below(i + 1);
                T t = seq[i]; seq[i] = seq[j]; seq[j] = t;
            }
            return seq;
        }
    }

    /// <summary>Python 整數運算的對應：// 和 % 往負無限大取整，C# 的 / 和 % 是往零取整，負數時不一樣。</summary>
    public static class Py
    {
        public static int Div(int a, int b)
        {
            int q = a / b;
            if ((a % b != 0) && ((a < 0) != (b < 0))) q--;
            return q;
        }

        public static int Mod(int a, int b)
        {
            int m = a % b;
            if (m != 0 && ((m < 0) != (b < 0))) m += b;
            return m;
        }

        /// <summary>Python 的 range(start, stop, step)。</summary>
        public static IEnumerable<int> Range(int start, int stop, int step = 1)
        {
            if (step > 0) for (int i = start; i < stop; i += step) yield return i;
            else for (int i = start; i > stop; i += step) yield return i;
        }

        public static List<int> RangeList(int start, int stop, int step = 1)
        {
            return new List<int>(Range(start, stop, step));
        }
    }

    /// <summary>四個整數：矩形 (x0, y0, x1, y1)，或四個角的切角 (西南, 東南, 東北, 西北)。值相等就相等。</summary>
    [Serializable]
    public struct I4 : IEquatable<I4>
    {
        public int A, B, C, D;
        public I4(int a, int b, int c, int d) { A = a; B = b; C = c; D = d; }
        public int X0 => A;
        public int Y0 => B;
        public int X1 => C;
        public int Y1 => D;
        public int W => C - A;
        public int H => D - B;
        public int this[int i]
        {
            get { switch (i) { case 0: return A; case 1: return B; case 2: return C; case 3: return D; } throw new IndexOutOfRangeException(); }
        }
        public int Max() { return Math.Max(Math.Max(A, B), Math.Max(C, D)); }
        public bool Equals(I4 o) { return A == o.A && B == o.B && C == o.C && D == o.D; }
        public override bool Equals(object o) { return o is I4 q && Equals(q); }
        public override int GetHashCode() { return ((A * 397 ^ B) * 397 ^ C) * 397 ^ D; }
        public static bool operator ==(I4 a, I4 b) { return a.Equals(b); }
        public static bool operator !=(I4 a, I4 b) { return !a.Equals(b); }
        public override string ToString() { return $"({A}, {B}, {C}, {D})"; }
        public static readonly I4 Zero = new I4(0, 0, 0, 0);
    }
}
