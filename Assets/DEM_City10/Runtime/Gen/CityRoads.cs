// Diva Ex Machina - 10 m 積木城市：城市道路的 3D 網格（2026-11-22，第二版：向量化的道路）。
// Jin 2026-11-22：寧可多做幾種角度的道路積木，也不要彎彎曲曲的路；角度太多的話就寫程式自動生成需要的轉角。
// 所以第一版（遮罩模糊 → 等高線）整個換掉，改成跟積木一樣的組法：
//   1. 規劃圖的路面遮罩 → 細線化 → 路網圖（路口、端點、路段）。靠得很近的路口合併成一個。
//   2. 每條路段先平均（前後各 30 m）再用 Douglas–Peucker 簡化成折線（誤差 1.5 m），每個轉折點放一段圓弧（轉角半徑盡量大，最大 120 m）：
//      路 = 直線段 + 自動生成的圓弧轉角，寬度固定（10 / 20 / 30 m，照遮罩量到的寬度取最近的一種）。
//   3. 路口：每條接進來的路在「不會跟隔壁的路重疊」的距離切斷，路口面是各條路的端口用圓角（貝茲曲線）接起來的多邊形。
//   4. 死路盡頭有迴車圈（規劃圖加的）就放一個圓盤；地標保留地裡照舊接到基底的高度。
// 頂點高度 = 地形 + 0.3 m（跟積木的路面板一樣厚），路緣往下 1.2 m 的側邊蓋住跟地形的縫。
// 標線（跟積木一樣的尺寸）：路邊白實線（路緣往內 0.4～0.7 m，路口的圓角也有）、雙黃線、車道白虛線（3 m 實 2 m 空）、
// 路口的斑馬線、停止線（靠右行駛，只畫往路口開的那一半）。地標保留地裡不畫標線。
// 這一層不用 UnityEngine，可以在 Unity 外面用 .NET 編譯測試。座標一律是 City10Region 的本地座標（公尺，x 往東、z 往北）。
using System;
using System.Collections.Generic;
using NV = System.Numerics.Vector3;

namespace DivaExMachina.City10
{
    public sealed class RoadChunk
    {
        public int Cx, Cz;                                  // 第幾塊（× CityRoads.CHUNK 公尺）
        public readonly List<float> V = new List<float>();  // 頂點 x, y, z（相對這一塊的西南角）
        public readonly List<int>[] Sub = { new List<int>(), new List<int>(), new List<int>(), new List<int>(), new List<int>(), new List<int>() };   // 路面、側邊、白線、黃線、鋼構、主梁
        public int VertexCount => V.Count / 3;
    }

    public static class CityRoads
    {
        public const float CHUNK = 1000f;
        public const float STEP = 5f;          // 細線化用的格子（公尺）
        public const float LIFT = 0.3f;        // 路面高出地形（= 積木 ROAD_T）
        public const float SKIRT = 1.2f;       // 側邊往下
        public const float LINE_LIFT = 0.05f;
        public const float CLEAR_DROP = 0.12f; // 保留地裡的路面比基底的路低這麼多
        public const float BLEND = 80f;        // 保留地外這個距離內，路面高度從地形慢慢接到基底
        public const float CW_LEN = 3f;        // 斑馬線長（沿著路）
        public const float STOP_W = 0.4f;      // 停止線寬
        public const float SIMPLIFY = 1.5f;    // 折線簡化的誤差（公尺）
        public const float R_MAX = 120f;       // 轉角圓弧最大半徑
        public const float DEV_MAX = 4f;       // 圓弧離原本轉折點最多偏多少（公尺）：轉角不會切進旁邊的建築
        public const float ROW = 4f;           // 路面頂點間距（沿路、橫向）
        public const float BAR_H = 1.1f, BAR_T = 0.3f;   // 坡道欄杆高、厚（跟積木 BR-BAR 一樣）
        public static readonly string[] Slots = { "Road", "Floor", "LineW", "LineY", "Steel", "Rail" };

        public sealed class Stats { public int Chunks, Vertices, Triangles, Paths, Junctions, Crossings, Arcs, Bulbs, Ramps, Piers, Girders, DeckTruss, Through; public double KmCenter; }

        sealed class Piece
        {
            public readonly List<float> V = new List<float>();
            public readonly List<int>[] Sub = { new List<int>(), new List<int>(), new List<int>(), new List<int>(), new List<int>(), new List<int>() };
            public int Add(float x, float y, float z) { V.Add(x); V.Add(y); V.Add(z); return V.Count / 3 - 1; }
            public void Tri(int s, int a, int b, int c) { Sub[s].Add(a); Sub[s].Add(b); Sub[s].Add(c); }
        }

        sealed class Smp { public float X, Z, Tx, Tz, S; }                                   // 中線取樣：位置、切線、弧長

        sealed class Edge
        {
            public List<(float x, float z)> P;   // 街道網的折線（公尺）
            public int A, B;                     // 兩頭的節點
            public float Hw;                     // 半路寬
            public List<Smp> C;                  // 中線（直線 + 圓弧）
            public float Len => C[C.Count - 1].S;
            public float Cut0, Cut1;             // 兩頭在路口切掉多少
            public bool Ramp;                    // 斷崖坡道：R0 之前貼地形，R0 → R1 等坡度升到終點的路面高度，R1 之後平的
            public float Y0, Y1, R0 = 0, R1 = 1;
        }

        sealed class Node
        {
            public float X, Z;
            public byte End;                     // RoadNet.END_*
            public bool Junction;
            public float Bulb;                   // 迴車圈半徑（0 = 沒有）
            public readonly List<(Edge e, bool atStart)> Arms = new List<(Edge, bool)>();
        }

