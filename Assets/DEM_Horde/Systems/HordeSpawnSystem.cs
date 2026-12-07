using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Rendering;
using Unity.Transforms;

namespace DEM.Horde
{
    /// <summary>
    /// 兩種生成：
    ///   遊戲場景（Test）：照 HordeBridge.SpawnRequests 生（EnemySpawner → HordeSquadDirector 排進來），
    ///                    prefab 從 HordeRegistryEntry 依 TypeId 取，生出來帶 HordeSquad（和飛行單位的 HordeFlyer）。
    ///   原型場景：讓沒有隊伍的雜兵數量等於 HordeBridge.DesiredCount（HordeConfig.Prefab 有設才做）。
    ///
    /// 原型的說明：
    ///
    /// 這是原型用的測試生成器，一次在 SpawnCenter 周圍的圓內隨機灑點。
    /// 高度不用管，HordeSteeringSystem 同一幀就會把牠們貼到地形上。
    ///
    /// OnUpdate 不加 BurstCompile：要讀 HordeBridge 的 managed 靜態欄位，而且有結構性變更，
    /// 只在數量變動那一幀做事，成本可以忽略。
    /// </summary>
    [UpdateInGroup(typeof(SimulationSystemGroup), OrderFirst = true)]
    public partial struct HordeSpawnSystem : ISystem
    {
        private EntityQuery _units;
        private Random _rng;

        public void OnCreate(ref SystemState state)
        {
            _units = SystemAPI.QueryBuilder().WithAll<HordeUnit>().WithNone<HordeSquad>().Build();
            _rng = new Random(0x6E624EB7u);
            state.RequireForUpdate<HordeConfig>();
        }

        public void OnUpdate(ref SystemState state)
        {
            HordeConfig config = SystemAPI.GetSingleton<HordeConfig>();
            SpawnRequested(ref state);
            if (config.Prefab == Entity.Null) return;
            if (HordeBridge.DesiredCount < 0) HordeBridge.DesiredCount = config.InitialCount;

            int desired = math.max(0, HordeBridge.DesiredCount);
            int current = _units.CalculateEntityCount();
            if (desired == current) return;

            EntityManager em = state.EntityManager;

            if (desired > current)
            {
                PatchRenderParts(em, config.Prefab);
                NativeArray<Entity> spawned = em.Instantiate(config.Prefab, desired - current, Allocator.Temp);
                for (int i = 0; i < spawned.Length; i++)
                {
                    // sqrt 讓點在圓內均勻分布，不會擠在中心
                    float2 offset = _rng.NextFloat2Direction() * math.sqrt(_rng.NextFloat()) * config.SpawnRadius;

                    LocalTransform lt = em.GetComponentData<LocalTransform>(spawned[i]);
                    lt.Position = config.SpawnCenter + new float3(offset.x, 0f, offset.y);
                    em.SetComponentData(spawned[i], lt);
                }
            }
            else
            {
                NativeArray<Entity> all = _units.ToEntityArray(Allocator.Temp);
                em.DestroyEntity(all.GetSubArray(desired, current - desired));
            }
        }

        /// <summary>照 HordeSquadDirector 排的要求生成。</summary>
        private void SpawnRequested(ref SystemState state)
        {
            var requests = HordeBridge.SpawnRequests;
            if (requests.Count == 0) return;
            if (!SystemAPI.TryGetSingletonEntity<HordeRegistryEntry>(out Entity registryEntity))
            {
                UnityEngine.Debug.LogError("[Horde] 場景裡沒有 HordeWorldAuthoring（SubScene），無法生成遠距雜兵");
                requests.Clear();
                return;
            }

            EntityManager em = state.EntityManager;
            // 結構性變更會讓 buffer 失效，先複製出來
            NativeArray<HordeRegistryEntry> registry = em.GetBuffer<HordeRegistryEntry>(registryEntity).ToNativeArray(Allocator.Temp);

            for (int r = 0; r < requests.Count; r++)
            {
                HordeBridge.SpawnRequest req = requests[r];
                if ((uint)req.TypeId >= (uint)registry.Length || registry[req.TypeId].Prefab == Entity.Null) continue;
                if ((uint)req.SquadId >= (uint)HordeBridge.MaxSquads) continue;

                Entity prefab = registry[req.TypeId].Prefab;
                PatchRenderParts(em, prefab);
                Entity e = em.Instantiate(prefab);

                LocalTransform lt = em.GetComponentData<LocalTransform>(e);
                lt.Position = req.Position;
                lt.Rotation = quaternion.RotateY(math.radians(req.Yaw));
                em.SetComponentData(e, lt);

                HordeUnit unit = em.GetComponentData<HordeUnit>(e);
                if (req.MaxSpeed > 0f) unit.MaxSpeed = req.MaxSpeed;
                unit.Acceleration = math.max(unit.Acceleration, unit.MaxSpeed * 2f);   // 速度 25 m/s 的狗，加速度 20 要一秒多才跑起來
                em.SetComponentData(e, unit);

                em.AddComponentData(e, new HordeSquad { Id = req.SquadId });
                em.AddComponentData(e, new HordeAttack { TypeId = req.TypeId, Ammo = -1 });
                if (req.MaxHealth > 0f)
                    em.AddComponentData(e, new HordeHealth { Current = req.Health, Max = req.MaxHealth });
                if (req.HoverHeight <= 0f)
                    em.AddComponentData(e, new HordeOnShip { Node = req.OnShip ? -2 : -1 });
                if (req.HoverHeight > 0f)
                    em.AddComponentData(e, new HordeFlyer
                    {
                        HoverHeight = req.HoverHeight,
                        MaxBank = req.MaxBank,
                        BankPerDegPerSec = req.BankPerDegPerSec,
                        PrevYaw = math.radians(req.Yaw),
                    });

                HordeBridge.SquadSpawned[req.SquadId]++;
            }
            requests.Clear();
        }

        /// <summary>
        /// 幫 prefab 裡每個實際會畫的 entity 補上動畫參數（HordeAnimA/B）和指回根的 HordeRenderPart。
        ///
        /// 多材質的 MeshRenderer 會被 Entities Graphics 拆成「每個材質一個子 entity」，bake 時拿不到它們，
        /// 所以在第一次生成前直接改 prefab entity。Instantiate 時 LinkedEntityGroup 裡的參照會自動換成新的根。
        /// </summary>
        private static void PatchRenderParts(EntityManager em, Entity prefab)
        {
            if (!em.HasBuffer<LinkedEntityGroup>(prefab)) return;

            NativeArray<LinkedEntityGroup> group = em.GetBuffer<LinkedEntityGroup>(prefab).ToNativeArray(Allocator.Temp);
            for (int i = 0; i < group.Length; i++)
            {
                Entity e = group[i].Value;
                if (!em.HasComponent<MaterialMeshInfo>(e) || em.HasComponent<HordeRenderPart>(e)) continue;
                em.AddComponentData(e, new HordeRenderPart { Root = prefab });
                em.AddComponentData(e, new HordeAnimA { Value = new float4(0f, 0f, 0f, 1f) });
                em.AddComponentData(e, new HordeAnimB { Value = float4.zero });
            }
        }
    }
}
