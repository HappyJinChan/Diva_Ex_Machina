using Unity.Collections;
using Unity.Mathematics;

namespace DEM.Horde
{
    /// <summary>
    /// 給 job 用的地形高度圖取樣。取代每隻雜兵每步打一道往下的 Raycast。
    /// 雙線性內插，跟 Terrain.SampleHeight 的結果在格點之間會有些微差異，對貼地來說夠用。
    /// </summary>
    public struct HordeHeightField
    {
        [ReadOnly] public NativeArray<float> Heights;
        public int Res;
        public float2 Origin;
        public float2 Size;
        public bool Valid;

        public bool TrySample(float2 xz, out float height)
        {
            height = 0f;
            if (!Valid) return false;

            float2 uv = (xz - Origin) / Size;
            if (math.any(uv < 0f) || math.any(uv > 1f)) return false;

            float2 g = uv * (Res - 1);
            int2 i0 = math.min((int2)math.floor(g), new int2(Res - 2));
            float2 f = g - i0;

            int idx = i0.y * Res + i0.x;
            float a = Heights[idx];
            float b = Heights[idx + 1];
            float c = Heights[idx + Res];
            float d = Heights[idx + Res + 1];

            height = math.lerp(math.lerp(a, b, f.x), math.lerp(c, d, f.x), f.y);
            return true;
        }
    }

    /// <summary>整張地圖的粗高度圖（HordeCoarseHeightSource），給 job 用的雙線性取樣。</summary>
    public struct HordeCoarseField
    {
        [ReadOnly] public NativeArray<float> Heights;
        public int2 Res;
        public float2 Origin;
        public float Cell;
        public bool Valid;

        public bool TrySample(float2 xz, out float height)
        {
            height = 0f;
            if (!Valid) return false;
            float2 g = (xz - Origin) / Cell;
            if (math.any(g < 0f) || math.any(g > (float2)(Res - 1))) return false;
            int2 i0 = math.min((int2)math.floor(g), Res - 2);
            float2 f = g - i0;
            int idx = i0.y * Res.x + i0.x;
            height = math.lerp(math.lerp(Heights[idx], Heights[idx + 1], f.x),
                               math.lerp(Heights[idx + Res.x], Heights[idx + Res.x + 1], f.x), f.y);
            return true;
        }
    }
}
