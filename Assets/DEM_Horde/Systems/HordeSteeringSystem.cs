using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace DEM.Horde
{
    /// <summary>
    /// 雜兵的移動：flow field 方向 + 鄰居推擠 + 撞牆滑動 + 貼地，全部 Burst 平行跑。
    ///
    /// 取代 GameObject 版本裡最貴的幾件事：
    ///   PhysX Rigidbody 和敵人之間的碰撞回呼 → 空間雜湊推擠（O(N)，每隻最多看 MaxNeighbors 個鄰居）
    ///   貼地和陡坡的 Raycast             → 地形高度圖雙線性取樣
    ///   每隻各自的 NavMesh 尋路           → 查共用的 flow field
    ///
    /// 兩個 job 都用同一個 _units 查詢排程，[EntityIndexInQuery] 的編號才會一致。
    ///
    /// 有 HordeSquad 的（遊戲場景）照隊伍目標走：
    ///   跟玩家 / 跟船 → 在那張移動視窗裡就查 flow field，視窗外直線朝目標；
    ///   固定點 → 直線；原地 → 不動（只推擠）。
    ///   高度：視窗裡用 NavMesh 取樣的高度，視窗外用粗高度圖。飛行單位（HordeFlyer）不看 flow field、
    ///   維持離地高度，轉彎時依迴轉率傾斜（數字跟 FalconMovement 一樣）。
    /// 沒有 HordeSquad 的（原型場景）照舊跟 HordeBridge.TargetPosition 和原型的 flow field。
    ///
    /// 船上（HordeOnShip.Node ≥ 0）：在船的本地座標照分層 flow field 走向 Core，高度用所在節點那一層，
    /// 算完換回世界座標，船怎麼開都貼著甲板。登船模式的隊員走到登船口附近就切換成船上模式。
    /// 飛行單位在船上方時，以最上層甲板當地面。推擠只算高度差 3 m 內的鄰居（上下兩層甲板不互推）。
    /// </summary>
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateAfter(typeof(HordeFlowFieldSystem))]
    [UpdateBefore(typeof(TransformSystemGroup))]
    public partial struct HordeSteeringSystem : ISystem
    {
        private EntityQuery _units;

        private NativeArray<float> _heights;
        private int _heightVersion;

        // flow field 還沒準備好時塞給 job 的假陣列（job 不接受沒配置的 NativeArray）
        private NativeArray<int> _dummyCost;
        private NativeArray<float2> _dummyDir;
        private NativeArray<byte> _dummyWalkable;
        private NativeArray<float> _dummyHeights;

        private NativeArray<float> _coarse;
        private NativeArray<float4> _goals;
        private int _coarseVersion;

        // 船上的分層 flow field（HordeBridge.Ship* 換了才重新複製）
        private NativeArray<int> _shipColStart;
        private NativeArray<float> _shipHeight;
        private NativeArray<byte> _shipDir;
        private NativeArray<int> _shipCost;
        private NativeArray<float3> _shipDocks;
        private NativeArray<float3> _shipTops;
        private int _shipVersion;

        public void OnCreate(ref SystemState state)
        {
            _units = SystemAPI.QueryBuilder()
                .WithAllRW<LocalTransform, HordeVelocity>()
                .WithAll<HordeUnit>()
                .WithNone<HordeDying>()   // 死亡中的不動、也不參與推擠
                .Build();

            _heights = new NativeArray<float>(4, Allocator.Persistent);
            _dummyCost = new NativeArray<int>(1, Allocator.Persistent);
            _dummyDir = new NativeArray<float2>(1, Allocator.Persistent);
            _dummyWalkable = new NativeArray<byte>(1, Allocator.Persistent);
            _dummyHeights = new NativeArray<float>(1, Allocator.Persistent);
            _coarse = new NativeArray<float>(4, Allocator.Persistent);
            _goals = new NativeArray<float4>(HordeBridge.MaxSquads, Allocator.Persistent);
            _shipColStart = new NativeArray<int>(2, Allocator.Persistent);
            _shipHeight = new NativeArray<float>(1, Allocator.Persistent);
            _shipDir = new NativeArray<byte>(1, Allocator.Persistent);
            _shipCost = new NativeArray<int>(1, Allocator.Persistent);
            _shipDocks = new NativeArray<float3>(HordeBridge.MaxBoardPoints, Allocator.Persistent);
            _shipTops = new NativeArray<float3>(HordeBridge.MaxBoardPoints, Allocator.Persistent);

            state.RequireForUpdate<HordeConfig>();
            state.RequireForUpdate(_units);
        }

        public void OnDestroy(ref SystemState state)
        {
            state.CompleteDependency();
            if (_heights.IsCreated) _heights.Dispose();
            if (_dummyCost.IsCreated) _dummyCost.Dispose();
            if (_dummyDir.IsCreated) _dummyDir.Dispose();
            if (_dummyWalkable.IsCreated) _dummyWalkable.Dispose();
            if (_dummyHeights.IsCreated) _dummyHeights.Dispose();
            if (_coarse.IsCreated) _coarse.Dispose();
            if (_goals.IsCreated) _goals.Dispose();
            if (_shipColStart.IsCreated) _shipColStart.Dispose();
            if (_shipHeight.IsCreated) _shipHeight.Dispose();
            if (_shipDir.IsCreated) _shipDir.Dispose();
            if (_shipCost.IsCreated) _shipCost.Dispose();
            if (_shipDocks.IsCreated) _shipDocks.Dispose();
            if (_shipTops.IsCreated) _shipTops.Dispose();
        }

        public void OnUpdate(ref SystemState state)
        {
            HordeConfig config = SystemAPI.GetSingleton<HordeConfig>();
            FlowFieldData ff = SystemAPI.GetSingleton<FlowFieldData>();

            // 地形高度圖換了才重新複製
            if (HordeBridge.Heights != null && _heightVersion != HordeBridge.HeightVersion)
            {
                state.CompleteDependency();
                _heights.Dispose();
                _heights = new NativeArray<float>(HordeBridge.Heights, Allocator.Persistent);
                _heightVersion = HordeBridge.HeightVersion;
            }

            if (HordeBridge.CoarseHeights != null && _coarseVersion != HordeBridge.CoarseVersion)
            {
                state.CompleteDependency();
                _coarse.Dispose();
                _coarse = new NativeArray<float>(HordeBridge.CoarseHeights, Allocator.Persistent);
                _coarseVersion = HordeBridge.CoarseVersion;
            }

            if (HordeBridge.ShipColStart != null && _shipVersion != HordeBridge.ShipVersion)
            {
                state.CompleteDependency();
                _shipColStart.Dispose();
                _shipHeight.Dispose();
                _shipDir.Dispose();
                _shipCost.Dispose();
                _shipColStart = new NativeArray<int>(HordeBridge.ShipColStart, Allocator.Persistent);
                _shipHeight = new NativeArray<float>(HordeBridge.ShipNodeHeight, Allocator.Persistent);
                _shipDir = new NativeArray<byte>(HordeBridge.ShipNodeDir, Allocator.Persistent);
                _shipCost = new NativeArray<int>(HordeBridge.ShipNodeCost, Allocator.Persistent);
                _shipVersion = HordeBridge.ShipVersion;
            }

            // 上船點：Director 寫的（坡道腳 + 登船口），沒有就用烘焙檔裡的登船口。每幀複製（最多 32 個）
            bool fromDirector = HordeBridge.ShipBoardCount > 0;
            int boardCount = fromDirector ? HordeBridge.ShipBoardCount : HordeBridge.ShipDockCount;
            boardCount = math.min(boardCount, _shipDocks.Length);
            for (int i = 0; i < boardCount; i++)
            {
                _shipDocks[i] = fromDirector ? HordeBridge.ShipBoardPoints[i] : HordeBridge.ShipDocksLocal[i];
                _shipTops[i] = fromDirector ? HordeBridge.ShipBoardTops[i] : HordeBridge.ShipDocksLocal[i];
            }

            HordeFlowLayers layers = SystemAPI.GetSingleton<HordeFlowLayers>();

            // 隊伍目標：每幀從 Director 寫的 managed 陣列複製一份（2048 個 float4）。
            // 用系統自己的 Persistent 陣列（WorldUpdateAllocator 配的陣列在 Burst job 裡讀會 NullReference）；
            // 覆寫前先等上一幀還在讀它的 job 跑完（算繪本來就會等，幾乎不花時間）。
            state.CompleteDependency();
            UnityEngine.Vector4[] src = HordeBridge.SquadGoals;
            for (int i = 0; i < src.Length; i++) _goals[i] = src[i];

            int count = _units.CalculateEntityCount();
            float invCell = 1f / math.max(0.01f, config.NeighborCellSize);

            var positions = CollectionHelper.CreateNativeArray<float3>(count, state.WorldUpdateAllocator);
            var hash = new NativeParallelMultiHashMap<int, int>(count, state.WorldUpdateAllocator);

            state.Dependency = new HordeGatherJob
            {
                Positions = positions,
                Hash = hash.AsParallelWriter(),
                InvCell = invCell,
            }.ScheduleParallel(_units, state.Dependency);

            bool hasFlow = ff.Valid && ff.Cost.IsCreated;

            state.Dependency = new HordeSteerJob
            {
                Positions = positions,
                Hash = hash,
                InvCell = invCell,

                HasFlow = hasFlow,
                FlowCost = hasFlow ? ff.Cost : _dummyCost,
                FlowDir = hasFlow ? ff.Direction : _dummyDir,
                Walkable = hasFlow ? ff.Walkable : _dummyWalkable,
                FlowOrigin = ff.Origin,
                FlowCellSize = ff.CellSize,
                FlowDims = ff.Dims,

                HasTarget = HordeBridge.HasTarget,
                Target = HordeBridge.TargetPosition,

                Ground = new HordeHeightField
                {
                    Heights = _heights,
                    Res = HordeBridge.HeightRes,
                    Origin = new float2(HordeBridge.HeightOrigin.x, HordeBridge.HeightOrigin.y),
                    Size = new float2(HordeBridge.HeightSize.x, HordeBridge.HeightSize.y),
                    Valid = _heightVersion != 0 && HordeBridge.Heights != null,
                },

                SquadLookup = SystemAPI.GetComponentLookup<HordeSquad>(true),
                OnShipLookup = SystemAPI.GetComponentLookup<HordeOnShip>(false),
                Ship = new HordeShipField
                {
                    ColStart = _shipColStart,
                    Height = _shipHeight,
                    Dir = _shipDir,
                    Cost = _shipCost,
                    Docks = _shipDocks,
                    DockCount = boardCount,
                    Tops = _shipTops,
                    Dims = new int2(HordeBridge.ShipDims.x, HordeBridge.ShipDims.y),
                    Origin = new float2(HordeBridge.ShipOrigin.x, HordeBridge.ShipOrigin.y),
                    Cell = HordeBridge.ShipCell,
                    Climb = HordeBridge.ShipClimb,
                    Valid = _shipVersion != 0 && HordeBridge.ShipActive && HordeBridge.ShipColStart != null,
                    Pos = HordeBridge.ShipPosition,
                    Rot = HordeBridge.ShipRotation,
                    InvRot = math.inverse((quaternion)HordeBridge.ShipRotation),
                },
                FlyerLookup = SystemAPI.GetComponentLookup<HordeFlyer>(false),
                Goals = _goals,
                PlayerLayer = Sanitize(layers.Player),
                ShipLayer = Sanitize(layers.Ship),
                Coarse = new HordeCoarseField
                {
                    Heights = _coarse,
                    Res = new int2(HordeBridge.CoarseRes.x, HordeBridge.CoarseRes.y),
                    Origin = new float2(HordeBridge.CoarseOrigin.x, HordeBridge.CoarseOrigin.y),
                    Cell = HordeBridge.CoarseCell,
                    Valid = _coarseVersion != 0 && HordeBridge.CoarseHeights != null,
                },

                Dt = math.min(SystemAPI.Time.DeltaTime, 0.05f),
                ArriveRadius = config.ArriveRadius,
                BoardRadius = math.max(6f, config.ArriveRadius + 3f),
                SeparationStrength = config.SeparationStrength,
                MaxNeighbors = math.max(1, config.MaxNeighbors),
            }.ScheduleParallel(_units, state.Dependency);
        }

        internal static int CellHash(int2 cell) => (int)math.hash(cell);

        /// <summary>還沒建好的視窗塞假陣列（job 不接受沒配置的 NativeArray），Valid = false 就不會被讀。</summary>
        private FlowLayer Sanitize(FlowLayer l)
        {
            if (l.Valid && l.Cost.IsCreated) return l;
            return new FlowLayer
            {
                Cost = _dummyCost, Direction = _dummyDir, Walkable = _dummyWalkable, Heights = _dummyHeights,
                Valid = false,
            };
        }
    }

    /// <summary>收集位置並丟進空間雜湊。</summary>
    [BurstCompile]
    internal partial struct HordeGatherJob : IJobEntity
    {
        [NativeDisableParallelForRestriction] public NativeArray<float3> Positions;
        public NativeParallelMultiHashMap<int, int>.ParallelWriter Hash;
        public float InvCell;

        private void Execute([EntityIndexInQuery] int index, in LocalTransform lt)
        {
            Positions[index] = lt.Position;
            int2 cell = (int2)math.floor(lt.Position.xz * InvCell);
            Hash.Add(HordeSteeringSystem.CellHash(cell), index);
        }
    }

    [BurstCompile]
    internal partial struct HordeSteerJob : IJobEntity
    {
        [ReadOnly] public NativeArray<float3> Positions;
        [ReadOnly] public NativeParallelMultiHashMap<int, int> Hash;
        public float InvCell;

        public bool HasFlow;
        [ReadOnly] public NativeArray<int> FlowCost;
        [ReadOnly] public NativeArray<float2> FlowDir;
        [ReadOnly] public NativeArray<byte> Walkable;
        public float2 FlowOrigin;
        public float FlowCellSize;
        public int2 FlowDims;

        public bool HasTarget;
        public float3 Target;

        public HordeHeightField Ground;

        [ReadOnly] public ComponentLookup<HordeSquad> SquadLookup;
        [NativeDisableParallelForRestriction] public ComponentLookup<HordeFlyer> FlyerLookup;   // 每隻只寫自己的
        [NativeDisableParallelForRestriction] public ComponentLookup<HordeOnShip> OnShipLookup; // 每隻只寫自己的
        public HordeShipField Ship;
        [ReadOnly] public NativeArray<float4> Goals;
        public FlowLayer PlayerLayer;
        public FlowLayer ShipLayer;
        public HordeCoarseField Coarse;

        public float Dt;
        public float ArriveRadius;
        public float BoardRadius;
        public float SeparationStrength;
        public int MaxNeighbors;

        private void Execute(Entity entity, [EntityIndexInQuery] int index, ref LocalTransform lt, ref HordeVelocity vel, in HordeUnit unit)
        {
            float3 p = Positions[index];
            bool inSquad = SquadLookup.TryGetComponent(entity, out HordeSquad squad);
            bool flyer = FlyerLookup.HasComponent(entity);

            // ── 船上 / 登船 ──
            bool hasShip = !flyer && OnShipLookup.HasComponent(entity);
            HordeOnShip onShip = hasShip ? OnShipLookup[entity] : default;
            if (hasShip)
            {
                int was = onShip.Node;
                if (!Ship.Valid) onShip.Node = -1;                                                  // 沒有船（或資料）：當地面
                else if (onShip.Node == -2) onShip.Node = Ship.NearestNode(Ship.ToLocal(p), 2, 3f);  // 在船上降級的
                else if (onShip.Node == -1 && inSquad && GoalMode(squad) == HordeBridge.GoalBoard)
                    onShip.Node = Ship.TryBoard(p, BoardRadius);
                if (was < 0 && onShip.Node >= 0)
                {
                    // 剛上船：本地座標就是這一刻的位置（可能還在坡道底下的地面上）。
                    // 不在節點那一格的話，ShipMove 會先朝節點走、高度平滑升上去（爬坡道），到了才照 flow field 走。
                    onShip.Local = Ship.ToLocal(p);
                }
                onShip.Arrived = 0;
            }
            bool shipMode = hasShip && onShip.Node >= 0;

            // ── 想去的方向 ──
            float2 desired = float2.zero;
            if (shipMode)
                desired = ShipDesired(onShip, squad, inSquad, unit);
            else if (inSquad)
                desired = SquadDesired(p, squad, flyer, unit);
            else if (HasTarget)
            {
                float2 toTarget = Target.xz - p.xz;
                float dist = math.length(toTarget);
                if (dist > ArriveRadius)
                {
                    float2 dir = float2.zero;
                    if (HasFlow && TryCellIndex(p.xz, out int ci) && FlowCost[ci] != int.MaxValue)
                        dir = FlowDir[ci];

                    // 目標格、走不到的格子、或在格子外：直接朝目標
                    if (math.lengthsq(dir) < 1e-4f) dir = toTarget / dist;

                    desired = dir * unit.MaxSpeed;
                }
            }

            // ── 推擠：只看周圍 3×3 雜湊格 ──
            float2 push = float2.zero;
            float minDist = unit.Radius * 2f;
            float minDistSq = minDist * minDist;
            int2 baseCell = (int2)math.floor(p.xz * InvCell);
            int seen = 0;

            for (int dy = -1; dy <= 1 && seen < MaxNeighbors; dy++)
            for (int dx = -1; dx <= 1 && seen < MaxNeighbors; dx++)
            {
                int key = HordeSteeringSystem.CellHash(baseCell + new int2(dx, dy));
                if (!Hash.TryGetFirstValue(key, out int other, out var it)) continue;
                do
                {
                    if (other == index) continue;
                    seen++;
                    if (math.abs(Positions[other].y - p.y) > 3f) continue;   // 上下兩層甲板不互推

                    float2 d = p.xz - Positions[other].xz;
                    float dSq = math.lengthsq(d);
                    if (dSq >= minDistSq) continue;

                    if (dSq < 1e-6f)
                    {
                        // 完全重疊（剛生出來時常見）：用編號決定一個固定方向推開
                        float a = (index * 2.39996f) % (2f * math.PI);
                        push += new float2(math.cos(a), math.sin(a));
                    }
                    else
                    {
                        float dd = math.sqrt(dSq);
                        push += d / dd * (1f - dd / minDist);
                    }
                }
                while (seen < MaxNeighbors && Hash.TryGetNextValue(out other, ref it));
            }

            // ── 速度 ──
            float2 v = vel.Value.xz;
            float2 targetV = desired + push * SeparationStrength;
            v = MoveTowards(v, targetV, unit.Acceleration * Dt);

            float maxV = unit.MaxSpeed * 1.5f;
            float vSq = math.lengthsq(v);
            if (vSq > maxV * maxV) v *= maxV / math.sqrt(vSq);

            if (shipMode)
            {
                ShipMove(ref lt, ref vel, ref onShip, p, v, unit);
                OnShipLookup[entity] = onShip;
                return;
            }
            if (hasShip) OnShipLookup[entity] = onShip;

            // ── 移動 + 撞牆沿軸滑動 ──
            float2 np = p.xz + v * Dt;
            if (inSquad)
            {
                if (!flyer && !SquadWalkable(np))
                {
                    float2 tryX = new float2(np.x, p.z);
                    float2 tryZ = new float2(p.x, np.y);
                    if (SquadWalkable(tryX)) { np = tryX; v.y = 0f; }
                    else if (SquadWalkable(tryZ)) { np = tryZ; v.x = 0f; }
                    else { np = p.xz; v = float2.zero; }
                }
                FinishSquad(entity, ref lt, ref vel, p, np, v, flyer);
                return;
            }
            if (!IsWalkable(np))
            {
                float2 tryX = new float2(np.x, p.z);
                float2 tryZ = new float2(p.x, np.y);
                if (IsWalkable(tryX)) { np = tryX; v.y = 0f; }
                else if (IsWalkable(tryZ)) { np = tryZ; v.x = 0f; }
                else { np = p.xz; v = float2.zero; }
            }

            // ── 貼地 ──
            float y = Ground.TrySample(np, out float h) ? h : p.y;

            lt.Position = new float3(np.x, y, np.y);
            if (math.lengthsq(v) > 0.04f)
            {
                quaternion look = quaternion.LookRotationSafe(new float3(v.x, 0f, v.y), math.up());
                lt.Rotation = math.slerp(lt.Rotation, look, math.saturate(10f * Dt));
            }
            vel.Value = new float3(v.x, 0f, v.y);
        }

        // ═══════════ 船上 ═══════════

        private int GoalMode(HordeSquad squad) =>
            (uint)squad.Id < (uint)Goals.Length ? (int)Goals[squad.Id].w : HordeBridge.GoalHold;

        /// <summary>船上：照分層 flow field 往 Core 走（世界方向 × 速度）。隊伍原地不動時也停。</summary>
        private float2 ShipDesired(HordeOnShip onShip, HordeSquad squad, bool inSquad, HordeUnit unit)
        {
            if (inSquad && GoalMode(squad) == HordeBridge.GoalHold) return float2.zero;
            int cost = Ship.Cost[onShip.Node];
            if (cost == 0) return float2.zero;                 // 目標格：停下來打（Arrived 在 ShipMove 設）
            float2 dir = Ship.DirVector(onShip.Node);
            if (math.lengthsq(dir) < 1e-4f) return float2.zero; // 走不到 Core 的孤島
            float slow = math.saturate(cost / 80f);             // 離目標 8 格內開始減速
            return Ship.DirToWorld(dir) * unit.MaxSpeed * math.max(slow, 0.2f);
        }

        /// <summary>船上移動：在本地座標換節點（下一格高度差太大或沒有 NavMesh 就沿軸滑、再不行停住），高度用節點那一層。</summary>
        private void ShipMove(ref LocalTransform lt, ref HordeVelocity vel, ref HordeOnShip onShip, float3 p, float2 v, HordeUnit unit)
        {
            float3 l = onShip.Local;   // 不從世界座標反推（見 HordeOnShip）
            if (!Ship.InNodeColumn(onShip.Node, l.xz))
            {
                // 爬坡道：還沒走到上船節點那一格，直線朝它走、高度照剩下的距離比例升上去
                float2 target = Ship.CellCenter(onShip.Node);
                float2 to2 = target - l.xz;
                float dist = math.length(to2);
                float step = unit.MaxSpeed * 0.6f * Dt;
                float th = Ship.Height[onShip.Node];
                float3 nl;
                if (dist <= step || dist < 1e-3f) nl = new float3(target.x, th, target.y);
                else
                {
                    float2 nxz = l.xz + to2 / dist * step;
                    nl = new float3(nxz.x, l.y + (th - l.y) * (step / dist), nxz.y);
                }
                onShip.Local = nl;
                onShip.Arrived = 0;
                lt.Position = Ship.ToWorld(nl);
                float2 wv = Ship.DirToWorld(dist > 1e-3f ? to2 / dist : float2.zero) * unit.MaxSpeed * 0.6f;
                if (math.lengthsq(wv) > 0.04f)
                {
                    quaternion look = quaternion.LookRotationSafe(new float3(wv.x, 0f, wv.y), math.up());
                    lt.Rotation = math.slerp(lt.Rotation, look, math.saturate(10f * Dt));
                }
                vel.Value = new float3(wv.x, 0f, wv.y);
                return;
            }
            float h = Ship.Height[onShip.Node];
            float2 vl = Ship.DirToLocal(v);
            float2 to = l.xz + vl * Dt;

            int node = Ship.Step(h, l.xz, to);
            if (node < 0)
            {
                float2 tryX = new float2(to.x, l.z), tryZ = new float2(l.x, to.y);
                if ((node = Ship.Step(h, l.xz, tryX)) >= 0) { to = tryX; vl.y = 0f; }
                else if ((node = Ship.Step(h, l.xz, tryZ)) >= 0) { to = tryZ; vl.x = 0f; }
                else { to = l.xz; vl = float2.zero; node = onShip.Node; }
                v = Ship.DirToWorld(vl);
            }

            onShip.Node = node;
            onShip.Arrived = (byte)(Ship.Cost[node] == 0 ? 1 : 0);
            onShip.Local = new float3(to.x, Ship.Height[node], to.y);
            lt.Position = Ship.ToWorld(onShip.Local);
            if (math.lengthsq(v) > 0.04f)
            {
                quaternion look = quaternion.LookRotationSafe(new float3(v.x, 0f, v.y), math.up());
                lt.Rotation = math.slerp(lt.Rotation, look, math.saturate(10f * Dt));
            }
            vel.Value = new float3(v.x, 0f, v.y);   // 相對船的速度（動畫用；跟著船走的部分由換算世界座標帶過去）
        }

        // ═══════════ 隊伍（遊戲場景） ═══════════

        private float2 SquadDesired(float3 p, HordeSquad squad, bool flyer, HordeUnit unit)
        {
            if ((uint)squad.Id >= (uint)Goals.Length) return float2.zero;
            float4 goal = Goals[squad.Id];
            int mode = (int)goal.w;
            if (mode == HordeBridge.GoalHold) return float2.zero;

            float2 toTarget = goal.xz - p.xz;
            float dist = math.length(toTarget);
            // 登船的目標只是路上的轉角 / 接近點 / 登船口，跟著船在動：不停、不減速，
            // 不然會一直落後目標十幾公尺（減速區 8 m + 船速 15 m/s），永遠「走不到」
            if (mode == HordeBridge.GoalBoard)
                return dist > 1e-3f ? toTarget / dist * unit.MaxSpeed : float2.zero;
            if (dist <= ArriveRadius) return float2.zero;

            float2 dir = float2.zero;
            if (!flyer && (mode == HordeBridge.GoalPlayer || mode == HordeBridge.GoalShip))
            {
                FlowLayer layer = mode == HordeBridge.GoalPlayer ? PlayerLayer : ShipLayer;
                if (layer.TryCellIndex(p.xz, out int ci) && layer.Cost[ci] != int.MaxValue)
                    dir = layer.Direction[ci];
            }
            // 視窗外、目標格、走不到的格子、飛行單位、固定點、登船：直線朝目標
            if (math.lengthsq(dir) < 1e-4f) dir = toTarget / dist;

            // 接近目標時減速，不要整群衝過頭再折返
            float slow = math.saturate((dist - ArriveRadius) / 8f);
            return dir * unit.MaxSpeed * math.max(slow, 0.2f);
        }

        /// <summary>落在某張視窗裡就看那張的可走格子；兩張都沒涵蓋（遠處）一律可走。</summary>
        private bool SquadWalkable(float2 xz)
        {
            if (PlayerLayer.TryCellIndex(xz, out int i)) return PlayerLayer.Walkable[i] != 0;
            if (ShipLayer.TryCellIndex(xz, out int j)) return ShipLayer.Walkable[j] != 0;
            return true;
        }

        private float GroundHeight(float2 xz, float fallback)
        {
            if (PlayerLayer.TryCellIndex(xz, out int i) && PlayerLayer.Walkable[i] != 0) return PlayerLayer.Heights[i];
            if (ShipLayer.TryCellIndex(xz, out int j) && ShipLayer.Walkable[j] != 0) return ShipLayer.Heights[j];
            if (Coarse.TrySample(xz, out float h)) return h;
            if (Ground.TrySample(xz, out float g)) return g;
            return fallback;
        }

        private void FinishSquad(Entity entity, ref LocalTransform lt, ref HordeVelocity vel, float3 p, float2 np, float2 v, bool flyer)
        {
            if (!flyer)
            {
                float y = GroundHeight(np, p.y);
                lt.Position = new float3(np.x, y, np.y);
                if (math.lengthsq(v) > 0.04f)
                {
                    quaternion look = quaternion.LookRotationSafe(new float3(v.x, 0f, v.y), math.up());
                    lt.Rotation = math.slerp(lt.Rotation, look, math.saturate(10f * Dt));
                }
                vel.Value = new float3(v.x, 0f, v.y);
                return;
            }

            // 飛行：離地高度往目標高度靠（FalconMovement 的 maxVerticalSpeed 15 m/s）
            HordeFlyer f = FlyerLookup[entity];
            float groundY = GroundHeight(np, p.y - f.HoverHeight);
            if (Ship.Valid)
            {
                // 船上方：以最上層甲板當地面，不要飛進船身
                float3 nl = Ship.ToLocal(new float3(np.x, p.y, np.y));
                if (Ship.TryTop(nl.xz, out float top)) groundY = math.max(groundY, Ship.ToWorld(new float3(nl.x, top, nl.z)).y);
            }
            float wantY = groundY + f.HoverHeight;
            float ny = p.y + math.clamp(wantY - p.y, -15f * Dt, 15f * Dt);
            lt.Position = new float3(np.x, ny, np.y);

            // 朝向：往速度方向轉；迴轉率換算成傾斜角（跟 FalconMovement.RotateMesh / UpdateBank 一樣，負號 = 往內側傾）
            float yaw = f.PrevYaw;
            if (math.lengthsq(v) > 0.04f)
            {
                float targetYaw = math.atan2(v.x, v.y);
                float delta = DeltaAngle(yaw, targetYaw);
                yaw += delta * math.saturate(4f * Dt);
            }
            float rate = math.degrees(DeltaAngle(f.PrevYaw, yaw)) / math.max(Dt, 1e-4f);
            float targetBank = math.clamp(-rate * f.BankPerDegPerSec, -f.MaxBank, f.MaxBank);
            f.Bank = math.lerp(f.Bank, targetBank, math.saturate(5f * Dt));
            f.PrevYaw = yaw;
            FlyerLookup[entity] = f;

            lt.Rotation = math.mul(quaternion.RotateY(yaw), quaternion.RotateZ(math.radians(f.Bank)));
            vel.Value = new float3(v.x, 0f, v.y);
        }

        private static float DeltaAngle(float from, float to)
        {
            float d = (to - from) % (2f * math.PI);
            if (d > math.PI) d -= 2f * math.PI;
            if (d < -math.PI) d += 2f * math.PI;
            return d;
        }

        private bool TryCellIndex(float2 xz, out int index)
        {
            int2 c = (int2)math.floor((xz - FlowOrigin) / FlowCellSize);
            if (math.any(c < 0) || math.any(c >= FlowDims)) { index = -1; return false; }
            index = c.y * FlowDims.x + c.x;
            return true;
        }

        /// <summary>格子外一律當成可走；原型的 flow field 只涵蓋測試地形。</summary>
        private bool IsWalkable(float2 xz)
        {
            if (!HasFlow) return true;
            return !TryCellIndex(xz, out int i) || Walkable[i] != 0;
        }

        private static float2 MoveTowards(float2 current, float2 target, float maxDelta)
        {
            float2 delta = target - current;
            float len = math.length(delta);
            return len <= maxDelta || len < 1e-5f ? target : current + delta / len * maxDelta;
        }
    }
}
