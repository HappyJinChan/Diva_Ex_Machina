// Diva Ex Machina - 雜兵遠距的假影子（2026-12-06）
//
// 一片貼地的 quad（HordeBoneBaker 產生，UV 0..1），在 fragment 算橢圓漸層，用相乘混合把地面壓暗。
// 只放在 LOD1 以後；LOD0 有真的影子。上千隻時陰影 pass 每個 cascade 都要再蒙皮畫一次，這片 quad 只要 2 個三角形。
// _HordeAnimB.w = 溶解進度（HordeAnimationSystem 寫入，DOTS instanced），狼溶掉時影子跟著淡掉。
// 影子重疊的地方會疊黑；沒用 stencil 擋，避免跟其他 shader 的 stencil 用法衝突。

Shader "DEM/HordeBlobShadow"
{
    Properties
    {
        _ShadowColor ("影子顏色（相乘，越暗越黑）", Color) = (0.35, 0.37, 0.42, 1)
        _Softness ("邊緣柔和度", Range(0.05, 1)) = 0.7
        [HideInInspector] _HordeAnimA ("", Vector) = (0, 0, 0, 1)
        [HideInInspector] _HordeAnimB ("", Vector) = (0, 0, 0, 0)
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-100" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }

        Pass
        {
            Name "BlobShadow"
            Tags { "LightMode" = "UniversalForward" }
            Blend DstColor Zero
            ZWrite Off
            Cull Off
            Offset -1, -1

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"   // Entities Graphics / GPU Resident Drawer 要這個變體

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _ShadowColor;
                half _Softness;
                float4 _HordeAnimA, _HordeAnimB;
            CBUFFER_END

            #ifdef UNITY_DOTS_INSTANCING_ENABLED
            UNITY_DOTS_INSTANCING_START(MaterialPropertyMetadata)
                UNITY_DOTS_INSTANCED_PROP(float4, _HordeAnimA)
                UNITY_DOTS_INSTANCED_PROP(float4, _HordeAnimB)
            UNITY_DOTS_INSTANCING_END(MaterialPropertyMetadata)
            #define _HordeAnimB UNITY_ACCESS_DOTS_INSTANCED_PROP_WITH_DEFAULT(float4, _HordeAnimB)
            #endif

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 uvFade : TEXCOORD0;   // xy = 以中心為 0 的 -1..1 座標，z = 1 - 溶解
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.uvFade = float3(v.uv * 2.0 - 1.0, 1.0 - saturate(_HordeAnimB.w));
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half r = length(i.uvFade.xy);
                half a = 1.0 - smoothstep(1.0 - _Softness, 1.0, r);
                a *= i.uvFade.z;
                return half4(lerp(half3(1, 1, 1), _ShadowColor.rgb, a), 1);
            }
            ENDHLSL
        }
    }
}
