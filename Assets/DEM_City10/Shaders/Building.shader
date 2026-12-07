// Diva Ex Machina - 積木城市的建築主材質（URP 17，Unity 6000.2）。所有建築材質槽共用這一個 Shader（燈和玻璃除外）。
// 顏色由地域設定檔（City10Biome）提供，寫進 _BaseColor、_GrimeColor 等參數；貼圖只提供明暗（_DetailMap 灰階，0.5 = 不變）和凹凸（_NormalMap）。
// 沒有貼圖也能用：預設的灰色、平面法線等於純色，只剩牆腳污漬和大範圍明暗變化。
//
// 投影用物件座標（取主要的軸，六角隨機排列打散週期，2026-11-19）：積木不用拆 UV，相鄰的牆紋路接得上；建築的物件原點在建築的地面上，所以物件座標的 y 就是離地高度，
// 牆腳污漬直接拿它算。大範圍明暗雜訊用世界座標，相鄰的建築才會有連續、不同的明暗。
// 支援主光陰影（含 Screen Space Shadows）、額外光源（Forward+／Cluster）、SSAO、霧、Light Layers；有 ShadowCaster、DepthOnly、DepthNormals。
// 不支援光照貼圖（城市建築不烘光照貼圖）。
Shader "DEM/Building"
{
    Properties
    {
        [Header(Color from City10Biome)]
        _BaseColor ("底色（地域設定檔）", Color) = (0.5, 0.5, 0.5, 1)
        _Smoothness ("光滑度", Range(0, 1)) = 0.15
        _Metallic ("金屬度", Range(0, 1)) = 0

        [Header(Textures (optional))]
        [NoScaleOffset] _DetailMap ("明暗貼圖（灰階，0.5 = 不變）", 2D) = "grey" {}
        _DetailStrength ("明暗強度", Range(0, 1)) = 1
        [NoScaleOffset][Normal] _NormalMap ("法線貼圖", 2D) = "bump" {}
        _NormalStrength ("法線強度", Range(0, 2)) = 1
        _TexScale ("貼圖一格幾公尺", Float) = 4

        [Header(Grime)]
        _GrimeColor ("牆腳污漬色", Color) = (0.23, 0.22, 0.16, 1)
        _GrimeHeight ("污漬高度（公尺）", Float) = 8
        _GrimeStrength ("污漬強度", Range(0, 1)) = 0.6

        _HexCells ("六角隨機：貼圖一格裡切幾格（越大打得越散）", Float) = 1
        _HexRotation ("六角隨機：每格隨機旋轉（0 = 只平移，1 = 任意角度）", Range(0, 1)) = 0

        [Header(Dirt layer)]
        _DirtAmount ("髒污的面積", Range(0, 1)) = 0.35
        _DirtStrength ("髒污的深淺", Range(0, 1)) = 0.5
        _DirtScale ("髒污斑塊的大小（公尺）", Float) = 20

        [Header(Toon shading (UTS style))]
        _ShadeColor ("陰影面的光量（乘在光色上；越亮，陰影跟亮面差越少）", Color) = (0.62, 0.66, 0.78, 1)
        _ShadeStep ("亮暗界線（N·L）", Range(-1, 1)) = 0
        _ShadeFeather ("界線軟硬（越小越硬）", Range(0.001, 1)) = 0.25
        _LitFalloff ("亮面隨角度變暗的程度（0 = 亮面全平）", Range(0, 1)) = 0.25

        [Header(Large scale variation)]
        _NoiseScale ("明暗雜訊尺度（公尺）", Float) = 120
        _NoiseStrength ("明暗雜訊強度", Range(0, 0.5)) = 0.12
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" "UniversalMaterialType" = "Lit" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        CBUFFER_START(UnityPerMaterial)
            float4 _BaseColor;
            float _Smoothness, _Metallic;
            float _DetailStrength, _NormalStrength, _TexScale;
            float4 _GrimeColor;
            float _GrimeHeight, _GrimeStrength;
            float _NoiseScale, _NoiseStrength;
            float4 _ShadeColor;
            float _ShadeStep, _ShadeFeather, _LitFalloff;
            float _HexCells, _HexRotation;
            float _DirtAmount, _DirtStrength, _DirtScale;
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
            #pragma instancing_options renderinglayer

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Assets/DEM_Sky/Shaders/DemFog.hlsl"   // 霧色跟著天空漸層

            TEXTURE2D(_DetailMap); SAMPLER(sampler_DetailMap);
            TEXTURE2D(_NormalMap); SAMPLER(sampler_NormalMap);

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 positionOS : TEXCOORD1;
                float3 normalOS : TEXCOORD2;
                half fogFactor : TEXCOORD3;
            #if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
                float4 shadowCoord : TEXCOORD4;
            #endif
            #ifdef _ADDITIONAL_LIGHTS_VERTEX
                half3 vertexLight : TEXCOORD5;
            #endif
                // 環境光：跟 URP Lit 同一條路（球諧，或 Adaptive Probe Volumes）。直接呼叫 SampleSH 的話，
                // 專案開了 APV 時球諧是零，背光面會整片全黑（2026-11-18 修正）
                DECLARE_LIGHTMAP_OR_SH(staticLightmapUV, vertexSH, 6);
            #ifdef USE_APV_PROBE_OCCLUSION
                float4 probeOcclusion : TEXCOORD7;
            #endif
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                o.positionOS = v.positionOS.xyz;
                o.normalOS = v.normalOS;
                o.fogFactor = ComputeFogFactor(p.positionCS.z);
            #if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
                o.shadowCoord = GetShadowCoord(p);
            #endif
            #ifdef _ADDITIONAL_LIGHTS_VERTEX
                o.vertexLight = VertexLighting(p.positionWS, TransformObjectToWorldNormal(v.normalOS));
            #endif
                float3 nWS = TransformObjectToWorldNormal(v.normalOS);
                OUTPUT_SH4(p.positionWS, nWS, GetWorldSpaceNormalizeViewDir(p.positionWS), o.vertexSH, o.probeOcclusion);
                return o;
            }

            // 二維數值雜訊（0..1）
            float Hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }
            float ValueNoise(float2 x)
            {
                float2 i = floor(x), f = frac(x);
                float2 u = f * f * (3.0 - 2.0 * f);
                float a = Hash21(i), b = Hash21(i + float2(1, 0)), c = Hash21(i + float2(0, 1)), d = Hash21(i + float2(1, 1));
                return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
            }

            // 六角隨機排列（Heitz & Neyret 2018 的三角格做法，不做直方圖轉換）：
            // 平面切成三角格，每個頂點一組隨機平移（和旋轉），三組取樣照重心權重混合；
            // 明暗用保留變異數的混合，混合處不會變平變灰
            float2 Hash22(float2 p)
            {
                return frac(sin(float2(dot(p, float2(127.1, 311.7)), dot(p, float2(269.5, 183.3)))) * 43758.5453);
            }
            void HexSample(float2 uv, out float d, out half3 tn)
            {
                float2 g = uv * max(_HexCells, 0.01) * 3.4641016;
                float2 sk = float2(g.x - 0.57735027 * g.y, 1.15470054 * g.y);
                float2 bs = floor(sk);
                float3 t = float3(frac(sk), 0);
                t.z = 1.0 - t.x - t.y;
                float3 wt; float2 v0, v1, v2;
                if (t.z > 0.0) { wt = float3(t.z, t.y, t.x); v0 = bs; v1 = bs + float2(0, 1); v2 = bs + float2(1, 0); }
                else { wt = float3(-t.z, 1.0 - t.y, 1.0 - t.x); v0 = bs + float2(1, 1); v1 = bs + float2(1, 0); v2 = bs + float2(0, 1); }
                float2 dx = ddx(uv), dy = ddy(uv);
                float2 vs[3] = { v0, v1, v2 };
                float ws[3] = { wt.x, wt.y, wt.z };
                float dsum = 0.0, w2 = 0.0;
                float3 nsum = 0.0;
                [unroll] for (int k = 0; k < 3; k++)
                {
                    float2 h = Hash22(vs[k]);
                    float ang = (Hash22(vs[k] + 19.19).x * 2.0 - 1.0) * PI * _HexRotation;
                    float sn, cs;
                    sincos(ang, sn, cs);
                    float2x2 R = float2x2(cs, -sn, sn, cs);
                    float2 u = mul(R, uv) + h * 7.0;
                    float2 gx = mul(R, dx), gy = mul(R, dy);
                    float dk = SAMPLE_TEXTURE2D_GRAD(_DetailMap, sampler_DetailMap, u, gx, gy).r;
                    half3 nk = UnpackNormalScale(SAMPLE_TEXTURE2D_GRAD(_NormalMap, sampler_NormalMap, u, gx, gy), _NormalStrength);
                    nk.xy = mul(nk.xy, R);                                   // 貼圖轉了多少，法線的 xy 轉回來
                    dsum += ws[k] * (dk - 0.5);
                    nsum += ws[k] * nk;
                    w2 += ws[k] * ws[k];
                }
                d = saturate(0.5 + dsum * rsqrt(max(w2, 1e-4)));
                tn = normalize(nsum);
            }

            // 卡通打光（照 UTS 的做法）：主光只分亮面、陰影面兩個色調，中間一條可調軟硬的界線；
            // 陰影面 = 底色 × 陰影光量 × 光色，跟亮面維持固定比例，走進巨大建築的陰影裡顏色不會整個變掉（Jin 2026-11-18）。
            // 陰影圖的影子也算陰影面。額外光源（門燈、探照燈）用一般的 Lambert；環境光照舊（SSAO 只壓環境光）。
            half3 ToonLighting(InputData inputData, half3 albedo)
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

            void frag(Varyings i, out half4 outColor : SV_Target0
            #ifdef _WRITE_RENDERING_LAYERS
                , out uint outRenderingLayers : SV_Target1
            #endif
            )
            {
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);

                float3 n = normalize(i.normalOS);
                float3 an = abs(n);
                float3 pp = i.positionOS / max(_TexScale, 0.01);
                // 投影：只取主要的那個軸（積木幾乎都是平面，一個面一個方向；比三向混合省一半取樣，留給六角隨機排列用）
                int ax = (an.x >= an.y && an.x >= an.z) ? 0 : (an.y >= an.z ? 1 : 2);
                float2 uvp = ax == 0 ? pp.zy : (ax == 1 ? pp.xz : pp.xy);

                // 明暗 + 法線，六角隨機排列（每一格隨機平移、可選隨機旋轉），看不出週期
                float d; half3 tn;
                HexSample(uvp, d, tn);
                float detail = lerp(1.0, d * 2.0, _DetailStrength);
                float3 nOS = ax == 0 ? float3(tn.xy + n.zy, abs(tn.z) * n.x).zyx
                           : ax == 1 ? float3(tn.xy + n.xz, abs(tn.z) * n.y).xzy
                           :           float3(tn.xy + n.xy, abs(tn.z) * n.z);
                nOS = normalize(nOS);
                float3 normalWS = NormalizeNormalPerPixel(TransformObjectToWorldNormal(nOS));

                // 大範圍明暗（世界座標，三層：約 1×、1/3.7×、1/11× 的尺度）
                float2 q = i.positionWS.xz / max(_NoiseScale, 1.0);
                float nz = ValueNoise(q) * 0.5 + ValueNoise(q * 3.7 + 17.0) * 0.3 + ValueNoise(q * 11.3 + 41.0) * 0.2;
                float3 albedo = _BaseColor.rgb * detail * (1.0 + (nz - 0.5) * 2.0 * _NoiseStrength);

                // 牆腳污漬：離地越近越重，牆面比地面重，邊緣有雜訊不會是一條直線
                float wall01 = 1.0 - an.y;
                float g = saturate(1.0 - i.positionOS.y / max(_GrimeHeight, 0.1));
                float edge = ValueNoise(i.positionWS.xz * 0.35 + i.positionOS.y * 0.2);
                g = saturate(g * g * (0.7 + 0.6 * edge));
                float wallness = lerp(0.4, 1.0, wall01);
                albedo = lerp(albedo, _GrimeColor.rgb, saturate(g * _GrimeStrength * wallness));

                // 髒污層：牆面是往下流的雨痕（窄、長），地面、屋頂是一塊一塊的斑。
                // 邊緣用明暗貼圖打散（像高度混合），不會是一圈平滑的雜訊
                float along = an.x > an.z ? i.positionWS.z : i.positionWS.x;
                float ds = max(_DirtScale, 1.0);
                float streak = ValueNoise(float2(along * 0.6, i.positionWS.y / ds * 0.35));
                float patch = ValueNoise(i.positionWS.xz / ds) * 0.6 + ValueNoise(i.positionWS.xz / ds * 2.7 + 5.0) * 0.4;
                float dn = lerp(patch, streak * 0.7 + patch * 0.3, wall01);
                float dm = saturate((dn + (d - 0.5) * 0.8 - (1.0 - _DirtAmount)) * 4.0);
                albedo = lerp(albedo, albedo * 0.5 + _GrimeColor.rgb * 0.5, dm * _DirtStrength);

                SurfaceData s = (SurfaceData)0;
                s.albedo = albedo;
                s.metallic = _Metallic;
                s.smoothness = _Smoothness;
                s.occlusion = 1.0;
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

                half4 c = half4(ToonLighting(inp, s.albedo), 1.0);
                c.rgb = DemMixFog(c.rgb, inp.fogCoord, inp.positionWS);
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
            #pragma vertex ShadowPassVertex
            #pragma fragment ShadowPassFragment
            #pragma multi_compile_instancing
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #include "Packages/com.unity.render-pipelines.universal/Shaders/ShadowCasterPass.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex DepthOnlyVertex
            #pragma fragment DepthOnlyFragment
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/Shaders/DepthOnlyPass.hlsl"
            ENDHLSL
        }

        // SSAO 用：幾何法線就夠了（10 m 格的城市，法線貼圖的細節對 SSAO 沒有影響）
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
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RenderingLayers.hlsl"

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float3 normalWS : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID UNITY_VERTEX_OUTPUT_STEREO };

            Varyings vert(Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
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
    }
    Fallback "Hidden/Universal Render Pipeline/FallbackError"
}
