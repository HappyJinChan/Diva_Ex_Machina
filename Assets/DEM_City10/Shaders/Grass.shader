// Diva Ex Machina - 草（Terrain 的 Paint Details，網格草叢 + GPU Instancing）（2026-11-27）
//   網格是 City10GrassTool 產生的一叢細葉草；頂點色 r = 高度（0 根部、1 葉尖），g = 每片葉子的隨機值，b = 擺動相位。
//   Terrain 用 Instancing 畫網格草時不會套 Healthy / Dry 顏色，所以顏色全部在這裡算：
//     根部 = 地面顏色（工具從地形材質的「地面・主」抄過來），往上漸層到葉尖顏色；葉尖顏色用世界座標的大範圍雜訊在兩色之間變化。
//   打光跟 DEM/Terrain 一樣（亮面、陰影面兩個色調），法線大部分朝上，草跟地面的明暗接得起來。
//   風：沿風向推進的大範圍陣風波 + 每片葉子的小幅抖動；陣風經過時葉尖稍微變亮。
//   遠處由密到疏：每叢草照位置分到一個隨機的消失距離（_FadeStart～_FadeEnd），越遠剩下的越少，到 Detail Distance 剛好全部消失。不投影子（省效能），會接收影子。
//   相機越高，消失距離越近（_HighStart～_HighEnd 之間縮到 _HighFadeScale 倍）：玩家多半在飛，高處看草地主要靠地面。
//   _UseGround = 1（City10GrassTool 同步）：草的顏色直接讀草根位置的地面顏色（跟 DEM/Terrain 草地地面同一套算法），
//   根部稍暗、葉尖稍亮，草葉跟地面同色，淡出時看不出邊。
// 草的種類（2026-11-30）：City10GrassTool 產生三種網格（高草 GrassClump、矮草 GrassShort、小花 GrassFlower），共用這個材質。
//   遠處的花不讓它小於 _FlowerMinPixels 像素（照 Humus「Phone-wire AA」：撐大到最小像素，再照縮小比例降低覆蓋率），
//   覆蓋率用「花色往草色混」代替透明度。花比一個像素小時風一吹會忽隱忽現地閃，撐大後遠處是穩定的淡色小點。
//   網格 UV0 = 花心位置（xyz，物件座標）+ 花的半徑（w）；只有花的頂點有，三個 pass 都要撐，深度才對得上。
//   頂點色 a < 0.5 的是花（a = 0 花瓣、0.25 花心）：顏色不讀地面，改用 _FlowerColor / _FlowerColor2（照世界座標雜訊成片換色），其他（打光、風、淡出）照舊。
Shader "DEM/Grass"
{
    Properties
    {
        [Header(Color)]
        _RootColor ("根部・甲（地面顏色）", Color) = (0.231, 0.255, 0.216, 1)
        _RootColor2 ("根部・乙（地面顏色）", Color) = (0.231, 0.255, 0.216, 1)
        _TipColor ("葉尖・甲", Color) = (0.46, 0.56, 0.22, 1)
        _TipColor2 ("葉尖・乙", Color) = (0.58, 0.58, 0.28, 1)
        _GradientPower ("漸層曲線（越大根部越長）", Range(0.3, 3)) = 1.2
        _ColorNoiseScale ("甲乙兩色變化的尺度（公尺）", Float) = 35
        _BladeVariation ("每片葉子的明暗差", Range(0, 0.5)) = 0.12

        [Header(Color from ground (synced by City10GrassTool))]
        _UseGround ("顏色取地面（0 = 用上面的根部／葉尖色）", Range(0, 1)) = 0
        [NoScaleOffset] _GroundTex ("地面草地貼圖", 2D) = "grey" {}
        _GroundScale ("貼圖一格幾公尺", Float) = 4
        _GroundTint ("色調・濕", Color) = (1, 1, 1, 1)
        _GroundTint2 ("色調・乾", Color) = (1.08, 1.04, 0.85, 1)
        _GroundDryCoverage ("乾草地的面積", Range(0, 1)) = 0.4
        _GroundDrySlope ("坡度讓草變乾的程度", Range(0, 1)) = 0.5
        _GroundSaturation ("飽和度", Range(0, 1.5)) = 1
        _GroundContrast ("貼圖明暗對比・遠", Range(0.5, 4)) = 1
        _GroundContrastNear ("貼圖明暗對比・近", Range(0.5, 4)) = 1
        _GroundDarkContrastMax ("變暗那一側的對比上限", Range(0.5, 4)) = 4
        _GroundFarScale ("遠層貼圖一格幾公尺", Float) = 45
        _GroundFarStart ("開始換成中遠層的距離", Float) = 30
        _GroundFarEnd ("完全換成中遠層的距離", Float) = 120
        _GroundMacroScale ("地形大範圍明暗尺度（公尺）", Float) = 240
        _GroundMacroStrength ("地形大範圍明暗強度", Range(0, 0.5)) = 0.12
        _RootShade ("根部亮度", Range(0, 1.5)) = 0.85
        _TipLight ("葉尖亮度", Range(0.5, 2)) = 1.25
        _TipTint ("葉尖色偏", Color) = (1.02, 1.05, 0.9, 1)

        [Header(Flowers (GrassFlower mesh))]
        _FlowerColor ("花・甲", Color) = (0.86, 0.86, 0.8, 1)
        _FlowerColor2 ("花・乙", Color) = (0.95, 0.82, 0.4, 1)
        _FlowerColorScale ("甲乙花色成片的尺度（公尺）", Float) = 30
        _FlowerCenter ("花心", Color) = (0.9, 0.62, 0.15, 1)
        _FlowerMinPixels ("花在畫面上最少幾個像素（半徑）", Range(0, 4)) = 1.5
        _FlowerFarBoost ("遠處的花明顯程度（1 = 照面積守恆）", Range(0.5, 4)) = 1.5

        [Header(Toon lighting)]
        _ShadeColor ("陰影面的光量", Color) = (0.62, 0.66, 0.78, 1)
        _ShadeStep ("亮暗界線（N·L）", Range(-1, 1)) = 0
        _ShadeFeather ("界線軟硬", Range(0.001, 1)) = 0.35
        _LitFalloff ("亮面隨角度變暗的程度", Range(0, 1)) = 0.25
        _NormalUp ("法線朝上的比例（1 = 跟地面一樣）", Range(0, 1)) = 0.85

        [Header(Wind)]
        _WindDir ("風向（XZ）", Vector) = (1, 0, 0.35, 0)
        _WindStrength ("陣風推動量（公尺）", Range(0, 0.5)) = 0.12
        _WindSpeed ("陣風速度（每秒幾個波長）", Range(0, 2)) = 0.35
        _WindScale ("陣風波長（公尺）", Float) = 14
        _FlutterStrength ("葉子抖動量（公尺）", Range(0, 0.1)) = 0.02
        _FlutterSpeed ("葉子抖動速度", Range(0, 10)) = 3.5
        _GustBrighten ("陣風經過時葉尖變亮", Range(0, 0.5)) = 0.15

        [Header(Distance)]
        _FadeStart ("開始變稀的距離（公尺）", Float) = 40
        _FadeEnd ("全部消失的距離（公尺，配合 Detail Distance）", Float) = 78
        _ShrinkSpan ("每叢縮回所花的距離（公尺）", Float) = 6
        _HighStart ("相機離地多高開始縮短距離（公尺）", Float) = 5
        _HighEnd ("相機離地多高縮到最短（公尺）", Float) = 40
        _HighFadeScale ("最短是原本的幾倍", Range(0.05, 1)) = 0.4
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" "UniversalMaterialType" = "Lit" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        CBUFFER_START(UnityPerMaterial)
            float4 _RootColor, _RootColor2, _TipColor, _TipColor2;
            float _GradientPower, _ColorNoiseScale, _BladeVariation;
            float4 _ShadeColor;
            float _ShadeStep, _ShadeFeather, _LitFalloff, _NormalUp;
            float4 _WindDir;
            float _WindStrength, _WindSpeed, _WindScale, _FlutterStrength, _FlutterSpeed, _GustBrighten;
            float _FadeStart, _FadeEnd, _ShrinkSpan, _HighStart, _HighEnd, _HighFadeScale;
            float _UseGround, _GroundScale, _GroundMacroScale, _GroundMacroStrength, _RootShade, _TipLight;
            float4 _GroundTint, _GroundTint2, _TipTint;
            float _GroundDryCoverage, _GroundDrySlope, _GroundSaturation, _GroundContrast, _GroundContrastNear, _GroundDarkContrastMax, _GroundFarScale, _GroundFarStart, _GroundFarEnd;
            float4 _FlowerColor, _FlowerColor2, _FlowerCenter;
            float _FlowerColorScale, _FlowerMinPixels, _FlowerFarBoost;
        CBUFFER_END
        TEXTURE2D(_GroundTex); SAMPLER(sampler_GroundTex);

        float GrassHash21(float2 p)
        {
            p = frac(p * float2(123.34, 456.21));
            p += dot(p, p + 45.32);
            return frac(p.x * p.y);
        }
        float GrassValueNoise(float2 x)
        {
            float2 i = floor(x), f = frac(x);
            float2 u = f * f * (3.0 - 2.0 * f);
            float a = GrassHash21(i), b = GrassHash21(i + float2(1, 0)), c = GrassHash21(i + float2(0, 1)), d = GrassHash21(i + float2(1, 1));
            return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
        }

        // 草叢根部（物件原點）的世界座標
        float3 GrassRootWS() { return GetObjectToWorldMatrix()._m03_m13_m23; }

        // 草地乾燥度：跟 DEM/Terrain 的 DemGrassDry() 同一個算法（_ColorNoiseScale = 地形的 _GrassColorNoiseScale）
        float GrassDry(float2 xz, float slopeDeg)
        {
            float2 dq = xz / max(_ColorNoiseScale, 0.1);
            float2 wp = float2(GrassValueNoise(dq * 1.7 + 11.3), GrassValueNoise(dq * 1.7 + 27.1)) - 0.5;
            float dn = GrassValueNoise(dq + wp * 1.2) * 0.65 + GrassValueNoise(dq * 3.3 + wp + 5.1) * 0.35;
            float th = 1.0 - _GroundDryCoverage;
            float d = smoothstep(th - 0.12, th + 0.12, dn);
            return saturate(d + saturate((slopeDeg - 6.0) / 16.0) * _GroundDrySlope);
        }

        // 草根位置的地面顏色：跟 DEM/Terrain 的草地地面同一套算法（三個尺度距離混合的草地貼圖 × 乾濕色調 × 對比、飽和度 × 大範圍明暗），
        // 用比較模糊的 mipmap（一叢草大概幾十公分，取那一帶的平均色）。改 DEM/Terrain 那邊要一起改。
        // 坡度：Terrain 的草照 alignToGround（0.7）貼齊地面，從物件的上方向推回地面坡度
        float3 GrassGroundColor(float2 xz)
        {
            float3 upWS = normalize(GetObjectToWorldMatrix()._m01_m11_m21);
            float slopeDeg = degrees(acos(saturate(upWS.y))) / 0.7;
            float sg = 1.0 / max(_GroundScale, 0.01);
            float2 ga = xz * sg;
            float2 gb = float2(ga.x * 0.8 - ga.y * 0.6, ga.x * 0.6 + ga.y * 0.8) * 0.27 + 0.37;
            float3 tA = SAMPLE_TEXTURE2D_LOD(_GroundTex, sampler_GroundTex, ga, 6).rgb;
            float3 tB = SAMPLE_TEXTURE2D_LOD(_GroundTex, sampler_GroundTex, gb, 4).rgb;
            float3 tex = lerp(tA, tB, 0.3);
            float fk = smoothstep(_GroundFarStart, max(_GroundFarEnd, _GroundFarStart + 1.0), distance(GrassRootWS(), GetCameraPositionWS()));
            [branch] if (fk > 0.001)
            {
                float sf = _GroundScale / max(_GroundFarScale, 0.01);
                float2 gf = float2(ga.x * 0.28 + ga.y * 0.96, -ga.x * 0.96 + ga.y * 0.28) * sf + 0.71;
                float3 tC = SAMPLE_TEXTURE2D_LOD(_GroundTex, sampler_GroundTex, gf, 2).rgb;
                tex = lerp(tex, lerp(tB, tC, 0.55), fk);
            }
            float3 tAvg = SAMPLE_TEXTURE2D_LOD(_GroundTex, sampler_GroundTex, float2(0.5, 0.5), 12).rgb;
            float3 tD = tex - tAvg;
            float tCon = lerp(_GroundContrastNear, _GroundContrast, fk);
            tex = max(tAvg + tD * (dot(tD, float3(0.2126, 0.7152, 0.0722)) < 0.0 ? min(tCon, _GroundDarkContrastMax) : tCon), 0.0);
            float3 gc = tex * lerp(_GroundTint.rgb, _GroundTint2.rgb, GrassDry(xz, slopeDeg));
            gc = max(lerp(dot(gc, float3(0.2126, 0.7152, 0.0722)).xxx, gc, _GroundSaturation), 0.0);
            float2 q = xz / max(_GroundMacroScale, 1.0);
            float nz = GrassValueNoise(q) * 0.5 + GrassValueNoise(q * 3.7 + 17.0) * 0.3 + GrassValueNoise(q * 11.3 + 41.0) * 0.2;
            return gc * (1.0 + (nz - 0.5) * 2.0 * _GroundMacroStrength);
        }

        // 花撐到最少 _FlowerMinPixels 像素（Humus Phone-wire AA）：以花心為中心放大，回傳覆蓋率（原本面積 ÷ 撐大後的面積）
        float FlowerMinPixel(inout float3 posOS, float4 color, float4 uv)
        {
            if (color.a >= 0.5 || uv.w <= 0.0) return 1.0;
            float sc = length(GetObjectToWorldMatrix()._m00_m10_m20);
            float dist = max(distance(TransformObjectToWorld(uv.xyz), GetCameraPositionWS()), 0.01);
            float px = uv.w * sc * abs(UNITY_MATRIX_P._m11) * _ScreenParams.y * 0.5 / dist;   // 畫進 RenderTexture 時投影 Y 翻轉，_m11 是負的
            float k = max(1.0, _FlowerMinPixels / max(px, 1e-4));
            // 花朝上，低角度看時上下被壓扁，撐大後仍然不到一個像素；撐大的同時轉向相機（k 到 2 時完全面向相機）
            float3 cWS = TransformObjectToWorld(uv.xyz);
            float3 d = TransformObjectToWorld(posOS) - cWS;
            float3 V = normalize(cWS - GetCameraPositionWS());
            float3 R = normalize(cross(float3(0, 1, 0), V) + float3(1e-5, 0, 0));
            float3 U = cross(V, R);
            float face = saturate(k - 1.0);
            d = lerp(d, R * d.x + U * d.z, face) * k;
            posOS = TransformWorldToObject(cWS + d);
            // 覆蓋率 = 原本投影面積 ÷ 撐大後的投影面積：花是面，面積變 k² 倍（電線是線，只除 k）；
            // 原本朝上的花低角度看只剩 sinE 那麼大，轉向相機後變成整朵，也要算進去。_FlowerFarBoost 讓遠處的花稍微明顯一點
            float sinE = max(abs(V.y), 0.08);
            return saturate(_FlowerFarBoost * sinE / (k * k * lerp(sinE, 1.0, face)));
        }


        // 距離縮回 + 風。h = 頂點高度（0..1），phase = 葉子相位。回傳陣風強度（0..1）給顏色用
        float GrassDeform(inout float3 posWS, float3 rootWS, float h, float phase)
        {
            // 遠處由密到疏：每一叢照根部位置分到一個隨機的消失距離（_FadeStart～_FadeEnd 之間），
            // 到了那個距離前 _ShrinkSpan 公尺內縮回根部。越遠留下的草叢越少，邊緣不會是一條整齊的線
            float dist = distance(rootWS, GetCameraPositionWS());
            float2 hp = frac(rootWS.xz * 0.0173) * 173.0;             // 先縮小座標再雜湊，世界座標很大時 frac 才不會失準
            float rnd = frac(sin(dot(hp, float2(12.9898, 78.233))) * 43758.5453);
            float vanish = lerp(_FadeStart, max(_FadeEnd, _FadeStart + 0.01), rnd);
            float hAbove = GetCameraPositionWS().y - rootWS.y;
            vanish *= lerp(1.0, _HighFadeScale, saturate((hAbove - _HighStart) / max(_HighEnd - _HighStart, 0.01)));
            float keep = saturate((vanish - dist) / max(_ShrinkSpan, 0.01));
            keep = keep * keep * (3.0 - 2.0 * keep);
            posWS = rootWS + (posWS - rootWS) * keep;

            float2 wd = _WindDir.xz;
            wd = dot(wd, wd) > 1e-6 ? normalize(wd) : float2(1, 0);
            float t = _Time.y;
            float wave = dot(rootWS.xz, wd) / max(_WindScale, 0.1) - t * _WindSpeed;
            float g = sin(wave * 6.2831853) * 0.5 + 0.5;
            g *= g;
            // 波前沿橫向用雜訊打斷，不會是一條條直線
            float br = GrassValueNoise(float2(dot(rootWS.xz, float2(-wd.y, wd.x)), wave * 3.0) / max(_WindScale * 0.6, 0.1));
            float gust = saturate(g * (0.55 + 0.9 * br));
            float sway = (0.2 + 0.8 * gust) * _WindStrength;
            float flutter = sin(t * _FlutterSpeed + phase * 6.2831853 + rootWS.x * 0.37 + rootWS.z * 0.29) * _FlutterStrength;
            float bend = h * h * keep;
            posWS.xz += (wd * sway + float2(-wd.y, wd.x) * flutter) * bend;
            posWS.y -= bend * sway * 0.35;
            return gust;
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull Off
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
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
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"   // GPU Resident Drawer（BatchRendererGroup）畫 MeshRenderer 要這個變體

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Assets/DEM_Sky/Shaders/DemFog.hlsl"   // 霧色跟著天空漸層

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 color : COLOR;
                float4 uv0 : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                half3 albedo : TEXCOORD2;
                half fogFactor : TEXCOORD3;
            #ifdef _ADDITIONAL_LIGHTS_VERTEX
                half3 vertexLight : TEXCOORD4;
            #endif
                DECLARE_LIGHTMAP_OR_SH(staticLightmapUV, vertexSH, 5);
            #ifdef USE_APV_PROBE_OCCLUSION
                float4 probeOcclusion : TEXCOORD6;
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

                float h = v.color.r;
                float3 rootWS = GrassRootWS();
                float3 posOS = v.positionOS.xyz;
                float cover = FlowerMinPixel(posOS, v.color, v.uv0);
                float3 posWS = TransformObjectToWorld(posOS);
                float gust = GrassDeform(posWS, rootWS, h, v.color.b);

                // 顏色：根部 → 葉尖漸層，葉尖在甲乙兩色之間隨位置變化
                float2 q = rootWS.xz / max(_ColorNoiseScale, 0.1);
                float cn = GrassValueNoise(q) * 0.6 + GrassValueNoise(q * 2.7 + 5.3) * 0.4;
                float ck = smoothstep(0.3, 0.7, cn);
                half3 tip = lerp(_TipColor.rgb, _TipColor2.rgb, ck);
                half3 root = lerp(_RootColor.rgb, _RootColor2.rgb, ck);      // 跟 DEM/Terrain 的草地甲乙兩色同一個雜訊，根部接得上地面
                half3 c = lerp(root, tip, pow(saturate(h), _GradientPower));
                [branch] if (_UseGround > 0.5)
                {
                    float3 g = GrassGroundColor(rootWS.xz);
                    c = g * lerp(_RootShade.xxx, _TipLight * _TipTint.rgb, pow(saturate(h), _GradientPower));
                }
                // 花瓣（頂點色 a = 0）：甲乙花色照位置成片換，每朵稍有明暗差
                half3 leafC = c;
                [branch] if (v.color.a < 0.5)
                {
                    float2 fq = rootWS.xz / max(_FlowerColorScale, 0.1);
                    float fn = GrassValueNoise(fq + 71.3) * 0.7 + GrassValueNoise(fq * 3.1 + 19.7) * 0.3;
                    c = lerp(_FlowerColor.rgb, _FlowerColor2.rgb, smoothstep(0.45, 0.55, fn));
                    c = v.color.a > 0.1 ? _FlowerCenter.rgb : c;            // 花心（a = 0.25）
                    c = lerp(leafC, c, cover);                                // 撐大的花照覆蓋率往草色混
                }
                c *= 1.0 + (v.color.g - 0.5) * 2.0 * _BladeVariation;
                c *= 1.0 + gust * _GustBrighten * h;
                o.albedo = c;

                float3 nWS = normalize(lerp(TransformObjectToWorldNormal(v.normalOS), float3(0, 1, 0), _NormalUp));
                o.normalWS = nWS;
                o.positionWS = posWS;
                o.positionCS = TransformWorldToHClip(posWS);
                o.fogFactor = ComputeFogFactor(o.positionCS.z);
            #ifdef _ADDITIONAL_LIGHTS_VERTEX
                o.vertexLight = VertexLighting(posWS, nWS);
            #endif
                OUTPUT_SH4(posWS, nWS, GetWorldSpaceNormalizeViewDir(posWS), o.vertexSH, o.probeOcclusion);
                return o;
            }

            // 卡通打光：跟 DEM/Terrain 的 DemToonLighting 一樣
            half3 GrassToonLighting(InputData inputData, half3 albedo)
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

                InputData inp = (InputData)0;
                inp.positionWS = i.positionWS;
                inp.positionCS = i.positionCS;
                inp.normalWS = normalize(i.normalWS);
                inp.viewDirectionWS = GetWorldSpaceNormalizeViewDir(i.positionWS);
            #if defined(MAIN_LIGHT_CALCULATE_SHADOWS)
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

                half3 c = GrassToonLighting(inp, i.albedo);
                c = DemMixFog(c, inp.fogCoord, inp.positionWS);
                outColor = half4(c, 1.0);
            #ifdef _WRITE_RENDERING_LAYERS
                outRenderingLayers = EncodeMeshRenderingLayer();
            #endif
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R
            Cull Off
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"   // GPU Resident Drawer（BatchRendererGroup）畫 MeshRenderer 要這個變體

            struct Attributes { float4 positionOS : POSITION; float4 color : COLOR; float4 uv0 : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID UNITY_VERTEX_OUTPUT_STEREO };

            Varyings vert(Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 posOS = v.positionOS.xyz;
                FlowerMinPixel(posOS, v.color, v.uv0);
                float3 posWS = TransformObjectToWorld(posOS);
                GrassDeform(posWS, GrassRootWS(), v.color.r, v.color.b);
                o.positionCS = TransformWorldToHClip(posWS);
                return o;
            }

            half frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                return i.positionCS.z;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On
            Cull Off
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RenderingLayers.hlsl"
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"   // GPU Resident Drawer（BatchRendererGroup）畫 MeshRenderer 要這個變體

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float4 color : COLOR; float4 uv0 : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float3 normalWS : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID UNITY_VERTEX_OUTPUT_STEREO };

            Varyings vert(Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 posOS = v.positionOS.xyz;
                FlowerMinPixel(posOS, v.color, v.uv0);
                float3 posWS = TransformObjectToWorld(posOS);
                GrassDeform(posWS, GrassRootWS(), v.color.r, v.color.b);
                o.positionCS = TransformWorldToHClip(posWS);
                o.normalWS = normalize(lerp(TransformObjectToWorldNormal(v.normalOS), float3(0, 1, 0), _NormalUp));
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
