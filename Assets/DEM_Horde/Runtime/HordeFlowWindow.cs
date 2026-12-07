using UnityEngine;
using UnityEngine.AI;

namespace DEM.Horde
{
    /// <summary>
    /// 一張跟著目標（玩家或船）移動的 flow field 視窗：用 NavMesh 取樣出哪些格子可走、每格的地面高度。
    ///
    /// 目標離目前的視窗中心超過 recenterDistance 就在新位置重建。NavMesh API 只能在主執行緒呼叫，
    /// 所以重建分攤到好幾幀（每幀最多 budgetMs 毫秒）。建好之前舊的視窗照常使用（雙緩衝），
    /// 建好才一次換掉、Version + 1，HordeFlowWindowSystem 看到才複製進 ECS。
    ///
    /// 捲動式重建：視窗原點對齊格子，新舊視窗重疊的部分直接從舊視窗複製，只對新露出來的格子取樣。
    /// 往前移 64 m 只要取樣 32 行（全部 256 行的 1/8）。兩組緩衝輪流用，重建不配置記憶體。
    ///
    /// 目標由 HordeSquadDirector 指定（follow）。目標本身的位置每幀都會寫進 HordeBridge，
    /// 距離場要不要重算由 HordeFlowWindowSystem 決定。
    /// </summary>
    public class HordeFlowWindow : MonoBehaviour
    {
        [Tooltip("0 = 玩家，1 = 船。")]
        [Range(0, 1)] public int slot;

        [Tooltip("跟著誰。留空的話由 HordeSquadDirector 在開場指定。")]
        public Transform follow;

        [Tooltip("一格的邊長（公尺）。")]
        [Min(0.5f)] public float cellSize = 2f;

        [Tooltip("格子數（每邊）。涵蓋範圍 = cellSize × gridSize（預設 512 m）。")]
        [Min(16)] public int gridSize = 256;

        [Tooltip("目標離視窗中心超過這個距離（公尺）就在新位置重建。")]
        [Min(1f)] public float recenterDistance = 64f;

        [Tooltip("NavMesh 取樣的垂直容許距離（公尺）。起始高度用粗高度圖，粗高度圖每格 16 m，斜坡上可能差好幾公尺。")]
        [Min(0.1f)] public float sampleHeight = 12f;

        [Tooltip("每幀最多花多少毫秒取樣。")]
        [Min(0.1f)] public float budgetMs = 1.5f;

        // 建造中的緩衝（跟發佈出去的那組輪流用）
        private byte[] _buildWalkable;
        private float[] _buildHeights;
        private byte[] _spareWalkable;
        private float[] _spareHeights;
        private Vector2 _buildOrigin;
        private bool[] _copied;            // 這格是從舊視窗複製來的，不用取樣
        private int _cursor = -1;          // -1 = 沒有在建
        private Vector2 _center;
        private bool _hasWindow;

        /// <summary>最近一次完成重建花了多少毫秒（分攤到幾幀的總和），給除錯用。</summary>
        public float LastBuildMs { get; private set; }
        private float _buildMsAccum;

        private void Update()
        {
            HordeBridge.FlowWindow w = HordeBridge.Windows[slot];
            w.HasTarget = follow != null && follow.gameObject.activeInHierarchy;
            if (!w.HasTarget) return;

            Vector3 p = follow.position;
            w.TargetPosition = p;

            Vector2 xz = new Vector2(p.x, p.z);
            if (_cursor < 0 && (!_hasWindow || (xz - _center).sqrMagnitude > recenterDistance * recenterDistance))
                BeginBuild(xz);

            if (_cursor >= 0) ContinueBuild();
        }

        private void BeginBuild(Vector2 center)
        {
            _center = center;
            int n = gridSize * gridSize;
            if (_spareWalkable != null && _spareWalkable.Length == n)
            {
                _buildWalkable = _spareWalkable;
                _buildHeights = _spareHeights;
                System.Array.Clear(_buildWalkable, 0, n);
            }
            else
            {
                _buildWalkable = new byte[n];
                _buildHeights = new float[n];
            }
            _spareWalkable = null;
            _spareHeights = null;
            if (_copied == null || _copied.Length != n) _copied = new bool[n];
            else System.Array.Clear(_copied, 0, n);

            // 原點對齊格子，新舊視窗的格子才會落在同樣的世界座標上
            Vector2 origin = center - Vector2.one * (gridSize * cellSize * 0.5f);
            _buildOrigin = new Vector2(Mathf.Round(origin.x / cellSize) * cellSize, Mathf.Round(origin.y / cellSize) * cellSize);

            CopyOverlap();
            _cursor = 0;
            _buildMsAccum = 0f;
        }

