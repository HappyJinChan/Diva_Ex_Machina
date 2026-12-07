using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace DEM.Horde
{
    /// <summary>
    /// 兩張移動視窗 flow field（玩家、船）。HordeFlowWindow 在主執行緒取樣出可走格子，這裡負責：
    ///   1. 視窗重建好了（Version 變了）→ 複製進 NativeArray。
    ///   2. 目標離上次算距離場的位置超過 RecomputeDistance、而且距離上次至少 RecomputeInterval 秒 → 重算距離場和方向。
    ///      船一直在動，每跨一格就重算太浪費；雜兵在遠處，目標差幾公尺看不出來。
    /// 距離場的 job 跟原型共用（FlowFieldIntegrateJob / FlowFieldDirectionJob）。
    /// </summary>
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateAfter(typeof(HordeSpawnSystem))]
    public partial struct HordeFlowWindowSystem : ISystem
    {
        private const float RecomputeDistance = 6f;
        private const float RecomputeInterval = 0.5f;

        private int _versionPlayer, _versionShip;
        private double _lastPlayer, _lastShip;

        public void OnCreate(ref SystemState state)
        {
            Entity e = state.EntityManager.CreateEntity(typeof(HordeFlowLayers));
            state.EntityManager.SetName(e, "HordeFlowLayers");
        }

        public void OnDestroy(ref SystemState state)
        {
            if (!SystemAPI.TryGetSingletonRW(out RefRW<HordeFlowLayers> layers)) return;
            state.CompleteDependency();
            Dispose(ref layers.ValueRW.Player);
            Dispose(ref layers.ValueRW.Ship);
        }

        public void OnUpdate(ref SystemState state)
        {
            ref HordeFlowLayers layers = ref SystemAPI.GetSingletonRW<HordeFlowLayers>().ValueRW;
            double now = SystemAPI.Time.ElapsedTime;
            JobHandle a = Update(ref state, ref layers.Player, HordeBridge.Windows[0], ref _versionPlayer, ref _lastPlayer, now);
            JobHandle b = Update(ref state, ref layers.Ship, HordeBridge.Windows[1], ref _versionShip, ref _lastShip, now);
            state.Dependency = JobHandle.CombineDependencies(state.Dependency, a, b);
        }

        private static JobHandle Update(ref SystemState state, ref FlowLayer layer, HordeBridge.FlowWindow w,
                                        ref int version, ref double last, double now)
        {
            if (w.Walkable == null || !w.HasTarget) return default;

            bool rebuilt = false;
            if (version != w.Version || !layer.Cost.IsCreated)
            {
                state.CompleteDependency();   // 還在讀舊陣列的 job（上一幀的 steering）先跑完
                Dispose(ref layer);
                int n = w.Dims.x * w.Dims.y;
                layer.Walkable = new NativeArray<byte>(w.Walkable, Allocator.Persistent);
                layer.Heights = new NativeArray<float>(w.Heights, Allocator.Persistent);
                layer.Cost = new NativeArray<int>(n, Allocator.Persistent);
                layer.Direction = new NativeArray<float2>(n, Allocator.Persistent);
                layer.Origin = new float2(w.Origin.x, w.Origin.y);
                layer.CellSize = w.CellSize;
                layer.Dims = new int2(w.Dims.x, w.Dims.y);
                layer.Valid = false;
                version = w.Version;
                rebuilt = true;
            }

            float2 target = new float2(w.TargetPosition.x, w.TargetPosition.z);
            bool moved = math.distancesq(target, layer.IntegratedTarget) > RecomputeDistance * RecomputeDistance;
            if (!rebuilt && !(moved && now - last >= RecomputeInterval)) return default;

            int2 cell = math.clamp((int2)math.floor((target - layer.Origin) / layer.CellSize), 0, layer.Dims - 1);
            layer.IntegratedTarget = target;
            last = now;

            // steering 上一幀排的 job 可能還在讀 Cost / Direction
            state.CompleteDependency();

            JobHandle integrate = new FlowFieldIntegrateJob
            {
                Walkable = layer.Walkable,
                Cost = layer.Cost,
                Dims = layer.Dims,
                Target = cell,
            }.Schedule();

            JobHandle dir = new FlowFieldDirectionJob
            {
                Walkable = layer.Walkable,
                Cost = layer.Cost,
                Direction = layer.Direction,
                Dims = layer.Dims,
            }.Schedule(layer.Cost.Length, 512, integrate);

            layer.Valid = true;
            return dir;
        }

        private static void Dispose(ref FlowLayer layer)
        {
            if (layer.Cost.IsCreated) layer.Cost.Dispose();
            if (layer.Direction.IsCreated) layer.Direction.Dispose();
            if (layer.Walkable.IsCreated) layer.Walkable.Dispose();
            if (layer.Heights.IsCreated) layer.Heights.Dispose();
            layer.Valid = false;
        }
    }
}
