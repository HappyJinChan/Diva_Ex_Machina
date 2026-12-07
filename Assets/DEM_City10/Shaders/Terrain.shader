// Diva Ex Machina - 地形材質（URP 17，Unity 6000.2）。Unity Terrain 用，跟建築的 DEM/Building 同一套做法（2026-11-22）：
//   顏色從地域設定檔（City10Biome 的地面・主、地面・次、岩壁）來，貼圖只提供明暗（灰階，0.5 = 不變）和凹凸；
//   卡通打光（UTS 的亮面、陰影面兩個色調），完全沒有高光和反射，地面不會再反光；六角隨機排列和大範圍明暗壓掉重複感。
//
// 四個角色，對應 Terrain 刷的四層（Terrain Layer 的順序）：第 0 層 = 地面・主、第 1 層 = 地面・次、第 2 層 = 岩壁、第 3 層 = 第四層（泥地、路肩等）。
// Terrain Layer 只用來決定「哪裡是哪一層」，它自己的貼圖、顏色、光滑度都不會被用到。沒刷過的地形整片是第 0 層。只支援 4 層（第 5 層以後不畫）。
// 另外兩個自動分佈：地面・主裡面用雜訊撒地面・次的斑塊；坡度超過設定的角度自動變成岩壁（斷崖不用手刷）。
// 草地地面（2026-11-27）：_GrassAmount > 0 時，地面・主在有草的地方直接畫草地貼圖（顏色 + 法線，寫實，像 PSO2），
//   甲乙兩個色調照位置輕微變化，空地斑塊只退一部分。DEM/Grass 的草葉用同一套算法讀草根位置的地面顏色，草葉跟地面同色。只有 City10GrassTool 填過草的地形會換成開了這個的材質（<原材質>_Grass.mat）。
// 草地重建（2026-11-30，研究紀錄見 note/RESEARCH.md）：高處看像均勻的螢光綠絨布。改成
//   ① 距離混合三尺度：近 4 m、中 ≈15 m（旋轉層）、遠 _GrassFarScale（再旋轉一次），_GrassFarStart～_GrassFarEnd 之間換成中遠層為主，
//     中遠距離保留貼圖的明暗結構（不再被 mipmap 平均成單色）；② 貼圖明暗對比 _GrassContrast（以貼圖平均色為中心）；
//   ③ 乾／濕遮罩（DemGrassDry：domain warp 雜訊 + 坡度）在 _GrassColor（濕）／_GrassColor2（乾）之間換色；④ _GrassSaturation 降飽和。
// 第 1 層寫實貼圖（2026-11-30）：_L1Real > 0 時，「刷的」第 1 層（航線走廊的黑沙、卵石…）改畫那塊地形自己第 1 層 Terrain Layer 的
//   彩色貼圖和法線（Terrain 傳進來的 _Splat1 / _Normal1），尺度、色調自己設。刷的權重先加世界座標雜訊再收邊，交界不再是直線；
//   City10GrassTool 填草用同一套算法（L1Edge），沙地上不長草。自動撒的「地面・次」斑塊照舊。
// 泥土地重做（2026-12-01）：① 混色修正：之前底色（地面・主＋地面・次，都很暗）先混一次，再對整個顏色 lerp 草、lerp 泥土，
//   交界處暗底色殘留成一圈髒褐色。改成底色、草地只算「非泥土的部分」（權重扣掉泥土再重新正規化），最後才跟泥土混。
//   ② 泥土可以調對比（以貼圖平均色為中心，近／遠）、飽和度。
//   ③ 壓重複、遠處的變化（Jin 否決「石頭放大很不自然」後改）：細節貼圖不放大（黑沙貼圖裡是一顆顆石頭，放大取樣石頭跟著變大），
//     只用同尺寸、旋轉 + 偏移的第二次取樣打散重複；大範圍的深淺改用 Macro Variation：世界座標灰階雜訊三個尺度疊加，
//     低強度乘在顏色上（_L1MacroScale、_L1MacroStrength）。參考 UDK Terrain Advanced Textures、Versluis 2023 Macro Variations。
//   ④ Jin：「紋理仍然重複且容易辨認」→ 彩色 Hex-Tiling（DemHexColor，Mikkelsen 2022「Practical Real-Time Hex-Tiling」）：
//     六角格每格隨機旋轉 + 偏移，三格的權重 = 亮度修正 × 重心座標^7（交界窄、不糊、不掉對比）。六角格大小、旋轉共用 _HexCells、_HexRotation。
// 起伏打光誇張（2026-11-30）：_ReliefExaggeration > 1 時，打光用的幾何法線往水平放大（山影圖的垂直誇張），緩坡的明暗讀得出來；
//   只加「放大後 − 原本」的差，貼圖法線細節不放大；坡度超過 _ReliefFadeSlope 後 15° 內降回 1，山壁不會壓得太暗。形狀、陰影 pass 都不變。
//
// 頂點、陰影、深度、深度法線都直接用 URP Terrain/Lit 的程式（TerrainLitInput、TerrainLitPasses），所以 Draw Instanced、洞（Holes）照常可用。
// 只有 ForwardLit 的片段著色是自己寫的。不支援光照貼圖和 Deferred 的 GBuffer（Deferred 下會走 Forward 畫）。沒有遠景的 Base Map：所有距離都用這個 Shader。
Shader "DEM/Terrain"
{
    Properties
    {
        [Header(Color from City10Biome)]
        _GroundColor ("地面・主（第 0 層）", Color) = (0.29, 0.27, 0.21, 1)
        _Ground2Color ("地面・次（第 1 層、斑塊）", Color) = (0.23, 0.25, 0.22, 1)
        _RockColor ("岩壁（第 2 層、陡坡）", Color) = (0.37, 0.36, 0.32, 1)
        _Layer3Color ("第四層（第 3 層）", Color) = (0.21, 0.21, 0.16, 1)

        [Header(Ground main textures)]
        [NoScaleOffset] _GroundDetail ("明暗貼圖（灰階，0.5 = 不變）", 2D) = "grey" {}
        [NoScaleOffset][Normal] _GroundNormal ("法線貼圖", 2D) = "bump" {}
        _GroundScale ("一格幾公尺", Float) = 4
        _GroundDetailStrength ("明暗強度", Range(0, 1)) = 0.6
        _GroundNormalStrength ("法線強度", Range(0, 2)) = 0.6

        [Header(Ground second textures (also layer 3))]
        [NoScaleOffset] _Ground2Detail ("明暗貼圖", 2D) = "grey" {}
        [NoScaleOffset][Normal] _Ground2Normal ("法線貼圖", 2D) = "bump" {}
        _Ground2Scale ("一格幾公尺", Float) = 5
        _Ground2DetailStrength ("明暗強度", Range(0, 1)) = 0.6
        _Ground2NormalStrength ("法線強度", Range(0, 2)) = 0.6

        [Header(Rock textures (triplanar))]
        [NoScaleOffset] _RockDetail ("明暗貼圖", 2D) = "grey" {}
        [NoScaleOffset][Normal] _RockNormal ("法線貼圖", 2D) = "bump" {}
        _RockScale ("一格幾公尺", Float) = 8
        _RockDetailStrength ("明暗強度", Range(0, 1)) = 0.7
        _RockNormalStrength ("法線強度", Range(0, 2)) = 0.8

        _HexCells ("六角隨機：貼圖一格裡切幾格", Float) = 1
        _HexRotation ("六角隨機：每格隨機旋轉", Range(0, 1)) = 1
        _DetailFadeStart ("貼圖細節開始變淡的距離（公尺）", Float) = 150
        _DetailFadeEnd ("貼圖細節淡到最低的距離（公尺）", Float) = 700

        [Header(Automatic distribution)]
        _PatchAmount ("地面・次斑塊的面積", Range(0, 1)) = 0.35
        _PatchScale ("斑塊的大小（公尺）", Float) = 40
        _PatchSharp ("斑塊邊緣的硬度", Range(1, 16)) = 4
        _RockAuto ("陡坡自動變岩壁", Range(0, 1)) = 1
        _RockSlopeStart ("岩壁開始的坡度（度）", Range(0, 90)) = 32
        _RockSlopeEnd ("完全是岩壁的坡度（度）", Range(0, 90)) = 45

        [Header(Grass ground (City10GrassTool))]
        _GrassAmount ("草地地面（0 = 關）", Range(0, 1)) = 0
        _GrassColor ("色調・濕（茂盛，乘在貼圖上）", Color) = (1, 1, 1, 1)
        _GrassColor2 ("色調・乾", Color) = (1.08, 1.04, 0.85, 1)
        _GrassColorNoiseScale ("乾濕變化的尺度（公尺）", Float) = 35
        _GrassDryCoverage ("乾草地的面積", Range(0, 1)) = 0.4
        _GrassDrySlope ("坡度讓草變乾的程度", Range(0, 1)) = 0.5
        _GrassSaturation ("草地飽和度（1 = 不變）", Range(0, 1.5)) = 1
        _GrassContrast ("草地貼圖明暗對比・遠（1 = 不變）", Range(0.5, 4)) = 1
        _GrassContrastNear ("草地貼圖明暗對比・近", Range(0.5, 4)) = 1
        _GrassDarkContrastMax ("變暗那一側的對比上限（泥點不變黑）", Range(0.5, 4)) = 4
        _GrassFarScale ("遠層貼圖一格幾公尺", Float) = 45
        _GrassFarStart ("開始換成中遠層的距離（公尺）", Float) = 30
        _GrassFarEnd ("完全換成中遠層的距離（公尺）", Float) = 120
        [NoScaleOffset] _GrassTex ("草地貼圖（彩色）", 2D) = "grey" {}
        [NoScaleOffset][Normal] _GrassNormal ("草地法線貼圖", 2D) = "bump" {}
        _GrassScale ("草地貼圖一格幾公尺", Float) = 4
        _GrassNormalStrength ("草地法線強度", Range(0, 2)) = 1
        _GrassPatchScale ("空地斑塊的大小（公尺）", Float) = 28
        _GrassPatchCoverage ("草地的面積", Range(0, 1)) = 0.7
        _GrassPatchSoftness ("斑塊邊緣軟硬", Range(0.01, 0.5)) = 0.12
        _GrassBare ("空地斑塊留下的草地比例", Range(0, 1)) = 0.5
        _GrassSlopeStart ("草開始變少的坡度（度）", Range(0, 90)) = 22
        _GrassSlopeEnd ("完全沒有草的坡度（度）", Range(0, 90)) = 34

        [Header(Layer 1 realistic (City10GrassTool))]
        _L1Real ("第 1 層用寫實貼圖（0 = 關）", Range(0, 1)) = 0
        _L1Scale ("第 1 層貼圖一格幾公尺", Float) = 3
        _L1Tint ("第 1 層色調・甲（乘在貼圖上）", Color) = (1, 1, 1, 1)
        _L1Tint2 ("第 1 層色調・乙", Color) = (0.85, 0.85, 0.85, 1)
        _L1TintScale ("甲乙色調變化的尺度（公尺）", Float) = 90
        _L1NormalStrength ("第 1 層法線強度", Range(0, 2)) = 1
        _L1EdgeNoise ("邊緣雜訊強度", Range(0, 1)) = 0.5
        _L1EdgeScale ("邊緣雜訊尺度（公尺）", Float) = 6
        _L1EdgeSoft ("邊緣軟硬", Range(0.01, 0.5)) = 0.15
        _L1Contrast ("第 1 層明暗對比・遠（1 = 不變）", Range(0.5, 4)) = 1
        _L1ContrastNear ("第 1 層明暗對比・近", Range(0.5, 4)) = 1
        _L1Saturation ("第 1 層飽和度（1 = 不變）", Range(0, 1.5)) = 1
        _L1MacroScale ("第 1 層大範圍深淺的尺度（公尺）", Float) = 20
        _L1MacroStrength ("第 1 層大範圍深淺的強度", Range(0, 0.6)) = 0.25

        [Header(Toon shading (UTS style))]
        _ShadeColor ("陰影面的光量", Color) = (0.62, 0.66, 0.78, 1)
        _ShadeStep ("亮暗界線（N·L）", Range(-1, 1)) = 0
        _ShadeFeather ("界線軟硬", Range(0.001, 1)) = 0.25
        _LitFalloff ("亮面隨角度變暗的程度", Range(0, 1)) = 0.25
        _ReliefExaggeration ("起伏打光誇張（1 = 不變）", Range(1, 5)) = 1
        _ReliefFadeSlope ("坡度超過幾度開始降回 1", Range(0, 60)) = 20

        [Header(Large scale variation)]
        _NoiseScale ("明暗雜訊尺度（公尺）", Float) = 240
        _NoiseStrength ("明暗雜訊強度", Range(0, 0.5)) = 0.12

        // ---- Terrain 自己設定的（照 URP Terrain/Lit）
        [HideInInspector] _Control ("Control (RGBA)", 2D) = "red" {}
        [HideInInspector] _Splat3 ("Layer 3 (A)", 2D) = "grey" {}
        [HideInInspector] _Splat2 ("Layer 2 (B)", 2D) = "grey" {}
        [HideInInspector] _Splat1 ("Layer 1 (G)", 2D) = "grey" {}
        [HideInInspector] _Splat0 ("Layer 0 (R)", 2D) = "grey" {}
        [HideInInspector] _Normal1 ("Normal 1", 2D) = "bump" {}
        [HideInInspector] _MainTex ("BaseMap (RGB)", 2D) = "grey" {}
        [HideInInspector] _BaseColor ("Main Color", Color) = (1, 1, 1, 1)
        [HideInInspector] _TerrainHolesTexture ("Holes Map (RGB)", 2D) = "white" {}
    }

    HLSLINCLUDE
    #pragma multi_compile_fragment __ _ALPHATEST_ON
    ENDHLSL

    SubShader
    {
        Tags { "Queue" = "Geometry-100" "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "UniversalMaterialType" = "Lit" "IgnoreProjector" = "False" "TerrainCompatible" = "True" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex SplatmapVert
            #pragma fragment DemTerrainFragment

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _LIGHT_LAYERS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ EVALUATE_SH_MIXED EVALUATE_SH_VERTEX
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RenderingLayers.hlsl"
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/ProbeVolumeVariants.hlsl"
            #pragma multi_compile_instancing
            #pragma instancing_options assumeuniformscaling nomatrices nolightprobe nolightmap

            // Draw Instanced 的時候在片段裡讀地形的法線圖（比頂點法線細）；沒有 _NORMALMAP，URP 的頂點程式只給幾何法線和球諧
            #define _TERRAIN_INSTANCED_PERPIXEL_NORMAL 1

            #include "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitInput.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitPasses.hlsl"
            #include "Assets/DEM_Sky/Shaders/DemFog.hlsl"   // 霧色跟著天空漸層

            // 自己的參數放在 UnityPerMaterial 外面（那個 CBUFFER 是 TerrainLitInput 定的）；地形本來就不走 SRP Batcher
            half4 _GroundColor, _Ground2Color, _RockColor, _Layer3Color;
            float _GroundScale, _GroundDetailStrength, _GroundNormalStrength;
            float _Ground2Scale, _Ground2DetailStrength, _Ground2NormalStrength;
            float _RockScale, _RockDetailStrength, _RockNormalStrength;
            float _HexCells, _HexRotation, _DetailFadeStart, _DetailFadeEnd;
            float _PatchAmount, _PatchScale, _PatchSharp;
            float _RockAuto, _RockSlopeStart, _RockSlopeEnd;
            half4 _ShadeColor;
            float _ShadeStep, _ShadeFeather, _LitFalloff;
            float _ReliefExaggeration, _ReliefFadeSlope;
            float _NoiseScale, _NoiseStrength;
            half4 _GrassColor, _GrassColor2;
            float _GrassAmount, _GrassColorNoiseScale, _GrassScale, _GrassNormalStrength;
            float _GrassPatchScale, _GrassPatchCoverage, _GrassPatchSoftness, _GrassBare, _GrassSlopeStart, _GrassSlopeEnd;
            float _GrassDryCoverage, _GrassDrySlope, _GrassSaturation, _GrassContrast, _GrassContrastNear, _GrassDarkContrastMax, _GrassFarScale, _GrassFarStart, _GrassFarEnd;
            TEXTURE2D(_GrassTex);                                       // 取樣器借 sampler_GroundDetail / sampler_GroundNormal（數量有上限）
            TEXTURE2D(_GrassNormal);
            half4 _L1Tint, _L1Tint2;
            float _L1Real, _L1Scale, _L1TintScale, _L1NormalStrength, _L1EdgeNoise, _L1EdgeScale, _L1EdgeSoft;
            float _L1Contrast, _L1ContrastNear, _L1Saturation, _L1MacroScale, _L1MacroStrength;
            TEXTURE2D(_Normal1);                                        // _Splat1 在 TerrainLitInput 宣告了；_Normal1 只有 _NORMALMAP 才有，自己宣告

            // 明暗貼圖共用一個取樣器、法線貼圖共用一個（取樣器數量有上限；各向異性照第一張貼圖的匯入設定）
            TEXTURE2D(_GroundDetail);  SAMPLER(sampler_GroundDetail);
            TEXTURE2D(_GroundNormal);  SAMPLER(sampler_GroundNormal);
            TEXTURE2D(_Ground2Detail);
            TEXTURE2D(_Ground2Normal);
            TEXTURE2D(_RockDetail);
            TEXTURE2D(_RockNormal);

            float DemHash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }
            float DemValueNoise(float2 x)
            {
                float2 i = floor(x), f = frac(x);
                float2 u = f * f * (3.0 - 2.0 * f);
                float a = DemHash21(i), b = DemHash21(i + float2(1, 0)), c = DemHash21(i + float2(0, 1)), d = DemHash21(i + float2(1, 1));
                return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
            }
            // 刷的第 1 層權重加雜訊再收邊（City10GrassTool.L1Edge 是同一個算法，改一邊要改另一邊）
            // 草地乾燥度（0 濕～1 乾）：domain warp 打散的兩層雜訊（_GrassColorNoiseScale 和約 0.3 倍）+ 坡度。
            // DEM/Grass 的 GrassDry() 是同一個算法，改一邊要改另一邊
            float DemGrassDry(float2 xz, float slopeDeg)
            {
                float2 dq = xz / max(_GrassColorNoiseScale, 0.1);
                float2 wp = float2(DemValueNoise(dq * 1.7 + 11.3), DemValueNoise(dq * 1.7 + 27.1)) - 0.5;
                float dn = DemValueNoise(dq + wp * 1.2) * 0.65 + DemValueNoise(dq * 3.3 + wp + 5.1) * 0.35;
                float th = 1.0 - _GrassDryCoverage;
                float d = smoothstep(th - 0.12, th + 0.12, dn);
                return saturate(d + saturate((slopeDeg - 6.0) / 16.0) * _GrassDrySlope);
            }
            float DemL1Edge(float wy, float2 xz)
            {
                float2 q = xz / max(_L1EdgeScale, 0.01);
                float n = DemValueNoise(q + float2(53.1, 17.9)) * 0.6 + DemValueNoise(q * 2.6 + float2(9.7, 61.3)) * 0.4;
                float s = max(_L1EdgeSoft, 0.001);
                return smoothstep(0.5 - s, 0.5 + s, wy + (n - 0.5) * _L1EdgeNoise);
            }
            float2 DemHash22(float2 p)
            {
                return frac(sin(float2(dot(p, float2(127.1, 311.7)), dot(p, float2(269.5, 183.3)))) * 43758.5453);
            }

            // 六角隨機排列（跟 DEM/Building 一樣，Heitz & Neyret 2018 的三角格）。uv 的導數從外面傳進來，所以可以放在分支裡
            void DemHexSample(TEXTURE2D_PARAM(texD, sampD), TEXTURE2D_PARAM(texN, sampN), float2 uv, float2 dx, float2 dy, float nStrength,
                              out float d, out half3 tn)
            {
                float2 g = uv * max(_HexCells, 0.01) * 3.4641016;
                float2 sk = float2(g.x - 0.57735027 * g.y, 1.15470054 * g.y);
                float2 bs = floor(sk);
                float3 t = float3(frac(sk), 0);
                t.z = 1.0 - t.x - t.y;
                float3 wt; float2 v0, v1, v2;
                if (t.z > 0.0) { wt = float3(t.z, t.y, t.x); v0 = bs; v1 = bs + float2(0, 1); v2 = bs + float2(1, 0); }
                else { wt = float3(-t.z, 1.0 - t.y, 1.0 - t.x); v0 = bs + float2(1, 1); v1 = bs + float2(1, 0); v2 = bs + float2(0, 1); }
                float2 vs[3] = { v0, v1, v2 };
                float ws[3] = { wt.x, wt.y, wt.z };
                float dsum = 0.0, w2 = 0.0;
                float3 nsum = 0.0;
                [unroll] for (int k = 0; k < 3; k++)
                {
                    float2 h = DemHash22(vs[k]);
                    float ang = (DemHash22(vs[k] + 19.19).x * 2.0 - 1.0) * PI * _HexRotation;
                    float sn, cs;
                    sincos(ang, sn, cs);
                    float2x2 R = float2x2(cs, -sn, sn, cs);
                    float2 u = mul(R, uv) + h * 7.0;
                    float2 gx = mul(R, dx), gy = mul(R, dy);
                    float dk = SAMPLE_TEXTURE2D_GRAD(texD, sampD, u, gx, gy).r;
                    half3 nk = UnpackNormalScale(SAMPLE_TEXTURE2D_GRAD(texN, sampN, u, gx, gy), nStrength);
                    nk.xy = mul(nk.xy, R);
                    dsum += ws[k] * (dk - 0.5);
                    nsum += ws[k] * nk;
                    w2 += ws[k] * ws[k];
                }
                d = saturate(0.5 + dsum * rsqrt(max(w2, 1e-4)));
                tn = normalize(nsum);
            }

            // 彩色版六角隨機排列（Mikkelsen 2022, JCGT 11(3)「Practical Real-Time Hex-Tiling」，github mmikk/hextile-demo）：
            // 格子、旋轉、偏移跟 DemHexSample 一樣；混合不用變異數保持（那是給灰階的），改用論文的彩色做法：
            // 權重 = lerp(1, 亮度, 0.6) × 重心座標^7，再正規化 → 交界只有很窄一條，亮的那格優先，對比不會被平均掉
            void DemHexColor(TEXTURE2D_PARAM(texC, sampC), TEXTURE2D_PARAM(texN, sampN), float2 uv, float2 dx, float2 dy, float nStrength,
                             out float3 c, out half3 tn)
            {
                float2 g = uv * max(_HexCells, 0.01) * 3.4641016;
                float2 sk = float2(g.x - 0.57735027 * g.y, 1.15470054 * g.y);
                float2 bs = floor(sk);
                float3 t = float3(frac(sk), 0);
                t.z = 1.0 - t.x - t.y;
                float3 wt; float2 v0, v1, v2;
                if (t.z > 0.0) { wt = float3(t.z, t.y, t.x); v0 = bs; v1 = bs + float2(0, 1); v2 = bs + float2(1, 0); }
                else { wt = float3(-t.z, 1.0 - t.y, 1.0 - t.x); v0 = bs + float2(1, 1); v1 = bs + float2(1, 0); v2 = bs + float2(0, 1); }
                float2 vs[3] = { v0, v1, v2 };
                float3 cs[3]; half3 ns[3];
                [unroll] for (int k = 0; k < 3; k++)
                {
                    float2 h = DemHash22(vs[k]);
                    float ang = (DemHash22(vs[k] + 19.19).x * 2.0 - 1.0) * PI * _HexRotation;
                    float sn, cn;
                    sincos(ang, sn, cn);
                    float2x2 R = float2x2(cn, -sn, sn, cn);
                    float2 u = mul(R, uv) + h * 7.0;
                    float2 gx = mul(R, dx), gy = mul(R, dy);
                    cs[k] = SAMPLE_TEXTURE2D_GRAD(texC, sampC, u, gx, gy).rgb;
                    half3 nk = UnpackNormalScale(SAMPLE_TEXTURE2D_GRAD(texN, sampN, u, gx, gy), nStrength);
                    nk.xy = mul(nk.xy, R);
                    ns[k] = nk;
                }
                const float3 Lw = float3(0.299, 0.587, 0.114);
                float3 Dw = lerp(1.0, float3(dot(cs[0], Lw), dot(cs[1], Lw), dot(cs[2], Lw)), 0.6);
                float3 W = Dw * pow(max(wt, 0.0), 7.0);
                W /= max(dot(W, 1.0), 1e-6);
                c = W.x * cs[0] + W.y * cs[1] + W.z * cs[2];
                tn = normalize(W.x * ns[0] + W.y * ns[1] + W.z * ns[2]);
            }

            // 上方投影（xz）的切線空間法線 → 世界法線，貼著幾何法線
            float3 DemTopNormal(half3 tn, float3 n) { return float3(tn.xy + n.xz, abs(tn.z) * n.y).xzy; }

            // 卡通打光：跟 DEM/Building 的 ToonLighting 一樣（亮面、陰影面兩個色調；額外光源 Lambert；環境光走 URP 的路，SSAO 只壓環境光）
            half3 DemToonLighting(InputData inputData, half3 albedo)
            {
                uint layers = GetMeshRenderingLayer();
                half4 shadowMask = CalculateShadowMask(inputData);
                AmbientOcclusionFactor ao = CreateAmbientOcclusionFactor(inputData.normalizedScreenSpaceUV, 1.0);
                Light ml = GetMainLight(inputData, shadowMask, ao);
                half3 col = inputData.bakedGI * albedo * ao.indirectAmbientOcclusion;

                half ndl = dot(inputData.normalWS, ml.direction);
                half lit = smoothstep(_ShadeStep - _ShadeFeather, _ShadeStep + _ShadeFeather, ndl) * ml.shadowAttenuation;
                half litLevel = 1.0 - _LitFalloff * (1.0 - saturate(ndl));
                half3 mainTerm = lerp(_ShadeColor.rgb, litLevel.xxx, lit) * ml.color * ml.distanceAttenuation;
            #ifdef _LIGHT_LAYERS
                if (!IsMatchingLightLayer(ml.layerMask, layers)) mainTerm = 0;
            #endif
                col += albedo * mainTerm;

            #if defined(_ADDITIONAL_LIGHTS)
                uint count = GetAdditionalLightsCount();
            #if USE_CLUSTER_LIGHT_LOOP
                [loop] for (uint lightIndex = 0; lightIndex < min(URP_FP_DIRECTIONAL_LIGHTS_COUNT, MAX_VISIBLE_LIGHTS); lightIndex++)
                {
                    CLUSTER_LIGHT_LOOP_SUBTRACTIVE_LIGHT_CHECK
                    Light l = GetAdditionalLight(lightIndex, inputData, shadowMask, ao);
                #ifdef _LIGHT_LAYERS
                    if (IsMatchingLightLayer(l.layerMask, layers))
                #endif
                    col += albedo * l.color * (l.distanceAttenuation * l.shadowAttenuation * saturate(dot(inputData.normalWS, l.direction)));
                }
            #endif
                LIGHT_LOOP_BEGIN(count)
                    Light l = GetAdditionalLight(lightIndex, inputData, shadowMask, ao);
                #ifdef _LIGHT_LAYERS
                    if (IsMatchingLightLayer(l.layerMask, layers))
                #endif
                    col += albedo * l.color * (l.distanceAttenuation * l.shadowAttenuation * saturate(dot(inputData.normalWS, l.direction)));
                LIGHT_LOOP_END
            #endif
            #if defined(_ADDITIONAL_LIGHTS_VERTEX)
                col += inputData.vertexLighting * albedo;
            #endif
                return col;
            }

            void DemTerrainFragment(Varyings IN, out half4 outColor : SV_Target0
            #ifdef _WRITE_RENDERING_LAYERS
                , out uint outRenderingLayers : SV_Target1
            #endif
            )
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);
            #ifdef _ALPHATEST_ON
                ClipHoles(IN.uvMainAndLM.xy);
            #endif
                InputData inputData;
                InitializeInputData(IN, half3(0, 0, 1), inputData);                    // 幾何法線、陰影座標、霧
                float3 nGeo = inputData.normalWS;
                float3 P = IN.positionWS;
                float3 dPx = ddx(P), dPy = ddy(P);
                float fade = saturate((distance(P, GetCameraPositionWS()) - _DetailFadeStart) / max(_DetailFadeEnd - _DetailFadeStart, 1.0));
                float detailK = 1.0 - 0.7 * fade, normalK = 1.0 - fade;

                // Terrain 刷的四層
                float2 splatUV = (IN.uvMainAndLM.xy * (_Control_TexelSize.zw - 1.0f) + 0.5f) * _Control_TexelSize.xy;
                float4 w = SAMPLE_TEXTURE2D(_Control, sampler_Control, splatUV);
                float ws = dot(w, 1.0);
                w = ws > 1e-4 ? w / ws : float4(1, 0, 0, 0);

                // 第 1 層寫實：刷的權重先收邊（草地權重、草葉都照收邊後的）。
                // 泥土最後才混（lerp 泥土色 wL1），所以這裡把泥土的權重拿掉、其他層重新正規化：底色、草地只代表「非泥土的部分」，
                // 交界處不會殘留暗底色（2026-12-01）
                float wL1 = 0.0;
                [branch] if (_L1Real > 0.001 && w.y > 0.001)
                {
                    float wn = DemL1Edge(w.y, P.xz);
                    w.x = saturate(w.x + w.y - wn);
                    w.y = 0.0;
                    float wr = dot(w, 1.0);
                    w = wr > 1e-4 ? w / wr : float4(1, 0, 0, 0);
                    wL1 = wn;
                }

                // 地面・主（一定要取樣：斑塊的邊緣也用它的明暗打散）
                float s0 = 1.0 / max(_GroundScale, 0.01);
                float d0; half3 t0;
                DemHexSample(TEXTURE2D_ARGS(_GroundDetail, sampler_GroundDetail), TEXTURE2D_ARGS(_GroundNormal, sampler_GroundNormal),
                             P.xz * s0, dPx.xz * s0, dPy.xz * s0, _GroundNormalStrength * normalK, d0, t0);

                // 草地地面（PSO2 的做法：有草的地方地面本身就是草地，草葉是從地面長出來的，草葉淡出、飛高都不會露出泥土）。
                // 權重 = 第 0 層 × 坡度 × 空地斑塊（空地只退到 _GrassBare，不會變成整塊泥土）。
                // 斑塊算法要跟 City10GrassTool 的 GrassPatch() 一致，草葉的空地才對得上
                float grassW = 0.0;
                [branch] if (_GrassAmount > 0.001)
                {
                    float gAng = degrees(acos(saturate(nGeo.y)));
                    float gs = 1.0 - saturate((gAng - _GrassSlopeStart) / max(_GrassSlopeEnd - _GrassSlopeStart, 0.01));
                    float2 gq = P.xz / max(_GrassPatchScale, 0.01);
                    float gpn = DemValueNoise(gq + float2(101.3, 57.9)) * 0.65 + DemValueNoise(gq * 2.9 + float2(13.1, 7.7)) * 0.35;
                    float gSoft = max(_GrassPatchSoftness, 0.001);
                    float gp = smoothstep(0.0, 1.0, saturate((gpn - (1.0 - _GrassPatchCoverage) + gSoft) / (2.0 * gSoft)));
                    grassW = w.x * gs * lerp(_GrassBare, 1.0, gp) * _GrassAmount;
                }

                // 自動：地面・主裡撒地面・次的斑塊
                float2 pq = P.xz / max(_PatchScale, 1.0);
                float pn = DemValueNoise(pq) * 0.65 + DemValueNoise(pq * 2.9 + 7.0) * 0.35;
                float patch = saturate((pn + (d0 - 0.5) * 0.6 - (1.0 - _PatchAmount)) * _PatchSharp);
                w.y += w.x * patch;
                w.x *= 1.0 - patch;

                // 自動：陡坡變岩壁
                float ang = degrees(acos(saturate(nGeo.y)));
                float ra = saturate((ang - _RockSlopeStart) / max(_RockSlopeEnd - _RockSlopeStart, 0.1) + (d0 - 0.5) * 0.4) * _RockAuto;
                if (ra > w.z)
                {
                    float others = w.x + w.y + w.w;
                    float k = others > 1e-4 ? (1.0 - ra) / others : 0.0;
                    w.x *= k; w.y *= k; w.w *= k;
                    w.z = ra;
                }

                float3 col = w.x * _GroundColor.rgb * lerp(1.0, d0 * 2.0, _GroundDetailStrength * detailK);
                float3 nrm = w.x * DemTopNormal(t0, nGeo);

                // 地面・次（第四層也用它的貼圖）
                float w1 = w.y + w.w;
                [branch] if (w1 > 0.002)
                {
                    float s1 = 1.0 / max(_Ground2Scale, 0.01);
                    float d1; half3 t1;
                    DemHexSample(TEXTURE2D_ARGS(_Ground2Detail, sampler_GroundDetail), TEXTURE2D_ARGS(_Ground2Normal, sampler_GroundNormal),
                                 P.xz * s1 + 31.7, dPx.xz * s1, dPy.xz * s1, _Ground2NormalStrength * normalK, d1, t1);
                    float m1 = lerp(1.0, d1 * 2.0, _Ground2DetailStrength * detailK);
                    col += (w.y * _Ground2Color.rgb + w.w * _Layer3Color.rgb) * m1;
                    nrm += w1 * DemTopNormal(t1, nGeo);
                }

                // 岩壁：三向投影（斷崖是垂直的，上方投影會拉長）
                [branch] if (w.z > 0.002)
                {
                    float sr = 1.0 / max(_RockScale, 0.01);
                    float3 bw = pow(abs(nGeo), 4.0);
                    bw /= max(dot(bw, 1.0), 1e-4);
                    float nsR = _RockNormalStrength * normalK;
                    float dX = SAMPLE_TEXTURE2D_GRAD(_RockDetail, sampler_GroundDetail, P.zy * sr, dPx.zy * sr, dPy.zy * sr).r;
                    float dY = SAMPLE_TEXTURE2D_GRAD(_RockDetail, sampler_GroundDetail, P.xz * sr, dPx.xz * sr, dPy.xz * sr).r;
                    float dZ = SAMPLE_TEXTURE2D_GRAD(_RockDetail, sampler_GroundDetail, P.xy * sr, dPx.xy * sr, dPy.xy * sr).r;
                    half3 tX = UnpackNormalScale(SAMPLE_TEXTURE2D_GRAD(_RockNormal, sampler_GroundNormal, P.zy * sr, dPx.zy * sr, dPy.zy * sr), nsR);
                    half3 tY = UnpackNormalScale(SAMPLE_TEXTURE2D_GRAD(_RockNormal, sampler_GroundNormal, P.xz * sr, dPx.xz * sr, dPy.xz * sr), nsR);
                    half3 tZ = UnpackNormalScale(SAMPLE_TEXTURE2D_GRAD(_RockNormal, sampler_GroundNormal, P.xy * sr, dPx.xy * sr, dPy.xy * sr), nsR);
                    float dr = dX * bw.x + dY * bw.y + dZ * bw.z;
                    float3 nX = float3(tX.xy + nGeo.zy, abs(tX.z) * nGeo.x).zyx;
                    float3 nY = float3(tY.xy + nGeo.xz, abs(tY.z) * nGeo.y).xzy;
                    float3 nZ = float3(tZ.xy + nGeo.xy, abs(tZ.z) * nGeo.z);
                    col += w.z * _RockColor.rgb * lerp(1.0, dr * 2.0, _RockDetailStrength * detailK);
                    nrm += w.z * normalize(nX * bw.x + nY * bw.y + nZ * bw.z);
                }

                // 草地地面：蓋在地面・主、地面・次上（岩壁不蓋）。直接用草地貼圖的顏色和法線；同一張貼圖再用 0.27 倍、旋轉過的尺度
                // 疊 30% 壓重複感；遠處再換成更大尺度的一層（距離混合）；乾濕色調、對比、飽和度。
                // DEM/Grass 的 GrassGroundColor() 是同一套算法，改一邊要改另一邊
                [branch] if (grassW > 0.001)
                {
                    float sg = 1.0 / max(_GrassScale, 0.01);
                    float2 ga = P.xz * sg;
                    float2 gb = float2(ga.x * 0.8 - ga.y * 0.6, ga.x * 0.6 + ga.y * 0.8) * 0.27 + 0.37;
                    float3 tA = SAMPLE_TEXTURE2D_GRAD(_GrassTex, sampler_GroundDetail, ga, dPx.xz * sg, dPy.xz * sg).rgb;
                    float3 tB = SAMPLE_TEXTURE2D_GRAD(_GrassTex, sampler_GroundDetail, gb, dPx.xz * sg * 0.27, dPy.xz * sg * 0.27).rgb;
                    float3 tex = lerp(tA, tB, 0.3);
                    float fk = smoothstep(_GrassFarStart, max(_GrassFarEnd, _GrassFarStart + 1.0), distance(P, GetCameraPositionWS()));
                    [branch] if (fk > 0.001)
                    {
                        float sf = _GrassScale / max(_GrassFarScale, 0.01);
                        float2 gf = float2(ga.x * 0.28 + ga.y * 0.96, -ga.x * 0.96 + ga.y * 0.28) * sf + 0.71;
                        float3 tC = SAMPLE_TEXTURE2D_GRAD(_GrassTex, sampler_GroundDetail, gf, dPx.xz * sg * sf, dPy.xz * sg * sf).rgb;
                        tex = lerp(tex, lerp(tB, tC, 0.55), fk);
                    }
                    float3 tAvg = SAMPLE_TEXTURE2D_LOD(_GrassTex, sampler_GroundDetail, float2(0.5, 0.5), 12).rgb;   // 最小的 mip = 貼圖平均色
                    // 遠處 mipmap 把明暗平均掉，對比要比近處高；比平均暗的那一側對比有上限（貼圖的小泥點放大後不會變成黑塊）
                    float3 tD = tex - tAvg;
                    float tCon = lerp(_GrassContrastNear, _GrassContrast, fk);
                    tex = max(tAvg + tD * (dot(tD, float3(0.2126, 0.7152, 0.0722)) < 0.0 ? min(tCon, _GrassDarkContrastMax) : tCon), 0.0);
                    float dry = DemGrassDry(P.xz, degrees(acos(saturate(nGeo.y))));
                    float3 gc = tex * lerp(_GrassColor.rgb, _GrassColor2.rgb, dry);
                    gc = max(lerp(dot(gc, float3(0.2126, 0.7152, 0.0722)).xxx, gc, _GrassSaturation), 0.0);
                    half3 gn = UnpackNormalScale(SAMPLE_TEXTURE2D_GRAD(_GrassNormal, sampler_GroundNormal, ga, dPx.xz * sg, dPy.xz * sg), _GrassNormalStrength * normalK);
                    float gk = grassW * (1.0 - w.z);
                    col = lerp(col, gc, gk);
                    nrm = lerp(nrm, DemTopNormal(gn, nGeo), gk);
                }

                // 第 1 層寫實：這塊地形自己第 1 層的貼圖（黑沙、卵石…）。貼圖不放大（石頭尺寸不變），彩色 Hex-Tiling 壓重複；
                // 大範圍深淺用世界座標灰階雜訊（Macro Variation）；以貼圖平均色為中心調對比，甲乙色調照位置變化，最後調飽和度
                [branch] if (wL1 > 0.001)
                {
                    float sl = 1.0 / max(_L1Scale, 0.01);
                    float2 la = P.xz * sl;
                    float3 ltex; half3 ln;
                    DemHexColor(TEXTURE2D_ARGS(_Splat1, sampler_GroundDetail), TEXTURE2D_ARGS(_Normal1, sampler_GroundNormal),
                                la, dPx.xz * sl, dPy.xz * sl, _L1NormalStrength * normalK, ltex, ln);
                    float2 mq = P.xz / max(_L1MacroScale, 0.1);
                    float lfk = smoothstep(_GrassFarStart, max(_GrassFarEnd, _GrassFarStart + 1.0), distance(P, GetCameraPositionWS()));
                    float3 lAvg = SAMPLE_TEXTURE2D_LOD(_Splat1, sampler_GroundDetail, float2(0.5, 0.5), 12).rgb;   // 最小的 mip = 貼圖平均色
                    ltex = max(lAvg + (ltex - lAvg) * lerp(_L1ContrastNear, _L1Contrast, lfk), 0.0);
                    float mv = DemValueNoise(mq * 0.29 + 77.3) * 0.5 + DemValueNoise(mq + 5.7) * 0.3 + DemValueNoise(mq * 3.1 + 41.9) * 0.2;   // 三個尺度（約 70／20／6.5 m）
                    ltex *= 1.0 + (mv - 0.5) * 2.0 * _L1MacroStrength;
                    float2 tq = P.xz / max(_L1TintScale, 0.1);
                    float tn = DemValueNoise(tq + 3.1) * 0.6 + DemValueNoise(tq * 2.7 + 8.3) * 0.4;
                    float3 lc = ltex * lerp(_L1Tint.rgb, _L1Tint2.rgb, smoothstep(0.2, 0.8, tn));
                    lc = max(lerp(dot(lc, float3(0.2126, 0.7152, 0.0722)).xxx, lc, _L1Saturation), 0.0);
                    float lk = wL1 * (1.0 - w.z) * _L1Real;
                    col = lerp(col, lc, lk);
                    nrm = lerp(nrm, DemTopNormal(ln, nGeo), lk);
                }

                // 大範圍明暗（世界座標，三層）
                float2 q = P.xz / max(_NoiseScale, 1.0);
                float nz = DemValueNoise(q) * 0.5 + DemValueNoise(q * 3.7 + 17.0) * 0.3 + DemValueNoise(q * 11.3 + 41.0) * 0.2;
                col *= 1.0 + (nz - 0.5) * 2.0 * _NoiseStrength;

                // 起伏打光誇張：只動打光用的法線（幾何法線的水平分量放大，加上差值）
                [branch] if (_ReliefExaggeration > 1.001)
                {
                    float rAng = degrees(acos(saturate(nGeo.y)));
                    float rk = lerp(_ReliefExaggeration, 1.0, saturate((rAng - _ReliefFadeSlope) / 15.0));
                    float3 nE = normalize(float3(nGeo.x * rk, nGeo.y, nGeo.z * rk));
                    nrm += nE - nGeo;
                }

                inputData.normalWS = NormalizeNormalPerPixel(nrm);
                InitializeBakedGIData(IN, inputData);

                half3 c = DemToonLighting(inputData, (half3)col);
                c = DemMixFog(c, inputData.fogCoord, inputData.positionWS);
                outColor = half4(c, 1.0);
            #ifdef _WRITE_RENDERING_LAYERS
                outRenderingLayers = EncodeMeshRenderingLayer();
            #endif
            }
            ENDHLSL
        }

        // ---- 以下照 URP Terrain/Lit：陰影、深度、深度法線（SSAO 用）、場景選取
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ColorMask 0
            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex ShadowPassVertex
            #pragma fragment ShadowPassFragment
            #pragma multi_compile_instancing
            #pragma instancing_options assumeuniformscaling nomatrices nolightprobe nolightmap
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #include "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitInput.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitPasses.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R
            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex DepthOnlyVertex
            #pragma fragment DepthOnlyFragment
            #pragma multi_compile_instancing
            #pragma instancing_options assumeuniformscaling nomatrices nolightprobe nolightmap
            #include "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitInput.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitPasses.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On
            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex DepthNormalOnlyVertex
            #pragma fragment DepthNormalOnlyFragment
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RenderingLayers.hlsl"
            #pragma multi_compile_instancing
            #pragma instancing_options assumeuniformscaling nomatrices nolightprobe nolightmap
            #include "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitInput.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitDepthNormalsPass.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "SceneSelectionPass"
            Tags { "LightMode" = "SceneSelectionPass" }
            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex DepthOnlyVertex
            #pragma fragment DepthOnlyFragment
            #pragma multi_compile_instancing
            #pragma instancing_options assumeuniformscaling nomatrices nolightprobe nolightmap
            #define SCENESELECTIONPASS
            #include "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitInput.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitPasses.hlsl"
            ENDHLSL
        }

        UsePass "Hidden/Nature/Terrain/Utilities/PICKING"
    }
    Fallback "Hidden/Universal Render Pipeline/FallbackError"
}
