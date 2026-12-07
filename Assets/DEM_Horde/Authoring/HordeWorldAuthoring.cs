using Unity.Entities;
using UnityEngine;

namespace DEM.Horde
{
    /// <summary>
    /// 放在遊戲場景（Test）的 SubScene 裡，場上只放一個。
    ///
    /// bake 出兩樣東西：
    ///   HordeConfig singleton：群體移動參數（推擠、到達距離……）。Prefab 留空 —— 遊戲場景不用原型的數量控制生成，
    ///                          雜兵全部由 EnemySpawner → HordeSquadDirector → HordeSpawnSystem 依要求生成。
    ///   HordeRegistryEntry buffer：HordeTypeTable 裡每一種遠距形態的 ECS prefab，索引 = TypeId。
    /// </summary>
    public class HordeWorldAuthoring : MonoBehaviour
    {
        public HordeTypeTable typeTable;

        [Header("Crowd")]
        [Tooltip("空間雜湊格子大小（公尺）。要 ≥ 2 × 雜兵的推擠半徑（Hound、Falcon 約 1.3 m）。")]
        [Min(0.1f)] public float neighborCellSize = 3f;

        [Tooltip("離目標多近就停（公尺）。")]
        [Min(0f)] public float arriveRadius = 6f;

        [Tooltip("推擠力換算成速度的倍率（公尺/秒）。")]
        [Min(0f)] public float separationStrength = 8f;

        [Tooltip("每隻最多看幾個鄰居。")]
        [Min(1)] public int maxNeighbors = 12;

        private class Baker : Baker<HordeWorldAuthoring>
        {
            public override void Bake(HordeWorldAuthoring authoring)
            {
                DependsOn(authoring.typeTable);
                Entity entity = GetEntity(TransformUsageFlags.None);
                AddComponent(entity, new HordeConfig
                {
                    Prefab = Entity.Null,
                    NeighborCellSize = authoring.neighborCellSize,
                    ArriveRadius = authoring.arriveRadius,
                    SeparationStrength = authoring.separationStrength,
                    MaxNeighbors = authoring.maxNeighbors,
                });

                DynamicBuffer<HordeRegistryEntry> registry = AddBuffer<HordeRegistryEntry>(entity);
                if (authoring.typeTable == null) return;
                foreach (HordeTypeTable.Entry e in authoring.typeTable.entries)
                {
                    Entity prefab = e != null && e.horde != null ? GetEntity(e.horde, TransformUsageFlags.Dynamic) : Entity.Null;
                    registry.Add(new HordeRegistryEntry { Prefab = prefab });
                }
            }
        }
    }
}
