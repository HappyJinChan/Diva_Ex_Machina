// Diva Ex Machina - 通天大廈外殼（對應 Python：DEM_Tower.py）
// FrameTower：工業鋼骨塔（Sample11 那型）。TowerSet：普通大廈，一棟或多棟 Block，每棟由下往上幾段 Tier。
// 面的編號：0 南、1 東、2 北、3 西（沿外框逆時針，建築在左手邊）。
using System;
using System.Collections.Generic;
using System.Linq;

namespace DivaExMachina.City10
{
    public class Pattern
    {
        public (int h, string kind)[] Layers;
        public int Piers;
        public bool Civil;
    }

    [Serializable]
    public class FrameTower
    {
        public string Name;
        public int W, Hb;
        public List<int> Decks;
        public I4 Core;
        public SortedDictionary<int, List<DoorSpec>> Doors = new SortedDictionary<int, List<DoorSpec>>();
        public List<(int x0, int y0, int z0)> Pods = new List<(int, int, int)>();
        public List<(int side, int z)> Pads = new List<(int, int)>();
        public List<int> Shafts = new List<int>();
        public bool Stair = false;
        public List<(int cx, int cy, int h, int[] rings)> Chimneys = new List<(int, int, int, int[])>();
        public bool Crown = true;
        public int Step = 50;
        public int Cut = 0;

        public FrameTower(string name, int w, int hb, List<int> decks, I4 core)
        { Name = name; W = w; Hb = hb; Decks = decks; Core = core; }
    }

    [Serializable]
    public class Tier
    {
        public I4 Rect;
        public int Z0, Z1;
        public string Style;
        public SortedDictionary<int, List<DoorSpec>> Doors = new SortedDictionary<int, List<DoorSpec>>();
        public I4 Cuts = I4.Zero;
        public int OpenStep = 0;

        public Tier(I4 rect, int z0, int z1, string style, I4? cuts = null)
        { Rect = rect; Z0 = z0; Z1 = z1; Style = style; if (cuts.HasValue) Cuts = cuts.Value; }
    }

    /// <summary>屋頂設備：("box", x0, y0, w, d, h, z)、("tank", cx, cy, 節數, z)、("mast", x, y, h, z)、("lattice", x0, y0, h, z)。</summary>
    [Serializable]
    public class RoofItem
    {
        public string Kind;
        public int[] V;
        public RoofItem(string kind, params int[] v) { Kind = kind; V = v; }
    }

    [Serializable]
    public class Block
    {
        public List<Tier> Tiers;
        public string Crown = "flat";
        public int Buttress = 0;
        public List<(int side, int seg)> Pipes = new List<(int, int)>();
        public List<RoofItem> Items = new List<RoofItem>();
        public Block(List<Tier> tiers, string crown = "flat") { Tiers = tiers; Crown = crown; }
    }

    [Serializable]
    public class Bridge
    {
        public int A, B, Y0, Width, Z;
        public Bridge(int a, int b, int y0, int width, int z) { A = a; B = b; Y0 = y0; Width = width; Z = z; }
    }

    [Serializable]
    public class TowerSet
    {
        public string Name;
        public List<Block> Blocks;
        public List<Bridge> Bridges = new List<Bridge>();
        public TowerSet(string name, List<Block> blocks) { Name = name; Blocks = blocks; }
    }

    public struct OutlineEdge
    {
        public (int x, int y) A, B;
        public int Side;             // 0～3；切角斜邊是 -1
    }

