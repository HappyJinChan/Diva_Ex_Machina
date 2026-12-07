// Diva Ex Machina - 單層平面配置（功能區自動排版，對應 Python：DEM_BuildingKit.py 的 Layout、rect_walls、auto_layout）
// 全清單 K-2～K-6 的功能區：動線、入口區、暫存區、貨架區、維修區＋動力角（牆上管線）、機房、中央點綴、天花吊軌與風管。
// 座標是建築局部座標（跟 KitBuilder.Put 一樣），動線格子 1 m。
// 亂數用 PyRandom（Python random.Random），距離用 PyMath.Hypot／Dist，跟 Python 逐件相同。
// 沒有移植：combat（戰鬥區）、reserve（保留區）、plan_png（平面圖），房間繪製用不到。
using System;
using System.Collections.Generic;
using System.Linq;
using Cell = System.ValueTuple<int, int>;

namespace DivaExMachina.City10
{
    public class LWall
    {
        public V2 P0, U, V;
        public double L;
        public List<(double s, double pr)> Pillars = new List<(double, double)>();
        public bool Exterior, Rail;
        public double? T;
        public List<(double a, double b)> Attached = new List<(double, double)>();
    }

    public class LDoor
    {
        public string Kind;          // hangar、door
        public int Wall;
        public double S0, S1, Top;
    }

    public class CeilSpec { public double Z, BeamBottom; public int Axis; public List<double> Beams = new List<double>(); }

    public class LayoutProg
    {
        public string StagingNear;   // "corr:hangar"、"corr"…，null = 不放暫存區
        public double StagingDist = 6;
        public int Racks;
        public bool Maint, Machine, Islands = true;
        public CeilSpec Ceiling;
    }

    public static class LayoutKit
    {
        public const double LAY_ZC = 8.0;
        public const double HANG_S = 1.15;
        public const double DUCT_DROP = 0.917 * HANG_S;
        public const double RAIL_DROP = 0.184;
        public const double LAY_GUARD = 0.34 + 0.05;
        public const double T = 0.2;
        public static readonly double[][] RACK_BAYS = { new[] { -5.05, -3.65 }, new[] { -1.95, -0.65, 0.65, 1.95 }, new[] { 3.65, 5.05 } };
        public static readonly double[] RACK_LEVELS = { 0.0, 2.65, 5.53 };
        public const double PALLET_TOP = 0.152;

        /// <summary>道具正面（局部 -Y）朝向 (nx, ny) 的旋轉角度。</summary>
        public static double Face(double nx, double ny) { return Math.Atan2(nx, -ny) * 180.0 / Math.PI; }

        public static (double x, double y) Xform(double ox, double oy, double rot, double lx, double ly)
        {
            double a = rot * Math.PI / 180.0;
            return (ox + lx * Math.Cos(a) - ly * Math.Sin(a), oy + lx * Math.Sin(a) + ly * Math.Cos(a));
        }

        /// <summary>一個棧板 + 貨物。A：兩大一扁；B：中紙箱 3 × 2 + 4；C：扁長 1 × 3 兩層；E：空棧板。</summary>
        public static void PalletLoad(KitBuilder b, char kind, double x, double y, double z, double rot)
        {
            b.Put("PR-CT14", x, y, z, rot);
            double zt = z + PALLET_TOP;
            var boxes = new List<(string, double, double, double)>();
            switch (kind)
            {
                case 'A':
                    boxes.Add(("PR-CT08", -0.33, 0, 0)); boxes.Add(("PR-CT08", 0.33, 0, 0)); boxes.Add(("PR-CT11", 0, 0, 0.671));
                    break;
                case 'B':
                    foreach (var bx in new[] { -0.35, 0, 0.35 }) foreach (var by in new[] { -0.175, 0.175 }) boxes.Add(("PR-CT10", bx, by, 0));
                    foreach (var bx in new[] { -0.175, 0.175 }) foreach (var by in new[] { -0.175, 0.175 }) boxes.Add(("PR-CT10", bx, by, 0.342));
                    break;
                case 'C':
                    foreach (var by in new[] { -0.345, 0, 0.345 }) foreach (var bz in new[] { 0, 0.342 }) boxes.Add(("PR-CT09", 0, by, bz));
                    break;
            }
            foreach (var (code, lx, ly, lz) in boxes)
            {
                var (wx, wy) = Xform(x, y, rot, lx, ly);
                b.Put(code, wx, wy, zt + lz, rot);
            }
        }

        /// <summary>線性道具（風管、吊軌、電纜梯架）沿 A→B 連續鋪，每段沿長向拉伸到剛好填滿。</summary>
        public static void RunLinear(KitBuilder b, string code, V2 A, V2 B, double z, double rotExtra = 0.0)
        {
            var dv = B - A;
            double L = dv.Length;
            var d = dv / L;
            double seg = b.Kit.Size(code)[0];
            int n = Math.Max(1, PyMath.Round(L / seg));
            double k = L / n / seg;
            double rot = Math.Atan2(d.Y, d.X) * 180.0 / Math.PI + rotExtra;
            for (int i = 0; i < n; i++)
            {
                var q = A + d * (L / n * i);
                b.Put(code, q.X, q.Y, z, rot).Sx = k;
            }
        }

        public static void RodPath(KitBuilder b, IList<V3> pts)
        {
            for (int i = 0; i + 1 < pts.Count; i++) b.RodLine(pts[i], pts[i + 1]);
        }

        public static void DuctRun(KitBuilder b, V2 A, V2 B, double att, List<V2> hangs, double rotH)
        {
            RunLinear(b, "PR-PP01", A, B, att - DUCT_DROP);
            foreach (var h in hangs)
            {
                var p = b.Put("PR-PP05", h.X, h.Y, att, rotH);
                p.Sx = HANG_S; p.Sy = HANG_S; p.Sz = HANG_S;
            }
        }

        public static void Louver(KitBuilder b, double x, double y, double zcDuct, double rot)
        {
            var p = b.Put("PR-FX01", x, y, zcDuct - 0.385 * HANG_S, rot);
            p.Sx = HANG_S; p.Sz = HANG_S;
        }

        /// <summary>四面外牆的矩形樓層：牆 0 南、1 東、2 北、3 西。</summary>
        public static (List<LWall> walls, List<(int w, int dir)> loop) RectWalls(double W, double D, int pillarEvery = 10, double cornerPr = 0.3, double midPr = 0.3)
        {
            List<(double, double)> Pil(double L)
            {
                var o = new List<(double, double)>();
                for (int k = 0; k <= (int)L; k += pillarEvery) o.Add((k, k == 0 || k == L ? cornerPr : midPr));
                return o;
            }
            var walls = new List<LWall>
            {
                new LWall { P0 = new V2(0, T), U = new V2(1, 0), V = new V2(0, 1), L = W, Pillars = Pil(W), Exterior = true },
                new LWall { P0 = new V2(W - T, 0), U = new V2(0, 1), V = new V2(-1, 0), L = D, Pillars = Pil(D), Exterior = true },
                new LWall { P0 = new V2(0, D - T), U = new V2(1, 0), V = new V2(0, -1), L = W, Pillars = Pil(W), Exterior = true },
                new LWall { P0 = new V2(T, 0), U = new V2(0, 1), V = new V2(1, 0), L = D, Pillars = Pil(D), Exterior = true },
            };
            return (walls, new List<(int, int)> { (0, 1), (1, 1), (2, -1), (3, -1) });
        }

        public static List<Cell> GridCells(int W, int D)
        {
            var o = new List<Cell>(W * D);
            for (int i = 0; i < W; i++) for (int j = 0; j < D; j++) o.Add((i, j));
            return o;
        }
    }

