// Diva Ex Machina - 10 m 積木城市：街道網（向量，2026-11-22）。
// Jin 2026-11-22（3D 道路第二版的實測）：地上有大量斷掉的路、建築直接穿過道路、路插進地面、路疊在別的路上。
// 原因是街道先畫在 10 m 的格子上，3D 道路再從格子「猜」回中線：格子上靠得很近的兩條街、差一格沒接上的 T 字路口、
// 被斷崖切斷的殘段，猜回來就變成斷掉、重疊、歪掉的路；建築又是照格子排的，貼著格子的路緣蓋。
// 所以改成先排「向量」的街道網，再把它畫進格子給建築用，3D 道路直接用同一份向量：
//   - 走廊邊的路、平行街、近區邊界：到航線距離的等高線（marching squares，本身就是平順的曲線）。
//   - 垂直街：從航線每 640 m 往兩側垂直拉的直線，碰到「航線別的地方比較近」就停（不會在彎道內側交叉）。
//   - 遠處的方格街道：每 600 m 一條直線，全地圖對齊。
//   - 可以鋪路的地方：可蓋範圍內、不陡（30 m 內高低差 ≤ ROAD_CLIFF）、不在地標保留地。被保留地切斷的路往地標中心直直接到環路。
//   - 所有的線互相求交點，交點就是路口（1 格內的點合併）；差 60 m 內沒接上的端點直接接到最近的路（T 字路口）；
//     跟別的路幾乎重疊的路段拿掉（照優先順序：走廊邊 > 環路接路 > 近區邊界 > 平行街 > 方格 > 垂直街）。
//   - 斷崖 ≤ 60 m：沿著崖下那條街直直爬上去的鋼構高架坡道（7b），中途的路口從上面跨過去。其他死路（被斷崖切斷）整段拿掉，拿到路口為止（不放迴車圈）。通到城市範圍外、地圖邊上、接地標環路的路保留。
// 座標：產生時用格子（每格 10 m，格子 x 的範圍是 [x, x+1)），存出去的 RoadNet 是公尺（City10Region 的本地座標，x 往東、z 往北）。
// 這一層不用 UnityEngine。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DivaExMachina.City10
{
    public sealed class RoadNet
    {
        public const byte END_NONE = 0, END_EXIT = 1, END_RING = 2, END_BULB = 3;
        public const byte K_EDGE = 0, K_SEAM = 1, K_PAR = 2, K_CROSS = 3, K_GRID = 4, K_RING = 5, K_RAMP = 6;
        public sealed class Node { public float X, Z; public byte End; }
        public sealed class Edge
        {
            public int A, B; public float Hw; public byte Kind; public List<(float x, float z)> P = new List<(float, float)>();
            public float R0 = 0, R1 = 1;    // 坡道：弧長比例 R0 之前貼地形，R0 → R1 等坡度上升，R1 之後平的（等於終點的路面）
        }
        public readonly List<Node> Nodes = new List<Node>();
        public readonly List<Edge> Edges = new List<Edge>();

        public string Save()
        {
            var ci = CultureInfo.InvariantCulture;
            var sb = new StringBuilder("#ROADNET 1\n");
            foreach (var n in Nodes) sb.Append("N ").Append(n.X.ToString("0.##", ci)).Append(' ').Append(n.Z.ToString("0.##", ci)).Append(' ').Append(n.End).Append('\n');
            foreach (var e in Edges)
            {
                sb.Append("E ").Append(e.A).Append(' ').Append(e.B).Append(' ').Append(e.Hw.ToString("0.##", ci)).Append(' ').Append(e.Kind);
                foreach (var p in e.P) sb.Append(' ').Append(p.x.ToString("0.##", ci)).Append(' ').Append(p.z.ToString("0.##", ci));
                sb.Append('\n');
                if (e.Kind == K_RAMP) sb.Append("H ").Append(e.R0.ToString("0.####", ci)).Append(' ').Append(e.R1.ToString("0.####", ci)).Append('\n');
            }
            return sb.ToString();
        }

        public static RoadNet Load(string text)
        {
            var ci = CultureInfo.InvariantCulture;
            var r = new RoadNet();
            foreach (var raw in text.Split('\n'))
            {
                var l = raw.TrimEnd('\r');
                if (l.Length < 2 || l[0] == '#') continue;
                var t = l.Split(' ');
                if (t[0] == "N") r.Nodes.Add(new Node { X = float.Parse(t[1], ci), Z = float.Parse(t[2], ci), End = byte.Parse(t[3], ci) });
                else if (t[0] == "E")
                {
                    var e = new Edge { A = int.Parse(t[1], ci), B = int.Parse(t[2], ci), Hw = float.Parse(t[3], ci), Kind = byte.Parse(t[4], ci) };
                    for (int k = 5; k + 1 < t.Length; k += 2) e.P.Add((float.Parse(t[k], ci), float.Parse(t[k + 1], ci)));
                    r.Edges.Add(e);
                }
                else if (t[0] == "H" && r.Edges.Count > 0) { r.Edges[r.Edges.Count - 1].R0 = float.Parse(t[1], ci); r.Edges[r.Edges.Count - 1].R1 = float.Parse(t[2], ci); }
            }
            return r;
        }
    }

    public static class StreetNet
    {
        const byte R_FREE = 0, R_DEAD = 1, R_EXIT = 2, R_RING = 3;                           // 線段端點為什麼停在這裡
        static readonly int[] PRIORITY = { 5, 3, 2, 0, 1, 4, 6 };                            // K_EDGE, K_SEAM, K_PAR, K_CROSS, K_GRID, K_RING, K_RAMP
        static readonly float[] HW = { 15, 10, 10, 10, 10, 10, 10 };                         // 半路寬（公尺）
        public const double RAMP_GRADE = 0.106;                                              // 坡道坡度（跟基底的螺旋坡道一樣）
        public const double SNAP_NEAR_OWN = 10;                                              // 第 6 步：接過去的點離自己的路口至少 10 格
        public const double RAMP_MAX_TURN = 25;                                              // 坡道穿過路口接下一段：轉彎最多 25°（直的坡道）
        public const double RAMP_MIN_CLEAR = 6;                                              // 跨過的路口：橋底到路面至少 6 m
        public const double RAMP_FLOOR = 1.4;                                                // 下承式桁架的橫梁深度（橋底 = 路面 − 1.4 m）
        public const double RAMP_MAX_RISE = 60;                                              // 斷崖超過 60 m 就不接（Jin 2026-11-22）
        public const double RAMP_MAX_GAP = 30;                                               // 斷崖兩邊的端點最多隔 300 m
        public const double EXIT_STUB_MIN = 8;                                               // 路口伸出去、碰到城市邊界的出口路段短於 80 m 就拿掉（Jin 2026-11-25）

        sealed class Line { public List<(double x, double y)> P = new List<(double, double)>(); public byte Kind; public byte R0, R1; }
        sealed class Part { public int A, B; public List<(double x, double y)> P; public byte Kind; public bool Dead, Trunc; public double Len; public double R0 = 0, R1 = 1; }
        sealed class Nd { public double X, Y; public byte Reason; }

        public sealed class Stats { public int Lines, Parts, Junctions, Snapped, Dedup, Pruned, Bulbs, Ramps, Crossed, Blocked; }

        /// <param name="d">每格到航線中心線的距離（格；沒有航線 = 1e9）</param>
        /// <param name="ok">可以鋪路的格子</param>
        /// <param name="reason">不能鋪路的原因：0 = 可以、R_DEAD 斷崖、R_EXIT 範圍外、R_RING 地標保留地</param>
        /// <param name="ringD">到地標環路中線的距離（格）</param>
        /// <param name="reserves">地標中心（格）</param>
        /// <param name="terrain">每格地形高度（公尺，NaN = 沒有），斷崖坡道用</param>
        public static RoadNet Build(int nx, int ny, int gx0, int gy0, double[] d, IList<(double x0, double y0, double x1, double y1)> route,
                                    byte[] reason, double[] ringD, IList<(double cx, double cy)> reserves, int corr, int edgeW, int near, int parStep, int parStart, int crossStep, int gridStep,
                                    float[] terrain, out Stats st)
        {
            st = new Stats();
            int n = nx * ny;
            var lines = new List<Line>();
            bool hasRoute = false;
            for (int i = 0; i < n; i++) if (d[i] < 1e8) { hasRoute = true; break; }

            // ---- 1. 到航線距離的等高線：走廊邊的路、平行街、近區邊界
            if (hasRoute)
            {
                foreach (var pl in Contour(d, nx, ny, corr + edgeW * 0.5)) lines.Add(new Line { P = pl, Kind = RoadNet.K_EDGE });
                foreach (var pl in Contour(d, nx, ny, near - 1.5)) lines.Add(new Line { P = pl, Kind = RoadNet.K_SEAM });
                for (double lv = corr + edgeW + parStep + 1.5; lv < near - 1.5 - parStart * 0.5; lv += parStep)
                    if (lv - corr - edgeW > parStart)
                        foreach (var pl in Contour(d, nx, ny, lv)) lines.Add(new Line { P = pl, Kind = RoadNet.K_PAR });
            }
            // ---- 2. 垂直街：從航線每 crossStep 格往兩側垂直拉
            double acc = 0;
            var segSeen = new HashSet<(long, long, long, long)>();                               // 航線圖的邊常常是雙向的（a → b、b → a）：同一段只拉一次
            foreach (var seg in route)
            {
                double dx = seg.x1 - seg.x0, dy = seg.y1 - seg.y0, L = Math.Sqrt(dx * dx + dy * dy);
                if (L < 1e-6) continue;
                long q0x = (long)Math.Round(seg.x0 * 10), q0y = (long)Math.Round(seg.y0 * 10), q1x = (long)Math.Round(seg.x1 * 10), q1y = (long)Math.Round(seg.y1 * 10);
                var sk = q0x < q1x || q0x == q1x && q0y <= q1y ? (q0x, q0y, q1x, q1y) : (q1x, q1y, q0x, q0y);
                if (!segSeen.Add(sk)) continue;
                double ux = dx / L, uy = dy / L, nxv = -uy, nyv = ux;
                double first = (crossStep - acc % crossStep) % crossStep;
                for (double u = first; u < L; u += crossStep)
                {
                    double qx = seg.x0 + ux * u, qy = seg.y0 + uy * u;
                    var half = new List<(double, double)>[2];
                    for (int side = 0; side < 2; side++)
                    {
                        double sg = side == 0 ? -1 : 1;
                        var h = half[side] = new List<(double, double)>();
                        for (double t = 0; t <= near; t += 1)
                        {
                            double px = qx + nxv * t * sg, py = qy + nyv * t * sg;
                            int cx = (int)Math.Floor(px), cy = (int)Math.Floor(py);
                            if (cx < 0 || cy < 0 || cx >= nx || cy >= ny) break;
                            if (d[cy * nx + cx] < t - 2) break;                                   // 航線別的地方比較近
                            h.Add((px, py));
                        }
                    }
                    var pl = new List<(double, double)>();
                    for (int k = half[0].Count - 1; k >= 1; k--) pl.Add(half[0][k]);
                    pl.AddRange(half[1]);
                    if (pl.Count >= 2) lines.Add(new Line { P = pl, Kind = RoadNet.K_CROSS });
                }
                acc += L;
            }
            // ---- 3. 遠處的方格街道（全地圖對齊）
            for (int k = (int)Math.Floor((double)gx0 / gridStep) - 1; k * gridStep - gx0 < nx + gridStep; k++)
            {
                double x = k * gridStep + 1.5 - gx0;
                if (x <= 0 || x >= nx) continue;
                var pl = new List<(double, double)>();
                for (int y = 0; y <= ny; y++) pl.Add((x, Math.Min(y, ny - 1e-3)));
                lines.Add(new Line { P = pl, Kind = RoadNet.K_GRID });
            }
            for (int k = (int)Math.Floor((double)gy0 / gridStep) - 1; k * gridStep - gy0 < ny + gridStep; k++)
            {
                double y = k * gridStep + 1.5 - gy0;
                if (y <= 0 || y >= ny) continue;
                var pl = new List<(double, double)>();
                for (int x = 0; x <= nx; x++) pl.Add((Math.Min(x, nx - 1e-3), y));
                lines.Add(new Line { P = pl, Kind = RoadNet.K_GRID });
            }

            // ---- 4. 裁切到可以鋪路的地方（方格街道只在近區外面）；被保留地切斷的接到環路
            var clipped = new List<Line>();
            var cliffs = new List<(Line a, Line b)>();                                           // 同一條線被斷崖切成前後兩段：之後用坡道接
            foreach (var ln in lines)
            {
                bool grid = ln.Kind == RoadNet.K_GRID;
                var pts = Densify(ln.P, 0.5);
                var lineRuns = new List<Line>();
                int k = 0;
                while (k < pts.Count)
                {
                    byte Why(int j)
                    {
                        var (px, py) = pts[j];
                        int cx = (int)Math.Floor(px), cy = (int)Math.Floor(py);
                        if (cx < 0 || cy < 0 || cx >= nx || cy >= ny) return R_EXIT;
                        int i = cy * nx + cx;
                        if (grid && hasRoute && d[i] < near - 1.5) return 4;                     // 方格街道停在近區邊界（之後接上去）
                        return reason[i];
                    }
                    while (k < pts.Count && Why(k) != 0) k++;
                    if (k >= pts.Count) break;
                    int a = k;
                    while (k < pts.Count && Why(k) == 0) k++;
                    int b = k - 1;
                    if (b - a < 2) continue;
                    var run = new Line { Kind = ln.Kind, P = pts.GetRange(a, b - a + 1) };
                    run.R0 = a == 0 ? (IsBorder(pts[0], nx, ny) ? R_EXIT : R_FREE) : Why(a - 1);
                    run.R1 = b == pts.Count - 1 ? (IsBorder(pts[b], nx, ny) ? R_EXIT : R_FREE) : Why(b + 1);
                    if (run.R0 == 4) run.R0 = R_FREE;
                    if (run.R1 == 4) run.R1 = R_FREE;
                    if (run.R0 == R_RING) { run.P.Reverse(); ToRing(run.P, ringD, reserves, nx, ny); run.P.Reverse(); }
                    if (run.R1 == R_RING) ToRing(run.P, ringD, reserves, nx, ny);
                    clipped.Add(run);
                    lineRuns.Add(run);
                }
                for (int j = 0; j + 1 < lineRuns.Count; j++)
                    if (lineRuns[j].R1 == R_DEAD && lineRuns[j + 1].R0 == R_DEAD) cliffs.Add((lineRuns[j], lineRuns[j + 1]));
            }
            st.Lines = clipped.Count;

            // ---- 5. 求交點、切成路段
            var nodes = new List<Nd>();
            var nodeHash = new Dictionary<long, List<int>>();
            int NodeAt(double x, double y, byte reason_)
            {
                int hx = (int)Math.Floor(x / 2), hy = (int)Math.Floor(y / 2);
                for (int a = hx - 1; a <= hx + 1; a++)
                    for (int b = hy - 1; b <= hy + 1; b++)
                        if (nodeHash.TryGetValue(Key(a, b), out var l))
                            foreach (int id in l)
                                if (Sq(nodes[id].X - x) + Sq(nodes[id].Y - y) < 1.0)
                                {
                                    if (reason_ > nodes[id].Reason) nodes[id].Reason = reason_;
                                    return id;
                                }
                nodes.Add(new Nd { X = x, Y = y, Reason = reason_ });
                long key = Key(hx, hy);
                if (!nodeHash.TryGetValue(key, out var ll)) nodeHash[key] = ll = new List<int>();
                ll.Add(nodes.Count - 1);
                return nodes.Count - 1;
            }
            var cuts = new List<List<(double t, double x, double y)>>();                       // 每條線：在第幾段的哪裡切
            foreach (var ln in clipped) cuts.Add(new List<(double, double, double)>());
            var segHash = new Dictionary<long, List<(int line, int seg)>>();
            for (int li = 0; li < clipped.Count; li++)
            {
                var P = clipped[li].P;
                for (int s = 0; s + 1 < P.Count; s++)
                    foreach (long key in Cells(P[s], P[s + 1], 8))
                    {
                        if (!segHash.TryGetValue(key, out var l)) segHash[key] = l = new List<(int, int)>();
                        l.Add((li, s));
                    }
            }
            var seen = new HashSet<long>();
            foreach (var kv in segHash)
            {
                var l = kv.Value;
                for (int a = 0; a < l.Count; a++)
                    for (int b = a + 1; b < l.Count; b++)
                    {
                        var (la, sa) = l[a]; var (lb, sb) = l[b];
                        if (la == lb && Math.Abs(sa - sb) <= 1) continue;
                        long pk = la < lb || (la == lb && sa < sb) ? ((long)la << 40) ^ ((long)sa << 20) ^ ((long)lb << 10) ^ sb : ((long)lb << 40) ^ ((long)sb << 20) ^ ((long)la << 10) ^ sa;
                        if (!seen.Add(pk)) continue;
                        var A = clipped[la].P; var B = clipped[lb].P;
                        if (SegX(A[sa], A[sa + 1], B[sb], B[sb + 1], out double ta, out double tb))
                        {
                            double x = A[sa].x + (A[sa + 1].x - A[sa].x) * ta, y = A[sa].y + (A[sa + 1].y - A[sa].y) * ta;
                            cuts[la].Add((sa + ta, x, y));
                            cuts[lb].Add((sb + tb, x, y));
                        }
                    }
            }
            var parts = new List<Part>();
            for (int li = 0; li < clipped.Count; li++)
            {
                var ln = clipped[li];
                var c = cuts[li];
                c.Add((0, ln.P[0].x, ln.P[0].y));
                c.Add((ln.P.Count - 1, ln.P[ln.P.Count - 1].x, ln.P[ln.P.Count - 1].y));
                c.Sort((p, q) => p.t.CompareTo(q.t));
                for (int k = 0; k + 1 < c.Count; k++)
                {
                    var (t0, x0, y0) = c[k]; var (t1, x1, y1) = c[k + 1];
                    if (t1 - t0 < 1e-6) continue;
                    var P = new List<(double, double)> { (x0, y0) };
                    for (int s = (int)Math.Floor(t0) + 1; s <= Math.Ceiling(t1) - 1; s++) P.Add(ln.P[s]);
                    P.Add((x1, y1));
                    int na = NodeAt(x0, y0, k == 0 ? ln.R0 : R_FREE), nb = NodeAt(x1, y1, k + 2 == c.Count ? ln.R1 : R_FREE);
                    if (na == nb && Length(P) < 3) continue;
                    parts.Add(new Part { A = na, B = nb, P = P, Kind = ln.Kind, Len = Length(P) });
                }
            }

            // 路段的空間索引（找最近的路、重疊用）
            Dictionary<long, List<int>> PartHash()
            {
                var h = new Dictionary<long, List<int>>();
                for (int pi = 0; pi < parts.Count; pi++)
                {
                    if (parts[pi].Dead) continue;
                    var P = parts[pi].P;
                    for (int s = 0; s + 1 < P.Count; s++)
                        foreach (long key in Cells(P[s], P[s + 1], 8))
                        {
                            if (!h.TryGetValue(key, out var l)) h[key] = l = new List<int>();
                            if (l.Count == 0 || l[l.Count - 1] != pi) l.Add(pi);
                        }
                }
                return h;
            }
            Dictionary<int, int> Deg()
            {
                var dg = new Dictionary<int, int>();
                foreach (var p in parts)
                {
                    if (p.Dead) continue;
                    dg[p.A] = dg.TryGetValue(p.A, out int x) ? x + 1 : 1;
                    dg[p.B] = dg.TryGetValue(p.B, out int y) ? y + 1 : 1;
                }
                return dg;
            }
            (int part, int seg, double t, double dist) Nearest(Dictionary<long, List<int>> h, double x, double y, double maxD, Func<int, bool> skip)
            {
                var best = (-1, -1, 0.0, maxD);
                int hx = (int)Math.Floor(x / 8), hy = (int)Math.Floor(y / 8), r = (int)Math.Ceiling(maxD / 8);
                for (int a = hx - r; a <= hx + r; a++)
                    for (int b = hy - r; b <= hy + r; b++)
                    {
                        if (!h.TryGetValue(Key(a, b), out var l)) continue;
                        foreach (int pi in l)
                        {
                            if (parts[pi].Dead || skip(pi)) continue;
                            var P = parts[pi].P;
                            for (int s = 0; s + 1 < P.Count; s++)
                            {
                                double dd = SegDist(x, y, P[s], P[s + 1], out double t);
                                if (dd < best.Item4) best = (pi, s, t, dd);
                            }
                        }
                    }
                return best;
            }
            int SplitAt(int pi, int seg, double t)                                               // 在路段中間切一刀，回傳新節點
            {
                var p = parts[pi];
                double x = p.P[seg].x + (p.P[seg + 1].x - p.P[seg].x) * t, y = p.P[seg].y + (p.P[seg + 1].y - p.P[seg].y) * t;
                if (Sq(x - nodes[p.A].X) + Sq(y - nodes[p.A].Y) < 2.25) return p.A;
                if (Sq(x - nodes[p.B].X) + Sq(y - nodes[p.B].Y) < 2.25) return p.B;
                int nn = NodeAt(x, y, R_FREE);
                var P1 = p.P.GetRange(0, seg + 1); P1.Add((x, y));
                var P2 = new List<(double, double)> { (x, y) }; P2.AddRange(p.P.GetRange(seg + 1, p.P.Count - seg - 1));
                p.Dead = true;
                parts.Add(new Part { A = p.A, B = nn, P = P1, Kind = p.Kind, Len = Length(P1) });
                parts.Add(new Part { A = nn, B = p.B, P = P2, Kind = p.Kind, Len = Length(P2) });
                return nn;
            }

            // ---- 6. 沒接上的端點：60 m 內有路就直接接過去（T 字路口）
            {
                var dg = Deg();
                var h = PartHash();
                foreach (var kv in dg)
                {
                    if (kv.Value != 1) continue;
                    var nd = nodes[kv.Key];
                    if (nd.Reason == R_EXIT || nd.Reason == R_RING) continue;
                    int me = parts.FindIndex(p => !p.Dead && (p.A == kv.Key || p.B == kv.Key));
                    if (me < 0) continue;
                    int other = parts[me].A == kv.Key ? parts[me].B : parts[me].A;
                    var nb = Nearest(h, nd.X, nd.Y, 6, pi => pi == me || parts[pi].A == kv.Key || parts[pi].B == kv.Key || parts[pi].A == other && parts[pi].B == other);
                    if (nb.part < 0) continue;
                    {
                        // 接過去的那一小段不能跨過斷崖（Jin 2026-11-22：路直直爬上台階的斷崖）
                        var q = parts[nb.part].P;
                        double tx = q[nb.seg].x + (q[nb.seg + 1].x - q[nb.seg].x) * nb.t, ty = q[nb.seg].y + (q[nb.seg + 1].y - q[nb.seg].y) * nb.t;
                        // 要接的那條路也經過這一小段自己的路口，而且接過去的點離路口 < 100 m：那是射線穿過路口多出來的一小截，
                        // 接了會在路口旁邊圍出一個小三角形（Jin 2026-11-22，Tile_9_9：路口旁邊多一塊凸出去的路面）。不接，第 8 步會把這一小截當死路清掉
                        var tp = parts[nb.part];
                        if ((tp.A == other || tp.B == other) && Sq(tx - nodes[other].X) + Sq(ty - nodes[other].Y) < SNAP_NEAR_OWN * SNAP_NEAR_OWN) continue;
                        bool steep = false;
                        for (double u = 0; u <= 1.0001 && !steep; u += 0.05)
                        {
                            int cx = (int)Math.Floor(nd.X + (tx - nd.X) * u), cy = (int)Math.Floor(nd.Y + (ty - nd.Y) * u);
                            if (cx >= 0 && cy >= 0 && cx < nx && cy < ny && reason[cy * nx + cx] == R_DEAD) steep = true;
                        }
                        if (steep) continue;
                    }
                    int tgt = SplitAt(nb.part, nb.seg, nb.t);
                    if (tgt == kv.Key || tgt == other) continue;
                    var pm = parts[me];
                    var tn = nodes[tgt];
                    if (nb.dist < 0.8)
                    {
                        if (pm.A == kv.Key) { pm.A = tgt; pm.P[0] = (tn.X, tn.Y); } else { pm.B = tgt; pm.P[pm.P.Count - 1] = (tn.X, tn.Y); }
                    }
                    else
                    {
                        var P = new List<(double, double)> { (nd.X, nd.Y), (tn.X, tn.Y) };
                        parts.Add(new Part { A = kv.Key, B = tgt, P = P, Kind = pm.Kind, Len = Length(P) });
                    }
                    st.Snapped++;
                    h = PartHash();
                }
            }

            // ---- 7. 跟別的路幾乎重疊的路段拿掉（優先順序低的先拿）。兩頭都一樣的重複路段先拿掉
            {
                var pairSeen = new Dictionary<(int, int), Part>();
                foreach (var p in parts)
                {
                    if (p.Dead) continue;
                    var key = p.A < p.B ? (p.A, p.B) : (p.B, p.A);
                    if (pairSeen.TryGetValue(key, out var q) && Math.Abs(q.Len - p.Len) < Math.Max(2, 0.1 * p.Len))
                    {
                        if (PRIORITY[p.Kind] > PRIORITY[q.Kind]) { q.Dead = true; pairSeen[key] = p; } else p.Dead = true;
                        st.Dedup++;
                    }
                    else if (q == null) pairSeen[key] = p;
                }
            }
            {
                var order = new List<int>();
                for (int pi = 0; pi < parts.Count; pi++) if (!parts[pi].Dead) order.Add(pi);
                order.Sort((a, b) => PRIORITY[parts[a].Kind].CompareTo(PRIORITY[parts[b].Kind]));
                var h = PartHash();
                foreach (int pi in order)
                {
                    var p = parts[pi];
                    if (p.Dead || p.Len < 2) continue;
                    var samp = Densify(p.P, 1.0);
                    int close = 0, tot = 0;
                    for (int k = 0; k < samp.Count; k++)
                    {
                        double along = k * 1.0;
                        if (along < 3 || along > p.Len - 3) continue;
                        tot++;
                        var nb = Nearest(h, samp[k].x, samp[k].y, 2.6, q => q == pi || parts[q].Kind == p.Kind && SharesNode(parts[q], p));
                        if (nb.part >= 0 && !SharesNode(parts[nb.part], p)) close++;
                        else if (nb.part >= 0 && nb.dist < 1.2) close++;
                    }
                    if (tot > 0 && close > tot * 0.5) { p.Dead = true; st.Dedup++; }
                }
            }

            // ---- 7b. 斷崖坡道：沿著原本那條街直直爬上去的鋼構高架橋（Jin 2026-11-22：之字形離崖壁太遠、看起來怪，改成直的坡道，
            //   旁邊加鋼構，像 Sunshine Skyway 那樣；先在 Blender 模擬過才動手）。
            //   崖下那條街從崖腳往回量「高低差 ÷ 10.6%」的距離，從那裡開始等坡度抬升，到崖腳時已經是崖頂的高度，平平地跨過崖壁接崖頂的路。
            //   崖下那條街不夠長，就照原本的方向穿過路口接下一段（轉彎 ≤ 25°）：坡道從那個路口上面跨過去，路口在低處的那條路照舊（Jin：直接跨過去）。
            //   跨過的路口，橋底（下承式桁架的橫梁，1.4 m）到路面要留 6 m，不夠就不接。高低差 ≤ 60 m。
            //   跨過去會讓別的街跟路網斷開（第 8 步會整條清掉）的就不蓋，那條街留在地面當連接（Jin：會斷路就不跨）。
            //   3D 的高度：R0（= 0，坡道起點）→ R1（崖腳）等坡度上升，R1 之後（跨崖壁那段）平的、等於崖頂的路面。橋墩、桁架在 CityRoads 做。
            {
                var dg0 = Deg();
                double Hgt((double x, double y) p)
                {
                    int cx = (int)Math.Floor(p.x), cy = (int)Math.Floor(p.y);
                    if (cx < 0 || cy < 0 || cx >= nx || cy >= ny) return double.NaN;
                    return terrain[cy * nx + cx];
                }
                double HgtMax((double x, double y) p)                                            // 路口附近（± 1.5 格）最高的地形
                {
                    double m = double.NaN;
                    for (int a = -1; a <= 1; a++)
                        for (int b = -1; b <= 1; b++)
                        {
                            double v = Hgt((p.x + a * 1.5, p.y + b * 1.5));
                            if (!double.IsNaN(v) && !(v <= m)) m = v;
                        }
                    return m;
                }
                int FindNode((double x, double y) p)
                {
                    for (int i = 0; i < nodes.Count; i++) if (Sq(nodes[i].X - p.x) + Sq(nodes[i].Y - p.y) < 0.25) return i;
                    return -1;
                }
                List<(double x, double y)> From(Part p, int node)                                // 路段的折線，從 node 那頭開始
                {
                    var P = new List<(double x, double y)>(p.P);
                    if (p.B == node) P.Reverse();
                    return P;
                }
                (double x, double y) Dir(List<(double x, double y)> P, bool atEnd)               // 頭（尾）3 格的方向（往外）
                {
                    var a = atEnd ? P[P.Count - 1] : P[0];
                    double run = 0; var b = a;
                    for (int k = 1; k < P.Count && run < 3; k++)
                    {
                        var q = atEnd ? P[P.Count - 1 - k] : P[k];
                        run += Math.Sqrt(Sq(q.x - b.x) + Sq(q.y - b.y)); b = q;
                    }
                    double dx = atEnd ? a.x - b.x : b.x - a.x, dy = atEnd ? a.y - b.y : b.y - a.y, l = Math.Sqrt(dx * dx + dy * dy);
                    return l < 1e-9 ? (0, 0) : (dx / l, dy / l);
                }
                double cosTurn = Math.Cos(RAMP_MAX_TURN * Math.PI / 180);
                // 第 8 步清掉死路之後還會留下來的路段（照第 8 步的規則模擬）
                HashSet<Part> Survivors()
                {
                    var alive = new HashSet<Part>();
                    foreach (var p in parts) if (!p.Dead) alive.Add(p);
                    for (int pass = 0; pass < 200; pass++)
                    {
                        var dg = new Dictionary<int, int>();
                        foreach (var p in alive) { dg[p.A] = dg.TryGetValue(p.A, out int da) ? da + 1 : 1; dg[p.B] = dg.TryGetValue(p.B, out int db) ? db + 1 : 1; }
                        var drop = new List<Part>();
                        foreach (var p in alive)
                        {
                            bool aEnd = dg[p.A] == 1, bEnd = dg[p.B] == 1;
                            bool aKeep = nodes[p.A].Reason == R_EXIT || nodes[p.A].Reason == R_RING, bKeep = nodes[p.B].Reason == R_EXIT || nodes[p.B].Reason == R_RING;
                            if (aEnd && bEnd) { if (!(aKeep && bKeep) && (p.Len < 30 || !(aKeep || bKeep))) drop.Add(p); }
                            else if (aEnd && !aKeep || bEnd && !bKeep) drop.Add(p);
                        }
                        if (drop.Count == 0) break;
                        foreach (var p in drop) alive.Remove(p);
                    }
                    return alive;
                }
                var built = new List<(Part ramp, Part trunc, List<int> chain, int passed)>();
                foreach (var (ra, rb) in cliffs)
                {
                    var A = ra.P[ra.P.Count - 1]; var B = rb.P[0];
                    var Ain = ra.P[Math.Max(0, ra.P.Count - 9)]; var Bin = rb.P[Math.Min(rb.P.Count - 1, 8)];   // 往內 4 格：台地的高度
                    double hA = Hgt(Ain), hB = Hgt(Bin);
                    if (double.IsNaN(hA) || double.IsNaN(hB)) continue;
                    double gap = Math.Sqrt(Sq(A.x - B.x) + Sq(A.y - B.y));
                    double rise = Math.Abs(hA - hB);
                    if (gap > RAMP_MAX_GAP || rise > RAMP_MAX_RISE) continue;
                    bool aLow = hA <= hB;
                    var L = aLow ? A : B; var U = aLow ? B : A;
                    double hTop = Math.Max(hA, hB);
                    int nL = FindNode(L), nU = FindNode(U);
                    if (nL < 0 || nU < 0 || nL == nU) continue;
                    if (!dg0.TryGetValue(nL, out int degL) || degL != 1 || !dg0.TryGetValue(nU, out int degU) || degU != 1) continue;
                    int pL = parts.FindIndex(p => !p.Dead && (p.A == nL || p.B == nL));
                    if (pL < 0) continue;
                    double need = rise / RAMP_GRADE / 10;                                        // 需要的坡道長度（格）
                    var path = new List<(double x, double y)>();
                    double r1 = 1;
                    var chain = new List<int>();
                    int lastFar = -1;
                    var S = L;
                    int nPassed = 0;
                    if (need <= gap * 1.05) { path.Add(L); path.Add(U); }                         // 高低差小：直接一座斜的天橋
                    else
                    {
                        // 從崖腳沿著崖下那條街往回走，走到 need + 2 格（坡道起點前留 20 m 平路，不要剛好卡在路口）
                        var walk = new List<(double x, double y)> { L };
                        var passed = new List<(int node, double along)>();
                        double walked = 0;
                        int cur = nL, pi = pL;
                        bool ok = false;
                        for (int step = 0; step < 8; step++)
                        {
                            var p = parts[pi];
                            var P = From(p, cur);
                            for (int k = 1; k < P.Count; k++) walk.Add(P[k]);
                            walked += p.Len;
                            chain.Add(pi);
                            int far = p.A == cur ? p.B : p.A;
                            if (walked >= need + 2) { ok = true; lastFar = far; break; }
                            var din = Dir(walk, true);
                            int best = -1; double bestCos = cosTurn;
                            for (int qi = 0; qi < parts.Count; qi++)
                            {
                                var q = parts[qi];
                                if (q.Dead || qi == pi || q.Kind == RoadNet.K_RAMP || q.Trunc || (q.A != far && q.B != far) || chain.Contains(qi)) continue;
                                var dq = Dir(From(q, far), false);
                                double c = din.x * dq.x + din.y * dq.y;
                                if (c > bestCos) { bestCos = c; best = qi; }
                            }
                            if (best < 0) break;                                                  // 前面沒有接得直的路（死路、T 字路口）：不接
                            passed.Add((far, walked));
                            cur = far; pi = best;
                        }
                        if (!ok) continue;
                        // 跨過的路口：橋底到路面要留 6 m
                        bool clear = true;
                        foreach (var (node, along) in passed)
                        {
                            double deck = hTop - along * 10 * RAMP_GRADE;
                            double g = HgtMax((nodes[node].X, nodes[node].Y));
                            if (double.IsNaN(g) || deck - RAMP_FLOOR - (g + 0.3) < RAMP_MIN_CLEAR) { clear = false; break; }
                        }
                        if (!clear) continue;
                        // S：從崖腳沿著街往回 need 格
                        double a2 = 0;
                        int j = 1;
                        for (; j < walk.Count; j++)
                        {
                            double sl = Math.Sqrt(Sq(walk[j].x - walk[j - 1].x) + Sq(walk[j].y - walk[j - 1].y));
                            if (a2 + sl >= need) { double t = (need - a2) / Math.Max(1e-9, sl); S = (walk[j - 1].x + (walk[j].x - walk[j - 1].x) * t, walk[j - 1].y + (walk[j].y - walk[j - 1].y) * t); break; }
                            a2 += sl;
                        }
                        path = walk.GetRange(0, j);
                        path.Add(S);
                        path.Reverse();                                                           // S → L
                        path.Add(U);
                        nPassed = passed.Count;
                    }
                    int start = nL;
                    Part truncPart = null;
                    if (chain.Count > 0)
                    {
                        // 坡道底下那幾段拿掉；最後一段在 S 截斷，S 以外照舊是地面的路
                        foreach (int ci in chain) parts[ci].Dead = true;
                        var lp = parts[chain[chain.Count - 1]];
                        var P = From(lp, lastFar);                                                // 從遠端走回來
                        double acc2 = 0;
                        // 坡道在這一段裡用掉的長度 = need - 前面幾段的長度
                        double used = 0;
                        for (int k = 0; k + 1 < chain.Count; k++) used += parts[chain[k]].Len;
                        double keep = lp.Len - (need - used);
                        var trunc = new List<(double x, double y)> { P[0] };
                        for (int k = 1; k < P.Count; k++)
                        {
                            double sl = Math.Sqrt(Sq(P[k].x - P[k - 1].x) + Sq(P[k].y - P[k - 1].y));
                            if (acc2 + sl >= keep) break;
                            acc2 += sl; trunc.Add(P[k]);
                        }
                        trunc.Add(S);
                        start = NodeAt(S.x, S.y, R_FREE);
                        truncPart = new Part { A = lastFar, B = start, P = trunc, Kind = lp.Kind, Len = Length(trunc), Trunc = true };
                        parts.Add(truncPart);
                    }
                    var clean = new List<(double x, double y)>();
                    foreach (var q in Densify(path, 0.5)) if (clean.Count == 0 || Sq(clean[clean.Count - 1].x - q.x) + Sq(clean[clean.Count - 1].y - q.y) > 1e-6) clean.Add(q);
                    double tot = Length(clean);
                    if (chain.Count > 0) r1 = Math.Min(1, need / Math.Max(1e-9, tot));
                    var rp = new Part { A = start, B = nU, P = clean, Kind = RoadNet.K_RAMP, Len = tot, R0 = 0, R1 = r1 };
                    parts.Add(rp);
                    built.Add((rp, truncPart, chain, nPassed));
                    dg0 = Deg();
                }
                // 會斷路就不跨（Jin 2026-11-22）：坡道全部蓋好以後，一座一座試著拿掉跨過路口的坡道（底下的街放回地面），
                // 清完死路留下來的街（不算坡道）變長的話就真的拿掉，每次拿掉多最多的那座，直到拿掉哪一座都不會變長。
                // 不能一座一座蓋的時候就判斷：崖頂那一層常常要兩座以上的坡道接成一圈才不會被當成死路清掉
                double Kept() { double t = 0; foreach (var p in Survivors()) if (p.Kind != RoadNet.K_RAMP) t += p.Len; return t; }
                void Set((Part ramp, Part trunc, List<int> chain, int passed) r, bool on)
                {
                    r.ramp.Dead = !on;
                    if (r.trunc != null) r.trunc.Dead = !on;
                    foreach (int ci in r.chain) parts[ci].Dead = on;
                }
                var active = new List<(Part ramp, Part trunc, List<int> chain, int passed)>(built);
                while (true)
                {
                    double base0 = Kept(), bestGain = 1e-6;
                    int best = -1;
                    for (int k = 0; k < active.Count; k++)
                    {
                        if (active[k].passed == 0) continue;
                        Set(active[k], false);
                        double g = Kept() - base0;
                        Set(active[k], true);
                        if (g > bestGain) { bestGain = g; best = k; }
                    }
                    if (best < 0) break;
                    Set(active[best], false);
                    active.RemoveAt(best);
                    st.Blocked++;
                }
                foreach (var r in active) { st.Ramps++; st.Crossed += r.passed; }
            }

            // ---- 8. 死路（被斷崖切斷）整段拿掉，一直拿到路口為止（Jin 2026-11-22：不喜歡盡頭的迴車圈）；孤立的路段拿掉
            var bulbs = new HashSet<int>();
            for (int pass = 0; pass < 200; pass++)
            {
                var dg = Deg();
                bool changed = false;
                foreach (var p in parts)
                {
                    if (p.Dead) continue;
                    bool aEnd = dg[p.A] == 1, bEnd = dg[p.B] == 1;
                    bool aKeep = nodes[p.A].Reason == R_EXIT || nodes[p.A].Reason == R_RING, bKeep = nodes[p.B].Reason == R_EXIT || nodes[p.B].Reason == R_RING;
                    if (aEnd && bEnd)
                    {
                        if (!(aKeep && bKeep) && (p.Len < 30 || !(aKeep || bKeep))) { p.Dead = true; changed = true; st.Pruned++; }
                        continue;
                    }
                    if (aEnd && !aKeep || bEnd && !bKeep)
                    {
                        p.Dead = true; changed = true; st.Pruned++;
                        continue;
                    }
                    // 很短的出口殘段（Jin 2026-11-25）：路口旁邊只伸出一小截就碰到城市範圍邊界的路，
                    // 在 3D 裡扣掉路口、斑馬線、停止線之後只剩一個突出的小塊，看起來像畫錯，拿掉。接地標環路的不拿。
                    bool aStub = aEnd && nodes[p.A].Reason == R_EXIT && dg[p.B] >= 3;
                    bool bStub = bEnd && nodes[p.B].Reason == R_EXIT && dg[p.A] >= 3;
                    if ((aStub || bStub) && p.Len < EXIT_STUB_MIN)
                    {
                        p.Dead = true; changed = true; st.Pruned++;
                    }
                }
                if (!changed) break;
                bulbs.Clear();
            }
            {
                var dg = Deg();
                foreach (var kv in dg) if (kv.Value >= 3) st.Junctions++;
            }
            st.Bulbs = bulbs.Count;

            // ---- 8b. 很短的路段（< 20 m）縮成一個點：兩個交點擠在一起時，中間那一小段在 3D 會變成兩個路口夾一小塊路
            for (int pass = 0; pass < 5; pass++)
            {
                bool any = false;
                foreach (var p in parts)
                {
                    if (p.Dead || p.Len >= 2) continue;
                    p.Dead = true;
                    if (p.A == p.B) continue;
                    int keep = p.A, drop = p.B;
                    var kn = nodes[keep];
                    if (nodes[drop].Reason > kn.Reason) kn.Reason = nodes[drop].Reason;
                    foreach (var q in parts)
                    {
                        if (q.Dead) continue;
                        if (q.A == drop) { q.A = keep; q.P[0] = (kn.X, kn.Y); }
                        if (q.B == drop) { q.B = keep; q.P[q.P.Count - 1] = (kn.X, kn.Y); }
                    }
                    if (bulbs.Remove(drop)) bulbs.Add(keep);
                    any = true;
                }
                if (!any) break;
            }
            foreach (var p in parts) if (!p.Dead && p.A == p.B && p.Len < 10) p.Dead = true;

            // ---- 9. 輸出（公尺）
            var net = new RoadNet();
            var map = new Dictionary<int, int>();
            int Map(int id)
            {
                if (map.TryGetValue(id, out int m)) return m;
                var nd = nodes[id];
                byte end = bulbs.Contains(id) ? RoadNet.END_BULB : nd.Reason == R_EXIT ? RoadNet.END_EXIT : nd.Reason == R_RING ? RoadNet.END_RING : RoadNet.END_NONE;
                net.Nodes.Add(new RoadNet.Node { X = (float)(nd.X * 10), Z = (float)(nd.Y * 10), End = end });
                return map[id] = net.Nodes.Count - 1;
            }
            {
                var dg = Deg();
                foreach (var p in parts)
                {
                    if (p.Dead) continue;
                    var e = new RoadNet.Edge { A = Map(p.A), B = Map(p.B), Hw = HW[p.Kind], Kind = p.Kind, R0 = (float)p.R0, R1 = (float)p.R1 };
                    foreach (var (x, y) in p.P) e.P.Add(((float)(x * 10), (float)(y * 10)));
                    e.P[0] = (net.Nodes[e.A].X, net.Nodes[e.A].Z);
                    e.P[e.P.Count - 1] = (net.Nodes[e.B].X, net.Nodes[e.B].Z);
                    // 不是路口、也不是盡頭的節點（只接兩條）的 End 一律 0
                    if (dg[p.A] != 1) net.Nodes[e.A].End = 0;
                    if (dg[p.B] != 1) net.Nodes[e.B].End = 0;
                    net.Edges.Add(e);
                    st.Parts++;
                }
            }
            return net;
        }

        /// <summary>把街道網畫進格子：路面（半路寬 + 0.3 格）和迴車圈（半徑 25 m）。</summary>
        public static bool[] Rasterize(RoadNet net, int nx, int ny)
        {
            var m = new bool[nx * ny];
            void Disk(double cx, double cy, double r)
            {
                for (int y = Math.Max(0, (int)(cy - r - 1)); y <= Math.Min(ny - 1, (int)(cy + r + 1)); y++)
                    for (int x = Math.Max(0, (int)(cx - r - 1)); x <= Math.Min(nx - 1, (int)(cx + r + 1)); x++)
                        if (Sq(x + 0.5 - cx) + Sq(y + 0.5 - cy) <= r * r) m[y * nx + x] = true;
            }
            foreach (var e in net.Edges)
            {
                double r = e.Hw / 10.0 + 0.3;
                for (int s = 0; s + 1 < e.P.Count; s++)
                {
                    var a = e.P[s]; var b = e.P[s + 1];
                    double ax = a.x / 10, ay = a.z / 10, bx = b.x / 10, by = b.z / 10;
                    int x0 = Math.Max(0, (int)(Math.Min(ax, bx) - r - 1)), x1 = Math.Min(nx - 1, (int)(Math.Max(ax, bx) + r + 1));
                    int y0 = Math.Max(0, (int)(Math.Min(ay, by) - r - 1)), y1 = Math.Min(ny - 1, (int)(Math.Max(ay, by) + r + 1));
                    for (int y = y0; y <= y1; y++)
                        for (int x = x0; x <= x1; x++)
                            if (SegDist(x + 0.5, y + 0.5, (ax, ay), (bx, by), out _) <= r) m[y * nx + x] = true;
                }
            }
            foreach (var nd in net.Nodes) if (nd.End == RoadNet.END_BULB) Disk(nd.X / 10, nd.Z / 10, 2.5);
            return m;
        }

        // ---------------------------------------------------------------- 工具

        static bool SharesNode(Part a, Part b) => a.A == b.A || a.A == b.B || a.B == b.A || a.B == b.B;
        static long Key(int a, int b) => ((long)a << 32) ^ (uint)b;
        static double Sq(double v) => v * v;
        static bool IsBorder((double x, double y) p, int nx, int ny) => p.x < 1 || p.y < 1 || p.x > nx - 1 || p.y > ny - 1;

        static double Length(List<(double x, double y)> P)
        {
            double L = 0;
            for (int k = 0; k + 1 < P.Count; k++) L += Math.Sqrt(Sq(P[k + 1].x - P[k].x) + Sq(P[k + 1].y - P[k].y));
            return L;
        }

        static List<(double x, double y)> Densify(List<(double x, double y)> P, double step)
        {
            var o = new List<(double, double)> { P[0] };
            for (int k = 0; k + 1 < P.Count; k++)
            {
                double dx = P[k + 1].x - P[k].x, dy = P[k + 1].y - P[k].y, L = Math.Sqrt(dx * dx + dy * dy);
                int m = Math.Max(1, (int)Math.Ceiling(L / step));
                for (int j = 1; j <= m; j++) o.Add((P[k].x + dx * j / m, P[k].y + dy * j / m));
            }
            return o;
        }

        static IEnumerable<long> Cells((double x, double y) a, (double x, double y) b, double cs)
        {
            int x0 = (int)Math.Floor(Math.Min(a.x, b.x) / cs), x1 = (int)Math.Floor(Math.Max(a.x, b.x) / cs);
            int y0 = (int)Math.Floor(Math.Min(a.y, b.y) / cs), y1 = (int)Math.Floor(Math.Max(a.y, b.y) / cs);
            for (int x = x0; x <= x1; x++) for (int y = y0; y <= y1; y++) yield return Key(x, y);
        }

        static bool SegX((double x, double y) a, (double x, double y) b, (double x, double y) c, (double x, double y) d, out double ta, out double tb)
        {
            ta = tb = 0;
            double rx = b.x - a.x, ry = b.y - a.y, sx = d.x - c.x, sy = d.y - c.y;
            double den = rx * sy - ry * sx;
            if (Math.Abs(den) < 1e-12) return false;
            ta = ((c.x - a.x) * sy - (c.y - a.y) * sx) / den;
            tb = ((c.x - a.x) * ry - (c.y - a.y) * rx) / den;
            return ta >= 0 && ta <= 1 && tb >= 0 && tb <= 1;
        }

        static double SegDist(double x, double y, (double x, double y) a, (double x, double y) b, out double t)
        {
            double dx = b.x - a.x, dy = b.y - a.y, L2 = dx * dx + dy * dy;
            t = L2 < 1e-12 ? 0 : Math.Max(0, Math.Min(1, ((x - a.x) * dx + (y - a.y) * dy) / L2));
            return Math.Sqrt(Sq(a.x + dx * t - x) + Sq(a.y + dy * t - y));
        }

        /// <summary>被地標保留地切斷的路：從端點往最近的地標中心直直走，碰到環路中線為止。</summary>
        static void ToRing(List<(double x, double y)> P, double[] ringD, IList<(double cx, double cy)> reserves, int nx, int ny)
        {
            if (reserves == null || reserves.Count == 0) return;
            var e = P[P.Count - 1];
            var best = reserves[0];
            foreach (var r in reserves) if (Sq(r.cx - e.x) + Sq(r.cy - e.y) < Sq(best.cx - e.x) + Sq(best.cy - e.y)) best = r;
            double ux = best.cx - e.x, uy = best.cy - e.y, L = Math.Sqrt(ux * ux + uy * uy);
            if (L < 1) return;
            ux /= L; uy /= L;
            for (double t = 0.5; t < L; t += 0.5)
            {
                double x = e.x + ux * t, y = e.y + uy * t;
                int cx = (int)Math.Floor(x), cy = (int)Math.Floor(y);
                if (cx < 0 || cy < 0 || cx >= nx || cy >= ny) return;
                if (ringD[cy * nx + cx] < 0.7) { P.Add((x, y)); return; }
            }
        }

        /// <summary>等高線（marching squares，格子中心是 (x + 0.5, y + 0.5)），接成折線。f ≥ 1e8 的格子當成沒有值。</summary>
        public static List<List<(double x, double y)>> Contour(double[] f, int nx, int ny, double lv)
        {
            // 每個交點用它所在的格線編號：橫線 (x, y)-(x+1, y) = 2·i，直線 (x, y)-(x, y+1) = 2·i + 1（i = y·nx + x）
            var segs = new List<(long a, long b)>();
            var pos = new Dictionary<long, (double x, double y)>();
            long EH(int x, int y) => 2L * (y * (long)nx + x);
            long EV(int x, int y) => 2L * (y * (long)nx + x) + 1;
            for (int y = 0; y + 1 < ny; y++)
                for (int x = 0; x + 1 < nx; x++)
                {
                    double v0 = f[y * nx + x], v1 = f[y * nx + x + 1], v2 = f[(y + 1) * nx + x + 1], v3 = f[(y + 1) * nx + x];
                    if (v0 >= 1e8 || v1 >= 1e8 || v2 >= 1e8 || v3 >= 1e8) continue;
                    int code = (v0 >= lv ? 1 : 0) | (v1 >= lv ? 2 : 0) | (v2 >= lv ? 4 : 0) | (v3 >= lv ? 8 : 0);
                    if (code == 0 || code == 15) continue;
                    long b_ = EH(x, y), r_ = EV(x + 1, y), t_ = EH(x, y + 1), l_ = EV(x, y);
                    void P(long k, double ax, double ay, double bx, double by, double va, double vb)
                    {
                        if (pos.ContainsKey(k)) return;
                        double t = (lv - va) / (vb - va);
                        pos[k] = (ax + (bx - ax) * t + 0.5, ay + (by - ay) * t + 0.5);
                    }
                    P(b_, x, y, x + 1, y, v0, v1); P(r_, x + 1, y, x + 1, y + 1, v1, v2); P(t_, x, y + 1, x + 1, y + 1, v3, v2); P(l_, x, y, x, y + 1, v0, v3);
                    double c = (v0 + v1 + v2 + v3) / 4;
                    switch (code)
                    {
                        case 1: case 14: segs.Add((l_, b_)); break;
                        case 2: case 13: segs.Add((b_, r_)); break;
                        case 3: case 12: segs.Add((l_, r_)); break;
                        case 4: case 11: segs.Add((r_, t_)); break;
                        case 6: case 9: segs.Add((b_, t_)); break;
                        case 7: case 8: segs.Add((l_, t_)); break;
                        case 5: if (c >= lv) { segs.Add((l_, t_)); segs.Add((b_, r_)); } else { segs.Add((l_, b_)); segs.Add((r_, t_)); } break;
                        case 10: if (c >= lv) { segs.Add((l_, b_)); segs.Add((r_, t_)); } else { segs.Add((l_, t_)); segs.Add((b_, r_)); } break;
                    }
                }
            // 接起來
            var adj = new Dictionary<long, List<int>>();
            for (int i = 0; i < segs.Count; i++)
            {
                if (!adj.TryGetValue(segs[i].a, out var la)) adj[segs[i].a] = la = new List<int>();
                la.Add(i);
                if (!adj.TryGetValue(segs[i].b, out var lb)) adj[segs[i].b] = lb = new List<int>();
                lb.Add(i);
            }
            var used = new bool[segs.Count];
            var o = new List<List<(double x, double y)>>();
            List<long> Walk(int s0, long from)
            {
                var keys = new List<long>();
                long cur = from;
                int s = s0;
                while (true)
                {
                    used[s] = true;
                    long nxt = segs[s].a == cur ? segs[s].b : segs[s].a;
                    keys.Add(nxt);
                    int ns = -1;
                    foreach (int q in adj[nxt]) if (!used[q]) { ns = q; break; }
                    if (ns < 0) break;
                    cur = nxt; s = ns;
                }
                return keys;
            }
            for (int i = 0; i < segs.Count; i++)
            {
                if (used[i]) continue;
                var fwd = Walk(i, segs[i].a);
                var back = new List<long>();
                foreach (int q in adj[segs[i].a]) if (!used[q]) { back = Walk(q, segs[i].a); break; }
                var keys = new List<long>();
                for (int k = back.Count - 1; k >= 0; k--) keys.Add(back[k]);
                keys.Add(segs[i].a);
                keys.AddRange(fwd);
                if (keys.Count < 3) continue;
                var pl = new List<(double, double)>();
                foreach (long k in keys) pl.Add(pos[k]);
                o.Add(pl);
            }
            return o;
        }
    }
}
