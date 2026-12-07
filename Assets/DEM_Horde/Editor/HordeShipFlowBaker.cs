using System.Collections.Generic;
using System.IO;
using DEM.Horde;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;

namespace DEM.Horde.Editor
{
    /// <summary>
    /// 船上的分層 flow field：把分身船的 NavMesh 三角形投影到船本地座標的格子上，每格記下落在上面的每一層高度
    /// （不同甲板疊在同一格），相鄰格高度差在 climb 以內才算連通，再從 Core 下方的甲板算距離場和方向。
    ///
    /// 讀場景裡 HordeShipFlowSource 的設定（分身船、Core、登船口、格子大小），結果寫進
    /// Assets/DEM_Horde/Baked/{場景}_ShipFlow.bytes 並指定回 HordeShipFlowSource.data。
    /// 船的 NavMesh 或 Core 位置改了要重烘。
    /// </summary>
    public static class HordeShipFlowBaker
    {
        private const float MergeHeight = 0.5f;     // 同一格兩個高度差這以內當成同一層（三角形邊界重疊）
        private const float BoxPadding = 20f;       // 船的模型範圍往外多抓多少（坡道會伸出船身）

        // 方向 0～7 的鄰格偏移（跟 HordeShipField.DirOffset 一致）
        internal static readonly Vector2Int[] Offsets =
        {
            new Vector2Int(1, 0), new Vector2Int(1, 1), new Vector2Int(0, 1), new Vector2Int(-1, 1),
            new Vector2Int(-1, 0), new Vector2Int(-1, -1), new Vector2Int(0, -1), new Vector2Int(1, -1),
        };

        [MenuItem("Tools/Diva Ex Machina/Horde/Bake Ship Flow (Open Scene)")]
        private static void BakeMenu() => Debug.Log(Bake());

