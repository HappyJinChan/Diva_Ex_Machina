// Diva Ex Machina - 房間生成器（對應 Python：DEM_Gen.py 的 Rect / Port / Room、DEM_Nav.Connector、DEM_Room.py）
// 純資料，不用 UnityEngine。全部是 10 m 格子層級：車道、機體物件、夾層支援樓、功能帶、中間空域、天車與貓道。
// 跟 Python 逐間比對（port_test interior 模式）。排序一律用穩定排序（OrderBy），Python 的 sort 是穩定的。
using System;
using System.Collections.Generic;
using System.Linq;
using Cell = System.ValueTuple<int, int>;

namespace DivaExMachina.City10
{
    /// <summary>房間生成失敗（Python 的 ValueError）：DEM_Interior 會換一個亂數重試。</summary>
    public class RoomGenException : Exception
    {
        public RoomGenException(string msg) : base(msg) { }
    }

    /// <summary>格子長方形 [I0, I1) × [J0, J1)。空的長方形丟 RoomGenException（跟 Python 一樣會被重試接住）。</summary>
    [Serializable]
    public class CellRect
    {
        public int I0, J0, I1, J1;

        public CellRect(int i0, int j0, int i1, int j1)
        {
            if (i1 <= i0 || j1 <= j0) throw new RoomGenException($"空的長方形 {i0},{j0},{i1},{j1}");
            I0 = i0; J0 = j0; I1 = i1; J1 = j1;
        }

        public int W => I1 - I0;
        public int D => J1 - J0;

        public List<Cell> Cells()
        {
            var o = new List<Cell>(W * D);
            for (int j = J0; j < J1; j++) for (int i = I0; i < I1; i++) o.Add((i, j));
            return o;
        }

        public bool Overlaps(CellRect o) { return I0 < o.I1 && o.I0 < I1 && J0 < o.J1 && o.J0 < J1; }
        public bool Contains(CellRect o) { return I0 <= o.I0 && o.I1 <= I1 && J0 <= o.J0 && o.J1 <= J1; }
        public bool Has(Cell c) { return I0 <= c.Item1 && c.Item1 < I1 && J0 <= c.Item2 && c.Item2 < J1; }
        public int SideLen(string side) { return side == "S" || side == "N" ? W : D; }
        public CellRect Shift(int di, int dj) { return new CellRect(I0 - di, J0 - dj, I1 - di, J1 - dj); }
        public override string ToString() { return $"Rect({I0},{J0},{I1},{J1})"; }
    }

    /// <summary>通行等級（計畫第三節）。</summary>
    public static class Pass
    {
        public static readonly string[] Order = { "tarasque", "heavy", "light", "vehicle", "person" };
        // 名稱 → (寬 m, 淨高 m, 門口佔幾格, 對應的門牆)
        public static readonly Dictionary<string, (int w, int h, int span, string door)> Info = new Dictionary<string, (int, int, int, string)>
        {
            ["tarasque"] = (60, 80, 6, null),
            ["heavy"] = (40, 26, 4, "W-HD-40"),
            ["light"] = (20, 16, 2, "W-HD-20"),
            ["vehicle"] = (8, 6, 1, "W-10-DR"),
            ["person"] = (4, 4, 1, "W-10-PD"),
        };
        static readonly Dictionary<string, int> DoorU = new Dictionary<string, int>
        { ["tarasque"] = 16, ["heavy"] = 8, ["light"] = 4, ["vehicle"] = 2, ["person"] = 2 };

        public static int Index(string kind) { return Array.IndexOf(Order, kind); }
        public static int Width(string kind) { return Info[kind].span; }
        /// <summary>淨高換成 5 m 單位（無條件進位）。</summary>
        public static int ClearUnits(string kind) { return -Py.Div(-Info[kind].h, 5); }
        /// <summary>門口在牆上佔的高度：淨高跟門積木高度取大的。</summary>
        public static int DoorUnits(string kind) { return Math.Max(ClearUnits(kind), DoorU[kind]); }
        /// <summary>兩個等級裡比較小的那個。</summary>
        public static string Lower(string a, string b) { return Index(a) > Index(b) ? a : b; }
    }

    /// <summary>房間面上的開口（DEM_Gen.Port）。牆面 at 照沿邊數法：S、N 從 i0 往 +X；E、W 從 j0 往 +Y。</summary>
    [Serializable]
    public class RoomPort
    {
        public string Side, Kind;
        public int At, K, At2, Sill;
        public bool HasMetaSeg;               // DEM_Interior：外殼上的門 → (量體序號, 面, 段)
        public int SegMass, Seg;
        public string SegSide;

        public RoomPort(string side, int at, string kind, int k = 0, int at2 = 0, int sill = 0)
        {
            if (!"SENWDU".Contains(side) || !Pass.Info.ContainsKey(kind)) throw new InvalidOperationException("門口資料不對");
            Side = side; At = at; Kind = kind; K = k; At2 = at2; Sill = sill;
        }

        public int Span => Pass.Width(Kind);
        public bool IsWall => Side == "S" || Side == "E" || Side == "N" || Side == "W";
    }

    [Serializable]
    public class Room
    {
        public string Id, Kind;
        public CellRect Rect;
        public int K, H;
        public List<RoomPort> Ports = new List<RoomPort>();
        public List<string> Open = new List<string>();        // meta["open"]：打通成柱列的那幾面

        public Room(string id, string kind, CellRect rect, int k, int h) { Id = id; Kind = kind; Rect = rect; K = k; H = h; }

