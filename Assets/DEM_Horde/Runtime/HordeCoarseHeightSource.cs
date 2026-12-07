using UnityEngine;

namespace DEM.Horde
{
    /// <summary>
    /// 整張地圖的粗高度圖（編輯器裡用 Tools > Diva Ex Machina > Horde > Bake Coarse Heights 從場景的 Terrain 烘出來）。
    ///
    /// 遠處雜兵在移動視窗外（離玩家、船 256 m 以上）用它貼地。Test 的地形有 1088 塊、Terrainstreamer 會把 3~4 km 外的關掉，
    /// 執行時去讀 TerrainData 不實際，所以事先烘成一張每格 16 m 的圖。
    ///
    /// 檔案格式（little-endian）：
    ///   int32  魔術數字 0x31484348（"HCH1"）
    ///   int32  ResX, ResZ
    ///   float  OriginX, OriginZ（第 0 格的世界 xz）
    ///   float  Cell（公尺）
    ///   ResX × ResZ 個 half（ushort），索引 = z * ResX + x，世界高度
    /// </summary>
    public class HordeCoarseHeightSource : MonoBehaviour
    {
        public const int Magic = 0x31484348;

        [Tooltip("HordeCoarseHeightBaker 產生的 .bytes。")]
        public TextAsset data;

        private void Awake() => Publish();

        public void Publish()
        {
            if (data == null) { Debug.LogWarning("[Horde] 沒有指定粗高度圖，視窗外的雜兵不會貼地", this); return; }
            byte[] b = data.bytes;
            if (b.Length < 24 || System.BitConverter.ToInt32(b, 0) != Magic) { Debug.LogError("[Horde] 粗高度圖格式不對", this); return; }

            int rx = System.BitConverter.ToInt32(b, 4), rz = System.BitConverter.ToInt32(b, 8);
            float ox = System.BitConverter.ToSingle(b, 12), oz = System.BitConverter.ToSingle(b, 16);
            float cell = System.BitConverter.ToSingle(b, 20);
            int n = rx * rz;
            if (b.Length < 24 + n * 2) { Debug.LogError("[Horde] 粗高度圖長度不對", this); return; }

            var heights = new float[n];
            for (int i = 0; i < n; i++)
                heights[i] = Mathf.HalfToFloat(System.BitConverter.ToUInt16(b, 24 + i * 2));

            HordeBridge.CoarseHeights = heights;
            HordeBridge.CoarseRes = new Vector2Int(rx, rz);
            HordeBridge.CoarseOrigin = new Vector2(ox, oz);
            HordeBridge.CoarseCell = cell;
            HordeBridge.CoarseVersion++;
        }

        private void OnDestroy()
        {
            HordeBridge.CoarseHeights = null;
        }

        /// <summary>主執行緒用的雙線性取樣（HordeFlowWindow 拿來當 NavMesh 取樣的起始高度）。</summary>
        public static bool TrySample(float x, float z, out float height)
        {
            height = 0f;
            float[] h = HordeBridge.CoarseHeights;
            if (h == null) return false;
            Vector2Int res = HordeBridge.CoarseRes;
            float gx = (x - HordeBridge.CoarseOrigin.x) / HordeBridge.CoarseCell;
            float gz = (z - HordeBridge.CoarseOrigin.y) / HordeBridge.CoarseCell;
            if (gx < 0f || gz < 0f || gx > res.x - 1 || gz > res.y - 1) return false;
            int x0 = Mathf.Min((int)gx, res.x - 2), z0 = Mathf.Min((int)gz, res.y - 2);
            float fx = gx - x0, fz = gz - z0;
            int i = z0 * res.x + x0;
            height = Mathf.Lerp(Mathf.Lerp(h[i], h[i + 1], fx), Mathf.Lerp(h[i + res.x], h[i + res.x + 1], fx), fz);
            return true;
        }
    }
}
