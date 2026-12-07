using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace DEM.Horde
{
    /// <summary>
    /// 雜兵的動畫狀態機 + 把狀態換算成骨頭貼圖的列，寫進每個 LOD 零件的材質覆寫。
    ///
    /// 狀態（原型版）：
    ///   死亡中        → Stagger（只播一次，停在最後一幀）
    ///   出招中        → Attack（HordeAttack.AnimLeft > 0，從第一幀播；沒有 HordeAttack 的原型雜兵：在目標附近）
    ///   在移動        → Run，播放速度 = 實際速度 / RunSpeed，腳步不會滑
    ///   其他          → Idle
    /// 換動作時 0.15 秒交叉淡入。每隻的起始時間用 entity 編號錯開，避免整群踏同一步。
    /// </summary>
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateAfter(typeof(HordeSteeringSystem))]
    public partial struct HordeAnimationSystem : ISystem
    {
        private const float CrossFade = 0.15f;

        private NativeArray<float4> _goals;

        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<HordeConfig>();
            _goals = new NativeArray<float4>(HordeBridge.MaxSquads, Allocator.Persistent);
        }

        public void OnDestroy(ref SystemState state)
        {
            state.CompleteDependency();
            if (_goals.IsCreated) _goals.Dispose();
        }

        public void OnUpdate(ref SystemState state)
        {
            HordeConfig config = SystemAPI.GetSingleton<HordeConfig>();
            float dt = math.min(SystemAPI.Time.DeltaTime, 0.05f);

            // 隊伍目標：每幀從 Director 寫的 managed 陣列複製一份（2048 個 float4）。
            // 用系統自己的 Persistent 陣列（WorldUpdateAllocator 配的陣列在 Burst job 裡讀會 NullReference）；
            // 覆寫前先等上一幀還在讀它的 job 跑完（算繪本來就會等，幾乎不花時間）。
            state.CompleteDependency();
            UnityEngine.Vector4[] src = HordeBridge.SquadGoals;
            for (int i = 0; i < src.Length; i++) _goals[i] = src[i];

            state.Dependency = new HordeAnimStateJob
            {
                Dt = dt,
                HasTarget = HordeBridge.HasTarget,
                Target = HordeBridge.TargetPosition,
                AttackRange = config.ArriveRadius + 1.5f,
                CrossFadeRate = 1f / CrossFade,
                DyingLookup = SystemAPI.GetComponentLookup<HordeDying>(true),
                SquadLookup = SystemAPI.GetComponentLookup<HordeSquad>(true),
                OnShipLookup = SystemAPI.GetComponentLookup<HordeOnShip>(true),
                AttackLookup = SystemAPI.GetComponentLookup<HordeAttack>(true),
                Goals = _goals,
            }.ScheduleParallel(state.Dependency);

            state.Dependency = new HordeAnimWriteJob
            {
                AnimatorLookup = SystemAPI.GetComponentLookup<HordeAnimator>(true),
            }.ScheduleParallel(state.Dependency);
        }
    }

    [BurstCompile]
    internal partial struct HordeAnimStateJob : IJobEntity
    {
        public float Dt;
        public bool HasTarget;
        public float3 Target;
        public float AttackRange;
        public float CrossFadeRate;
        [Unity.Collections.ReadOnly] public ComponentLookup<HordeDying> DyingLookup;
        [Unity.Collections.ReadOnly] public ComponentLookup<HordeSquad> SquadLookup;
        [Unity.Collections.ReadOnly] public ComponentLookup<HordeOnShip> OnShipLookup;
        [Unity.Collections.ReadOnly] public ComponentLookup<HordeAttack> AttackLookup;
        [Unity.Collections.ReadOnly] public NativeArray<float4> Goals;

        private void Execute(Entity entity, ref HordeAnimator anim, in HordeVelocity vel, in LocalTransform lt)
        {
            ref HordeAnimClipsBlob blob = ref anim.Clips.Value;
            float speed = math.length(vel.Value);
            bool dying = DyingLookup.HasComponent(entity);

            // 有攻擊名額、正在出招的才播攻擊（跟 GameObject 一樣：沒拿到名額的不出手）
            bool hasAttack = AttackLookup.TryGetComponent(entity, out HordeAttack atk);
            bool attacking = hasAttack ? atk.AnimLeft > 0f : NearTarget(entity, lt.Position);

            int want;
            if (dying) want = blob.StaggerClip;
            else if (attacking) want = blob.AttackClip;
            else if (speed > 0.4f) want = blob.RunClip;
            else want = blob.IdleClip;

            if (want != anim.Clip)
            {
                anim.PrevClip = anim.Clip;
                anim.PrevTime = anim.Time;
                anim.Clip = want;
                // 死亡和出招從頭播；其他動作用編號錯開相位
                anim.Time = dying || (hasAttack && want == blob.AttackClip) ? 0f : Phase(entity.Index) * blob.Clips[want].Length;
                anim.Blend = 0f;
            }

            float rate = anim.Clip == blob.RunClip ? math.clamp(speed / math.max(blob.RunSpeed, 0.1f), 0.3f, 2f) : 1f;
            anim.Time += Dt * rate;
            anim.PrevTime += Dt;
            anim.Blend = math.min(1f, anim.Blend + Dt * CrossFadeRate);
        }

        /// <summary>
        /// 船上的看有沒有走到目標格（Core 周圍）；隊伍成員看隊伍目標（原地不動、登船中的不算——登船的目標是轉角或登船口）；
        /// 原型的雜兵看 HordeBridge 的目標。
        /// </summary>
        private bool NearTarget(Entity entity, float3 p)
        {
            if (OnShipLookup.TryGetComponent(entity, out HordeOnShip ship) && ship.Node >= 0) return ship.Arrived != 0;
            if (SquadLookup.TryGetComponent(entity, out HordeSquad squad))
            {
                if ((uint)squad.Id >= (uint)Goals.Length) return false;
                float4 g = Goals[squad.Id];
                int mode = (int)g.w;
                return mode != HordeBridge.GoalHold && mode != HordeBridge.GoalBoard && math.distance(p.xz, g.xz) < AttackRange;
            }
            return HasTarget && math.distance(p.xz, Target.xz) < AttackRange;
        }

        private static float Phase(int index) => math.frac(index * 0.6180339f);
    }

    [BurstCompile]
    internal partial struct HordeAnimWriteJob : IJobEntity
    {
        [Unity.Collections.ReadOnly] public ComponentLookup<HordeAnimator> AnimatorLookup;

        private void Execute(in HordeRenderPart part, ref HordeAnimA a, ref HordeAnimB b)
        {
            if (!AnimatorLookup.TryGetComponent(part.Root, out HordeAnimator anim)) return;
            ref HordeAnimClipsBlob blob = ref anim.Clips.Value;

            a.Value = new float4(Rows(ref blob.Clips[anim.Clip], anim.Time), anim.Blend);
            b.Value = new float4(Rows(ref blob.Clips[anim.PrevClip], anim.PrevTime), anim.Dissolve);
        }

        /// <summary>回傳 (列 0, 列 1, 內插)。循環的 clip 最後一幀接回第一幀；不循環的停在最後一幀。</summary>
        private static float3 Rows(ref HordeAnimClip clip, float time)
        {
            float f = time * clip.FrameRate;
            int n = clip.FrameCount;
            int f0, f1;
            float t;
            if (clip.Loop)
            {
                f = f - math.floor(f / n) * n;   // 正的 mod
                f0 = (int)f;
                f1 = (f0 + 1) % n;
                t = f - f0;
            }
            else
            {
                f = math.clamp(f, 0f, n - 1);
                f0 = (int)f;
                f1 = math.min(f0 + 1, n - 1);
                t = f - f0;
            }
            return new float3(clip.StartRow + f0, clip.StartRow + f1, t);
        }
    }

    /// <summary>
    /// 死亡：計時、推進溶解，溶完刪掉。
    /// 原型裡由 HordeBridge.KillRequest（HUD 的 K 鍵）觸發；之後換成真正的受擊系統。
    /// </summary>
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateBefore(typeof(HordeAnimationSystem))]
    [UpdateAfter(typeof(HordeSteeringSystem))]
    public partial struct HordeDeathSystem : ISystem
    {
        public const float DissolveDelay = 0.35f;
        public const float DissolveDuration = 1.2f;

        private Random _rng;

        public void OnCreate(ref SystemState state)
        {
            _rng = new Random(0x2545F491u);
        }

        public void OnUpdate(ref SystemState state)
        {
            // 測試用：隨機殺掉 N 隻還活著的
            if (HordeBridge.KillRequest > 0)
            {
                int n = HordeBridge.KillRequest;
                HordeBridge.KillRequest = 0;

                EntityQuery alive = SystemAPI.QueryBuilder().WithAll<HordeUnit>().WithNone<HordeDying>().Build();
                var entities = alive.ToEntityArray(Unity.Collections.Allocator.Temp);
                for (int i = 0; i < n && entities.Length > 0; i++)
                {
                    int pick = _rng.NextInt(entities.Length);
                    state.EntityManager.AddComponentData(entities[pick], new HordeDying());
                    entities[pick] = entities[entities.Length - 1];
                    entities = entities.GetSubArray(0, entities.Length - 1);
                }
            }

            float dt = SystemAPI.Time.DeltaTime;
            var ecb = new EntityCommandBuffer(Unity.Collections.Allocator.Temp);
            foreach (var (dying, anim, vel, entity) in
                     SystemAPI.Query<RefRW<HordeDying>, RefRW<HordeAnimator>, RefRW<HordeVelocity>>().WithEntityAccess())
            {
                dying.ValueRW.Elapsed += dt;
                vel.ValueRW.Value = float3.zero;
                anim.ValueRW.Dissolve = math.saturate((dying.ValueRO.Elapsed - DissolveDelay) / DissolveDuration);
                if (anim.ValueRO.Dissolve >= 1f) ecb.DestroyEntity(entity);
            }
            ecb.Playback(state.EntityManager);
        }
    }
}