        /// <summary>門口放得下嗎？回傳錯誤說明，放得下回傳空字串（DEM_Gen.port_error）。</summary>
        public string PortError(RoomPort p)
        {
            var r = Rect;
            if (p.Side == "D" || p.Side == "U")
                return p.At < 0 || p.At2 < 0 || p.At + p.Span > r.W || p.At2 + p.Span > r.D ? "超出地板／天花範圍" : "";
            if (p.At < 0 || p.At + p.Span > r.SideLen(p.Side)) return "超出這一邊";
            double top = p.K * 5 + p.Sill / 100.0 + Pass.DoorUnits(p.Kind) * 5;
            if (p.K < K || top > (K + H) * 5 + 1e-6) return $"高度不在 {K * 5}～{(K + H) * 5} m 內";
            return "";
        }
    }

    /// <summary>換層的連接件（DEM_Nav.Connector）：維修梯、樓梯間、電梯。</summary>
    [Serializable]
    public class RoomConnector
    {
        public string Id, Via, Dir;
        public CellRect Rect;
        public int K0, K1;
        public RoomConnector(string id, string via, CellRect rect, int k0, int k1, string dir)
        {
            if (k1 <= k0) throw new InvalidOperationException("連接件高度不對");
            Id = id; Via = via; Rect = rect; K0 = k0; K1 = k1; Dir = dir;
        }
    }

    [Serializable]
    public class RoomItem
    {
        public string Kind, Face;
        public CellRect Rect;
        public int K, H;
        public List<CellRect> Solid;
        public Dictionary<string, object> Meta = new Dictionary<string, object>();   // axis、variant、access、v0、stops

        public RoomItem(string kind, CellRect rect, int k, int h, string face, List<CellRect> solid = null, Dictionary<string, object> meta = null)
        {
            Kind = kind; Rect = rect; K = k; H = h; Face = face;
            Solid = solid ?? new List<CellRect> { rect };
            if (meta != null) Meta = meta;
        }
    }

    /// <summary>沿牆的夾層支援樓 v2：樓板 20 m 一層；第一層是戰鬥甲板（有坡道才有），中間層靠牆是辦公室，頂層露天。</summary>
    [Serializable]
    public class Mezz
    {
        public CellRect Rect, Stair, Ramp;
        public string Side, StairEnd, RampUp;
        public List<int> Floors;
        public List<(string id, CellRect rect, int k)> Offices;
        public List<int> Combat;
    }

    [Serializable]
    public class CraneSpec { public int Zr; public string Axis, Park; }

    public class RoomLayout
    {
        public Room Room;
        public Dictionary<Cell, string> Lane = new Dictionary<Cell, string>();   // 車道格子 → 通行等級
        public HashSet<Cell> Reserved = new HashSet<Cell>();
        public List<RoomItem> Items = new List<RoomItem>();
        public List<(CellRect rect, string cls)> Aisles = new List<(CellRect, string)>();
        public List<(CellRect rect, int k)> Platforms = new List<(CellRect, int)>();
        public List<RoomConnector> Connectors = new List<RoomConnector>();
        public List<CellRect> Dead = new List<CellRect>();
        public List<(CellRect rect, string side)> Bands = new List<(CellRect, string)>();
        public List<Mezz> MezzList = new List<Mezz>();
        public CellRect Center;
        public CraneSpec Crane;            // upper["crane"]
        public int? Catwalk;               // upper["catwalk"]["z"]（公尺，相對房間地板）
        public RoomPort Main;
        public List<int> MetaStops;

        public RoomLayout(Room room) { Room = room; }
    }

    public static class RoomGen
    {
        class Spec { public int d; public string cls; public int lo, hi, minh; public int? h; public bool pair; }

        static readonly Dictionary<string, Spec> SPEC = new Dictionary<string, Spec>
        {
            ["dock"] = new Spec { d = 1, cls = "tarasque", lo = 8, hi = 12, minh = 16, h = 16, pair = true },
            ["bay_n"] = new Spec { d = 4, cls = "heavy", lo = 4, hi = 4, minh = 6, h = 6 },
            ["bay_f"] = new Spec { d = 4, cls = "light", lo = 2, hi = 2, minh = 4, h = 4 },
            ["cell_row"] = new Spec { d = 2, cls = "light", lo = 3, hi = 8, minh = 4, h = null },
            ["service_bay"] = new Spec { d = 2, cls = "light", lo = 2, hi = 2, minh = 4, h = 4 },
            ["rack"] = new Spec { d = 1, cls = "vehicle", lo = 2, hi = 6, minh = 2, h = 2 },
            ["yard"] = new Spec { d = 1, cls = "vehicle", lo = 1, hi = 3, minh = 2, h = 1 },
            ["machine"] = new Spec { d = 1, cls = "vehicle", lo = 1, hi = 3, minh = 2, h = 1 },
            ["toolwall"] = new Spec { d = 1, cls = "person", lo = 1, hi = 2, minh = 1, h = 1 },
        };
        static readonly Dictionary<string, string[]> VARIANTS = new Dictionary<string, string[]>
        {
            ["yard"] = new[] { "barrel", "crate", "cage", "pallet" },
            ["machine"] = new[] { "generator", "battery", "transformer", "tank" },
        };
        static readonly Dictionary<string, int> BANDS = new Dictionary<string, int>
        { ["assembly"] = 2, ["hangar"] = 1, ["bigbay"] = 1, ["warehouse"] = 1, ["machine"] = 1, ["maint"] = 1 };