        public static string Bake()
        {
            HordeShipFlowSource src = Object.FindAnyObjectByType<HordeShipFlowSource>(FindObjectsInactive.Include);
            if (src == null) return "[HordeShipFlowBaker] 場景裡沒有 HordeShipFlowSource";
            if (src.ghostRoot == null || src.shipRoot == null || src.core == null)
                return "[HordeShipFlowBaker] HordeShipFlowSource 的 shipRoot / ghostRoot / core 沒指定";

            float t0 = Time.realtimeSinceStartup;
            Transform ghost = src.ghostRoot, ship = src.shipRoot;
            float cell = src.cellSize;

            // ── 1. 船的範圍（真船碰撞體在本地座標的範圍，往外多抓一點） ──
            Bounds box = LocalBounds(ship);
            box.Expand(new Vector3(BoxPadding, BoxPadding, BoxPadding) * 2f);

            // ── 2. 分身船上的 NavMesh 三角形（換到本地座標） ──
            NavMeshTriangulation tri = NavMesh.CalculateTriangulation();
            var local = new Vector3[tri.vertices.Length];
            for (int i = 0; i < local.Length; i++) local[i] = ghost.InverseTransformPoint(tri.vertices[i]);

            var tris = new List<int>();
            Vector2 min = Vector2.positiveInfinity, max = Vector2.negativeInfinity;
            for (int i = 0; i < tri.indices.Length; i += 3)
            {
                Vector3 a = local[tri.indices[i]], b = local[tri.indices[i + 1]], c = local[tri.indices[i + 2]];
                if (!box.Contains(a) || !box.Contains(b) || !box.Contains(c)) continue;
                tris.Add(i);
                min = Vector2.Min(min, Vector2.Min(new Vector2(a.x, a.z), Vector2.Min(new Vector2(b.x, b.z), new Vector2(c.x, c.z))));
                max = Vector2.Max(max, Vector2.Max(new Vector2(a.x, a.z), Vector2.Max(new Vector2(b.x, b.z), new Vector2(c.x, c.z))));
            }
            if (tris.Count == 0) return "[HordeShipFlowBaker] 分身船範圍內找不到 NavMesh（分身船的 NavMesh 烘了嗎？）";

            Vector2 origin = new Vector2(Mathf.Floor(min.x / cell) * cell - cell, Mathf.Floor(min.y / cell) * cell - cell);
            int nx = Mathf.CeilToInt((max.x - origin.x) / cell) + 2;
            int nz = Mathf.CeilToInt((max.y - origin.y) / cell) + 2;
            int cols = nx * nz;

            // ── 3. 投影：格子中心落在三角形裡，就用三角形平面算高度 ──
            var samples = new List<(int col, float h)>(cols / 2);
            foreach (int i in tris)
            {
                Vector3 a = local[tri.indices[i]], b = local[tri.indices[i + 1]], c = local[tri.indices[i + 2]];
                int x0 = Mathf.Max(0, Mathf.FloorToInt((Mathf.Min(a.x, Mathf.Min(b.x, c.x)) - origin.x) / cell));
                int x1 = Mathf.Min(nx - 1, Mathf.FloorToInt((Mathf.Max(a.x, Mathf.Max(b.x, c.x)) - origin.x) / cell));
                int z0 = Mathf.Max(0, Mathf.FloorToInt((Mathf.Min(a.z, Mathf.Min(b.z, c.z)) - origin.y) / cell));
                int z1 = Mathf.Min(nz - 1, Mathf.FloorToInt((Mathf.Max(a.z, Mathf.Max(b.z, c.z)) - origin.y) / cell));
                for (int z = z0; z <= z1; z++)
                for (int x = x0; x <= x1; x++)
                {
                    float px = origin.x + (x + 0.5f) * cell, pz = origin.y + (z + 0.5f) * cell;
                    if (Barycentric(a, b, c, px, pz, out float h)) samples.Add((z * nx + x, h));
                }
            }

            // 同一格的高度排序、合併成層
            samples.Sort((p, q) => p.col != q.col ? p.col.CompareTo(q.col) : p.h.CompareTo(q.h));
            var colStart = new int[cols + 1];
            var heights = new List<float>(samples.Count);
            int si = 0;
            for (int col = 0; col < cols; col++)
            {
                colStart[col] = heights.Count;
                float last = float.NegativeInfinity;
                while (si < samples.Count && samples[si].col == col)
                {
                    float h = samples[si].h;
                    if (h - last > MergeHeight) { heights.Add(h); last = h; }
                    si++;
                }
            }
            colStart[cols] = heights.Count;
            int nodes = heights.Count;
            int maxLayers = 0;
            for (int col = 0; col < cols; col++) maxLayers = Mathf.Max(maxLayers, colStart[col + 1] - colStart[col]);

            // ── 4. 目標格：Core 周圍、Core 下方的甲板 ──
            Vector3 core = ship.InverseTransformPoint(src.core.position);
            var cost = new int[nodes];
            for (int i = 0; i < nodes; i++) cost[i] = int.MaxValue;
            var heap = new MinHeap(4096);
            int seeds = 0;
            int r = Mathf.CeilToInt(src.targetRadius / cell);
            Vector2Int cc = Cell(core.x, core.z, origin, cell);
            for (int dz = -r; dz <= r; dz++)
            for (int dx = -r; dx <= r; dx++)
            {
                int x = cc.x + dx, z = cc.y + dz;
                if (x < 0 || z < 0 || x >= nx || z >= nz) continue;
                float wx = origin.x + (x + 0.5f) * cell - core.x, wz = origin.y + (z + 0.5f) * cell - core.z;
                if (wx * wx + wz * wz > src.targetRadius * src.targetRadius) continue;
                int col = z * nx + x;
                for (int n = colStart[col]; n < colStart[col + 1]; n++)
                {
                    if (heights[n] > core.y + 2f || heights[n] < core.y - src.targetDepth) continue;
                    cost[n] = 0;
                    heap.Push(0, n);
                    seeds++;
                }
            }
            if (seeds == 0)
                return $"[HordeShipFlowBaker] Core（本地 {core:F1}）周圍 {src.targetRadius} m、下方 {src.targetDepth} m 內沒有甲板 NavMesh，調一下 targetRadius / targetDepth";

            // ── 5. 距離場（Dijkstra，8 方向，斜走不能切角） ──
            var colOf = new int[nodes];
            for (int col = 0; col < cols; col++)
                for (int n = colStart[col]; n < colStart[col + 1]; n++) colOf[n] = col;

            float climb = src.climb;
            while (heap.Count > 0)
            {
                heap.Pop(out int c0, out int node);
                if (c0 != cost[node]) continue;
                int col = colOf[node], x = col % nx, z = col / nx;
                float h = heights[node];
                for (int d = 0; d < 8; d++)
                {
                    int nn = Neighbor(x, z, d, h, nx, nz, colStart, heights, climb);
                    if (nn < 0) continue;
                    int nc = c0 + ((d & 1) != 0 ? 14 : 10);
                    if (nc < cost[nn]) { cost[nn] = nc; heap.Push(nc, nn); }
                }
            }

            // ── 6. 方向：往距離最小的連通鄰格 ──
            var dirs = new byte[nodes];
            int reachable = 0;
            for (int node = 0; node < nodes; node++)
            {
                dirs[node] = 255;
                if (cost[node] == int.MaxValue) continue;
                reachable++;
                if (cost[node] == 0) continue;
                int col = colOf[node], x = col % nx, z = col / nx;
                int best = cost[node];
                for (int d = 0; d < 8; d++)
                {
                    int nn = Neighbor(x, z, d, heights[node], nx, nz, colStart, heights, climb);
                    if (nn >= 0 && cost[nn] < best) { best = cost[nn]; dirs[node] = (byte)d; }
                }
            }

            // ── 7. 登船口：本地座標，順便檢查從那裡走不走得到 Core ──
            var docks = new List<Vector3>();
            string dockReport = "";
            if (src.docks != null)
                foreach (Transform t in src.docks)
                {
                    if (t == null) continue;
                    Vector3 d = ship.InverseTransformPoint(t.position);
                    docks.Add(d);
                    int n = NearestNode(d, origin, cell, nx, nz, colStart, heights, 3);
                    dockReport += n < 0 ? $" ({d.x:F0},{d.z:F0}):沒有 NavMesh" :
                                  cost[n] == int.MaxValue ? $" ({d.x:F0},{d.z:F0}):走不到 Core" :
                                  $" ({d.x:F0},{d.z:F0}):{cost[n] / 10f * cell:F0}m";
                }

            // ── 8. 寫檔 ──
            string dir = "Assets/DEM_Horde/Baked";
            if (!AssetDatabase.IsValidFolder(dir)) AssetDatabase.CreateFolder("Assets/DEM_Horde", "Baked");
            string scene = EditorSceneManager.GetActiveScene().name;
            string path = $"{dir}/{scene}_ShipFlow.bytes";
            using (var fs = new FileStream(path, FileMode.Create))
            using (var w = new BinaryWriter(fs))
            {
                w.Write(HordeShipFlowSource.Magic);
                w.Write(nx); w.Write(nz);
                w.Write(origin.x); w.Write(origin.y);
                w.Write(cell); w.Write(climb);
                w.Write(nodes); w.Write(docks.Count);
                foreach (Vector3 d in docks) { w.Write(d.x); w.Write(d.y); w.Write(d.z); }
                foreach (int s in colStart) w.Write(s);
                foreach (float h in heights) w.Write(h);
                w.Write(dirs);
                foreach (int c in cost) w.Write(c);
            }
            AssetDatabase.ImportAsset(path);

            TextAsset asset = AssetDatabase.LoadAssetAtPath<TextAsset>(path);
            if (src.data != asset)
            {
                Undo.RecordObject(src, "Assign Ship Flow");
                src.data = asset;
                EditorUtility.SetDirty(src);
                EditorSceneManager.MarkSceneDirty(src.gameObject.scene);
            }

            return $"[HordeShipFlowBaker] {tris.Count} 個三角形 → {path}：{nx}×{nz} 格、每格 {cell} m、{nodes} 個節點（每格最多 {maxLayers} 層），" +
                   $"目標格 {seeds} 個、走得到 Core 的 {reachable} 個（{100f * reachable / nodes:F0}%）；登船口到 Core 的距離:{dockReport}；" +
                   $"{new FileInfo(path).Length / 1024f / 1024f:F1} MB，花了 {(Time.realtimeSinceStartup - t0):F1} 秒";
        }

