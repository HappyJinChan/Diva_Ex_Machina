// Diva Ex Machina - 月面天空控制：太陽、地球光、天空、霧、環境光一起照太陽的角度變。
// 用法：場景裡放兩盞 Directional Light，一盞當太陽（之後晝夜系統只要轉它），一盞當地球光（放在地球的方向，固定不動：
//   月球潮汐鎖定，地球在天上幾乎不會移動）。天空材質用 DEM/MoonSky，掛上這個元件，三個欄位拖進去。
// 這個元件每幀做的事：
//   1. 把太陽、地球的方向和星空旋轉寫給天空 Shader。
//   2. 太陽在地平線下就熄掉；地球光照地球的圓缺變亮變暗（月面深夜看到的是接近滿圓的地球，最亮）。
//   3. 主光（有陰影的那盞）交給目前比較亮的那盞：白天太陽、夜晚地球。
//   4. 環境光（三色）、霧的顏色跟著天空的地平線、天頂色走。
using UnityEngine;
using UnityEngine.Rendering;

namespace DivaExMachina.Sky
{
    [ExecuteAlways]
    public class MoonSkyController : MonoBehaviour
    {
        [Header("燈光")]
        [Tooltip("太陽：Directional Light。晝夜系統只要轉這盞")]
        public Light sun;
        [Tooltip("地球光：Directional Light，放在地球的方向（光從地球打下來），之後不用動")]
        public Light earthLight;
        [Tooltip("天空材質（Shader：DEM/MoonSky）。會設成 Lighting 的天空盒")]
        public Material skyMaterial;

        [Header("太陽")]
        public float sunMaxIntensity = 2.0f;
        public Color sunColorHigh = new Color(1.0f, 0.96f, 0.9f);
        public Color sunColorLow = new Color(1.0f, 0.6f, 0.35f);

        [Header("地球光")]
        [Tooltip("滿地球時的強度，夜晚的主光。遊戲的夜晚要看得清楚（電影的 day for night 做法：整體暗一點、偏藍，但不是真的黑），所以比真實的地球光亮很多")]
        public float earthlightMax = 1.0f;
        public Color earthColor = new Color(0.62f, 0.72f, 0.95f);

        [Header("星空")]
        [Tooltip("星空跟著太陽一起轉（月面的一天裡星星也會繞一圈）。這是額外的固定偏移")]
        public Vector3 starOffsetEuler = new Vector3(0, 0, 23f);
        public bool starsFollowSun = true;

        [Header("環境光（三色）")]
        public float ambientDay = 1.0f;
        public Color ambientGroundTint = new Color(0.18f, 0.2f, 0.14f);
        [Tooltip("白天的天空、地平線環境光往「亮度一樣的中性暖灰」拉多少。0 = 照天空顏色（很藍）。\n" +
                 "天空色直接當環境光，背光面會整片染藍，角色（UTS）跟場景對不起來（Jin 2026-11-26）")]
        [Range(0, 1)] public float ambientDayNeutral = 0f;
        [Tooltip("夜晚的環境光三色（天、地平線、地面）。夜晚不照天空顏色算（夜空太暗，照著算整片死黑），直接用這三個。\n" +
                 "太暗看不見；太亮會灰灰平平、沒有夜晚感。SSAO 只壓暗環境光，這裡太低 SSAO 也看不出來")]
        public Color nightAmbientSky = new Color(0.16f, 0.2f, 0.32f);
        public Color nightAmbientEquator = new Color(0.11f, 0.13f, 0.18f);
        public Color nightAmbientGround = new Color(0.05f, 0.055f, 0.05f);

        [Header("霧（月面有改造過的大氣）")]
        public bool fog = true;
        [Tooltip("指數平方霧。0.0007：1 km 外剩約一半、2 km 外只剩剪影")]
        public float fogDensity = 0.0007f;
        [Tooltip("霧色 = 天空地平線色 × 這個倍數")]
        public float fogBrightness = 1.0f;

        [Header("目前狀態（唯讀）")]
        [SerializeField] float sunElevation;
        [SerializeField] float earthLitFraction;
        [SerializeField] string mainLight;

        static readonly int ID_SunDir = Shader.PropertyToID("_SunDir");
        static readonly int ID_EarthDir = Shader.PropertyToID("_EarthDir");
        static readonly int ID_StarRot = Shader.PropertyToID("_StarRot");
        static readonly int ID_FogZenith = Shader.PropertyToID("_DEM_SkyFogZenith");     // DemFog.hlsl：霧色跟著天空漸層
        static readonly int ID_FogHorizon = Shader.PropertyToID("_DEM_SkyFogHorizon");

        void OnEnable()
        {
            if (skyMaterial != null) RenderSettings.skybox = skyMaterial;
        }

        void OnDisable()
        {
            Shader.SetGlobalVector(ID_FogZenith, Vector4.zero);                      // 關掉：霧回到 Unity 原本的單色
        }