    public class Layout
    {
        public readonly KitBuilder B;
        public readonly List<LWall> Walls;
        public readonly List<LDoor> Doors;
        public readonly HashSet<Cell> Floor;
        public readonly List<List<(int w, int dir)>> Loops;
        public readonly double Z;
        public readonly string Name;
        public readonly List<(double a0, double b0, double a1, double b1, double h)> Low = new List<(double, double, double, double, double)>();
        public Dictionary<Cell, string> Tag = new Dictionary<Cell, string>();
        public readonly List<(string kind, int width, List<Cell> path)> Lanes = new List<(string, int, List<Cell>)>();
        public readonly List<(string name, (double, double, double, double) r)> Zones = new List<(string, (double, double, double, double))>();
        public List<V2> Conduit = new List<V2>();
        public readonly List<string> Log = new List<string>();
        public (int w, double sb)? MaintAt;
        public readonly PyRandom Rng;
        public readonly (int x0, int y0, int x1, int y1) BBox;
        public readonly Dictionary<Cell, int> EdgeD = new Dictionary<Cell, int>();

        static readonly (int, int)[] D4 = { (1, 0), (-1, 0), (0, 1), (0, -1) };

        public Layout(KitBuilder b, List<LWall> walls, List<LDoor> doors, IEnumerable<Cell> cells, List<List<(int, int)>> loops,
                      IEnumerable<(double x0, double y0, double x1, double y1, string tag)> blocks, long seed, double z, string name)
        {
            B = b; Walls = walls; Doors = doors; Floor = new HashSet<Cell>(cells);
            Loops = loops; Z = z; Name = name;
            Rng = new PyRandom(seed);
            BBox = (Floor.Min(c => c.Item1), Floor.Min(c => c.Item2), Floor.Max(c => c.Item1) + 1, Floor.Max(c => c.Item2) + 1);
            foreach (var (x0, y0, x1, y1, tg) in blocks)
                foreach (var c in Cells(x0, y0, x1, y1, true)) Tag[c] = tg;
            foreach (var w in Walls)
                foreach (var (s, pr) in w.Pillars)
                {
                    double hw = Math.Max(pr, 0.5);
                    var r = LRect(w, s - hw, s + hw, 0, pr);
                    foreach (var c in Cells(r.Item1, r.Item2, r.Item3, r.Item4, true))
                        if (!Tag.ContainsKey(c)) Tag[c] = "block";
                }
            var q = new List<Cell>();
            foreach (var c in Floor)
                if (D4.Any(d => !Floor.Contains((c.Item1 + d.Item1, c.Item2 + d.Item2)))) { EdgeD[c] = 0; q.Add(c); }
            while (q.Count > 0)
            {
                var nq = new List<Cell>();
                foreach (var c in q)
                    foreach (var (dx, dy) in D4)
                    {
                        Cell n = (c.Item1 + dx, c.Item2 + dy);
                        if (Floor.Contains(n) && !EdgeD.ContainsKey(n)) { EdgeD[n] = EdgeD[c] + 1; nq.Add(n); }
                    }
                q = nq;
            }
        }

        string TagOf(Cell c) { return Tag.TryGetValue(c, out var t) ? t : ""; }
        static bool StartsAny(string t, params string[] ps) { foreach (var p in ps) if (t.StartsWith(p, StringComparison.Ordinal)) return true; return false; }

        // ---- 牆的局部座標 -------------------------------------------------------------
        public double L(int w) { return Walls[w].L; }
        public V2 P(LWall w, double s, double d) { return new V2(w.P0.X + w.U.X * s + w.V.X * d, w.P0.Y + w.U.Y * s + w.V.Y * d); }
        public V2 P(int w, double s, double d) { return P(Walls[w], s, d); }
        public double R(int w) { return LayoutKit.Face(Walls[w].V.X, Walls[w].V.Y); }
        public double S(LWall w, double x, double y) { return (x - w.P0.X) * w.U.X + (y - w.P0.Y) * w.U.Y; }

        public (double, double, double, double) LRect(LWall w, double s0, double s1, double d0, double d1)
        {
            var pts = new[] { P(w, s0, d0), P(w, s0, d1), P(w, s1, d0), P(w, s1, d1) };
            return (pts.Min(p => p.X), pts.Min(p => p.Y), pts.Max(p => p.X), pts.Max(p => p.Y));
        }
        public (double, double, double, double) LRect(int w, double s0, double s1, double d0, double d1) { return LRect(Walls[w], s0, s1, d0, d1); }

        // ---- 格子 -----------------------------------------------------------------------
        public static IEnumerable<Cell> Cells(double x0, double y0, double x1, double y1, bool touch = false)
        {
            for (int i = (int)Math.Floor(x0); i < (int)Math.Ceiling(x1); i++)
                for (int j = (int)Math.Floor(y0); j < (int)Math.Ceiling(y1); j++)
                {
                    if (touch)
                    {
                        double ox = Math.Min(i + 1, x1) - Math.Max(i, x0);
                        double oy = Math.Min(j + 1, y1) - Math.Max(j, y0);
                        if (ox > 0.3 && oy > 0.3) yield return (i, j);
                    }
                    else if (x0 <= i + 0.5 && i + 0.5 <= x1 && y0 <= j + 0.5 && j + 0.5 <= y1) yield return (i, j);
                }
        }
        static IEnumerable<Cell> Cells((double, double, double, double) r, bool touch = false) { return Cells(r.Item1, r.Item2, r.Item3, r.Item4, touch); }

        public void Mark(double x0, double y0, double x1, double y1, string tg)
        {
            foreach (var c in Cells(x0, y0, x1, y1))
                if (Floor.Contains(c) && !StartsAny(TagOf(c), "stair", "zone", "block", "void")) Tag[c] = tg;
        }
        public void Mark((double, double, double, double) r, string tg) { Mark(r.Item1, r.Item2, r.Item3, r.Item4, tg); }

        public void MarkLaneCell(int i, int j, int width, string tg)
        {
            int h = width / 2;
            Mark(i - h + 1 + 0.01, j - h + 1 + 0.01, i + h + 1 - 0.01, j + h + 1 - 0.01, tg);
        }

        public bool Free((double, double, double, double) r, bool allowCorr = false, params string[] allow)
        {
            foreach (var c in Cells(r, true))
            {
                if (!Floor.Contains(c)) return false;
                if (Tag.TryGetValue(c, out var t) && t.Length > 0 && !(allowCorr && t.StartsWith("corr", StringComparison.Ordinal)) && !allow.Contains(t))
                    return false;
            }
            return true;
        }

        public bool CeilingOk((double, double, double, double) r, double need)
        {
            var (x0, y0, x1, y1) = r;
            return Low.All(l => !(x0 < l.a1 && x1 > l.a0 && y0 < l.b1 && y1 > l.b0) || l.h >= need);
        }

        public double DistTo((double, double, double, double) r, string prefix)
        {
            var (x0, y0, x1, y1) = r;
            double best = 1e9;
            foreach (var kv in Tag)
            {
                if (!kv.Value.StartsWith(prefix, StringComparison.Ordinal)) continue;
                double cx = kv.Key.Item1 + 0.5, cy = kv.Key.Item2 + 0.5;
                best = Math.Min(best, PyMath.Hypot(Math.Max(Math.Max(x0 - cx, 0), cx - x1), Math.Max(Math.Max(y0 - cy, 0), cy - y1)));
            }
            return best;
        }

        public bool WallRunOk(int w, double s0, double s1)
        {
            return Doors.All(dr => !(dr.Wall == w && s0 < dr.S1 + 1 && s1 > dr.S0 - 1));
        }

        public void AddZone(string name, (double, double, double, double) r)
        {
            Zones.Add((name, r));
            foreach (var c in Cells(r)) if (Floor.Contains(c)) Tag[c] = "zone:" + name;
        }

        // ---- 動線 ---------------------------------------------------------------------------
        // 方向：0 = (1, 0)、1 = (-1, 0)、2 = (0, 1)、3 = (0, -1)、4 = 沒有（起點）
        static readonly (int dx, int dy)[] DIR = { (1, 0), (-1, 0), (0, 1), (0, -1), (0, 0) };

        static int CmpDir(int a, int b)
        {
            if (a == b) return 0;
            if (a == 4) return -1;
            if (b == 4) return 1;
            int c = DIR[a].dx.CompareTo(DIR[b].dx);
            return c != 0 ? c : DIR[a].dy.CompareTo(DIR[b].dy);
        }

        struct HeapItem { public double G; public Cell C; public int Dir; }

