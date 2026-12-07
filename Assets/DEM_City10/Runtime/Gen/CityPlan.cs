// Diva Ex Machina - 10 m 積木城市：城市規劃圖（C# 版，2026-11-22）。
// 對應 Python：city_plan.py 的 plan()（v4，建築 ×2）。差別：
//   - 蓋建築的範圍不再從截圖的紅框來，而是「選定的地形範圍裡有地形的格子」（可以再加一個地面高度上限）。
//   - 貝努鳥號路線不再從截圖的綠線來，而是場景裡的航線（ShipRouteGraph 的每一條邊）。
//   - 亂數用 City10 的 Rng（PCG32），所以跟 Python 版同一個種子長得不一樣，規則一樣。
//   - 方格街道用「整張地圖的格子座標」對齊（gx0, gy0），相鄰兩個範圍分開規劃，街道一樣接得起來。
// 陣列一律 [y * nx + x]，y = 0 是南邊（跟 City10Baker.ReadHeightMap、Unity 的 Texture2D 一樣）。
// 這一層不用 UnityEngine，可以在 Unity 外面用 .NET 編譯測試。
using System;
using System.Collections.Generic;

namespace DivaExMachina.City10
{
    public sealed class CityPlanResult
    {
        public int Nx, Ny;
        public byte[] Height;       // 建築高度（× 2 m），0 = 空地
        public byte[] Kind;         // 預覽用：1 工廠 2 大廈 3 低矮 4 聚落 5 地標
        public bool[] Roads;        // 路面
        public bool[] Inside;       // 可以蓋的範圍
        public bool[] Corridor;     // 貝努鳥號走廊
        public bool[] Streets;
        public bool[] Clear;        // 地標保留地
        public int Buildings;       // 放了幾塊地
        public RoadNet Net;         // 街道網（向量，公尺）：3D 道路用
        public StreetNet.Stats NetStats;
    }

    public static class CityPlan
    {
        public const int CORR = 25;          // 走廊半寬（格）= 250 m
        public const int EDGE = 3;           // 走廊邊的路沿 30 m
        public const int STREET = 3;         // 街道寬 30 m
        public const int SC = 2;             // 建築放大倍數（v4）
        public const float CLIFF = 1.5f;     // 30 m 範圍內高低差超過這個就算斷崖或坡（公尺）
        public const int CLIFF_GAP = 2;      // 斷崖兩側各留 20 m 不蓋
        public const float ROAD_CLIFF = 2.5f; // 路：30 m 範圍內高低差超過這個才切斷（約 12% 的坡）。建築的 1.5 m 太嚴，緩坡上的街道也被切成一段一段（2026-11-22）
        public const double SETBACK = 3.0;   // 建築格離路面格至少多遠（格）
        public const float FLAT = 1.0f;      // 一棟建築佔地內的地形高低差上限（公尺）
        const int EDGE_LOW = 12 * SC;        // 離可蓋範圍邊緣 120 m（× SC）以內：只放低矮倉庫、哨站
        const int EDGE_MID = 30 * SC;        // 到 600 m：不放大廈，高度上限 60 m（× SC）
        const int EDGE_MID_CAP = 30 * SC;

