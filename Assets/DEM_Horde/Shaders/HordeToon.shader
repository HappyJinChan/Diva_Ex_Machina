// Diva Ex Machina - 雜兵遠距形態的 toon shader（2026-12-06）
//
// Hound、Falcon 近距離用 UTS（Toon/Toon）。遠距離（玩家、船 150 m 外）換成 ECS 實體，這個 shader 負責畫它們：
// 骨頭貼圖蒙皮（HordeSkinning.hlsl）+ DOTS instancing + 溶解，著色照 UTS 的公式簡化
// （Packages/com.unity.toonshader/Runtime/Shaders/URP/UniversalToonBodyDoubleShadeWithFeather.hlsl）：
//   亮暗：half-Lambert × 主光影子，Base Step / Feather 切出第一層暗部，1st Shade Step / Feather 再切第二層
//   邊緣光：pow(1 - N·V, exp2(lerp(3, 0, Power)))，加上去
//   MatCap：去掉透視歪斜的觀察空間法線當 UV，乘上主光顏色後加上去
// 省略的部分：外框線（UTS 的 _Farthest_Distance = 100 m，遠距形態都在 150 m 外，畫了也是 0 寬）、
// 高光、GI、自發光、法線貼圖、額外光源（Hound / Falcon 都沒用或是 0）。
//
// 材質由 HordeBoneBaker 從原本的 UTS 材質複製參數產生，不用手動建。
// 雜兵的 MeshRenderer 要把 Motion Vectors 設成 Camera：沒有 MotionVectors pass，它不知道頂點在動。

