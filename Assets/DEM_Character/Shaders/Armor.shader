// Diva Ex Machina - Bradamant 的裝甲材質（URP 17，Unity 6000.2，2026-11-22）。往 PSO2 NGS 的半寫實靠：裝甲用 PBR，臉和頭髮另外用卡通。
// 換色系統照舊：LayeredToonMaterialController 把 Mix 3/4/5 的顏色烘成一張底色，寫進這個材質的 _BaseMap（跟 UTS3 同名），
// 所以只要把 Armor 物品的 uts3MaterialTemplate 換成用這個 Shader 的材質，玩家上色、上色介面的高亮都不用改。
//
// 沒有貼圖的細節全部來自模型（Blender 腳本 bevel_bake.py 做的 _PBR.fbx）：
//   倒角 + Harden Normals：每條硬邊都有一點圓角，光下會亮一條線；
//   頂點色 R = 環境光遮蔽、G = 凸邊（漆磨掉、露出金屬，比較亮、比較光滑）、B = 凹處（髒、比較霧）。
// 粗糙度加一點 UV 空間的雜訊（用 UV 不用座標：蒙皮的網格會變形，用座標的話花紋會在表面上滑動）。
// 細節貼圖（2026-11-23）：漆面顆粒、刮痕、粗糙度斑塊。裝甲的 UV 密度差很多（腿甲每公尺 0.76、副臂小零件 13，倒角常被壓扁），
// 所以不用 UV，改用「靜止姿勢的位置」做三平面投影：ArmorPBRTool 建網格時把靜止姿勢的位置存進 UV2、法線存進 UV3，
// 角色動起來花紋還是貼在裝甲上。凹凸在靜止姿勢的空間算好，再旋轉到目前的法線方向（裝甲是剛體，跟著骨頭轉，這樣夠準）。
// 打光是 URP 的 PBR（UniversalFragmentPBR，環境反射吃 Reflection Probe），加一道輪廓光。沒有描邊。
// 支援 CameraProximityFade 的網點淡出（_DitherFade，ForwardLit、DepthOnly、DepthNormals）；有 ShadowCaster、MotionVectors（動態模糊）。
// 雜兵（2026-12-06）：_HORDE_SKINNING 關鍵字打開時，四個 pass 先用骨頭貼圖蒙皮、支援溶解（Assets/DEM_Horde/Shaders/HordeSkinning.hlsl）。
// _HORDE_SKIN_LITE：遠距 LOD 用的簡化蒙皮（每個頂點只讀 1 根骨頭）。
// 只有 HordeBoneBaker 產生的材質會開；雜兵的 MeshRenderer 要把 Motion Vectors 設成 Camera，MotionVectors pass 不知道頂點在動。
Shader "DEM/Armor"
{
    Properties
    {
        [MainTexture] _BaseMap ("底色（換色系統烘出來的）", 2D) = "white" {}
        [MainColor] _BaseColor ("底色乘數", Color) = (1, 1, 1, 1)

        [Header(Paint)]
        _Metallic ("金屬度（漆面）", Range(0, 1)) = 0.3
        _Smoothness ("光滑度（漆面）", Range(0, 1)) = 0.6
        _SmoothVariation ("光滑度的雜訊", Range(0, 0.5)) = 0.12
        _VariationScale ("雜訊的密度（UV 空間）", Float) = 24

        [Header(Vertex masks from bevel_bake.py)]
        [Toggle] _UseVertexMasks ("用頂點色的遮罩（沒有跑過 bevel_bake 的模型要關掉）", Float) = 1
        _AOStrength ("環境光遮蔽強度", Range(0, 1)) = 0.85
        _AODirect ("遮蔽也壓直射光的比例", Range(0, 1)) = 0.35
        _EdgeWear ("凸邊磨損", Range(0, 1)) = 0.6
        _EdgeColor ("磨出來的金屬色", Color) = (0.55, 0.56, 0.58, 1)
        _EdgeSmoothness ("磨亮處的光滑度", Range(0, 1)) = 0.85
        _CavityDarken ("凹處變暗", Range(0, 1)) = 0.35
        _BevelWidth ("倒角寬度（公尺，bevel_bake.py 的設定）", Float) = 0.004
        _EdgeMinPixels ("倒角在畫面上幾個像素寬才完整畫出磨損", Range(1, 8)) = 3

        [Header(Detail triplanar rest pose)]
        [NoScaleOffset][Normal] _DetailNormal ("細節法線（漆面顆粒、刮痕）", 2D) = "bump" {}
        [NoScaleOffset] _DetailMask ("細節遮罩（G = 粗糙度變化、B = 刮痕）", 2D) = "gray" {}
        _DetailTile ("一個 tile 的大小（公尺）", Float) = 0.2
        _DetailNormalStrength ("凹凸強度", Range(0, 2)) = 1
        _DetailRoughness ("粗糙度斑塊強度", Range(0, 1)) = 0.3
        _DetailScratch ("刮痕（變霧、露出底漆）", Range(0, 1)) = 0.55
        _ScratchColor ("刮痕露出的底漆顏色", Color) = (0.32, 0.32, 0.33, 1)
        _ScratchMetal ("刮痕露出亮金屬（0 = 底漆、1 = 跟凸邊磨損一樣的金屬）", Range(0, 1)) = 0
        _DetailBlend ("三個方向交界的銳利度", Range(1, 16)) = 4
        [Enum(Off,0,Weights,1,RestPos,2,RestNormal,3)] _DetailDebug ("除錯顯示", Float) = 0

        [Header(Shadow and reflection floor)]
        _ShadowFill ("影子裡的補光（像 UTS 的陰影色，不讓影子裡整個黑掉）", Range(0, 1)) = 0.45
        _ShadeColor ("補光的顏色（乘在主光的顏色上）", Color) = (0.62, 0.66, 0.78, 1)
        _ReflFallback ("反射墊底（環境反射太暗時，用環境光代替）", Range(0, 2)) = 1

        [Header(Specular anti aliasing)]
        _SpecAAVariance ("高光抗鋸齒強度（法線在一個像素裡變化越大，越自動變粗糙）", Range(0, 1)) = 0.5
        _SpecAAThreshold ("高光抗鋸齒上限", Range(0, 1)) = 0.4
        _MaxBrightness ("單一像素的亮度上限（避免 Bloom 把小亮點放大）", Range(1, 16)) = 3

        [Header(Rim light)]
        _RimColor ("輪廓光顏色", Color) = (0.62, 0.74, 1.0, 1)
        _RimStrength ("輪廓光強度", Range(0, 2)) = 0.25
        _RimPower ("輪廓光寬度（越大越窄）", Range(1, 10)) = 4

        [Header(Emission)]
        [NoScaleOffset] _EmissionMap ("自發光貼圖（跟底色同一組 UV）", 2D) = "white" {}
        [HDR] _EmissionColor ("自發光顏色（黑 = 不發光；裝甲用不到）", Color) = (0, 0, 0, 1)

        [Header(Horde ECS only)]
        [Toggle(_HORDE_SKINNING)] _HordeSkinning ("雜兵：骨頭貼圖蒙皮（HordeBoneBaker 產生的材質才開，一般模型不要開）", Float) = 0
        [NoScaleOffset] _HordeBoneTex ("雜兵：骨頭貼圖", 2D) = "black" {}
        [Toggle(_HORDE_SKIN_LITE)] _HordeSkinLite ("雜兵：簡化蒙皮（只跟 1 根骨頭、不交叉淡入；遠距 LOD 用）", Float) = 0
        [HideInInspector] _HordeAnimA ("", Vector) = (0, 0, 0, 1)
        [HideInInspector] _HordeAnimB ("", Vector) = (0, 0, 0, 0)
        _HordeDissolveScale ("雜兵：溶解花紋密度（每公尺）", Float) = 6
        _HordeDissolveWidth ("雜兵：溶解邊緣寬度", Range(0.01, 0.5)) = 0.08
        [HDR] _HordeDissolveColor ("雜兵：溶解邊緣發光", Color) = (4, 0.6, 0.1, 1)
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" "UniversalMaterialType" = "Lit" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor;
            half _Metallic, _Smoothness, _SmoothVariation;
            float _VariationScale;
            half _UseVertexMasks, _AOStrength, _AODirect, _EdgeWear, _EdgeSmoothness, _CavityDarken;
            float _BevelWidth, _EdgeMinPixels;
            half4 _EdgeColor;
            half4 _RimColor;
            half _RimStrength, _RimPower;
            half _ShadowFill, _ReflFallback;
            half _SpecAAVariance, _SpecAAThreshold, _MaxBrightness;
            half4 _ShadeColor;
            float _DetailTile, _DetailBlend;
            half _DetailNormalStrength, _DetailRoughness, _DetailScratch, _ScratchMetal;
            half4 _ScratchColor;
            float _DetailDebug;
            half4 _EmissionColor;
            half _Cutoff;                // ShadowCasterPass 用（不做 Alpha Test，固定 0）
            float4 _HordeAnimA, _HordeAnimB;                 // 雜兵：ECS 逐隻覆寫（DOTS instanced），見 HordeSkinning.hlsl
            float _HordeDissolveScale, _HordeDissolveWidth;
            half4 _HordeDissolveColor;
        CBUFFER_END
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BOX_PROJECTION
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_ATLAS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            #pragma multi_compile _ _LIGHT_LAYERS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ EVALUATE_SH_MIXED EVALUATE_SH_VERTEX
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/ProbeVolumeVariants.hlsl"
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RenderingLayers.hlsl"
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            #pragma multi_compile_instancing
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"   // GPU Resident Drawer（BatchRendererGroup）畫 MeshRenderer 要這個變體

            #pragma shader_feature_local _HORDE_SKINNING
            #pragma shader_feature_local _HORDE_SKIN_LITE

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Assets/Shaders/ToonDitherFade.hlsl"
            #include "Assets/DEM_Horde/Shaders/HordeSkinning.hlsl"

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            TEXTURE2D(_DetailNormal); SAMPLER(sampler_DetailNormal);
            TEXTURE2D(_DetailMask);
            TEXTURE2D(_EmissionMap);

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                float3 restPos : TEXCOORD2;       // ArmorPBRTool：靜止姿勢的位置
                float3 restNormal : TEXCOORD3;    // ArmorPBRTool：靜止姿勢的法線（沒有的話是 0，細節就不畫）
                half4 color : COLOR;
            #if defined(_HORDE_SKINNING)
                float4 boneIndex : TEXCOORD4;     // HordeBoneBaker：4 根骨頭的編號
                float4 boneWeight : TEXCOORD5;    // HordeBoneBaker：權重
            #endif
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS : TEXCOORD2;
                half4 color : TEXCOORD3;
                half fogFactor : TEXCOORD4;
            #if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
                float4 shadowCoord : TEXCOORD5;
            #endif
            #ifdef _ADDITIONAL_LIGHTS_VERTEX
                half3 vertexLight : TEXCOORD6;
            #endif
                DECLARE_LIGHTMAP_OR_SH(staticLightmapUV, vertexSH, 7);
            #ifdef USE_APV_PROBE_OCCLUSION
                float4 probeOcclusion : TEXCOORD8;
            #endif
                float3 restPos : TEXCOORD9;
                float3 restNormal : TEXCOORD10;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 posOS = v.positionOS.xyz;
                float3 nrmOS = v.normalOS;
            #if defined(_HORDE_SKINNING)
                HordeSkin(posOS, nrmOS, v.boneIndex, v.boneWeight);
            #endif
                VertexPositionInputs p = GetVertexPositionInputs(posOS);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(nrmOS);
                o.uv = TRANSFORM_TEX(v.uv, _BaseMap);
                o.color = v.color;
                o.restPos = v.restPos;
                o.restNormal = v.restNormal;
                o.fogFactor = ComputeFogFactor(p.positionCS.z);
            #if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
                o.shadowCoord = GetShadowCoord(p);
            #endif
            #ifdef _ADDITIONAL_LIGHTS_VERTEX
                o.vertexLight = VertexLighting(p.positionWS, o.normalWS);
            #endif
                OUTPUT_SH4(p.positionWS, o.normalWS, GetWorldSpaceNormalizeViewDir(p.positionWS), o.vertexSH, o.probeOcclusion);
                return o;
            }

            float ArmorHash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }
            float ArmorNoise(float2 x)
            {
                float2 i = floor(x), f = frac(x);
                float2 u = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(ArmorHash21(i), ArmorHash21(i + float2(1, 0)), u.x),
                            lerp(ArmorHash21(i + float2(0, 1)), ArmorHash21(i + float2(1, 1)), u.x), u.y);
            }

            // 把向量 v 照「a 轉到 b」的旋轉轉過去（a、b 是單位向量）
            float3 RotateFromTo(float3 v, float3 a, float3 b)
            {
                float c = dot(a, b);
                float3 k = cross(a, b);
                if (c < -0.999) return reflect(v, a);      // 剛好反向：用鏡射代替
                return v * c + cross(k, v) + k * (dot(k, v) / (1.0 + c));
            }

            // 三平面細節：回傳靜止姿勢空間的法線，mask.g = 粗糙度變化、mask.b = 刮痕
            float3 DetailTriplanar(float3 p, float3 n, out half3 mask)
            {
                float3 w = pow(abs(n), _DetailBlend);
                w /= max(w.x + w.y + w.z, 1e-5);
                float2 uvX = p.zy, uvY = p.xz, uvZ = p.xy;
                // 法線貼圖是照 0.2 m 的 tile 做的：tile 放大，同樣的高度攤在比較長的距離上，坡度要跟著變緩（Blender 的 Bump 會自動這樣做）。
                // 裝甲 tile = 0.2，倍率剛好是 1
                half strength = _DetailNormalStrength * (0.2 / max(_DetailTile, 1e-4));
                half3 tX = UnpackNormalScale(SAMPLE_TEXTURE2D(_DetailNormal, sampler_DetailNormal, uvX), strength);
                half3 tY = UnpackNormalScale(SAMPLE_TEXTURE2D(_DetailNormal, sampler_DetailNormal, uvY), strength);
                half3 tZ = UnpackNormalScale(SAMPLE_TEXTURE2D(_DetailNormal, sampler_DetailNormal, uvZ), strength);
                mask = SAMPLE_TEXTURE2D(_DetailMask, sampler_DetailNormal, uvX).rgb * w.x
                     + SAMPLE_TEXTURE2D(_DetailMask, sampler_DetailNormal, uvY).rgb * w.y
                     + SAMPLE_TEXTURE2D(_DetailMask, sampler_DetailNormal, uvZ).rgb * w.z;
                // Whiteout 混合（Ben Golus 的三平面法線）：每個方向的切線法線加在那個投影面的法線上
                tX = half3(tX.xy + n.zy, abs(tX.z) * n.x);
                tY = half3(tY.xy + n.xz, abs(tY.z) * n.y);
                tZ = half3(tZ.xy + n.xy, abs(tZ.z) * n.z);
                return normalize(tX.zyx * w.x + tY.xzy * w.y + tZ.xyz * w.z);
            }

            void frag(Varyings i, out half4 outColor : SV_Target0
            #ifdef _WRITE_RENDERING_LAYERS
                , out uint outRenderingLayers : SV_Target1
            #endif
            )
            {
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                ToonDitherFadeClip(i.positionCS.xy);
            #if defined(_HORDE_SKINNING)
                half dissolveEdge = HordeDissolveClip(i.restPos);
            #endif

                half3 albedo = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv).rgb * _BaseColor.rgb;
                half masks = _UseVertexMasks;
                half ao = lerp(1.0, i.color.r, _AOStrength * masks);
                half edge = saturate(i.color.g * masks * _EdgeWear);
                // 倒角在畫面上太窄就不畫磨損（Jin 2026-11-22：mesh 的線上一顆一顆的白點）：一個像素寬的亮線沒有抗鋸齒會斷成一串點，
                // 角色一動點就跳。照倒角寬度 ÷ 一個像素在世界裡的大小，小於 1 個像素完全不畫，_EdgeMinPixels 個像素以上完整畫
                float pix = max(length(ddx(i.positionWS)), length(ddy(i.positionWS)));
                float bevelPx = _BevelWidth / max(pix, 1e-6);
                edge *= saturate((bevelPx - 1.0) / max(_EdgeMinPixels - 1.0, 0.01));
                half cav = i.color.b * masks;

                float nz = ArmorNoise(i.uv * _VariationScale) * 0.6 + ArmorNoise(i.uv * _VariationScale * 3.1 + 5.0) * 0.4;
                half smooth = saturate(_Smoothness + (nz - 0.5) * 2.0 * _SmoothVariation);
                half metal = _Metallic;

                // 細節貼圖（三平面，靜止姿勢的座標）
                float3 normalWS = NormalizeNormalPerPixel(i.normalWS);
                float restLen = length(i.restNormal);
                // 除錯：1 = 三個投影方向的權重（紅 X、綠 Y、藍 Z），2 = 靜止位置（每個 tile 一個循環），3 = 靜止法線
                if (_DetailDebug > 0.5)
                {
                    float3 rnD = i.restNormal / max(restLen, 1e-4);
                    float3 wD = pow(abs(rnD), _DetailBlend); wD /= max(wD.x + wD.y + wD.z, 1e-5);
                    float3 dbg = _DetailDebug < 1.5 ? wD
                               : _DetailDebug < 2.5 ? frac(i.restPos / max(_DetailTile, 1e-4))
                               : rnD * 0.5 + 0.5;
                    if (restLen < 0.5) dbg = float3(1, 0, 1);   // 洋紅：網格沒有 UV3（沒重建）
                    outColor = half4(dbg, 1);
                #ifdef _WRITE_RENDERING_LAYERS
                    outRenderingLayers = EncodeMeshRenderingLayer();
                #endif
                    return;
                }
                if (restLen > 0.5)
                {
                    float3 rn = i.restNormal / restLen;
                    half3 dm;
                    float3 dn = DetailTriplanar(i.restPos / max(_DetailTile, 1e-4), rn, dm);
                    normalWS = normalize(RotateFromTo(dn, rn, normalWS));
                    smooth = saturate(smooth - (dm.g - 0.5) * 2.0 * _DetailRoughness);
                    half scr = dm.b * _DetailScratch;
                    // 刮痕分兩種：底漆（變霧、灰）跟亮金屬（敵人用，Jin 2026-11-26：底漆灰跟 Direwolf 的灰幾乎一樣，看不到）
                    half scrP = scr * (1.0 - _ScratchMetal);
                    half scrM = scr * _ScratchMetal;
                    albedo = lerp(albedo, _ScratchColor.rgb, scrP);
                    smooth *= 1.0 - scrP * 0.6;
                    albedo = lerp(albedo, _EdgeColor.rgb, scrM * 0.85);
                    metal = lerp(metal, 1.0, scrM);
                    smooth = lerp(smooth, _EdgeSmoothness, scrM);
                }

                // 凸邊：漆磨掉、露出金屬
                albedo = lerp(albedo, max(albedo, _EdgeColor.rgb), edge * 0.6);
                metal = lerp(metal, 1.0, edge);
                smooth = lerp(smooth, _EdgeSmoothness, edge);
                // 凹處：髒、比較霧
                albedo *= 1.0 - cav * _CavityDarken;
                smooth *= 1.0 - cav * 0.5;
                // 高光抗鋸齒（Kaplanyan & Hoffman 2016 的幾何法線過濾，HDRP 也這樣做；Jin 2026-11-22：移動時裝甲上一閃一閃的白點）：
                // 倒角只有 4 mm，遊戲鏡頭下差不多一個像素寬，法線在一個像素裡轉將近 90°，邊角又光滑，
                // 只有一兩個像素剛好對到太陽、很亮，角色一動就在亮跟暗之間跳。法線在一個像素裡變化越大，就把那裡變得越粗糙，高光攤開就不閃
                float3 gn = normalize(i.normalWS);
                float3 dnx = ddx(gn), dny = ddy(gn);
                float variance = _SpecAAVariance * (dot(dnx, dnx) + dot(dny, dny));
                float rough = (1.0 - smooth) * (1.0 - smooth);
                float sq = saturate(rough * rough + min(2.0 * variance, _SpecAAThreshold * _SpecAAThreshold));
                smooth = 1.0 - sqrt(sqrt(sq));

                // 遮蔽：URP 只拿它壓環境光；直射光也壓一部分，零件之間的縫才看得出來
                albedo *= lerp(1.0, ao, _AODirect);

                SurfaceData s = (SurfaceData)0;
                s.albedo = albedo;
                s.metallic = metal;
                s.smoothness = smooth;
                s.occlusion = ao;
                s.alpha = 1.0;
                s.normalTS = half3(0, 0, 1);

                InputData inp = (InputData)0;
                inp.positionWS = i.positionWS;
                inp.positionCS = i.positionCS;
                inp.normalWS = normalWS;
                inp.viewDirectionWS = GetWorldSpaceNormalizeViewDir(i.positionWS);
            #if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
                inp.shadowCoord = i.shadowCoord;
            #elif defined(MAIN_LIGHT_CALCULATE_SHADOWS)
                inp.shadowCoord = TransformWorldToShadowCoord(i.positionWS);
            #else
                inp.shadowCoord = float4(0, 0, 0, 0);
            #endif
                inp.fogCoord = InitializeInputDataFog(float4(i.positionWS, 1.0), i.fogFactor);
            #ifdef _ADDITIONAL_LIGHTS_VERTEX
                inp.vertexLighting = i.vertexLight;
            #endif
                inp.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(i.positionCS);
                inp.shadowMask = half4(1, 1, 1, 1);
            #if !defined(LIGHTMAP_ON) && (defined(PROBE_VOLUMES_L1) || defined(PROBE_VOLUMES_L2))
                inp.bakedGI = SAMPLE_GI(i.vertexSH, GetAbsolutePositionWS(inp.positionWS), inp.normalWS, inp.viewDirectionWS,
                                        i.positionCS.xy, i.probeOcclusion, inp.shadowMask);
            #else
                inp.bakedGI = SAMPLE_GI(i.staticLightmapUV, i.vertexSH, inp.normalWS);
            #endif

                half4 c = UniversalFragmentPBR(inp, s);

                // 影子裡的補光（Jin 2026-11-22：陽光下不錯，一進影子整個黑到不行，裝備頁最明顯）：
                // PBR 在影子裡只剩環境光；金屬幾乎沒有漫反射，全靠反射環境，環境反射是黑的就整件黑掉。
                // 照 UTS 陰影色的想法，主光照不到的地方補一點「陰影色 × 主光」，用完整的底色（金屬也算），影子裡還看得出顏色和形狀
                Light ml = GetMainLight(inp.shadowCoord, inp.positionWS, inp.shadowMask);
                half lit = saturate(dot(inp.normalWS, ml.direction)) * ml.shadowAttenuation * ml.distanceAttenuation;
                c.rgb += albedo * ml.color * _ShadeColor.rgb * ((1.0 - lit) * _ShadowFill * ao);

                // 反射墊底：環境反射（Reflection Probe／天空）比環境光暗的時候（例如裝備頁的黑背景、沒生成過的環境反射），
                // 差的部分用環境光補上，金屬才不會變成一塊黑
                half3 R = reflect(-inp.viewDirectionWS, inp.normalWS);
                half3 probe = GlossyEnvironmentReflection(R, inp.positionWS, 1.0h - smooth, 1.0h, inp.normalizedScreenSpaceUV);
                half3 specColor = lerp(kDielectricSpec.rgb, albedo, metal);
                c.rgb += max(inp.bakedGI - probe, 0.0) * specColor * (_ReflFallback * ao);

                // 輪廓光：邊緣一道天空色的光，亮面那側強一點；讓角色從背景跳出來
                half fres = pow(saturate(1.0 - dot(inp.normalWS, inp.viewDirectionWS)), _RimPower);
                half side = 0.5 + 0.5 * saturate(dot(inp.normalWS, ml.direction));
                c.rgb += _RimColor.rgb * (fres * side * _RimStrength * ao);

                c.rgb = min(c.rgb, _MaxBrightness);
                // 自發光（敵人的眼睛、燈）：加在亮度上限之後，HDR 的強度才留得住，Bloom 才吃得到
                c.rgb += SAMPLE_TEXTURE2D(_EmissionMap, sampler_BaseMap, i.uv).rgb * _EmissionColor.rgb;
            #if defined(_HORDE_SKINNING)
                c.rgb += _HordeDissolveColor.rgb * (1.0 - dissolveEdge);   // 溶解邊緣發光（沒在溶解時 dissolveEdge = 1）
            #endif
                c.rgb = MixFog(c.rgb, inp.fogCoord);
                outColor = half4(c.rgb, 1.0);
            #ifdef _WRITE_RENDERING_LAYERS
                outRenderingLayers = EncodeMeshRenderingLayer();
            #endif
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag
            #pragma multi_compile_instancing
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"   // GPU Resident Drawer（BatchRendererGroup）畫 MeshRenderer 要這個變體
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #pragma shader_feature_local _HORDE_SKINNING
            #pragma shader_feature_local _HORDE_SKIN_LITE
            #include "Packages/com.unity.render-pipelines.universal/Shaders/ShadowCasterPass.hlsl"
            #include "Assets/DEM_Horde/Shaders/HordeSkinning.hlsl"

        #if defined(_HORDE_SKINNING)
            // 雜兵：先蒙皮再算影子位置（照 ShadowCasterPass.hlsl 的 GetShadowPositionHClip）
            struct HordeShadowAttributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float3 restPos : TEXCOORD2;
                float4 boneIndex : TEXCOORD4;
                float4 boneWeight : TEXCOORD5;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct HordeShadowVaryings
            {
                float4 positionCS : SV_POSITION;
                float3 restPos : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            HordeShadowVaryings ShadowVert(HordeShadowAttributes v)
            {
                HordeShadowVaryings o = (HordeShadowVaryings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                float3 posOS = v.positionOS.xyz;
                float3 nrmOS = v.normalOS;
                HordeSkin(posOS, nrmOS, v.boneIndex, v.boneWeight);
                float3 positionWS = TransformObjectToWorld(posOS);
                float3 normalWS = TransformObjectToWorldNormal(nrmOS);
            #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                float3 lightDirectionWS = normalize(_LightPosition - positionWS);
            #else
                float3 lightDirectionWS = _LightDirection;
            #endif
                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirectionWS));
            #if UNITY_REVERSED_Z
                positionCS.z = min(positionCS.z, UNITY_NEAR_CLIP_VALUE);
            #else
                positionCS.z = max(positionCS.z, UNITY_NEAR_CLIP_VALUE);
            #endif
                o.positionCS = positionCS;
                o.restPos = v.restPos;
                return o;
            }
            half4 ShadowFrag(HordeShadowVaryings i) : SV_TARGET
            {
                UNITY_SETUP_INSTANCE_ID(i);
                HordeDissolveClip(i.restPos);
                return 0;
            }
        #else
            Varyings ShadowVert(Attributes v) { return ShadowPassVertex(v); }
            half4 ShadowFrag(Varyings i) : SV_TARGET { return ShadowPassFragment(i); }
        #endif
            ENDHLSL
        }

        // 深度、深度法線：自己寫一份短的，才能做網點淡出（鏡頭太近時跟 ForwardLit 一起消失，SSAO 不會留一個人形）
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"   // GPU Resident Drawer（BatchRendererGroup）畫 MeshRenderer 要這個變體
            #pragma shader_feature_local _HORDE_SKINNING
            #pragma shader_feature_local _HORDE_SKIN_LITE
            #include "Assets/Shaders/ToonDitherFade.hlsl"
            #include "Assets/DEM_Horde/Shaders/HordeSkinning.hlsl"
            struct Attributes
            {
                float4 positionOS : POSITION;
            #if defined(_HORDE_SKINNING)
                float3 restPos : TEXCOORD2;
                float4 boneIndex : TEXCOORD4;
                float4 boneWeight : TEXCOORD5;
            #endif
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
            #if defined(_HORDE_SKINNING)
                float3 restPos : TEXCOORD0;
            #endif
                UNITY_VERTEX_INPUT_INSTANCE_ID UNITY_VERTEX_OUTPUT_STEREO
            };
            Varyings vert(Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 posOS = v.positionOS.xyz;
            #if defined(_HORDE_SKINNING)
                HordeSkinPosition(posOS, v.boneIndex, v.boneWeight);
                o.restPos = v.restPos;
            #endif
                o.positionCS = TransformObjectToHClip(posOS);
                return o;
            }
            half frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                ToonDitherFadeClip(i.positionCS.xy);
            #if defined(_HORDE_SKINNING)
                HordeDissolveClip(i.restPos);
            #endif
                return i.positionCS.z;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"   // GPU Resident Drawer（BatchRendererGroup）畫 MeshRenderer 要這個變體
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RenderingLayers.hlsl"
            #pragma shader_feature_local _HORDE_SKINNING
            #pragma shader_feature_local _HORDE_SKIN_LITE
            #include "Assets/Shaders/ToonDitherFade.hlsl"
            #include "Assets/DEM_Horde/Shaders/HordeSkinning.hlsl"
            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
            #if defined(_HORDE_SKINNING)
                float3 restPos : TEXCOORD2;
                float4 boneIndex : TEXCOORD4;
                float4 boneWeight : TEXCOORD5;
            #endif
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS : TEXCOORD0;
            #if defined(_HORDE_SKINNING)
                float3 restPos : TEXCOORD1;
            #endif
                UNITY_VERTEX_INPUT_INSTANCE_ID UNITY_VERTEX_OUTPUT_STEREO
            };
            Varyings vert(Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 posOS = v.positionOS.xyz;
                float3 nrmOS = v.normalOS;
            #if defined(_HORDE_SKINNING)
                HordeSkin(posOS, nrmOS, v.boneIndex, v.boneWeight);
                o.restPos = v.restPos;
            #endif
                o.positionCS = TransformObjectToHClip(posOS);
                o.normalWS = TransformObjectToWorldNormal(nrmOS);
                return o;
            }
            void frag(Varyings i, out half4 outNormalWS : SV_Target0
            #ifdef _WRITE_RENDERING_LAYERS
                , out uint outRenderingLayers : SV_Target1
            #endif
            )
            {
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                ToonDitherFadeClip(i.positionCS.xy);
            #if defined(_HORDE_SKINNING)
                HordeDissolveClip(i.restPos);
            #endif
                float3 n = normalize(i.normalWS);
            #if defined(_GBUFFER_NORMALS_OCT)
                float2 oct = PackNormalOctQuadEncode(n);
                outNormalWS = half4(PackFloat2To888(saturate(oct * 0.5 + 0.5)), 0.0);
            #else
                outNormalWS = half4(n, 0.0);
            #endif
            #ifdef _WRITE_RENDERING_LAYERS
                outRenderingLayers = EncodeMeshRenderingLayer();
            #endif
            }
            ENDHLSL
        }

        // 動態模糊用（SpeedMotionBlur）：照 URP Lit 的 MotionVectors，蒙皮網格的上一幀位置由 Unity 提供
        Pass
        {
            Name "MotionVectors"
            Tags { "LightMode" = "MotionVectors" }
            ColorMask RG
            HLSLPROGRAM
            #pragma multi_compile _ LOD_FADE_CROSSFADE
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/ObjectMotionVectors.hlsl"
            ENDHLSL
        }
    }
    Fallback "Hidden/Universal Render Pipeline/FallbackError"
}