        static int Cmp(HeapItem a, HeapItem b)
        {
            int c = a.G.CompareTo(b.G);
            if (c != 0) return c;
            c = a.C.Item1.CompareTo(b.C.Item1);
            if (c != 0) return c;
            c = a.C.Item2.CompareTo(b.C.Item2);
            if (c != 0) return c;
            return CmpDir(a.Dir, b.Dir);
        }

        class MinHeap
        {
            readonly List<HeapItem> h = new List<HeapItem>();
            public int Count => h.Count;
            public void Push(HeapItem x)
            {
                h.Add(x);
                int i = h.Count - 1;
                while (i > 0)
                {
                    int p = (i - 1) / 2;
                    if (Cmp(h[i], h[p]) >= 0) break;
                    var t = h[i]; h[i] = h[p]; h[p] = t; i = p;
                }
            }
            public HeapItem Pop()
            {
                var top = h[0];
                var last = h[h.Count - 1];
                h.RemoveAt(h.Count - 1);
                if (h.Count > 0)
                {
                    h[0] = last;
                    int i = 0;
                    while (true)
                    {
                        int l = 2 * i + 1, r = l + 1, m = i;
                        if (l < h.Count && Cmp(h[l], h[m]) < 0) m = l;
                        if (r < h.Count && Cmp(h[r], h[m]) < 0) m = r;
                        if (m == i) break;
                        var t = h[i]; h[i] = h[m]; h[m] = t; i = m;
                    }
                }
                return top;
            }
        }

        /// <summary>格子最短路徑。成本：每格 1、轉彎 +4、離邊 8 m 內加成本，已有的通道成本減半。</summary>
        public List<Cell> AStar(IList<Cell> starts, Func<Cell, bool> goal, int width)
        {
            int half = width / 2;
            bool Ok(Cell c)
            {
                for (int di = -half + 1; di <= half; di++)
                    for (int dj = -half + 1; dj <= half; dj++)
                    {
                        Cell cc = (c.Item1 + di, c.Item2 + dj);
                        if (!Floor.Contains(cc)) return false;
                        if (StartsAny(TagOf(cc), "stair", "zone", "block")) return false;
                    }
                return true;
            }
            var pq = new MinHeap();
            var seen = new Dictionary<(Cell, int), double>();
            var came = new Dictionary<(Cell, int), (Cell, int)>();
            foreach (var s in starts)
            {
                pq.Push(new HeapItem { G = 0, C = s, Dir = 4 });
                seen[(s, 4)] = 0;
            }
            while (pq.Count > 0)
            {
                var it = pq.Pop();
                double g = it.G;
                var c = it.C;
                int dirn = it.Dir;
                if (goal(c))
                {
                    var path = new List<Cell> { c };
                    var key = (c, dirn);
                    while (came.TryGetValue(key, out var pk)) { key = pk; path.Add(key.Item1); }
                    path.Reverse();
                    return path;
                }
                if (g > (seen.TryGetValue((c, dirn), out var sg) ? sg : 1e18)) continue;
                for (int d2 = 0; d2 < 4; d2++)
                {
                    Cell n = (c.Item1 + DIR[d2].dx, c.Item2 + DIR[d2].dy);
                    if (!Ok(n)) continue;
                    double cost = 1 + (dirn != 4 && d2 != dirn ? 4 : 0);
                    cost += 0.8 * Math.Max(0, 8 - (EdgeD.TryGetValue(n, out var ed) ? ed : 0));
                    cost *= TagOf(n).StartsWith("corr", StringComparison.Ordinal) ? 0.5 : 1;
                    double ng = g + cost;
                    if (ng < (seen.TryGetValue((n, d2), out var ss) ? ss : 1e18))
                    {
                        seen[(n, d2)] = ng;
                        came[(n, d2)] = (c, dirn);
                        pq.Push(new HeapItem { G = ng, C = n, Dir = d2 });
                    }
                }
            }
            return null;
        }

        public List<Cell> Lane(string kind, IList<Cell> starts, int width)
        {
            var startSet = new HashSet<Cell>(starts);
            var path = AStar(starts.ToList(), c => !startSet.Contains(c) && TagOf(c).StartsWith("corr", StringComparison.Ordinal), width);
            if (path == null || path.Count == 0) { Log.Add($"動線：{kind} 從 {starts[0]} 接不上"); return null; }
            foreach (var (i, j) in path) MarkLaneCell(i, j, width, "corr:" + kind);
            Lanes.Add((kind, width, path));
            return path;
        }

        public void Circulation()
        {
            var hangars = Doors.Where(dr => dr.Kind == "hangar").ToList();
            for (int k = 0; k < hangars.Count; k++)
            {
                var dr = hangars[k];
                double depth = dr.S1 - dr.S0;
                var r = LRect(dr.Wall, dr.S0 - 1, dr.S1 + 1, 0, depth);
                if (k == 0) Mark(r, "corr:hangar");
                else
                {
                    Mark(r, "corr:hangar_new");
                    var st = Tag.Where(kv => kv.Value == "corr:hangar_new").Select(kv => kv.Key).ToList();
                    var path = AStar(st, c => TagOf(c) == "corr:hangar", 10);
                    foreach (var c in st) Tag[c] = "corr:hangar";
                    if (path != null && path.Count > 0)
                    {
                        foreach (var (i, j) in path) MarkLaneCell(i, j, 10, "corr:hangar");
                        Lanes.Add(("hangar", 10, path));
                    }
                }
            }
            bool seeded = hangars.Count > 0;
            var nodes = new List<(string kind, Cell n, int width)>();
            foreach (var dr in Doors)
                if (dr.Kind == "door")
                {
                    var p = P(dr.Wall, (dr.S0 + dr.S1) / 2, 1.5);
                    nodes.Add(("vehicle", ((int)p.X, (int)p.Y), 4));
                }
            foreach (var (kind, n, width) in nodes)
            {
                if (!seeded)
                {
                    Mark(n.Item1 - width / 2.0 + 0.5, n.Item2 - width / 2.0 + 0.5, n.Item1 + width / 2.0 + 0.5, n.Item2 + width / 2.0 + 0.5, "corr:" + kind);
                    seeded = true;
                    continue;
                }
                if (TagOf(n).StartsWith("corr", StringComparison.Ordinal)) continue;
                Lane(kind, new List<Cell> { n }, width);
            }
        }

        // ---- 功能區模板 -------------------------------------------------------------------
        public void Entry(LDoor dr)
        {
            var b = B;
            int w = dr.Wall;
            var u = Walls[w].U; var v = Walls[w].V;
            double s0 = dr.S0, s1 = dr.S1;
            foreach (var (s, k) in new[] { (s0 - 2.2, 1), (s1 + 2.2, -1) })
            {
                var p = P(w, s, 1.2);
                var r = (p.X - 0.5, p.Y - 0.5, p.X + 0.5, p.Y + 0.5);
                if (!Free(r, false, "corr:hangar")) continue;
                b.Put("PR-LT01", p.X, p.Y, Z, LayoutKit.Face(k * u.X + 0.35 * v.X, k * u.Y + 0.35 * v.Y));
                AddZone("入口燈", r);
            }
            foreach (int side in new[] { 1, -1 })
            {
                double bs = side > 0 ? s1 : s0;
                var ss = new[] { 3.6, 4.5, 4.05, 6.0 }.Select(k => bs + side * k).ToArray();
                var r = LRect(w, ss.Min() - 0.6, ss.Max() + 0.6, 0, 1.0);
                if (!WallRunOk(w, ss.Min() - 0.6, ss.Max() + 0.6) || !Free(r)) continue;
                double R = this.R(w);
                foreach (var (s, z, rr, code, dd) in new[] { (ss[0], 0.0, 2, "PR-CT01", 0.45), (ss[1], 0.0, -3, "PR-CT01", 0.45),
                                                             (ss[2], 0.92, 7, "PR-CT01", 0.45), (ss[3], 0.0, 0, "PR-CT02", 0.3) })
                {
                    var p = P(w, s, dd);
                    b.Put(code, p.X, p.Y, Z + z, R + rr);
                }
                AddZone("入口貨物", r);
                break;
            }
        }

        public (double, double, double, double) StagingAt(int w, double sb) { return LRect(w, sb + 0.6, sb + 5.0, 0, 6.2); }

