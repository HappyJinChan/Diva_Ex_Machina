// Diva Ex Machina - 城市生成器（對應 Python：DEM_City.py）
// 輸入高度圖 grid[y][x]（y 往北），1 格 = 10 m，數值 0～255：0 空地，其他 = 建築，高度 = 數值 × 2 m（四捨五入到 10 m）。
// 相連的非零格子是一棟建築；同數值的區域是一個量體，再切成矩形。
// 可以只生成一區（region）：管線橋、格構塔都是逐棟、逐格用自己的亂數決定，分區生成跟整張一起生成結果一樣。
using System;
using System.Collections.Generic;
using System.Linq;

namespace DivaExMachina.City10
{
    [Serializable]
    public class CityBuilding
    {
        public string Kind;          // factory、tower、frame、low
        public object Desc;          // Shell、TowerSet 或 FrameTower
        public int Ox, Oy;           // 描述的原點在城市裡的位置（公尺）
        public int Height;
        public CityBuilding(string kind, object desc, int ox, int oy, int height) { Kind = kind; Desc = desc; Ox = ox; Oy = oy; Height = height; }
        public string Name => Desc is Shell s ? s.Name : Desc is TowerSet t ? t.Name : ((FrameTower)Desc).Name;
    }

    [Serializable]
    public class CityDesc
    {
        public string Name;
        public int W, D;
        public I4 Region;            // 這次生成的範圍（格子座標，半開區間）
        public List<CityBuilding> Buildings = new List<CityBuilding>();
        public List<string> Warnings = new List<string>();
        public List<(int x0, int y0, int x1, int y1, int z)> Links = new List<(int, int, int, int, int)>();
        public List<(int cx, int cy, int h)> Masts = new List<(int, int, int)>();
    }

    /// <summary>高度圖：Grid[y, x]，y = 0 是最南一排。</summary>
    public class HeightMap
    {
        public readonly int Nx, Ny;
        public readonly byte[] Cells;
        public HeightMap(int nx, int ny) { Nx = nx; Ny = ny; Cells = new byte[nx * ny]; }
        public int this[int x, int y]
        {
            get => Cells[y * Nx + x];
            set => Cells[y * Nx + x] = (byte)value;
        }
    }

    public static class CityGen
    {
        public const int M_PER_LEVEL = 2;
        public const int MARGIN = 40;
        public const double LINK_P = 0.25;
        public const double MAST_P = 0.0045;

        public static int HeightOf(int v) { return Math.Max(20, (int)(v * M_PER_LEVEL / 10.0 + 0.5) * 10); }

        static int CellCmp((int x, int y) a, (int x, int y) b) { return a.y != b.y ? a.y.CompareTo(b.y) : a.x.CompareTo(b.x); }

        static List<(int, int)> SortYX(IEnumerable<(int, int)> cells)
        {
            var l = cells.ToList();
            l.Sort((a, b) => CellCmp(a, b));
            return l;
        }

        public static List<List<(int, int)>> Components(IEnumerable<(int, int)> cells)
        {
            var left = new HashSet<(int, int)>(cells);
            var outl = new List<List<(int, int)>>();
            foreach (var c in SortYX(left))
            {
                if (!left.Contains(c)) continue;
                left.Remove(c);
                var grp = new List<(int, int)> { c };
                var stack = new Stack<(int, int)>();
                stack.Push(c);
                while (stack.Count > 0)
                {
                    var (x, y) = stack.Pop();
                    foreach (var q in new[] { (x + 1, y), (x - 1, y), (x, y + 1), (x, y - 1) })
                        if (left.Contains(q)) { left.Remove(q); grp.Add(q); stack.Push(q); }
                }
                outl.Add(SortYX(grp));
            }
            return outl;
        }

        /// <summary>把一塊區域切成矩形（格子座標，半開區間）：每次切掉面積最大的那塊。</summary>
        public static List<I4> RectsOf(IEnumerable<(int, int)> cells)
        {
            var left = new HashSet<(int, int)>(cells);
            var outl = new List<I4>();
            while (left.Count > 0)
            {
                (int area, int x, int y, int w, int h)? best = null;
                foreach (var (x, y) in SortYX(left))
                {
                    int wmax = 0;
                    while (left.Contains((x + wmax, y))) wmax++;
                    int h = 0, w = wmax;
                    while (w != 0)
                    {
                        h++;
                        if (best == null || w * h > best.Value.area) best = (w * h, x, y, w, h);
                        int ww = 0;
                        while (ww < w && left.Contains((x + ww, y + h))) ww++;
                        w = ww;
                    }
                }
                var b = best.Value;
                outl.Add(new I4(b.x, b.y, b.x + b.w, b.y + b.h));
                for (int i = 0; i < b.w; i++) for (int j = 0; j < b.h; j++) left.Remove((b.x + i, b.y + j));
            }
            return outl;
        }

