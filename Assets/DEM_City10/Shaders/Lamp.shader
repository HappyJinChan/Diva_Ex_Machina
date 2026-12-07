// Diva Ex Machina - 積木城市的燈（URP）：不受光照的自發光，配 Bloom 才有光暈。
// City10Baker 建 Lamp 開頭的材質槽時用這個 Shader（LampRed、LampAmber、LampSearch）。
// 閃爍：_BlinkRate > 0 時照時間閃。每棟建築的相位不同，相位放在 UV0.x（City10Baker.Merge 對 BC- 積木寫入），
// 同一棟的燈一起閃（真實的航空警示燈同一棟是同步的）。
Shader "DEM/Lamp"
{
    Properties
    {
        _Color ("燈色", Color) = (1, 0.1, 0.05, 1)
        _Intensity ("亮度（HDR 倍數，Bloom 的 Threshold 設 1 左右時，大於 1 才會發光暈）", Float) = 6
        _OffLevel ("熄的時候剩多少（燈罩本身的顏色）", Range(0, 1)) = 0.05
        _BlinkRate ("每秒閃幾次（0 = 常亮）", Float) = 0
        _BlinkDuty ("亮的時間比例", Range(0.05, 0.95)) = 0.35
        _FogAmount ("受霧影響的程度（燈光穿得過霧，比牆面少一點）", Range(0, 1)) = 0.5
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Assets/DEM_Sky/Shaders/DemFog.hlsl"   // 霧色跟著天空漸層
        CBUFFER_START(UnityPerMaterial)
            float4 _Color;
            float _Intensity, _OffLevel, _BlinkRate, _BlinkDuty, _FogAmount;
        CBUFFER_END
        ENDHLSL

        Pass
        {
            Name "Unlit"
            Tags { "LightMode" = "UniversalForward" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float phase : TEXCOORD0; float fog : TEXCOORD1; float3 positionWS : TEXCOORD2; };

            Varyings vert(Attributes v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Varyings o;
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.phase = v.uv.x;
                o.fog = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float k = 1.0;
                if (_BlinkRate > 0.0)
                {
                    float t = frac(_Time.y * _BlinkRate + i.phase);
                    // 亮起來快、熄掉慢一點（像燈泡的餘暉）
                    k = smoothstep(0.0, 0.03, t) * (1.0 - smoothstep(_BlinkDuty, _BlinkDuty + 0.12, t));
                }
                float3 col = _Color.rgb * _Intensity * lerp(_OffLevel, 1.0, k);
                col = lerp(col, DemMixFog(col, i.fog, i.positionWS), _FogAmount);
                return half4(col, 1.0);
            }
            ENDHLSL
        }

        // 深度：Depth Priming、SSAO 要用
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            struct Attributes { float4 positionOS : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; };
            Varyings vert(Attributes v) { UNITY_SETUP_INSTANCE_ID(v); Varyings o; o.positionCS = TransformObjectToHClip(v.positionOS.xyz); return o; }
            half frag(Varyings i) : SV_Target { return i.positionCS.z; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float3 normalWS : TEXCOORD0; };
            Varyings vert(Attributes v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                return o;
            }
            half4 frag(Varyings i) : SV_Target { return half4(NormalizeNormalPerPixel(i.normalWS), 0.0); }
            ENDHLSL
        }
    }
    Fallback Off
}
