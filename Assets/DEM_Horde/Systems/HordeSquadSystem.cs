using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Transforms;

namespace DEM.Horde
{
    /// <summary>
    /// 統計每隊活著的隊員：平均位置、數量。寫進 HordeBridge.SquadStats，HordeSquadDirector 用來做隊伍的感測器和存活上限。
    ///
    /// 統計 job 這一幀排、下一幀開頭才收結果（Complete 很便宜，一兩千隻單執行緒加總不到 0.1 ms），
    /// 所以 Director 看到的是上一幀的數字，對 0.25 秒想一次的隊伍來說沒差。
    /// </summary>
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateAfter(typeof(HordeSteeringSystem))]
    public partial struct HordeSquadSystem : ISystem
    {
        private NativeArray<float4> _sums;
        private JobHandle _pending;
        private bool _hasPending;

        public void OnCreate(ref SystemState state)
        {
            _sums = new NativeArray<float4>(HordeBridge.MaxSquads, Allocator.Persistent);
        }

        public void OnDestroy(ref SystemState state)
        {
            _pending.Complete();
            if (_sums.IsCreated) _sums.Dispose();
        }

        public void OnUpdate(ref SystemState state)
        {
            // 收上一幀的結果
            if (_hasPending)
            {
                _pending.Complete();
                UnityEngine.Vector4[] stats = HordeBridge.SquadStats;
                for (int i = 0; i < _sums.Length; i++)
                {
                    float4 s = _sums[i];
                    stats[i] = s.w > 0f
                        ? new UnityEngine.Vector4(s.x / s.w, s.y / s.w, s.z / s.w, s.w)
                        : UnityEngine.Vector4.zero;
                }
            }

            JobHandle clear = new ClearJob { Sums = _sums }.Schedule(state.Dependency);
            state.Dependency = new SumJob { Sums = _sums }.Schedule(clear);
            _pending = state.Dependency;
            _hasPending = true;
        }

        [BurstCompile]
        private struct ClearJob : IJob
        {
            public NativeArray<float4> Sums;
            public void Execute()
            {
                for (int i = 0; i < Sums.Length; i++) Sums[i] = float4.zero;
            }
        }

        [BurstCompile]
        [WithNone(typeof(HordeDying))]
        private partial struct SumJob : IJobEntity
        {
            public NativeArray<float4> Sums;
            private void Execute(in HordeSquad squad, in LocalTransform lt)
            {
                if ((uint)squad.Id >= (uint)Sums.Length) return;
                Sums[squad.Id] += new float4(lt.Position, 1f);
            }
        }
    }
}
