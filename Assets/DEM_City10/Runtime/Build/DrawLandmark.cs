// Diva Ex Machina - 地標模板（對應 Python：DEM_Landmark.py）
// 軌道電梯基座：佔地 660 × 660 m，原點是西南角，中心在 (330, 330)。
//   地基：外圈圓環 R230 高 150、圓形核心 R150 高 220、十字翼寬 120 高 200（外牆往內傾 10°，末端門房）。
//   鋼骨巨腿 150～700 m、核心筒、環形甲板；上部塔身 700～900、塔頂 900～1000；電梯纜 1000～2500。
// 座標跟 Python 一樣是 Blender 座標（Z 上），逐件比對過。
using System;
using System.Collections.Generic;

namespace DivaExMachina.City10
{
    public static class DrawLandmark
    {
        public const int SIZE = 660;                  // 佔地邊長（十字翼斜牆腳 + 門房都在裡面）
        public const int TIP = 280;                   // 十字翼牆頂的末端離中心多遠（圓環外再伸出 50 m）
        public const int R_CORE = 150;                // 圓形核心半徑
        public const int R_RING = 230;                // 外圈圓環半徑
        public const int ARM = 120;                   // 十字翼寬
        public const int ARM_CUT = 0;                 // 十字翼末端的 45° 切角（0 = 不切）
        public const double BATTER = 10;              // 十字翼外牆往內傾的角度（度）
        public const int ZB = 150;                    // 外圈圓環高
        public const int ZA = 200;                    // 十字翼高
        public const int ZC = 220;                    // 圓形核心高
        public const int ZJ = 700;                    // 巨腿會合
        public const double LEG0 = 195, LEG1 = 50;
        static readonly (int z, int h, int c)[] DECKS = { (420, 140, 80), (560, 90, 50) };
        public const double C = SIZE / 2.0;
        static readonly double TAN = Math.Tan(22.5 * Math.PI / 180.0);

        static readonly Dictionary<string, string> Dark = new Dictionary<string, string> { { "Ext", "Dark" } };
        static readonly Dictionary<string, string> Glass = new Dictionary<string, string> { { "Ext", "Glass" } };
        static readonly Dictionary<string, string> Roof = new Dictionary<string, string> { { "Floor", "Roof" } };

        public static int BigN(int R) { return (int)Math.Round(2 * Math.PI * R / 10, MidpointRounding.ToEven); }
        static int PyRound(double v) { return (int)Math.Round(v, MidpointRounding.ToEven); }

        static List<V2> OctPoly(double h, double c, double cx = C, double cy = C)
        {
            return new List<V2>
            {
                new V2(cx - h + c, cy - h), new V2(cx + h - c, cy - h), new V2(cx + h, cy - h + c), new V2(cx + h, cy + h - c),
                new V2(cx + h - c, cy + h), new V2(cx - h + c, cy + h), new V2(cx - h, cy + h - c), new V2(cx - h, cy - h + c),
            };
        }

        static double LegH(double z)
        {
            double t = (ZJ - z) / (double)(ZJ - ZB);
            return LEG1 + (LEG0 - LEG1) * Math.Pow(t, 1.8);
        }

        static V2[] LegPoints(double z)
        {
            double h = LegH(z), s = h * TAN;
            return new[]
            {
                new V2(C + h, C - s), new V2(C + h, C + s), new V2(C + s, C + h), new V2(C - s, C + h),
                new V2(C - h, C + s), new V2(C - h, C - s), new V2(C - s, C - h), new V2(C + s, C - h),
            };
        }

        /// <summary>斜的方管（巨腿的一段）：四面 W-10 牆板沿腿的方向疊上去，四個角各一根 PX 巨柱。</summary>
        static void Tube(KitBuilder b, V3 P0, V3 P1, double w = 20)
        {
            var D = P1 - P0;
            double L = D.Length;
            D = D.Normalized();
            var U = D.Cross(new V3(0, 0, 1)).Normalized();
            var V = U.Cross(D).Normalized();
            int n = Math.Max(1, (int)Math.Ceiling(L / 10 - 1e-6));
            double seg = L / n, half = w / 2;
            foreach (var nrm in new[] { U, V, -U, -V })
            {
                var X = (-nrm).Cross(D);
                for (int i = 0; i < n; i++)
                {
                    var bs = P0 + D * (seg * i) + nrm * half - X * half;
                    for (int j = 0; j < (int)Math.Floor(w / 10); j++)
                        b.PutBasis("W-10", bs + X * (10 * j), X, -nrm).Sz = seg / 10;
                }
            }
            foreach (int su in new[] { -1, 1 })
                foreach (int sv in new[] { -1, 1 })
                {
                    var off = U * (su * half) + V * (sv * half);
                    b.RodLine(P0 + off, P1 + off, "PX-10");
                }
        }

