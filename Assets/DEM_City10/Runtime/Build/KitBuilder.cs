// Diva Ex Machina - 積木擺放工具（對應 Python：DEM_BuildingKit.py 的 Builder）
// 不建 GameObject，只輸出「網格名稱 + 位置／旋轉／縮放 + 材質覆寫」清單，合併網格在編輯器那一層做。
// 座標沿用 Blender（Z 上，牆身往 +Y），跟 Python 完全一樣，比對才方便。換成 Unity 座標只在合併網格最後一步。
using System;
using System.Collections.Generic;
using System.Linq;

namespace DivaExMachina.City10
{
    public struct V2
    {
        public double X, Y;
        public V2(double x, double y) { X = x; Y = y; }
        public static V2 operator +(V2 a, V2 b) => new V2(a.X + b.X, a.Y + b.Y);
        public static V2 operator -(V2 a, V2 b) => new V2(a.X - b.X, a.Y - b.Y);
        public static V2 operator -(V2 a) => new V2(-a.X, -a.Y);
        public static V2 operator *(V2 a, double k) => new V2(a.X * k, a.Y * k);
        public static V2 operator /(V2 a, double k) => new V2(a.X / k, a.Y / k);
        public double Length => Math.Sqrt(X * X + Y * Y);
        public V2 Normalized() { double l = Length; return l > 0 ? new V2(X / l, Y / l) : this; }
        public double Dot(V2 o) => X * o.X + Y * o.Y;
        public static implicit operator V2((double x, double y) t) => new V2(t.x, t.y);
        public static implicit operator V2((int x, int y) t) => new V2(t.x, t.y);
    }

    public struct V3
    {
        public double X, Y, Z;
        public V3(double x, double y, double z) { X = x; Y = y; Z = z; }
        public static V3 operator +(V3 a, V3 b) => new V3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static V3 operator -(V3 a, V3 b) => new V3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static V3 operator -(V3 a) => new V3(-a.X, -a.Y, -a.Z);
        public static V3 operator *(V3 a, double k) => new V3(a.X * k, a.Y * k, a.Z * k);
        public static V3 operator /(V3 a, double k) => new V3(a.X / k, a.Y / k, a.Z / k);
        public double Length => Math.Sqrt(X * X + Y * Y + Z * Z);
        public V3 Normalized() { double l = Length; return l > 0 ? this / l : this; }
        public V3 Cross(V3 o) => new V3(Y * o.Z - Z * o.Y, Z * o.X - X * o.Z, X * o.Y - Y * o.X);
    }

    /// <summary>一件積木。M 是 3 × 4 矩陣（Blender 座標，列優先），含建築原點的位移。</summary>
    public class Piece
    {
        public string Mesh;
        public double Lx, Ly, Lz;                  // 位置
        public double RotZ;                        // 度（put 用）
        public bool Flip;                          // 先繞 Y 轉 180°
        public double[] Basis;                     // put_basis 用：3 × 3（行 = X、Y、Z 軸），null = 用 RotZ／Flip
        public double Sx = 1, Sy = 1, Sz = 1;
        public Dictionary<string, string> Override; // 材質槽 → 換成的材質（只留這個網格真的有的槽）

        public double[] Matrix()
        {
            double[,] R = new double[3, 3];
            if (Basis != null)
            {
                for (int c = 0; c < 3; c++) for (int r = 0; r < 3; r++) R[r, c] = Basis[c * 3 + r];
            }
            else
            {
                double t = RotZ * Math.PI / 180.0, c = Math.Cos(t), s = Math.Sin(t);
                double fy = Flip ? -1 : 1;                 // Ry(π)：x、z 反向
                R[0, 0] = c * fy; R[0, 1] = -s; R[0, 2] = 0;
                R[1, 0] = s * fy; R[1, 1] = c; R[1, 2] = 0;
                R[2, 0] = 0; R[2, 1] = 0; R[2, 2] = fy;
                if (Flip)
                {
                    double sp = Math.Sin(Math.PI);         // Blender 的 sin(π) 不是 0，照樣算進去
                    R[0, 2] = c * sp; R[1, 2] = s * sp; R[2, 0] = -sp;
                }
            }
            var m = new double[12];
            double[] S = { Sx, Sy, Sz };
            for (int r = 0; r < 3; r++)
                for (int c = 0; c < 3; c++) m[r * 4 + c] = R[r, c] * S[c];
            m[3] = Lx; m[7] = Ly; m[11] = Lz;
            return m;
        }
    }