        /// <summary>房間類型：主門等級、內容物（陣列 = 先隨機排序的一組）。</summary>
        public static readonly Dictionary<string, (string main, object[] specs)> KINDS = new Dictionary<string, (string, object[])>
        {
            ["assembly"] = ("tarasque", new object[] { "dock", new[] { "yard", "rack" } }),
            ["hangar"] = ("light", new object[] { "cell_row", "yard" }),
            ["bigbay"] = ("heavy", new object[] { new[] { "bay_n", "bay_f" }, "bay_f", "yard" }),
            ["warehouse"] = ("vehicle", new object[] { new[] { "rack", "rack", "yard" }, "yard" }),
            ["machine"] = ("vehicle", new object[] { "machine" }),
            ["maint"] = ("light", new object[] { "service_bay", "toolwall" }),
            ["core"] = ("person", new object[0]),
        };

        public const int MEZZ_MAX = 12, MEZZ_STOREY = 4, MEZZ_FLOORS = 4, RAMP_LEN = 4;
        public const int CENTER_MIN = 3, CENTER_H = 4;
        const string SENW = "SENW";

        static int SideIdx(string s) { return SENW.IndexOf(s, StringComparison.Ordinal); }
        static bool In(CellRect R, Cell c) { return R.Has(c); }

        // -------------------------------------------------------------------
        // 門口與車道
        // -------------------------------------------------------------------
        static (Cell o, Cell t, Cell n) PortFrame(CellRect r, string side, int at)
        {
            switch (side)
            {
                case "S": return ((r.I0 + at, r.J0), (1, 0), (0, 1));
                case "N": return ((r.I0 + at, r.J1 - 1), (1, 0), (0, -1));
                case "W": return ((r.I0, r.J0 + at), (0, 1), (1, 0));
                default: return ((r.I1 - 1, r.J0 + at), (0, 1), (-1, 0));
            }
        }

        static void Mark(RoomLayout lay, IEnumerable<Cell> cells, string kind)
        {
            foreach (var c in cells)
                if (!lay.Lane.TryGetValue(c, out var old) || Pass.Index(kind) < Pass.Index(old)) lay.Lane[c] = kind;
        }

        static void Route(RoomLayout lay, string side, int at, string kind, bool spine = false, bool parallel = false, int toward = 0)
        {
            var R = lay.Room.Rect;
            int span = Pass.Width(kind);
            var (o, t, n) = PortFrame(R, side, at);
            int depth = n.Item2 != 0 ? R.D : R.W;
            List<Cell> Row(int m)
            {
                var l = new List<Cell>();
                for (int s = 0; s < span; s++) l.Add((o.Item1 + t.Item1 * s + n.Item1 * m, o.Item2 + t.Item2 * s + n.Item2 * m));
                return l;
            }
            for (int m = 0; m < depth; m++)
            {
                var cells = Row(m);
                bool hit = cells.All(c => lay.Lane.ContainsKey(c));
                if (hit && !spine && !(parallel && m < span)) return;
                Mark(lay, cells, kind);
                if (parallel && m == span - 1 && !spine) break;
            }
            if (parallel && !spine)
            {
                int along = t.Item1 != 0 ? R.W : R.D;
                int pos = at;
                int step = toward > at ? 1 : -1;
                while (0 <= pos + step && pos + step + span <= along)
                {
                    pos += step;
                    int nw = step > 0 ? pos + span - 1 : pos;
                    var col = new List<Cell>();
                    for (int m = 0; m < span; m++) col.Add((o.Item1 + t.Item1 * (nw - at) + n.Item1 * m, o.Item2 + t.Item2 * (nw - at) + n.Item2 * m));
                    bool hit = col.All(c => lay.Lane.ContainsKey(c));
                    Mark(lay, col, kind);
                    if (hit) return;
                }
            }
        }

