// Diva Ex Machina - 月面天空（天空盒 Shader，URP）
// 三層：大氣漸層（照太陽高度在白天、黃昏、夜晚之間變）＋ 星空（NASA SVS Deep Star Maps，等距圓柱）＋ 地球（固定方向的圓盤，
// 明暗照太陽方向，所以有圓缺；可以調成戰後污染的灰褐色）。
// 方向參數由 MoonSkyController 每幀寫入：_SunDir、_EarthDir（指向天上的太陽、地球）、_StarRot（星空旋轉的反矩陣）。
Shader "DEM/MoonSky"
{
    Properties
    {
        [Header(Stars)]
        [NoScaleOffset] _StarTex ("星空（等距圓柱 EXR，天球座標）", 2D) = "black" {}
        _StarIntensity ("星空亮度", Float) = 1.0
        _StarHorizonFade ("地平線附近星星變淡", Range(0, 1)) = 0.6

        [Header(Earth)]
        [NoScaleOffset] _EarthTex ("地球表面（等距圓柱）", 2D) = "gray" {}
        _EarthRadius ("地球視直徑的一半（度）", Range(0.5, 20)) = 6.0
        _EarthSpin ("地球自轉（度）", Float) = 0
        _EarthBrightness ("地球亮度", Float) = 1.5
        _EarthNightSide ("地球暗面亮度（地球反照、城市殘光）", Range(0, 0.2)) = 0.015
        _EarthPollution ("污染程度（0 = 藍色彈珠，1 = 灰褐濁雲）", Range(0, 1)) = 0.6
        _EarthPollutionColor ("污染色", Color) = (0.55, 0.48, 0.38, 1)
        _EarthRimColor ("地球大氣邊緣色", Color) = (0.45, 0.6, 0.9, 1)

        [Header(Sun)]
        _SunRadius ("太陽視直徑的一半（度）", Range(0.1, 5)) = 0.6
        _SunColor ("太陽顏色", Color) = (1.0, 0.95, 0.85, 1)
        _SunIntensity ("太陽亮度", Float) = 30

        [Header(Atmosphere)]
        _DayZenith ("白天天頂", Color) = (0.22, 0.42, 0.78, 1)
        _DayHorizon ("白天地平線", Color) = (0.68, 0.78, 0.9, 1)
        _DuskHorizon ("黃昏地平線", Color) = (0.95, 0.5, 0.25, 1)
        _NightZenith ("夜晚天頂", Color) = (0.012, 0.02, 0.05, 1)
        _NightHorizon ("夜晚地平線（讓建築輪廓跟天空分開）", Color) = (0.07, 0.09, 0.14, 1)
        _GroundColor ("地平線以下", Color) = (0.03, 0.035, 0.03, 1)
        _HorizonExp ("地平線漸層寬度", Range(1, 16)) = 4
        _Exposure ("整體曝光", Float) = 1.0
    }

    SubShader
    {
        Tags { "Queue" = "Background" "RenderType" = "Background" "PreviewType" = "Skybox" "RenderPipeline" = "UniversalPipeline" }
        Cull Off ZWrite Off

        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_StarTex);  SAMPLER(sampler_StarTex);
            TEXTURE2D(_EarthTex); SAMPLER(sampler_EarthTex);

            CBUFFER_START(UnityPerMaterial)
                float _StarIntensity, _StarHorizonFade;
                float _EarthRadius, _EarthSpin, _EarthBrightness, _EarthNightSide, _EarthPollution;
                float4 _EarthPollutionColor, _EarthRimColor;
                float _SunRadius, _SunIntensity;
                float4 _SunColor;
                float4 _DayZenith, _DayHorizon, _DuskHorizon, _NightZenith, _NightHorizon, _GroundColor;
                float _HorizonExp, _Exposure;
            CBUFFER_END

            // MoonSkyController 寫的全域參數
            float3 _SunDir;
            float3 _EarthDir;
            float4x4 _StarRot;

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 dir : TEXCOORD0; };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.dir = v.positionOS.xyz;
                return o;
            }

            float2 Equirect(float3 d)
            {
                // u：經度（atan2），v：緯度；用 LOD 0 取樣，避開 atan2 接縫處的 mip 錯誤
                return float2(atan2(d.x, d.z) / (2.0 * PI) + 0.5, asin(clamp(d.y, -1.0, 1.0)) / PI + 0.5);
            }

            float3 Sky(float3 d, float3 sunDir, out float dayK)
            {
                float sunUp = sunDir.y;
                dayK = smoothstep(-0.12, 0.25, sunUp);                 // 0 = 夜、1 = 白天
                float duskK = exp(-sunUp * sunUp / 0.02) * smoothstep(-0.3, -0.05, sunUp + 0.1);   // 太陽貼著地平線時最大
                float h = saturate(d.y);
                float t = pow(1.0 - h, _HorizonExp);
                float3 zen = lerp(_NightZenith.rgb, _DayZenith.rgb, dayK);
                float3 hor = lerp(_NightHorizon.rgb, _DayHorizon.rgb, dayK);
                // 黃昏：太陽那一側的地平線偏暖
                float2 fd = normalize(d.xz + 1e-5), fs = normalize(sunDir.xz + 1e-5);
                float side = pow(saturate(dot(fd, fs) * 0.5 + 0.5), 3.0);
                hor = lerp(hor, _DuskHorizon.rgb, duskK * side);
                float3 col = lerp(zen, hor, t);
                // 太陽周圍的光暈（白天、黃昏）
                float sd = saturate(dot(d, sunDir));
                col += _SunColor.rgb * (pow(sd, 64.0) * 0.6 + pow(sd, 8.0) * 0.08) * saturate(dayK + duskK);
                // 地平線以下
                float g = saturate(-d.y * 6.0);
                return lerp(col, _GroundColor.rgb * (0.3 + 0.7 * dayK), g);
            }

            half4 frag(Varyings i) : SV_Target
            {
                float3 d = normalize(i.dir);
                // 全域參數沒人寫的時候（材質預覽、場景裡還沒有 MoonSkyController）是零向量，normalize 會變 NaN、整片黑。
                // 這時改用預設：夜晚（太陽在地平線下）、地球在前上方、星空不轉
                float3 sunDir = dot(_SunDir, _SunDir) > 1e-8 ? normalize(_SunDir) : normalize(float3(0.3, -0.5, -0.8));
                float3 earthDir = dot(_EarthDir, _EarthDir) > 1e-8 ? normalize(_EarthDir) : normalize(float3(0.3, 0.45, 1.0));
                float dayK;
                float3 col = Sky(d, sunDir, dayK);
                float above = saturate(d.y * 20.0 + 0.5);              // 地平線以上才有星星、太陽、地球

                // ---- 地球 ----
                float er = radians(_EarthRadius);
                float cosA = dot(d, earthDir);
                float earthMask = 0.0;
                // 不放在 if 裡：fwidth 在分支裡會有問題。step(0, cosA) 擋掉背面的鏡像
                {
                    float3 up0 = abs(earthDir.y) < 0.99 ? float3(0, 1, 0) : float3(1, 0, 0);
                    float3 right = normalize(cross(up0, earthDir));
                    float3 up = cross(earthDir, right);
                    float3 p = d - earthDir * cosA;
                    float sr = sin(er);
                    float x = dot(p, right) / sr, y = dot(p, up) / sr;
                    float r2 = x * x + y * y;
                    float edge = fwidth(sqrt(r2)) * 1.5 + 1e-4;
                    earthMask = (1.0 - smoothstep(1.0 - edge, 1.0, sqrt(r2))) * step(0.0, cosA);
                    float z = sqrt(saturate(1.0 - r2));
                    float3 n = right * x + up * y - earthDir * z;     // 朝向觀看者那半球的法線
                    float lon = atan2(x, z) + radians(_EarthSpin);
                    float2 uv = float2(lon / (2.0 * PI) + 0.5, asin(clamp(y, -1.0, 1.0)) / PI + 0.5);
                    float3 alb = SAMPLE_TEXTURE2D_LOD(_EarthTex, sampler_EarthTex, uv, 0).rgb;
                    float lum = dot(alb, float3(0.3, 0.59, 0.11));
                    alb = lerp(alb, _EarthPollutionColor.rgb * (0.6 + 0.8 * lum), _EarthPollution);
                    float ndl = saturate(dot(n, sunDir));
                    float term = smoothstep(-0.05, 0.15, dot(n, sunDir));
                    float3 lit = alb * (ndl * 0.85 + 0.15 * term) * _EarthBrightness + alb * _EarthNightSide;
                    float rim = pow(1.0 - z, 3.0);
                    lit += _EarthRimColor.rgb * rim * (0.2 + 0.8 * term) * _EarthBrightness * 0.6;
                    // 白天隔著大氣，地球比較淡
                    lit = lerp(lit, col + lit * 0.35, dayK * 0.8);
                    col = lerp(col, lit, earthMask * above);
                }

                // ---- 星空 ----（被地球擋住、白天看不到、地平線附近變淡）
                float3 sd = mul((float3x3)_StarRot, d);
                if (dot(sd, sd) < 1e-8) sd = d;                       // _StarRot 沒人寫（全零矩陣）就不轉
                float3 stars = SAMPLE_TEXTURE2D_LOD(_StarTex, sampler_StarTex, Equirect(sd), 0).rgb;
                float starK = _StarIntensity * (1.0 - dayK) * (1.0 - earthMask) * above
                              * lerp(1.0, saturate(d.y * 3.0), _StarHorizonFade);
                col += stars * starK;

                // ---- 太陽圓盤 ----
                float sc = dot(d, sunDir);
                float sr0 = cos(radians(_SunRadius));
                float sunDisc = smoothstep(sr0 - 0.00002, sr0 + 0.00002, sc) * (1.0 - earthMask) * above;
                col += _SunColor.rgb * _SunIntensity * sunDisc;

                return half4(col * _Exposure, 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
