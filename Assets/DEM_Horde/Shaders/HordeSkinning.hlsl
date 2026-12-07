// Diva Ex Machina - 雜兵的骨頭貼圖蒙皮 + 溶解（2026-12-06）
//
// 做法跟 Unity 的 Animation Instancing（2018）、GPU Gems 3 第 2 章一樣：
// HordeBoneBaker 把每根骨頭每一幀的蒙皮矩陣（根部空間 × bindpose）烘進 _HordeBoneTex，
// 一根骨頭佔一列裡的 3 個像素（3×4 矩陣的三個 row），一幀一列（30 fps）。
// 網格的 UV4 = 4 根骨頭的編號、UV5 = 權重（HordeBoneBaker 寫入）。
//
// 每隻雜兵的動畫狀態由 ECS 逐隻寫入（Entities Graphics 的 [MaterialProperty]）：
//   _HordeAnimA = (目前 clip 的列 0, 列 1, 兩列之間的內插, 目前 clip 的權重)
//   _HordeAnimB = (上一個 clip 的列 0, 列 1, 內插, 溶解進度 0..1)
// 權重 < 1 時兩個 clip 都取樣再混合（換動作時的交叉淡入）。
//
// 用法：在 pass 裡 #pragma shader_feature_local _ _HORDE_SKINNING，然後 include 這個檔。
// 另外可以加 #pragma shader_feature_local _HORDE_SKIN_LITE：遠距 LOD 的簡化蒙皮（1 根骨頭、不交叉淡入）。
// 這個檔要放在宣告 UnityPerMaterial（含 _HordeAnimA、_HordeAnimB、_HordeDissolve*）之後。

#ifndef DEM_HORDE_SKINNING_INCLUDED
#define DEM_HORDE_SKINNING_INCLUDED

#if defined(_HORDE_SKINNING)

TEXTURE2D(_HordeBoneTex);

#ifdef UNITY_DOTS_INSTANCING_ENABLED
UNITY_DOTS_INSTANCING_START(MaterialPropertyMetadata)
    UNITY_DOTS_INSTANCED_PROP(float4, _HordeAnimA)
    UNITY_DOTS_INSTANCED_PROP(float4, _HordeAnimB)
UNITY_DOTS_INSTANCING_END(MaterialPropertyMetadata)
#define _HordeAnimA UNITY_ACCESS_DOTS_INSTANCED_PROP_WITH_DEFAULT(float4, _HordeAnimA)
#define _HordeAnimB UNITY_ACCESS_DOTS_INSTANCED_PROP_WITH_DEFAULT(float4, _HordeAnimB)
#endif

float3x4 HordeLoadBone(uint bone, uint row)
{
    uint x = bone * 3;
    float4 r0 = LOAD_TEXTURE2D_LOD(_HordeBoneTex, uint2(x,     row), 0);
    float4 r1 = LOAD_TEXTURE2D_LOD(_HordeBoneTex, uint2(x + 1, row), 0);
    float4 r2 = LOAD_TEXTURE2D_LOD(_HordeBoneTex, uint2(x + 2, row), 0);
    return float3x4(r0, r1, r2);
}

// anim = (列 0, 列 1, 內插, -)
float3x4 HordeBoneAt(uint bone, float4 anim)
{
    float3x4 a = HordeLoadBone(bone, (uint)anim.x);
    float3x4 b = HordeLoadBone(bone, (uint)anim.y);
    return a + (b - a) * anim.z;
}

float3x4 HordeSkinMatrix(float4 boneIndex, float4 boneWeight)
{
#if defined(_HORDE_SKIN_LITE)
    // 遠距 LOD：只跟權重最大的那根骨頭、不做交叉淡入。貼圖讀取從 12~24 次降到 3 次，關節會有一點撕裂，遠處看不出來。
    float best = boneIndex.x, bestW = boneWeight.x;
    if (boneWeight.y > bestW) { best = boneIndex.y; bestW = boneWeight.y; }
    if (boneWeight.z > bestW) { best = boneIndex.z; bestW = boneWeight.z; }
    if (boneWeight.w > bestW) { best = boneIndex.w; }
    return HordeBoneAt((uint)(best + 0.5), _HordeAnimA);
#else
    float4 animA = _HordeAnimA;
    float4 animB = _HordeAnimB;
    float3x4 m = (float3x4)0;

    [unroll]
    for (int k = 0; k < 4; k++)
    {
        float w = boneWeight[k];
        if (w > 0.0)
        {
            uint bone = (uint)(boneIndex[k] + 0.5);
            float3x4 ma = HordeBoneAt(bone, animA);
            // 交叉淡入：同一隻雜兵所有頂點走同一條分支，GPU 上沒有分歧
            if (animA.w < 0.999)
                ma = HordeBoneAt(bone, animB) + (ma - HordeBoneAt(bone, animB)) * animA.w;
            m += ma * w;
        }
    }
    return m;
#endif
}

void HordeSkin(inout float3 positionOS, inout float3 normalOS, float4 boneIndex, float4 boneWeight)
{
    float3x4 m = HordeSkinMatrix(boneIndex, boneWeight);
    positionOS = mul(m, float4(positionOS, 1.0));
    normalOS = normalize(mul((float3x3)m, normalOS));
}

void HordeSkinPosition(inout float3 positionOS, float4 boneIndex, float4 boneWeight)
{
    float3x4 m = HordeSkinMatrix(boneIndex, boneWeight);
    positionOS = mul(m, float4(positionOS, 1.0));
}

// ── 溶解（先代替死亡動畫）──
// 用靜止姿勢的位置（UV2）算 3D 雜訊，花紋貼在模型上，不會跟著動作滑動。

float HordeHash31(float3 p)
{
    p = frac(p * float3(0.1031, 0.1030, 0.0973));
    p += dot(p, p.yxz + 33.33);
    return frac((p.x + p.y) * p.z);
}

float HordeValueNoise(float3 x)
{
    float3 i = floor(x), f = frac(x);
    float3 u = f * f * (3.0 - 2.0 * f);
    float n000 = HordeHash31(i), n100 = HordeHash31(i + float3(1, 0, 0));
    float n010 = HordeHash31(i + float3(0, 1, 0)), n110 = HordeHash31(i + float3(1, 1, 0));
    float n001 = HordeHash31(i + float3(0, 0, 1)), n101 = HordeHash31(i + float3(1, 0, 1));
    float n011 = HordeHash31(i + float3(0, 1, 1)), n111 = HordeHash31(i + float3(1, 1, 1));
    return lerp(lerp(lerp(n000, n100, u.x), lerp(n010, n110, u.x), u.y),
                lerp(lerp(n001, n101, u.x), lerp(n011, n111, u.x), u.y), u.z);
}

// 回傳「離溶解邊緣多近」（0 = 就在邊上，1 = 遠離邊緣），被溶掉的地方直接 clip
half HordeDissolveClip(float3 restPos)
{
    float d = _HordeAnimB.w;
    if (d <= 0.0) return 1.0;
    float n = HordeValueNoise(restPos * _HordeDissolveScale) * 0.7
            + HordeValueNoise(restPos * _HordeDissolveScale * 3.7 + 11.0) * 0.3;
    // d 從 0 走到 1 時，門檻從 -寬度 走到 1，確保一開始完全不溶、最後完全消失
    float threshold = d * (1.0 + _HordeDissolveWidth) - _HordeDissolveWidth;
    clip(n - threshold);
    return saturate((n - threshold) / max(_HordeDissolveWidth, 1e-4));
}

#endif // _HORDE_SKINNING
#endif // DEM_HORDE_SKINNING_INCLUDED