        /// <summary>舊視窗跟新視窗重疊的格子直接搬過來。</summary>
        private void CopyOverlap()
        {
            HordeBridge.FlowWindow w = HordeBridge.Windows[slot];
            if (!_hasWindow || w.Walkable == null || w.Dims.x != gridSize || w.Dims.y != gridSize ||
                !Mathf.Approximately(w.CellSize, cellSize)) return;

            int dx = Mathf.RoundToInt((_buildOrigin.x - w.Origin.x) / cellSize);
            int dz = Mathf.RoundToInt((_buildOrigin.y - w.Origin.y) / cellSize);
            // 舊原點沒對齊（不該發生）就不搬，整張重取樣
            if (Mathf.Abs(w.Origin.x + dx * cellSize - _buildOrigin.x) > 0.01f ||
                Mathf.Abs(w.Origin.y + dz * cellSize - _buildOrigin.y) > 0.01f) return;

            int x0 = Mathf.Max(0, -dx), x1 = Mathf.Min(gridSize, gridSize - dx);
            int z0 = Mathf.Max(0, -dz), z1 = Mathf.Min(gridSize, gridSize - dz);
            if (x0 >= x1 || z0 >= z1) return;
            int len = x1 - x0;
            for (int z = z0; z < z1; z++)
            {
                int dst = z * gridSize + x0;
                int src = (z + dz) * gridSize + (x0 + dx);
                System.Array.Copy(w.Walkable, src, _buildWalkable, dst, len);
                System.Array.Copy(w.Heights, src, _buildHeights, dst, len);
                for (int i = 0; i < len; i++) _copied[dst + i] = true;
            }
        }

        private void ContinueBuild()
        {
            float t0 = Time.realtimeSinceStartup;
            float limit = budgetMs * 0.001f;
            int n = gridSize * gridSize;
            float halfCell = cellSize * 0.5f;
            float fallbackY = follow.position.y;

            while (_cursor < n)
            {
                // 每 64 格看一次時間，避免每格都呼叫 realtimeSinceStartup
                int end = Mathf.Min(n, _cursor + 64);
                for (; _cursor < end; _cursor++)
                {
                    if (_copied[_cursor]) continue;
                    int x = _cursor % gridSize, z = _cursor / gridSize;
                    float wx = _buildOrigin.x + (x + 0.5f) * cellSize;
                    float wz = _buildOrigin.y + (z + 0.5f) * cellSize;
                    float y = HordeCoarseHeightSource.TrySample(wx, wz, out float ch) ? ch : fallbackY;
                    var center = new Vector3(wx, y, wz);

                    // 取樣點落在同一格內才算可走（不然障礙物裡面的格子會被吸到旁邊的 NavMesh 上）
                    if (NavMesh.SamplePosition(center, out NavMeshHit hit, sampleHeight, NavMesh.AllAreas) &&
                        Mathf.Abs(hit.position.x - wx) <= halfCell &&
                        Mathf.Abs(hit.position.z - wz) <= halfCell)
                    {
                        _buildWalkable[_cursor] = 1;
                        _buildHeights[_cursor] = hit.position.y;
                    }
                    else _buildHeights[_cursor] = y;
                }
                if (Time.realtimeSinceStartup - t0 > limit) break;
            }
            _buildMsAccum += (Time.realtimeSinceStartup - t0) * 1000f;

            if (_cursor < n) return;

            // 建好了：整組換掉。舊的那組留著下次重建用（HordeFlowWindowSystem 在它發佈時就複製走了）
            HordeBridge.FlowWindow w = HordeBridge.Windows[slot];
            _spareWalkable = w.Walkable;
            _spareHeights = w.Heights;
            w.Walkable = _buildWalkable;
            w.Heights = _buildHeights;
            w.Origin = _buildOrigin;
            w.CellSize = cellSize;
            w.Dims = new Vector2Int(gridSize, gridSize);
            w.Version++;
            _buildWalkable = null;
            _buildHeights = null;
            _cursor = -1;
            _hasWindow = true;
            LastBuildMs = _buildMsAccum;
        }

        private void OnDisable()
        {
            HordeBridge.Windows[slot].HasTarget = false;
        }

        private void OnDrawGizmosSelected()
        {
            if (!_hasWindow) return;
            Gizmos.color = slot == 0 ? Color.cyan : Color.yellow;
            float size = gridSize * cellSize;
            Vector3 c = new Vector3(_center.x, follow != null ? follow.position.y : 0f, _center.y);
            Gizmos.DrawWireCube(c, new Vector3(size, 1f, size));
        }
    }
}