        /// <param name="terrain">每格中心的地形高度（公尺），沒有地形 = NaN</param>
        /// <param name="route">貝努鳥號路線的線段（格子座標，(x0, y0, x1, y1)），可以是空的</param>
        /// <param name="gx0">這個範圍西南角在整張地圖的格子座標（方格街道對齊用）</param>
        /// <param name="maxGround">地面高於這個（公尺）就不蓋；NaN = 不限制</param>
        /// <param name="allow">範圍框：true 的格子才可以蓋（null = 全部）</param>
        /// <param name="reserves">地標保留地：ring = 地標外圍環路的中線（格子座標，x0, y0, x1, y1…，閉合），margin = 環路外再清空幾格。
        ///   環路以內和環路外 margin 格不蓋、不鋪城市街道；環路畫進路面；外面被切斷的街道往地標中心方向接到環路（T 字路口）</param>
        public static CityPlanResult Plan(int nx, int ny, float[] terrain, IList<(double x0, double y0, double x1, double y1)> route,
                                          int seed, int gx0 = 0, int gy0 = 0, float maxGround = float.NaN, bool[] allow = null,
                                          IList<(double[] ring, double margin)> reserves = null)
        {
            int n = nx * ny;
            var rng = new Rng(seed).Fork("city_plan");
            var T = terrain;
            bool[] inside = new bool[n];
            for (int i = 0; i < n; i++)
                inside[i] = !float.IsNaN(T[i]) && (float.IsNaN(maxGround) || T[i] <= maxGround) && (allow == null || allow[i]);
            var insideEdge = (bool[])inside.Clone();                                        // 邊緣壓低只看範圍框和走廊，不看地標保留地
            var clear = new bool[n];
            var ringD = new double[n];                                                       // 到地標環路中線的距離（格）
            for (int i = 0; i < n; i++) ringD[i] = 1e9;
            var resv = new List<(double[] ring, double margin, double cx, double cy, int x0, int y0, int x1, int y1)>();
            if (reserves != null)
                foreach (var rv in reserves)
                {
                    var R = rv.ring;
                    int m = R.Length / 2;
                    double cx = 0, cy = 0, minx = 1e9, miny = 1e9, maxx = -1e9, maxy = -1e9;
                    for (int k = 0; k < m; k++)
                    {
                        cx += R[2 * k] / m; cy += R[2 * k + 1] / m;
                        minx = Math.Min(minx, R[2 * k]); maxx = Math.Max(maxx, R[2 * k]); miny = Math.Min(miny, R[2 * k + 1]); maxy = Math.Max(maxy, R[2 * k + 1]);
                    }
                    int pad = (int)Math.Ceiling(rv.margin) + 6;
                    int bx0 = Math.Max(0, (int)minx - pad), by0 = Math.Max(0, (int)miny - pad), bx1 = Math.Min(nx, (int)maxx + pad + 1), by1 = Math.Min(ny, (int)maxy + pad + 1);
                    resv.Add((R, rv.margin, cx, cy, bx0, by0, bx1, by1));
                    for (int y = by0; y < by1; y++)
                        for (int x = bx0; x < bx1; x++)
                        {
                            double px = x + 0.5, py = y + 0.5, dmin = 1e9;
                            bool inPoly = false;
                            for (int k = 0, l = m - 1; k < m; l = k++)
                            {
                                double ax = R[2 * l], ay = R[2 * l + 1], bx = R[2 * k], by = R[2 * k + 1];
                                if ((by > py) != (ay > py) && px < (ax - bx) * (py - by) / (ay - by) + bx) inPoly = !inPoly;
                                double dx = bx - ax, dy = by - ay, L2 = dx * dx + dy * dy;
                                double t = L2 < 1e-9 ? 0 : Math.Max(0, Math.Min(1, ((px - ax) * dx + (py - ay) * dy) / L2));
                                double qx = ax + t * dx - px, qy = ay + t * dy - py;
                                dmin = Math.Min(dmin, Math.Sqrt(qx * qx + qy * qy));
                            }
                            int i = y * nx + x;
                            ringD[i] = Math.Min(ringD[i], dmin);
                            if (inPoly || dmin < 1 + rv.margin) { clear[i] = true; inside[i] = false; }
                        }
                }

            // ---- 路線場：每格到路線中心線的距離 d、最近點的弧長 s
            var d = new double[n];
            for (int i = 0; i < n; i++) d[i] = 1e9;
            double acc = 0;
            foreach (var seg in route)
            {
                double dx = seg.x1 - seg.x0, dy = seg.y1 - seg.y0, L2 = dx * dx + dy * dy;
                if (L2 < 1e-9) continue;
                double L = Math.Sqrt(L2);
                // 只算線段附近（near 的範圍 + 一點）的格子，遠的格子不會用到 d 的精確值
                double pad = 90 * SC + 5;
                int xa = Math.Max(0, (int)Math.Floor(Math.Min(seg.x0, seg.x1) - pad)), xb = Math.Min(nx - 1, (int)Math.Ceiling(Math.Max(seg.x0, seg.x1) + pad));
                int ya = Math.Max(0, (int)Math.Floor(Math.Min(seg.y0, seg.y1) - pad)), yb = Math.Min(ny - 1, (int)Math.Ceiling(Math.Max(seg.y0, seg.y1) + pad));
                for (int y = ya; y <= yb; y++)
                    for (int x = xa; x <= xb; x++)
                    {
                        double t = ((x - seg.x0) * dx + (y - seg.y0) * dy) / L2;
                        t = t < 0 ? 0 : t > 1 ? 1 : t;
                        double px = seg.x0 + t * dx, py = seg.y0 + t * dy;
                        double dd_ = Math.Sqrt((x - px) * (x - px) + (y - py) * (y - py));
                        int i = y * nx + x;
                        if (dd_ < d[i]) d[i] = dd_;
                    }
                acc += L;
            }

            bool[] corridor = new bool[n];
            for (int i = 0; i < n; i++) corridor[i] = d[i] < CORR;

            // ---- 地形：斷崖、斜坡兩側不蓋，路不跨斷崖
            bool[] cliff = new bool[n], roadCliff = new bool[n];
            for (int y = 0; y < ny; y++)
                for (int x = 0; x < nx; x++)
                {
                    int i = y * nx + x;
                    if (float.IsNaN(T[i])) { cliff[i] = true; continue; }
                    float lo = float.MaxValue, hi = float.MinValue;
                    for (int j = -1; j <= 1; j++)
                        for (int k = -1; k <= 1; k++)
                        {
                            int xx = Math.Min(nx - 1, Math.Max(0, x + k)), yy = Math.Min(ny - 1, Math.Max(0, y + j));
                            float v = T[yy * nx + xx];
                            if (float.IsNaN(v)) v = -1e4f;
                            lo = Math.Min(lo, v); hi = Math.Max(hi, v);
                        }
                    cliff[i] = hi - lo > CLIFF;
                    roadCliff[i] = hi - lo > ROAD_CLIFF;
                }
            bool[] cliffGap = Dilate(cliff, nx, ny, CLIFF_GAP), cliff1 = Dilate(roadCliff, nx, ny, 1);

            // ---- 街道網（向量，StreetNet；2026-11-22 第三版）。先排路，再把路畫進格子給建築用；3D 道路用同一份向量
            var why = new byte[n];                                                            // 0 = 可以鋪路；1 斷崖；2 範圍外；3 地標保留地
            for (int i = 0; i < n; i++) why[i] = clear[i] ? (byte)3 : !insideEdge[i] ? (byte)2 : cliff1[i] ? (byte)1 : (byte)0;
            var centers = new List<(double, double)>();
            foreach (var rv in resv) centers.Add((rv.cx, rv.cy));
            var net = StreetNet.Build(nx, ny, gx0, gy0, d, route, why, ringD, centers, CORR, EDGE, 90 * SC, 22 * SC, 15 * SC, 32 * SC, 30 * SC, T, out var nst);
            var roads = StreetNet.Rasterize(net, nx, ny);
            for (int i = 0; i < n; i++) if (clear[i] && ringD[i] < 1.5) roads[i] = true;      // 地標的外圍環路（預覽、建築避開用；3D 是基底自己的路）
            var notRoad = new bool[n];
            for (int i = 0; i < n; i++) notRoad[i] = !roads[i];
            var dRoad = Edt(notRoad, nx, ny);                                                 // 每格到最近路面格的距離（格）
            // 建築離路面至少 3 格（格子中心）：路緣和建築之間約 20 m（Jin 2026-11-22：路貼著建築太近，有時直接穿過去）。
            // 格構塔、天橋只放在建築旁邊兩格以內，這樣也不會落在路上

            bool[] blocks = new bool[n], insideNoCorr = new bool[n];
            for (int i = 0; i < n; i++)
            {
                blocks[i] = inside[i] && !corridor[i] && dRoad[i] > SETBACK;
                insideNoCorr[i] = insideEdge[i] && !corridor[i];
            }
            double[] de = Edt(insideNoCorr, nx, ny);                                          // 離可蓋範圍邊緣多遠（格）
            for (int i = 0; i < n; i++) if (cliffGap[i]) blocks[i] = false;
            blocks = Dilate(Erode(blocks, nx, ny, 1), nx, ny, 1);                             // 開運算：去掉細碎的邊

            // ---- 聚落：可蓋範圍往內縮 400 m 之後，離路線最遠的地方
            bool[] deep = Erode(inside, nx, ny, 40);
            int sIdx = -1;
            double best = -1;
            bool hasRoute = false;
            for (int i = 0; i < n; i++) if (d[i] < 1e8) { hasRoute = true; break; }
            for (int i = 0; i < n; i++)
            {
                if (!deep[i]) continue;
                double v = hasRoute ? d[i] : 0;
                if (v > best) { best = v; sIdx = i; }
            }
            if (!hasRoute) sIdx = (ny / 2) * nx + nx / 2;                                     // 沒有路線：聚落放中間
            int sx = sIdx >= 0 ? sIdx % nx : -10000, sy = sIdx >= 0 ? sIdx / nx : -10000;

            var hm = new byte[n];
            var kind = new byte[n];
            var lab = Label(blocks, nx, ny, out int nLab);
            var boxes = new int[nLab + 1, 4];                                                  // y0, x0, y1, x1（半開）
            for (int l = 1; l <= nLab; l++) { boxes[l, 0] = int.MaxValue; boxes[l, 1] = int.MaxValue; boxes[l, 2] = -1; boxes[l, 3] = -1; }
            for (int y = 0; y < ny; y++)
                for (int x = 0; x < nx; x++)
                {
                    int l = lab[y * nx + x];
                    if (l == 0) continue;
                    boxes[l, 0] = Math.Min(boxes[l, 0], y); boxes[l, 1] = Math.Min(boxes[l, 1], x);
                    boxes[l, 2] = Math.Max(boxes[l, 2], y + 1); boxes[l, 3] = Math.Max(boxes[l, 3], x + 1);
                }

            bool Fits(int y0, int x0, int y1, int x1, int lid)
            {
                if (y1 - y0 < 2 || x1 - x0 < 2) return false;
                float lo = float.MaxValue, hi = float.MinValue;
                for (int y = y0; y < y1; y++)
                    for (int x = x0; x < x1; x++)
                    {
                        int i = y * nx + x;
                        if (lab[i] != lid) return false;
                        lo = Math.Min(lo, T[i]); hi = Math.Max(hi, T[i]);
                    }
                return hi - lo <= FLAT;
            }

            int[] Shrink(int y0, int x0, int y1, int x1, int lid)
            {
                for (int it = 0; it < 24 * SC; it++)
                {
                    if (Fits(y0, x0, y1, x1, lid)) return new[] { y0, x0, y1, x1 };
                    double bTop = 0, bRight = 0, bBot = 0, bLeft = 0;
                    for (int x = x0; x < x1; x++) { bTop += lab[y0 * nx + x] != lid ? 1 : 0; bBot += lab[(y1 - 1) * nx + x] != lid ? 1 : 0; }
                    for (int y = y0; y < y1; y++) { bLeft += lab[y * nx + x0] != lid ? 1 : 0; bRight += lab[y * nx + x1 - 1] != lid ? 1 : 0; }
                    bTop /= x1 - x0; bBot /= x1 - x0; bLeft /= y1 - y0; bRight /= y1 - y0;
                    double m = Math.Max(Math.Max(bTop, bRight), Math.Max(bBot, bLeft));
                    if (bTop == m) y0++;
                    else if (bRight == m) x1--;
                    else if (bBot == m) y1--;
                    else x0++;
                    if (y1 - y0 < 2 || x1 - x0 < 2) return null;
                }
                return Fits(y0, x0, y1, x1, lid) ? new[] { y0, x0, y1, x1 } : null;
            }

            int Integers(int lo, int hi) { return rng.Range(lo, hi - 1); }                    // numpy integers(lo, hi)：[lo, hi)

            void Split(int y0, int x0, int y1, int x1, int lo, int hi, List<int[]> outp)
            {
                int h = y1 - y0, w = x1 - x0;
                if (h <= hi && w <= hi) { outp.Add(new[] { y0, x0, y1, x1 }); return; }
                if (w >= h)
                {
                    int c = w > 2 * lo ? x0 + Integers(lo, Math.Max(lo + 1, Math.Min(hi, w - lo) + 1)) : x0 + w / 2;
                    Split(y0, x0, y1, c, lo, hi, outp); Split(y0, c, y1, x1, lo, hi, outp);
                }
                else
                {
                    int c = h > 2 * lo ? y0 + Integers(lo, Math.Max(lo + 1, Math.Min(hi, h - lo) + 1)) : y0 + h / 2;
                    Split(y0, x0, c, x1, lo, hi, outp); Split(c, x0, y1, x1, lo, hi, outp);
                }
            }

            int cap = 255, placed = 0;
            void Put(int y0, int x0, int y1, int x1, int v, int k)
            {
                if (k != 5) v *= SC;                                                       // 高度 × SC（地標另外給）
                byte hv = (byte)Math.Min(Math.Min(v, cap), 255);
                for (int y = y0; y < y1; y++)
                    for (int x = x0; x < x1; x++) { hm[y * nx + x] = hv; kind[y * nx + x] = (byte)k; }
                placed++;
            }

            var towersNear = new List<(double y, double x)>();
            for (int lid = 1; lid <= nLab; lid++)
            {
                if (boxes[lid, 2] < 0) continue;
                int by0 = boxes[lid, 0], bx0 = boxes[lid, 1], by1 = boxes[lid, 2], bx1 = boxes[lid, 3];
                int cy = (by0 + by1) / 2, cx = (bx0 + bx1) / 2;
                double dist = d[Math.Min(cy, ny - 1) * nx + Math.Min(cx, nx - 1)];
                bool settle = Math.Sqrt((cx - sx) * (double)(cx - sx) + (cy - sy) * (double)(cy - sy)) < 60;
                char band = settle ? 'S' : dist < 28 + 67 * SC ? 'A' : dist < 28 + 122 * SC ? 'B' : 'C';
                int lo = band == 'A' ? 12 * SC : band == 'B' ? 9 * SC : band == 'C' ? 7 * SC : 6 * SC;
                int hi = band == 'A' ? 22 * SC : band == 'B' ? 15 * SC : band == 'C' ? 13 * SC : 9 * SC;
                var lots = new List<int[]>();
                Split(by0, bx0, by1, bx1, lo, hi, lots);
                foreach (var lot in lots)
                {
                    var r = Shrink(lot[0] + 1, lot[1] + 1, lot[2] - 1, lot[3] - 1, lid);       // 地和地之間 20 m 巷子
                    if (r == null) continue;
                    int y0 = r[0], x0 = r[1], y1 = r[2], x1 = r[3];
                    int h = y1 - y0, w = x1 - x0;
                    double u = rng.Unit();
                    double deL = double.MaxValue;                                              // 這塊地離邊緣最近的一格
                    for (int y = y0; y < y1; y++) for (int x = x0; x < x1; x++) deL = Math.Min(deL, de[y * nx + x]);
                    cap = deL >= EDGE_MID ? 255 : EDGE_MID_CAP;
                    bool tallOk = deL >= EDGE_MID;
                    if (band != 'S' && deL < EDGE_LOW)                                         // 邊緣：低矮倉庫、哨站、堆貨場
                    {
                        if (u < 0.35 || Math.Min(h, w) < 2 * SC) continue;
                        Put(y0, x0, y1, x1, Integers(1, 4) * 5, 3);
                        continue;
                    }
                    if (band == 'S')
                    {
                        if (u < 0.12 || Math.Min(h, w) < 3 * SC) continue;
                        if (u < 0.25 && Math.Min(h, w) >= 5 * SC) { Put(y0, x0, y1, x1, Integers(10, 15) * 5, 2); continue; }   // 100～140 m
                        int sw = Math.Min(w, Integers(3, 5) * SC);                               // 板式住宅：細長的一排
                        if (h >= w)
                        {
                            Put(y0, x0, y1, x0 + sw, Integers(4, 9) * 5, 4);
                            if (w - sw >= 5 * SC) Put(y0, x1 - sw, y1, x1, Integers(4, 9) * 5, 4);
                        }
                        else
                        {
                            int sh = Math.Min(h, Integers(3, 5) * SC);
                            Put(y0, x0, y0 + sh, x1, Integers(4, 9) * 5, 4);
                            if (h - sh >= 5 * SC) Put(y1 - sh, x0, y1, x1, Integers(4, 9) * 5, 4);
                        }
                        continue;
                    }
                    if (band == 'A')
                    {
                        int sq = Math.Min(h, w);
                        if (u < 0.12) continue;                                                // 整備場
                        double my = (y0 + y1) / 2.0, mx = (x0 + x1) / 2.0;
                        bool farFromTowers = true;
                        foreach (var t in towersNear) if (Math.Sqrt((t.x - mx) * (t.x - mx) + (t.y - my) * (t.y - my)) <= 90 * SC) farFromTowers = false;
                        if (u < 0.24 && tallOk && sq >= 8 * SC && farFromTowers)
                        {
                            int s_ = (sq >= 12 * SC ? 12 : sq >= 10 * SC ? 10 : 8) * SC;          // 地標：正方形通天大廈
                            int oy = y0 + (h - s_) / 2, ox = x0 + (w - s_) / 2;
                            Put(oy, ox, oy + s_, ox + s_, Integers(38, 51) * 5, 5);              // 380～500 m
                            towersNear.Add((my, mx));
                            continue;
                        }
                        if (u < 0.36 && tallOk && sq >= 6 * SC) { Put(y0, x0, y1, x1 - Math.Min(w / 3, 4 * SC), Integers(11, 19) * 5, 2); continue; }
                        if (h * w >= 60 * SC * SC)                                             // 巨型工廠：主體 + 附屬量體
                        {
                            int mainV = Integers(7, 10) * 5;
                            if (w >= h)
                            {
                                int mw = Math.Max(8 * SC, (int)(w * (0.55 + 0.25 * rng.Unit())));
                                Put(y0, x0, y1, x0 + mw, mainV, 1);
                                if (w - mw >= 3 * SC) Put(y0 + (rng.Unit() < 0.5 ? 0 : h / 3), x0 + mw, y1, x1, Integers(3, 6) * 5, 1);
                            }
                            else
                            {
                                int mh = Math.Max(8 * SC, (int)(h * (0.55 + 0.25 * rng.Unit())));
                                Put(y0, x0, y0 + mh, x1, mainV, 1);
                                if (h - mh >= 3 * SC) Put(y0 + mh, x0, y1, x1 - (rng.Unit() < 0.5 ? 0 : w / 3), Integers(3, 6) * 5, 1);
                            }
                            continue;
                        }
                        Put(y0, x0, y1, x1, Integers(4, 8) * 5, 1);
                        continue;
                    }
                    if (band == 'B')
                    {
                        if (u < 0.30) continue;
                        if (u < 0.50 && tallOk && Math.Min(h, w) >= 5 * SC) Put(y0, x0, y1, x1, Integers(10, 17) * 5, 2);   // 中層大廈
                        else if (h * w >= 50 * SC * SC) Put(y0, x0, y1, x1, Integers(5, 9) * 5, 1);
                        else Put(y0, x0, y1, x1, Integers(3, 6) * 5, 3);
                        continue;
                    }
                    if (u < 0.62) continue;                                                    // C 帶：大部分留空
                    if (h * w >= 50 * SC * SC && u < 0.8) Put(y0, x0, y1, x1, Integers(4, 7) * 5, 1);
                    else Put(y0, x0, y1, x1, Integers(2, 5) * 5, 3);
                }
            }
            for (int i = 0; i < n; i++) if (roads[i]) { hm[i] = 0; kind[i] = 0; }            // 保險：路面上不蓋

            return new CityPlanResult
            {
                Nx = nx, Ny = ny, Height = hm, Kind = kind, Roads = roads, Inside = inside, Corridor = corridor,
                Streets = roads, Buildings = placed, Clear = clear, Net = net, NetStats = nst,
            };
        }