    public static class Tower
    {
        public static readonly Dictionary<string, Pattern> PATTERNS = new Dictionary<string, Pattern>
        {
            { "slit", new Pattern { Layers = new[] { (10, "ext"), (10, "slitv") }, Piers = 0 } },
            { "pier", new Pattern { Layers = new[] { (35, "ext"), (5, "dark") }, Piers = 10 } },
            { "bunker", new Pattern { Layers = new[] { (40, "dark"), (10, "ext") }, Piers = 20 } },
            { "deck", new Pattern { Layers = new[] { (10, "slith"), (10, "ext"), (5, "dark") }, Piers = 20 } },
            { "band", new Pattern { Layers = new[] { (10, "glass"), (5, "dark") }, Piers = 0, Civil = true } },
            { "glass", new Pattern { Layers = new[] { (30, "glass"), (10, "dark") }, Piers = 0, Civil = true } },
        };
        static readonly (string, int)[] STYLE_WEIGHTS = { ("slit", 3), ("pier", 3), ("bunker", 2), ("deck", 3), ("band", 1), ("glass", 1) };
        static readonly (string, int)[] SHAPES = { ("rect", 2), ("oct", 4), ("diag", 2), ("front", 2) };
        static readonly string[] CROWNS = { "flat", "pent", "spire" };

        public static bool IsCivil(string style) { return PATTERNS.TryGetValue(style, out var p) && p.Civil; }

        public static string PickStyle(Rng rng) { return rng.Weighted(STYLE_WEIGHTS); }

        public static List<OutlineEdge> Outline(Tier t)
        {
            var r = t.Rect; var c = t.Cuts;
            int sw = c.A, se = c.B, ne = c.C, nw = c.D;
            var pts = new (int, int)[]
            {
                (r.A + sw, r.B), (r.C - se, r.B), (r.C, r.B + se), (r.C, r.D - ne),
                (r.C - ne, r.D), (r.A + nw, r.D), (r.A, r.D - nw), (r.A, r.B + sw),
            };
            var outl = new List<OutlineEdge>();
            for (int i = 0; i < 8; i++)
            {
                var A = pts[i]; var B = pts[(i + 1) % 8];
                if (A != B) outl.Add(new OutlineEdge { A = A, B = B, Side = i % 2 == 0 ? i / 2 : -1 });
            }
            return outl;
        }

        public static int Straight(Tier t, int side)
        {
            var e = Outline(t).First(x => x.Side == side);
            return Py.Div(Math.Abs(e.B.x - e.A.x) + Math.Abs(e.B.y - e.A.y), 10);
        }

        public static List<(int z, int h, string kind)> Layers(Tier t)
        {
            var outl = new List<(int, int, string)>();
            if (t.Style == "base") { outl.Add((t.Z0, t.Z1 - t.Z0, "dark")); return outl; }
            var pat = PATTERNS[t.Style].Layers;
            var opens = t.OpenStep != 0 ? Py.RangeList(t.Z0 + t.OpenStep, t.Z1 - 29, t.OpenStep) : new List<int>();
            int z = t.Z0, i = 0;
            while (z < t.Z1)
            {
                if (opens.Contains(z)) { outl.Add((z, 10, "open")); z += 10; continue; }
                var (h, kind) = pat[i % pat.Length];
                h = Math.Min(h, t.Z1 - z);
                foreach (int o in opens) if (o > z) h = Math.Min(h, o - z);
                outl.Add((z, h, kind));
                z += h;
                i++;
            }
            return outl;
        }

        public static HashSet<int> BridgeLevels(Block blk)
        {
            var s = new HashSet<int>();
            foreach (var t in blk.Tiers)
                if (t.Style != "base")
                    foreach (var (z, h, kind) in Layers(t))
                        if (h >= 10 && kind != "open") s.Add(z);
            return s;
        }

