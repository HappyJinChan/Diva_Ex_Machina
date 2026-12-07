// Diva Ex Machina - Pure Nature 植被的全域參數（2026-12-01）。
// Pure Nature 的 shader（BK/Grass、BK/Vegetation Leaves／Trunk、DEM/Tree Billboard）讀幾個全域變數：風（WindPower 等）和草的淡出距離（GrassRenderDist）。
// 原本由 Pure Nature 的 BK_EnvironmentManager 設定，但那個元件在編輯模式也會改 RenderSettings 的霧色和環境光，跟我們的天空系統打架，所以不用它，
// 改用這個只設全域變數的元件（掛在 Test.unity 的 Screen Effect Manager）。
//
// 草的淡出（BK/Grass）：alpha × (1 − (深度 − D/2) / max(D, 100))，再用 alpha 0.5 裁切；D = GrassRenderDist。
// 草葉在係數 < 0.5 時消失 → 消失距離 ≈ D/2 + 0.5 × max(D, 100)。地形的草顯示距離 100 m 時 D = 90（約 95 m 消失、45 m 開始變稀），不會在 100 m 硬切。
using UnityEngine;

namespace DivaExMachina.City10
{
    [ExecuteAlways]
    public class DemVegetationGlobals : MonoBehaviour
    {
        [Header("草的淡出（BK/Grass）")]
        [Tooltip("GrassRenderDist。草大約在 D/2 + 0.5 × max(D, 100) 公尺消失；地形的草顯示距離 100 m 時用 90")]
        [Min(0f)] public float grassRenderDist = 90f;

        [Header("風（Pure Nature 的樹、草）")]
        [Tooltip("主要的風力，0 = 不動")]
        [Range(0f, 5f)] public float windPower = 0f;
        public float windSpeed = 1f;
        [Tooltip("陣風")]
        [Range(0f, 10f)] public float burstsPower = 0f;
        public float burstsSpeed = 5f;
        public float burstsScale = 10f;
        [Tooltip("葉子的細微抖動")]
        [Range(0f, 1f)] public float microPower = 0f;
        public float microSpeed = 1f;
        public float microFrequency = 3f;

        static readonly int GrassRenderDistId = Shader.PropertyToID("GrassRenderDist");
        static readonly int WindPowerId = Shader.PropertyToID("WindPower");
        static readonly int WindSpeedId = Shader.PropertyToID("WindSpeed");
        static readonly int WindBurstsPowerId = Shader.PropertyToID("WindBurstsPower");
        static readonly int WindBurstsSpeedId = Shader.PropertyToID("WindBurstsSpeed");
        static readonly int WindBurstsScaleId = Shader.PropertyToID("WindBurstsScale");
        static readonly int MicroPowerId = Shader.PropertyToID("MicroPower");
        static readonly int MicroSpeedId = Shader.PropertyToID("MicroSpeed");
        static readonly int MicroFrequencyId = Shader.PropertyToID("MicroFrequency");

        void OnEnable() { Apply(); }
        void OnValidate() { Apply(); }
        void Update() { Apply(); }   // 全域變數可能被別的東西改掉（例如換場景），每幀設一次，成本很低

        public void Apply()
        {
            Shader.SetGlobalFloat(GrassRenderDistId, grassRenderDist);
            Shader.SetGlobalFloat(WindPowerId, windPower);
            Shader.SetGlobalFloat(WindSpeedId, windSpeed);
            Shader.SetGlobalFloat(WindBurstsPowerId, burstsPower);
            Shader.SetGlobalFloat(WindBurstsSpeedId, burstsSpeed);
            Shader.SetGlobalFloat(WindBurstsScaleId, burstsScale);
            Shader.SetGlobalFloat(MicroPowerId, microPower);
            Shader.SetGlobalFloat(MicroSpeedId, microSpeed);
            Shader.SetGlobalFloat(MicroFrequencyId, microFrequency);
        }
    }
}
