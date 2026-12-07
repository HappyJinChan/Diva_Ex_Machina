using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace DEM.Horde
{
    /// <summary>
    /// 升級：離任一升級點（目前只有玩家）PromoteRange（150 m，水平距離）內的隊伍成員刪掉實體，交給 HordeSquadDirector 換成原本的 GameObject。
    ///
    /// 每幀最多升級 HordeBridge.PromoteBudget 隻（Director 依「GameObject 敵人上限 60 − 場上數量」和每幀上限算），
    /// 名額不夠時最近的先升級，其他的照常靠近、等下一幀。名額 0 就整個跳過，不花任何時間。
    ///
    /// 找候選用 Burst 在主執行緒跑（一千多隻只是距離比較，十幾微秒）；刪實體是結構性變更，只有真的升級時才發生。
    /// </summary>
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateAfter(typeof(HordeSteeringSystem))]
    public partial struct HordePromoteSystem : ISystem
    {
        private struct Candidate
        {
            public Entity Entity;
            public int SquadId;
            public float DistSq;
            public float3 Position;
            public quaternion Rotation;
            public float3 Velocity;
        }

        private struct ByDistance : System.Collections.Generic.IComparer<Candidate>
        {
            public int Compare(Candidate a, Candidate b) => a.DistSq.CompareTo(b.DistSq);
        }

        public void OnUpdate(ref SystemState state)
        {
            int budget = HordeBridge.PromoteBudget;
            if (budget <= 0) return;

            // Run 也會經過 job 排程的檢查，不能用 Temp
            UnityEngine.Vector4[] src = HordeBridge.PromotePoints;
            var points = new NativeList<float2>(src.Length, Allocator.TempJob);
            for (int i = 0; i < src.Length; i++)
                if (src[i].w > 0f) points.Add(new float2(src[i].x, src[i].z));
            if (points.Length == 0) { points.Dispose(); return; }

            var found = new NativeList<Candidate>(64, Allocator.TempJob);
            new CollectJob
            {
                Points = points.AsArray(),
                RangeSq = HordeBridge.PromoteRange * HordeBridge.PromoteRange,
                Found = found,
            }.Run();
            points.Dispose();
            if (found.Length == 0) { found.Dispose(); return; }

            found.Sort(new ByDistance());
            int n = math.min(budget, found.Length);
            EntityManager em = state.EntityManager;
            for (int i = 0; i < n; i++)
            {
                Candidate c = found[i];
                float health = 0f, max = 0f;
                if (em.HasComponent<HordeHealth>(c.Entity))
                {
                    HordeHealth h = em.GetComponentData<HordeHealth>(c.Entity);
                    health = h.Current;
                    max = h.Max;
                }
                float3 fwd = math.mul(c.Rotation, new float3(0f, 0f, 1f));
                HordeBridge.PromoteResults.Add(new HordeBridge.PromoteResult
                {
                    Entity = c.Entity,
                    SquadId = c.SquadId,
                    Position = c.Position,
                    Yaw = math.degrees(math.atan2(fwd.x, fwd.z)),
                    Velocity = c.Velocity,
                    Health = health,
                    MaxHealth = max,
                });
                em.DestroyEntity(c.Entity);   // 根上有 LinkedEntityGroup，畫面用的子實體一起刪
            }
            found.Dispose();
            HordeBridge.PromoteBudget = 0;    // 這一幀的名額用完了，Director 下一幀重算
        }

        [BurstCompile]
        [WithNone(typeof(HordeDying))]
        private partial struct CollectJob : IJobEntity
        {
            [ReadOnly] public NativeArray<float2> Points;   // 只放有效的（xz）
            public float RangeSq;
            public NativeList<Candidate> Found;

            private void Execute(Entity entity, in HordeSquad squad, in LocalTransform lt, in HordeVelocity vel)
            {
                // 水平距離：船的 Core 在甲板上（高出地面幾十公尺），用 3D 距離地面單位永遠算不準
                float d = float.MaxValue;
                for (int i = 0; i < Points.Length; i++) d = math.min(d, math.distancesq(lt.Position.xz, Points[i]));
                if (d > RangeSq) return;
                Found.Add(new Candidate
                {
                    Entity = entity,
                    SquadId = squad.Id,
                    DistSq = d,
                    Position = lt.Position,
                    Rotation = lt.Rotation,
                    Velocity = vel.Value,
                });
            }
        }
    }
}
