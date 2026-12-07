using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace DEM.Horde
{
    /// <summary>
    /// 砲塔目標的代理：挑出要讓砲塔看得到的雜兵，把牠們的位置寫給 HordeTargetProxies（GameObject 那邊的代理物件跟著走）。
    ///
    ///   每 0.2 秒重挑：在任一個範圍內（HordeBridge.ProxyZones：砲塔雷達、玩家的鎖定距離）的雜兵，依離最近那個範圍中心的距離由近到遠，
    ///   最多 ProxyCap 隻。已經掛著代理、還在範圍內的不換（砲塔鎖住的目標不會跳）。
    ///   每幀：寫出每個代理那隻的位置和朝向；死了、升級了（實體沒了）就放掉。
    /// </summary>
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateAfter(typeof(HordeDamageSystem))]
    public partial struct HordeProxySystem : ISystem
    {
        private const float Reselect = 0.2f;

        private EntityQuery _candidates;
        private float _timer;

        public void OnCreate(ref SystemState state)
        {
            _candidates = SystemAPI.QueryBuilder()
                .WithAll<HordeHealth, LocalTransform, HordeAttack>()
                .WithNone<HordeDying, HordeChainDeath>()
                .Build();
        }

        public void OnUpdate(ref SystemState state)
        {
            int cap = math.clamp(HordeBridge.ProxyCap, 0, HordeBridge.MaxProxies);
            Entity[] slots = HordeBridge.ProxyEntity;
            state.CompleteDependency();
            EntityManager em = state.EntityManager;

            // 放掉：超過上限的、沒了的、死了的
            for (int i = 0; i < HordeBridge.MaxProxies; i++)
            {
                Entity e = slots[i];
                if (e == Entity.Null) continue;
                if (i >= cap || !em.Exists(e) || em.HasComponent<HordeDying>(e) || em.HasComponent<HordeChainDeath>(e))
                    Release(i);
            }

            _timer -= SystemAPI.Time.DeltaTime;
            if (_timer <= 0f)
            {
                _timer = Reselect;
                Select(em, cap);
            }

            // 寫出位置
            for (int i = 0; i < cap; i++)
            {
                Entity e = slots[i];
                if (e == Entity.Null) continue;
                LocalTransform lt = em.GetComponentData<LocalTransform>(e);
                HordeBridge.ProxyPosition[i] = lt.Position;
                HordeBridge.ProxyRotation[i] = lt.Rotation;
            }
        }

        private void Select(EntityManager em, int cap)
        {
            Entity[] slots = HordeBridge.ProxyEntity;
            int zones = math.min(HordeBridge.ProxyZoneCount, HordeBridge.MaxProxyZones);
            if (zones == 0 || cap == 0)
            {
                for (int i = 0; i < HordeBridge.MaxProxies; i++) if (slots[i] != Entity.Null) Release(i);
                return;
            }

            NativeArray<Entity> entities = _candidates.ToEntityArray(Allocator.Temp);
            NativeArray<LocalTransform> xf = _candidates.ToComponentDataArray<LocalTransform>(Allocator.Temp);
            NativeArray<HordeAttack> atk = _candidates.ToComponentDataArray<HordeAttack>(Allocator.Temp);

            // 每隻離最近一座砲塔的距離（在雷達範圍外 = 不算）
            var inRange = new NativeHashMap<Entity, float>(entities.Length, Allocator.Temp);
            var list = new NativeList<float2>(Allocator.Temp);   // (距離, 索引)
            for (int i = 0; i < entities.Length; i++)
            {
                float2 p = xf[i].Position.xz;
                float best = float.MaxValue;
                for (int z = 0; z < zones; z++)
                {
                    UnityEngine.Vector4 zone = HordeBridge.ProxyZones[z];
                    float d = math.distance(p, new float2(zone.x, zone.z));
                    if (d <= zone.w && d < best) best = d;
                }
                if (best == float.MaxValue) continue;
                inRange[entities[i]] = best;
                list.Add(new float2(best, i));
            }

            // 還在範圍內的留著；不在的放掉
            var taken = new NativeHashSet<Entity>(cap, Allocator.Temp);
            for (int i = 0; i < cap; i++)
            {
                Entity e = slots[i];
                if (e == Entity.Null) continue;
                if (inRange.ContainsKey(e)) taken.Add(e);
                else Release(i);
            }

            // 空的位子依距離由近到遠補上
            list.Sort(new ByX());
            int next = 0;
            for (int i = 0; i < cap; i++)
            {
                if (slots[i] != Entity.Null) continue;
                while (next < list.Length && taken.Contains(entities[(int)list[next].y])) next++;
                if (next >= list.Length) break;
                int k = (int)list[next].y;
                next++;
                slots[i] = entities[k];
                taken.Add(entities[k]);
                HordeBridge.ProxyType[i] = atk[k].TypeId;
                HordeBridge.ProxySquad[i] = em.HasComponent<HordeSquad>(entities[k]) ? em.GetComponentData<HordeSquad>(entities[k]).Id : -1;
                HordeBridge.ProxyMaxHealth[i] = em.GetComponentData<HordeHealth>(entities[k]).Max;
                HordeBridge.ProxyPosition[i] = xf[k].Position;
                HordeBridge.ProxyRotation[i] = xf[k].Rotation;
                HordeBridge.ProxySerial[i]++;
            }
        }

        private static void Release(int i)
        {
            HordeBridge.ProxyEntity[i] = Entity.Null;
            HordeBridge.ProxySerial[i]++;
        }

        private struct ByX : System.Collections.Generic.IComparer<float2>
        {
            public int Compare(float2 a, float2 b) => a.x.CompareTo(b.x);
        }
    }
}