    /// <summary>積木庫：網格名稱 → 材質槽、頂點。KitBuilder 用它判斷材質覆寫與柱頭蓋的阻擋。</summary>
    public interface IKit
    {
        bool Has(string mesh);
        IList<string> Slots(string mesh);
        IList<float> Verts(string mesh);          // x0, y0, z0, x1, ...
        double[] Size(string mesh);               // 道具的標稱尺寸（PR- 才有；線性道具一段的長度用 [0]）
        (double[] mn, double[] mx) Bounds(string mesh);   // 網格包圍盒（Blender 座標）
    }

    public class KitBuilder
    {
        public const double T = 0.2;
        public const double SLAB = 0.2;
        public const double BLW = 0.9;
        public const double EPS = 1e-6;
        public static readonly double D14 = 10.0 * Math.Sqrt(2);
        public static readonly (double t, string suf)[] WALL_THICK = { (0.2, ""), (0.5, "-T05"), (1.0, "-T10") };
        public static readonly Dictionary<string, (int seg, int h)> DOOR_INFO = new Dictionary<string, (int, int)>
        {
            { "W-10-DR", (1, 10) }, { "W-14-DR", (1, 10) }, { "W-10-PD", (1, 10) }, { "W-10-H5-PD", (1, 5) },
            { "W-HD-20", (2, 20) }, { "W-HD-28", (2, 20) }, { "W-HD-40", (4, 40) }, { "W-HD-57", (4, 40) },
        };
        static readonly (string name, int[] local)[] SQ_VARIANTS =
        {
            ("F-SQ", new int[0]), ("F-SQ-E1", new[] { 0 }), ("F-SQ-E2C", new[] { 0, 3 }), ("F-SQ-E2P", new[] { 0, 2 }),
            ("F-SQ-E3", new[] { 3, 0, 1 }), ("F-SQ-E4", new[] { 0, 1, 2, 3 }),
        };
        public static readonly (int x, int y)[] PIV = { (0, 0), (10, 0), (10, 10), (0, 10) };
        static readonly Dictionary<string, double> HALF = new Dictionary<string, double> { { "P", 0.15 }, { "PL", 0.5 }, { "PX", 1.5 } };

        public readonly string Name;
        public readonly double Ox, Oy;
        public readonly IKit Kit;
        public double Tw;
        public string Suf;
        public readonly List<Piece> Pieces = new List<Piece>();
        public int Count => Pieces.Count;

        // 柱頂 (x, y, z) → 柱系列（照放進來的順序，跟 Python 的 dict 一樣）
        readonly List<(double x, double y, double z)> ptopKeys = new List<(double, double, double)>();
        readonly Dictionary<(double, double, double), string> ptops = new Dictionary<(double, double, double), string>();
        readonly Dictionary<(double, double, double), (Piece, V2)> railStart = new Dictionary<(double, double, double), (Piece, V2)>();
        readonly Dictionary<(double, double, double), (Piece, V2)> railEnd = new Dictionary<(double, double, double), (Piece, V2)>();
        readonly List<(V2 a, V2 e, V2 d, double z0, double z1, double t)> wallEdges = new List<(V2, V2, V2, double, double, double)>();

        public KitBuilder(string name, double ox, double oy, IKit kit, double wall = T)
        {
            Name = name; Ox = ox; Oy = oy; Kit = kit;
            SetWall(wall);
        }

        public static string TName(string name, string suf)
        {
            if (string.IsNullOrEmpty(suf)) return name;
            int i = name.IndexOf('_');
            return i < 0 ? name + suf : name.Substring(0, i) + suf + name.Substring(i);
        }

        public void SetWall(double t)
        {
            foreach (var (w, s) in WALL_THICK) if (Math.Abs(w - t) < 1e-9) { Tw = w; Suf = s; return; }
            throw new ArgumentException("牆厚只有 0.2 / 0.5 / 1.0");
        }

        public string W(string name)
        {
            foreach (var (_, sf) in WALL_THICK) if (sf.Length > 0 && name.Contains(sf)) return name;
            return TName(name, Suf);
        }

        static double R3(double v) { return Math.Round(v, 3, MidpointRounding.ToEven); }

        Dictionary<string, string> Eff(string mesh, Dictionary<string, string> ov)
        {
            if (ov == null) return null;
            Dictionary<string, string> d = null;
            foreach (var s in Kit.Slots(mesh))
                if (ov.TryGetValue(s, out var to)) { d = d ?? new Dictionary<string, string>(); d[s] = to; }
            return d;
        }

        void Check(string mesh)
        {
            if (!Kit.Has(mesh)) throw new KeyError(mesh);
        }

        public class KeyError : Exception { public KeyError(string m) : base("積木庫沒有網格 " + m) { } }