        static void Lanes(RoomLayout lay)
        {
            var room = lay.Room;
            var R = room.Rect;
            foreach (var p in room.Ports)
            {
                string e = room.PortError(p);
                if (e != "") throw new RoomGenException($"房間 {room.Id}：門口 {p.Side}{p.At} {e}");
            }
            var ground = room.Ports.Where(p => p.IsWall && p.K == room.K).ToList();
            if (ground.Count == 0) throw new RoomGenException($"房間 {room.Id} 沒有地面門口");
            RoomPort main = ground[0];
            foreach (var p in ground)
            {
                var a = (Pass.Index(p.Kind), SideIdx(p.Side), p.At);
                var b = (Pass.Index(main.Kind), SideIdx(main.Side), main.At);
                if (a.CompareTo(b) < 0) main = p;
            }
            lay.Main = main;
            Route(lay, main.Side, main.At, main.Kind, spine: true);
            bool axisNs = main.Side == "S" || main.Side == "N";
            foreach (var p in ground)
            {
                if (ReferenceEquals(p, main)) continue;
                bool par = (p.Side == "S" || p.Side == "N") == axisNs;
                Route(lay, p.Side, p.At, p.Kind, parallel: par, toward: main.At);
            }
            foreach (var p in room.Ports)                                   // 高處的人員門：平台 + 維修梯
            {
                if (!(p.IsWall && p.K > room.K)) continue;
                if (p.Kind != "person") throw new RoomGenException($"房間 {room.Id}：高處只能開人員門");
                var (o, t, n) = PortFrame(R, p.Side, p.At);
                if (lay.Lane.TryGetValue(o, out var under) && Pass.ClearUnits(under) > p.K - room.K)
                    throw new RoomGenException($"房間 {room.Id}：平台會蓋在 {under} 車道上");
                var cand = new[] { (o.Item1 + t.Item1, o.Item2 + t.Item2), (o.Item1 - t.Item1, o.Item2 - t.Item2), (o.Item1 + n.Item1, o.Item2 + n.Item2) };
                Cell? lc = null;
                foreach (var c in cand)
                    if (In(R, c) && !lay.Lane.ContainsKey(c) && !lay.Reserved.Contains(c)) { lc = c; break; }
                if (lc == null) throw new RoomGenException($"房間 {room.Id}：高處門口 {p.Side}{p.At} 旁邊沒有地方放維修梯");
                var L = lc.Value;
                lay.Platforms.Add((new CellRect(o.Item1, o.Item2, o.Item1 + 1, o.Item2 + 1), p.K));
                int dx = o.Item1 - L.Item1, dy = o.Item2 - L.Item2;
                string dir = dx == 1 ? "E" : dx == -1 ? "W" : dy == 1 ? "N" : "S";
                lay.Connectors.Add(new RoomConnector($"{room.Id}_L{lay.Connectors.Count}", "ladder",
                                                     new CellRect(L.Item1, L.Item2, L.Item1 + 1, L.Item2 + 1), room.K, p.K, dir));
                lay.Reserved.Add(L);
                // 平台底下那格是梯腳：用最短路接回最近的車道（繞開維修梯）
                var prev = new Dictionary<Cell, Cell?> { [o] = null };
                var queue = new List<Cell> { o };
                int qi = 0;
                Cell? goal = null;
                while (qi < queue.Count && goal == null)
                {
                    var c = queue[qi++];
                    if (lay.Lane.ContainsKey(c)) { goal = c; break; }
                    foreach (var (ddx, ddy) in Dirs4)
                    {
                        Cell q = (c.Item1 + ddx, c.Item2 + ddy);
                        if (In(R, q) && !prev.ContainsKey(q) && !lay.Reserved.Contains(q)) { prev[q] = c; queue.Add(q); }
                    }
                }
                if (goal == null) throw new RoomGenException($"房間 {room.Id}：高處門口 {p.Side}{p.At} 的梯腳接不回車道");
                for (Cell? g = goal; g != null; g = prev[g.Value])
                    if (!lay.Lane.ContainsKey(g.Value)) lay.Lane[g.Value] = "person";
            }
        }

        static readonly (int, int)[] Dirs4 = { (1, 0), (-1, 0), (0, 1), (0, -1) };

        // -------------------------------------------------------------------
        // 空地 → 長方形
        // -------------------------------------------------------------------
        /// <summary>free 裡面積最大的長方形（直方圖法）。平手時取先掃到的。</summary>
        public static CellRect LargestRect(HashSet<Cell> free, CellRect R)
        {
            CellRect best = null;
            int bestArea = 0;
            var hist = new int[R.W];
            var stack = new List<(int s, int h)>();
            for (int j = R.J0; j < R.J1; j++)
            {
                for (int x = 0; x < R.W; x++) hist[x] = free.Contains((R.I0 + x, j)) ? hist[x] + 1 : 0;
                stack.Clear();
                for (int x = 0; x <= R.W; x++)
                {
                    int cur = x < R.W ? hist[x] : 0;
                    int start = x;
                    while (stack.Count > 0 && stack[stack.Count - 1].h > cur)
                    {
                        var (s, hgt) = stack[stack.Count - 1];
                        stack.RemoveAt(stack.Count - 1);
                        int area = hgt * (x - s);
                        if (area > bestArea) { bestArea = area; best = new CellRect(R.I0 + s, j - hgt + 1, R.I0 + x, j + 1); }
                        start = s;
                    }
                    if (stack.Count == 0 || stack[stack.Count - 1].h < cur) stack.Add((start, cur));
                }
            }
            return best;
        }

        static List<(string side, int r0, int r1)> Access(RoomLayout lay, CellRect F, string need)
        {
            var o = new List<(string, int, int)>();
            foreach (char sc in SENW)
            {
                string side = sc.ToString();
                var cells = new List<Cell>();
                if (side == "S" || side == "N") for (int i = F.I0; i < F.I1; i++) cells.Add((i, side == "S" ? F.J0 - 1 : F.J1));
                else for (int j = F.J0; j < F.J1; j++) cells.Add((side == "W" ? F.I0 - 1 : F.I1, j));
                (int a, int b)? best = null;
                int? run = null;
                for (int n = 0; n <= cells.Count; n++)
                {
                    bool good = n < cells.Count && lay.Lane.TryGetValue(cells[n], out var k) && Pass.Index(k) <= Pass.Index(need);
                    if (good && run == null) run = n;
                    if (!good && run != null)
                    {
                        if (best == null || n - run.Value > best.Value.b - best.Value.a) best = (run.Value, n);
                        run = null;
                    }
                }
                if (best != null) o.Add((side, best.Value.a, best.Value.b));
            }
            return o;
        }