        public static void AddRefuge(Rng rng, List<Block> blocks, double p = 0.4)
        {
            int step = rng.Chance(p) ? rng.Choice(new[] { 40, 60, 80 }) : 0;
            foreach (var blk in blocks)
                foreach (var t in blk.Tiers)
                    if (t.Style != "base") t.OpenStep = step;
            string style = "base";
            foreach (var blk in blocks) { var t = blk.Tiers.FirstOrDefault(x => x.Style != "base"); if (t != null) { style = t.Style; break; } }
            if (IsCivil(style)) return;
            if (rng.Chance(style == "bunker" || style == "pier" ? 0.6 : 0.15))
            {
                int hb = rng.Choice(new[] { 30, 40, 50 });
                foreach (var blk in blocks) if (blk.Tiers[0].Z0 == 0) blk.Buttress = hb;
            }
            foreach (var blk in blocks)
            {
                var body = blk.Tiers.FirstOrDefault(x => x.Style != "base") ?? blk.Tiers[0];
                if (Math.Min(body.Rect.C - body.Rect.A, body.Rect.D - body.Rect.B) < 40) continue;
                if (rng.Chance(0.35))
                {
                    var sides = new List<int> { 0, 1, 2, 3 };
                    rng.Shuffle(sides);
                    int k = rng.Range(1, 2);
                    foreach (int side in sides.Take(k))
                    {
                        int ns = Straight(body, side);
                        if (ns >= 3) blk.Pipes.Add((side, rng.Choice(new[] { 1, ns - 2 })));
                    }
                }
            }
        }

        public static List<string> Validate(TowerSet ts)
        {
            var err = new List<string>();
            for (int n = 0; n < ts.Blocks.Count; n++)
            {
                var blk = ts.Blocks[n];
                for (int i = 0; i < blk.Tiers.Count; i++)
                {
                    var t = blk.Tiers[i];
                    var r = t.Rect;
                    if (r.A % 10 != 0 || r.B % 10 != 0 || r.C % 10 != 0 || r.D % 10 != 0 || (t.Z1 - t.Z0) % 5 != 0 || t.Z1 <= t.Z0)
                        err.Add($"第 {n} 棟第 {i} 段：尺寸不在格線上");
                    var c = t.Cuts;
                    int w = r.C - r.A, d = r.D - r.B;
                    if (c.A % 10 != 0 || c.B % 10 != 0 || c.C % 10 != 0 || c.D % 10 != 0
                        || Math.Min(Math.Min(w - c.A - c.B, w - c.D - c.C), Math.Min(d - c.A - c.D, d - c.B - c.C)) < 20)
                        err.Add($"第 {n} 棟第 {i} 段：切角太大，直線段不到 20 m");
                    if (i > 0)
                    {
                        var pr = blk.Tiers[i - 1];
                        if (t.Z0 != pr.Z1 || !(pr.Rect.A <= r.A && r.C <= pr.Rect.C && pr.Rect.B <= r.B && r.D <= pr.Rect.D))
                            err.Add($"第 {n} 棟第 {i} 段：沒有疊在下一段上面，或超出下一段");
                    }
                }
            }
            foreach (var br in ts.Bridges)
            {
                var A = ts.Blocks[br.A]; var B = ts.Blocks[br.B];
                foreach (var blk in new[] { A, B })
                {
                    var t = blk.Tiers.FirstOrDefault(x => x.Z0 <= br.Z && br.Z < x.Z1);
                    int lo = t != null ? t.Rect.B + (blk == A ? t.Cuts.B : t.Cuts.A) : 0;
                    int hi = t != null ? t.Rect.D - (blk == A ? t.Cuts.C : t.Cuts.D) : 0;
                    if (t == null || !BridgeLevels(blk).Contains(br.Z) || !(lo <= br.Y0 && br.Y0 + br.Width <= hi))
                        err.Add($"空橋 z={br.Z}：接不上大廈的玻璃帶");
                }
            }
            return err;
        }

        static List<DoorSpec> D1(int s, string n) { return new List<DoorSpec> { new DoorSpec(s, n) }; }