        public void Staging(int w, double sb)
        {
            var b = B;
            double ru = Math.Atan2(Walls[w].U.Y, Walls[w].U.X) * 180.0 / Math.PI;
            foreach (var s in new[] { sb + 1.65, sb + 3.95 })
            {
                var p = P(w, s, 1.08);
                b.Put("PR-CT12", p.X, p.Y, Z, ru);
            }
            foreach (var (kind, s, d) in new[] { ('A', 1.0, 4.1), ('B', 2.6, 4.1), ('A', 4.2, 4.1), ('C', 1.0, 5.55), ('E', 2.6, 5.55), ('B', 4.2, 5.55) })
            {
                var p = P(w, sb + s, d);
                LayoutKit.PalletLoad(b, kind, p.X, p.Y, Z, ru);
            }
            AddZone("暫存區", StagingAt(w, sb));
        }

        public ((double, double, double, double) r, (double a, double z) span) MaintRect(int w, double sb, int side)
        {
            double sc = sb + 5;
            var (a, z) = side > 0 ? (sc - 3.8, sc + 13.2) : (sc - 13.2, sc + 3.8);
            return (LRect(w, a, z, 0, 7.9), (a, z));
        }

        public (int w, double s, double h) MaintTip(int w, double sb)
        {
            var l = P(w, sb + 5, 0);
            var (tx, ty) = LayoutKit.Xform(l.X, l.Y, R(w), 1.47, 0);
            return (w, S(Walls[w], tx, ty), 4.04);
        }

        public (int w, double s, double h) Maint(int w, double sb, int side)
        {
            var b = B;
            double z = Z;
            var u = Walls[w].U; var v = Walls[w].V;
            double R = this.R(w);
            double sc = sb + 5;
            var l = P(w, sc, 0);
            b.Put("PR-ST06", l.X, l.Y, z, R);
            var (tx, ty) = LayoutKit.Xform(l.X, l.Y, R, 1.47, 0);
            var (mx, my) = LayoutKit.Xform(l.X, l.Y, R, 0, -4.03);
            b.Put("PR-MC05", mx, my, z + 2.61, R);
            b.Put("PR-FX04", tx, ty, z + 4.04 - 0.43, R);
            foreach (var (ds, k) in new[] { (-3.2, 1), (3.4, -1) })
            {
                var p = P(w, sc + ds, 7.4);
                b.Put("PR-LT01", p.X, p.Y, z, LayoutKit.Face(-v.X + k * 0.35 * u.X, -v.Y + k * 0.35 * u.Y));
            }
            foreach (var (code, ds, d, r) in new[] { ("PR-CT04", 7.6, 0.0, 0), ("PR-ST01", 10.8, 0.0, 0), ("PR-CT02", 12.6, 1.4, 174),
                                                     ("PR-CT06", 6.1, 0.6, 90), ("PR-CT06", 6.2, 1.2, 90) })
            {
                var p = P(w, sc + side * ds, d);
                b.Put(code, p.X, p.Y, z, R + r);
            }
            AddZone("維修區", MaintRect(w, sb, side).r);
            return MaintTip(w, sb);
        }

        public ((double, double, double, double) zr, (double, double, double, double) ar) RackRect(int w, double s0)
        {
            double s1 = s0 + 24.48;
            double df = 0.4 + 3.58 + LayoutKit.LAY_GUARD;
            return (LRect(w, s0 - 0.5, s1 + 0.5, 0, df), LRect(w, s0 - 0.5, s1 + 0.5, df, df + 4));
        }

        public void Racks(int w, double s0)
        {
            var b = B;
            double z = Z;
            var u = Walls[w].U; var v = Walls[w].V;
            double R = this.R(w);
            var fill = new[] { 0.85, 0.55, 0.3 };
            foreach (var sc in new[] { s0 + 6.07, s0 + 12.14 + 0.2 + 6.07 })
            {
                var c = P(w, sc, 0.4 + 1.79);
                b.Put("PR-ST10", c.X, c.Y, z, R);
                for (int li = 0; li < LayoutKit.RACK_LEVELS.Length; li++)
                {
                    double lz = LayoutKit.RACK_LEVELS[li];
                    foreach (var bay in LayoutKit.RACK_BAYS)
                        foreach (var px in bay)
                        {
                            if (Rng.Random() > fill[li]) continue;
                            var (wx, wy) = LayoutKit.Xform(c.X, c.Y, R, px, -1.79 + 0.1 + 0.607);
                            LayoutKit.PalletLoad(b, Rng.Choice("AABBC"), wx, wy, z + lz, R + 90);
                        }
                }
            }
            double df = 0.4 + 3.58, s1 = s0 + 24.48;
            foreach (var (sc, a1) in new[] { (s0, u), (s1, -u) })
            {
                var a2 = -v;
                var c = P(w, sc, df);
                double ox = c.X - LayoutKit.LAY_GUARD * (a1.X + a2.X), oy = c.Y - LayoutKit.LAY_GUARD * (a1.Y + a2.Y);
                var ax = a1.X * a2.Y - a1.Y * a2.X > 0 ? a1 : a2;
                b.Put("PR-SF02", ox, oy, z, Math.Atan2(ax.Y, ax.X) * 180.0 / Math.PI);
            }
            var (zr, ar) = RackRect(w, s0);
            AddZone("貨架區", zr);
            Mark(ar, "corr:aisle");
        }

        public void Power(int w, double s, int toward)
        {
            var b = B;
            double z = Z;
            double R = this.R(w);
            var p = P(w, s, 0);
            b.Put("PR-MC06", p.X, p.Y, z, R);
            var pp = P(w, s + toward * 1.6, 0);
            b.Put("PR-FX03", pp.X, pp.Y, z + 1.0, R);
            b.Put("PR-FX04", p.X, p.Y, z + LayoutKit.LAY_ZC - 0.43, R);
            if (Walls[w].Exterior)
            {
                var o = P(w, s, -LayoutKit.T);
                b.Put("PR-FX03", o.X, o.Y, z + 1.0, R + 180);
            }
            AddZone("動力角", LRect(w, Math.Min(s, s + toward * 1.6) - 0.6, Math.Max(s, s + toward * 1.6) + 0.7, 0, 1.2));
        }

        public (double, double, double, double) MachineRect(int w, double sb) { return LRect(w, sb + 0.5, sb + 19.5, 0, 6.0); }

        public void Machine(int w, double sb)
        {
            var b = B;
            double z = Z;
            var W_ = Walls[w];
            var v = W_.V;
            double R = this.R(w);
            V2 At(double sl, double d) { return P(w, sb + sl, d); }
            foreach (var sl in new[] { 1.6, 3.2 }) { var p = At(sl, 0); b.Put("PR-CT03", p.X, p.Y, z, R); }
            { var p = At(6.2, 0.6 + 2.075); b.Put("PR-MC02", p.X, p.Y, z, R + 90); }
            foreach (var sl in new[] { 11.2, 16.8 })
            {
                var p = At(sl, 1.0 + 1.235); b.Put("PR-MC01", p.X, p.Y, z, R);
                p = At(sl, 0); b.Put("PR-PP03", p.X, p.Y, z, R);
                if (W_.Exterior)
                {
                    var o = At(sl, -(W_.T ?? LayoutKit.T));
                    b.Put("PR-FX01", o.X, o.Y, z + 3.4, R + 180);
                }
            }
            double zt = z + 3.2;
            var cuts = W_.Pillars.Where(pp => 0.9 < pp.s - sb && pp.s - sb < 19.1).Select(pp => pp.s - sb).OrderBy(x => x).ToList();
            var prs = new Dictionary<double, double>();
            foreach (var (ps, pr) in W_.Pillars) prs[ps - sb] = pr;
            var runs = new List<(double, double)>();
            double a = 0.9;
            foreach (var c in cuts) { double hw = 0.5 + 0.2; runs.Add((a, c - hw)); a = c + hw; }
            runs.Add((a, 19.1));
            var dl = new V2(-v.Y, v.X);
            foreach (var (ra, re) in runs)
            {
                var A = At(ra, 0); var Bp = At(re, 0);
                if ((Bp.X - A.X) * dl.X + (Bp.Y - A.Y) * dl.Y < 0) { var t = A; A = Bp; Bp = t; }
                LayoutKit.RunLinear(b, "PR-PP02", A, Bp, zt);
            }
            foreach (var c in cuts)
            {
                double hw = 0.5 + 0.2, off = prs[c] + 0.35;
                var pts = new[] { At(c - hw, 0.18), At(c - hw, off), At(c + hw, off), At(c + hw, 0.18) };
                LayoutKit.RodPath(b, pts.Select(p => new V3(p.X, p.Y, zt + 0.55)).ToList());
            }
            foreach (var s0 in new[] { 0.9, 4.25, 9.4, 12.75, 16.1 }) { var p = At(s0 + 1.675, 5.4); b.Put("PR-SF06", p.X, p.Y, z, R); }
            AddZone("機房", MachineRect(w, sb));
        }