        static double Mod(double a, double b) { double r = a % b; return r < 0 ? r + b : r; }

        // ---------------------------------------------------------------- 影像運算（對應 scipy.ndimage，十字形結構元素）

        /// <summary>曼哈頓距離 ≤ it 的格子（binary_dilation，十字形、重複 it 次）。</summary>
        public static bool[] Dilate(bool[] m, int nx, int ny, int it)
        {
            var dist = CityBlock(m, nx, ny, true);
            var o = new bool[m.Length];
            for (int i = 0; i < m.Length; i++) o[i] = dist[i] <= it;
            return o;
        }

        /// <summary>binary_erosion（十字形、重複 it 次；範圍外當成 false）。</summary>
        public static bool[] Erode(bool[] m, int nx, int ny, int it)
        {
            var inv = new bool[m.Length];
            for (int i = 0; i < m.Length; i++) inv[i] = !m[i];
            var dist = CityBlock(inv, nx, ny, false);                                          // 範圍外算 false → 邊上也會被侵蝕
            var o = new bool[m.Length];
            for (int i = 0; i < m.Length; i++) o[i] = m[i] && dist[i] > it;
            return o;
        }

        /// <summary>每格到最近 seed 格的曼哈頓距離。borderIsFar = false 時範圍外也算 seed。</summary>
        static int[] CityBlock(bool[] seed, int nx, int ny, bool borderIsFar)
        {
            const int INF = 1 << 28;
            var d = new int[seed.Length];
            for (int y = 0; y < ny; y++)
                for (int x = 0; x < nx; x++)
                {
                    int i = y * nx + x;
                    int v = seed[i] ? 0 : INF;
                    if (!borderIsFar && (x == 0 || y == 0 || x == nx - 1 || y == ny - 1) && v > 1) v = 1;
                    if (x > 0) v = Math.Min(v, d[i - 1] + 1);
                    if (y > 0) v = Math.Min(v, d[i - nx] + 1);
                    d[i] = v;
                }
            for (int y = ny - 1; y >= 0; y--)
                for (int x = nx - 1; x >= 0; x--)
                {
                    int i = y * nx + x;
                    int v = d[i];
                    if (x < nx - 1) v = Math.Min(v, d[i + 1] + 1);
                    if (y < ny - 1) v = Math.Min(v, d[i + nx] + 1);
                    d[i] = v;
                }
            return d;
        }