        /// <param name="net">街道網（StreetNet，公尺，City10Region 本地座標）</param>
        /// <param name="nx">規劃圖的格子數（每格 10 m）</param>
        /// <param name="clear">地標保留地（可以是 null）</param>
        /// <param name="ground">本地 (x, z) → 地形高度（本地 y），沒有地形回傳 NaN</param>
        /// <param name="baseY">本地 (x, z) → 最近的地標底座高度（本地 y）；clear 是 null 時不會用到</param>
        public static List<RoadChunk> Build(RoadNet net, int nx, int ny, bool[] clear, Func<float, float, float> ground, Func<float, float, float> baseY, out Stats st)
        {
            st = new Stats();
            var stats = st;
            int n = nx * ny;
            double[] dClear = null;
            if (clear != null)
            {
                var notClear = new bool[n];
                bool any = false;
                for (int i = 0; i < n; i++) { notClear[i] = !clear[i]; any |= clear[i]; }
                if (any) dClear = CityPlan.Edt(notClear, nx, ny);
            }

            // 地形高度（Jin 2026-11-22：路插進地面、地形從路面底下一塊一塊穿出來）：
            // 每 2 m 一個格點，取格點和周圍八個格點（±2 m）的最高點，路面上的點再用格點雙線性內插。
            // 地形比路面頂點間距（4 m）細的起伏，就不會從路面底下穿出來
            var raw = new Dictionary<long, float>();
            var gcache = new Dictionary<long, float>();
            float lastGround = 0;
            float Raw(int ix, int iz)
            {
                long key = ((long)ix << 32) ^ (uint)iz;
                if (raw.TryGetValue(key, out float v)) return v;
                v = ground(ix * 2f, iz * 2f);
                raw[key] = v;
                return v;
            }
            float GNode(int ix, int iz)
            {
                long key = ((long)ix << 32) ^ (uint)iz;
                if (gcache.TryGetValue(key, out float g)) return g;
                g = float.NegativeInfinity;
                for (int a = -1; a <= 1; a++)
                    for (int b = -1; b <= 1; b++)
                    {
                        float v = Raw(ix + a, iz + b);
                        if (!float.IsNaN(v) && v > g) g = v;
                    }
                if (float.IsNegativeInfinity(g)) g = lastGround; else lastGround = g;
                gcache[key] = g;
                return g;
            }
            float Ground(float x, float z)
            {
                float u = x / 2f, v = z / 2f;
                int ix = (int)Math.Floor(u), iz = (int)Math.Floor(v);
                float fu = u - ix, fv = v - iz;
                return (GNode(ix, iz) * (1 - fu) + GNode(ix + 1, iz) * fu) * (1 - fv) + (GNode(ix, iz + 1) * (1 - fu) + GNode(ix + 1, iz + 1) * fu) * fv;
            }
            float SurfaceY(float x, float z)
            {
                float g = Ground(x, z) + LIFT;
                float h = g;
                if (dClear != null)
                {
                    int cx = Math.Min(nx - 1, Math.Max(0, (int)(x / 10))), cz = Math.Min(ny - 1, Math.Max(0, (int)(z / 10)));
                    double dm = dClear[cz * nx + cx] * 10;
                    if (dm < BLEND)
                    {
                        float baseRoad = baseY(x, z);
                        float b = baseRoad - CLEAR_DROP;
                        float t = (float)(dm / BLEND);
                        t = t * t * (3 - 2 * t);
                        h = b + (h - b) * t;
                        // Jin 2026-11-22（基底旁邊的路整段陷進地面）：基底周圍的地形比基底的路高的地方，往基底高度拉就會埋進地形。
                        // 保留地外：路面不低於地形 + 0.3 m。保留地裡：地形低於基底的路才躲到基底的路底下，不然照地形（那裡基底的路本身也埋在地形裡）
                        if (dm > 0) h = Math.Max(h, g);
                        else if (g > baseRoad + 0.05f) h = g;
                    }
                }
                return h;
            }
            bool NoMarkAt(float x, float z, float border)
            {
                if (x < border || z < border || x > nx * 10 - border || z > ny * 10 - border) return true;
                if (dClear == null) return false;
                int cx = Math.Min(nx - 1, Math.Max(0, (int)(x / 10))), cz = Math.Min(ny - 1, Math.Max(0, (int)(z / 10)));
                return dClear[cz * nx + cx] < 0.5;
            }

            // ---- 路網：節點、路段（只接兩條路的節點把兩段接成一段）
            var nodes = new Dictionary<int, Node>();
            for (int i = 0; i < net.Nodes.Count; i++) nodes[i] = new Node { X = net.Nodes[i].X, Z = net.Nodes[i].Z, End = net.Nodes[i].End };
            var edges = new List<Edge>();
            foreach (var re in net.Edges) edges.Add(new Edge { P = new List<(float, float)>(re.P), A = re.A, B = re.B, Hw = re.Hw, Ramp = re.Kind == RoadNet.K_RAMP, R0 = re.R0, R1 = re.R1 });
            bool merged = true;
            while (merged)
            {
                merged = false;
                var inc = new Dictionary<int, List<(Edge e, bool atStart)>>();
                foreach (var e in edges)
                {
                    if (!inc.TryGetValue(e.A, out var la)) inc[e.A] = la = new List<(Edge, bool)>();
                    la.Add((e, true));
                    if (!inc.TryGetValue(e.B, out var lb)) inc[e.B] = lb = new List<(Edge, bool)>();
                    lb.Add((e, false));
                }
                foreach (var kv in inc)
                {
                    if (kv.Value.Count != 2 || kv.Value[0].e == kv.Value[1].e) continue;
                    var (e1, s1) = kv.Value[0];
                    var (e2, s2) = kv.Value[1];
                    if (Math.Abs(e1.Hw - e2.Hw) > 0.1f || e1.Ramp || e2.Ramp) continue;               // 寬度不一樣的、坡道不接
                    var p1 = new List<(float x, float z)>(e1.P); if (s1) p1.Reverse();           // e1 結束在這個節點
                    var p2 = new List<(float x, float z)>(e2.P); if (!s2) p2.Reverse();          // e2 從這個節點開始
                    p1.AddRange(p2.GetRange(1, p2.Count - 1));
                    var ne = new Edge { P = p1, A = s1 ? e1.B : e1.A, B = s2 ? e2.B : e2.A, Hw = e1.Hw };
                    edges.Remove(e1); edges.Remove(e2); edges.Add(ne);
                    merged = true;
                    break;
                }
            }
            foreach (var e in edges)
            {
                nodes[e.A].Arms.Add((e, true));
                nodes[e.B].Arms.Add((e, false));
            }
            foreach (var nd in nodes.Values)
            {
                nd.Junction = nd.Arms.Count >= 3;
                if (nd.Arms.Count == 1 && nd.End == RoadNet.END_BULB) nd.Bulb = 25f;
            }

            // ---- 每條路：折線簡化、圓弧轉角
            foreach (var e in edges)
            {
                if (e.Ramp) { e.C = FromPolyline(e.P); continue; }                               // 坡道的迴圈已經是精確的幾何
                var pts = Simplify(e.P, SIMPLIFY);
                e.C = Fillet(pts, e.Hw, stats);
            }
            edges.RemoveAll(e => e.C.Count < 2 || e.Len < 1);
            foreach (var nd in nodes.Values) nd.Arms.RemoveAll(a => !edges.Contains(a.e));
            foreach (var e in edges)
                if (e.Ramp)
                {
                    float sa = e.R0 * e.Len;
                    var a0 = At(e.C, sa);
                    e.Y0 = SurfaceY(a0.X, a0.Z);                                                // 開始上坡的地方
                    e.Y1 = SurfaceY(e.C[e.C.Count - 1].X, e.C[e.C.Count - 1].Z);                 // 崖頂那頭的路面
                    stats.Ramps++;
                }
            // 坡道的路面高度：R0 之前貼地形、R0 → R1 等坡度、R1 之後平的（Jin 2026-11-22：之前「不低於地形」的保險在崖邊把路面整段頂起來，變成一個台階）
            float RampY(Edge e, Smp c)
            {
                float sa = e.R0 * e.Len, sb = e.R1 * e.Len;
                if (c.S <= sa) return SurfaceY(c.X, c.Z);
                if (c.S >= sb) return e.Y1;
                return e.Y0 + (e.Y1 - e.Y0) * (c.S - sa) / Math.Max(1e-3f, sb - sa);
            }

            // ---- 路口：每條路在哪裡切斷
            foreach (var nd in nodes.Values)
            {
                if (!nd.Junction) continue;
                if (nd.Arms.Count < 3) { nd.Junction = false; continue; }
                stats.Junctions++;
                int m = nd.Arms.Count;
                var ang = new float[m];
                for (int k = 0; k < m; k++)
                {
                    var (e, atStart) = nd.Arms[k];
                    var q = At(e.C, atStart ? Math.Min(20, e.Len / 2) : e.Len - Math.Min(20, e.Len / 2));
                    ang[k] = (float)Math.Atan2(q.Z - nd.Z, q.X - nd.X);
                }
                var order = new int[m];
                for (int k = 0; k < m; k++) order[k] = k;
                Array.Sort(order, (a, b) => ang[a].CompareTo(ang[b]));
                var sorted = new List<(Edge e, bool atStart)>();
                foreach (int k in order) sorted.Add(nd.Arms[k]);
                nd.Arms.Clear(); nd.Arms.AddRange(sorted);
                var a2 = new float[m];
                for (int k = 0; k < m; k++) a2[k] = ang[order[k]];
                for (int k = 0; k < m; k++)
                {
                    var (e, atStart) = nd.Arms[k];
                    float wi = e.Hw, need = 0;
                    for (int side = 0; side < 2; side++)
                    {
                        int j = side == 0 ? (k + 1) % m : (k + m - 1) % m;
                        float phi = side == 0 ? a2[j] - a2[k] : a2[k] - a2[j];
                        while (phi < 0) phi += (float)(2 * Math.PI);
                        while (phi >= 2 * Math.PI) phi -= (float)(2 * Math.PI);
                        if (phi > Math.PI * 0.94) continue;                                       // 對面的路：不會重疊
                        float wj = nd.Arms[j].e.Hw;
                        float sp = (float)Math.Sin(phi), cp = (float)Math.Cos(phi);
                        need = Math.Max(need, sp < 0.05f ? 80 : (wj + wi * cp) / sp);
                    }
                    float cut = Math.Max(need + 8, wi + 4);                                       // 再留 8 m 給圓角
                    cut = Math.Min(cut, Math.Min(80, e.Len * (nodes[atStart ? e.B : e.A].Junction ? 0.45f : 0.9f)));
                    if (atStart) e.Cut0 = cut; else e.Cut1 = cut;
                }
            }
            foreach (var e in edges)                                                            // 迴車圈：路停在圓盤裡面
            {
                if (nodes[e.A].Bulb > 0) e.Cut0 = Math.Min(e.Len * 0.5f, nodes[e.A].Bulb * 0.5f);
                if (nodes[e.B].Bulb > 0) e.Cut1 = Math.Min(e.Len * 0.5f, nodes[e.B].Bulb * 0.5f);
            }

            var pieces = new List<Piece>();
            int crossings = 0;

            // ---- 路面：沿中線一段一段（每段最多 100 m），橫向每 5 m 一個頂點
            foreach (var e in edges)
            {
                float s0 = e.Cut0, s1 = e.Len - e.Cut1;
                if (s1 - s0 < 0.5f) continue;
                stats.Paths++;
                var sec = Section(e.C, s0, s1, ROW);
                stats.KmCenter += (s1 - s0) / 1000.0;
                int cols = Math.Max(2, (int)Math.Ceiling(2 * e.Hw / ROW));
                bool cap0 = nodes[e.A].Arms.Count == 1 && nodes[e.A].Bulb == 0, cap1 = nodes[e.B].Arms.Count == 1 && nodes[e.B].Bulb == 0;   // 平的盡頭：端面也要側邊
                float depth = SKIRT;
                for (int a = 0; a + 1 < sec.Count; a += 20)
                {
                    int b = Math.Min(sec.Count - 1, a + 20);
                    var pc = new Piece();
                    var rows = new List<int[]>();
                    for (int k = a; k <= b; k++)
                    {
                        var c = sec[k];
                        float nx_ = -c.Tz, nz_ = c.Tx;
                        var row = new int[cols + 1 + 2 + 6];
                        float ry = e.Ramp ? RampY(e, c) : 0;
                        for (int j = 0; j <= cols; j++)
                        {
                            float o = -e.Hw + 2 * e.Hw * j / cols;
                            float x = c.X + nx_ * o, z = c.Z + nz_ * o;
                            row[j] = pc.Add(x, e.Ramp ? ry : SurfaceY(x, z), z);
                        }
                        var v0 = row[0]; var vN = row[cols];
                        // 側邊底：一般的路往下 1.2 m；坡道離地 < WALL_H 是擋土牆，一路到地面底下（積木的灰色牆面），再高就是高架橋的橋面（厚 1.2 m，底下是鋼構）
                        float yb0 = e.Ramp ? RampSide(ry, Ground(pc.V[3 * v0], pc.V[3 * v0 + 2])) : pc.V[3 * v0 + 1] - depth;
                        float ybN = e.Ramp ? RampSide(ry, Ground(pc.V[3 * vN], pc.V[3 * vN + 2])) : pc.V[3 * vN + 1] - depth;
                        row[cols + 1] = pc.Add(pc.V[3 * v0], yb0, pc.V[3 * v0 + 2]);            // 右邊（-n）的側邊底
                        row[cols + 2] = pc.Add(pc.V[3 * vN], ybN, pc.V[3 * vN + 2]);            // 左邊（+n）的側邊底
                        if (e.Ramp)
                        {
                            // 欄杆：外緣頂、內緣頂、內緣底（右、左）
                            float oi = e.Hw - BAR_T;
                            row[cols + 3] = pc.Add(c.X - nx_ * e.Hw, ry + BAR_H, c.Z - nz_ * e.Hw);
                            row[cols + 4] = pc.Add(c.X - nx_ * oi, ry + BAR_H, c.Z - nz_ * oi);
                            row[cols + 5] = pc.Add(c.X - nx_ * oi, ry, c.Z - nz_ * oi);
                            row[cols + 6] = pc.Add(c.X + nx_ * e.Hw, ry + BAR_H, c.Z + nz_ * e.Hw);
                            row[cols + 7] = pc.Add(c.X + nx_ * oi, ry + BAR_H, c.Z + nz_ * oi);
                            row[cols + 8] = pc.Add(c.X + nx_ * oi, ry, c.Z + nz_ * oi);
                        }
                        rows.Add(row);
                    }
                    for (int k = 0; k + 1 < rows.Count; k++)
                    {
                        var r0 = rows[k]; var r1 = rows[k + 1];
                        for (int j = 0; j < cols; j++)
                        {
                            // (k, j) → (k + 1, j) 沿 t，(k, j + 1) 沿 +n：上方看是逆時針，所以反過來接
                            pc.Tri(0, r0[j], r1[j + 1], r1[j]);
                            pc.Tri(0, r0[j], r0[j + 1], r1[j + 1]);
                        }
                        if (!e.Ramp)
                        {
                            Skirt(pc, r0[0], r1[0], r0[cols + 1], r1[cols + 1]);              // 右邊（-n）
                            Skirt(pc, r1[cols], r0[cols], r1[cols + 2], r0[cols + 2]);        // 左邊（+n）
                            continue;
                        }
                        // 坡道：外側（欄杆頂一路到地面的擋土牆）、欄杆內側、欄杆頂
                        Skirt(pc, r0[cols + 3], r1[cols + 3], r0[cols + 1], r1[cols + 1]);
                        Skirt(pc, r1[cols + 4], r0[cols + 4], r1[cols + 5], r0[cols + 5]);
                        Tri4Up(pc, r0[cols + 3], r1[cols + 3], r1[cols + 4], r0[cols + 4]);
                        Skirt(pc, r1[cols + 6], r0[cols + 6], r1[cols + 2], r0[cols + 2]);
                        Skirt(pc, r0[cols + 7], r1[cols + 7], r0[cols + 8], r1[cols + 8]);
                        Tri4Up(pc, r0[cols + 7], r1[cols + 7], r1[cols + 6], r0[cols + 6]);
                    }
                    void Cap(int[] row, bool start)
                    {
                        var bot = new int[cols + 1];
                        for (int j = 0; j <= cols; j++) bot[j] = pc.Add(pc.V[3 * row[j]], pc.V[3 * row[j] + 1] - depth, pc.V[3 * row[j] + 2]);
                        for (int j = 0; j < cols; j++)
                            if (start) Skirt(pc, row[j + 1], row[j], bot[j + 1], bot[j]);                // 起點：從左往右走，路面在 +t（左手邊）
                            else Skirt(pc, row[j], row[j + 1], bot[j], bot[j + 1]);
                    }
                    if (a == 0 && cap0) Cap(rows[0], true);
                    if (b == sec.Count - 1 && cap1) Cap(rows[rows.Count - 1], false);
                    pieces.Add(pc);
                }
                // 標線
                bool j0 = nodes[e.A].Junction, j1 = nodes[e.B].Junction;
                float m0 = s0 + (j0 ? CW_LEN + 1.5f + STOP_W + 2f : nodes[e.A].Bulb > 0 ? nodes[e.A].Bulb - e.Cut0 + 2 : 0);
                float m1 = s1 - (j1 ? CW_LEN + 1.5f + STOP_W + 2f : nodes[e.B].Bulb > 0 ? nodes[e.B].Bulb - e.Cut1 + 2 : 0);
                var lp = new Piece();
                float eo = e.Ramp ? e.Hw - BAR_T - 0.55f : e.Hw - 0.55f;
                Strip(lp, e, s0, s1, eo, 0.3f, 2, null);                                         // 路邊白實線
                Strip(lp, e, s0, s1, -eo, 0.3f, 2, null);
                if (e.Hw >= 5 && m1 - m0 > 2)
                {
                    Strip(lp, e, m0, m1, 0.2f, 0.15f, 3, null);                                  // 雙黃線
                    Strip(lp, e, m0, m1, -0.2f, 0.15f, 3, null);
                }
                if (e.Hw >= 10 && m1 - m0 > 5)
                {
                    Func<float, bool> dash = s => { float q = (s - m0) % 5f; return q >= 1f && q < 4f; };
                    Strip(lp, e, m0, m1, e.Hw / 2, 0.2f, 2, dash);                               // 車道白虛線
                    Strip(lp, e, m0, m1, -e.Hw / 2, 0.2f, 2, dash);
                }
                if (j0) Crossing(lp, e, s0, true);
                if (j1) Crossing(lp, e, s1, false);
                if (lp.V.Count > 0) pieces.Add(lp);
            }

            // 斑馬線、停止線。fromStart = 路口在這條路的起點那頭
            void Crossing(Piece lp, Edge e, float sCut, bool fromStart)
            {
                float dir = fromStart ? 1 : -1;                                                  // 沿 s 往路口外面的方向
                var c = At(e.C, sCut);
                if (NoMarkAt(c.X, c.Z, 12)) return;
                float ux = c.Tx * dir, uz = c.Tz * dir, nx_ = -uz, nz_ = ux;                     // u = 從路口往外；n = u 的左手邊 = 往路口開的車道
                void Rect(float a0, float a1, float c0, float c1)
                {
                    (float, float, float) P(float al, float ac) { float x = c.X + ux * al + nx_ * ac, z = c.Z + uz * al + nz_ * ac; return (x, SurfaceY(x, z) + LINE_LIFT, z); }
                    QuadP(lp, 2, P(a0, c0), P(a1, c0), P(a1, c1), P(a0, c1));
                }
                float hw = e.Hw;
                for (float o = -hw + 1.25f; o + 0.5f <= hw - 1f; o += 1f) Rect(0.5f, 0.5f + CW_LEN, o, o + 0.5f);
                Rect(CW_LEN + 2f, CW_LEN + 2f + STOP_W, 0.3f, hw - 0.7f);
                crossings++;
            }

            void Strip(Piece lp, Edge e, float sa, float sb, float off, float w, int sub, Func<float, bool> dash)
            {
                var C = e.C;
                if (sb - sa < 0.2f) return;
                var sec = Section(C, sa, sb, 2f);
                for (int k = 0; k + 1 < sec.Count; k++)
                {
                    var a = sec[k]; var b = sec[k + 1];
                    if (dash != null && (!dash(a.S) || !dash(b.S))) continue;
                    if (NoMarkAt((a.X + b.X) / 2, (a.Z + b.Z) / 2, 12)) continue;
                    (float, float, float) P(Smp q, float o) { float x = q.X - q.Tz * o, z = q.Z + q.Tx * o; return (x, (e.Ramp ? RampY(e, q) : SurfaceY(x, z)) + LINE_LIFT, z); }
                    QuadP(lp, sub, P(a, off - w / 2), P(b, off - w / 2), P(b, off + w / 2), P(a, off + w / 2));
                }
            }

            // ---- 路口面：各條路的端口，相鄰兩條之間用圓角接起來；再加圓角上的路邊白線
            foreach (var nd in nodes.Values)
            {
                if (!nd.Junction) continue;
                int m = nd.Arms.Count;
                var ends = new List<(float x, float z, float ux, float uz, float hw)>();         // 端口中心、往外的方向、半路寬
                foreach (var (e, atStart) in nd.Arms)
                {
                    var c = At(e.C, atStart ? e.Cut0 : e.Len - e.Cut1);
                    float d = atStart ? 1 : -1;
                    ends.Add((c.X, c.Z, c.Tx * d, c.Tz * d, e.Hw));
                }
                var bnd = new List<(float x, float z)>();
                var curb = new List<bool>();                                                     // 這一點到下一點是路緣（不是接路的端口）
                var lp = new Piece();
                for (int k = 0; k < m; k++)
                {
                    var a = ends[k]; var b = ends[(k + 1) % m];
                    // 逆時針：這條路的右角（-n）、左角（+n），然後圓角接到下一條路的右角
                    bnd.Add((a.x + a.uz * a.hw, a.z - a.ux * a.hw)); curb.Add(false);
                    bnd.Add((a.x - a.uz * a.hw, a.z + a.ux * a.hw)); curb.Add(true);
                    var curve = Corner(a, b, 0, 0);
                    for (int q = 1; q + 1 < curve.Count; q++) { bnd.Add(curve[q]); curb.Add(true); }
                    var c1 = Corner(a, b, 0.4f, curve.Count - 1); var c2 = Corner(a, b, 0.7f, curve.Count - 1);
                    if (c1.Count == c2.Count)
                        for (int q = 0; q + 1 < c1.Count; q++)
                        {
                            (float, float, float) P((float x, float z) v) => (v.x, SurfaceY(v.x, v.z) + LINE_LIFT, v.z);
                            // c1 在外（離路緣 0.4）、c2 在裡：沿曲線前進方向，裡面在左邊
                            QuadP(lp, 2, P(c1[q]), P(c1[q + 1]), P(c2[q + 1]), P(c2[q]));
                        }
                }
                var pc = new Piece();
                float rmax = 0;
                foreach (var v in bnd) rmax = Math.Max(rmax, (float)Math.Sqrt(Sq(v.x - nd.X) + Sq(v.z - nd.Z)));
                int rings = Math.Max(1, (int)Math.Ceiling(rmax / ROW));
                int ci = pc.Add(nd.X, SurfaceY(nd.X, nd.Z), nd.Z);
                var prev = new int[bnd.Count];
                for (int r = 1; r <= rings; r++)
                {
                    var cur = new int[bnd.Count];
                    for (int k = 0; k < bnd.Count; k++)
                    {
                        float x = nd.X + (bnd[k].x - nd.X) * r / rings, z = nd.Z + (bnd[k].z - nd.Z) * r / rings;
                        cur[k] = pc.Add(x, SurfaceY(x, z), z);
                    }
                    for (int k = 0; k < bnd.Count; k++)
                    {
                        int k1 = (k + 1) % bnd.Count;
                        if (r == 1) pc.Tri(0, ci, cur[k1], cur[k]);
                        else { pc.Tri(0, prev[k], cur[k1], cur[k]); pc.Tri(0, prev[k], prev[k1], cur[k1]); }
                    }
                    prev = cur;
                }
                for (int k = 0; k < bnd.Count; k++)                                              // 圓角的側邊（端口那幾條邊接著路面，不用）
                {
                    if (!curb[k]) continue;
                    int t0 = prev[k], t1 = prev[(k + 1) % bnd.Count];
                    int b0 = pc.Add(pc.V[3 * t0], pc.V[3 * t0 + 1] - SKIRT, pc.V[3 * t0 + 2]);
                    int b1 = pc.Add(pc.V[3 * t1], pc.V[3 * t1 + 1] - SKIRT, pc.V[3 * t1 + 2]);
                    Skirt(pc, t0, t1, b0, b1);
                }
                pieces.Add(pc);
                if (!NoMarkAt(nd.X, nd.Z, 12) && lp.V.Count > 0) pieces.Add(lp);
            }

            // ---- 迴車圈
            foreach (var nd in nodes.Values)
            {
                if (nd.Bulb <= 0) continue;
                stats.Bulbs++;
                var pc = new Piece();
                int seg = 36, rings = Math.Max(1, (int)Math.Ceiling(nd.Bulb / ROW));
                int ci = pc.Add(nd.X, SurfaceY(nd.X, nd.Z) - 0.02f, nd.Z);
                var prev = new int[seg];
                for (int r = 1; r <= rings; r++)
                {
                    var cur = new int[seg];
                    for (int k = 0; k < seg; k++)
                    {
                        double a = 2 * Math.PI * k / seg;
                        float x = nd.X + (float)Math.Cos(a) * nd.Bulb * r / rings, z = nd.Z + (float)Math.Sin(a) * nd.Bulb * r / rings;
                        cur[k] = pc.Add(x, SurfaceY(x, z) - 0.02f, z);
                    }
                    for (int k = 0; k < seg; k++)
                    {
                        int k1 = (k + 1) % seg;
                        if (r == 1) pc.Tri(0, ci, cur[k1], cur[k]);
                        else { pc.Tri(0, prev[k], cur[k1], cur[k]); pc.Tri(0, prev[k], prev[k1], cur[k1]); }
                    }
                    prev = cur;
                }
                for (int k = 0; k < seg; k++)
                {
                    int k1 = (k + 1) % seg, t0 = prev[k], t1 = prev[k1];
                    int b0 = pc.Add(pc.V[3 * t0], pc.V[3 * t0 + 1] - SKIRT, pc.V[3 * t0 + 2]);
                    int b1 = pc.Add(pc.V[3 * t1], pc.V[3 * t1 + 1] - SKIRT, pc.V[3 * t1 + 2]);
                    Skirt(pc, t0, t1, b0, b1);
                }
                pieces.Add(pc);
            }

            // ---- 斷崖坡道的鋼構
            foreach (var e in edges) if (e.Ramp) pieces.Add(Bridge(e, edges, c => RampY(e, c), Ground, stats));

            // ---- 分塊
            var chunks = new Dictionary<long, RoadChunk>();
            foreach (var pc in pieces)
            {
                int nv = pc.V.Count / 3;
                if (nv == 0) continue;
                double sx = 0, sz = 0;
                for (int i = 0; i < nv; i++) { sx += pc.V[3 * i]; sz += pc.V[3 * i + 2]; }
                int cx = (int)Math.Floor(sx / nv / CHUNK), cz = (int)Math.Floor(sz / nv / CHUNK);
                long key = ((long)cx << 32) ^ (uint)cz;
                if (!chunks.TryGetValue(key, out var ch)) chunks[key] = ch = new RoadChunk { Cx = cx, Cz = cz };
                int off = ch.VertexCount;
                for (int i = 0; i < nv; i++) { ch.V.Add(pc.V[3 * i] - cx * CHUNK); ch.V.Add(pc.V[3 * i + 1]); ch.V.Add(pc.V[3 * i + 2] - cz * CHUNK); }
                for (int s = 0; s < pc.Sub.Length; s++) foreach (int t in pc.Sub[s]) ch.Sub[s].Add(t + off);
            }
            var list = new List<RoadChunk>(chunks.Values);
            list.Sort((a, b) => a.Cz != b.Cz ? a.Cz.CompareTo(b.Cz) : a.Cx.CompareTo(b.Cx));
            foreach (var c in list)
            {
                st.Vertices += c.VertexCount;
                foreach (var s in c.Sub) st.Triangles += s.Count / 3;
            }
            st.Chunks = list.Count;
            st.Crossings = crossings;
            return list;
        }

