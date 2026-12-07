// Diva Ex Machina - 10 m 積木城市：城市道路烘焙（2026-11-22）。
// 讀規劃圖的街道網（Data/Plans/<名稱>_net.txt，StreetNet 排的向量）和地標保留地（_clear.png），用 CityRoads 做成貼著地形的路面網格，
// 每 1 km 一塊，放在 City10Region 底下的 CityRoads，資產存在 Baked/Roads/<名稱>/。
// 材質跟積木的路一樣（DEM_Road、DEM_LineW、DEM_LineY；側邊用 Floor），所以城市的路和玫瑰圖基底的路看起來是同一種。
// 斷崖坡道的鋼構用積木的 Steel、Rail。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;

namespace DivaExMachina.City10
{
    public static partial class City10Baker
    {
        public const string RoadsRootName = "CityRoads";
        public static string RoadsDir(string planName) => $"{BakedDir}/Roads/{SafeName(planName)}";

        public static void ClearRoads(City10Region r, string planName)
        {
            var old = r.transform.Find(RoadsRootName);
            if (old != null) UnityEngine.Object.DestroyImmediate(old.gameObject);
            string dir = RoadsDir(planName);
            if (AssetDatabase.IsValidFolder(dir)) AssetDatabase.DeleteAsset(dir);
        }

        static bool[] ReadMask(string path, out int w, out int h)
        {
            w = h = 0;
            if (!File.Exists(path)) return null;
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            if (!t.LoadImage(File.ReadAllBytes(path))) { UnityEngine.Object.DestroyImmediate(t); return null; }
            var px = t.GetPixels32();                                                      // 由下往上：第 0 列是南
            w = t.width; h = t.height;
            var m = new bool[px.Length];
            for (int i = 0; i < px.Length; i++) m[i] = px[i].r > 127;
            UnityEngine.Object.DestroyImmediate(t);
            return m;
        }

        /// <param name="terrainWorld">世界 (x, z) → 地形高度（世界 y），沒有地形回傳 NaN</param>
        /// <param name="landmarks">留地的地標底座（世界座標，y = 基底外圍環路的路面高度）</param>
        public static void BakeRoads(City10Region r, string planDir, string planName, Func<float, float, float> terrainWorld, IList<Vector3> landmarks)
        {
            if (r.kitJson == null) throw new Exception("還沒指定 DEM_Kit.json");
            var sw = Stopwatch.StartNew();
            var road = ReadMask($"{planDir}/{planName}_roads.png", out int nx, out int ny);
            string netPath = $"{planDir}/{planName}_net.txt";
            if (road == null || !File.Exists(netPath)) throw new Exception($"讀不到 {planDir}/{planName}_roads.png 或 _net.txt（街道網），先按「1. 產生規劃圖」");
            var net = RoadNet.Load(File.ReadAllText(netPath));
            var clear = ReadMask($"{planDir}/{planName}_clear.png", out int cw, out int ch);
            if (clear != null && (cw != nx || ch != ny)) clear = null;
            if (clear != null && landmarks.Count == 0) clear = null;
            var o = r.transform.position;
            float Ground(float x, float z) { float g = terrainWorld(o.x + x, o.z + z); return float.IsNaN(g) ? g : g - o.y; }
            float BaseY(float x, float z)
            {
                Vector3 best = landmarks[0];
                float bd = float.MaxValue;
                foreach (var l in landmarks)
                {
                    float d = (l.x - o.x - x) * (l.x - o.x - x) + (l.z - o.z - z) * (l.z - o.z - z);
                    if (d < bd) { bd = d; best = l; }
                }
                return best.y - o.y;
            }
            EditorUtility.DisplayProgressBar("城市道路", "路面、標線…", 0.2f);
            var chunks = CityRoads.Build(net, nx, ny, clear, Ground, BaseY, out var st);
            double tGen = sw.Elapsed.TotalSeconds;

            var kit = LoadKit(r.kitJson);
            var mats = CityRoads.Slots.Select(s => GetMaterial(kit, s, r.biome)).ToArray();
            ClearRoads(r, planName);
            string dir = RoadsDir(planName);
            EnsureFolder(dir);
            var root = new GameObject(RoadsRootName);
            Undo.RegisterCreatedObjectUndo(root, "城市道路");
            root.transform.SetParent(r.transform, false);
            int nCol = 0;
            try
            {
                AssetDatabase.StartAssetEditing();
                for (int k = 0; k < chunks.Count; k++)
                {
                    var c = chunks[k];
                    if (k % 4 == 0) EditorUtility.DisplayProgressBar("城市道路", $"存網格 {k} / {chunks.Count}", 0.3f + 0.7f * k / chunks.Count);
                    int nv = c.VertexCount;
                    if (nv == 0) continue;
                    var v = new Vector3[nv];
                    var uv = new Vector2[nv];
                    for (int i = 0; i < nv; i++)
                    {
                        v[i] = new Vector3(c.V[3 * i], c.V[3 * i + 1], c.V[3 * i + 2]);
                        uv[i] = new Vector2((v[i].x + c.Cx * CityRoads.CHUNK) / 10f, (v[i].z + c.Cz * CityRoads.CHUNK) / 10f);
                    }
                    var used = Enumerable.Range(0, c.Sub.Length).Where(s => c.Sub[s].Count > 0).ToList();
                    var mesh = new Mesh { name = $"Roads_{c.Cx}_{c.Cz}" };
                    if (nv > 65535) mesh.indexFormat = IndexFormat.UInt32;
                    mesh.vertices = v;
                    mesh.uv = uv;
                    mesh.subMeshCount = used.Count;
                    for (int s = 0; s < used.Count; s++) mesh.SetTriangles(c.Sub[used[s]], s);
                    mesh.RecalculateNormals();
                    mesh.RecalculateBounds();
                    AssetDatabase.CreateAsset(mesh, $"{dir}/{mesh.name}.asset");
                    var go = new GameObject(mesh.name);
                    go.transform.SetParent(root.transform, false);
                    go.transform.localPosition = new Vector3(c.Cx * CityRoads.CHUNK, 0, c.Cz * CityRoads.CHUNK);
                    go.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var mr = go.AddComponent<MeshRenderer>();
                    mr.sharedMaterials = used.Select(s => mats[s]).ToArray();
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                    if (r.colliders) { go.AddComponent<MeshCollider>().sharedMesh = mesh; nCol++; }
                    GameObjectUtility.SetStaticEditorFlags(go, Flags | StaticEditorFlags.BatchingStatic);
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
                AssetDatabase.SaveAssets();
                EditorUtility.ClearProgressBar();
            }
            Debug.Log($"[City10] 城市道路 {planName}：路段 {st.Paths}、斷崖坡道 {st.Ramps}（橋墩 {st.Piers}，鋼梁 {st.Girders} 跨、上承式桁架 {st.DeckTruss} 跨、下承式桁架 {st.Through} 跨）、圓弧轉角 {st.Arcs}；{st.Chunks} 塊（每塊 1 km），頂點 {st.Vertices:N0}、三角面 {st.Triangles:N0}；中線 {st.KmCenter:0.0} km、路口 {st.Junctions} 個；" +
                      $"碰撞體 {nCol}；{(clear != null ? "接地標 " + landmarks.Count + " 個" : "沒有地標保留地")}；計算 {tGen:0.0} 秒，全部 {sw.Elapsed.TotalSeconds:0.0} 秒 → {dir}");
        }
    }
}
