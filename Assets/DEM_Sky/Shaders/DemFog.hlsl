// Diva Ex Machina - 霧色跟著天空漸層（2026-12-01）
// Unity 的霧只有一個顏色（MoonSkyController 設成地平線色）。天空是漸層，往上越來越深藍，
// 遠處被霧蓋住、又高出地平線的東西（懸崖頂、遠山）會變成比後面天空還亮的淡灰藍輪廓。
// 照 HDRP 霧的 Sky Color 模式、Unreal Exponential Height Fog 的 Inscattering Color Cubemap 的想法：霧色照視線方向取天空色。
// 天空（DEM/MoonSky）是 lerp(天頂, 地平線, pow(1 − 視線高度, _HorizonExp))，這裡用同一條公式算「天空色 ÷ 地平線色」的比例，
// 乘在原本的霧色上（霧色的亮度倍數、曝光、AerialHaze 的色調都保留）。黃昏太陽那一側偏暖的部分沒算。
// 全域變數由 MoonSkyController 每幀設；沒設（w = 0）時比例是 1，跟原本 Unity 的霧一樣。
// 用法：在 URP Core.hlsl 之後 include，MixFog(c, fogCoord) 換成 DemMixFog(c, fogCoord, positionWS)。
#ifndef DEM_FOG_INCLUDED
#define DEM_FOG_INCLUDED

float4 _DEM_SkyFogZenith;    // rgb = 天頂色（線性），w = 1 開、0 關
float4 _DEM_SkyFogHorizon;   // rgb = 地平線色（線性），w = _HorizonExp

// 視線方向的天空色 ÷ 地平線色（地平線 = 1，往上變成天頂的比例）
half3 DemSkyFogRatio(float3 dirWS)
{
    if (_DEM_SkyFogZenith.w < 0.5) return half3(1.0, 1.0, 1.0);
    float t = pow(1.0 - saturate(dirWS.y), max(_DEM_SkyFogHorizon.w, 1.0));
    float3 hor = max(_DEM_SkyFogHorizon.rgb, 1e-4);
    return (half3)(lerp(_DEM_SkyFogZenith.rgb, hor, t) / hor);
}

half3 DemMixFog(half3 c, half fogCoord, float3 positionWS)
{
    half3 fogColor = unity_FogColor.rgb * DemSkyFogRatio(normalize(positionWS - GetCameraPositionWS()));
    return MixFogColor(c, fogColor, fogCoord);
}

#endif