        static float RampSide(float y, float g) => y - g >= WALL_H ? y - SKIRT : Math.Min(y - SKIRT, g - 1);

        /// <summary>四個已經有的頂點 a → b → bb → ab（上方看逆時針）接成朝上的面。</summary>
        static void Tri4Up(Piece p, int a, int b, int bb, int ab) { p.Tri(1, a, bb, b); p.Tri(1, a, ab, bb); }

        /// <summary>折線 → 中線取樣（每點的切線用前後點的差）。坡道用：迴圈的幾何不能再簡化、加圓弧。</summary>
        static List<Smp> FromPolyline(List<(float x, float z)> P)
        {
            var o = new List<Smp>();
            float s = 0;
            for (int k = 0; k < P.Count; k++)
            {
                if (k > 0) s += (float)Math.Sqrt(Sq(P[k].x - P[k - 1].x) + Sq(P[k].z - P[k - 1].z));
                var a = P[Math.Max(0, k - 1)]; var b = P[Math.Min(P.Count - 1, k + 1)];
                float tx = b.x - a.x, tz = b.z - a.z, L = (float)Math.Sqrt(tx * tx + tz * tz);
                if (L < 1e-6f) { tx = 1; tz = 0; L = 1; }
                o.Add(new Smp { X = P[k].x, Z = P[k].z, Tx = tx / L, Tz = tz / L, S = s });
            }
            return o;
        }