        // ---------------------------------------------------------------- 一棟建築

        static readonly string[] SawGable = { "saw", "gable" };
        static readonly string[] Crowns = { "flat", "pent", "spire" };
        /// <summary>工廠主體屋頂的比例（拱頂放不下時退成平屋頂）。Jin 2026-11-16：平屋頂要佔多數。</summary>
        static readonly (string, int)[] MainRoof = { ("flat", 50), ("saw", 20), ("gable", 15), ("vault", 15) };
        /// <summary>建築放大倍數（Jin 2026-11-16：全部 ×2，規劃圖 v4 起）。多高算大廈、多大算工廠跟著放大。</summary>
        public const int Scale = 2;
        public const int TowerTop = 100 * Scale;
        public const int FactoryArea = 4800 * Scale * Scale;

        static Shell MakeFactory(Rng rng, string name, List<(I4 rc, int H)> parts)
        {
            int main = 0;
            for (int i = 1; i < parts.Count; i++)
            {
                var a = parts[i]; var b = parts[main];
                int aa = a.rc.W * a.rc.H, ab = b.rc.W * b.rc.H;
                if (a.H > b.H || (a.H == b.H && aa > ab)) main = i;
            }
            string sec = rng.Choice(SawGable);
            string mroof = rng.Weighted(MainRoof);
            var masses = new List<Mass>();
            for (int i = 0; i < parts.Count; i++)
            {
                var (rc, H) = parts[i];
                int w = rc.W, d = rc.H;
                Roof roof = Roof.MakeFlat();
                int wall = H;
                if (i == main && mroof == "vault")
                {
                    foreach (int R in new[] { 20, 10 })
                    {
                        var axes = new List<string>();
                        if (Py.Mod(d, 2 * R) == 0) axes.Add("X");
                        if (Py.Mod(w, 2 * R) == 0) axes.Add("Y");
                        if (axes.Count > 0 && H - R >= 20 && Math.Min(w, d) >= 2 * R)
                        {
                            string ax = axes.Contains("X") && (w >= d || !axes.Contains("Y")) ? "X" : "Y";
                            roof = Roof.MakeVault(ax, R);
                            wall = H - R;
                            break;
                        }
                    }
                }
                else if ((i != main || mroof != "flat") && Math.Min(w, d) >= 30 && H >= 30)
                {
                    if ((i == main ? mroof : sec) == "gable" && (Py.Mod(w, 20) == 0 || Py.Mod(d, 20) == 0))
                    {
                        string ridge = Py.Mod(w, 20) == 0 && (d >= w || Py.Mod(d, 20) != 0) ? "Y" : "X";
                        roof = Roof.MakeGable(ridge);
                        wall = H - 10;
                    }
                    else
                    {
                        roof = Roof.MakeSaw("N");
                        wall = H - 10;
                    }
                }
                int dark = wall > 20 ? Math.Max(20, wall - rng.Choice(new[] { 10, 20 })) : wall;
                masses.Add(new Mass($"{i}_{(i == main ? "組裝" : "加工")}", rc, wall, dark, roof));
            }
            var shell = new Shell(name, masses);
            shell.Glass = rng.Chance(0.15);
            shell.Buttress = !shell.Glass && rng.Chance(0.5);
            var sides = new[] { "S", "E", "W", "N" };
            foreach (var m in masses)
            {
                var used = new HashSet<(string, int)>();
                bool asm = m.Name.Contains("組裝");
                if (asm && Math.Min(m.W, m.D) >= 40 && m.Dark >= 30)
                    m.Crane = new[] { m.Dark - 5, rng.Range(2, Py.Div(Math.Max(m.W, m.D), 10) - 2) * 10 };
                var opts = asm ? new[] { ("W-HD-40", 4, 40), ("W-HD-20", 2, 20) } : new[] { ("W-HD-20", 2, 20) };
                foreach (var (dname, span, hd) in opts)
                    if (hd <= m.Dark && Factory.PutDoor(rng, shell, m, sides, dname, span, used)) break;
                if (rng.Chance(0.6)) Factory.PutDoor(rng, shell, m, sides, "W-10-DR", 1, used);
            }
            return shell;
        }