        // ---- 中央點綴 -------------------------------------------------------------------------
        class Island { public string Name; public (double, double, double, double) Fp; public (string code, double lx, double ly, double r)[] Items; }

        static readonly Island[] ISLANDS =
        {
            new Island { Name = "臨時貨物", Fp = (-1.35, -0.6, 1.35, 1.7), Items = new[] { ("pallet:A", -0.65, 0.0, 0.0), ("pallet:B", 0.65, 0.0, 0.0), ("pallet:C", -0.65, 1.1, 0.0) } },
            new Island { Name = "待修機台", Fp = (-3.0, -2.2, 3.6, 1.2), Items = new[] { ("PR-MC05", 0.0, 0.0, 0.0), ("PR-LT01", 3.1, -1.7, 150.0), ("PR-CT02", -2.2, -1.75, 8.0) } },
            new Island { Name = "空物料籠", Fp = (-2.2, -2.4, 2.2, 1.1), Items = new[] { ("PR-CT13", -1.1, 0.0, 0.0), ("PR-CT13", 1.1, 0.0, 0.0), ("pallet:E", 0.0, -1.75, 0.0) } },
            new Island { Name = "設備暫放", Fp = (-3.25, -1.2, 3.25, 1.0), Items = new[] { ("PR-MC04", 0.0, 0.0, 0.0), ("PR-SF06", -1.6, -1.05, 0.0), ("PR-SF06", 1.8, -1.05, 0.0) } },
        };

        (double, double, double, double) IslandRect(Island k, double x, double y, double rot)
        {
            var (x0, y0, x1, y1) = k.Fp;
            var pts = new List<(double, double)>();
            foreach (var a in new[] { x0, x1 }) foreach (var b_ in new[] { y0, y1 }) pts.Add(LayoutKit.Xform(x, y, rot, a, b_));
            return (pts.Min(p => p.Item1), pts.Min(p => p.Item2), pts.Max(p => p.Item1), pts.Max(p => p.Item2));
        }

        void PlaceIsland(Island k, double x, double y, double rot)
        {
            foreach (var (code, lx, ly, r) in k.Items)
            {
                var (wx, wy) = LayoutKit.Xform(x, y, rot, lx, ly);
                if (code.StartsWith("pallet:", StringComparison.Ordinal)) LayoutKit.PalletLoad(B, code[7], wx, wy, Z, rot + r);
                else B.Put(code, wx, wy, Z, rot + r);
            }
            AddZone(k.Name, IslandRect(k, x, y, rot));
        }

        public void Islands()
        {
            var corrD = new Dictionary<Cell, int>();
            var q = Tag.Where(kv => (kv.Value == "corr:vehicle" || kv.Value == "corr:hangar") && Floor.Contains(kv.Key)).Select(kv => kv.Key).ToList();
            foreach (var c in q) corrD[c] = 0;
            while (q.Count > 0)
            {
                var nq = new List<Cell>();
                foreach (var c in q)
                    foreach (var (dx, dy) in D4)
                    {
                        Cell n = (c.Item1 + dx, c.Item2 + dy);
                        if (Floor.Contains(n) && !corrD.ContainsKey(n)) { corrD[n] = corrD[c] + 1; nq.Add(n); }
                    }
                q = nq;
            }
            if (corrD.Count == 0) return;
            var empty = Floor.OrderBy(c => c.Item1).ThenBy(c => c.Item2).Where(c => TagOf(c).Length == 0).ToList();
            int n_ = Math.Max(1, Math.Min(4, PyMath.Round(empty.Count / 1000.0)));
            long sx = 0, sy = 0;
            foreach (var c in empty) { sx += c.Item1; sy += c.Item2; }
            double ex = sx / (double)Math.Max(1, empty.Count), ey = sy / (double)Math.Max(1, empty.Count);
            double gap = Math.Max(14.0, 0.5 * Math.Sqrt(empty.Count));
            var kinds = ISLANDS.ToList();
            Rng.Shuffle(kinds);
            var placed = new List<(double x, double y)>();
            var dirs = new[] { (0, -1), (0, 1), (-1, 0), (1, 0) };
            foreach (var kind in kinds)
            {
                if (placed.Count >= n_) break;
                (double score, double x, double y, double rot)? best = null;
                foreach (var c in empty)
                {
                    if ((EdgeD.TryGetValue(c, out var ed) ? ed : 0) < 4) continue;
                    int cd = corrD.TryGetValue(c, out var cdv) ? cdv : 99;
                    if (!(1 <= cd && cd <= 4)) continue;
                    double x = c.Item1 + 0.5, y = c.Item2 + 0.5;
                    if (placed.Any(p => PyMath.Dist(x, y, p.x, p.y) < gap)) continue;
                    (int k, int dx, int dy)? near = null;
                    foreach (var d in dirs)
                        for (int k = 1; k < 7; k++)
                        {
                            string t = TagOf((c.Item1 + d.Item1 * k, c.Item2 + d.Item2 * k));
                            if (t != "corr:vehicle" && t != "corr:hangar") continue;
                            var cand = (k, d.Item1, d.Item2);
                            if (near == null || cand.CompareTo(near.Value) < 0) near = cand;
                        }
                    if (near == null) continue;
                    double rot = LayoutKit.Face(near.Value.dx, near.Value.dy);
                    var r = IslandRect(kind, x, y, rot);
                    if (!Free(r)) continue;
                    double g = 1.5;
                    if (!Free((r.Item1 - g, r.Item2 - g, r.Item3 + g, r.Item4 + g), true)) continue;
                    int dc = Cells(r.Item1 - 1, r.Item2 - 1, r.Item3 + 1, r.Item4 + 1).Min(cc => corrD.TryGetValue(cc, out var v) ? v : 99);
                    if (!(0 <= dc && dc <= 1)) continue;
                    double score = PyMath.Dist(x, y, ex, ey);
                    if (best == null || score < best.Value.score) best = (score, x, y, rot);
                }
                if (best != null)
                {
                    var bb = best.Value;
                    PlaceIsland(kind, bb.x, bb.y, bb.rot);
                    placed.Add((bb.x, bb.y));
                    Log.Add($"中央點綴：{kind.Name}");
                }
            }
            if (placed.Count == 0) Log.Add("中央點綴：找不到貼著車道的空地");
        }