        public static FrameTower Sample11()
        {
            var t = new FrameTower("Gen_Sample11", 100, 60, new List<int> { 100, 150, 200, 250, 300 }, new I4(30, 30, 70, 70));
            t.Doors[0] = D1(3, "W-HD-40_Open");
            t.Doors[3] = D1(3, "W-HD-40_Closed");
            t.Doors[2] = D1(4, "W-HD-20_Closed");
            t.Pods.AddRange(new[] { (40, 0, 110), (80, 40, 160), (40, 80, 210), (0, 40, 260) });
            t.Pads.AddRange(new[] { (0, 250), (3, 200) });
            t.Shafts.AddRange(new[] { 10, 80 });
            t.Stair = true;
            t.Chimneys.Add((20, 120, 220, new[] { 100, 200 }));
            t.Chimneys.Add((80, 120, 220, new[] { 100, 200 }));
            t.Crown = true;
            return t;
        }

        // ---------------------------------------------------------------- 生成

        public static FrameTower GenFrame(long seed)
        {
            var rng = new Rng(seed).Fork("frame");
            int W = rng.Choice(new[] { 80, 100, 120 });
            int Hb = 60, step = rng.Choice(new[] { 40, 50 });
            int nd = rng.Range(3, 6);
            var decks = new List<int>();
            for (int i = 0; i < nd; i++) decks.Add(Hb + 40 + step * i);
            int c0 = Py.Div(W - 40, 2), mid = Py.Div(W - 20, 2);
            var t = new FrameTower($"Tower_{seed}_frame", W, Hb, decks, new I4(c0, c0, c0 + 40, c0 + 40)) { Step = step };
            t.Cut = rng.Weighted(new[] { (0, 2), (10, 3), (20, 3) });
            int s = Py.Div(Py.Div(W - 2 * t.Cut, 10) - 4, 2);
            t.Doors[0] = D1(s, "W-HD-40_Open");
            if (rng.Chance(0.6)) t.Doors[3] = D1(s, "W-HD-40_Closed");
            if (rng.Chance(0.5)) t.Doors[2] = D1(s + 1, "W-HD-20_Closed");
            var spots = new List<(int, int)> { (mid, 0), (W - 20, mid), (mid, W - 20), (0, mid) };
            rng.Shuffle(spots);
            int np = rng.Range(1, Math.Min(4, decks.Count - 1));
            for (int i = 0; i < np && i < spots.Count; i++) t.Pods.Add((spots[i].Item1, spots[i].Item2, decks[i] + 10));
            foreach (int side in new[] { 0, 3 })
                if (rng.Chance(0.6)) t.Pads.Add((side, rng.Choice(decks.GetRange(1, decks.Count - 2))));
            int lo = Math.Max(10, t.Cut);
            t.Shafts = rng.Chance(0.6) ? new List<int> { lo, W - 10 - lo } : new List<int> { lo };
            t.Stair = W >= 100 && rng.Chance(0.7);
            int H = Py.Div(decks[decks.Count - 1] * 7, 100) * 10;
            var rings = new List<int>();
            for (int i = 0; i < decks.Count; i += 2) if (decks[i] < H) rings.Add(decks[i]);
            var opts = new[] { new[] { 20, W - 20 }, new[] { 20 }, new int[0] };
            foreach (int cx in opts[rng.Below(3)]) t.Chimneys.Add((cx, W + 20, H, rings.ToArray()));
            t.Crown = false;
            return t;
        }

        public static I4 MakeCuts(string shape, int c, bool flip = false)
        {
            I4 v;
            switch (shape)
            {
                case "rect": v = new I4(0, 0, 0, 0); break;
                case "oct": v = new I4(c, c, c, c); break;
                case "diag": v = new I4(c, 0, c, 0); break;
                case "front": v = new I4(c, c, 0, 0); break;
                case "outer": v = new I4(c, 0, 0, c); break;
                default: throw new ArgumentException(shape);
            }
            return flip ? new I4(v.B, v.A, v.D, v.C) : v;
        }

        public static int DoorAt(Tier t, int side, int span) { return Math.Max(0, Py.Div(Straight(t, side) - span, 2)); }