        /// <summary>以出入邊為基準的局部座標：u 沿邊、v 往深處。</summary>
        static (int A, int Dp, Func<int, int, int, int, CellRect> to) Local(CellRect F, string side)
        {
            switch (side)
            {
                case "S": return (F.W, F.D, (u0, v0, u1, v1) => new CellRect(F.I0 + u0, F.J0 + v0, F.I0 + u1, F.J0 + v1));
                case "N": return (F.W, F.D, (u0, v0, u1, v1) => new CellRect(F.I0 + u0, F.J1 - v1, F.I0 + u1, F.J1 - v0));
                case "W": return (F.D, F.W, (u0, v0, u1, v1) => new CellRect(F.I0 + v0, F.J0 + u0, F.I0 + v1, F.J0 + u1));
                default: return (F.D, F.W, (u0, v0, u1, v1) => new CellRect(F.I1 - v1, F.J0 + u0, F.I1 - v0, F.J0 + u1));
            }
        }

        static int ItemH(string name, Room room)
        {
            if (name == "cell_row") return Math.Min(8, room.H / 2) * 2;
            return Math.Min(SPEC[name].h.Value, room.H);
        }

        static readonly Dictionary<(string, int), string> LR = new Dictionary<(string, int), string>
        {
            [("S", 1)] = "E", [("S", -1)] = "W", [("N", 1)] = "E", [("N", -1)] = "W",
            [("W", 1)] = "N", [("W", -1)] = "S", [("E", 1)] = "N", [("E", -1)] = "S",
        };

        static bool Fill(RoomLayout lay, CellRect F, Rng rng)
        {
            var room = lay.Room;
            var names = new List<string>();
            foreach (var s in KINDS[room.Kind].specs)
            {
                if (s is string[] grp) { var l = grp.ToList(); rng.Shuffle(l); names.AddRange(l); }
                else names.Add((string)s);
            }
            foreach (var name in names)
            {
                var sp = SPEC[name];
                int a = Pass.Width(sp.cls), d = sp.d;
                if (room.H < sp.minh) continue;
                var acc = Access(lay, F, sp.cls);
                if (acc.Count == 0) continue;
                acc = acc.OrderBy(s => (-(s.r1 - s.r0), SideIdx(s.side))).ToList();
                var (side, r0, r1) = acc[0];
                var (A_full, Dp, toRect) = Local(F, side);
                int A = r1 - r0;
                int h = ItemH(name, room);
                int lo = sp.lo, hi = sp.hi;
                string faceIn = side;
                bool placed = false;
                if (sp.pair)                                               // 組裝塔：[對接架 1][泊位 a][對接架 1]
                {
                    int unit = 2 * d + a;
                    int u = r0;
                    while (r1 - u >= unit && Dp >= lo)
                    {
                        lay.Aisles.Add((toRect(u + d, 0, u + d + a, Dp), sp.cls));
                        Mark(lay, toRect(u + d, 0, u + d + a, Dp).Cells(), sp.cls);
                        int v = 0;
                        while (Dp - v >= lo)
                        {
                            int l = rng.Range(lo, Math.Min(hi, Dp - v));
                            lay.Items.Add(new RoomItem(name, toRect(u, v, u + unit, v + l), room.K, h, side,
                                new List<CellRect> { toRect(u, v, u + d, v + l), toRect(u + unit - d, v, u + unit, v + l) },
                                new Dictionary<string, object> { ["axis"] = side == "S" || side == "N" ? "y" : "x" }));
                            placed = true;
                            v += l + 2;
                        }
                        u += unit + 1;
                    }
                }
                else if (A >= d + a && Dp >= Math.Max(lo, 2 * d))            // 條帶：走道垂直出入邊
                {
                    int u = r0;
                    var cols = new List<(int u0, int u1, int sgn)>();
                    var newAisles = new List<CellRect>();
                    while (true)
                    {
                        int aa = a + (r1 - u >= 2 * d + a + 1 && rng.Chance(0.25) ? 1 : 0);
                        if (r1 - u >= 2 * d + aa)
                        {
                            cols.Add((u, u + d, +1)); cols.Add((u + d + aa, u + 2 * d + aa, -1));
                            newAisles.Add(toRect(u + d, 0, u + d + aa, Dp));
                            u += 2 * d + aa;
                        }
                        else if (r1 - u >= d + a)
                        {
                            cols.Add((u, u + d, +1));
                            newAisles.Add(toRect(u + d, 0, u + d + a, Dp));
                            break;
                        }
                        else break;
                    }
                    foreach (var ar in newAisles) { lay.Aisles.Add((ar, sp.cls)); Mark(lay, ar.Cells(), sp.cls); }
                    for (int n = 0; n < cols.Count; n++)
                    {
                        var (u0, u1, sgn) = cols[n];
                        var crng = rng.Fork($"col{n}");
                        if (cols.Count > 2 && crng.Chance(0.12)) { lay.Dead.Add(toRect(u0, 0, u1, Dp)); continue; }
                        int v = Dp - 1 >= lo && crng.Chance(0.3) ? 1 : 0;
                        int end = Dp - (Dp - v - 1 >= lo && crng.Chance(0.3) ? 1 : 0);
                        if (v != 0) lay.Dead.Add(toRect(u0, 0, u1, v));
                        if (end < Dp) lay.Dead.Add(toRect(u0, end, u1, Dp));
                        while (end - v >= lo)
                        {
                            int l = crng.Range(lo, Math.Min(hi, end - v));
                            int rest = end - v - l;
                            if (0 < rest && rest < lo && l + rest <= hi) l += rest;
                            var meta = new Dictionary<string, object>();
                            if (VARIANTS.TryGetValue(name, out var vs)) meta["variant"] = crng.Choice(vs);
                            meta["access"] = side;
                            meta["v0"] = v;
                            lay.Items.Add(new RoomItem(name, toRect(u0, v, u1, v + l), room.K, h, LR[(side, sgn)], null, meta));
                            placed = true;
                            v += l;
                        }
                        if (v < end) lay.Dead.Add(toRect(u0, v, u1, end));
                    }
                }
                else if (Dp >= d && A >= lo)                                  // 沿出入邊排一排
                {
                    int u = 0;
                    while (A - u >= lo)
                    {
                        int l = rng.Range(lo, Math.Min(hi, A - u));
                        var meta = new Dictionary<string, object>();
                        if (VARIANTS.TryGetValue(name, out var vs)) meta["variant"] = rng.Choice(vs);
                        lay.Items.Add(new RoomItem(name, toRect(r0 + u, 0, r0 + u + l, d), room.K, h, faceIn, null, meta));
                        placed = true;
                        u += l;
                    }
                }
                if (placed) return true;
            }
            lay.Dead.Add(F);
            return false;
        }