        // 側邊：上緣 t0 → t1（路面在左邊），下緣 b0、b1；面朝外（右邊）
        static void Skirt(Piece p, int t0, int t1, int b0, int b1) { p.Tri(1, t1, b0, t0); p.Tri(1, t1, b1, b0); }

        // 四邊形 a → b → bb → ab（上方看逆時針）；Unity 正面要順時針，所以反過來接
        static void QuadP(Piece p, int sub, (float x, float y, float z) a, (float x, float y, float z) b, (float x, float y, float z) bb, (float x, float y, float z) ab)
        {
            int i0 = p.Add(a.x, a.y, a.z), i1 = p.Add(b.x, b.y, b.z), i2 = p.Add(bb.x, bb.y, bb.z), i3 = p.Add(ab.x, ab.y, ab.z);
            p.Tri(sub, i0, i2, i1);
            p.Tri(sub, i0, i3, i2);
        }

        /// <summary>兩條相鄰的路之間的圓角（a 的左角 → b 的右角），inset = 從路緣往內縮多少（路邊白線用）。
        /// 兩條路緣的延長線交在路口裡面就用二次貝茲曲線（控制點 = 交點），不然直接連直線。</summary>
        static List<(float x, float z)> Corner((float x, float z, float ux, float uz, float hw) a, (float x, float z, float ux, float uz, float hw) b, float inset, int nForce)
        {
            float wa = a.hw - inset, wb = b.hw - inset;
            float lx = a.x - a.uz * wa, lz = a.z + a.ux * wa;                                  // a 的左角（+n = (-uz, ux)）
            float rx = b.x + b.uz * wb, rz = b.z - b.ux * wb;                                  // b 的右角
            // 往路口裡面延長：L - ua·s、R - ub·t 的交點
            float dax = -a.ux, daz = -a.uz, dbx = -b.ux, dbz = -b.uz;
            float den = dax * dbz - daz * dbx;
            var o = new List<(float x, float z)>();
            if (Math.Abs(den) > 1e-3f)
            {
                float s = ((rx - lx) * dbz - (rz - lz) * dbx) / den;
                float t = ((rx - lx) * daz - (rz - lz) * dax) / den;
                if (s > 0 && t > 0)
                {
                    float cx = lx + dax * s, cz = lz + daz * s;
                    int nseg = nForce > 0 ? nForce : Math.Max(4, Math.Min(16, (int)((s + t) / 3)));
                    for (int k = 0; k <= nseg; k++)
                    {
                        float u = (float)k / nseg, v = 1 - u;
                        o.Add((v * v * lx + 2 * v * u * cx + u * u * rx, v * v * lz + 2 * v * u * cz + u * u * rz));
                    }
                    return o;
                }
            }
            int ns = nForce > 0 ? nForce : Math.Max(1, (int)(Math.Sqrt(Sq(rx - lx) + Sq(rz - lz)) / 5));
            for (int k = 0; k <= ns; k++) o.Add((lx + (rx - lx) * k / ns, lz + (rz - lz) * k / ns));
            return o;
        }