        public static Block MakeBlock(Rng rng, int x0, int y0, int w, int d, int zb, int H, string style, string crown, bool setback = true, I4? cuts = null)
        {
            var cu = cuts ?? I4.Zero;
            int n = !setback ? 1 : rng.Weighted(new[] { (1, 2), (2, 3), (3, 2) });
            int c = cu.Max();
            while (n > 1 && Math.Min(w, d) - 20 * (n - 1) - 2 * c < 20) n--;
            int period = PATTERNS[style].Layers.Sum(l => l.h);
            var tiers = new List<Tier>();
            int z = zb;
            for (int i = 0; i < n; i++)
            {
                bool last = i == n - 1;
                int h;
                if (last) h = H - z;
                else
                {
                    int pct = rng.Choice(new[] { 40, 50, 60 });
                    h = Math.Max(period, Py.Div(Py.Div(Py.Div((H - zb) * pct, 100), n > 2 ? n - 1 : 1), period) * period);
                }
                if (!last && z + h > H - period) h = Math.Max(period, Py.Div(Py.Div(H - z, 2), period) * period);
                tiers.Add(new Tier(new I4(x0 + 10 * i, y0 + 10 * i, x0 + w - 10 * i, y0 + d - 10 * i), z, z + h, style, cu));
                z += h;
            }
            return new Block(tiers, crown);
        }

        public static TowerSet GenBlock(long seed)
        {
            var rng = new Rng(seed).Fork("block");
            string style = PickStyle(rng);
            int w = rng.Choice(new[] { 40, 60, 80 }), d = rng.Choice(new[] { 40, 60, 80 });
            int H = rng.Range(12, 36) * 10;
            string crown = rng.Choice(CROWNS);
            string shape = rng.Weighted(SHAPES);
            int c = rng.Choice(new[] { 10, 20, 30 }.Where(v => Math.Min(w, d) - 2 * v >= 20).ToList());
            var cuts = MakeCuts(shape, c, rng.Chance(0.5));
            var blocks = new List<Block>();
            int zb = 0, off = 0;
            if (rng.Chance(0.6))
            {
                off = rng.Choice(new[] { 10, 20 });
                zb = rng.Choice(new[] { 20, 30, 40 });
                var pt = new Tier(new I4(0, 0, w + 2 * off, d + 2 * off), 0, zb, "base", cuts);
                pt.Doors[0] = D1(DoorAt(pt, 0, 2), "W-HD-20_Open");
                pt.Doors[2] = D1(DoorAt(pt, 2, 1), "W-10-DR_Closed");
                blocks.Add(new Block(new List<Tier> { pt }));
            }
            var blk = MakeBlock(rng, off, off, w, d, zb, H, style, crown, true, cuts);
            if (zb == 0)
            {
                var t0 = blk.Tiers[0];
                var lob = new Tier(t0.Rect, 0, 20, "base", cuts);
                lob.Doors[0] = D1(DoorAt(lob, 0, 2), "W-HD-20_Open");
                lob.Doors[1] = D1(DoorAt(lob, 1, 1), "W-10-DR_Open");
                blk.Tiers.Insert(0, lob);
                t0.Z0 = 20;
            }
            RoofItems(rng, blk);
            blocks.Add(blk);
            AddRefuge(rng, blocks);
            return new TowerSet($"Tower_{seed}_block", blocks);
        }