        static RoomLayout Core(RoomLayout lay)
        {
            var room = lay.Room;
            var R = room.Rect;
            if (Math.Min(R.W, R.D) < 2 || Math.Max(R.W, R.D) < 5) throw new RoomGenException($"樓梯核心 {room.Id} 至少要 2 × 5 格");
            bool ns = R.D >= R.W;
            var well = ns ? new CellRect(R.I0, R.J0, R.I0 + 2, R.J0 + 4) : new CellRect(R.I0, R.J0, R.I0 + 4, R.J0 + 2);
            string dir = ns ? "N" : "E";
            CellRect lift = null;
            if ((ns ? R.W : R.D) >= 3)
                lift = ns ? new CellRect(R.I0 + 2, R.J0, R.I0 + 3, R.J0 + 1) : new CellRect(R.I0, R.J0 + 2, R.I0 + 1, R.J0 + 3);
            var stops = Py.RangeList(room.K, room.K + room.H, 2);
            var blocked = new HashSet<Cell>(well.Cells());
            if (lift != null) blocked.UnionWith(lift.Cells());
            var landing = R.Cells().Where(c => !blocked.Contains(c)).ToList();
            Mark(lay, landing, "person");
            foreach (var k in stops.Skip(1))
                foreach (var c in landing) lay.Platforms.Add((new CellRect(c.Item1, c.Item2, c.Item1 + 1, c.Item2 + 1), k));
            for (int i = 0; i + 1 < stops.Count; i++)
            {
                lay.Connectors.Add(new RoomConnector($"{room.Id}_S{stops[i]}", "stairwell", well, stops[i], stops[i + 1], dir));
                if (lift != null) lay.Connectors.Add(new RoomConnector($"{room.Id}_E{stops[i]}", "elevator", lift, stops[i], stops[i + 1], dir));
            }
            lay.Items.Add(new RoomItem("stairwell", well, room.K, room.H, dir, null, new Dictionary<string, object> { ["stops"] = stops }));
            if (lift != null) lay.Items.Add(new RoomItem("elevator", lift, room.K, room.H, dir, null, new Dictionary<string, object> { ["stops"] = stops }));
            lay.MetaStops = stops;
            return lay;
        }

        static void Bands(RoomLayout lay, Rng rng)
        {
            var room = lay.Room;
            var R = room.Rect;
            int n = BANDS.TryGetValue(room.Kind, out var nb) ? nb : 0;
            var big = BigSides(room);
            var sides = SENW.Select(c => c.ToString()).Where(sd => !room.Open.Contains(sd)).ToList();
            rng.Shuffle(sides);
            sides = sides.OrderBy(sd => (big.Contains(sd) ? 1 : 0, -(sd == "S" || sd == "N" ? R.W : R.D))).ToList();
            foreach (var side in sides.Take(n))
            {
                var row = new List<Cell>();
                if (side == "S") for (int i = R.I0; i < R.I1; i++) row.Add((i, R.J0));
                else if (side == "N") for (int i = R.I0; i < R.I1; i++) row.Add((i, R.J1 - 1));
                else if (side == "W") for (int j = R.J0; j < R.J1; j++) row.Add((R.I0, j));
                else for (int j = R.J0; j < R.J1; j++) row.Add((R.I1 - 1, j));
                var run = new List<Cell>();
                for (int x = 0; x <= row.Count; x++)
                {
                    if (x < row.Count && !lay.Lane.ContainsKey(row[x]) && !lay.Reserved.Contains(row[x])) { run.Add(row[x]); continue; }
                    if (run.Count >= 2)
                    {
                        lay.Bands.Add((CellsRect(run), side));
                        lay.Reserved.UnionWith(run);
                    }
                    run = new List<Cell>();
                }
            }
        }

        static HashSet<string> BigSides(Room room)
        {
            return new HashSet<string>(room.Ports.Where(p => p.IsWall && p.K == room.K && (p.Kind == "tarasque" || p.Kind == "heavy" || p.Kind == "light"))
                                                 .Select(p => p.Side));
        }

        // -------------------------------------------------------------------
        // 夾層支援樓 v2、中間空域、上半部
        // -------------------------------------------------------------------
        /// <summary>以牆為基準的局部座標：u 沿牆（照 Port 的數法）、v 從牆往內。</summary>
        public static (int L, int D, Func<int, int, Cell> at) WallFrame(CellRect R, string side)
        {
            switch (side)
            {
                case "S": return (R.W, R.D, (u, v) => (R.I0 + u, R.J0 + v));
                case "N": return (R.W, R.D, (u, v) => (R.I0 + u, R.J1 - 1 - v));
                case "W": return (R.D, R.W, (u, v) => (R.I0 + v, R.J0 + u));
                default: return (R.D, R.W, (u, v) => (R.I1 - 1 - v, R.J0 + u));
            }
        }

