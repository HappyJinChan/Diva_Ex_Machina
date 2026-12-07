using UnityEngine;
using UnityEngine.AI;

namespace DEM.Horde
{
    /// <summary>
    /// 定義 flow field 的格子範圍（以這個物件為中心），開場時用 NavMesh 取樣出哪些格子可走。
    ///
    /// 原型版本是固定範圍。正式版要改成跟著玩家移動的視窗，或分塊（tile）載入，
    /// 才能涵蓋整個大地圖。
    /// </summary>
    public class HordeFlowFieldSource : MonoBehaviour
    {
        [Tooltip("一格的邊長（公尺）。")]
        [Min(0.25f)] public float cellSize = 2f;

        [Tooltip("格子數（x, z）。涵蓋範圍 = cellSize × gridSize。")]
        public Vector2Int gridSize = new Vector2Int(256, 256);

        [Tooltip("NavMesh 取樣的垂直容許距離（公尺）。")]
        [Min(0.1f)] public float sampleHeight = 4f;

        private void Start() => Publish();

        public void Publish()
        {
            float t0 = Time.realtimeSinceStartup;

            Vector2 origin = new Vector2(
                transform.position.x - gridSize.x * cellSize * 0.5f,
                transform.position.z - gridSize.y * cellSize * 0.5f);

            Terrain terrain = Terrain.activeTerrain;
            var walkable = new byte[gridSize.x * gridSize.y];
            float halfCell = cellSize * 0.5f;
            int count = 0;

            for (int z = 0; z < gridSize.y; z++)
            for (int x = 0; x < gridSize.x; x++)
            {
                Vector3 center = new Vector3(origin.x + (x + 0.5f) * cellSize, transform.position.y, origin.y + (z + 0.5f) * cellSize);
                if (terrain != null) center.y = terrain.SampleHeight(center) + terrain.transform.position.y;

                // 取樣點落在同一格內才算可走（不然障礙物裡面的格子會被吸到旁邊的 NavMesh 上）
                if (NavMesh.SamplePosition(center, out NavMeshHit hit, sampleHeight, NavMesh.AllAreas) &&
                    Mathf.Abs(hit.position.x - center.x) <= halfCell &&
                    Mathf.Abs(hit.position.z - center.z) <= halfCell)
                {
                    walkable[z * gridSize.x + x] = 1;
                    count++;
                }
            }

            HordeBridge.Walkable = walkable;
            HordeBridge.GridOrigin = origin;
            HordeBridge.GridCellSize = cellSize;
            HordeBridge.GridDims = gridSize;
            HordeBridge.GridVersion++;

            Debug.Log($"[Horde] Flow field grid {gridSize.x}x{gridSize.y} @ {cellSize}m: {count} walkable cells, " +
                      $"sampled in {(Time.realtimeSinceStartup - t0) * 1000f:F0} ms");
        }

        private void OnDestroy()
        {
            HordeBridge.Walkable = null;
        }

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = Color.cyan;
            Vector3 size = new Vector3(gridSize.x * cellSize, 1f, gridSize.y * cellSize);
            Gizmos.DrawWireCube(transform.position, size);
        }
    }
}