        public static TowerSet GenTwin(long seed)
        {
            var rng = new Rng(seed).Fork("twin");
            string style = PickStyle(rng);
            int w = rng.Choice(new[] { 40, 60 }), d = rng.Choice(new[] { 40, 60, 80 });
            int gap = rng.Choice(new[] { 20, 30, 40 });
            int HA = rng.Range(15, 36) * 10;
            int HB = rng.Chance(0.5) ? HA : Math.Max(120, HA - rng.Range(3, 8) * 10);
            string crown = rng.Choice(CROWNS);
            string shape = rng.Weighted(new[] { ("rect", 2), ("oct", 3), ("outer", 3), ("front", 2) });
            int c = rng.Choice(new[] { 10, 20 }.Where(v => Math.Min(w, d) - 2 * v >= 20).ToList());
            var blocks = new List<Block>();
            int zb = 0;
            bool podium = rng.Chance(0.5);
            if (podium)
            {
                zb = rng.Choice(new[] { 20, 30, 40 });
                var pt = new Tier(new I4(-10, -10, 2 * w + gap + 10, d + 10), 0, zb, "base", MakeCuts(shape == "outer" ? "rect" : shape, c));
                if (shape == "outer") pt.Cuts = new I4(c, c, c, c);
                pt.Doors[0] = D1(DoorAt(pt, 0, 2), "W-HD-20_Open");
                pt.Doors[2] = D1(DoorAt(pt, 2, 1), "W-10-DR_Closed");
                blocks.Add(new Block(new List<Tier> { pt }));
            }
            int first = blocks.Count;
            var pairs = new[] { (0, HA), (w + gap, HB) };
            for (int k = 0; k < 2; k++)
            {
                var (x0, H) = pairs[k];
                var cuts = MakeCuts(shape, c, k == 1);
                var blk = MakeBlock(rng, x0, 0, w, d, zb, H, style, crown, false, cuts);
                if (!podium)
                {
                    var t0 = blk.Tiers[0];
                    var lob = new Tier(t0.Rect, 0, 20, "base", cuts);
                    lob.Doors[0] = D1(DoorAt(lob, 0, 2), "W-HD-20_Open");
                    blk.Tiers.Insert(0, lob);
                    t0.Z0 = 20;
                }
                RoofItems(rng, blk);
                blocks.Add(blk);
            }
            AddRefuge(rng, blocks);
            var ts = new TowerSet($"Tower_{seed}_twin", blocks);
            var A = blocks[first]; var B = blocks[first + 1];
            var la = BridgeLevels(A); la.IntersectWith(BridgeLevels(B));
            var lv = la.Where(z => z >= zb + 40 && z + 20 <= Math.Min(HA, HB)).OrderBy(z => z).ToList();
            int bw = d - 2 * c >= 20 ? rng.Choice(new[] { 10, 20 }) : 10;
            int y0 = Py.Div(d - bw, 20) * 10;
            int n = Math.Min(lv.Count, rng.Range(1, 3));
            var picks = new List<int>();
            for (int i = 0; i < n; i++)
                picks.Add(n > 1 || lv.Count < 3 ? lv[Py.Div((lv.Count - 1) * (i + 1), n + 1)] : lv[Py.Div(lv.Count * 2, 3)]);
            foreach (int z in picks.Distinct().OrderBy(z => z)) ts.Bridges.Add(new Bridge(first, first + 1, y0, bw, z));
            return ts;
        }