        static CellRect CellsRect(List<Cell> cells)
        {
            return new CellRect(cells.Min(c => c.Item1), cells.Min(c => c.Item2), cells.Max(c => c.Item1) + 1, cells.Max(c => c.Item2) + 1);
        }

        /// <summary>從 starts 用最短路接到最近的車道（不穿過保留格），路徑標成人員車道。</summary>
        static bool LinkPerson(RoomLayout lay, List<Cell> starts, CellRect R)
        {
            var prev = new Dictionary<Cell, Cell?>();
            foreach (var c in starts) prev[c] = null;
            var queue = new List<Cell>(starts);
            int qi = 0;
            Cell? goal = null;
            while (qi < queue.Count)
            {
                var c = queue[qi++];
                if (lay.Lane.ContainsKey(c)) { goal = c; break; }
                foreach (var (dx, dy) in Dirs4)
                {
                    Cell q = (c.Item1 + dx, c.Item2 + dy);
                    if (In(R, q) && !prev.ContainsKey(q) && !lay.Reserved.Contains(q)) { prev[q] = c; queue.Add(q); }
                }
            }
            if (goal == null) return false;
            for (Cell? g = goal; g != null; g = prev[g.Value])
                if (!lay.Lane.ContainsKey(g.Value)) lay.Lane[g.Value] = "person";
            return true;
        }

        /// <summary>大廳中間的空域：每邊往內縮 20%、至少 3 格。房間太小就沒有。</summary>
        public static CellRect CenterRect(CellRect R)
        {
            int di = Math.Max(CENTER_MIN, -Py.Div(-R.W * 2, 10));
            int dj = Math.Max(CENTER_MIN, -Py.Div(-R.D * 2, 10));
            if (R.W - 2 * di < 1 || R.D - 2 * dj < 1) return null;
            return new CellRect(R.I0 + di, R.J0 + dj, R.I1 - di, R.J1 - dj);
        }

        static bool MezzBuild(RoomLayout lay, Rng rng)
        {
            var room = lay.Room;
            var R = room.Rect;
            var floors = new List<int>();
            for (int i = 1; i <= MEZZ_FLOORS; i++)
                if (MEZZ_STOREY * i <= Math.Min(room.H - MEZZ_STOREY, room.H * 6 / 10)) floors.Add(room.K + MEZZ_STOREY * i);
            if (floors.Count == 0) return false;
            var big = BigSides(room);
            var sides = SENW.Select(c => c.ToString()).Where(sd => !room.Open.Contains(sd)).ToList();
            rng.Shuffle(sides);
            sides = sides.OrderBy(sd => (big.Contains(sd) ? 1 : 0, -(sd == "S" || sd == "N" ? R.W : R.D))).ToList();
            foreach (var side in sides)
            {
                var (L, D, at) = WallFrame(R, side);
                if (D < 6) continue;
                bool Free(int u, int v) { var c = at(u, v); return !lay.Lane.ContainsKey(c) && !lay.Reserved.Contains(c); }
                var runs = new List<List<int>>();
                var run0 = new List<int>();
                for (int u = 0; u <= L; u++)
                {
                    if (u < L && Free(u, 0) && Free(u, 1)) { run0.Add(u); continue; }
                    if (run0.Count >= 4) runs.Add(run0);
                    run0 = new List<int>();
                }
                runs = runs.OrderBy(r => -r.Count).ToList();
                foreach (var runAll in runs)
                {
                    var run = runAll.Take(MEZZ_MAX).ToList();
                    int first = run[0], last = run[run.Count - 1];
                    var ends = new List<(string end, int u0)> { ("lo", first), ("hi", last - 1) };
                    if (rng.Chance(0.5)) ends.Reverse();
                    foreach (var (end, u0) in ends)
                    {
                        var st = new List<Cell> { at(u0, 2), at(u0 + 1, 2) };
                        if (st.Any(c => lay.Lane.ContainsKey(c) || lay.Reserved.Contains(c))) continue;
                        var block = new List<Cell>();
                        foreach (var u in run) { block.Add(at(u, 0)); block.Add(at(u, 1)); }
                        var savedLane = new Dictionary<Cell, string>(lay.Lane);
                        var savedRes = new HashSet<Cell>(lay.Reserved);
                        lay.Reserved.UnionWith(block);
                        lay.Reserved.UnionWith(st);
                        List<Cell> front;
                        if (0 < u0 && u0 + 2 < L) front = new List<Cell> { at(u0 - 1, 2), at(u0 + 2, 2) };
                        else front = u0 == 0 ? new List<Cell> { at(u0 + 2, 2) } : new List<Cell> { at(u0 - 1, 2) };
                        front.Add(at(u0, 3)); front.Add(at(u0 + 1, 3));
                        front = front.Where(c => In(R, c)).ToList();
                        if (!LinkPerson(lay, front, R)) { lay.Reserved = savedRes; lay.Lane = savedLane; continue; }
                        // 坡道：樓梯的另一端，沿牆 5 格（4 格坡 + 1 格頂平台），1 格寬（v 2）；坡腳接回車道
                        CellRect ramp = null;
                        string rampUp = null;
                        if (run.Count >= 2 + RAMP_LEN + 1)
                        {
                            List<int> us;
                            string up;
                            int foot;
                            if (end == "lo") { us = Py.RangeList(last - RAMP_LEN, last + 1); up = "+"; foot = last - RAMP_LEN - 1; }
                            else { us = Py.RangeList(first, first + RAMP_LEN + 1); up = "-"; foot = first + RAMP_LEN + 1; }
                            var cells = us.Select(u => at(u, 2)).ToList();
                            if (!cells.Any(c => lay.Lane.ContainsKey(c) || lay.Reserved.Contains(c)) && 0 <= foot && foot < L)
                            {
                                var s2l = new Dictionary<Cell, string>(lay.Lane);
                                var s2r = new HashSet<Cell>(lay.Reserved);
                                lay.Reserved.UnionWith(cells);
                                if (LinkPerson(lay, new List<Cell> { at(foot, 2) }, R)) { ramp = CellsRect(cells); rampUp = up; }
                                else { lay.Reserved = s2r; lay.Lane = s2l; }
                            }
                        }
                        var offices = new List<(string, CellRect, int)>();
                        for (int fi = 1; fi < floors.Count - 1; fi++)
                        {
                            int k = floors[fi];
                            int n = 0, u = first;
                            while (u < last + 1)
                            {
                                int l = last + 1 - u != 3 ? 2 : 3;
                                l = Math.Min(l, last + 1 - u);
                                var oc = new List<Cell>();
                                for (int x = u; x < u + l; x++) oc.Add(at(x, 0));
                                offices.Add(($"{room.Id}.m{k}o{n}", CellsRect(oc), k));
                                n++;
                                u += l;
                            }
                        }
                        var mz = new Mezz
                        {
                            Rect = CellsRect(block), Side = side, Floors = floors, Stair = CellsRect(st), StairEnd = end,
                            Offices = offices, Ramp = ramp, RampUp = rampUp,
                            Combat = ramp != null ? new List<int> { floors[0] } : new List<int>(),
                        };
                        lay.MezzList.Add(mz);
                        lay.Bands.Add((mz.Rect, side));
                        return true;
                    }
                }
            }
            return false;
        }