        // ---- 基本放置 -----------------------------------------------------------
        public Piece Put(string mesh, double x, double y, double z, double rot = 0.0, Dictionary<string, string> ov = null, bool flip = false)
        {
            Check(mesh);
            var p = new Piece { Mesh = mesh, Lx = Ox + x, Ly = Oy + y, Lz = z, RotZ = rot, Flip = flip, Override = Eff(mesh, ov) };
            Pieces.Add(p);
            return p;
        }

        /// <summary>任意方向擺放：板塊的區域 X 軸對到 X，Y 軸對到 Y（Z = X × Y）。</summary>
        public Piece PutBasis(string mesh, V3 origin, V3 X, V3 Y, Dictionary<string, string> ov = null)
        {
            Check(mesh);
            X = X.Normalized(); Y = Y.Normalized();
            var Z = X.Cross(Y);
            var p = new Piece
            {
                Mesh = mesh, Lx = Ox + origin.X, Ly = Oy + origin.Y, Lz = origin.Z,
                Basis = new[] { X.X, X.Y, X.Z, Y.X, Y.Y, Y.Z, Z.X, Z.Y, Z.Z }, Override = Eff(mesh, ov),
            };
            Pieces.Add(p);
            return p;
        }

        /// <summary>沿任意直線疊 10 m 長的棒狀積木（鋼索、拉桿、斜柱）。總長平均分段，每段沿長向縮放到剛好接上。</summary>
        public void RodLine(V3 P0, V3 P1, string mesh = "RD-10", Dictionary<string, string> ov = null, double step = 10.0)
        {
            var d = P1 - P0;
            double L = d.Length;
            var Z = d.Normalized();
            var X = Z.Cross(new V3(0, 0, 1));
            if (X.Length < 1e-6) X = new V3(1, 0, 0);
            X = X.Normalized();
            var Y = Z.Cross(X);
            int n = Math.Max(1, (int)Math.Ceiling(L / step - 1e-6));
            double seg = L / n;
            for (int i = 0; i < n; i++)
                PutBasis(mesh, P0 + Z * (seg * i), X, Y, ov).Sz = seg / step;
        }

        /// <summary>整格板塊：(cx, cy) 是格子最小角，k = 旋轉 90° 的次數。</summary>
        public Piece Cell(string mesh, double cx, double cy, double z, int k, Dictionary<string, string> ov = null)
        {
            var (px, py) = PIV[Py.Mod(k, 4)];
            return Put(mesh, cx + px, cy + py, z, 90 * Py.Mod(k, 4), ov);
        }

        static (V2 a, V2 step, int n, bool diag, double rot) EdgeOf(V2 A, V2 B)
        {
            var d = B - A;
            bool diag = Math.Abs(d.X) > EPS && Math.Abs(d.Y) > EPS;
            double seg = diag ? D14 : 10.0;
            int n = Math.Max(1, (int)Math.Round(d.Length / seg, MidpointRounding.ToEven));
            return (A, d / n, n, diag, Math.Atan2(d.Y, d.X) * 180.0 / Math.PI);
        }

        static string StripThick(string prefix)
        {
            foreach (var (_, sf) in WALL_THICK)
                if (sf.Length > 0 && prefix.EndsWith(sf)) prefix = prefix.Substring(0, prefix.Length - sf.Length);
            return prefix;
        }

        public static readonly Dictionary<string, string> GlassOv = new Dictionary<string, string> { { "Ext", "Glass" } };
        public static readonly Dictionary<string, string> RoofOv = new Dictionary<string, string> { { "Floor", "Roof" } };

        /// <summary>沿 A→B 放外牆（建築在左手邊），從 z0 疊到 z0 + H。</summary>
        public Dictionary<int, int> Walls(V2 A, V2 B, double z0, double H, bool glass = false, IList<(int seg, string name)> doors = null,
                                          string mat = null, string panel = null)
        {
            var e = EdgeOf(A, B);
            wallEdges.Add((e.a, e.a + e.step * e.n, e.step.Normalized(), z0, z0 + H, Tw));
            string tag = e.diag ? "14" : "10";
            var ov = glass ? GlassOv : (mat != null ? new Dictionary<string, string> { { "Ext", mat } } : null);
            var covered = new Dictionary<int, int>();
            if (doors != null)
                foreach (var (i0, dname) in doors)
                {
                    string prefix = StripThick(dname.Split('_')[0]);
                    var (nseg, hd) = DOOR_INFO[prefix];
                    var p = e.a + e.step * i0;
                    Put(W(dname), p.X, p.Y, z0, e.rot);
                    for (int j = 0; j < nseg; j++) covered[i0 + j] = hd;
                }
            for (int i = 0; i < e.n; i++)
            {
                var p = e.a + e.step * i;
                double z = z0 + (covered.TryGetValue(i, out int cv) ? cv : 0);
                double top = z0 + H;
                while (top - z >= 10 - EPS)
                {
                    Put(W(panel != null && !e.diag ? panel : "W-" + tag), p.X, p.Y, z, e.rot, ov);
                    z += 10;
                }
                if (top - z >= 5 - EPS) Put(W("W-" + tag + "-H5"), p.X, p.Y, z, e.rot, ov);
            }
            return covered;
        }

