// Diva Ex Machina - 大廈繪製器（對應 Python：DEM_DrawTower.py）：把 FrameTower、TowerSet 畫成 10 m 積木。
using System;
using System.Collections.Generic;
using System.Linq;

namespace DivaExMachina.City10
{
    public static class DrawTower
    {
        static double Deg(double y, double x) { return Math.Atan2(y, x) * 180.0 / Math.PI; }
        static readonly Dictionary<string, string> DarkOv = new Dictionary<string, string> { { "Ext", "Dark" } };

        static (int seg, int h) DoorInfo(string nm)
        {
            int i = nm.LastIndexOf('_');
            return KitBuilder.DOOR_INFO[i < 0 ? nm : nm.Substring(0, i)];
        }

        public static KitBuilder DrawFrame(IKit kit, FrameTower t, double ox = 0.0, double oy = 0.0)
        {
            var b = new KitBuilder(t.Name, ox, oy, kit);
            int W = t.W, Hb = t.Hb, Ht = t.Decks[t.Decks.Count - 1];
            int cx0 = t.Core.A, cy0 = t.Core.B, cx1 = t.Core.C, cy1 = t.Core.D;

            // ---- 基座
            var bse = KitBuilder.Rect(0, 0, W, W);
            int c = t.Cut;
            int L = W - 2 * c;
            var poly = c != 0
                ? new List<V2> { new V2(c, 0), new V2(W - c, 0), new V2(W, c), new V2(W, W - c), new V2(W - c, W), new V2(c, W), new V2(0, W - c), new V2(0, c) }
                : bse;
            var S = new List<(V2 A, V2 B)>();
            for (int i = 0; i < 4; i++) S.Add(c != 0 ? (poly[2 * i], poly[2 * i + 1]) : (bse[i], bse[(i + 1) % 4]));
            var DG = new List<(V2 A, V2 B)>();
            if (c != 0) for (int i = 0; i < 4; i++) DG.Add((poly[2 * i + 1], poly[(2 * i + 2) % 8]));
            b.Fill(poly, 0);
            var doors = new Dictionary<int, List<(int, string)>>();
            foreach (var kv in t.Doors) doors[c != 0 ? 2 * kv.Key : kv.Key] = kv.Value.Select(d => (d.Seg, d.Name)).ToList();
            b.OutlineWalls(poly, 0, Hb, mat: "Dark", doors: doors);
            var doorSpan = new Dictionary<int, List<(int s0, int s1, int h)>>();
            foreach (var kv in t.Doors)
                doorSpan[kv.Key] = kv.Value.Select(d => { var di = DoorInfo(d.Name); return (d.Seg * 10, (d.Seg + di.seg) * 10, di.h); }).ToList();
            List<(int s0, int s1, int h)> DS(int i) { return doorSpan.TryGetValue(i, out var l) ? l : new List<(int, int, int)>(); }
            for (int i = 0; i < 4; i++)
            {
                var (A, B) = S[i];
                var d = (B - A) / L;
                for (int k = 0; k < L; k += 10)
                {
                    var p = A + d * k;
                    var span = DS(i).Where(sp => sp.s0 <= k && k < sp.s1).ToList();
                    b.Put(span.Count > 0 && span[0].h == 40 ? "BL-10" : "B-10", p.X, p.Y, Hb - 20, Deg(d.Y, d.X));
                }
            }
            foreach (var (A, B) in DG) b.Beams(A, B, Hb - 20);
            b.Fill(poly, Hb, roof: true);

            // ---- 核心筒
            var core = KitBuilder.Rect(cx0, cy0, cx1, cy1);
            for (int i = 0; i < 4; i++)
            {
                b.Walls(core[i], core[(i + 1) % 4], Hb, Ht - 20 - Hb, mat: "Dark");
                b.Walls(core[i], core[(i + 1) % 4], Ht - 20, 20, glass: true);
                for (int z = Hb + t.Step; z < Ht; z += t.Step) b.Beams(core[i], core[(i + 1) % 4], z - Py.Div(t.Step, 2));
            }
            b.Fill(core, Ht, roof: true);
            foreach (var p in core) b.Pillar(p.X, p.Y, Hb, Ht - Hb, huge: true);

            // ---- 外露鋼骨框架
            for (int i = 0; i < 4; i++)
            {
                var (A, B) = S[i];
                var d = (B - A) / L;
                var n = new V2(-d.Y, d.X);
                double rot = Deg(d.Y, d.X);
                if (c != 0) b.Pillar(B.X, B.Y, 0, Ht, huge: true);
                for (int k = 0; k < L; k += 20)
                {
                    var p = A + d * k;
                    int z0 = 0;
                    foreach (var sp in DS(i)) if (sp.s0 < k && k < sp.s1) z0 = Math.Max(z0, sp.h);
                    b.Pillar(p.X, p.Y, z0, Ht - z0, large: k > 0, huge: k == 0);
                    for (int z = Hb; z < Ht; z += 10)
                    {
                        var q0 = p - n * 0.45;
                        var q1 = A + d * (k + 20) - n * 0.45;
                        b.Put("B-D20", q0.X, q0.Y, z, rot);
                        b.Put("B-D20", q1.X, q1.Y, z, rot + 180);
                    }
                }
                for (int z = Hb + 20; z < Ht + 1; z += 20) b.Beams(A, B, z);
            }
            foreach (var (A, B) in DG)
            {
                var d = (B - A).Normalized();
                var n = new V2(-d.Y, d.X);
                double rot = Deg(d.Y, d.X);
                for (int j = 0; j < Py.Div(c, 10); j++)
                {
                    var p = A + d * (KitBuilder.D14 * j);
                    if (j != 0) b.Pillar(p.X, p.Y, 0, Ht, large: true);
                    for (int z = Hb; z < Ht; z += 10)
                    {
                        V2 q0 = p - n * 0.45, q1 = p + d * KitBuilder.D14 - n * 0.45;
                        b.Put("B-D20", q0.X, q0.Y, z, rot).Sx = KitBuilder.D14 / 20;
                        b.Put("B-D20", q1.X, q1.Y, z, rot + 180).Sx = KitBuilder.D14 / 20;
                    }
                }
                for (int z = Hb + 20; z < Ht + 1; z += 20) b.Beams(A, B, z);
            }

            // ---- 環形甲板 + X 形桁架
            int s0 = Py.Div(W - 40, 2);
            var coreCells = new HashSet<(int, int)>();
            for (int x = cx0; x < cx1; x += 10) for (int y = cy0; y < cy1; y += 10) coreCells.Add((x, y));
            bool InOct(double px, double py) => Math.Min(Math.Min(px + py, W - px + py), Math.Min(px + W - py, 2 * W - px - py)) >= c;

            foreach (int zd in t.Decks)
            {
                if (c != 0) b.Fill(poly, zd, roof: zd == Ht, skip: coreCells, alsoInside: new List<IList<V2>> { core });
                for (int x = 0; x < W; x += 10)
                    for (int y = 0; y < W; y += 10)
                        if (!coreCells.Contains((x, y)) && c == 0) b.Cell("F-SQ", x, y, zd, 0, zd == Ht ? KitBuilder.RoofOv : null);
                var gaps = new Dictionary<int, HashSet<int>> { { 1, new HashSet<int>(t.Shafts.Select(y0 => Py.Div(y0, 10))) } };
                foreach (var (side, zp) in t.Pads)
                    if (zp == zd)
                    {
                        if (!gaps.TryGetValue(side, out var g)) gaps[side] = g = new HashSet<int>();
                        for (int q = Py.Div(s0, 10); q < Py.Div(s0, 10) + 4; q++) g.Add(q);
                    }
                for (int i = 0; i < 4; i++)
                {
                    var (A, B) = S[i];
                    var d = (B - A) / L;
                    for (int k = 0; k < Py.Div(L, 10); k++)
                        if (!(gaps.TryGetValue(i, out var g) && g.Contains(k + Py.Div(c, 10))))
                        {
                            V2 p0 = A + d * (k * 10), p1 = A + d * (k * 10 + 10);
                            b.Rails(p0, p1, zd);
                        }
                }
                foreach (var (A, B) in DG) b.Rails(A, B, zd);
                double zt = zd - KitBuilder.SLAB - 0.15;
                for (int x = 0; x < W; x += 20)
                    for (int y = 0; y < W; y += 10)
                    {
                        if (coreCells.Contains((x, y)) || coreCells.Contains((x + 10, y))) continue;
                        if (c != 0 && !(InOct(x, y) && InOct(x, y + 10) && InOct(x + 20, y) && InOct(x + 20, y + 10))) continue;
                        b.Put("B-C20_R", x, y, zt);
                        b.Put("B-C20_L", x, y, zt);
                    }
                for (int y = 10; y < W; y += 10)
                {
                    int e = Math.Max(0, Math.Max(c - y, y - (W - c)));
                    b.Beams(new V2(e, y), new V2(cx0, y), zt);
                    b.Beams(new V2(cx1, y), new V2(W - e, y), zt);
                }
            }

            // ---- 懸吊艙
            foreach (var (x0, y0, z0) in t.Pods)
            {
                var pod = KitBuilder.Rect(x0, y0, x0 + 20, y0 + 20);
                b.Fill(pod, z0);
                b.OutlineWalls(pod, z0, 5, mat: "Dark");
                b.OutlineWalls(pod, z0 + 5, 10, glass: true);
                b.OutlineWalls(pod, z0 + 15, 5, mat: "Dark");
                b.Fill(pod, z0 + 20, roof: true);
            }

            // ---- 懸臂起降平台
            foreach (var (side, zp) in t.Pads)
            {
                var P = bse[side];
                var d = (bse[(side + 1) % 4] - bse[side]) / W;
                var o = new V2(d.Y, -d.X);
                double ro = Deg(o.Y, o.X);
                for (int s = s0; s < s0 + 40; s += 10)
                    foreach (int a in new[] { 0, 10 })
                    {
                        V2 p1 = P + d * s + o * a, p2 = P + d * (s + 10) + o * (a + 10);
                        b.Cell("F-SQ", Math.Round(Math.Min(p1.X, p2.X), MidpointRounding.ToEven), Math.Round(Math.Min(p1.Y, p2.Y), MidpointRounding.ToEven), zp, 0, KitBuilder.RoofOv);
                    }
                var q = new[] { P + d * s0 + o * 20, P + d * (s0 + 40) + o * 20, P + d * (s0 + 40), P + d * s0 };
                b.Rails(q[0], q[1], zp);
                b.Rails(q[1], q[2], zp);
                b.Rails(q[3], q[0], zp);
                foreach (int s in new[] { s0, s0 + 20, s0 + 40 })
                {
                    var p = P + d * s;
                    b.Put("W-IT-20_L", p.X, p.Y, zp - 10, ro, DarkOv);
                    p = P + d * (s + 0.3) + o * 20;
                    b.Put("B-D20", p.X, p.Y, zp - 10, ro + 180);
                }
            }

            // ---- 東面外掛電梯井
            var stops = new List<int> { Hb };
            stops.AddRange(t.Decks);
            foreach (int y0 in t.Shafts)
            {
                var shaft = KitBuilder.Rect(W + 10, y0, W + 20, y0 + 10);
                int top = Ht + 10;
                for (int i = 0; i < 4; i++)
                {
                    if (i == 3)
                    {
                        b.Walls(shaft[i], shaft[0], 0, stops[0], mat: "Dark");
                        for (int k = 0; k < stops.Count; k++)
                        {
                            int zs = stops[k];
                            int z1 = k + 1 < stops.Count ? stops[k + 1] : top;
                            b.Walls(shaft[i], shaft[0], zs, z1 - zs, mat: "Dark", doors: new List<(int, string)> { (0, "W-10-DR_Closed") });
                        }
                    }
                    else if (i == 1) b.Walls(shaft[i], shaft[2], 0, top, mat: "Dark", doors: new List<(int, string)> { (0, "W-10-DR_Open") });
                    else b.Walls(shaft[i], shaft[(i + 1) % 4], 0, top, mat: "Dark");
                }
                foreach (var p in shaft) b.Pillar(p.X, p.Y, 0, top);
                b.Slab(W + 10, y0, top, new[] { 0, 1, 2, 3 }, KitBuilder.RoofOv);
                foreach (int zd in stops)
                {
                    b.Cell("F-SQ", W, y0, zd, 0);
                    b.Rails(new V2(W, y0), new V2(W + 10, y0), zd);
                    b.Rails(new V2(W + 10, y0 + 10), new V2(W, y0 + 10), zd);
                }
            }

            // ---- 東面露天樓梯塔
            if (t.Stair)
            {
                int sx = W, sy = s0, top = Hb;
                b.Cell("F-SQ", sx, sy, 0, 0);
                b.Cell("F-SQ", sx + 10, sy, 0, 0);
                int level = 0;
                while (level + 10 <= top)
                {
                    b.Put("S-2-TH", sx, sy + 10, level, 0);
                    b.Put("B-D20", sx - 0.15, sy + 10, level, 90);
                    b.Cell("F-SQ", sx, sy + 30, level + 10, 0);
                    b.Cell("F-SQ", sx + 10, sy + 30, level + 10, 0);
                    b.Rails(new V2(sx + 20, sy + 40), new V2(sx, sy + 40), level + 10);
                    if (level + 20 > top) break;
                    b.Put("S-2-TH", sx + 20, sy + 30, level + 10, 180);
                    b.Put("B-D20", sx + 20.15, sy + 30, level + 10, 270);
                    b.Cell("F-SQ", sx, sy, level + 20, 0);
                    b.Cell("F-SQ", sx + 10, sy, level + 20, 0);
                    b.Rails(new V2(sx, sy), new V2(sx + 20, sy), level + 20);
                    level += 20;
                }
                foreach (var (px, py) in new[] { (sx + 20, sy), (sx + 20, sy + 10), (sx + 20, sy + 30), (sx + 20, sy + 40) })
                    b.Pillar(px, py, 0, top + 5, large: true);
                for (int z = 0; z < top; z += 10)
                {
                    foreach (var (y0, y1, beam) in new[] { (sy, sy + 10, "B-D10"), (sy + 10, sy + 30, "B-D20"), (sy + 30, sy + 40, "B-D10") })
                    {
                        b.Put(beam, sx + 20.45, y1, z, 270);
                        b.Put(beam, sx + 20.45, y0, z, 90);
                    }
                    foreach (var (yy, off) in new[] { (sy, -0.45), (sy + 40, 0.45) })
                    {
                        b.Put("B-D20", sx, yy + off, z, 0);
                        b.Put("B-D20", sx + 20, yy + off, z, 180);
                    }
                }
            }

            // ---- 煙囪、塔頂
            foreach (var (cx, cy, H, rings) in t.Chimneys)
            {
                b.RoundTower(new V2(cx, cy), 10, 0, H, roof: null);
                foreach (int zd in rings)
                {
                    b.Put("F-RG-10", cx, cy, zd, 180, KitBuilder.RoofOv);
                    b.Put("F-RG-10", cx, cy, zd, 270, KitBuilder.RoofOv);
                }
            }
            if (t.Crown)
            {
                b.RoundTower(new V2(W / 2.0, W / 2.0), 10, Ht, 20, roof: "T", belts: false);
                b.Pillar(W / 2.0, W / 2.0, Ht + 30, 50, large: true);
            }
            return b;
        }