        /// <summary>鄰格 d 裡跟高度 h 連通的節點（高度差最小、在 climb 以內）；斜走時兩個直角鄰格也要連通（不能切角）。</summary>
        private static int Neighbor(int x, int z, int d, float h, int nx, int nz, int[] colStart, List<float> heights, float climb)
        {
            Vector2Int o = Offsets[d];
            int n = Layer(x + o.x, z + o.y, h, (d & 1) != 0 ? climb * 1.5f : climb, nx, nz, colStart, heights);
            if (n < 0 || (d & 1) == 0) return n;
            if (Layer(x + o.x, z, h, climb, nx, nz, colStart, heights) < 0) return -1;
            if (Layer(x, z + o.y, h, climb, nx, nz, colStart, heights) < 0) return -1;
            return n;
        }

        private static int Layer(int x, int z, float h, float tol, int nx, int nz, int[] colStart, List<float> heights)
        {
            if (x < 0 || z < 0 || x >= nx || z >= nz) return -1;
            int col = z * nx + x, best = -1;
            float bestD = tol;
            for (int n = colStart[col]; n < colStart[col + 1]; n++)
            {
                float d = Mathf.Abs(heights[n] - h);
                if (d <= bestD) { bestD = d; best = n; }
            }
            return best;
        }

        private static int NearestNode(Vector3 p, Vector2 origin, float cell, int nx, int nz, int[] colStart, List<float> heights, int radius)
        {
            Vector2Int c = Cell(p.x, p.z, origin, cell);
            int best = -1;
            float bestD = float.MaxValue;
            for (int dz = -radius; dz <= radius; dz++)
            for (int dx = -radius; dx <= radius; dx++)
            {
                int x = c.x + dx, z = c.y + dz;
                if (x < 0 || z < 0 || x >= nx || z >= nz) continue;
                int col = z * nx + x;
                for (int n = colStart[col]; n < colStart[col + 1]; n++)
                {
                    float d = Mathf.Abs(heights[n] - p.y) + (Mathf.Abs(dx) + Mathf.Abs(dz)) * cell;
                    if (d < bestD) { bestD = d; best = n; }
                }
            }
            return best;
        }