        static bool BaseOk(Tier t, int span) { return Tower.Straight(t, 0) >= span + 2; }

        static TowerSet MakeTowers(Rng rng, string name, List<(I4 rc, int H)> parts, bool low)
        {
            string style = Tower.PickStyle(rng);
            int lob = low ? 10 : 20;
            int top = parts.Max(p => p.H);
            if (parts.Count == 1)
            {
                var (r, H) = parts[0];
                int w = r.W, d = r.H;
                var cs = new[] { 10, 20, 30 }.Where(v => Math.Min(w, d) - 2 * v >= 20).ToList();
                I4 cuts = I4.Zero;
                if (cs.Count > 0)
                {
                    string shape = rng.Weighted(new[] { ("rect", 2), ("oct", 4), ("diag", 2), ("front", 2) });
                    int c = rng.Choice(cs);
                    bool flip = rng.Chance(0.5);
                    cuts = Tower.MakeCuts(shape, c, flip);
                }
                string crown = low || Math.Min(w, d) < 40 ? "flat" : rng.Choice(Crowns);
                var bs = new Tier(r, 0, lob, "base", cuts);
                bool big = !low && BaseOk(bs, 2);
                bs.Doors[0] = new List<DoorSpec> { new DoorSpec(Tower.DoorAt(bs, 0, big ? 2 : 1), big ? "W-HD-20_Open" : "W-10-DR_Open") };
                var blk = Tower.MakeBlock(rng, r.A, r.B, w, d, lob, H, style, crown, !low && H >= 120, cuts);
                blk.Tiers.Insert(0, bs);
                Tower.RoofItems(rng, blk);
                if (!low) Tower.AddRefuge(rng, new List<Block> { blk });
                return new TowerSet(name, new List<Block> { blk });
            }
            var blocks = new List<Block>();
            for (int k = 0; k < parts.Count; k++)
            {
                var (rc, H) = parts[k];
                int w = rc.W, d = rc.H;
                var corners = new[] { (rc.A, rc.B), (rc.C, rc.B), (rc.C, rc.D), (rc.A, rc.D) };
                var cu = new int[4];
                for (int q = 0; q < 4; q++)
                {
                    var (px, py) = corners[q];
                    bool v = Math.Min(w, d) >= 40 && rng.Chance(0.5);
                    if (v)
                        for (int o = 0; o < parts.Count; o++)
                        {
                            var or = parts[o].rc;
                            if (o != k && or.A <= px && px <= or.C && or.B <= py && py <= or.D) { v = false; break; }
                        }
                    cu[q] = v ? 10 : 0;
                }
                var cuts = new I4(cu[0], cu[1], cu[2], cu[3]);
                var bs = new Tier(rc, 0, Math.Min(lob, H - 10), "base", cuts);
                if (H == top)
                    for (int s = 0; s < 4; s++) bs.Doors[s] = new List<DoorSpec> { new DoorSpec(Tower.DoorAt(bs, s, 1), "W-10-DR_Open") };
                string crown = H == top && !low && Math.Min(w, d) >= 40 ? rng.Choice(Crowns) : "flat";
                var blk = new Block(new List<Tier> { bs, new Tier(rc, bs.Z1, H, style, cuts) }, crown);
                Tower.RoofItems(rng, blk);
                blocks.Add(blk);
            }
            if (!low) Tower.AddRefuge(rng, blocks);
            return new TowerSet(name, blocks);
        }