        static V2 Lerp2(V2 a, V2 b, double t) { return new V2(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t); }

        /// <summary>把折線（建築在左手邊）的每一段往右手邊平移 d，相鄰兩段的直線求交點。頭尾兩點沿原本的段平移。</summary>
        static List<V2> OffsetChain(IList<V2> pts, double d)
        {
            var lines = new List<(V2 p, V2 r)>();
            for (int i = 0; i + 1 < pts.Count; i++)
            {
                V2 a = pts[i], b = pts[i + 1];
                double L = Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
                double nx = (b.Y - a.Y) / L, ny = -(b.X - a.X) / L;
                lines.Add((new V2(a.X + nx * d, a.Y + ny * d), new V2(b.X - a.X, b.Y - a.Y)));
            }
            var outl = new List<V2> { lines[0].p };
            for (int i = 0; i + 1 < lines.Count; i++)
            {
                var (p, r) = lines[i];
                var (q, s) = lines[i + 1];
                double den = r.X * s.Y - r.Y * s.X;
                double t = ((q.X - p.X) * s.Y - (q.Y - p.Y) * s.X) / den;
                outl.Add(new V2(p.X + r.X * t, p.Y + r.Y * t));
            }
            var (pl, rl) = lines[lines.Count - 1];
            outl.Add(new V2(pl.X + rl.X, pl.Y + rl.Y));
            return outl;
        }

        /// <summary>一層斜牆：底邊 A0→B0（高 z0）、頂邊 A1→B1（高 z1），翼的局部座標。hidden(四個角) 為真的那一片不放。</summary>
        static void SlabFace(KitBuilder b, Func<V2, V2> T, V2 A0, V2 B0, V2 A1, V2 B1, double z0, double z1, string kind, Func<V3[], bool> hidden)
        {
            V2 ta0 = T(A0), tb0 = T(B0), ta1 = T(A1), tb1 = T(B1);
            var a0 = new V3(ta0.X, ta0.Y, z0); var b0 = new V3(tb0.X, tb0.Y, z0);
            var a1 = new V3(ta1.X, ta1.Y, z1); var b1 = new V3(tb1.X, tb1.Y, z1);
            var X = (b0 - a0).Normalized();
            var m0 = (a0 + b0) / 2; var m1 = (a1 + b1) / 2;
            var S = m1 - m0;
            double slant = S.Length;
            S = S.Normalized();
            var Y = S.Cross(X);
            double L = ((b0 - a0).Length + (b1 - a1).Length) / 2;
            int n = Math.Max(1, PyRound(L / 10));
            double w = L / n;
            string mesh = kind == "slit" ? "W-10-SLV" : "W-10";
            var ov = kind == "dark" ? Dark : null;
            var start = m0 - X * (L / 2);
            for (int i = 0; i < n; i++)
            {
                var o = start + X * (w * i);
                if (hidden != null && hidden(new[] { o, o + X * w, o + S * slant, o + X * w + S * slant })) continue;
                var p = b.PutBasis(mesh, o, X, Y, ov);
                p.Sx = w / 10; p.Sz = slant / 10;
            }
        }