        /// <summary>distance_transform_edt：每個 true 格到最近 false 格的歐氏距離（範圍外不算 false）。</summary>
        public static double[] Edt(bool[] m, int nx, int ny)
        {
            const double INF = 1e20;
            var f = new double[Math.Max(nx, ny)];
            var g = new double[m.Length];
            var dt = new double[Math.Max(nx, ny)];
            var v = new int[Math.Max(nx, ny)];
            var z = new double[Math.Max(nx, ny) + 1];
            for (int x = 0; x < nx; x++)                                                     // 先沿 y
            {
                for (int y = 0; y < ny; y++) f[y] = m[y * nx + x] ? INF : 0;
                Edt1(f, ny, dt, v, z);
                for (int y = 0; y < ny; y++) g[y * nx + x] = dt[y];
            }
            var o = new double[m.Length];
            for (int y = 0; y < ny; y++)                                                     // 再沿 x
            {
                for (int x = 0; x < nx; x++) f[x] = g[y * nx + x];
                Edt1(f, nx, dt, v, z);
                for (int x = 0; x < nx; x++) o[y * nx + x] = Math.Sqrt(dt[x]);
            }
            return o;
        }

        static void Edt1(double[] f, int n, double[] d, int[] v, double[] z)                // Felzenszwalb–Huttenlocher
        {
            int k = 0;
            v[0] = 0; z[0] = double.NegativeInfinity; z[1] = double.PositiveInfinity;
            for (int q = 1; q < n; q++)
            {
                double s = ((f[q] + (double)q * q) - (f[v[k]] + (double)v[k] * v[k])) / (2.0 * q - 2.0 * v[k]);
                while (s <= z[k])
                {
                    k--;
                    s = ((f[q] + (double)q * q) - (f[v[k]] + (double)v[k] * v[k])) / (2.0 * q - 2.0 * v[k]);
                }
                k++;
                v[k] = q; z[k] = s; z[k + 1] = double.PositiveInfinity;
            }
            k = 0;
            for (int q = 0; q < n; q++)
            {
                while (z[k + 1] < q) k++;
                double dq = q - v[k];
                d[q] = dq * dq + f[v[k]];
            }
        }

        /// <summary>nd.label（十字形連通）：回傳每格的編號（0 = 背景）。</summary>
        public static int[] Label(bool[] m, int nx, int ny, out int count)
        {
            var lab = new int[m.Length];
            count = 0;
            var stack = new Stack<int>();
            for (int i0 = 0; i0 < m.Length; i0++)
            {
                if (!m[i0] || lab[i0] != 0) continue;
                count++;
                lab[i0] = count;
                stack.Push(i0);
                while (stack.Count > 0)
                {
                    int i = stack.Pop(), x = i % nx, y = i / nx;
                    if (x > 0 && m[i - 1] && lab[i - 1] == 0) { lab[i - 1] = count; stack.Push(i - 1); }
                    if (x < nx - 1 && m[i + 1] && lab[i + 1] == 0) { lab[i + 1] = count; stack.Push(i + 1); }
                    if (y > 0 && m[i - nx] && lab[i - nx] == 0) { lab[i - nx] = count; stack.Push(i - nx); }
                    if (y < ny - 1 && m[i + nx] && lab[i + nx] == 0) { lab[i + nx] = count; stack.Push(i + nx); }
                }
            }
            return lab;
        }
    }
}
