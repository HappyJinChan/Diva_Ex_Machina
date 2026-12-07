using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace DEM.Horde
{
    /// <summary>
    /// ECS 雜兵攻擊 Core。規則跟 GameObject 敵人一樣（ModularEntityBrain 的攻擊名額）：
    ///
    ///   名額：GameManager.maxAttackersPerTarget 是 Core 的上限，GameObject 和 ECS 共用。
    ///         Director 每幀算出 ECS 能拿幾個（HordeBridge.CoreSlotBudget），這裡發給走到 Core 旁邊的雜兵。
    ///         持有到 attackSlotHoldSeconds 就交出去，休息一下讓給別隻。離開 Core 旁邊也交出去。
    ///   出手：只有持有名額的才出手，照原本 prefab 的數值：
    ///         槍 —— 射擊間隔、彈匣、換彈（TurretController）；出招中停火（stopTurretFire）。
    ///         近戰 —— 每 evaluationInterval 擲一次骰（chance），出招後等 cooldown，收招後至少等 globalCooldown。
    ///   沒拿到名額的不出手、不播攻擊動畫，照常站在 Core 旁邊。
    ///
    /// 命中直接記進 HordeBridge.CoreDamage，Director 每 0.25 秒對 CoreStats 結算一次。
    /// 主執行緒跑（Core 旁邊最多幾百隻，簡單迴圈就夠）。
    /// </summary>
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateAfter(typeof(HordeSteeringSystem))]
    [UpdateBefore(typeof(HordeAnimationSystem))]
    public partial struct HordeAttackSystem : ISystem
    {
        /// <summary>飛行單位離 Core 這個水平距離（公尺）內算「在 Core 旁邊」（牠們在 Core 上方盤旋，不會走到 Arrived）。</summary>
        private const float FlyerRange = 30f;
        /// <summary>名額持有到時間、交出去之後隔多久才能再拿（秒）。</summary>
        private const float RestAfterHold = 2f;

        private EntityQuery _query;
        private Random _rng;
        private int _rotate;

        public void OnCreate(ref SystemState state)
        {
            _query = SystemAPI.QueryBuilder().WithAllRW<HordeAttack>().WithAll<LocalTransform>().WithNone<HordeDying>().Build();
            _rng = new Random(0x9E3779B9u);
        }

        public void OnUpdate(ref SystemState state)
        {
            state.CompleteDependency();
            float dt = SystemAPI.Time.DeltaTime;
            bool coreOn = HordeBridge.CoreActive;
            float3 core = HordeBridge.CorePosition;
            int budget = coreOn ? math.max(0, HordeBridge.CoreSlotBudget) : 0;

            NativeArray<Entity> entities = _query.ToEntityArray(Allocator.Temp);
            NativeArray<HordeAttack> attacks = _query.ToComponentDataArray<HordeAttack>(Allocator.Temp);
            NativeArray<LocalTransform> transforms = _query.ToComponentDataArray<LocalTransform>(Allocator.Temp);
            ComponentLookup<HordeOnShip> onShip = SystemAPI.GetComponentLookup<HordeOnShip>(true);
            ComponentLookup<HordeFlyer> flyer = SystemAPI.GetComponentLookup<HordeFlyer>(true);
            ComponentLookup<HordeSquad> squad = SystemAPI.GetComponentLookup<HordeSquad>(true);
            ComponentLookup<HordeAnimator> animator = SystemAPI.GetComponentLookup<HordeAnimator>(true);

            int n = entities.Length;
            var eligible = new NativeArray<bool>(n, Allocator.Temp);
            int holders = 0;

            // 1. 誰在 Core 旁邊；持有者到期 / 離開就交出名額
            for (int i = 0; i < n; i++)
            {
                HordeAttack a = attacks[i];
                a.Rest = math.max(0f, a.Rest - dt);
                a.AnimLeft = math.max(0f, a.AnimLeft - dt);
                bool el = coreOn && NearCore(entities[i], transforms[i].Position, core, ref onShip, ref flyer, ref squad);
                eligible[i] = el;
                if (a.Slot != 0)
                {
                    a.SlotLeft -= dt;
                    if (!el) { a.Slot = 0; a.AnimLeft = 0f; }
                    else if (a.SlotLeft <= 0f) { a.Slot = 0; a.Rest = RestAfterHold; }
                    else holders++;
                }
                attacks[i] = a;
            }

            // 名額變少了（GameObject 拿走、上限調低）：多的交出去
            for (int i = 0; i < n && holders > budget; i++)
            {
                HordeAttack a = attacks[i];
                if (a.Slot == 0) continue;
                a.Slot = 0;
                a.Rest = RestAfterHold;
                attacks[i] = a;
                holders--;
            }

            // 2. 發名額。起點每幀輪替，不會老是同一批先拿到
            if (holders < budget && n > 0)
            {
                _rotate = (_rotate + 7919) % n;
                for (int k = 0; k < n && holders < budget; k++)
                {
                    int i = (_rotate + k) % n;
                    HordeAttack a = attacks[i];
                    if (a.Slot != 0 || !eligible[i] || a.Rest > 0f) continue;
                    if ((uint)a.TypeId >= (uint)HordeBridge.MaxTypes || !HordeBridge.AttackTypes[a.TypeId].Valid) continue;
                    HordeBridge.AttackType t = HordeBridge.AttackTypes[a.TypeId];
                    a.Slot = 1;
                    a.SlotLeft = t.SlotHold > 0f ? t.SlotHold : float.MaxValue;
                    // 剛拿到名額的出手時間錯開，不會一起開第一槍
                    a.GunTimer = _rng.NextFloat(0f, math.max(t.GunInterval, 0.05f));
                    a.MeleeTimer = _rng.NextFloat(0f, math.max(t.MeleeEval, 0.05f));
                    attacks[i] = a;
                    holders++;
                }
            }

            // 3. 持有名額的出手
            float4 damage = float4.zero;
            for (int i = 0; i < n; i++)
            {
                HordeAttack a = attacks[i];
                if (a.Slot == 0) continue;
                HordeBridge.AttackType t = HordeBridge.AttackTypes[a.TypeId];

                // 近戰
                if (math.any((float4)t.MeleeDamage > 0f) && a.AnimLeft <= 0f)
                {
                    a.MeleeTimer -= dt;
                    if (a.MeleeTimer <= 0f)
                    {
                        if (_rng.NextFloat() < t.MeleeChance)
                        {
                            float clip = AttackClipLength(entities[i], ref animator);
                            damage += (float4)t.MeleeDamage;
                            a.AnimLeft = clip;
                            a.MeleeTimer = math.max(t.MeleeCooldown, clip + t.MeleeGlobalCooldown);
                        }
                        else a.MeleeTimer = math.max(t.MeleeEval, 0.05f);
                    }
                }

                // 槍（出招中停火）
                if (t.GunMagazine > 0 && a.AnimLeft <= 0f)
                {
                    if (a.Ammo < 0) a.Ammo = t.GunMagazine;
                    a.GunTimer -= dt;
                    if (a.GunTimer <= 0f)
                    {
                        if (a.Ammo <= 0) a.Ammo = t.GunMagazine;   // 換彈完成
                        damage += (float4)t.GunDamage;
                        a.Ammo--;
                        a.GunTimer = a.Ammo > 0 ? t.GunInterval : t.GunReload;
                    }
                }
                attacks[i] = a;
            }

            _query.CopyFromComponentDataArray(attacks);
            HordeBridge.CoreHolders = holders;
            if (coreOn) HordeBridge.CoreDamage += (UnityEngine.Vector4)damage;
        }

        /// <summary>
        /// 在 Core 旁邊：船上的看有沒有走到目標格（Arrived）；飛行單位看隊伍是不是在打船、離 Core 夠不夠近。
        /// 地面上（還沒上船）的不算。
        /// </summary>
        private static bool NearCore(Entity e, float3 p, float3 core,
            ref ComponentLookup<HordeOnShip> onShip, ref ComponentLookup<HordeFlyer> flyer, ref ComponentLookup<HordeSquad> squad)
        {
            if (onShip.TryGetComponent(e, out HordeOnShip s)) return s.Node >= 0 && s.Arrived != 0;
            if (!flyer.HasComponent(e) || !squad.TryGetComponent(e, out HordeSquad sq)) return false;
            if ((uint)sq.Id >= (uint)HordeBridge.MaxSquads) return false;
            if ((int)HordeBridge.SquadGoals[sq.Id].w != HordeBridge.GoalShip) return false;
            return math.distance(p.xz, core.xz) < FlyerRange;
        }

        private static float AttackClipLength(Entity e, ref ComponentLookup<HordeAnimator> animator)
        {
            if (!animator.TryGetComponent(e, out HordeAnimator anim) || !anim.Clips.IsCreated) return 1f;
            ref HordeAnimClipsBlob blob = ref anim.Clips.Value;
            if ((uint)blob.AttackClip >= (uint)blob.Clips.Length) return 1f;
            return math.max(0.2f, blob.Clips[blob.AttackClip].Length);
        }
    }
}