        public static void RoofItems(Rng rng, Block blk)
        {
            var t = blk.Tiers[blk.Tiers.Count - 1];
            int x0 = t.Rect.A, y0 = t.Rect.B, x1 = t.Rect.C, y1 = t.Rect.D;
            int z = t.Z1;
            bool small = Math.Min(x1 - x0, y1 - y0) < 40;
            int m = small ? 0 : 10;
            int cx = Py.Div(x0 + x1, 20) * 10, cy = Py.Div(y0 + y1, 20) * 10;
            int sw = t.Cuts.A, se = t.Cuts.B, ne = t.Cuts.C, nw = t.Cuts.D;
            bool Ok(int px, int py)
            {
                return x0 + m <= px && px <= x1 - m && y0 + m <= py && py <= y1 - m && px - x0 + py - y0 >= sw + m
                    && x1 - px + py - y0 >= se + m && x1 - px + y1 - py >= ne + m && px - x0 + y1 - py >= nw + m;
            }
            var cells = new List<(int, int)>();
            for (int x = x0; x < x1; x += 10)
                for (int y = y0; y < y1; y += 10)
                    if (Ok(x, y) && Ok(x, y + 10) && Ok(x + 10, y) && Ok(x + 10, y + 10)) cells.Add((x, y));
            if ((blk.Crown == "pent" || blk.Crown == "spire") && !small)
                cells = cells.Where(c => !(cx - 10 <= c.Item1 && c.Item1 < cx + 10 && cy - 10 <= c.Item2 && c.Item2 < cy + 10)).ToList();
            rng.Shuffle(cells);
            var free = new HashSet<(int, int)>(cells);
            (int, int)? Take()
            {
                foreach (var c in cells) if (free.Contains(c)) { free.Remove(c); return c; }
                return null;
            }
            int nLat = small ? 0 : rng.Range(0, 2);
            for (int k = 0; k < nLat; k++)
            {
                var c = Take();
                if (c.HasValue)
                {
                    blk.Items.Add(new RoofItem("lattice", c.Value.Item1, c.Value.Item2, rng.Range(2, 4) * 10, z));
                    foreach (int i in new[] { -10, 0, 10 })
                        foreach (int j in new[] { -10, 0, 10 })
                            free.Remove((c.Value.Item1 + i, c.Value.Item2 + j));
                }
            }
            int nBox = small ? 0 : rng.Range(2, 5);
            for (int k = 0; k < nBox; k++)
            {
                var c = Take();
                if (!c.HasValue) break;
                var (bx, by) = c.Value;
                if (free.Contains((bx + 10, by)) && rng.Chance(0.5))
                {
                    free.Remove((bx + 10, by));
                    blk.Items.Add(new RoofItem("box", bx, by, 20, 10, 10, z));
                }
                else blk.Items.Add(new RoofItem("box", bx, by, 10, 10, 5, z));
            }
            int nTank = small ? rng.Range(0, 1) : rng.Range(1, 3);
            for (int k = 0; k < nTank; k++)
            {
                var c = Take();
                int n = small ? 1 : rng.Range(2, 4);
                while (c.HasValue && n != 0)
                {
                    blk.Items.Add(new RoofItem("tank", c.Value.Item1 + 5, c.Value.Item2 + 5, 1, z));
                    var nx = (c.Value.Item1 + 10, c.Value.Item2);
                    c = free.Contains(nx) ? nx : ((int, int)?)null;
                    if (c.HasValue) free.Remove(c.Value);
                    n--;
                }
            }
            int nExh = small ? rng.Range(0, 1) : rng.Range(0, 2);
            for (int k = 0; k < nExh; k++)
            {
                var c = Take();
                if (c.HasValue) blk.Items.Add(new RoofItem("tank", c.Value.Item1 + 5, c.Value.Item2 + 5, rng.Range(2, 4), z));
            }
            int nMast = small ? rng.Range(1, 2) : rng.Range(2, 5);
            for (int k = 0; k < nMast; k++)
            {
                var c = Take();
                if (c.HasValue) blk.Items.Add(new RoofItem("mast", c.Value.Item1 + 5, c.Value.Item2 + 5, rng.Range(1, 3) * 10, z));
            }
        }