        public void OutlineWalls(IList<V2> pts, double z0, double H, bool glass = false, Dictionary<int, List<(int, string)>> doors = null, string mat = null)
        {
            for (int i = 0; i < pts.Count; i++)
            {
                List<(int, string)> d = null;
                if (doors != null) doors.TryGetValue(i, out d);
                Walls(pts[i], pts[(i + 1) % pts.Count], z0, H, glass, d, mat);
            }
        }

        /// <summary>欄杆（身在 A→B 的左手邊），90° 轉角自動接好。</summary>
        public void Rails(V2 A, V2 B, double z)
        {
            var e = EdgeOf(A, B);
            var objs = new List<Piece>();
            for (int i = 0; i < e.n; i++)
            {
                var p = e.a + e.step * i;
                objs.Add(Put(e.diag ? "RL-14" : "RL-10", p.X, p.Y, z, e.rot));
            }
            var d = e.step.Normalized();
            var k0 = (R3(e.a.X), R3(e.a.Y), R3(z));
            var E = e.a + e.step * e.n;
            var k1 = (R3(E.X), R3(E.Y), R3(z));
            if (railEnd.TryGetValue(k0, out var inc)) RailJoin(inc, (objs[0], d));
            if (railStart.TryGetValue(k1, out var outg)) RailJoin((objs[objs.Count - 1], d), outg);
            railStart[k0] = (objs[0], d);
            railEnd[k1] = (objs[objs.Count - 1], d);
        }

        static void RailJoin((Piece o, V2 d) inc, (Piece o, V2 d) outg, double rw = 0.15)
        {
            var (oi, di) = inc; var (oo, dd) = outg;
            if (Math.Abs(di.Dot(dd)) > 0.01) return;
            double baseIn = oi.Mesh == "RL-14" ? D14 : 10.0;
            double baseOut = oo.Mesh == "RL-14" ? D14 : 10.0;
            if (di.X * dd.Y - di.Y * dd.X > 0)
            {
                oo.Lx += dd.X * rw;
                oo.Ly += dd.Y * rw;
                oo.Sx = (baseOut * oo.Sx - rw) / baseOut;
            }
            else oi.Sx = (baseIn * oi.Sx + rw) / baseIn;
        }

        public void Beams(V2 A, V2 B, double z, bool large = false, double inset = 0.0, ICollection<int> skip = null)
        {
            var e = EdgeOf(A, B);
            string pre = large ? "BL" : "B";
            var d = e.step.Normalized();
            double L = e.step.Length;
            double seg = (L * e.n - 2 * inset) / e.n;
            for (int i = 0; i < e.n; i++)
            {
                if (skip != null && skip.Contains(i)) continue;
                var p = e.a + d * (inset + seg * i);
                var ob = Put(e.diag ? pre + "-14" : pre + "-10", p.X, p.Y, z, e.rot);
                if (inset != 0) ob.Sx = seg / L;
            }
        }

        static int PreIdx(string pre) { return pre == "P" ? 0 : pre == "PL" ? 1 : 2; }
        static readonly double[] PreHalf = { 0.15, 0.5, 1.5 };

        public void Pillar(double x, double y, double z0, double H, bool large = false, bool huge = false)
        {
            string pre = huge ? "PX" : (large ? "PL" : "P");
            double z = z0;
            while (z0 + H - z >= 10 - EPS) { Put(pre + "-10", x, y, z); z += 10; }
            if (z0 + H - z >= 5 - EPS) { Put(pre + "-5", x, y, z); z += 5; }
            var key = (R3(x), R3(y), R3(z));
            string cur = ptops.TryGetValue(key, out var c) ? c : "P";
            if (PreHalf[PreIdx(pre)] >= PreHalf[PreIdx(cur)])
            {
                if (!ptops.ContainsKey(key)) ptopKeys.Add(key);
                ptops[key] = pre;
            }
        }

        static string PrefixOf(string mesh) { int i = mesh.IndexOf('-'); return i < 0 ? mesh : mesh.Substring(0, i); }