        /// <summary>Douglas–Peucker。</summary>
        static List<(float x, float z)> Simplify(List<(float x, float z)> p, float eps)
        {
            if (p.Count < 3) return p;
            var keep = new bool[p.Count];
            keep[0] = keep[p.Count - 1] = true;
            var stack = new Stack<(int, int)>();
            stack.Push((0, p.Count - 1));
            while (stack.Count > 0)
            {
                var (a, b) = stack.Pop();
                float dx = p[b].x - p[a].x, dz = p[b].z - p[a].z, L = (float)Math.Sqrt(dx * dx + dz * dz);
                int best = -1; float bd = eps;
                for (int k = a + 1; k < b; k++)
                {
                    float d = L < 1e-4f ? (float)Math.Sqrt(Sq(p[k].x - p[a].x) + Sq(p[k].z - p[a].z))
                                        : Math.Abs((p[k].x - p[a].x) * dz - (p[k].z - p[a].z) * dx) / L;
                    if (d > bd) { bd = d; best = k; }
                }
                if (best < 0) continue;
                keep[best] = true;
                stack.Push((a, best)); stack.Push((best, b));
            }
            var o = new List<(float x, float z)>();
            for (int k = 0; k < p.Count; k++) if (keep[k]) o.Add(p[k]);
            return o;
        }