        static FrameTower MakeFrame(Rng rng, string name, int W, int H, Func<int, int, int, int, bool> free)
        {
            int step = rng.Choice(new[] { 40, 50 });
            var decks = new List<int>();
            int nd = Math.Max(1, Py.Div(H - 100, step) + 1);
            for (int i = 0; i < nd; i++) decks.Add(100 + step * i);
            int c0 = Py.Div(W - 40, 2);
            var t = new FrameTower(name, W, 60, decks, new I4(c0, c0, c0 + 40, c0 + 40)) { Step = step, Crown = false };
            t.Cut = rng.Weighted(new[] { (0, 2), (10, 3), (20, 3) });
            int s = Py.Div(Py.Div(W - 2 * t.Cut, 10) - 4, 2);
            t.Doors[0] = new List<DoorSpec> { new DoorSpec(s, "W-HD-40_Open") };
            int mid = Py.Div(W - 20, 2);
            var spots = new List<(int, int)> { (mid, 0), (W - 20, mid), (mid, W - 20), (0, mid) };
            rng.Shuffle(spots);
            int np = rng.Range(1, Math.Min(4, Math.Max(1, decks.Count - 1)));
            for (int i = 0; i < np && i < spots.Count; i++)
                if (decks[i] + 30 <= decks[decks.Count - 1]) t.Pods.Add((spots[i].Item1, spots[i].Item2, decks[i] + 10));
            if (decks.Count > 2)
            {
                var inner = decks.GetRange(1, decks.Count - 2);
                if (rng.Chance(0.6) && free(0, -20, W, 0)) t.Pads.Add((0, rng.Choice(inner)));
                if (rng.Chance(0.6) && free(-20, 0, 0, W)) t.Pads.Add((3, rng.Choice(inner)));
            }
            if (free(W, 0, W + 20, W))
            {
                int lo = Math.Max(10, t.Cut);
                t.Shafts = rng.Chance(0.6) ? new List<int> { lo, W - 10 - lo } : new List<int> { lo };
                t.Stair = W >= 100 && rng.Chance(0.7);
            }
            if (rng.Chance(0.6) && free(0, W, W, W + 30))
            {
                int Hc = Py.Div(decks[decks.Count - 1] * 7, 100) * 10;
                var opts = new[] { new[] { 20, W - 20 }, new[] { 20 } };
                var rings = new List<int>();
                for (int i = 0; i < decks.Count; i += 2) if (decks[i] < Hc) rings.Add(decks[i]);
                foreach (int cx in opts[rng.Below(2)]) t.Chimneys.Add((cx, W + 20, Hc, rings.ToArray()));
            }
            return t;
        }

        // ---------------------------------------------------------------- 整座城市

        static List<(int, int)> Flood(HeightMap g, (int x, int y) c)
        {
            var grp = new List<(int, int)> { c };
            var stack = new Stack<(int, int)>();
            stack.Push(c);
            var seen = new HashSet<(int, int)> { c };
            while (stack.Count > 0)
            {
                var (x, y) = stack.Pop();
                foreach (var q in new[] { (x + 1, y), (x - 1, y), (x, y + 1), (x, y - 1) })
                    if (!seen.Contains(q) && 0 <= q.Item1 && q.Item1 < g.Nx && 0 <= q.Item2 && q.Item2 < g.Ny && g[q.Item1, q.Item2] != 0)
                    {
                        seen.Add(q); grp.Add(q); stack.Push(q);
                    }
            }
            return SortYX(grp);
        }

        static string ValidateDesc(string kind, object desc)
        {
            List<string> err = null;
            if (kind == "factory") err = MassUtil.Validate((Shell)desc);
            else if (kind == "tower" || kind == "low") err = Tower.Validate((TowerSet)desc);
            return err != null && err.Count > 0 ? err[0] : null;
        }