        void Update()
        {
            if (sun == null || earthLight == null) return;
            Vector3 sunDir = -sun.transform.forward;                 // 指向天上的太陽
            Vector3 earthDir = -earthLight.transform.forward;        // 指向天上的地球
            Shader.SetGlobalVector(ID_SunDir, sunDir);
            Shader.SetGlobalVector(ID_EarthDir, earthDir);
            var q = Quaternion.Euler(starOffsetEuler);
            if (starsFollowSun) q = sun.transform.rotation * q;
            Shader.SetGlobalMatrix(ID_StarRot, Matrix4x4.Rotate(Quaternion.Inverse(q)));

            float up = sunDir.y;
            sunElevation = Mathf.Asin(Mathf.Clamp(up, -1, 1)) * Mathf.Rad2Deg;
            float dayK = Smooth(-0.12f, 0.25f, up);
            float sunK = Smooth(-0.05f, 0.12f, up);                  // 太陽沉下去就沒有直射光
            // 地球的圓缺：從地球看，太陽跟月球的夾角。太陽在地球的正對面時是滿地球
            earthLitFraction = (1f - Vector3.Dot(sunDir, earthDir)) * 0.5f;
            float earthK = earthLitFraction * (1f - 0.85f * dayK) * Smooth(-0.05f, 0.1f, earthDir.y);

            sun.intensity = sunMaxIntensity * sunK;
            sun.color = Color.Lerp(sunColorLow, sunColorHigh, Smooth(0.0f, 0.35f, up));
            sun.enabled = sun.intensity > 0.001f;
            earthLight.intensity = earthlightMax * earthK;
            earthLight.color = earthColor;
            earthLight.enabled = earthLight.intensity > 0.001f;

            // URP 只有一盞平行光能投影：交給比較亮的那盞
            bool sunMain = sun.intensity >= earthLight.intensity;
            var main = sunMain ? sun : earthLight;
            var other = sunMain ? earthLight : sun;
            RenderSettings.sun = main;
            if (main.shadows == LightShadows.None) main.shadows = LightShadows.Soft;
            other.shadows = LightShadows.None;
            mainLight = main.name;

            // 環境光、霧：跟天空同一組顏色
            if (skyMaterial != null)
            {
                Color zen = Color.Lerp(skyMaterial.GetColor("_NightZenith"), skyMaterial.GetColor("_DayZenith"), dayK);
                Color hor = Color.Lerp(skyMaterial.GetColor("_NightHorizon"), skyMaterial.GetColor("_DayHorizon"), dayK);
                // 白天照天空顏色算，夜晚用固定的夜晚環境光，中間照太陽高度混
                RenderSettings.ambientMode = AmbientMode.Trilight;
                // 白天：天頂色 × 0.8、地平線色 × 0.5。原本天頂 × 2（白天天頂是 0.22, 0.42, 0.78，×2 藍色超過 1），
                // 環境光太強，UTS 卡通 Shader 的角色會整個泛白發藍（2026-11-17 修正）
                RenderSettings.ambientSkyColor = Color.Lerp(nightAmbientSky, Neutralize(zen * 0.8f * ambientDay), dayK);
                RenderSettings.ambientEquatorColor = Color.Lerp(nightAmbientEquator, Neutralize(hor * 0.5f * ambientDay), dayK);
                RenderSettings.ambientGroundColor = Color.Lerp(nightAmbientGround, ambientGroundTint * ambientDay, dayK);
                RenderSettings.fog = fog;
                RenderSettings.fogMode = FogMode.ExponentialSquared;
                RenderSettings.fogDensity = fogDensity;
                RenderSettings.fogColor = hor * fogBrightness * skyMaterial.GetFloat("_Exposure");
                // 霧色跟著天空漸層（2026-12-01）：天頂、地平線色（線性，跟天空 Shader 收到的一樣）和漸層寬度給 DemFog.hlsl。
                // 只用比例（天空色 ÷ 地平線色），所以霧的亮度倍數、曝光照舊
                Color zl = zen.linear, hl = hor.linear;
                Shader.SetGlobalVector(ID_FogZenith, new Vector4(zl.r, zl.g, zl.b, 1f));
                Shader.SetGlobalVector(ID_FogHorizon, new Vector4(hl.r, hl.g, hl.b, skyMaterial.GetFloat("_HorizonExp")));
            }
        }

        // 往同亮度的暖灰拉（亮度用 Rec.709 權重，線性空間）
        Color Neutralize(Color c)
        {
            float lum = 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;
            Color warmGray = new Color(lum * 1.04f, lum, lum * 0.94f, c.a);
            return Color.Lerp(c, warmGray, ambientDayNeutral);
        }

        static float Smooth(float a, float b, float x)
        {
            float t = Mathf.Clamp01((x - a) / (b - a));
            return t * t * (3f - 2f * t);
        }
    }
}