        /// <summary>折線 → 直線段 + 圓弧轉角（每個轉折點一段圓弧，半徑盡量大，切點不超過兩邊線段的一半）。回傳每 ≤ 5 m 一點的取樣。</summary>
        static List<Smp> Fillet(List<(float x, float z)> p, float hw, Stats st)
        {
            var o = new List<Smp>();
            float s = 0;
            float lx = p[0].x, lz = p[0].z;
            void Line(float x, float z)
            {
                float dx = x - lx, dz = z - lz, L = (float)Math.Sqrt(dx * dx + dz * dz);
                if (L < 1e-3f) return;
                float tx = dx / L, tz = dz / L;
                if (o.Count == 0) o.Add(new Smp { X = lx, Z = lz, Tx = tx, Tz = tz, S = 0 });
                int nseg = Math.Max(1, (int)Math.Ceiling(L / 5));
                for (int k = 1; k <= nseg; k++) o.Add(new Smp { X = lx + dx * k / nseg, Z = lz + dz * k / nseg, Tx = tx, Tz = tz, S = s + L * k / nseg });
                s += L; lx = x; lz = z;
            }
            for (int k = 1; k + 1 < p.Count; k++)
            {
                float ax = p[k].x - p[k - 1].x, az = p[k].z - p[k - 1].z, bx = p[k + 1].x - p[k].x, bz = p[k + 1].z - p[k].z;
                float la = (float)Math.Sqrt(ax * ax + az * az), lb = (float)Math.Sqrt(bx * bx + bz * bz);
                if (la < 1e-3f || lb < 1e-3f) continue;
                ax /= la; az /= la; bx /= lb; bz /= lb;
                float cross = ax * bz - az * bx, dot = ax * bx + az * bz;
                float th = (float)Math.Atan2(cross, dot);                                         // 轉角（左轉為正）
                if (Math.Abs(th) < 0.02f) continue;
                float tanH = (float)Math.Tan(Math.Abs(th) / 2);
                float tmax = 0.5f * Math.Min(k == 1 ? la * 2 : la, k + 2 == p.Count ? lb * 2 : lb) * 0.98f;
                float cosH = (float)Math.Cos(Math.Abs(th) / 2);
                float R = Math.Min(Math.Min(R_MAX, tmax / tanH), DEV_MAX / Math.Max(1e-4f, 1 / cosH - 1));
                float T = R * tanH;
                float sx = p[k].x - ax * T, sz = p[k].z - az * T;                                 // 圓弧起點
                Line(sx, sz);
                if (o.Count == 0) o.Add(new Smp { X = sx, Z = sz, Tx = ax, Tz = az, S = 0 });
                float sg = Math.Sign(th);
                float cx = sx - az * R * sg, cz = sz + ax * R * sg;                               // 圓心在轉彎那一側
                float a0 = (float)Math.Atan2(sz - cz, sx - cx);
                float arcL = R * Math.Abs(th);
                int nseg = Math.Max(2, (int)Math.Ceiling(arcL / 3));
                for (int q = 1; q <= nseg; q++)
                {
                    float a = a0 + th * q / nseg;
                    float x = cx + R * (float)Math.Cos(a), z = cz + R * (float)Math.Sin(a);
                    float tx = -(float)Math.Sin(a) * sg, tz = (float)Math.Cos(a) * sg;
                    o.Add(new Smp { X = x, Z = z, Tx = tx, Tz = tz, S = s + arcL * q / nseg });
                }
                s += arcL;
                lx = o[o.Count - 1].X; lz = o[o.Count - 1].Z;
                st.Arcs++;
            }
            Line(p[p.Count - 1].x, p[p.Count - 1].z);
            if (o.Count == 1) o.Clear();
            return o;
        }

        /// <summary>中線上弧長 s 的位置和切線（線性內插）。</summary>
        static Smp At(List<Smp> C, float s)
        {
            if (s <= 0) return C[0];
            if (s >= C[C.Count - 1].S) return C[C.Count - 1];
            int lo = 0, hi = C.Count - 1;
            while (hi - lo > 1) { int mid = (lo + hi) / 2; if (C[mid].S <= s) lo = mid; else hi = mid; }
            var a = C[lo]; var b = C[hi];
            float f = (s - a.S) / Math.Max(1e-6f, b.S - a.S);
            float tx = a.Tx + (b.Tx - a.Tx) * f, tz = a.Tz + (b.Tz - a.Tz) * f, L = (float)Math.Sqrt(tx * tx + tz * tz);
            return new Smp { X = a.X + (b.X - a.X) * f, Z = a.Z + (b.Z - a.Z) * f, Tx = tx / L, Tz = tz / L, S = s };
        }

        /// <summary>弧長 [sa, sb] 之間的取樣：原本的取樣點加上兩端，每段不超過 step。</summary>
        static List<Smp> Section(List<Smp> C, float sa, float sb, float step)
        {
            var o = new List<Smp> { At(C, sa) };
            foreach (var c in C)
            {
                if (c.S <= sa + 1e-3f || c.S >= sb - 1e-3f) continue;
                float last = o[o.Count - 1].S;
                int n = (int)Math.Ceiling((c.S - last) / step);
                for (int k = 1; k < n; k++) o.Add(At(C, last + (c.S - last) * k / n));
                o.Add(c);
            }
            float l2 = o[o.Count - 1].S;
            int m = Math.Max(1, (int)Math.Ceiling((sb - l2) / step));
            for (int k = 1; k <= m; k++) o.Add(At(C, l2 + (sb - l2) * k / m));
            return o;
        }

        static float Sq(float v) => v * v;

        // ---------------------------------------------------------------- 斷崖坡道的鋼構（Jin 2026-11-22，先在 Blender 模擬過）
        // 路面離地 ≥ WALL_H 的地方是高架橋：每 30 m 一座鋼構橋墩（兩根鋼柱、X 形斜撐、帽梁），橋墩不能踩在別的路上（路寬 + 5 m 內不放），
        // 遇到底下有路就在路的前後各放一座，那一跨直接跨過去。每一跨的結構（混用，Jin）：
        //   跨過路（或比 34 m 長）→ 下承式桁架：桁架立在路面兩側，路面底下只有 1.4 m 深的橫梁，底下的路淨空比較大。
        //   平均離地 > 25 m → 上承式桁架（6 m 深，在路面底下）。其他 → 兩條鋼箱梁。
        // 離地 < WALL_H 的地方照舊是擋土牆。材質：鋼構 Steel，主梁、帽梁、弦桿 Rail（Deusmech 的識別色），基礎 Floor。
        public const float WALL_H = 4f;        // 離地這麼高以上才是高架（以下是擋土牆）
        public const float SPAN = 30f;         // 橋墩間距
        public const float PIER_MARGIN = 5f;   // 橋墩離別的路的路緣至少這麼遠
        public const float THROUGH_H = 7f;     // 下承式桁架高
        public const float DECK_TRUSS = 6f;    // 上承式桁架深
        const int S_FLOOR = 1, S_STEEL = 4, S_RAIL = 5;
        enum SpanKind { Girder, Deck, Through }