        /// <summary>region = 這次要生成的範圍（格子座標，半開區間），null = 整張圖。
        /// 一棟建築屬於它「最南一排最西邊那一格」所在的區；管線橋屬於發起的那棟，格構塔屬於它站的格子。</summary>
        public static CityDesc GenCity(HeightMap grid, long seed = 1, string name = "City", I4? region = null, int margin = MARGIN)
        {
            int nx = grid.Nx, ny = grid.Ny;
            var city = new CityDesc { Name = name, W = nx * 10, D = ny * 10 };
            var rg = region ?? new I4(0, 0, nx, ny);
            city.Region = rg;
            int wx0 = Math.Max(0, rg.A - margin), wy0 = Math.Max(0, rg.B - margin);
            int wx1 = Math.Min(nx, rg.C + margin), wy1 = Math.Min(ny, rg.D + margin);
            var claim = new HashSet<(int, int)>();
            bool Solid(int x, int y) => 0 <= x && x < nx && 0 <= y && y < ny && grid[x, y] != 0;

            var comps = new List<List<(int, int)>>();
            var seen = new HashSet<(int, int)>();
            for (int y = wy0; y < wy1; y++)
                for (int x = wx0; x < wx1; x++)
                    if (grid[x, y] != 0 && !seen.Contains((x, y)))
                    {
                        var grp = Flood(grid, (x, y));
                        foreach (var c in grp) seen.Add(c);
                        var (fx, fy) = grp[0];
                        if (wx0 <= fx && fx < wx1 && wy0 <= fy && fy < wy1) comps.Add(grp);
                    }
            comps.Sort((a, b) => CellCmp(a[0], b[0]));
            var pool = new List<CityBuilding>();
            foreach (var comp in comps)
            {
                var (fx, fy) = comp[0];
                bool mine = rg.A <= fx && fx < rg.C && rg.B <= fy && fy < rg.D;
                int bx = comp.Min(c => c.Item1), by = comp.Min(c => c.Item2);
                var rng = new Rng(seed).Fork($"b{bx},{by}");
                var parts = new List<(I4, int)>();
                var compset = new HashSet<(int, int)>(comp);
                foreach (int v in comp.Select(c => grid[c.Item1, c.Item2]).Distinct().OrderBy(v => v))
                    foreach (var reg in Components(comp.Where(c => grid[c.Item1, c.Item2] == v)))
                        foreach (var r in RectsOf(reg))
                        {
                            if (Math.Min(r.C - r.A, r.D - r.B) < 2)
                            {
                                if (mine) city.Warnings.Add($"({r.A},{r.B}) 有一塊只有 10 m 寬的碎片，丟掉了");
                                continue;
                            }
                            parts.Add((new I4((r.A - bx) * 10, (r.B - by) * 10, (r.C - bx) * 10, (r.D - by) * 10), HeightOf(v)));
                        }
                if (parts.Count == 0) continue;
                int top = parts.Max(p => p.Item2);
                int area = parts.Sum(p => p.Item1.W * p.Item1.H);
                string nm = $"B_{bx}_{by}";

                bool Free(int dx0, int dy0, int dx1, int dy1)
                {
                    var cs = new HashSet<(int, int)>();
                    for (int x = Py.Div(dx0, 10); x < Py.Div(dx1, 10); x++)
                        for (int y = Py.Div(dy0, 10); y < Py.Div(dy1, 10); y++) cs.Add((bx + x, by + y));
                    foreach (var (x, y) in cs) if (!(0 <= x && x < nx && 0 <= y && y < ny)) return false;
                    foreach (var (x, y) in cs)
                        for (int i = -1; i <= 1; i++)
                            for (int j = -1; j <= 1; j++)
                            {
                                var q = (x + i, y + j);
                                if (compset.Contains(q)) continue;
                                if (Solid(q.Item1, q.Item2) || claim.Contains(q)) return false;
                            }
                    foreach (var c in cs) claim.Add(c);
                    return true;
                }

                var (r0, H0) = parts[0];
                int W = r0.W;
                string kind;
                object desc;
                if (top >= TowerTop)
                {
                    if (parts.Count == 1 && W == r0.H && (W == 80 || W == 100 || W == 120) && H0 >= 180 && rng.Chance(0.5))
                    { kind = "frame"; desc = MakeFrame(rng, nm, W, H0, Free); }
                    else { kind = "tower"; desc = MakeTowers(rng, nm, parts, false); }
                }
                else if (area >= FactoryArea) { kind = "factory"; desc = MakeFactory(rng, nm, parts); }
                else { kind = "low"; desc = MakeTowers(rng, nm, parts, true); }
                string e = ValidateDesc(kind, desc);
                if (e != null)
                {
                    if (mine) city.Warnings.Add($"{nm}（{kind}）：{e}");
                    continue;
                }
                var bd = new CityBuilding(kind, desc, bx * 10, by * 10, top);
                pool.Add(bd);
                if (mine) city.Buildings.Add(bd);
            }
            MakeLinks(seed, city, pool);
            MakeMasts(seed, city, Solid, claim, nx, ny);
            return city;
        }