        // ---- 天花：天車吊軌、風管 ---------------------------------------------------------------
        public void Ceiling(CeilSpec ceil)
        {
            var b = B;
            double z = Z;
            int ax = ceil.Axis;
            var beams = ceil.Beams.OrderBy(x => x).ToList();
            double att = beams.Count > 0 ? ceil.BeamBottom : ceil.Z;
            V2 Pt(double t, double c) { return ax == 0 ? new V2(t, c) : new V2(c, t); }
            double Ax(V2 p) { return ax == 0 ? p.X : p.Y; }
            ((int wi, double sw, double pos)? lo, (int wi, double sw, double pos)? hi) Ends(double c)
            {
                (int, double, double)? lo = null, hi = null;
                for (int wi = 0; wi < Walls.Count; wi++)
                {
                    var w = Walls[wi];
                    if (Math.Abs(Ax(w.U)) > 0.01 || w.Rail) continue;
                    var q = Pt(0, c);
                    double sw = S(w, q.X, q.Y);
                    if (!(0 <= sw && sw <= w.L)) continue;
                    double pos = Ax(w.P0);
                    if (Ax(w.V) > 0 && (lo == null || pos > lo.Value.Item3)) lo = (wi, sw, pos);
                    if (Ax(w.V) < 0 && (hi == null || pos < hi.Value.Item3)) hi = (wi, sw, pos);
                }
                return (lo, hi);
            }
            bool EndOk((int wi, double sw, double pos) e, double zbot)
            {
                var w = Walls[e.wi];
                double sw = e.sw;
                if (w.Pillars.Any(pp => pp.pr > 0 && Math.Abs(pp.s - sw) < Math.Max(pp.pr, 0.5) + 0.6)) return false;
                if (w.Attached.Any(at => at.a - 0.5 < sw && sw < at.b + 0.5)) return false;
                return !Doors.Any(d => d.Wall == e.wi && d.S0 - 0.5 < sw && sw < d.S1 + 0.5 && z + d.Top > zbot - 0.3);
            }
            bool InLow(double x, double y) { return Low.Any(l => l.a0 < x && x < l.a1 && l.b0 < y && y < l.b1); }

            // 天車吊軌：從維修平台上方，往最近的車道拉過去
            double? railC = null;
            bool skip = false;
            if (MaintAt != null)
            {
                var (mw, msb) = MaintAt.Value;
                var pc = P(mw, msb + 5, 3.79);
                double c = ax == 0 ? pc.Y : pc.X;
                double tc = ax == 0 ? pc.X : pc.Y;
                var (lo, hi) = Ends(c);
                if (lo != null && hi != null)
                {
                    double t0 = lo.Value.pos, t1 = hi.Value.pos;
                    var fp = LRect(mw, msb + 5 - 3.24, msb + 5 + 3.24, 0, 7.58);
                    double pa = ax == 0 ? fp.Item1 : fp.Item2, pb = ax == 0 ? fp.Item3 : fp.Item4;
                    var reach = new List<(double, int, double)>();
                    foreach (int dirn in new[] { 1, -1 })
                    {
                        double t = tc;
                        bool seen = false;
                        double? got = null;
                        while (t0 < t && t < t1 && Math.Abs(t - tc) < 40)
                        {
                            var q = Pt(t, c);
                            if (InLow(q.X, q.Y)) break;
                            string tg = TagOf(((int)Math.Floor(q.X), (int)Math.Floor(q.Y)));
                            if (tg == "corr:vehicle" || tg == "corr:hangar") seen = true;
                            else if (seen) { got = t; break; }
                            t += dirn * 0.5;
                        }
                        if (got != null) reach.Add((Math.Abs(got.Value - tc), dirn, got.Value));
                    }
                    if (reach.Count == 0)
                    {
                        Log.Add("天車吊軌：平台附近 40 m 內沒有車道，不放");
                        skip = true;
                    }
                    double a = pa - 1, e = pb + 1;
                    if (reach.Count > 0)
                    {
                        var m = reach.Min();
                        if (m.Item2 > 0) e = Math.Max(e, m.Item3 + 1);
                        else a = Math.Min(a, m.Item3 - 1);
                    }
                    a = Math.Max(a, t0); e = Math.Min(e, t1);
                    if (a - t0 < 1.5) a = t0;
                    if (t1 - e < 1.5) e = t1;
                    if (beams.Count > 0)
                    {
                        int Sup() { return beams.Count(q => a < q && q < e) + (a == t0 ? 1 : 0) + (e == t1 ? 1 : 0); }
                        while (Sup() < 2)
                        {
                            var nxt = beams.Where(bt => bt >= e).Concat(Enumerable.Reverse(beams).Where(bt => bt <= a)).ToList();
                            if (nxt.Count == 0) break;
                            double bt0 = nxt[0], bd = Math.Min(Math.Abs(nxt[0] - a), Math.Abs(nxt[0] - e));
                            foreach (var q in nxt) { double dd = Math.Min(Math.Abs(q - a), Math.Abs(q - e)); if (dd < bd) { bd = dd; bt0 = q; } }
                            if (bt0 >= e) e = Math.Min(t1, bt0 + 1.5);
                            else a = Math.Max(t0, bt0 - 1.5);
                        }
                    }
                    double zr = att - LayoutKit.RAIL_DROP;
                    bool okw = !skip;
                    if (okw)
                        foreach (var (x_, at) in new[] { (lo.Value, a), (hi.Value, e) })
                            if (Math.Abs(at - x_.pos) < 0.01 && !EndOk(x_, zr - 0.2)) { okw = false; break; }
                    if (okw)
                    {
                        LayoutKit.RunLinear(b, "PR-ST03", Pt(a, c), Pt(e, c), zr);
                        railC = c;
                        Log.Add("天車吊軌");
                    }
                }
                if (railC == null && !skip) Log.Add("天車吊軌：放不下");
            }

            // 風管：牆到牆，兩端穿出外牆裝百葉；每 40 m 寬一條；避開吊軌
            var cross = ax == 0 ? (BBox.y0, BBox.y1) : (BBox.x0, BBox.x1);
            double span = cross.Item2 - cross.Item1;
            int n = Math.Max(1, PyMath.Round(span / 40));
            double zd = att - LayoutKit.DUCT_DROP;
            var cands = new List<double>();
            for (int k = cross.Item1; k < cross.Item2; k += 10)
                if (cross.Item1 + 4 <= k + 5 && k + 5 <= cross.Item2 - 4) cands.Add(k + 5.0);
            var used = new List<double>();
            for (int i = 0; i < n; i++)
            {
                double target = cross.Item1 + (i + 0.5) * span / n;
                bool found = false;
                foreach (var c in cands.OrderBy(q => Math.Abs(q - target)))
                {
                    if (used.Contains(c) || (railC != null && Math.Abs(c - railC.Value) < 3) || used.Any(u => Math.Abs(c - u) < 10)) continue;
                    var (lo, hi) = Ends(c);
                    if (lo == null || hi == null || !EndOk(lo.Value, zd - 0.36) || !EndOk(hi.Value, zd - 0.36)) continue;
                    double t0 = lo.Value.pos, t1 = hi.Value.pos;
                    var hangs = new List<V2>();
                    if (beams.Count > 0) { foreach (var bt in beams) if (t0 + 0.5 < bt && bt < t1 - 0.5) hangs.Add(Pt(bt, c)); }
                    else
                    {
                        int k = Math.Max(1, PyMath.Round((t1 - t0) / 4));
                        for (int j = 0; j < k; j++) hangs.Add(Pt(t0 + (t1 - t0) * (j + 0.5) / k, c));
                    }
                    LayoutKit.DuctRun(b, Pt(t0, c), Pt(t1, c), att, hangs, ax == 0 ? 90 : 0);
                    foreach (var e_ in new[] { lo.Value, hi.Value })
                    {
                        var w = Walls[e_.wi];
                        if (w.Exterior)
                        {
                            var p = P(e_.wi, e_.sw, -(w.T ?? LayoutKit.T));
                            LayoutKit.Louver(b, p.X, p.Y, zd, R(e_.wi) + 180);
                        }
                    }
                    used.Add(c);
                    Log.Add("風管");
                    found = true;
                    break;
                }
                if (!found) Log.Add("風管：找不到兩端都能穿出外牆的位置");
            }
        }

