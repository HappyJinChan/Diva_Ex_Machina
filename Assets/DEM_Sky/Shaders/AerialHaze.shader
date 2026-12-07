// Diva Ex Machina - 空氣透視（2026-11-30）
// 戰鬥鏡頭（Main Camera）照距離和高度混一層天空色的薄霧，遠處偏藍、變淡，畫面有縱深。Unity 的霧（MoonSkyController）照舊，這層疊在上面。
// 用法：PC_Renderer 的 Full Screen Pass Renderer Feature（Before Rendering Transparents、需要 Depth、Fetch Color Buffer 開），
//   材質 Assets/DEM_Sky/AerialHaze.mat；參數由 AerialHaze.cs 每台相機開始畫之前設成全域變數（不是戰鬥鏡頭、霧關掉時強度 0）。
// 公式：指數高度霧（濃度 = 地面濃度 × exp(−(高度 − 基準高度) / 衰減高度)），沿視線積分得光學深度，
//   haze = 最大濃度 × (1 − exp(−光學深度 × 通道係數))。「開始距離」以內不加，之後經過「淡入距離」平滑淡入；天空（深度在最遠）不加。
// 2026-11-30 改：Jin 戰鬥距離 100～300 m，第一版從 150 m 開始、往白混，畫面像被霧籠罩。改成起點在戰鬥距離外 + 平滑淡入，
//   RGB 各自的消光係數（Inigo Quilez「Fog」的做法，藍色衰減快）：中距離只微微偏藍、保持飽和，很遠才變淡。
//   各通道濃度不同，不能用 alpha 混合，改成讀畫面顏色（_BlitTexture）自己混。
// 透明物件在這層之後畫，不會被加上（它們有 Unity 的霧）。
Shader "Hidden/DEM/AerialHaze"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off ZTest Always Cull Off
        Blend Off

        Pass
        {
            Name "AerialHaze"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Assets/DEM_Sky/Shaders/DemFog.hlsl"   // 霧色跟著天空漸層（2026-12-01）

            float4 _DEM_HazeColor;    // rgb = 薄霧顏色（霧色 × 色調）
            float4 _DEM_HazeParams;   // x 地面濃度（每公尺）、y 開始距離、z 最大濃度、w 強度（0 = 關）
            float4 _DEM_HazeHeight;   // x 基準高度、y 衰減高度
            float4 _DEM_HazeExtra;    // xyz RGB 消光係數、w 淡入距離

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 uv = input.texcoord;
                half4 scene = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv);
                if (_DEM_HazeParams.w <= 0.0) return scene;
                float d = SampleSceneDepth(uv);
            #if UNITY_REVERSED_Z
                if (d <= 1e-6) return scene;                            // 天空
            #else
                d = lerp(UNITY_NEAR_CLIP_VALUE, 1, d);
                if (d >= 0.999999) return scene;
            #endif
                float3 P = ComputeWorldSpacePosition(uv, d, UNITY_MATRIX_I_VP);
                float3 C = GetCameraPositionWS();
                float3 v = P - C;
                float dist = length(v);
                float dd = max(dist - _DEM_HazeParams.y, 0.0);
                if (dd <= 0.0) return scene;
                float ramp = smoothstep(0.0, 1.0, dd / max(_DEM_HazeExtra.w, 1.0));   // 開始距離之後平滑淡入

                float H = max(_DEM_HazeHeight.y, 1.0);
                float y0 = clamp((C.y - _DEM_HazeHeight.x) / H, -4.0, 40.0);
                float k = clamp(v.y / H, -40.0, 40.0);
                float avg = abs(k) > 1e-3 ? (1.0 - exp(-k)) / k : 1.0;   // 沿視線 exp(−高度) 的平均
                float tau = _DEM_HazeParams.x * dd * exp(-y0) * avg;
                float3 haze = (1.0 - exp(-tau * _DEM_HazeExtra.xyz)) * (_DEM_HazeParams.z * _DEM_HazeParams.w * ramp);
                half3 hc = _DEM_HazeColor.rgb * DemSkyFogRatio(v / max(dist, 1e-4));   // 高出地平線的地方用那個方向的天空色
                return half4(lerp(scene.rgb, hc, saturate(haze)), scene.a);
            }
            ENDHLSL
        }
    }
}
