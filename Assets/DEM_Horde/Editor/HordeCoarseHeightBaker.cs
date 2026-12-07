using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DEM.Horde.Editor
{
    /// <summary>
    /// 把目前開著的場景烘成一張粗高度圖（.bytes），給 HordeCoarseHeightSource 用。
    /// 範圍取所有 Terrain 的外框。每個格點優先用 NavMesh 的高度（可走的模型，例如建築、平台也算在內），
    /// 附近沒有 NavMesh 才用 Terrain 的高度。NavMesh 是各格 NavMeshSurface 的資料，編輯模式也載入著。
    ///
    /// NavMesh 過時檢查：地形重新匯入但 NavMesh 沒重烘時，NavMesh 會浮在半空或埋在地下（2026-12 踩過：差 7～16 m）。
    /// 所以 NavMesh 跟 Terrain 差超過 StaleThreshold、而且那個高度上沒有任何碰撞體的格點，不採用 NavMesh 的高度，
    /// 數量多的話在 Console 警告「NavMesh 可能過時，先重烘」。
    /// 輸出：Assets/DEM_Horde/Baked/&lt;場景名&gt;_CoarseHeights.bytes。格式見 HordeCoarseHeightSource。
    /// 地形或 NavMesh 改過之後要重烘。
    /// </summary>
    public static class HordeCoarseHeightBaker
    {
        private const float Cell = 16f;
        private const float NavSearchRadius = 24f;   // 從 Terrain 高度往上下找 NavMesh 的範圍
        private const float StaleThreshold = 2f;     // NavMesh 跟 Terrain 差超過這個（公尺）就檢查那裡有沒有碰撞體

        [MenuItem("Tools/Diva Ex Machina/Horde/Bake Coarse Heights (Open Scene)")]
        private static void BakeMenu() => Debug.Log(Bake());

        public static string Bake()
        {
            Terrain[] terrains = Object.FindObjectsByType<Terrain>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            if (terrains.Length == 0) return "[HordeCoarseHeightBaker] 場景裡沒有 Terrain";

            float t0 = Time.realtimeSinceStartup;
            Vector2 min = Vector2.positiveInfinity, max = Vector2.negativeInfinity;
            foreach (Terrain t in terrains)
            {
                if (t.terrainData == null) continue;
                Vector3 p = t.transform.position, s = t.terrainData.size;
                min = Vector2.Min(min, new Vector2(p.x, p.z));
                max = Vector2.Max(max, new Vector2(p.x + s.x, p.z + s.z));
            }

            int rx = Mathf.CeilToInt((max.x - min.x) / Cell) + 1;
            int rz = Mathf.CeilToInt((max.y - min.y) / Cell) + 1;
            var heights = new float[rx * rz];
            for (int i = 0; i < heights.Length; i++) heights[i] = float.NaN;

            // 每塊地形負責自己範圍內的格點（相鄰兩塊共用的邊界格點取後寫的，邊界高度本來就一樣）
            int filled = 0;
            foreach (Terrain t in terrains)
            {
                TerrainData d = t.terrainData;
                if (d == null) continue;
                Vector3 p = t.transform.position, s = d.size;
                int x0 = Mathf.CeilToInt((p.x - min.x) / Cell), x1 = Mathf.FloorToInt((p.x + s.x - min.x) / Cell);
                int z0 = Mathf.CeilToInt((p.z - min.y) / Cell), z1 = Mathf.FloorToInt((p.z + s.z - min.y) / Cell);
                for (int z = Mathf.Max(0, z0); z <= Mathf.Min(rz - 1, z1); z++)
                for (int x = Mathf.Max(0, x0); x <= Mathf.Min(rx - 1, x1); x++)
                {
                    float wx = min.x + x * Cell, wz = min.y + z * Cell;
                    float u = Mathf.Clamp01((wx - p.x) / s.x), v = Mathf.Clamp01((wz - p.z) / s.z);
                    int idx = z * rx + x;
                    if (float.IsNaN(heights[idx])) filled++;
                    heights[idx] = d.GetInterpolatedHeight(u, v) + p.y;
                }
            }

            // NavMesh 優先：從 Terrain 高度（沒有地形的格點從 0）找最近的 NavMesh 點，水平偏離在一格以內才採用
            int nav = 0, stale = 0;
            Vector3 staleExample = Vector3.zero;
            for (int z = 0; z < rz; z++)
            {
                if ((z & 63) == 0 && EditorUtility.DisplayCancelableProgressBar("Horde 粗高度圖", $"NavMesh 取樣 {z}/{rz}", (float)z / rz))
                {
                    EditorUtility.ClearProgressBar();
                    return "[HordeCoarseHeightBaker] 取消了，沒有寫檔";
                }
                for (int x = 0; x < rx; x++)
                {
                    int i = z * rx + x;
                    float wx = min.x + x * Cell, wz = min.y + z * Cell;
                    float start = float.IsNaN(heights[i]) ? 0f : heights[i];
                    if (!UnityEngine.AI.NavMesh.SamplePosition(new Vector3(wx, start, wz), out UnityEngine.AI.NavMeshHit hit,
                                                               NavSearchRadius, UnityEngine.AI.NavMesh.AllAreas)) continue;
                    float dx = hit.position.x - wx, dz = hit.position.z - wz;
                    if (dx * dx + dz * dz > Cell * Cell) continue;

                    // NavMesh 跟地形差很多：那個高度上要有實際的碰撞體（建築、平台），沒有就是 NavMesh 過時
                    if (!float.IsNaN(heights[i]) && Mathf.Abs(hit.position.y - heights[i]) > StaleThreshold &&
                        !Physics.Raycast(hit.position + Vector3.up * 1.5f, Vector3.down, 3f, ~0, QueryTriggerInteraction.Ignore))
                    {
                        if (stale == 0) staleExample = hit.position;
                        stale++;
                        continue;
                    }
                    if (float.IsNaN(heights[i])) filled++;
                    heights[i] = hit.position.y;
                    nav++;
                }
            }
            EditorUtility.ClearProgressBar();

            string staleNote = "";
            if (stale > 0)
            {
                staleNote = $"，{stale} 格 NavMesh 跟地形對不上（沒採用）";
                if (stale > 100)
                    Debug.LogWarning($"[HordeCoarseHeightBaker] {stale} 格的 NavMesh 跟 Terrain 差超過 {StaleThreshold} m、" +
                                     $"那個高度上又沒有碰撞體（例如 {staleExample}）。NavMesh 可能過時了（地形重新匯入後沒重烘），" +
                                     "敵人的尋路也會跟著出錯。先用 NavMeshTileGrid 重烘 NavMesh，再重烘這張高度圖。");
            }

            // 什麼都沒有的格點（地圖邊緣的缺角）用最近的已知高度補，避免雜兵掉到 0 高度
            int holes = 0;
            for (int z = 0; z < rz; z++)
            {
                float last = float.NaN;
                for (int x = 0; x < rx; x++)
                {
                    int i = z * rx + x;
                    if (!float.IsNaN(heights[i])) last = heights[i];
                    else if (!float.IsNaN(last)) { heights[i] = last; holes++; }
                }
            }
            for (int i = 0; i < heights.Length; i++) if (float.IsNaN(heights[i])) { heights[i] = 0f; holes++; }

            string dir = "Assets/DEM_Horde/Baked";
            if (!AssetDatabase.IsValidFolder(dir)) AssetDatabase.CreateFolder("Assets/DEM_Horde", "Baked");
            string scene = EditorSceneManager.GetActiveScene().name;
            string path = $"{dir}/{scene}_CoarseHeights.bytes";
            using (var fs = new FileStream(path, FileMode.Create))
            using (var w = new BinaryWriter(fs))
            {
                w.Write(HordeCoarseHeightSource.Magic);
                w.Write(rx);
                w.Write(rz);
                w.Write(min.x);
                w.Write(min.y);
                w.Write(Cell);
                foreach (float h in heights) w.Write(Mathf.FloatToHalf(h));
            }
            AssetDatabase.ImportAsset(path);

            return $"[HordeCoarseHeightBaker] {terrains.Length} 塊地形 → {path}：{rx}×{rz} 格、每格 {Cell} m，" +
                   $"範圍 ({min.x:F0}, {min.y:F0}) ~ ({max.x:F0}, {max.y:F0})，{filled} 格有高度（其中 {nav} 格用 NavMesh{staleNote}）、補了 {holes} 格，" +
                   $"{new FileInfo(path).Length / 1024f / 1024f:F1} MB，花了 {(Time.realtimeSinceStartup - t0):F1} 秒";
        }
    }
}