        static List<(int side, int p, int s0, int s1, int z0, int z1)> Faces(CityBuilding bd)
        {
            var blk = ((TowerSet)bd.Desc).Blocks[0];
            var foot = blk.Tiers[0].Rect;
            var outl = new List<(int, int, int, int, int, int)>();
            foreach (var t in blk.Tiers)
            {
                if (t.Style == "base") continue;
                foreach (var e in Tower.Outline(t))
                {
                    int side = e.Side;
                    if (side < 0) continue;
                    if ((side == 1 || side == 3) && t.Rect[side == 1 ? 2 : 0] == foot[side == 1 ? 2 : 0])
                        outl.Add((side, bd.Ox + e.A.x, bd.Oy + Math.Min(e.A.y, e.B.y), bd.Oy + Math.Max(e.A.y, e.B.y), t.Z0, t.Z1));
                    if ((side == 0 || side == 2) && t.Rect[side == 2 ? 3 : 1] == foot[side == 2 ? 3 : 1])
                        outl.Add((side, bd.Oy + e.A.y, bd.Ox + Math.Min(e.A.x, e.B.x), bd.Ox + Math.Max(e.A.x, e.B.x), t.Z0, t.Z1));
                }
            }
            return outl;
        }

        public static bool CanLink(CityBuilding b)
        {
            if (b.Kind != "tower" || b.Height < 150) return false;
            var ts = (TowerSet)b.Desc;
            return ts.Blocks.Count == 1 && !ts.Blocks[0].Tiers.Any(t => Tower.IsCivil(t.Style));
        }

        static bool LinkRoll(long seed, CityBuilding b) { return new Rng(seed).Fork($"l{b.Ox},{b.Oy}").Chance(LINK_P); }

        static void MakeLinks(long seed, CityDesc city, List<CityBuilding> pool)
        {
            var tall = pool.Where(CanLink).ToList();
            var tallSet = new HashSet<CityBuilding>(tall);
            foreach (var a in city.Buildings)
            {
                if (!tallSet.Contains(a)) continue;
                var rng = new Rng(seed).Fork($"l{a.Ox},{a.Oy}");
                if (!rng.Chance(LINK_P)) continue;
                var cands = new List<(int side, int p0, int p1, int s0, int s1, int z0, int z1)>();
                foreach (var c in tall)
                {
                    if (c == a || LinkRoll(seed, c)) continue;
                    foreach (var lo in Faces(a))
                    {
                        if (lo.side != 1 && lo.side != 2) continue;
                        foreach (var hi in Faces(c))
                        {
                            if (hi.side != (lo.side == 1 ? 3 : 0)) continue;
                            int gap = hi.p - lo.p;
                            int s0 = Math.Max(lo.s0, hi.s0), s1 = Math.Min(lo.s1, hi.s1);
                            int z0 = Math.Max(Math.Max(lo.z0, hi.z0), 60), z1 = Math.Min(lo.z1, hi.z1) - 20;
                            if (20 <= gap && gap <= 60 && s1 - s0 >= 10 && z1 >= z0)
                                cands.Add((lo.side, lo.p, hi.p, s0, s1, z0, z1));
                        }
                    }
                }
                rng.Shuffle(cands);
                foreach (var cd in cands)
                {
                    int s = Py.Div(cd.s0 + cd.s1 - 10, 20) * 10;
                    s = Math.Max(cd.s0, Math.Min(s, cd.s1 - 10));
                    var zs = Py.RangeList(Py.Div(cd.z0 + 9, 10) * 10, cd.z1 + 1, 10);
                    if (zs.Count == 0 || Py.Mod(s, 10) != 0) continue;
                    int z = zs[Py.Div(zs.Count * 2, 3)];
                    city.Links.Add(cd.side == 1 ? (cd.p0, s, cd.p1, s + 10, z) : (s, cd.p0, s + 10, cd.p1, z));
                    break;
                }
            }
        }

        static void MakeMasts(long seed, CityDesc city, Func<int, int, bool> solid, HashSet<(int, int)> claim, int nx, int ny)
        {
            var rg = city.Region;
            bool Taken(int x, int y) => solid(x, y) || claim.Contains((x, y));
            for (int y = Math.Max(1, rg.B); y < Math.Min(ny - 1, rg.D); y++)
                for (int x = Math.Max(1, rg.A); x < Math.Min(nx - 1, rg.C); x++)
                {
                    bool near = false;
                    for (int i = -1; i <= 1 && !near; i++) for (int j = -1; j <= 1; j++) if (Taken(x + i, y + j)) { near = true; break; }
                    if (near) continue;
                    bool close = false;
                    foreach (int i in new[] { -2, 2 }) foreach (int j in new[] { -2, 0, 2 }) if (Taken(x + i, y + j)) close = true;
                    if (!close) continue;
                    var rng = new Rng(seed).Fork($"m{x},{y}");
                    if (rng.Chance(MAST_P)) city.Masts.Add((x * 10 + 5, y * 10 + 5, rng.Range(3, 6) * 10));
                }
        }