        // ---- 牆上管線 -------------------------------------------------------------------------
        List<(double x, double y, int w, double s)> LoopSamples(List<(int w, int dir)> loop)
        {
            const double c = 0.18;
            double Off(int wi, double s)
            {
                double o = c;
                foreach (var (sp, pr) in Walls[wi].Pillars)
                    if (Math.Abs(s - sp) < Math.Max(pr, 0.5) + 0.6) o = Math.Max(o, pr + 0.35);
                return o;
            }
            (double, double) Corner(int wa, int wb)
            {
                var A = Walls[wa]; var Bw = Walls[wb];
                double o = Math.Max(Math.Max(Off(wa, A.L), Off(wb, 0)), c);
                double oa = o;
                double ax = A.P0.X + A.V.X * oa, ay = A.P0.Y + A.V.Y * oa;
                double bx = Bw.P0.X + Bw.V.X * oa, by = Bw.P0.Y + Bw.V.Y * oa;
                double ux = A.U.X, uy = A.U.Y, wx = Bw.U.X, wy = Bw.U.Y;
                double den = ux * wy - uy * wx;
                double t = ((bx - ax) * wy - (by - ay) * wx) / den;
                return (ax + ux * t, ay + uy * t);
            }
            var pts = new List<(double, double, int, double)>();
            int n = loop.Count;
            for (int k = 0; k < n; k++)
            {
                var (wi, dirn) = loop[k];
                int prevW = loop[Py.Mod(k - 1, n)].w;
                int nextW = loop[(k + 1) % n].w;
                var e0 = dirn > 0 ? Corner(prevW, wi) : Corner(wi, prevW);
                var e1 = dirn > 0 ? Corner(wi, nextW) : Corner(nextW, wi);
                double sa = S(Walls[wi], e0.Item1, e0.Item2), sb = S(Walls[wi], e1.Item1, e1.Item2);
                pts.Add((e0.Item1, e0.Item2, wi, sa));
                double step = sb > sa ? 0.5 : -0.5;
                int m = (int)(Math.Abs(sb - sa) / 0.5);
                for (int i = 1; i < m; i++)
                {
                    double s = sa + step * i;
                    double o = Off(wi, s);
                    if (Math.Abs(s - sa) < 1.0 || Math.Abs(s - sb) < 1.0) continue;
                    var p = P(wi, s, o);
                    pts.Add((p.X, p.Y, wi, s));
                }
            }
            return pts;
        }

        public (List<V2> path, int sgn)? ConduitRoute((int w, double s) a, (int w, double s) b_)
        {
            foreach (var loop in Loops)
            {
                var ws = loop.Select(x => x.w).ToList();
                if (!ws.Contains(a.w) || !ws.Contains(b_.w)) continue;
                var pts = LoopSamples(loop);
                int Nearest((int w, double s) q)
                {
                    int bi = 0;
                    (int, double) bk = (pts[0].w != q.w ? 1 : 0, Math.Abs(pts[0].s - q.s));
                    for (int i = 1; i < pts.Count; i++)
                    {
                        (int, double) k = (pts[i].w != q.w ? 1 : 0, Math.Abs(pts[i].s - q.s));
                        if (k.CompareTo(bk) < 0) { bk = k; bi = i; }
                    }
                    return bi;
                }
                int ia = Nearest(a), ib = Nearest(b_);
                (double ln, List<V2> path, int sgn)? best = null;
                foreach (int sgn in new[] { 1, -1 })
                {
                    var idx = new List<int> { ia };
                    int i = ia;
                    while (i != ib) { i = Py.Mod(i + sgn, pts.Count); idx.Add(i); }
                    bool bad = false;
                    foreach (var ii in idx)
                        foreach (var dr in Doors)
                            if (dr.Top >= LayoutKit.LAY_ZC + 0.5 && dr.Wall == pts[ii].w && dr.S0 - 0.5 < pts[ii].s && pts[ii].s < dr.S1 + 0.5) bad = true;
                    if (bad) continue;
                    var path = idx.Select(ii => new V2(pts[ii].x, pts[ii].y)).ToList();
                    double ln = 0;
                    for (int k = 0; k + 1 < path.Count; k++) ln += PyMath.Dist(path[k].X, path[k].Y, path[k + 1].X, path[k + 1].Y);
                    if (best == null || ln < best.Value.ln) best = (ln, path, sgn);
                }
                if (best != null)
                {
                    var path = best.Value.path;
                    var simp = new List<V2> { path[0] };
                    foreach (var p in path.Skip(1))
                    {
                        if (simp.Count >= 2)
                        {
                            var a1 = simp[simp.Count - 2]; var a2 = simp[simp.Count - 1];
                            if (Math.Abs((a2.X - a1.X) * (p.Y - a2.Y) - (a2.Y - a1.Y) * (p.X - a2.X)) < 1e-6) { simp[simp.Count - 1] = p; continue; }
                        }
                        var lst = simp[simp.Count - 1];
                        if (PyMath.Dist(lst.X, lst.Y, p.X, p.Y) > 1e-6) simp.Add(p);
                    }
                    return (simp, best.Value.sgn);
                }
            }
            return null;
        }

