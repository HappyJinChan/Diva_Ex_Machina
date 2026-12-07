using Unity.Entities;
using UnityEngine;

namespace DEM.Horde
{
    /// <summary>
    /// 放在 SubScene 裡。bake 成 HordeConfig singleton，HordeSpawnSystem 照它生成雜兵。
    /// 生成中心 = 這個物件的位置。場上只放一個。
    /// </summary>
    public class HordeSpawnerAuthoring : MonoBehaviour
    {
        [Tooltip("雜兵 prefab，需要掛 HordeUnitAuthoring。")]
        public GameObject prefab;

        [Tooltip("開場的數量。Play 時可以用 HordeDebugHUD 的數字鍵調整。")]
        [Min(0)] public int initialCount = 1000;

        [Tooltip("在這個半徑內隨機生成（公尺）。")]
        [Min(0f)] public float spawnRadius = 40f;

        [Header("Crowd")]
        [Tooltip("空間雜湊格子大小（公尺）。要 ≥ 2 × 雜兵的推擠半徑。")]
        [Min(0.1f)] public float neighborCellSize = 1.5f;

        [Tooltip("離目標多近就停（公尺）。")]
        [Min(0f)] public float arriveRadius = 3f;

        [Tooltip("推擠力換算成速度的倍率（公尺/秒）。太小會疊在一起，太大會抖動。")]
        [Min(0f)] public float separationStrength = 8f;

        [Tooltip("每隻最多看幾個鄰居。擠成一團時限制成本用。")]
        [Min(1)] public int maxNeighbors = 12;

        private class Baker : Baker<HordeSpawnerAuthoring>
        {
            public override void Bake(HordeSpawnerAuthoring authoring)
            {
                if (authoring.prefab == null) return;

                Entity entity = GetEntity(TransformUsageFlags.None);
                AddComponent(entity, new HordeConfig
                {
                    Prefab = GetEntity(authoring.prefab, TransformUsageFlags.Dynamic),
                    SpawnCenter = GetComponent<Transform>().position,
                    SpawnRadius = authoring.spawnRadius,
                    InitialCount = authoring.initialCount,
                    NeighborCellSize = authoring.neighborCellSize,
                    ArriveRadius = authoring.arriveRadius,
                    SeparationStrength = authoring.separationStrength,
                    MaxNeighbors = authoring.maxNeighbors,
                });
            }
        }
    }
}