        static void CenterClear(RoomLayout lay)
        {
            var C = CenterRect(lay.Room.Rect);
            lay.Center = C;
            if (C == null) return;
            var keep = new List<RoomItem>();
            foreach (var it in lay.Items)
            {
                if (it.Rect.Overlaps(C) && it.K + it.H > lay.Room.K + CENTER_H)
                {
                    if (it.Kind == "cell_row") it.H = CENTER_H;
                    else { lay.Dead.Add(it.Rect); continue; }
                }
                keep.Add(it);
            }
            lay.Items = keep;
        }

        static int Ceil5(double x) { return -Py.Div(-(int)Math.Floor(x), 5) * 5; }

        static void Upper(RoomLayout lay, Rng rng)
        {
            var room = lay.Room;
            var R = room.Rect;
            int H = room.H * 5;
            int topItems = lay.Items.Select(it => (it.K + it.H - room.K) * 5).DefaultIfEmpty(0).Max();
            topItems = Math.Max(topItems, 0);
            int mzTop = lay.MezzList.Select(mz => (mz.Floors[mz.Floors.Count - 1] - room.K) * 5).DefaultIfEmpty(0).Max();
            mzTop = Math.Max(mzTop, 0);
            var axes = (R.W >= R.D ? new[] { "x", "y" } : new[] { "y", "x" })
                       .Where(ax => ax == "x" ? !room.Open.Contains("S") && !room.Open.Contains("N")
                                              : !room.Open.Contains("E") && !room.Open.Contains("W")).ToList();
            lay.Crane = null;
            lay.Catwalk = null;
            if (Math.Min(R.W, R.D) >= 4 && axes.Count > 0)
            {
                double b = Math.Max(Math.Max(topItems + 15, 0.55 * H), lay.MezzList.Count > 0 ? mzTop + 20 : 0);
                int zr = Ceil5(b);
                if (zr + 15 <= H) lay.Crane = new CraneSpec { Zr = zr, Axis = axes[0], Park = rng.Choice(new[] { "lo", "hi" }) };
            }
            if (lay.MezzList.Count > 0)
            {
                int zc = lay.Crane != null ? lay.Crane.Zr + 10 : Ceil5(Math.Max(mzTop + 20, 0.55 * H));
                if (zc <= H - 5) lay.Catwalk = zc;
            }
        }

        public static RoomLayout Generate(Room room, Rng rng)
        {
            var lay = new RoomLayout(room);
            if (room.Kind == "core") return Core(lay);
            Lanes(lay);
            if (room.Kind == "machine" || !MezzBuild(lay, rng.Fork("mezz"))) Bands(lay, rng.Fork("bands"));
            var R = room.Rect;
            int n = 0;
            while (true)
            {
                var used = new HashSet<Cell>(lay.Lane.Keys);
                used.UnionWith(lay.Reserved);
                foreach (var it in lay.Items) used.UnionWith(it.Rect.Cells());
                foreach (var dr in lay.Dead) used.UnionWith(dr.Cells());
                foreach (var pr in lay.Platforms) used.UnionWith(pr.rect.Cells());
                var free = new HashSet<Cell>(R.Cells().Where(c => !used.Contains(c)));
                var F = LargestRect(free, R);
                if (F == null) break;
                Fill(lay, F, rng.Fork($"fill{n}"));
                n++;
            }
            CenterClear(lay);
            Upper(lay, rng.Fork("upper"));
            return lay;
        }
    }
}
