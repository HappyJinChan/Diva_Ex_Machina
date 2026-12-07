using UnityEngine;

namespace DEM.Horde
{
    /// <summary>
    /// 掛在 Terrain 上。開場把高度圖換算成世界高度，交給 HordeBridge，雜兵用它貼地。
    /// 地形在執行中被修改的話，呼叫 Publish() 重新送一次。
    /// </summary>
    [RequireComponent(typeof(Terrain))]
    public class HordeTerrainSource : MonoBehaviour
    {
        private void Awake() => Publish();

        public void Publish()
        {
            Terrain terrain = GetComponent<Terrain>();
            TerrainData data = terrain.terrainData;
            int res = data.heightmapResolution;
            float[,] raw = data.GetHeights(0, 0, res, res); // [z, x]，0..1

            Vector3 pos = terrain.transform.position;
            Vector3 size = data.size;

            var heights = new float[res * res];
            for (int z = 0; z < res; z++)
            for (int x = 0; x < res; x++)
                heights[z * res + x] = raw[z, x] * size.y + pos.y;

            HordeBridge.Heights = heights;
            HordeBridge.HeightRes = res;
            HordeBridge.HeightOrigin = new Vector2(pos.x, pos.z);
            HordeBridge.HeightSize = new Vector2(size.x, size.z);
            HordeBridge.HeightVersion++;
        }

        private void OnDestroy()
        {
            HordeBridge.Heights = null;
        }
    }
}