        public static TowerSet GenCluster(long seed, bool low = false)
        {
            var rng = new Rng(seed).Fork(low ? "low" : "cluster");
            string style = PickStyle(rng);
            int w = rng.Choice(new[] { 40, 60 }), d = rng.Choice(new[] { 40, 60 });
            int H = low ? rng.Range(3, 7) * 10 : rng.Range(15, 36) * 10;
            int lob = low ? 10 : 20;
            var rects = new List<I4> { new I4(0, 0, w, d) };
            var hs = new List<int> { H };
            var styles = new List<string> { style };
            var sides = new List<int> { 0, 1, 2, 3 };
            rng.Shuffle(sides);
            bool core = false;
            int ns = rng.Range(1, 3);
            foreach (int side in sides.Take(ns))
            {
                int L = side == 0 || side == 2 ? w : d;
                int sw_, sd, h;
                string st;
                if (!low && !core && rng.Chance(0.35))
                {
                    sw_ = 20; sd = 20; h = H + 10; st = "bunker";
                    core = true;
                }
                else
                {
                    sw_ = rng.Choice(new[] { 20, 40 }.Where(v => v <= L).ToList());
                    sd = rng.Choice(new[] { 20, 30, 40 });
                    var opts = Py.Range(lob + 10, H - 10, 10).Where(v => hs.All(q => Math.Abs(v - q) >= 20)).ToList();
                    if (opts.Count == 0) continue;
                    h = rng.Choice(opts.GetRange(opts.Count / 3, opts.Count - opts.Count / 3));
                    st = style;
                }
                var aset = new SortedSet<int> { 0, L - sw_ };
                if (Py.Mod(L - sw_, 20) == 0) aset.Add(Py.Div(L - sw_, 2));
                int a = rng.Choice(aset.ToList());
                I4 rc;
                switch (side)
                {
                    case 0: rc = new I4(a, -sd, a + sw_, 0); break;
                    case 1: rc = new I4(w, a, w + sd, a + sw_); break;
                    case 2: rc = new I4(a, d, a + sw_, d + sd); break;
                    default: rc = new I4(-sd, a, 0, a + sw_); break;
                }
                rects.Add(rc);
                hs.Add(h);
                styles.Add(st);
            }
            int cc = Math.Min(w, d) >= 60 ? rng.Choice(new[] { 10, 20 }) : 10;
            var corners = new[] { (0, 0), (w, 0), (w, d), (0, d) };
            var cuts = new int[4];
            for (int k = 0; k < 4; k++)
            {
                var (px, py) = corners[k];
                bool hit = false;
                for (int i = 1; i < rects.Count; i++)
                {
                    var r = rects[i];
                    if (r.A <= px && px <= r.C && r.B <= py && py <= r.D) { hit = true; break; }
                }
                cuts[k] = hit || rng.Chance(0.4) ? 0 : cc;
            }
            for (int i = 1; i < rects.Count; i++)
            {
                var r = rects[i];
                for (int k = 0; k < 4; k++)
                {
                    var (px, py) = corners[k];
                    bool near = (r.A - cc < px && px < r.C + cc && (r.D == 0 || r.B == d)) || (r.B - cc < py && py < r.D + cc && (r.C == 0 || r.A == w));
                    if (near) cuts[k] = 0;
                }
            }
            string crown = rng.Choice(CROWNS);
            var blocks = new List<Block>();
            for (int k = 0; k < rects.Count; k++)
            {
                var cu = k == 0 ? new I4(cuts[0], cuts[1], cuts[2], cuts[3]) : I4.Zero;
                var bs = new Tier(rects[k], 0, lob, "base", cu);
                if (k == 0)
                    for (int s = 0; s < 4; s++)
                        bs.Doors[s] = D1(DoorAt(bs, s, low ? 1 : 2), low ? "W-10-DR_Open" : "W-HD-20_Open");
                var blk = new Block(new List<Tier> { bs, new Tier(rects[k], lob, hs[k], styles[k], cu) }, k == 0 ? crown : "flat");
                RoofItems(rng, blk);
                blocks.Add(blk);
            }
            if (!low) AddRefuge(rng, blocks);
            return new TowerSet($"Tower_{seed}_{(low ? "low" : "cluster")}", blocks);
        }

        public static object GenTower(long seed, string kind)
        {
            switch (kind)
            {
                case "low": return GenCluster(seed, true);
                case "frame": return GenFrame(seed);
                case "block": return GenBlock(seed);
                case "twin": return GenTwin(seed);
                case "cluster": return GenCluster(seed);
            }
            throw new ArgumentException(kind);
        }
    }
}