        static V2 Pt(V2 P, (int x, int y) d, double s) { return new V2(P.X + d.x * s, P.Y + d.y * s); }

        static void CrownItems(KitBuilder b, Block blk)
        {
            var top = blk.Tiers[blk.Tiers.Count - 1];
            int x0 = top.Rect.A, y0 = top.Rect.B, x1 = top.Rect.C, y1 = top.Rect.D;
            int cx = Py.Div(x0 + x1, 20) * 10, cy = Py.Div(y0 + y1, 20) * 10, z = top.Z1;
            if (blk.Crown == "pent" && Math.Min(x1 - x0, y1 - y0) >= 40)
            {
                var pent = KitBuilder.Rect(cx - 10, cy - 10, cx + 10, cy + 10);
                b.OutlineWalls(pent, z, 10, mat: "Dark", doors: new Dictionary<int, List<(int, string)>> { { 0, new List<(int, string)> { (0, "W-10-DR_Closed") } } });
                b.Fill(pent, z + 10, roof: true);
            }
            else if (blk.Crown == "spire" && Math.Min(x1 - x0, y1 - y0) >= 40)
            {
                var box = KitBuilder.Rect(cx - 10, cy - 10, cx + 10, cy + 10);
                b.OutlineWalls(box, z, 10, mat: "Dark");
                b.OutlinePillars(box, z, 10, large: true);
                for (int k = 0; k < 4; k++) b.Put("R-QP-10", cx, cy, z + 10, 90 * k);
                b.Pillar(cx, cy, z + 20, 30, large: true);
            }
            foreach (var it in blk.Items)
            {
                var v = it.V;
                if (it.Kind == "box")
                {
                    var rc = KitBuilder.Rect(v[0], v[1], v[0] + v[2], v[1] + v[3]);
                    b.OutlineWalls(rc, v[5], v[4], mat: "Dark");
                    b.Fill(rc, v[5] + v[4], roof: true);
                }
                else if (it.Kind == "tank")
                {
                    for (int k = 0; k < v[2]; k++) b.Put("CY-10", v[0], v[1], v[3] + 10 * k);
                    b.Put("CY-10-CAP", v[0], v[1], v[3] + 10 * v[2]);
                }
                else if (it.Kind == "lattice")
                {
                    for (int zz = v[3]; zz < v[3] + v[2]; zz += 10) b.Put("LT-10", v[0] + 5, v[1] + 5, zz);
                    b.Put("LT-TOP", v[0] + 5, v[1] + 5, v[3] + v[2]);
                }
                else if (it.Kind == "mast") b.Pillar(v[0], v[1], v[3], v[2]);
            }
        }

