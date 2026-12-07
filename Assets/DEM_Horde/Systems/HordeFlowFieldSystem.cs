using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace DEM.Horde
{
    /// <summary>
    /// 全部雜兵共用一張往目標流動的方向場，取代每隻各自跑 NavMeshAgent。
    ///
    /// 流程：
    ///   1. HordeFlowFieldSource 在開場時用 NavMesh 取樣出可走格子，放進 HordeBridge。
    ///   2. 目標每跨進一個新格子，就用 Dijkstra（直線 10、斜線 14）從目標格往外算距離場。
    ///   3. 再平行算出每格「往距離最小的鄰格」的方向。
    /// 雜兵只要查自己所在格子的方向，成本跟雜兵數量無關。
    /// </summary>
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateAfter(typeof(HordeSpawnSystem))]
    public partial struct HordeFlowFieldSystem : ISystem
    {
        private int _gridVersion;

        public void OnCreate(ref SystemState state)
        {
            Entity e = state.EntityManager.CreateEntity(typeof(FlowFieldData));
            state.EntityManager.SetName(e, "HordeFlowField");
        }

        public void OnDestroy(ref SystemState state)
        {
            if (!SystemAPI.TryGetSingletonRW(out RefRW<FlowFieldData> ff)) return;
            state.CompleteDependency();
            DisposeArrays(ref ff.ValueRW);
        }

        public void OnUpdate(ref SystemState state)
        {
            if (!HordeBridge.HasTarget || HordeBridge.Walkable == null) return;

            // GetSingletonRW 會先等上一幀還在讀這張場的 job（HordeSteeringSystem）跑完
            ref FlowFieldData ff = ref SystemAPI.GetSingletonRW<FlowFieldData>().ValueRW;

            if (_gridVersion != HordeBridge.GridVersion || !ff.Cost.IsCreated)
            {
                state.CompleteDependency();
                DisposeArrays(ref ff);

                int2 dims = new int2(HordeBridge.GridDims.x, HordeBridge.GridDims.y);
                int n = dims.x * dims.y;
                ff.Walkable = new NativeArray<byte>(HordeBridge.Walkable, Allocator.Persistent);
                ff.Cost = new NativeArray<int>(n, Allocator.Persistent);
                ff.Direction = new NativeArray<float2>(n, Allocator.Persistent);
                ff.Origin = new float2(HordeBridge.GridOrigin.x, HordeBridge.GridOrigin.y);
                ff.CellSize = HordeBridge.GridCellSize;
                ff.Dims = dims;
                ff.TargetCell = new int2(-1, -1);
                ff.Valid = false;
                _gridVersion = HordeBridge.GridVersion;
            }

            float3 target = HordeBridge.TargetPosition;
            int2 cell = math.clamp((int2)math.floor((target.xz - ff.Origin) / ff.CellSize), 0, ff.Dims - 1);
            if (math.all(cell == ff.TargetCell)) return;

            ff.TargetCell = cell;
            ff.Valid = true;

            JobHandle integrate = new FlowFieldIntegrateJob
            {
                Walkable = ff.Walkable,
                Cost = ff.Cost,
                Dims = ff.Dims,
                Target = cell,
            }.Schedule(state.Dependency);

            state.Dependency = new FlowFieldDirectionJob
            {
                Walkable = ff.Walkable,
                Cost = ff.Cost,
                Direction = ff.Direction,
                Dims = ff.Dims,
            }.Schedule(ff.Cost.Length, 512, integrate);
        }

        private static void DisposeArrays(ref FlowFieldData ff)
        {
            if (ff.Cost.IsCreated) ff.Cost.Dispose();
            if (ff.Direction.IsCreated) ff.Direction.Dispose();
            if (ff.Walkable.IsCreated) ff.Walkable.Dispose();
            ff.Valid = false;
        }
    }

    /// <summary>Dijkstra 距離場。斜走時兩側都要可走，避免切牆角。</summary>
    [BurstCompile]
    internal struct FlowFieldIntegrateJob : IJob
    {
        [ReadOnly] public NativeArray<byte> Walkable;
        public NativeArray<int> Cost;
        public int2 Dims;
        public int2 Target;

        public void Execute()
        {
            for (int i = 0; i < Cost.Length; i++) Cost[i] = int.MaxValue;

            var heap = new NativeList<int2>(4096, Allocator.Temp); // x = cost, y = index
            int t = Target.y * Dims.x + Target.x;
            Cost[t] = 0;
            HeapPush(ref heap, new int2(0, t));

            while (heap.Length > 0)
            {
                int2 top = HeapPop(ref heap);
                if (top.x != Cost[top.y]) continue; // 舊的項目，已經有更短的路徑

                int cx = top.y % Dims.x;
                int cy = top.y / Dims.x;

                for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0) continue;
                    int nx = cx + dx, ny = cy + dy;
                    if (nx < 0 || ny < 0 || nx >= Dims.x || ny >= Dims.y) continue;

                    int ni = ny * Dims.x + nx;
                    if (Walkable[ni] == 0) continue;

                    bool diagonal = dx != 0 && dy != 0;
                    if (diagonal && (Walkable[cy * Dims.x + nx] == 0 || Walkable[ny * Dims.x + cx] == 0)) continue;

                    int nc = top.x + (diagonal ? 14 : 10);
                    if (nc < Cost[ni])
                    {
                        Cost[ni] = nc;
                        HeapPush(ref heap, new int2(nc, ni));
                    }
                }
            }
        }

        private static void HeapPush(ref NativeList<int2> heap, int2 item)
        {
            heap.Add(item);
            int i = heap.Length - 1;
            while (i > 0)
            {
                int parent = (i - 1) >> 1;
                if (heap[parent].x <= item.x) break;
                heap[i] = heap[parent];
                i = parent;
            }
            heap[i] = item;
        }

        private static int2 HeapPop(ref NativeList<int2> heap)
        {
            int2 result = heap[0];
            int2 last = heap[heap.Length - 1];
            heap.RemoveAt(heap.Length - 1);
            int count = heap.Length;
            if (count == 0) return result;

            int i = 0;
            while (true)
            {
                int child = i * 2 + 1;
                if (child >= count) break;
                if (child + 1 < count && heap[child + 1].x < heap[child].x) child++;
                if (heap[child].x >= last.x) break;
                heap[i] = heap[child];
                i = child;
            }
            heap[i] = last;
            return result;
        }
    }

    /// <summary>每格指向距離最小的鄰格。</summary>
    [BurstCompile]
    internal struct FlowFieldDirectionJob : IJobParallelFor
    {
        [ReadOnly] public NativeArray<byte> Walkable;
        [ReadOnly] public NativeArray<int> Cost;
        [WriteOnly] public NativeArray<float2> Direction;
        public int2 Dims;

        public void Execute(int i)
        {
            int c = Cost[i];
            if (c == 0 || c == int.MaxValue)
            {
                Direction[i] = float2.zero;
                return;
            }

            int cx = i % Dims.x;
            int cy = i / Dims.x;
            int best = c;
            float2 bestDir = float2.zero;

            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dy == 0) continue;
                int nx = cx + dx, ny = cy + dy;
                if (nx < 0 || ny < 0 || nx >= Dims.x || ny >= Dims.y) continue;

                bool diagonal = dx != 0 && dy != 0;
                if (diagonal && (Walkable[cy * Dims.x + nx] == 0 || Walkable[ny * Dims.x + cx] == 0)) continue;

                int nc = Cost[ny * Dims.x + nx];
                if (nc < best)
                {
                    best = nc;
                    bestDir = math.normalize(new float2(dx, dy));
                }
            }

            Direction[i] = bestDir;
        }
    }
}
