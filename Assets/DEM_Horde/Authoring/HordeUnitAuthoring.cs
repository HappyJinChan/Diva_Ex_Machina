using Unity.Entities;
using UnityEngine;

namespace DEM.Horde
{
    /// <summary>
    /// 掛在雜兵 prefab 上。prefab 被 HordeSpawnerAuthoring 引用、放進 SubScene 時會被 bake 成 entity prefab。
    /// MeshRenderer 由 Entities Graphics 自動轉換；Collider 沒有裝 Unity Physics 時不會被 bake，prefab 上不要放。
    /// </summary>
    public class HordeUnitAuthoring : MonoBehaviour
    {
        [Tooltip("最高移動速度（公尺/秒）。")]
        [Min(0f)] public float maxSpeed = 6f;

        [Tooltip("加速度（公尺/秒²）。越小轉向越鈍、越有重量感。")]
        [Min(0f)] public float acceleration = 20f;

        [Tooltip("推擠半徑（公尺）。兩隻雜兵中心距離小於 2 倍這個值就會互相推開。")]
        [Min(0.05f)] public float radius = 0.6f;

        private class Baker : Baker<HordeUnitAuthoring>
        {
            public override void Bake(HordeUnitAuthoring authoring)
            {
                Entity entity = GetEntity(TransformUsageFlags.Dynamic);
                AddComponent(entity, new HordeUnit
                {
                    MaxSpeed = authoring.maxSpeed,
                    Acceleration = authoring.acceleration,
                    Radius = authoring.radius,
                });
                AddComponent(entity, new HordeVelocity());
            }
        }
    }
}