        // ---- 自動配置 ---------------------------------------------------------------------------
        public static Layout Auto(Layout lay, LayoutProg prog)
        {
            var b = lay.B;
            lay.Circulation();
            foreach (var dr in lay.Doors) if (dr.Kind == "hangar") lay.Entry(dr);
            int nw = lay.Walls.Count;
            List<int> Bays(int w) { return Py.RangeList(0, (int)lay.L(w) - 9, 10); }

            // 暫存區
            if (prog.StagingNear != null)
            {
                (double dd, int w, double sb)? best = null;
                for (int w = 0; w < nw; w++)
                    foreach (var bay in Bays(w))
                        foreach (var sb in new[] { (double)bay, bay + 4.4 })
                        {
                            var r = lay.StagingAt(w, sb);
                            if (!lay.WallRunOk(w, sb + 0.6, sb + 5.0) || !lay.Free(r)) continue;
                            double dd = lay.DistTo(r, prog.StagingNear);
                            if (dd <= prog.StagingDist && (best == null || dd < best.Value.dd)) best = (dd, w, sb);
                        }
                if (best != null) { lay.Staging(best.Value.w, best.Value.sb); lay.Log.Add("暫存區"); }
                else lay.Log.Add("暫存區：找不到貼著通道的牆");
            }

            // 貨架區
            for (int k = 0; k < prog.Racks; k++)
            {
                var cands = new List<(double, int, int)>();
                for (int w = 0; w < nw; w++)
                    for (int s0 = 1; s0 < (int)lay.L(w) - 25; s0++)
                    {
                        var (zr, ar) = lay.RackRect(w, s0);
                        if (!lay.WallRunOk(w, s0 - 0.5, s0 + 24.98) || !lay.Free(zr) || !lay.Free(ar)) continue;
                        if (!lay.CeilingOk(zr, 8.73 + 2.0)) continue;
                        cands.Add((-lay.DistTo(zr, prog.StagingNear ?? "corr"), w, s0));
                    }
                cands = cands.Where(c => !lay.Walls[c.Item2].Rail).OrderBy(c => c).ToList();
                bool placed = false;
                foreach (var (_, w, s0) in cands.Take(40))
                {
                    var snapshot = new Dictionary<Cell, string>(lay.Tag);
                    var (zr, ar) = lay.RackRect(w, s0);
                    lay.Mark(ar, "corr:aisle_new");
                    var ends = lay.Tag.Where(kv => kv.Value == "corr:aisle_new").Select(kv => kv.Key).ToList();
                    var path = lay.AStar(ends, c => lay.TagOf(c).StartsWith("corr", StringComparison.Ordinal) && lay.TagOf(c) != "corr:aisle_new", 4);
                    lay.Tag = snapshot;
                    if (path == null || path.Count == 0) continue;
                    lay.Racks(w, s0);
                    foreach (var (i, j) in path) lay.MarkLaneCell(i, j, 4, "corr:vehicle");
                    lay.Lanes.Add(("vehicle", 4, path));
                    lay.Log.Add($"貨架區 {k + 1}");
                    placed = true;
                    break;
                }
                if (!placed) { lay.Log.Add($"貨架區 {k + 1}：放不下"); break; }
            }

            // 維修區 + 動力角
            if (prog.Maint)
            {
                (double score, int w, double s, int toward, List<V2> pts, double ln)? PowerFor((int w, double s, double h) tip)
                {
                    (double, int, double, int, List<V2>, double)? bestP = null;
                    for (int w = 0; w < nw; w++)
                        foreach (var kk in Py.Range(0, (int)lay.L(w) - 9, 10))
                        {
                            double s = kk + 5.0;
                            if (lay.Walls[w].Rail) continue;
                            foreach (int toward in new[] { 1, -1 })
                            {
                                var r = lay.LRect(w, Math.Min(s, s + toward * 1.6) - 0.6, Math.Max(s, s + toward * 1.6) + 0.7, 0, 1.2);
                                if (!lay.WallRunOk(w, s - 2, s + 2) || !lay.Free(r)) continue;
                                var route = lay.ConduitRoute((w, s), (tip.w, tip.s));
                                if (route == null) continue;
                                var pts = route.Value.path;
                                if (pts.Count > 1)
                                {
                                    double dx = pts[1].X - pts[0].X, dy = pts[1].Y - pts[0].Y;
                                    var u = lay.Walls[w].U;
                                    if ((dx * u.X + dy * u.Y) * toward < 0) continue;
                                }
                                double ln = 0;
                                for (int i = 0; i + 1 < pts.Count; i++) ln += PyMath.Dist(pts[i].X, pts[i].Y, pts[i + 1].X, pts[i + 1].Y);
                                bool corner = s < 10 || s > lay.L(w) - 10;
                                double score = ln + (corner ? 0 : 15);
                                if (bestP == null || score < bestP.Value.Item1) bestP = (score, w, s, toward, pts, ln);
                            }
                        }
                    return bestP;
                }

                (double score, int w, double sb, int side, (double, int, double, int, List<V2>, double)? pw, List<Cell> acc)? best = null;
                for (int w = 0; w < nw; w++)
                {
                    if (lay.Walls[w].Rail) continue;
                    foreach (var sbi in Bays(w))
                    {
                        double sb = sbi;
                        foreach (int side in new[] { 1, -1 })
                        {
                            var (r, (a, z)) = lay.MaintRect(w, sb, side);
                            if (a < 0.5 || z > lay.L(w) - 0.5 || !lay.WallRunOk(w, a, z) || !lay.Free(r)) continue;
                            var snap = new Dictionary<Cell, string>(lay.Tag);
                            List<Cell> acc = null;
                            var front = lay.LRect(w, a, z, 7.9, 9.9);
                            if (lay.DistTo(front, "corr") > 2.5)
                            {
                                if (!lay.Free(front, true)) continue;
                                lay.Mark(front, "corr:maint_new");
                                var st = lay.Tag.Where(kv => kv.Value == "corr:maint_new").Select(kv => kv.Key).ToList();
                                acc = lay.AStar(st, c => lay.TagOf(c).StartsWith("corr", StringComparison.Ordinal) && lay.TagOf(c) != "corr:maint_new", 4);
                                lay.Tag = new Dictionary<Cell, string>(snap);
                                if (acc == null || acc.Count == 0) continue;
                            }
                            double dd = lay.DistTo(r, prog.StagingNear ?? "corr");
                            foreach (var c in Cells(r)) lay.Tag[c] = "zone:維修區";
                            var pw = PowerFor(lay.MaintTip(w, sb));
                            lay.Tag = snap;
                            double score = dd + (pw != null ? 0.5 * pw.Value.Item6 : 1000) + (acc != null && acc.Count > 0 ? 0.5 * acc.Count : 0);
                            if (best == null || score < best.Value.score) best = (score, w, sb, side, pw, acc);
                        }
                    }
                }
                if (best != null)
                {
                    var (_, mw, msb, mside, pw, acc) = best.Value;
                    if (acc != null && acc.Count > 0)
                    {
                        var (_, (a_, z_)) = lay.MaintRect(mw, msb, mside);
                        lay.Mark(lay.LRect(mw, a_, z_, 7.9, 9.9), "corr:vehicle");
                        foreach (var (i, j) in acc) lay.MarkLaneCell(i, j, 4, "corr:vehicle");
                        lay.Lanes.Add(("vehicle", 4, acc));
                    }
                    var tip = lay.Maint(mw, msb, mside);
                    lay.MaintAt = (mw, msb);
                    lay.Log.Add("維修區");
                    if (pw != null)
                    {
                        var (_, w, s, toward, pts, ln) = pw.Value;
                        lay.Power(w, s, toward);
                        double z = lay.Z;
                        var sp = lay.P(w, s, 0.18);
                        var pp = lay.P(w, s + toward * 1.6, 0.18);
                        b.RodLine(new V3(sp.X, sp.Y, z + 1.24), new V3(sp.X, sp.Y, z + LayoutKit.LAY_ZC - 0.43));
                        b.RodLine(new V3(pp.X, pp.Y, z + 2.51), new V3(pp.X, pp.Y, z + LayoutKit.LAY_ZC));
                        var full = new List<V2> { sp };
                        full.AddRange(pts.Skip(1));
                        var tp = lay.P(tip.w, tip.s, 0.18);
                        full[full.Count - 1] = tp;
                        LayoutKit.RodPath(b, full.Select(p => new V3(p.X, p.Y, z + LayoutKit.LAY_ZC)).ToList());
                        b.RodLine(new V3(tp.X, tp.Y, z + LayoutKit.LAY_ZC), new V3(tp.X, tp.Y, z + tip.h - 0.43 + 0.86));
                        lay.Conduit = full;
                        lay.Log.Add("動力角");
                    }
                    else lay.Log.Add("動力角：找不到不跨大門的管線路線");
                }
                else lay.Log.Add("維修區：找不到位置");
            }

            // 機房
            if (prog.Machine)
            {
                (double score, int w, int sb, List<Cell> acc)? best = null;
                var pwZone = lay.Zones.Where(zz => zz.name == "動力角").Select(zz => zz.r).ToList();
                for (int w = 0; w < nw; w++)
                {
                    var W_ = lay.Walls[w];
                    if (W_.Rail || !W_.Exterior) continue;
                    foreach (var sb in Py.Range(0, (int)lay.L(w) - 19, 10))
                    {
                        if (W_.Attached.Any(at => sb < at.b && sb + 20 > at.a)) continue;
                        var r = lay.MachineRect(w, sb);
                        if (!lay.WallRunOk(w, sb, sb + 20) || !lay.Free(r) || !lay.CeilingOk(r, 5)) continue;
                        var front = lay.LRect(w, sb + 0.5, sb + 19.5, 6.0, 10.0);
                        List<Cell> acc = null;
                        if (lay.DistTo(front, "corr") > 4)
                        {
                            var gate = lay.LRect(w, sb + 7.6, sb + 9.4, 6.0, 8.0);
                            if (!lay.Free(gate, true)) continue;
                            var snap = new Dictionary<Cell, string>(lay.Tag);
                            lay.Mark(gate, "corr:mach_new");
                            var st = lay.Tag.Where(kv => kv.Value == "corr:mach_new").Select(kv => kv.Key).ToList();
                            acc = lay.AStar(st, c => lay.TagOf(c).StartsWith("corr", StringComparison.Ordinal) && lay.TagOf(c) != "corr:mach_new", 2);
                            lay.Tag = snap;
                            if (acc == null || acc.Count == 0) continue;
                        }
                        double score;
                        if (pwZone.Count > 0)
                        {
                            var pr_ = pwZone[0];
                            score = PyMath.Dist((r.Item1 + r.Item3) / 2, (r.Item2 + r.Item4) / 2, (pr_.Item1 + pr_.Item3) / 2, (pr_.Item2 + pr_.Item4) / 2);
                        }
                        else score = -lay.DistTo(r, "corr:hangar");
                        score += acc != null && acc.Count > 0 ? 0.5 * acc.Count : 0;
                        if (best == null || score < best.Value.score) best = (score, w, sb, acc);
                    }
                }
                if (best != null)
                {
                    var bv = best.Value;
                    if (bv.acc != null && bv.acc.Count > 0)
                    {
                        lay.Mark(lay.LRect(bv.w, bv.sb + 7.6, bv.sb + 9.4, 6.0, 8.0), "corr:walk");
                        foreach (var (i, j) in bv.acc) lay.MarkLaneCell(i, j, 2, "corr:walk");
                        lay.Lanes.Add(("walk", 2, bv.acc));
                    }
                    lay.Machine(bv.w, bv.sb);
                    lay.Log.Add("機房");
                }
                else lay.Log.Add("機房：找不到兩個柱距長、沒有門、接得到動線的外牆");
            }

            if (prog.Islands) lay.Islands();
            if (prog.Ceiling != null) lay.Ceiling(prog.Ceiling);
            return lay;
        }
    }
}