        private static Vector2Int Cell(float x, float z, Vector2 origin, float cell) =>
            new Vector2Int(Mathf.FloorToInt((x - origin.x) / cell), Mathf.FloorToInt((z - origin.y) / cell));

        /// <summary>點 (px, pz) 在三角形 abc 的 xz 投影裡就回傳 true，h = 三角形平面在那裡的高度。</summary>
        private static bool Barycentric(Vector3 a, Vector3 b, Vector3 c, float px, float pz, out float h)
        {
            h = 0f;
            float d = (b.z - c.z) * (a.x - c.x) + (c.x - b.x) * (a.z - c.z);
            if (Mathf.Abs(d) < 1e-6f) return false;
            float u = ((b.z - c.z) * (px - c.x) + (c.x - b.x) * (pz - c.z)) / d;
            float v = ((c.z - a.z) * (px - c.x) + (a.x - c.x) * (pz - c.z)) / d;
            float w = 1f - u - v;
            const float eps = -1e-4f;
            if (u < eps || v < eps || w < eps) return false;
            h = u * a.y + v * b.y + w * c.y;
            return true;
        }

        /// <summary>
        /// 真船所有實體碰撞體（非 trigger）的範圍，換到船的本地座標。
        /// 不用 Renderer：船底下掛了 4 km 的 Sphere 特效，會把附近地面的 NavMesh 也框進來。
        /// </summary>
        private static Bounds LocalBounds(Transform ship)
        {
            bool any = false;
            Bounds b = default;
            foreach (Collider c in ship.GetComponentsInChildren<Collider>(true))
            {
                if (c.isTrigger) continue;
                Bounds w = c.bounds;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = w.center + Vector3.Scale(w.extents, new Vector3((i & 1) != 0 ? 1 : -1, (i & 2) != 0 ? 1 : -1, (i & 4) != 0 ? 1 : -1));
                    Vector3 l = ship.InverseTransformPoint(corner);
                    if (!any) { b = new Bounds(l, Vector3.zero); any = true; }
                    else b.Encapsulate(l);
                }
            }
            return b;
        }

        private class MinHeap
        {
            private readonly List<(int cost, int node)> _a;
            public MinHeap(int capacity) { _a = new List<(int, int)>(capacity); }
            public int Count => _a.Count;

            public void Push(int cost, int node)
            {
                _a.Add((cost, node));
                int i = _a.Count - 1;
                while (i > 0)
                {
                    int p = (i - 1) >> 1;
                    if (_a[p].cost <= cost) break;
                    _a[i] = _a[p];
                    i = p;
                }
                _a[i] = (cost, node);
            }

            public void Pop(out int cost, out int node)
            {
                (cost, node) = _a[0];
                var last = _a[_a.Count - 1];
                _a.RemoveAt(_a.Count - 1);
                if (_a.Count == 0) return;
                int i = 0;
                while (true)
                {
                    int l = i * 2 + 1;
                    if (l >= _a.Count) break;
                    int r = l + 1 < _a.Count && _a[l + 1].cost < _a[l].cost ? l + 1 : l;
                    if (_a[r].cost >= last.cost) break;
                    _a[i] = _a[r];
                    i = r;
                }
                _a[i] = last;
            }
        }
    }
}