        static readonly Dictionary<string, string> PANEL = new Dictionary<string, string> { { "slitv", "W-10-SLV" }, { "slith", "W-10-SLH" } };

        static (double, double) K2(V2 p) { return (p.X, p.Y); }

        public static KitBuilder DrawTowers(IKit kit, TowerSet ts, double ox = 0.0, double oy = 0.0)
        {
            var b = new KitBuilder(ts.Name, ox, oy, kit);
            var pilKeys = new List<(double, double)>();
            var pil = new Dictionary<(double, double), List<(double z0, double z1)>>();
            void AddPil((double, double) p, double z0, double z1)
            {
                if (!pil.TryGetValue(p, out var l)) { pil[p] = l = new List<(double, double)>(); pilKeys.Add(p); }
                l.Add((z0, z1));
            }
            bool civilB = ts.Blocks.Any(blk => blk.Tiers.Any(t => Tower.IsCivil(t.Style)));

            int Cover(int n, double px, double py)
            {
                int best = 0;
                for (int m = 0; m < ts.Blocks.Count; m++)
                {
                    if (m == n) continue;
                    foreach (var t in ts.Blocks[m].Tiers)
                        if (t.Rect.A < px && px < t.Rect.C && t.Rect.B < py && py < t.Rect.D) best = Math.Max(best, t.Z1);
                }
                return best;
            }

            var opens = new Dictionary<(int n, int side, int z), List<int>>();
            var opensOrder = new List<(int, int, int)>();
            foreach (var br in ts.Bridges)
                foreach (var (n, side) in new[] { (br.A, 1), (br.B, 3) })
                {
                    var t = ts.Blocks[n].Tiers.First(x => x.Z0 <= br.Z && br.Z < x.Z1);
                    var e = Tower.Outline(t).First(x => x.Side == side);
                    for (int j = 0; j < Py.Div(br.Width, 10); j++)
                    {
                        int y = br.Y0 + 10 * j;
                        var key = (n, side, br.Z);
                        if (!opens.TryGetValue(key, out var l)) { opens[key] = l = new List<int>(); opensOrder.Add(key); }
                        l.Add(side == 1 ? Py.Div(y - e.A.y, 10) : Py.Div(e.A.y - y - 10, 10));
                    }
                }
            List<int> OpensAt(int n, int side, int z) { return opens.TryGetValue((n, side, z), out var l) ? l : new List<int>(); }

            for (int n = 0; n < ts.Blocks.Count; n++)
            {
                var blk = ts.Blocks[n];
                for (int i = 0; i < blk.Tiers.Count; i++)
                {
                    var t = blk.Tiers[i];
                    var up = i + 1 < blk.Tiers.Count ? blk.Tiers[i + 1] : null;
                    bool same = up != null && up.Rect == t.Rect && up.Cuts == t.Cuts;
                    var edges = Tower.Outline(t);
                    var poly = edges.Select(e => new V2(e.A.x, e.A.y)).ToList();
                    int flush = t.Z1;
                    for (int u = i + 1; u < blk.Tiers.Count; u++)
                    {
                        var uu = blk.Tiers[u];
                        if (uu.Rect != t.Rect || uu.Cuts != t.Cuts) break;
                        flush = uu.Z1;
                    }
                    if (t.Z0 == 0) b.Fill(poly, 0);
                    var skip = new HashSet<(double, double)>();
                    var rails = new List<(V2, V2)>();
                    int piers = Tower.PATTERNS.TryGetValue(t.Style, out var pat) ? pat.Piers : 0;
                    int step = piers != 0 ? piers : (t.Style == "base" ? 20 : 0);
                    var nodeKeys = new List<(double, double)>();
                    var nodes = new Dictionary<(double, double), int>();
                    void SetNode((double, double) p, int v) { if (!nodes.ContainsKey(p)) nodeKeys.Add(p); nodes[p] = v; }
                    foreach (var p in poly) SetNode(K2(p), 0);
                    var layers = Tower.Layers(t);
                    foreach (var eg in edges)
                    {
                        var A = new V2(eg.A.x, eg.A.y); var B = new V2(eg.B.x, eg.B.y);
                        int side = eg.Side;
                        var d = (Math.Sign(eg.B.x - eg.A.x), Math.Sign(eg.B.y - eg.A.y));
                        List<(int i0, int i1, int cv)> runs;
                        var cvs = new List<int>();
                        if (side < 0) runs = new List<(int, int, int)> { (0, 0, 0) };
                        else
                        {
                            int ns = Py.Div(Math.Abs(eg.B.x - eg.A.x) + Math.Abs(eg.B.y - eg.A.y), 10);
                            for (int s = 0; s < ns; s++)
                                cvs.Add(Cover(n, A.X + d.Item1 * (10 * s + 5) + d.Item2, A.Y + d.Item2 * (10 * s + 5) - d.Item1));
                            runs = new List<(int, int, int)>();
                            int st0 = 0;
                            for (int s = 1; s <= ns; s++)
                                if (s == ns || cvs[s] != cvs[st0]) { runs.Add((st0, s, cvs[st0])); st0 = s; }
                        }
                        foreach (var (i0, i1, cv) in runs)
                        {
                            V2 P0, P1;
                            if (side < 0) { P0 = A; P1 = B; }
                            else { P0 = Pt(A, d, 10 * i0); P1 = Pt(A, d, 10 * i1); }
                            foreach (var (z, h, kind) in layers)
                            {
                                if (z + h <= cv) continue;
                                if (kind == "open")
                                {
                                    if (side < 0 || cv > z) continue;
                                    double rot0 = Deg(d.Item2, d.Item1);
                                    for (int s = i0; s < i1; s++)
                                    {
                                        V2 p0 = Pt(A, d, 10 * s), p1 = Pt(A, d, 10 * (s + 1));
                                        if (s % 2 == 0)
                                        {
                                            b.Put("B-D10", p0.X, p0.Y, z, rot0);
                                            b.Put("B-D10", p1.X, p1.Y, z, rot0 + 180);
                                        }
                                        AddPil(K2(p0), z, z + 10);
                                        AddPil(K2(p1), z, z + 10);
                                    }
                                    continue;
                                }
                                int zz = Math.Max(z, cv);
                                var doors = new List<(int, string)>();
                                if (zz == z && side >= 0)
                                {
                                    foreach (int s in OpensAt(n, side, z)) if (i0 <= s && s < i1) doors.Add((s - i0, "W-10-DR_Open"));
                                    if (z == 0 && t.Doors.TryGetValue(side, out var tds))
                                        foreach (var dd in tds)
                                        {
                                            int span = DoorInfo(dd.Name).seg;
                                            if (i0 <= dd.Seg && dd.Seg + span <= i1)
                                            {
                                                doors.Add((dd.Seg - i0, dd.Name));
                                                for (int j = 1; j < span; j++) skip.Add(K2(Pt(A, d, 10 * (dd.Seg + j))));
                                            }
                                        }
                                }
                                b.Walls(P0, P1, zz, z + h - zz, glass: kind == "glass", mat: kind == "dark" ? "Dark" : null,
                                        doors: doors, panel: PANEL.TryGetValue(kind, out var pn) ? pn : null);
                            }
                            if (cv < t.Z1) rails.Add((P0, P1));
                            if (side < 0 || cv > t.Z0 || civilB) continue;
                            double rot = Deg(d.Item2, d.Item1);
                            var outv = (d.Item2, -d.Item1);
                            var taken = new HashSet<int>();
                            if (t.Z0 == 0 && t.Doors.TryGetValue(side, out var tdoors))
                                foreach (var dd in tdoors)
                                {
                                    var (span, hd) = DoorInfo(dd.Name);
                                    if (!(i0 <= dd.Seg && dd.Seg + span <= i1)) continue;
                                    for (int q = dd.Seg; q < dd.Seg + span; q++) taken.Add(q);
                                    if (dd.Name.Contains("HD"))
                                    {
                                        foreach (int e in new[] { dd.Seg, dd.Seg + span })
                                        {
                                            var q = Pt(A, d, 10 * e);
                                            for (int z2 = 0; z2 < hd; z2 += 10) b.Put("FR-V-10", q.X, q.Y, z2, rot);
                                        }
                                        for (int j = 0; j < span; j++)
                                        {
                                            var q = Pt(A, d, 10 * (dd.Seg + j));
                                            b.Put("FR-10", q.X, q.Y, hd, rot);
                                        }
                                    }
                                }
                            int hb = Py.Div(Math.Min(blk.Buttress, flush), 10) * 10;
                            if (t.Z0 == 0 && hb >= 20)
                                for (int s = i0; s < i1; s++)
                                    if (s % 2 == 0 && !taken.Contains(s))
                                    {
                                        var q = Pt(A, d, 10 * s + 5);
                                        for (int z2 = 0; z2 < hb - 10; z2 += 10) b.Put("BT-10", q.X, q.Y, z2, rot);
                                        b.Put("BT-10-T", q.X, q.Y, hb - 10, rot);
                                    }
                            if (i == 0)
                            {
                                var used = new HashSet<int>();
                                foreach (var key in opensOrder) if (key.Item1 == n && key.Item2 == side) foreach (int s in opens[key]) used.Add(s);
                                foreach (var (sd, s00) in blk.Pipes)
                                {
                                    int s = s00;
                                    if (sd != side) continue;
                                    if (hb >= 20 && s % 2 == 0) s += 1;
                                    if (!(i0 <= s && s < i1) || taken.Contains(s) || used.Contains(s) || Py.Mod(flush - t.Z0, 10) != 0) continue;
                                    var q = Pt(A, d, 10 * s + 5);
                                    double px = q.X + outv.Item1 * 1.6, py = q.Y + outv.Item2 * 1.6;
                                    for (int z2 = t.Z0; z2 < flush; z2 += 10)
                                    {
                                        b.Put("PP-10", px, py, z2);
                                        if (Py.Mod(z2 - t.Z0, 20) == 10) b.Put("PP-BK", px, py, z2, rot);
                                    }
                                    b.Put("PP-EL", px, py, flush, rot + 90);
                                    double ex = px - outv.Item1 * 2, ey = py - outv.Item2 * 2;
                                    b.PutBasis("PP-10", new V3(ex, ey, flush + 2), new V3(0, 0, 1), new V3(d.Item1, d.Item2, 0)).Sz = 0.6;
                                    b.Put("PP-JB", ex - outv.Item1 * 7.5, ey - outv.Item2 * 7.5, flush, rot);
                                }
                            }
                        }
                        if (step != 0 && side >= 0)
                            for (int s = 0; s < cvs.Count; s++)
                                if ((10 * s) % step == 0 && s != 0) SetNode(K2(Pt(A, d, 10 * s)), Math.Min(cvs[s - 1], cvs[s]));
                    }
                    foreach (var p in nodeKeys)
                    {
                        int cv = nodes[p];
                        if (!skip.Contains(p) && Math.Max(t.Z0, cv) < t.Z1) AddPil(p, Math.Max(t.Z0, cv), t.Z1);
                    }
                    int x0 = t.Rect.A, y0 = t.Rect.B, x1 = t.Rect.C, y1 = t.Rect.D;
                    int ins = Math.Max(10, t.Cuts.Max());
                    foreach (var (z, h, kind) in layers)
                        if (kind == "open")
                        {
                            b.Fill(poly, z);
                            b.Fill(poly, z + 10);
                            if (Math.Min(x1 - x0, y1 - y0) >= 2 * ins + 20)
                                b.OutlineWalls(KitBuilder.Rect(x0 + ins, y0 + ins, x1 - ins, y1 - ins), z, 10, mat: "Dark");
                        }
                    if (same) continue;
                    b.Fill(poly, t.Z1, roof: true);
                    bool civil = Tower.IsCivil(t.Style) || (up == null && Math.Min(t.Rect.C - t.Rect.A, t.Rect.D - t.Rect.B) < 40);
                    foreach (var (A, B) in rails)
                    {
                        if (civil || (t.Style == "base" && up == null && ts.Blocks.Count == 1)) b.Rails(A, B, t.Z1);
                        else b.Walls(A, B, t.Z1, 5, mat: "Dark");
                        if (!civilB)
                        {
                            bool diag = A.X != B.X && A.Y != B.Y;
                            double L = Math.Sqrt((B.X - A.X) * (B.X - A.X) + (B.Y - A.Y) * (B.Y - A.Y));
                            int nseg = (int)Math.Round(L / (diag ? KitBuilder.D14 : 10), MidpointRounding.ToEven);
                            double rot = Deg(B.Y - A.Y, B.X - A.X);
                            for (int k = 0; k < nseg; k++)
                                b.Put(diag ? "FR-14" : "FR-10", A.X + (B.X - A.X) * k / nseg, A.Y + (B.Y - A.Y) * k / nseg, t.Z1 - 1, rot);
                        }
                    }
                }
                CrownItems(b, blk);
            }
            foreach (var key in pilKeys.OrderBy(p => p.Item1).ThenBy(p => p.Item2))
            {
                var ivs = pil[key].OrderBy(v => v.z0).ThenBy(v => v.z1).ToList();
                double z0 = ivs[0].z0, z1 = ivs[0].z1;
                for (int k = 1; k <= ivs.Count; k++)
                {
                    if (k < ivs.Count && ivs[k].z0 <= z1) z1 = Math.Max(z1, ivs[k].z1);
                    else
                    {
                        b.Pillar(key.Item1, key.Item2, z0, z1 - z0, large: true);
                        if (k < ivs.Count) { z0 = ivs[k].z0; z1 = ivs[k].z1; }
                    }
                }
            }
            foreach (var br in ts.Bridges)
            {
                var ta = ts.Blocks[br.A].Tiers.First(t => t.Z0 <= br.Z && br.Z < t.Z1);
                var tb = ts.Blocks[br.B].Tiers.First(t => t.Z0 <= br.Z && br.Z < t.Z1);
                int xa = ta.Rect.C, xb = tb.Rect.A;
                var rc = KitBuilder.Rect(xa, br.Y0, xb, br.Y0 + br.Width);
                b.Fill(rc, br.Z);
                bool gl = Tower.IsCivil(ta.Style);
                b.Walls(new V2(xa, br.Y0), new V2(xb, br.Y0), br.Z, 10, glass: gl, mat: gl ? null : "Dark");
                b.Walls(new V2(xb, br.Y0 + br.Width), new V2(xa, br.Y0 + br.Width), br.Z, 10, glass: gl, mat: gl ? null : "Dark");
                b.Fill(rc, br.Z + 10, roof: true);
                foreach (int y in new[] { br.Y0, br.Y0 + br.Width })
                    b.Beams(new V2(xa, y), new V2(xb, y), br.Z - KitBuilder.SLAB - KitBuilder.BLW / 2, large: true);
            }
            return b;
        }
    }
}
