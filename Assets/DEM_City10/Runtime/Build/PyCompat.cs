// Diva Ex Machina - Python 相容工具（功能區自動排版 Layout 移植用）
// PyRandom：Python random.Random（MT19937，整數種子用 init_by_array），random()、getrandbits、choice、shuffle 跟 CPython 一樣。
// PyMath.Hypot / Dist：CPython 3.12+ 的 math.hypot、math.dist（vector_norm，比 sqrt(x² + y²) 準，結果會差最後一位），
//   Layout 拿距離來比大小，差一位就可能選到不同的位置，所以照抄。
// 純計算，不用 UnityEngine。
using System;
using System.Collections.Generic;

namespace DivaExMachina.City10
{
    public sealed class PyRandom
    {
        const int N = 624, M = 397;
        readonly uint[] mt = new uint[N];
        int mti = N + 1;

        public PyRandom(long seed)
        {
            ulong n = (ulong)Math.Abs(seed);
            var key = new List<uint>();
            if (n == 0) key.Add(0);
            while (n > 0) { key.Add((uint)(n & 0xffffffffUL)); n >>= 32; }
            InitByArray(key.ToArray());
        }

        void InitGenrand(uint s)
        {
            mt[0] = s;
            for (mti = 1; mti < N; mti++)
                mt[mti] = unchecked(1812433253u * (mt[mti - 1] ^ (mt[mti - 1] >> 30)) + (uint)mti);
        }

        void InitByArray(uint[] key)
        {
            InitGenrand(19650218u);
            int i = 1, j = 0;
            int k = N > key.Length ? N : key.Length;
            for (; k > 0; k--)
            {
                mt[i] = unchecked((mt[i] ^ ((mt[i - 1] ^ (mt[i - 1] >> 30)) * 1664525u)) + key[j] + (uint)j);
                i++; j++;
                if (i >= N) { mt[0] = mt[N - 1]; i = 1; }
                if (j >= key.Length) j = 0;
            }
            for (k = N - 1; k > 0; k--)
            {
                mt[i] = unchecked((mt[i] ^ ((mt[i - 1] ^ (mt[i - 1] >> 30)) * 1566083941u)) - (uint)i);
                i++;
                if (i >= N) { mt[0] = mt[N - 1]; i = 1; }
            }
            mt[0] = 0x80000000u;
        }

        public uint GenrandUint32()
        {
            uint y;
            if (mti >= N)
            {
                int kk;
                for (kk = 0; kk < N - M; kk++)
                {
                    y = (mt[kk] & 0x80000000u) | (mt[kk + 1] & 0x7fffffffu);
                    mt[kk] = mt[kk + M] ^ (y >> 1) ^ ((y & 1u) != 0 ? 0x9908b0dfu : 0u);
                }
                for (; kk < N - 1; kk++)
                {
                    y = (mt[kk] & 0x80000000u) | (mt[kk + 1] & 0x7fffffffu);
                    mt[kk] = mt[kk + (M - N)] ^ (y >> 1) ^ ((y & 1u) != 0 ? 0x9908b0dfu : 0u);
                }
                y = (mt[N - 1] & 0x80000000u) | (mt[0] & 0x7fffffffu);
                mt[N - 1] = mt[M - 1] ^ (y >> 1) ^ ((y & 1u) != 0 ? 0x9908b0dfu : 0u);
                mti = 0;
            }
            y = mt[mti++];
            y ^= y >> 11;
            y ^= (y << 7) & 0x9d2c5680u;
            y ^= (y << 15) & 0xefc60000u;
            y ^= y >> 18;
            return y;
        }

        /// <summary>random.random()：53 位元的 [0, 1)。</summary>
        public double Random()
        {
            uint a = GenrandUint32() >> 5, b = GenrandUint32() >> 6;
            return (a * 67108864.0 + b) * (1.0 / 9007199254740992.0);
        }

        /// <summary>getrandbits(k)，k ≤ 32。</summary>
        public uint GetRandBits(int k)
        {
            if (k <= 0 || k > 32) throw new ArgumentException("k 要在 1..32");
            return GenrandUint32() >> (32 - k);
        }