        static void Box(Piece p, int sub, NV c, NV ax, NV ay, NV az)
        {
            var A = new[] { ax, ay, az };
            for (int f = 0; f < 3; f++)
                for (int sg = -1; sg <= 1; sg += 2)
                {
                    var n = A[f] * sg; var U = A[(f + 1) % 3]; var W = A[(f + 2) % 3];
                    var fc = c + n;
                    NV q0 = fc - U - W, q1 = fc + U - W, q2 = fc + U + W, q3 = fc - U + W;
                    if (NV.Dot(NV.Cross(U, W), n) < 0) { var t = q1; q1 = q3; q3 = t; }
                    int i0 = p.Add(q0.X, q0.Y, q0.Z), i1 = p.Add(q1.X, q1.Y, q1.Z), i2 = p.Add(q2.X, q2.Y, q2.Z), i3 = p.Add(q3.X, q3.Y, q3.Z);
                    p.Tri(sub, i0, i1, i2); p.Tri(sub, i0, i2, i3);
                }
        }

        /// <summary>從 a 到 b 的方形桿件（寬 w、高 h；高的方向盡量朝上）。</summary>
        static void Beam(Piece p, int sub, NV a, NV b, float w, float h)
        {
            var d = b - a; float L = d.Length();
            if (L < 1e-4f) return;
            var f = d / L; var up = NV.UnitY;
            if (Math.Abs(NV.Dot(f, up)) > 0.95f) up = NV.UnitX;
            var r = NV.Normalize(NV.Cross(f, up)); var u = NV.Cross(r, f);
            Box(p, sub, (a + b) * 0.5f, f * (L / 2), r * (w / 2), u * (h / 2));
        }

        static Piece Bridge(Edge e, List<Edge> all, Func<Smp, float> deckY, Func<float, float, float> ground, Stats st)
        {
            var pc = new Piece();
            float len = e.Len, ds = 0.5f;
            int n = (int)(len / ds) + 1;
            var S = new float[n]; var H = new float[n]; var Blk = new bool[n];
            // 附近的路（橋墩不能踩在上面）
            float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
            foreach (var c in e.C) { minX = Math.Min(minX, c.X); maxX = Math.Max(maxX, c.X); minZ = Math.Min(minZ, c.Z); maxZ = Math.Max(maxZ, c.Z); }
            var near = new List<Edge>();
            foreach (var o in all)
            {
                if (o == e) continue;
                bool hit = false;
                foreach (var c in o.C) if (c.X > minX - 80 && c.X < maxX + 80 && c.Z > minZ - 80 && c.Z < maxZ + 80) { hit = true; break; }
                if (hit) near.Add(o);
            }
            float reach = e.Hw + 2f;                                                             // 最外側的橋墩柱（下承式桁架）
            for (int i = 0; i < n; i++)
            {
                float s = Math.Min(len, i * ds);
                var c = At(e.C, s);
                float nx_ = -c.Tz, nz_ = c.Tx;
                float y = deckY(c);
                float g = Math.Max(ground(c.X, c.Z), Math.Max(ground(c.X + nx_ * e.Hw, c.Z + nz_ * e.Hw), ground(c.X - nx_ * e.Hw, c.Z - nz_ * e.Hw)));
                S[i] = s; H[i] = y - g;
                foreach (float off in new[] { -reach, 0f, reach })
                {
                    float px = c.X + nx_ * off, pz = c.Z + nz_ * off;
                    foreach (var o in near)
                    {
                        float lim = o.Hw + PIER_MARGIN;
                        for (int k = 0; k + 1 < o.C.Count && !Blk[i]; k++)
                            if (SegDist2(px, pz, o.C[k], o.C[k + 1]) < lim * lim) Blk[i] = true;
                        if (Blk[i]) break;
                    }
                    if (Blk[i]) break;
                }
            }
            // 底下有路的區段
            var zones = new List<(float a, float b)>();
            for (int i = 0; i < n; i++)
            {
                if (!Blk[i]) continue;
                int j = i;
                while (j + 1 < n && Blk[j + 1]) j++;
                zones.Add((S[i] - ds, S[j] + ds));
                i = j;
            }
            (float a, float b)? ZoneAt(float s) { foreach (var z in zones) if (s >= z.a && s <= z.b) return z; return null; }
            NV At3(float s, float off, float dy)
            {
                var c = At(e.C, s);
                return new NV(c.X - c.Tz * off, deckY(c) + dy, c.Z + c.Tx * off);
            }
            float Gr(float s, float off) { var c = At(e.C, s); return ground(c.X - c.Tz * off, c.Z + c.Tx * off); }
            float Hs(float s) { int i = Math.Max(0, Math.Min(n - 1, (int)Math.Round(s / ds))); return H[i]; }

            // 每一段離地 ≥ WALL_H 的高架：兩頭是擋土牆，中間放橋墩（從高的那頭往回放）
            for (int i = 0; i < n; i++)
            {
                if (H[i] < WALL_H) continue;
                int j = i;
                while (j + 1 < n && H[j + 1] >= WALL_H) j++;
                float A = S[i], B = S[j];
                i = j;
                if (B - A < 1) continue;
                var piers = new List<float>();
                float z0 = B;
                var zb = ZoneAt(z0);
                if (zb.HasValue) z0 = zb.Value.a;
                if (z0 - A > 5) piers.Add(z0);
                while (piers.Count > 0)
                {
                    float last = piers[piers.Count - 1], c = last - SPAN;
                    if (c <= A + 5) break;
                    (float a, float b)? hit = null;
                    foreach (var z in zones) if (z.b < last && z.b >= c - 0.01f || z.a <= c && c <= z.b) { hit = z; break; }
                    if (hit.HasValue)
                    {
                        var z = hit.Value;
                        if (last - z.b > 8) piers.Add(z.b);
                        if (z.a <= A + 5) break;
                        piers.Add(z.a);
                        continue;
                    }
                    piers.Add(c);
                }
                piers.Sort();
                var sup = new List<float> { A };
                foreach (float p in piers) if (p > A + 1 && p < B - 1) sup.Add(p);
                sup.Add(B);
                var kinds = new List<SpanKind>();
                for (int k = 0; k + 1 < sup.Count; k++)
                {
                    float p = sup[k], q = sup[k + 1];
                    bool over = false;
                    foreach (var z in zones) if (z.a < q && z.b > p) over = true;
                    float hm = 0; int cnt = 0;
                    for (float s = p; s <= q; s += 2) { hm += Hs(s); cnt++; }
                    hm /= Math.Max(1, cnt);
                    var kd = over || q - p > 34 ? SpanKind.Through : hm > 25 ? SpanKind.Deck : SpanKind.Girder;
                    kinds.Add(kd);
                    Span(pc, e, p, q, kd, At3);
                    if (kd == SpanKind.Through) st.Through++; else if (kd == SpanKind.Deck) st.DeckTruss++; else st.Girders++;
                }
                // 橋墩（兩頭的擋土牆不用）
                for (int k = 1; k + 1 < sup.Count; k++)
                {
                    float s = sup[k];
                    var adj = new[] { kinds[k - 1], kinds[k] };
                    float w = 0, depth = 0;
                    foreach (var kd in adj) { w = Math.Max(w, Offset(e, kd)); depth = Math.Max(depth, Depth(kd)); }
                    float top = At3(s, 0, 0).Y - depth;                                          // 帽梁頂
                    float gmin = Math.Min(Gr(s, -w), Gr(s, w));
                    if (top - gmin < 2.5f) continue;
                    st.Piers++;
                    foreach (int sg in new[] { -1, 1 })
                    {
                        float g = Gr(s, sg * w);
                        var bot = At3(s, sg * w, 0); bot.Y = g - 1;
                        var cap = bot; cap.Y = top - 1.4f;
                        Beam(pc, S_STEEL, bot, cap, 1.4f, 1.4f);
                        var f0 = bot; f0.Y = g - 0.5f; var f1 = f0; f1.Y = g + 0.8f;
                        Beam(pc, S_FLOOR, f0, f1, 3f, 3f);                                         // 基礎
                        foreach (var kd in adj)                                                   // 支座：帽梁到這一跨的底
                        {
                            float o = Offset(e, kd), d = Depth(kd);
                            if (d >= depth - 0.05f) continue;
                            var b0 = At3(s, sg * o, -depth); var b1 = At3(s, sg * o, -d);
                            Beam(pc, S_RAIL, b0, b1, 1.0f, 1.0f);
                        }
                    }
                    Beam(pc, S_RAIL, At3(s, -w - 1.5f, -depth - 0.7f), At3(s, w + 1.5f, -depth - 0.7f), 1.8f, 1.4f);   // 帽梁
                    // X 形斜撐，每 10 m 一格
                    float gl = Math.Max(Gr(s, -w), Gr(s, w)) + 1.5f, capB = top - 1.4f - 1.5f;
                    float h0 = gl;
                    while (capB - h0 > 4)
                    {
                        float h1 = Math.Min(h0 + 10, capB);
                        NV L0 = At3(s, -w, 0), R0 = At3(s, w, 0);
                        NV l0 = new NV(L0.X, h0, L0.Z), l1 = new NV(L0.X, h1, L0.Z), r0 = new NV(R0.X, h0, R0.Z), r1 = new NV(R0.X, h1, R0.Z);
                        Beam(pc, S_STEEL, l0, r1, 0.4f, 0.4f);
                        Beam(pc, S_STEEL, l1, r0, 0.4f, 0.4f);
                        Beam(pc, S_STEEL, l1, r1, 0.45f, 0.45f);
                        h0 = h1;
                    }
                }
            }
            return pc;
        }

