// Diva Ex Machina - 空氣透視的參數（2026-11-30）
// 掛在 Screen Effect Manager（跟 MoonSkyController 同一個物件）。每台相機開始畫之前把參數設成全域變數，給 Hidden/DEM/AerialHaze 用
// （PC_Renderer 的 Full Screen Pass Renderer Feature）。只有 Tag = cameraTag 的遊戲相機會加；UI Camera、裝備頁攝影棚、
// 霧被關掉的時候（PreviewStudio 會關霧）強度都是 0。顏色 = RenderSettings.fogColor（MoonSkyController 每幀設的，跟著日夜變）× 色調。
// 2026-11-30 改：戰鬥距離 100～300 m 要清楚 → 開始距離 400 m + 淡入距離；RGB 各自的消光係數（藍色快）讓中距離偏藍而不是變白。
using UnityEngine;
using UnityEngine.Rendering;

namespace DivaExMachina.Sky
{
    [ExecuteAlways]
    public class AerialHaze : MonoBehaviour
    {
        [Tooltip("整體強度（0 = 關）")]
        [Range(0f, 1f)] public float strength = 1f;
        [Tooltip("地面高度的濃度（每公里）。越大越早變淡。")]
        [Min(0f)] public float densityPerKm = 0.35f;
        [Tooltip("這個距離（m）以內不加，近處的戰鬥畫面不受影響。")]
        [Min(0f)] public float startDistance = 400f;
        [Tooltip("開始距離之後，經過這麼多公尺才完全淡入（不會有一條起點的線）。")]
        [Min(1f)] public float fadeInDistance = 200f;
        [Tooltip("最多混到多少（1 = 完全變成霧色）。留一點，遠方的塔才不會變成一面牆。")]
        [Range(0f, 1f)] public float maxHaze = 0.7f;
        [Tooltip("RGB 各自的消光係數（乘在濃度上）。藍色大 → 中距離先偏藍，很遠才變淡。全部 1 = 單一霧色。")]
        public Vector3 channelExtinction = new Vector3(0.7f, 0.85f, 1.2f);
        [Tooltip("濃度以這個高度為準（m，世界座標）。")]
        public float baseHeight = 0f;
        [Tooltip("每往上這麼多公尺，濃度變成 1/e。越小，高處越清楚。")]
        [Min(1f)] public float heightFalloff = 180f;
        [Tooltip("乘在霧色上的色調。")]
        public Color tint = Color.white;
        [Tooltip("只對這個 Tag 的相機加。")]
        public string cameraTag = "MainCamera";
        [Tooltip("Scene 視窗也加（只是方便看，不影響遊戲）。")]
        public bool showInSceneView = false;

        static readonly int ParamsId = Shader.PropertyToID("_DEM_HazeParams");
        static readonly int HeightId = Shader.PropertyToID("_DEM_HazeHeight");
        static readonly int ColorId = Shader.PropertyToID("_DEM_HazeColor");
        static readonly int ExtraId = Shader.PropertyToID("_DEM_HazeExtra");

        void OnEnable() => RenderPipelineManager.beginCameraRendering += OnBeginCamera;

        void OnDisable()
        {
            RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
            Shader.SetGlobalVector(ParamsId, Vector4.zero);
        }

        void OnBeginCamera(ScriptableRenderContext context, Camera cam)
        {
            bool on = RenderSettings.fog && strength > 0f &&
                      ((cam.cameraType == CameraType.Game && cam.CompareTag(cameraTag)) ||
                       (showInSceneView && cam.cameraType == CameraType.SceneView));
            Shader.SetGlobalVector(ParamsId, new Vector4(densityPerKm / 1000f, startDistance, maxHaze, on ? strength : 0f));
            Shader.SetGlobalVector(HeightId, new Vector4(baseHeight, heightFalloff, 0f, 0f));
            Shader.SetGlobalColor(ColorId, RenderSettings.fogColor * tint);
            Shader.SetGlobalVector(ExtraId, new Vector4(channelExtinction.x, channelExtinction.y, channelExtinction.z, fadeInDistance));
        }
    }
}