        static void Deck(KitBuilder b, double h, double c, double z, (double x0, double y0, double x1, double y1) hole, bool rails = true)
        {
            var poly = OctPoly(h, c);
            var (x0, y0, x1, y1) = hole;
            var skip = new HashSet<(int, int)>();
            for (int x = (int)x0; x < (int)x1; x += 10)
                for (int y = (int)y0; y < (int)y1; y += 10) skip.Add((x, y));
            b.Fill(poly, z, true, skip, new List<IList<V2>> { KitBuilder.Rect(x0, y0, x1, y1) });
            if (rails)
                for (int i = 0; i < 8; i++) b.Rails(poly[i], poly[(i + 1) % 8], z);
            double zb = z - KitBuilder.SLAB - KitBuilder.BLW / 2;
            for (int i = 0; i < 8; i++) b.Beams(poly[i], poly[(i + 1) % 8], zb, true);
            var spokes = new (V2, V2)[]
            {
                (new V2(x1, C), new V2(C + h, C)), (new V2(C - h, C), new V2(x0, C)),
                (new V2(C, y1), new V2(C, C + h)), (new V2(C, C - h), new V2(C, y0)),
            };
            foreach (var (A, B) in spokes) b.Beams(A, B, zb, true);
        }

        public static KitBuilder DrawElevator(IKit kit, double ox = 0, double oy = 0, string name = "Landmark_Elevator")
        {
            var b = new KitBuilder(name, ox, oy, kit);
            int N1 = BigN(R_CORE), N2 = BigN(R_RING);
            double Deg(int i, int n) => 360.0 * i / n;
            var Cc = new V2(C, C);

            void Drum(int R, int n, double z0, double z1, (double a, double b, string kind)[] bands)
            {
                foreach (var (za0, zb0, kind) in bands)
                {
                    double za = Math.Max(za0, z0), zb_ = Math.Min(zb0, z1);
                    var ov = kind == "dark" ? Dark : (kind == "glass" ? Glass : null);
                    double z = za;
                    while (zb_ - z >= 10 - KitBuilder.EPS)
                    {
                        for (int i = 0; i < n; i++) b.Put(b.W($"W-ARCB-{R}"), C, C, z, Deg(i, n), ov);
                        z += 10;
                    }
                    if (zb_ - z >= 5 - KitBuilder.EPS)
                        for (int i = 0; i < n; i++) b.Put(b.W($"W-ARCB-{R}-H5"), C, C, z, Deg(i, n), ov);
                }
            }

            b.SetWall(1.0);
            Drum(R_RING, N2, 0, ZB, new[] { (0.0, 40.0, "dark"), (40.0, 60.0, "ext"), (60.0, 70.0, "glass"), (70.0, 100.0, "ext"), (100.0, 110.0, "glass"),
                                           (110.0, 140.0, "ext"), (140.0, 150.0, "dark") });
            Drum(R_CORE, N1, ZB, ZC, new[] { ((double)ZB, ZC - 30.0, "ext"), (ZC - 30.0, ZC - 20.0, "glass"), (ZC - 20.0, (double)ZC, "dark") });
            for (int i = 0; i < N2; i++)
            {
                b.Put(b.W($"F-SECB-{R_CORE}-{R_RING}"), C, C, ZB, Deg(i, N2), Roof);
                b.Put($"RL-ARCB-{R_RING}", C, C, ZB, Deg(i, N2));
                b.Put($"B-ARCB-{R_RING}", C, C, ZB - 1, Deg(i, N2));
            }
            for (int i = 0; i < N1; i++)
            {
                b.Put(b.W($"F-SECB-0-{R_CORE}"), C, C, ZC, Deg(i, N1), Roof);
                b.Put($"RL-ARCB-{R_CORE}", C, C, ZC, Deg(i, N1));
                b.Put($"B-ARCB-{R_CORE}", C, C, ZC - 1, Deg(i, N1));
            }

            // 十字翼：斜牆一層 10 m 疊上去，稜線 PX 巨柱，末端門房
            int hw = ARM / 2, ct = ARM_CUT;
            double dd = ZA * Math.Tan(BATTER * Math.PI / 180.0);
            for (int k = 0; k < 4; k++)
            {
                double th = (90 * k) * Math.PI / 180.0;
                int cs = PyRound(Math.Cos(th)), sn = PyRound(Math.Sin(th));
                V2 T(V2 p) => new V2(C + cs * p.X - sn * p.Y, C + sn * p.X + cs * p.Y);
                V2 Tu(double u, double v) => T(new V2(u, v));
                int tip = TIP, u0 = R_CORE - 10;
                var top0 = new List<V2> { new V2(u0, -hw), new V2(tip - ct, -hw), new V2(tip, -hw + ct), new V2(tip, hw - ct), new V2(tip - ct, hw), new V2(u0, hw) };
                var top = new List<V2>();
                for (int i = 0; i < top0.Count; i++)
                    if (i == 0 || top0[i].X != top0[i - 1].X || top0[i].Y != top0[i - 1].Y) top.Add(top0[i]);
                var bot = OffsetChain(top, dd);
                int nf = top.Count - 1;
                for (int f = 0; f < nf; f++)
                    for (int z = 0; z < ZA; z += 10)
                    {
                        double t0 = z / (double)ZA, t1 = (z + 10) / (double)ZA;
                        V2 A0 = Lerp2(bot[f], top[f], t0), B0 = Lerp2(bot[f + 1], top[f + 1], t0);
                        V2 A1 = Lerp2(bot[f], top[f], t1), B1 = Lerp2(bot[f + 1], top[f + 1], t1);
                        // 圓環裡面看不到的牆板不放：一片一片判斷（四個角都在圓環裡才省）
                        Func<V3[], bool> hid = null;
                        if (z + 10 <= ZB)
                            hid = q =>
                            {
                                foreach (var p in q) if (Math.Sqrt((p.X - C) * (p.X - C) + (p.Y - C) * (p.Y - C)) >= R_RING - 2) return false;
                                return true;
                            };
                        string kind = z < 100 || z >= ZA - 10 ? "dark" : "slit";
                        SlabFace(b, T, A0, B0, A1, B1, z, z + 10, kind, hid);
                    }
                for (int j = 1; j < nf; j++)
                {
                    V2 P0 = T(bot[j]), P1 = T(top[j]);
                    b.RodLine(new V3(P0.X, P0.Y, 0), new V3(P1.X, P1.Y, ZA - KitBuilder.SLAB), "PX-10");
                }
                for (int i = 0; i + 1 < top.Count; i++) b.Rails(T(top[i]), T(top[i + 1]), ZA);
                var roof = new List<V2> { Tu(R_CORE - 40, -hw) };
                for (int i = 1; i < top.Count - 1; i++) roof.Add(T(top[i]));
                roof.Add(Tu(R_CORE - 40, hw));
                b.Fill(roof, ZA, true);
                // 末端大門：直立門房從斜牆腳再往外凸出（對齊 10 m 格線），40 m 寬、50 m 高
                double gx = Math.Ceiling((tip + dd) / 10) * 10 + 10;
                var G = new[] { Tu(gx - 30, -20), Tu(gx, -20), Tu(gx, 20), Tu(gx - 30, 20) };
                b.Walls(G[0], G[1], 0, 50, mat: "Dark");
                b.Walls(G[1], G[2], 0, 50, mat: "Dark", doors: new List<(int, string)> { (0, k % 2 == 0 ? "W-HD-40_Open" : "W-HD-40_Closed") });
                b.Walls(G[2], G[3], 0, 50, mat: "Dark");
                b.Fill(G, 0);
                b.Fill(G, 50, true);
                for (int i = 0; i < 3; i++) b.Rails(G[i], G[i + 1], 50);
                for (int i = 1; i < 3; i++) b.Pillar(G[i].X, G[i].Y, 0, 50 - KitBuilder.SLAB, huge: true);
                double rot = 90 * k + 90;
                foreach (int e in new[] { 0, 4 })
                {
                    var q = Tu(gx, -20 + 10 * e);
                    for (int z = 0; z < 40; z += 10) b.Put("FR-V-10", q.X, q.Y, z, rot);
                }
                for (int j = 0; j < 4; j++)
                {
                    var q = Tu(gx, -20 + 10 * j);
                    b.Put("FR-10", q.X, q.Y, 40, rot);
                }
            }
            b.SetWall(KitBuilder.T);

            // 核心屋頂：中央 R30 電梯月台、四周筒倉；圓環屋頂：腿之間的機房
            var core = (C - 20, C - 20, C + 20, C + 20);
            for (int k = 0; k < 4; k++)
            {
                b.ArcWalls(Cc, k, 30, ZC, 10, glass: false);
                b.ArcWalls(Cc, k, 30, ZC + 10, 10, glass: true);
                b.Put(b.W("F-QC-30"), C, C, ZC + 20, 90 * k, Roof);
                b.Put("RL-ARC-30", C, C, ZC + 20, 90 * k);
                b.Put("B-ARC-30", C, C, ZC + 10, 90 * k);
            }
            foreach (var (sx, sy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                foreach (int off in new[] { -18, 18 })
                    b.RoundTower(new V2(C + sx * 95 + sy * off, C + sy * 95 + sx * off), 10, ZC, 40, roof: "S");
            for (int k = 0; k < 4; k++)
            {
                double th = (45 + 90 * k) * Math.PI / 180.0;
                int cx = PyRound((C + 190 * Math.Cos(th)) / 10) * 10, cy = PyRound((C + 190 * Math.Sin(th)) / 10) * 10;
                var box = KitBuilder.Rect(cx - 10, cy - 10, cx + 10, cy + 10);
                b.OutlineWalls(box, ZB, 15, mat: "Dark");
                b.Fill(box, ZB + 15, true);
                for (int i = 0; i < 4; i++) b.Rails(box[i], box[(i + 1) % 4], ZB + 15);
            }

            // 巨腿：腳座 20 × 20 × 10，腿是 20 × 20 m 的斜方管
            foreach (var f in LegPoints(ZB))
            {
                int x0 = PyRound(f.X / 10) * 10 - 10, y0 = PyRound(f.Y / 10) * 10 - 10;
                var foot = KitBuilder.Rect(x0, y0, x0 + 20, y0 + 20);
                b.OutlineWalls(foot, ZB, 10, mat: "Dark");
                b.Fill(foot, ZB + 10, true);
            }
            var zs = new List<int> { ZB + 10 };
            for (int z = ZB + 50; z < ZJ + 1; z += 50) zs.Add(z);
            for (int leg = 0; leg < 8; leg++)
            {
                var pts = new List<V3>();
                foreach (int z in zs) { var p = LegPoints(z)[leg]; pts.Add(new V3(p.X, p.Y, z)); }
                pts[0] = new V3(PyRound(pts[0].X / 10) * 10, PyRound(pts[0].Y / 10) * 10, ZB + 10);
                for (int i = 0; i + 1 < pts.Count; i++) Tube(b, pts[i], pts[i + 1]);
            }

            // 核心筒 ZC～ZJ
            var cpoly = KitBuilder.Rect(core.Item1, core.Item2, core.Item3, core.Item4);
            for (int i = 0; i < 4; i++)
                b.Walls(cpoly[i], cpoly[(i + 1) % 4], ZC, ZJ - ZC, mat: "Dark",
                        doors: i == 0 || i == 2 ? new List<(int, string)> { (1, "W-HD-20_Open") } : null);
            foreach (var p in cpoly) b.Pillar(p.X, p.Y, ZC, ZJ - ZC - KitBuilder.SLAB, huge: true);
            for (int z = ZC + 30; z < ZJ; z += 50)
                for (int i = 0; i < 4; i++) b.Beams(cpoly[i], cpoly[(i + 1) % 4], z, true);

            // 環形甲板、會合處的大甲板
            foreach (var (z, h, c) in DECKS) Deck(b, h, c, z, core);
            Deck(b, 90, 50, ZJ, core);

            // 上部塔身 ZJ～900：80 × 80，直條窄窗立面，每 50 m 一道深色腰帶；四角 R10 圓柱到 940 m
            var body = KitBuilder.Rect(C - 40, C - 40, C + 40, C + 40);
            for (int i = 0; i < 4; i++)
            {
                V2 A = body[i], B = body[(i + 1) % 4];
                for (int z = ZJ; z < 900; z += 50)
                {
                    b.Walls(A, B, z, 45, panel: "W-10-SLV");
                    b.Walls(A, B, z + 45, 5, mat: "Dark");
                }
            }
            foreach (var p in body) b.RoundTower(p, 10, ZJ, 940 - ZJ, roof: "T");

            // 900 對接甲板、塔頂 900～1000
            Deck(b, 70, 30, 900, (C - 40, C - 40, C + 40, C + 40));
            b.Fill(body, 900, true);
            for (int i = 0; i < 4; i++)
            {
                b.Walls(cpoly[i], cpoly[(i + 1) % 4], 900, 70, mat: "Dark", doors: i == 0 ? new List<(int, string)> { (1, "W-10-DR_Open") } : null);
                b.Walls(cpoly[i], cpoly[(i + 1) % 4], 970, 30, glass: true);
            }
            foreach (var p in cpoly) b.Pillar(p.X, p.Y, 900, 100 - KitBuilder.SLAB, huge: true);
            b.Fill(cpoly, 1000, true);
            for (int i = 0; i < 4; i++) b.Rails(cpoly[i], cpoly[(i + 1) % 4], 1000);

            // 電梯纜 1000～2500：10 × 10 細鋼骨
            double t0_ = C - 5, t1_ = C + 5;
            var tet = KitBuilder.Rect(t0_, t0_, t1_, t1_);
            foreach (var p in tet) b.Pillar(p.X, p.Y, 1000, 1500, large: true);
            for (int z = 1010; z < 2500; z += 10)
                for (int i = 0; i < 4; i++)
                {
                    V2 A = tet[i], B = tet[(i + 1) % 4];
                    b.Beams(A, B, z);
                    if (Py.Mod(z / 10 + i, 2) == 0)
                    {
                        double rotd = Math.Atan2((B.Y - A.Y) / 10.0, (B.X - A.X) / 10.0) * 180.0 / Math.PI;
                        b.Put("B-D10", A.X, A.Y, z - 10, rotd);
                        b.Put("B-D10", B.X, B.Y, z - 10, rotd + 180);
                    }
                }
            var pod = KitBuilder.Rect(C - 10, C - 10, C + 10, C + 10);
            const int zp = 1600;
            b.Fill(pod, zp);
            b.OutlineWalls(pod, zp, 5, mat: "Dark");
            b.OutlineWalls(pod, zp + 5, 10, glass: true);
            b.OutlineWalls(pod, zp + 15, 5, mat: "Dark");
            b.Fill(pod, zp + 20, true);
            return b;
        }

        /// <summary>軌道電梯基座的碰撞體（Blender 座標，原點是佔地西南角）。
        /// boxes：軸對齊方塊 (最小角, 最大角)；hulls：凸體，底面一圈點 + 頂面一圈點（點數相同、同樣順序）。</summary>
        public static void ElevatorColliders(List<(V3 mn, V3 mx)> boxes, List<(List<V3> lo, List<V3> hi)> hulls)
        {
            void Box(double x0, double y0, double z0, double x1, double y1, double z1) { boxes.Add((new V3(x0, y0, z0), new V3(x1, y1, z1))); }
            void Cyl(double cx, double cy, double R, double z0, double z1, int n)
            {
                var lo = new List<V3>(); var hi = new List<V3>();
                for (int i = 0; i < n; i++)
                {
                    double a = 2 * Math.PI * i / n, r = R / Math.Cos(Math.PI / n);    // 外切多邊形，不會比牆面小
                    lo.Add(new V3(cx + r * Math.Cos(a), cy + r * Math.Sin(a), z0));
                    hi.Add(new V3(cx + r * Math.Cos(a), cy + r * Math.Sin(a), z1));
                }
                hulls.Add((lo, hi));
            }
            Cyl(C, C, R_RING, 0, ZB, 32);                                  // 外圈圓環
            Cyl(C, C, R_CORE, ZB, ZC, 32);                                 // 核心
            Cyl(C, C, 30, ZC, ZC + 20, 16);                                // 電梯月台
            int hw = ARM / 2;
            double dd = ZA * Math.Tan(BATTER * Math.PI / 180.0);
            for (int k = 0; k < 4; k++)                                    // 十字翼：牆腳一圈、牆頂一圈
            {
                double th = (90 * k) * Math.PI / 180.0;
                int cs = PyRound(Math.Cos(th)), sn = PyRound(Math.Sin(th));
                V3 T(double u, double v, double z) => new V3(C + cs * u - sn * v, C + sn * u + cs * v, z);
                int u0 = R_CORE - 10;
                hulls.Add((new List<V3> { T(u0, -hw - dd, 0), T(TIP + dd, -hw - dd, 0), T(TIP + dd, hw + dd, 0), T(u0, hw + dd, 0) },
                           new List<V3> { T(u0, -hw, ZA), T(TIP, -hw, ZA), T(TIP, hw, ZA), T(u0, hw, ZA) }));
                double gx = Math.Ceiling((TIP + dd) / 10) * 10 + 10;        // 門房
                V3 g0 = T(gx - 30, -20, 0), g1 = T(gx, 20, 50);
                Box(Math.Min(g0.X, g1.X), Math.Min(g0.Y, g1.Y), 0, Math.Max(g0.X, g1.X), Math.Max(g0.Y, g1.Y), 50);
            }
            foreach (var (sx, sy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })   // 筒倉
                foreach (int off in new[] { -18, 18 })
                {
                    double px = C + sx * 95 + sy * off, py = C + sy * 95 + sx * off;
                    Box(px - 10, py - 10, ZC, px + 10, py + 10, ZC + 40);
                }
            for (int k = 0; k < 4; k++)                                    // 圓環屋頂的機房
            {
                double th = (45 + 90 * k) * Math.PI / 180.0;
                int cx = PyRound((C + 190 * Math.Cos(th)) / 10) * 10, cy = PyRound((C + 190 * Math.Sin(th)) / 10) * 10;
                Box(cx - 10, cy - 10, ZB, cx + 10, cy + 10, ZB + 15);
            }
            foreach (var f in LegPoints(ZB))                               // 腳座
            {
                int x0 = PyRound(f.X / 10) * 10 - 10, y0 = PyRound(f.Y / 10) * 10 - 10;
                Box(x0, y0, ZB, x0 + 20, y0 + 20, ZB + 10);
            }
            var zs = new List<int> { ZB + 10 };                            // 巨腿：每一段一個斜方管
            for (int z = ZB + 50; z < ZJ + 1; z += 50) zs.Add(z);
            for (int leg = 0; leg < 8; leg++)
            {
                var pts = new List<V3>();
                foreach (int z in zs) { var p = LegPoints(z)[leg]; pts.Add(new V3(p.X, p.Y, z)); }
                pts[0] = new V3(PyRound(pts[0].X / 10) * 10, PyRound(pts[0].Y / 10) * 10, ZB + 10);
                for (int i = 0; i + 1 < pts.Count; i++)
                {
                    var D = (pts[i + 1] - pts[i]).Normalized();
                    var U = D.Cross(new V3(0, 0, 1)).Normalized() * 10;
                    var V = U.Cross(D).Normalized() * 10;
                    var lo = new List<V3>(); var hi = new List<V3>();
                    foreach (var (su, sv) in new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) })
                    {
                        lo.Add(pts[i] + U * su + V * sv);
                        hi.Add(pts[i + 1] + U * su + V * sv);
                    }
                    hulls.Add((lo, hi));
                }
            }
            Box(C - 20, C - 20, ZC, C + 20, C + 20, ZJ);                   // 核心筒
            foreach (var (z, h, c) in DECKS) DeckCol(z, h, c);
            DeckCol(ZJ, 90, 50);
            DeckCol(900, 70, 30);
            void DeckCol(double z, double h, double c)
            {
                var poly = OctPoly(h, c);
                var lo = new List<V3>(); var hi = new List<V3>();
                foreach (var p in poly) { lo.Add(new V3(p.X, p.Y, z - KitBuilder.SLAB)); hi.Add(new V3(p.X, p.Y, z)); }
                hulls.Add((lo, hi));
            }
            Box(C - 40, C - 40, ZJ, C + 40, C + 40, 900);                  // 上部塔身
            foreach (var p in KitBuilder.Rect(C - 40, C - 40, C + 40, C + 40)) Box(p.X - 10, p.Y - 10, ZJ, p.X + 10, p.Y + 10, 940);
            Box(C - 20, C - 20, 900, C + 20, C + 20, 1000);                // 塔頂
            Box(C - 5, C - 5, 1000, C + 5, C + 5, 2500);                   // 電梯纜
            Box(C - 10, C - 10, 1600, C + 10, C + 10, 1620);               // 升降艙
        }
    }
}