        static double PieceH(Piece o) { return o.Mesh.EndsWith("-5") ? 5 : 10; }

        void CornerPillars()
        {
            var byStart = new Dictionary<(double, double), List<int>>();
            for (int j = 0; j < wallEdges.Count; j++)
            {
                var k = (R3(wallEdges[j].a.X), R3(wallEdges[j].a.Y));
                if (!byStart.TryGetValue(k, out var l)) byStart[k] = l = new List<int>();
                l.Add(j);
            }
            var needKeys = new List<(double, double)>();
            var need = new Dictionary<(double, double), (double lo, double hi, double t)>();
            foreach (var e1 in wallEdges)
            {
                var k = (R3(e1.e.X), R3(e1.e.Y));
                if (!byStart.TryGetValue(k, out var lst)) continue;
                foreach (int j in lst)
                {
                    var e2 = wallEdges[j];
                    if (Math.Abs(e1.d.Dot(e2.d)) > 0.99) continue;
                    double lo = Math.Max(e1.z0, e2.z0), hi = Math.Min(e1.z1, e2.z1);
                    if (hi - lo < EPS) continue;
                    double t = Math.Max(e1.t, e2.t);
                    if (need.TryGetValue(k, out var o)) need[k] = (Math.Min(lo, o.lo), Math.Max(hi, o.hi), Math.Max(t, o.t));
                    else { need[k] = (lo, hi, t); needKeys.Add(k); }
                }
            }
            if (needKeys.Count == 0) return;
            foreach (var k in needKeys)
            {
                var (x, y) = k;
                var (lo, hi, t) = need[k];
                var col = Pieces.Where(o => HALF.ContainsKey(PrefixOf(o.Mesh)) && !o.Mesh.EndsWith("CAP")
                                            && Math.Abs(o.Lx - Ox - x) < 1e-3 && Math.Abs(o.Ly - Oy - y) < 1e-3).ToList();
                double half = col.Count > 0 ? col.Max(o => HALF[PrefixOf(o.Mesh)]) : 0.0;
                double z0 = Math.Min(col.Count > 0 ? col.Min(o => o.Lz) : double.MaxValue, lo);
                double z1 = Math.Max(col.Count > 0 ? col.Max(o => o.Lz + PieceH(o)) : double.MinValue, hi);
                bool covered = col.Count > 0 && half > t + EPS && col.Min(o => o.Lz) <= lo + EPS && col.Max(o => o.Lz + PieceH(o)) >= hi - EPS;
                if (covered) continue;
                var rm = new HashSet<Piece>(col);
                Pieces.RemoveAll(rm.Contains);
                foreach (var kk in ptopKeys.Where(q => q.x == R3(x) && q.y == R3(y)).ToList())
                {
                    ptops.Remove(kk);
                    ptopKeys.Remove(kk);
                }
                bool pl = t + EPS < 0.5 && Math.Max(half, 0.5) <= 0.5;
                Pillar(x, y, z0, z1 - z0, pl, !pl);
            }
        }

        static readonly string[] CapSkip = { "R-", "RL-", "PR-", "RD-", "G-", "W-", "B-", "BL-" };

        /// <summary>收尾：先補轉角柱，再加柱頭蓋（柱頂上面沒有東西的地方）。</summary>
        static readonly string[] DoorPrefix = { "W-10-DR", "W-14-DR", "W-10-PD", "W-10-H5-PD", "W-HD-" };

        /// <summary>把這棟所有開著的門（_Open、純開口 _OP）換成關著的（_Closed）。
        /// Jin 2026-11-16：不能進去的建築、上鎖的房間，門一律關起來。回傳換了幾扇。</summary>
        public int CloseDoors()
        {
            int n = 0;
            foreach (var p in Pieces)
            {
                if (!(p.Mesh.EndsWith("_Open") || p.Mesh.EndsWith("_OP"))) continue;
                bool door = false;
                foreach (var pre in DoorPrefix) if (p.Mesh.StartsWith(pre)) { door = true; break; }
                if (!door) continue;
                p.Mesh = p.Mesh.Substring(0, p.Mesh.LastIndexOf('_')) + "_Closed";
                n++;
            }
            return n;
        }

        /// <summary>燈不亮的建築（Jin 2026-11-17：住宅、大廈大部分沒電）：兵器門楣的警示燈條（LampAmber 槽）換成 Steel。
        /// 要在 CloseDoors() 之後呼叫。回傳改了幾件。對應 Python Builder.lamps_off()。</summary>
        public int LampsOff()
        {
            int n = 0;
            foreach (var p in Pieces)
            {
                if (!Kit.Slots(p.Mesh).Contains("LampAmber")) continue;
                if (p.Override != null && p.Override.ContainsKey("LampAmber")) continue;
                p.Override = p.Override != null ? new Dictionary<string, string>(p.Override) : new Dictionary<string, string>();
                p.Override["LampAmber"] = "Steel";
                n++;
            }
            return n;
        }