        static float Offset(Edge e, SpanKind k) => k == SpanKind.Girder ? 6f : k == SpanKind.Deck ? e.Hw - 0.5f : e.Hw + 1.2f;
        static float Depth(SpanKind k) => k == SpanKind.Girder ? 3f : k == SpanKind.Deck ? DECK_TRUSS : 1.4f;

        static void Span(Piece pc, Edge e, float p, float q, SpanKind kd, Func<float, float, float, NV> at)
        {
            float L = q - p;
            if (kd == SpanKind.Girder)
            {
                int m = Math.Max(1, (int)Math.Ceiling(L / 6));
                for (int k = 0; k < m; k++)
                {
                    float a = p + L * k / m, b = p + L * (k + 1) / m;
                    foreach (int sg in new[] { -1, 1 }) Beam(pc, S_RAIL, at(a, sg * 6f, -2.1f), at(b, sg * 6f, -2.1f), 1.4f, 1.8f);   // 鋼箱梁
                    Beam(pc, S_STEEL, at(a, -6f, -1.4f), at(a, 6f, -2.8f), 0.25f, 0.25f);                                     // 橫向的 X 形連接
                    Beam(pc, S_STEEL, at(a, -6f, -2.8f), at(a, 6f, -1.4f), 0.25f, 0.25f);
                }
                return;
            }
            if (kd == SpanKind.Deck)
            {
                float o = e.Hw - 0.5f, D = DECK_TRUSS;
                int m = Math.Max(1, (int)Math.Round(L / 12));
                for (int k = 0; k < m; k++)
                {
                    float a = p + L * k / m, b = p + L * (k + 1) / m, c = (a + b) / 2;
                    foreach (int sg in new[] { -1, 1 })
                    {
                        float x = sg * o;
                        Beam(pc, S_RAIL, at(a, x, -1.65f), at(b, x, -1.65f), 0.7f, 0.9f);                 // 上弦
                        Beam(pc, S_STEEL, at(a, x, -D + 0.45f), at(b, x, -D + 0.45f), 0.7f, 0.9f);        // 下弦
                        Beam(pc, S_STEEL, at(a, x, -D + 0.45f), at(c, x, -1.65f), 0.45f, 0.45f);          // 斜桿
                        Beam(pc, S_STEEL, at(c, x, -1.65f), at(b, x, -D + 0.45f), 0.45f, 0.45f);
                        Beam(pc, S_STEEL, at(a, x, -1.65f), at(a, x, -D + 0.45f), 0.35f, 0.35f);          // 豎桿
                    }
                    Beam(pc, S_STEEL, at(a, -o, -D + 0.45f), at(b, o, -D + 0.45f), 0.3f, 0.3f);           // 下弦的水平斜撐
                    Beam(pc, S_STEEL, at(a, o, -D + 0.45f), at(b, -o, -D + 0.45f), 0.3f, 0.3f);
                    Beam(pc, S_STEEL, at(a, -o, -D + 0.45f), at(a, o, -D + 0.45f), 0.3f, 0.3f);
                }
                return;
            }
            {
                float o = e.Hw + 1.2f, Ht = THROUGH_H;
                int m = Math.Max(2, (int)Math.Round(L / 8));
                float P_(int k) => p + L * k / m;
                foreach (int sg in new[] { -1, 1 })
                {
                    float x = sg * o;
                    for (int k = 0; k < m; k++)
                    {
                        float a = P_(k), b = P_(k + 1);
                        Beam(pc, S_RAIL, at(a, x, -0.9f), at(b, x, -0.9f), 0.8f, 1.0f);                   // 下弦
                        if (k == 0) Beam(pc, S_STEEL, at(a, x, -0.9f), at(b, x, Ht), 0.6f, 0.6f);          // 端斜桿
                        else if (k == m - 1) Beam(pc, S_STEEL, at(a, x, Ht), at(b, x, -0.9f), 0.6f, 0.6f);
                        else
                        {
                            Beam(pc, S_RAIL, at(a, x, Ht), at(b, x, Ht), 0.8f, 0.8f);                    // 上弦
                            Beam(pc, S_STEEL, at(a, x, -0.9f), at(a, x, Ht), 0.45f, 0.45f);               // 豎桿
                            Beam(pc, S_STEEL, at(a, x, k % 2 == 1 ? Ht : -0.9f), at(b, x, k % 2 == 1 ? -0.9f : Ht), 0.45f, 0.45f);   // 斜桿
                        }
                    }
                }
                for (int k = 1; k < m; k++)
                {
                    float a = P_(k);
                    Beam(pc, S_STEEL, at(a, -o, -0.9f), at(a, o, -0.9f), 0.5f, 0.8f);                     // 橫梁（路面底下）
                    if (k > 1 && k < m - 1) Beam(pc, S_STEEL, at(a, -o, Ht), at(a, o, Ht), 0.4f, 0.4f);    // 頂上的橫撐（上弦之間）
                }
            }
        }

        static float SegDist2(float px, float pz, Smp a, Smp b)
        {
            float dx = b.X - a.X, dz = b.Z - a.Z, l2 = dx * dx + dz * dz;
            float t = l2 < 1e-9f ? 0 : Math.Max(0, Math.Min(1, ((px - a.X) * dx + (pz - a.Z) * dz) / l2));
            float qx = a.X + dx * t - px, qz = a.Z + dz * t - pz;
            return qx * qx + qz * qz;
        }

    }
}