        /// <summary>_randbelow(n)：拒絕取樣。</summary>
        public int RandBelow(int n)
        {
            if (n <= 0) return 0;
            int k = 0;
            for (int v = n; v > 0; v >>= 1) k++;            // n.bit_length()
            uint r = GetRandBits(k);
            while (r >= (uint)n) r = GetRandBits(k);
            return (int)r;
        }

        public T Choice<T>(IList<T> seq) { return seq[RandBelow(seq.Count)]; }
        public char Choice(string s) { return s[RandBelow(s.Length)]; }

        public void Shuffle<T>(IList<T> x)
        {
            for (int i = x.Count - 1; i > 0; i--)
            {
                int j = RandBelow(i + 1);
                T t = x[i]; x[i] = x[j]; x[j] = t;
            }
        }
    }

    public static class PyMath
    {
        // 兩數相乘的精確低位（Veltkamp／Dekker），不靠 FMA，Unity 的各種執行環境都一樣
        static (double hi, double lo) Mul(double x, double y)
        {
            const double SPLIT = 134217729.0;                // 2^27 + 1
            double z = x * y;
            double t = SPLIT * x, xh = t - (t - x), xl = x - xh;
            t = SPLIT * y;
            double yh = t - (t - y), yl = y - yh;
            double zz = ((xh * yh - z) + xh * yl + xl * yh) + xl * yl;
            return (z, zz);
        }

        static (double hi, double lo) FastSum(double a, double b)
        {
            double x = a + b, z = x - a, y = b - z;
            return (x, y);
        }

        static int FrexpExp(double v)
        {
            long bits = BitConverter.DoubleToInt64Bits(v);
            int e = (int)((bits >> 52) & 0x7ff);
            return e - 1022;                                  // 只處理正規數（這裡的距離都是）
        }

        static double Ldexp1(int e) { return BitConverter.Int64BitsToDouble((long)(e + 1023) << 52); }

        /// <summary>CPython vector_norm。</summary>
        public static double Norm(params double[] vec)
        {
            int n = vec.Length;
            double max = 0;
            for (int i = 0; i < n; i++) { vec[i] = Math.Abs(vec[i]); if (vec[i] > max) max = vec[i]; }
            if (double.IsInfinity(max)) return max;
            if (max == 0.0 || n <= 1) return max;
            int maxE = FrexpExp(max);
            if (maxE < -1021) return Math.Sqrt(Sum2(vec));     // 次正規數：用不到
            double scale = Ldexp1(-maxE);
            double csum = 1.0, frac1 = 0.0, frac2 = 0.0;
            for (int i = 0; i < n; i++)
            {
                double x = vec[i] * scale;
                var pr = Mul(x, x);
                var sm = FastSum(csum, pr.hi);
                csum = sm.hi;
                frac1 += pr.lo;
                frac2 += sm.lo;
            }
            double h = Math.Sqrt(csum - 1.0 + (frac1 + frac2));
            var pr2 = Mul(-h, h);
            var sm2 = FastSum(csum, pr2.hi);
            csum = sm2.hi;
            frac1 += pr2.lo;
            frac2 += sm2.lo;
            double xx = csum - 1.0 + (frac1 + frac2);
            h += xx / (2.0 * h);
            return h / scale;
        }

        static double Sum2(double[] v) { double s = 0; foreach (var x in v) s += x * x; return s; }

        public static double Hypot(double x, double y) { return Norm(x, y); }
        public static double Dist(double ax, double ay, double bx, double by) { return Norm(ax - bx, ay - by); }

        /// <summary>Python 浮點數的 a // b（CPython float_floor_div 的算法，跟 Math.Floor(a / b) 在邊界上不一樣）。</summary>
        public static double FloorDiv(double vx, double wx)
        {
            double mod = vx % wx;
            double div = (vx - mod) / wx;
            if (mod != 0)
            {
                if ((wx < 0) != (mod < 0)) div -= 1.0;
            }
            double floordiv;
            if (div != 0)
            {
                floordiv = Math.Floor(div);
                if (div - floordiv > 0.5) floordiv += 1.0;
            }
            else floordiv = 0.0 * vx / wx;
            return floordiv;
        }

        /// <summary>Python round()：銀行家捨入。</summary>
        public static int Round(double v) { return (int)Math.Round(v, MidpointRounding.ToEven); }
    }
}