        /// <summary>隨機高度圖（n × n 格）：先切街道，市中心的街廓分成幾塊地蓋大廈，外圍的街廓整塊蓋工廠。</summary>
        public static HeightMap RandomMap(long seed, int n = 100)
        {
            var rng = new Rng(seed).Fork("map");
            var g = new HeightMap(n, n);
            List<(int, int)> Cuts(int total)
            {
                var outl = new List<(int, int)>();
                int p = 2;
                while (p + 14 <= total - 2)
                {
                    int L = rng.Range(14, 28);
                    if (p + L > total - 2) L = total - 2 - p;
                    outl.Add((p, p + L));
                    p += L + rng.Range(3, 4);
                }
                return outl;
            }
            void Put(int x0, int y0, int x1, int y1, int v)
            {
                for (int y = y0; y < y1; y++) for (int x = x0; x < x1; x++) g[x, y] = v;
            }
            foreach (var (bx0, bx1) in Cuts(n))
                foreach (var (by0, by1) in Cuts(n))
                {
                    double cx = (bx0 + bx1) / 2.0 - n / 2.0, cy = (by0 + by1) / 2.0 - n / 2.0;
                    bool centre = Math.Sqrt(cx * cx + cy * cy) < n * 0.3;
                    int w = bx1 - bx0, d = by1 - by0;
                    if (!centre && rng.Chance(0.75))
                    {
                        int mw = Math.Min(w, rng.Range(8, 16)), md = Math.Min(d, rng.Choice(new[] { 4, 8, 12 }));
                        Put(bx0, by0, bx0 + mw, by0 + md, rng.Range(6, 9) * 5);
                        if (w - mw >= 4)
                        {
                            int x1 = Math.Min(bx1, bx0 + mw + rng.Range(4, 8));
                            Put(bx0 + mw, by0, x1, by0 + md, rng.Range(3, 5) * 5);
                        }
                        if (d - md >= 4 && rng.Chance(0.7))
                        {
                            int ww = Math.Min(mw, rng.Choice(new[] { 4, 6, 8 }));
                            int y1 = Math.Min(by1, by0 + md + rng.Range(4, 10));
                            Put(bx0, by0 + md, bx0 + ww, y1, rng.Range(3, 5) * 5);
                        }
                        continue;
                    }
                    int lw = rng.Range(5, 9), ld = rng.Range(5, 9);
                    int yy = by0;
                    while (yy + 4 <= by1)
                    {
                        int hgt = Math.Min(ld, by1 - yy);
                        int xx = bx0;
                        while (xx + 4 <= bx1)
                        {
                            int wid = Math.Min(lw, bx1 - xx);
                            int v = centre && rng.Chance(0.8) ? rng.Range(10, 40) * 5 : rng.Range(3, 8) * 5;
                            int r = rng.Below(10);
                            if (r < 5 || wid < 6 || hgt < 6)
                            {
                                int s = rng.Chance(0.4) ? Math.Min(wid, hgt) : 0;
                                Put(xx, yy, xx + (s != 0 ? s : wid), yy + (s != 0 ? s : hgt), v);
                            }
                            else if (r < 8)
                            {
                                Put(xx, yy, xx + wid, yy + Py.Div(hgt, 2), v);
                                Put(xx, yy + Py.Div(hgt, 2), xx + Py.Div(wid, 2), yy + hgt, Math.Max(15, v - rng.Range(2, 8) * 5));
                            }
                            else
                            {
                                Put(xx, yy, xx + wid - 2, yy + hgt, v);
                                int k = rng.Choice(new[] { 4, 5, 6 });
                                Put(xx + wid - 2, yy + 1, xx + wid, yy + hgt - 1, Math.Max(15, Py.Div(Py.Div(Py.Div(v * k, 10), 5) * 5, 1)));
                            }
                            xx += wid + 2;
                        }
                        yy += hgt + 2;
                    }
                }
            return g;
        }
    }
}