        (double[] mn, double[] mx) WorldBox(Piece o)
        {
            var m = o.Matrix();
            var v = Kit.Verts(o.Mesh);
            var mn = new[] { double.MaxValue, double.MaxValue, double.MaxValue };
            var mx = new[] { double.MinValue, double.MinValue, double.MinValue };
            for (int i = 0; i + 2 < v.Count; i += 3)
            {
                double vx = v[i], vy = v[i + 1], vz = v[i + 2];
                for (int r = 0; r < 3; r++)
                {
                    double q = m[r * 4] * vx + m[r * 4 + 1] * vy + m[r * 4 + 2] * vz + m[r * 4 + 3];
                    if (q < mn[r]) mn[r] = q;
                    if (q > mx[r]) mx[r] = q;
                }
            }
            return (mn, mx);
        }

        /// <summary>高樓屋頂的航空警示燈：最高一層 F-SQ 樓板的頂面 >= minTop 才放。往四個斜角方向各挑最外面的一格，
        /// 燈放在那一格的外角往內 inset 公尺；被東西壓住、貼住就換下一格。對應 Python Builder.beacons()。回傳放了幾盞。</summary>
        public int Beacons(double minTop = 100.0, double inset = 2.0, string mesh = "BC-RED")
        {
            var cells = new List<(double[] mn, double[] mx)>();
            var others = new List<(double[] mn, double[] mx)>();
            foreach (var o in Pieces)
            {
                if (o.Mesh.StartsWith("F-SQ")) cells.Add(WorldBox(o));
                else if (!o.Mesh.StartsWith("PR-")) others.Add(WorldBox(o));
            }
            if (cells.Count == 0) return 0;
            double top = R3(cells.Max(c => c.mx[2]));
            if (top < minTop) return 0;
            var sel = cells.Where(c => c.mx[2] > top - 1e-3).ToList();
            const double h = 0.35 + 0.05;
            var high = others.Where(c => c.mx[2] > top + 1e-3).ToList();
            bool Blocked(double x, double y)
            {
                foreach (var (mn, mx) in high)
                    if (mn[0] < x + h && mx[0] > x - h && mn[1] < y + h && mx[1] > y - h && mn[2] < top + 2.7) return true;
                return false;
            }
            var pts = new List<(double x, double y)>();
            foreach (int sx in new[] { -1, 1 })
                foreach (int sy in new[] { -1, 1 })
                {
                    var cand = new SortedSet<(double, double, double, double, double)>();
                    foreach (var (mn, mx) in sel)
                    {
                        double x = R3(sx > 0 ? mx[0] - inset : mn[0] + inset);
                        double y = R3(sy > 0 ? mx[1] - inset : mn[1] + inset);
                        cand.Add((sx * x + sy * y, sx * x, sy * y, x, y));
                    }
                    foreach (var c in cand.Reverse())
                        if (!Blocked(c.Item4, c.Item5))
                        {
                            if (!pts.Contains((c.Item4, c.Item5))) pts.Add((c.Item4, c.Item5));
                            break;
                        }
                }
            pts.Sort();
            foreach (var (x, y) in pts) Put(mesh, x - Ox, y - Oy, top);
            return pts.Count;
        }

