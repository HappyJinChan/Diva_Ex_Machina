using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace DEM.Horde
{
    /// <summary>
    /// 雜兵受傷、死亡、死亡爆炸。規則照 ModularEntityStats：
    ///
    ///   受傷：代理物件（HordeTargetProxy）被子彈打到時已經套過防禦，這裡直接扣 HordeHealth。
    ///   死亡：血量歸零 → 加 HordeDying（溶解，HordeDeathSystem 處理），發一個死亡事件給 Director
    ///         （生成死亡特效、死亡爆炸炸到旁邊的 GameObject 敵人）。
    ///   死亡爆炸：半徑內其他雜兵全額受「自己最大血量 × 比例」的爆炸傷害（套對方的爆炸防禦，不隨距離衰減）。
    ///         被炸死的等 ChainDelay 秒才真正死亡並引爆（HordeChainDeath），連鎖一個接一個。
    ///
    /// 主執行緒跑：受傷的量很小，爆炸要走全部雜兵也只有幾百～一千隻。
    /// </summary>
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateAfter(typeof(HordeSteeringSystem))]
    [UpdateBefore(typeof(HordeDeathSystem))]
    public partial struct HordeDamageSystem : ISystem
    {
        private const float K = 1000f;   // DefenseFormula.K

        private EntityQuery _alive;      // 有血量、還活著、不在連鎖倒數裡

        public void OnCreate(ref SystemState state)
        {
            _alive = SystemAPI.QueryBuilder()
                .WithAllRW<HordeHealth>()
                .WithAll<LocalTransform>()
                .WithNone<HordeDying, HordeChainDeath>()
                .Build();
        }

        public void OnUpdate(ref SystemState state)
        {
            var requests = HordeBridge.DamageRequests;
            bool anyChain = !SystemAPI.QueryBuilder().WithAll<HordeChainDeath>().Build().IsEmpty;
            if (requests.Count == 0 && !anyChain) return;

            state.CompleteDependency();
            EntityManager em = state.EntityManager;
            float dt = SystemAPI.Time.DeltaTime;

            NativeArray<Entity> entities = _alive.ToEntityArray(Allocator.Temp);
            NativeArray<HordeHealth> health = _alive.ToComponentDataArray<HordeHealth>(Allocator.Temp);
            NativeArray<LocalTransform> xf = _alive.ToComponentDataArray<LocalTransform>(Allocator.Temp);
            int n = entities.Length;
            var index = new NativeHashMap<Entity, int>(n, Allocator.Temp);
            for (int i = 0; i < n; i++) index[entities[i]] = i;
            var dead = new NativeArray<byte>(n, Allocator.Temp);   // 0 活著，1 死了，2 被炸死（連鎖倒數）

            var deaths = new NativeList<Entity>(Allocator.Temp);       // 這一幀死亡（要引爆）
            var deathPos = new NativeList<float3>(Allocator.Temp);
            var chained = new NativeList<Entity>(Allocator.Temp);      // 這一幀被炸死、要倒數的
            var chainDelay = new NativeList<float>(Allocator.Temp);
            ComponentLookup<HordeAttack> attack = SystemAPI.GetComponentLookup<HordeAttack>(true);

            // 1. 代理收到的傷害
            for (int r = 0; r < requests.Count; r++)
            {
                HordeBridge.DamageRequest req = requests[r];
                if (req.Amount <= 0f || !index.TryGetValue(req.Entity, out int i) || dead[i] != 0) continue;
                HordeHealth h = health[i];
                h.Current -= req.Amount;
                health[i] = h;
                if (h.Current <= 0f)
                {
                    dead[i] = 1;
                    deaths.Add(entities[i]);
                    deathPos.Add(xf[i].Position);
                }
            }
            requests.Clear();

            // 2. 連鎖倒數到了的
            foreach (var (chain, lt, e) in SystemAPI.Query<RefRW<HordeChainDeath>, RefRO<LocalTransform>>().WithNone<HordeDying>().WithEntityAccess())
            {
                chain.ValueRW.Left -= dt;
                if (chain.ValueRO.Left > 0f) continue;
                deaths.Add(e);
                deathPos.Add(lt.ValueRO.Position);
            }

            // 3. 死亡 → 死亡爆炸（只炸還活著的；被炸死的進連鎖倒數，延遲 0 的話同一幀接著爆）
            for (int d = 0; d < deaths.Length; d++)
            {
                Entity e = deaths[d];
                int typeId = attack.TryGetComponent(e, out HordeAttack a) ? a.TypeId : -1;
                HordeBridge.DeathType t = (uint)typeId < (uint)HordeBridge.MaxTypes ? HordeBridge.DeathTypes[typeId] : default;
                float maxHp = em.HasComponent<HordeHealth>(e) ? em.GetComponentData<HordeHealth>(e).Max : 0f;
                float boom = t.Valid && t.Explode ? maxHp * t.ExplosionRatio : 0f;
                float radius = t.ExplosionRadius;
                float3 p = deathPos[d];

                HordeBridge.DeathEvents.Add(new HordeBridge.DeathEvent
                {
                    Position = p,
                    TypeId = typeId,
                    OnShip = em.HasComponent<HordeOnShip>(e) && em.GetComponentData<HordeOnShip>(e).Node >= 0,
                    ExplosionDamage = boom,
                    ExplosionRadius = radius,
                });

                if (boom <= 0f || radius <= 0f) continue;
                float r2 = radius * radius;
                for (int i = 0; i < n; i++)
                {
                    if (dead[i] != 0 || entities[i] == e) continue;
                    if (math.distancesq(xf[i].Position, p) > r2) continue;
                    int vt = attack.TryGetComponent(entities[i], out HordeAttack va) ? va.TypeId : -1;
                    float def = (uint)vt < (uint)HordeBridge.MaxTypes ? HordeBridge.DeathTypes[vt].Defense.y : 0f;
                    HordeHealth h = health[i];
                    h.Current -= boom * Multiplier(def);
                    health[i] = h;
                    if (h.Current > 0f) continue;

                    HordeBridge.DeathType vtt = (uint)vt < (uint)HordeBridge.MaxTypes ? HordeBridge.DeathTypes[vt] : default;
                    if (vtt.ChainDelay > 0f)
                    {
                        dead[i] = 2;
                        chained.Add(entities[i]);
                        chainDelay.Add(vtt.ChainDelay);
                    }
                    else
                    {
                        dead[i] = 1;
                        deaths.Add(entities[i]);
                        deathPos.Add(xf[i].Position);
                    }
                }
            }

            // 寫回血量（結構變更之前，查詢結果還沒變）
            _alive.CopyFromComponentDataArray(health);

            // 結構變更（之後不能再用上面的 lookup）
            for (int c = 0; c < chained.Length; c++)
                em.AddComponentData(chained[c], new HordeChainDeath { Left = chainDelay[c] });
            for (int d = 0; d < deaths.Length; d++)
            {
                Entity e = deaths[d];
                if (em.HasComponent<HordeChainDeath>(e)) em.RemoveComponent<HordeChainDeath>(e);
                if (!em.HasComponent<HordeDying>(e)) em.AddComponentData(e, new HordeDying());
            }
        }

        /// <summary>DefenseFormula 的傷害倍率（ECS 這邊不能引用 Assembly-CSharp，照抄）。</summary>
        private static float Multiplier(float defense)
        {
            return defense >= 0f ? K / (K + defense) : 2f - K / (K - defense);
        }
    }
}