Shader "DEM/HordeToon"
{
    Properties
    {
        [MainTexture] _BaseMap ("底圖（UTS 的 _MainTex）", 2D) = "white" {}
        [MainColor] _BaseColor ("底色", Color) = (1, 1, 1, 1)
        [Toggle] _UseBaseAsShade ("暗部也用底圖（UTS 的 Use BaseAs1st）", Float) = 1
        _ShadeColor ("第一層暗部顏色", Color) = (0.87, 0.87, 0.87, 1)
        _Shade2Color ("第二層暗部顏色", Color) = (0, 0, 0, 1)
        _BaseStep ("第一層暗部位置（Base Color Step）", Range(0, 1)) = 0.2
        _BaseFeather ("第一層暗部柔邊（Base Shade Feather）", Range(0.0001, 1)) = 0.49
        _ShadeStep ("第二層暗部位置（1st Shade Color Step）", Range(0, 1)) = 0.2
        _ShadeFeather ("第二層暗部柔邊（1st/2nd Shades Feather）", Range(0.0001, 1)) = 0.49

        [Toggle] _RimLight ("邊緣光", Float) = 0
        _RimLightColor ("邊緣光顏色", Color) = (1, 1, 1, 1)
        _RimLightPower ("邊緣光範圍（UTS 的 RimLight Power）", Range(0, 1)) = 0.1

        [Toggle] _MatCap ("MatCap", Float) = 0
        [NoScaleOffset] _MatCapMap ("MatCap 貼圖", 2D) = "black" {}
        _MatCapColor ("MatCap 顏色", Color) = (1, 1, 1, 1)
        _MatCapBlur ("MatCap 模糊（mip 層級）", Range(0, 10)) = 0

        [Header(Horde ECS)]
        [Toggle(_HORDE_SKINNING)] _HordeSkinning ("骨頭貼圖蒙皮（HordeBoneBaker 產生的材質都會開）", Float) = 1
        [Toggle(_HORDE_SKIN_LITE)] _HordeSkinLite ("簡化蒙皮（只跟 1 根骨頭、不交叉淡入；遠距 LOD 用）", Float) = 0
        [NoScaleOffset] _HordeBoneTex ("骨頭貼圖", 2D) = "black" {}
        [HideInInspector] _HordeAnimA ("", Vector) = (0, 0, 0, 1)
        [HideInInspector] _HordeAnimB ("", Vector) = (0, 0, 0, 0)
        _HordeDissolveScale ("溶解花紋密度（每公尺）", Float) = 6
        _HordeDissolveWidth ("溶解邊緣寬度", Range(0.01, 0.5)) = 0.08
        [HDR] _HordeDissolveColor ("溶解邊緣發光", Color) = (4, 0.6, 0.1, 1)
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor, _ShadeColor, _Shade2Color;
            half _UseBaseAsShade, _BaseStep, _BaseFeather, _ShadeStep, _ShadeFeather;
            half _RimLight, _RimLightPower;
            half4 _RimLightColor;
            half _MatCap, _MatCapBlur;
            half4 _MatCapColor;
            float4 _HordeAnimA, _HordeAnimB;                 // ECS 逐隻覆寫（DOTS instanced），見 HordeSkinning.hlsl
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
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            #pragma multi_compile_instancing
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"   // Entities Graphics / GPU Resident Drawer 要這個變體
            #pragma shader_feature_local _HORDE_SKINNING
            #pragma shader_feature_local _HORDE_SKIN_LITE

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Assets/DEM_Horde/Shaders/HordeSkinning.hlsl"

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            TEXTURE2D(_MatCapMap); SAMPLER(sampler_MatCapMap);

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
            #if defined(_HORDE_SKINNING)
                float4 boneIndex : TEXCOORD4;
                float4 boneWeight : TEXCOORD5;
            #endif
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS : TEXCOORD2;
                float3 restPos : TEXCOORD3;      // 蒙皮前的位置：溶解花紋貼在模型上，不跟著動作滑動
                half fogFactor : TEXCOORD4;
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
                o.restPos = posOS;
            #if defined(_HORDE_SKINNING)
                HordeSkin(posOS, nrmOS, v.boneIndex, v.boneWeight);
            #endif
                VertexPositionInputs p = GetVertexPositionInputs(posOS);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(nrmOS);
                o.uv = TRANSFORM_TEX(v.uv, _BaseMap);
                o.fogFactor = ComputeFogFactor(p.positionCS.z);
                return o;
            }

            half4 frag(Varyings i, bool isFrontFace : SV_IsFrontFace) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
            #if defined(_HORDE_SKINNING)
                half dissolveEdge = HordeDissolveClip(i.restPos);
            #else
                half dissolveEdge = 1.0;
            #endif

                float3 N = normalize(i.normalWS) * (isFrontFace ? 1.0 : -1.0);
                float3 V = GetWorldSpaceNormalizeViewDir(i.positionWS);
                Light mainLight = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                half3 lightColor = saturate(mainLight.color);   // UTS 預設 Is_Filter_LightColor：主光先夾到 0..1

                half4 baseTex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv);
                half3 baseAlbedo = baseTex.rgb * _BaseColor.rgb;
                half3 shadeTex = lerp(half3(1, 1, 1), baseTex.rgb, _UseBaseAsShade);   // 沒有 1st Shade Map 時 UTS 用白色
                half3 shade1 = shadeTex * _ShadeColor.rgb;
                half3 shade2 = _Shade2Color.rgb;

                // UTS：Set_FinalShadowMask = saturate((step - halfLambert × 影子) / feather)（Shade Position 貼圖是白色時化簡）
                half halfLambert = 0.5 * dot(N, mainLight.direction) + 0.5;
                half shadowMask = saturate((_BaseStep - halfLambert * mainLight.shadowAttenuation) / max(_BaseFeather, 1e-4));
                half shade2Mask = saturate((_ShadeStep - halfLambert) / max(_ShadeFeather, 1e-4));
                half3 color = lerp(baseAlbedo, lerp(shade1, shade2, shade2Mask), shadowMask) * lightColor;

                // 邊緣光（UTS 預設也乘主光顏色）
                half rimArea = abs(1.0 - dot(N, V));
                half rim = saturate((pow(rimArea, exp2(lerp(3.0, 0.0, _RimLightPower))) - 0.0001) / (1.0 - 0.0001));
                color += _RimLight * rim * _RimLightColor.rgb * lightColor;

                // MatCap（加法模式）：UTS 的「去掉透視歪斜」觀察空間法線
                float3 viewNormal = mul((float3x3)UNITY_MATRIX_V, N) * float3(-1, -1, 1);
                float3 viewDirVS = mul((float3x3)UNITY_MATRIX_V, V) * float3(-1, -1, 1) + float3(0, 0, 1);
                float3 noSkew = viewDirVS * dot(viewDirVS, viewNormal) / viewDirVS.z - viewNormal;
                float2 matCapUV = noSkew.xy * 0.5 + 0.5;
                half3 matCap = SAMPLE_TEXTURE2D_LOD(_MatCapMap, sampler_MatCapMap, matCapUV, _MatCapBlur).rgb;
                color += _MatCap * matCap * _MatCapColor.rgb * lightColor;

                color += _HordeDissolveColor.rgb * (1.0 - dissolveEdge);   // 溶解邊緣發光（沒在溶解時 dissolveEdge = 1）
                color = MixFog(color, i.fogFactor);
                return half4(color, 1);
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
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #pragma shader_feature_local _HORDE_SKINNING
            #pragma shader_feature_local _HORDE_SKIN_LITE

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
            #include "Assets/DEM_Horde/Shaders/HordeSkinning.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
            #if defined(_HORDE_SKINNING)
                float4 boneIndex : TEXCOORD4;
                float4 boneWeight : TEXCOORD5;
            #endif
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 restPos : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings ShadowVert(Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                float3 posOS = v.positionOS.xyz;
                float3 nrmOS = v.normalOS;
                o.restPos = posOS;
            #if defined(_HORDE_SKINNING)
                HordeSkin(posOS, nrmOS, v.boneIndex, v.boneWeight);
            #endif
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
                return o;
            }

            half4 ShadowFrag(Varyings i) : SV_TARGET
            {
                UNITY_SETUP_INSTANCE_ID(i);
            #if defined(_HORDE_SKINNING)
                HordeDissolveClip(i.restPos);
            #endif
                return 0;
            }
            ENDHLSL
        }

        // 深度、深度法線：Depth Priming（PC_Renderer_DepthPriming）的 prepass 和 SSAO 要用
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex DepthVert
            #pragma fragment DepthFrag
            #pragma multi_compile_instancing
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"
            #pragma shader_feature_local _HORDE_SKINNING
            #pragma shader_feature_local _HORDE_SKIN_LITE
            #include "Assets/DEM_Horde/Shaders/HordeSkinning.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
            #if defined(_HORDE_SKINNING)
                float4 boneIndex : TEXCOORD4;
                float4 boneWeight : TEXCOORD5;
            #endif
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 restPos : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings DepthVert(Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 posOS = v.positionOS.xyz;
                o.restPos = posOS;
            #if defined(_HORDE_SKINNING)
                HordeSkinPosition(posOS, v.boneIndex, v.boneWeight);
            #endif
                o.positionCS = TransformObjectToHClip(posOS);
                return o;
            }

            half DepthFrag(Varyings i) : SV_TARGET
            {
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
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
            #pragma vertex DepthNormalsVert
            #pragma fragment DepthNormalsFrag
            #pragma multi_compile_instancing
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RenderingLayers.hlsl"
            #pragma shader_feature_local _HORDE_SKINNING
            #pragma shader_feature_local _HORDE_SKIN_LITE
            #include "Assets/DEM_Horde/Shaders/HordeSkinning.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
            #if defined(_HORDE_SKINNING)
                float4 boneIndex : TEXCOORD4;
                float4 boneWeight : TEXCOORD5;
            #endif
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS : TEXCOORD0;
                float3 restPos : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings DepthNormalsVert(Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 posOS = v.positionOS.xyz;
                float3 nrmOS = v.normalOS;
                o.restPos = posOS;
            #if defined(_HORDE_SKINNING)
                HordeSkin(posOS, nrmOS, v.boneIndex, v.boneWeight);
            #endif
                o.positionCS = TransformObjectToHClip(posOS);
                o.normalWS = TransformObjectToWorldNormal(nrmOS);
                return o;
            }

            void DepthNormalsFrag(Varyings i, out half4 outNormalWS : SV_Target0
            #ifdef _WRITE_RENDERING_LAYERS
                , out float4 outRenderingLayers : SV_Target1
            #endif
            )
            {
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
            #if defined(_HORDE_SKINNING)
                HordeDissolveClip(i.restPos);
            #endif
                outNormalWS = half4(NormalizeNormalPerPixel(i.normalWS), 0.0);
            #ifdef _WRITE_RENDERING_LAYERS
                outRenderingLayers = float4(EncodeMeshRenderingLayer(), 0, 0, 0);
            #endif
            }
            ENDHLSL
        }
    }
}