        public void Finish()
        {
            CornerPillars();
            var boxes = new List<(double[] mn, double[] mx)>();
            foreach (var o in Pieces)
            {
                string n = o.Mesh;
                if (CapSkip.Any(p => n.StartsWith(p)) || n.EndsWith("-CAP")) continue;
                var m = o.Matrix();
                var v = Kit.Verts(n);
                var mn = new[] { double.MaxValue, double.MaxValue, double.MaxValue };
                var mx = new[] { double.MinValue, double.MinValue, double.MinValue };
                for (int i = 0; i + 2 < v.Count; i += 3)
                {
                    double vx = v[i], vy = v[i + 1], vz = v[i + 2];
                    for (int r = 0; r < 3; r++)
                    {
                        double q = m[r * 4] * vx + m[r * 4 + 1] * vy + m[r * 4 + 2] * vz + m[r * 4 + 3];
                        if (q < mn[r]) mn[r] = q;
                        if (q > mx[r]) mx[r] = q;
                    }
                }
                boxes.Add((mn, mx));
            }
            var grid = new Dictionary<(int, int), List<int>>();
            for (int bi = 0; bi < boxes.Count; bi++)
            {
                var (mn, mx) = boxes[bi];
                for (int gx = (int)Math.Floor(mn[0] / 10); gx <= (int)Math.Floor(mx[0] / 10); gx++)
                    for (int gy = (int)Math.Floor(mn[1] / 10); gy <= (int)Math.Floor(mx[1] / 10); gy++)
                    {
                        if (!grid.TryGetValue((gx, gy), out var l)) grid[(gx, gy)] = l = new List<int>();
                        l.Add(bi);
                    }
            }
            foreach (var key in ptopKeys)
            {
                var (x, y, z) = key;
                string pre = ptops[key];
                double h = pre == "P" ? 0.25 : pre == "PL" ? 0.6 : 1.6;
                var lo = new[] { Ox + x - h - 1e-3, Oy + y - h - 1e-3, z + 1e-3 };
                var hi = new[] { Ox + x + h + 1e-3, Oy + y + h + 1e-3, z + SLAB - 1e-3 };
                bool blocked = false;
                for (int gx = (int)Math.Floor(lo[0] / 10); gx <= (int)Math.Floor(hi[0] / 10) && !blocked; gx++)
                    for (int gy = (int)Math.Floor(lo[1] / 10); gy <= (int)Math.Floor(hi[1] / 10) && !blocked; gy++)
                    {
                        if (!grid.TryGetValue((gx, gy), out var l)) continue;
                        foreach (int bi in l)
                        {
                            var b = boxes[bi];
                            if (b.mn[0] < hi[0] && b.mx[0] > lo[0] && b.mn[1] < hi[1] && b.mx[1] > lo[1] && b.mn[2] < hi[2] && b.mx[2] > lo[2])
                            { blocked = true; break; }
                        }
                    }
                if (!blocked) Put(pre + "-CAP", x, y, z);
            }
        }

        public void OutlinePillars(IList<V2> pts, double z0, double H, bool large = false, ICollection<(double, double)> skip = null)
        {
            var nodes = new List<((double, double) p, bool corner)>();
            for (int i = 0; i < pts.Count; i++)
            {
                var e = EdgeOf(pts[i], pts[(i + 1) % pts.Count]);
                for (int j = 0; j < e.n; j++)
                {
                    var p = e.a + e.step * j;
                    nodes.Add(((R3(p.X), R3(p.Y)), j == 0));
                }
            }
            foreach (var (p, corner) in nodes)
            {
                if (skip != null && skip.Contains(p)) continue;
                int size = large ? 1 : 0;
                while (size < 2 && ((corner && PreHalf[size] <= Tw + EPS) || Math.Abs(PreHalf[size] - Tw) < EPS)) size++;
                Pillar(p.Item1, p.Item2, z0, H, size >= 1, size == 2);
            }
        }

        // ---- 樓板 --------------------------------------------------------------
        public Piece Slab(double cx, double cy, double z, ICollection<int> edges, Dictionary<string, string> ov = null)
        {
            var es = new HashSet<int>(edges);
            foreach (var (name, local) in SQ_VARIANTS)
            {
                if (local.Length != es.Count) continue;
                for (int k = 0; k < 4; k++)
                {
                    var rotd = new HashSet<int>(local.Select(e => (e + k) % 4));
                    if (rotd.SetEquals(es)) return Cell(local.Length > 0 ? W(name) : name, cx, cy, z, k, ov);
                }
            }
            throw new ArgumentException("slab edges");
        }

        public static bool Inside(IList<V2> poly, double x, double y)
        {
            bool c = false;
            int n = poly.Count;
            for (int i = 0; i < n; i++)
            {
                V2 a = poly[i], b = poly[(i + 1) % n];
                if ((a.Y > y) != (b.Y > y))
                {
                    double xi = a.X + (y - a.Y) * (b.X - a.X) / (b.Y - a.Y);
                    if (x < xi) c = !c;
                }
            }
            return c;
        }

        public static List<V2> Rect(double x0, double y0, double x1, double y1)
        {
            return new List<V2> { new V2(x0, y0), new V2(x1, y0), new V2(x1, y1), new V2(x0, y1) };
        }

        static readonly V2[] U4 = { new V2(1, 0), new V2(0, 1), new V2(-1, 0), new V2(0, -1) };

        /// <summary>用樓板填滿多邊形。外緣自動用內縮變體；also_inside 是相鄰但不在這次填充裡的區域。</summary>
        public void Fill(IList<V2> poly, double z, bool roof = false, ICollection<(int, int)> skip = null, IList<IList<V2>> alsoInside = null)
        {
            var sk = skip ?? new HashSet<(int, int)>();
            var extra = alsoInside ?? new List<IList<V2>>();
            var ov = roof ? RoofOv : null;
            bool Present(double px, double py)
            {
                var cell = ((int)Math.Floor(px / 10) * 10, (int)Math.Floor(py / 10) * 10);
                if (Inside(poly, px, py) && !sk.Contains(cell)) return true;
                foreach (var q in extra) if (Inside(q, px, py)) return true;
                return false;
            }
            bool Outer(int cx, int cy, int e)
            {
                switch (e)
                {
                    case 0: return !Present(cx + 5, cy - 1);
                    case 1: return !Present(cx + 11, cy + 5);
                    case 2: return !Present(cx + 5, cy + 11);
                    default: return !Present(cx - 1, cy + 5);
                }
            }
            double minx = poly.Min(p => p.X), maxx = poly.Max(p => p.X), miny = poly.Min(p => p.Y), maxy = poly.Max(p => p.Y);
            for (int cx = (int)Math.Floor(minx / 10) * 10; cx < (int)Math.Ceiling(maxx / 10) * 10; cx += 10)
                for (int cy = (int)Math.Floor(miny / 10) * 10; cy < (int)Math.Ceiling(maxy / 10) * 10; cy += 10)
                {
                    if (sk.Contains((cx, cy))) continue;
                    if (Inside(poly, cx + 0.5, cy + 0.5) && Inside(poly, cx + 9.5, cy + 0.5) && Inside(poly, cx + 9.5, cy + 9.5) && Inside(poly, cx + 0.5, cy + 9.5))
                    {
                        var edges = new List<int>();
                        for (int e = 0; e < 4; e++) if (Outer(cx, cy, e)) edges.Add(e);
                        Slab(cx, cy, z, edges, ov);
                        continue;
                    }
                    for (int k = 0; k < 4; k++)
                    {
                        var (px, py) = PIV[k];
                        var u = U4[k];
                        var w = new V2(-u.Y, u.X);
                        var c0 = new V2(cx + px, cy + py);
                        var tin = new[] { c0 + (u + w) * 1, c0 + u * 8 + w * 1, c0 + u * 1 + w * 8 };
                        var far = c0 + (u + w) * 10;
                        var tout = new[] { far - (u + w) * 1, far - u * 8 - w * 1, far - u * 1 - w * 8 };
                        if (tin.All(q => Inside(poly, q.X, q.Y)) && !tout.Any(q => Inside(poly, q.X, q.Y)))
                        {
                            string tag = "H";
                            if (Outer(cx, cy, k)) tag += "X";
                            if (Outer(cx, cy, (k + 3) % 4)) tag += "Y";
                            Put(W("F-TR-" + tag), c0.X, c0.Y, z, 90 * k, ov);
                            break;
                        }
                    }
                }
        }

        // ---- 圓弧 --------------------------------------------------------------
        public void ArcWalls(V2 C, int k, int R, double z0, double H, bool concave = false, bool glass = false, bool openingsBottom = false)
        {
            string bs = concave ? $"W-ARCC-{R}" : $"W-ARC-{R}";
            var ov = glass ? GlassOv : null;
            double z = z0;
            bool first = true;
            while (z0 + H - z >= 10 - EPS)
            {
                string name = first && openingsBottom ? bs + "-OP" : bs;
                Put(W(name), C.X, C.Y, z, 90 * k, ov);
                z += 10;
                first = false;
            }
            if (z0 + H - z >= 5 - EPS) Put(W(bs + "-H5"), C.X, C.Y, z, 90 * k, ov);
        }

        /// <summary>roof：flat、S、T，或 null（煙囪：不封頂）。</summary>
        public void RoundTower(V2 C, int R, double z0, double H, bool glass = false, string roof = "flat", bool belts = true, bool baseOpen = false)
        {
            for (int k = 0; k < 4; k++)
            {
                ArcWalls(C, k, R, z0, H, false, glass, baseOpen);
                if (belts)
                {
                    double z = z0 + 10;
                    while (z < z0 + H - EPS) { Put($"B-ARC-{R}", C.X, C.Y, z, 90 * k); z += 10; }
                }
                if (roof == "flat")
                {
                    Put(W($"F-QC-{R}"), C.X, C.Y, z0 + H, 90 * k, RoofOv);
                    Put($"RL-ARC-{R}", C.X, C.Y, z0 + H, 90 * k);
                }
                else if (roof == "S" || roof == "T") Put($"R-QC-{R}-{roof}", C.X, C.Y, z0 + H, 90 * k);
            }
        }
    }
}
