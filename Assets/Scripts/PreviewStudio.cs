using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 裝備頁 / 製作頁的預覽攝影棚。掛在攝影棚根物件上（預覽角色和 Crafting Object 都放在它底下）。
///
/// Preview Cameras 其中一台啟用的期間（裝備頁 / 製作頁打開時）是「攝影棚模式」：
///   · 把場景裡其他的平行光（太陽）關掉，換成攝影棚自己的燈，RenderSettings.sun 指向攝影棚的主光；
///   · 燈光組對齊這台相機的方向，所以不管鏡頭轉到哪裡，打光都一樣（跟著鏡頭的攝影棚光）；
///   · 關掉霧。
/// 頁面關掉（相機停用）就全部還原。
///
/// 為什麼不用 Rendering Layers 擋太陽：UTS 就算主光被 Light Layer 擋掉，亮暗分界還是照主光的方向算，
/// 只是顏色變成環境光，所以預覽角色的光影方向會跟著太陽變。直接換掉主光比較乾淨。
///
/// 裝甲專用光（2026-11-24）：皮膚是 UTS，光的顏色超過 1 會被截掉（_Is_Filter_LightColor）；裝甲是 PBR，沒有上限。
/// 場景的太陽強度 2，所以在場景裡裝甲吃 2、皮膚吃 1。攝影棚只有一盞主光的話，兩邊吃一樣多，
/// 主光拉高皮膚爆白、壓低裝甲變黑。所以用 Light Layers 分開：用 Armor Shaders 的 Renderer 多標一個 Rendering Layer，
/// Armor Lights 只照這個 Layer，裝甲吃「主光 + 裝甲專用光」，皮膚只吃主光。
///
/// 另外，攝影棚底下的所有 Renderer（包含執行時才生成的：鏡像出來的裝甲武器、製作頁的武器零件）：
///   · Layer 設成 Preview Layer；
///   · 環境光改用這裡設定的固定 SH（Light Probe Usage = Custom Provided），月面天空怎麼變都不影響。
/// </summary>
[DefaultExecutionOrder(32000)]
public class PreviewStudio : MonoBehaviour
{
    [Header("相機")]
    [Tooltip("裝備頁的 UI Camera、製作頁的 Crafting Camera。")]
    [SerializeField] private Camera[] previewCameras = new Camera[0];

    [Header("Layer")]
    [Tooltip("攝影棚底下所有物件會被設成這個 Layer。Preview Cameras 的 Culling Mask 要包含它。")]
    [SerializeField] private string previewLayerName = "Preview";

    [Header("燈光")]
    [Tooltip("燈光組的根物件。渲染時會轉成和相機同一個方向，底下的燈用相機空間擺放（+Z = 鏡頭看的方向）。")]
    [SerializeField] private Transform lightRig;
    [Tooltip("主光（平行光）。渲染預覽時當作 URP 的 Main Light，UTS 的亮暗分界跟著它走。")]
    [SerializeField] private Light keyLight;
    [Tooltip("其他攝影棚燈（補光、輪廓光）。")]
    [SerializeField] private Light[] extraLights = new Light[0];
    [Tooltip("只照裝甲的燈（Rendering Layer = Armor Rendering Layer）。方向通常和主光一樣，強度 ≈ 場景太陽強度 − 主光強度。")]
    [SerializeField] private Light[] armorLights = new Light[0];
    [Tooltip("裝甲 Renderer 多標的 Rendering Layer（0～31，Project Settings > Tags and Layers > Rendering Layers）。0 是 Default，不要用。")]
    [Range(1, 31)] [SerializeField] private int armorRenderingLayer = 1;
    [Tooltip("用這些 Shader 的 Renderer 算是裝甲。")]
    [SerializeField] private string[] armorShaders = { "DEM/Armor" };
    [Tooltip("攝影棚模式時關掉場景裡其他的平行光（太陽、地球光）。")]
    [SerializeField] private bool disableSceneDirectionalLights = true;
    [Tooltip("連點光源、聚光燈也一起關（槍口火光、場景裡的燈）。")]
    [SerializeField] private bool disableAllSceneLights = true;
    [Tooltip("渲染預覽時關掉霧。")]
    [SerializeField] private bool disableFog = true;

    [Header("環境光（固定 SH）")]
    [SerializeField] private bool overrideAmbient = true;
    [ColorUsage(false, true)] [SerializeField] private Color ambientSky = new Color(0.42f, 0.45f, 0.52f);
    [ColorUsage(false, true)] [SerializeField] private Color ambientEquator = new Color(0.32f, 0.33f, 0.36f);
    [ColorUsage(false, true)] [SerializeField] private Color ambientGround = new Color(0.16f, 0.15f, 0.15f);
    [Min(0f)] [SerializeField] private float ambientIntensity = 1f;

    [Header("掃描")]
    [Tooltip("每隔幾秒檢查一次攝影棚底下有沒有新的 Renderer（換裝、製作頁換零件）。")]
    [Min(0.05f)] [SerializeField] private float rescanInterval = 0.25f;

    private int _previewLayer = -1;
    private readonly List<Renderer> _renderers = new List<Renderer>();
    private readonly List<Transform> _transforms = new List<Transform>();
    private readonly List<Light> _disabledLights = new List<Light>();
    private Light[] _sceneLights = new Light[0];
    private float _lightRefreshTimer;
    private float _scanTimer;
    private int _signature;
    private bool _dirty = true;
    private MaterialPropertyBlock _mpb;
    private readonly List<Material> _mats = new List<Material>();
    private readonly SphericalHarmonicsL2[] _shArray = new SphericalHarmonicsL2[1];

    // 攝影棚模式（裝備頁 / 製作頁打開的期間）
    private bool _studioMode;
    private bool _savedFog;
    private Light _savedSun;

    public int PreviewLayer => _previewLayer;

    /// <summary>底下的 Renderer 有變（例如鏡像剛重建）時呼叫，下一幀就重新套 Layer / SH。</summary>
    public void MarkDirty() => _dirty = true;

    private void Awake()
    {
        _mpb = new MaterialPropertyBlock();
        _previewLayer = LayerMask.NameToLayer(previewLayerName);
        if (_previewLayer < 0)
            Debug.LogWarning($"PreviewStudio: 找不到 Layer '{previewLayerName}'，物件的 Layer 不會被修改。", this);
        uint bit = ArmorBit;
        for (int i = 0; i < armorLights.Length; i++)
            if (armorLights[i] != null) SetLightRenderingLayers(armorLights[i], bit);
        SetStudioLights(false);
    }

    // URP 實際讀的是 UniversalAdditionalLightData.renderingLayers（它的 setter 會同步 Light.renderingLayerMask）。
    // 只改 Light.renderingLayerMask 的話 URP 可能還是用舊值，所以兩邊都設。用反射，不必直接參照 URP 的組件。
    public static void SetLightRenderingLayers(Light light, uint mask)
    {
        light.renderingLayerMask = (int)mask;
        foreach (var c in light.GetComponents<Component>())
        {
            if (c == null || c.GetType().Name != "UniversalAdditionalLightData") continue;
            var prop = c.GetType().GetProperty("renderingLayers");
            if (prop == null || !prop.CanWrite) continue;
            try
            {
                var t = prop.PropertyType;
                object v;
                if (t == typeof(uint)) v = mask;
                else if (t == typeof(int)) v = (int)mask;
                else
                {
                    // Unity 6 可能是 RenderingLayerMask：找它的 uint → RenderingLayerMask 隱含轉換
                    var op = t.GetMethod("op_Implicit", new[] { typeof(uint) });
                    v = op != null ? op.Invoke(null, new object[] { mask }) : null;
                }
                if (v != null) prop.SetValue(c, v);
                else Debug.LogWarning($"[PreviewStudio] 不認得 renderingLayers 的型別 {t}，請在 {light.name} 的 Inspector 手動設定 Rendering Layers。", light);
            }
            catch (System.Exception e)
            {
                Debug.LogWarning($"[PreviewStudio] 設定 {light.name} 的 Rendering Layers 失敗：{e.Message}。請在 Inspector 手動設定。", light);
            }
        }
    }

    private uint ArmorBit => 1u << Mathf.Clamp(armorRenderingLayer, 1, 31);

    private bool IsArmor(Renderer r)
    {
        r.GetSharedMaterials(_mats);
        for (int i = 0; i < _mats.Count; i++)
        {
            var m = _mats[i];
            if (m == null || m.shader == null) continue;
            for (int k = 0; k < armorShaders.Length; k++)
                if (m.shader.name == armorShaders[k]) return true;
        }
        return false;
    }

    private void OnEnable()
    {
        RenderPipelineManager.beginCameraRendering += OnBeginCamera;
        Application.onBeforeRender += OnBeforeRender;
        _dirty = true;
        _lightRefreshTimer = 0f;
    }

    private void OnDisable()
    {
        RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
        Application.onBeforeRender -= OnBeforeRender;
        if (_studioMode) ExitStudio();
        SetStudioLights(false);
    }

    private void OnValidate() => _dirty = true;

    // 2026-11-24 改：原本只在預覽相機渲染的那一刻（beginCameraRendering）關太陽、開攝影棚的燈，畫完再還原。
    // 實測場景的燈還是照得到預覽角色：Unity 6 的 URP 在這個回呼之前就已經決定好這一幀有哪些燈，回呼裡開關燈來不及。
    // 改成「裝備頁 / 製作頁打開的期間」整段切換：LateUpdate 裡進入攝影棚模式（關太陽、開燈、關霧），頁面關掉再還原。
    // 頁面打開時戰鬥鏡頭是關的（UIManager 切相機組），所以這段時間關太陽不會被看到。
    private void LateUpdate()
    {
        Camera active = FirstActivePreviewCamera();
        if (active == null)
        {
            if (_studioMode) ExitStudio();
            return;
        }
        if (!_studioMode) EnterStudio();

        // 每幀確認：MoonSkyController（ExecuteAlways）每個 Update 都會把太陽打開、改 RenderSettings.sun 和霧
        Enforce(active);

        _scanTimer -= Time.unscaledDeltaTime;
        if (_dirty || _scanTimer <= 0f)
        {
            _scanTimer = rescanInterval;
            GetComponentsInChildren(true, _renderers);
            int sig = ComputeSignature();
            if (_dirty || sig != _signature)
            {
                _dirty = false;
                _signature = sig;
                ApplyToChildren();
            }
        }

        _lightRefreshTimer -= Time.unscaledDeltaTime;
        if (_lightRefreshTimer <= 0f)
        {
            _lightRefreshTimer = 2f;
            _sceneLights = FindObjectsByType<Light>(FindObjectsSortMode.None);
        }
    }

    // 2026-11-24：LateUpdate 之後還有別的腳本（或執行順序更晚的）可能又把燈打開，
    // 所以在 Application.onBeforeRender（所有 Update / LateUpdate 之後、這一幀開始渲染之前）再強制一次。
    private void OnBeforeRender()
    {
        if (!_studioMode) return;
        Camera active = FirstActivePreviewCamera();
        if (active == null) { ExitStudio(); return; }
        Enforce(active);
    }

    private void Enforce(Camera active)
    {
        DisableSceneLights();
        SetStudioLights(true);
        if (disableFog) RenderSettings.fog = false;
        if (keyLight != null) RenderSettings.sun = keyLight;
        if (lightRig != null && active != null) lightRig.rotation = active.transform.rotation;
    }

    private Camera FirstActivePreviewCamera()
    {
        for (int i = 0; i < previewCameras.Length; i++)
            if (previewCameras[i] != null && previewCameras[i].isActiveAndEnabled) return previewCameras[i];
        return null;
    }

    private bool IsPreviewCamera(Camera cam)
    {
        for (int i = 0; i < previewCameras.Length; i++)
            if (previewCameras[i] == cam) return true;
        return false;
    }

    // ---------------------------------------------------------------- Layer / SH

    private int ComputeSignature()
    {
        unchecked
        {
            int h = 17;
            for (int i = 0; i < _renderers.Count; i++)
                if (_renderers[i] != null) h = h * 31 + _renderers[i].GetInstanceID();
            return h;
        }
    }

    private void ApplyToChildren()
    {
        if (_previewLayer >= 0)
        {
            GetComponentsInChildren(true, _transforms);
            for (int i = 0; i < _transforms.Count; i++)
                if (_transforms[i].gameObject.layer != _previewLayer)
                    _transforms[i].gameObject.layer = _previewLayer;
        }

        if (overrideAmbient) _shArray[0] = BuildAmbientSH();

        uint bit = ArmorBit;
        for (int i = 0; i < _renderers.Count; i++)
        {
            var r = _renderers[i];
            if (r == null) continue;
            r.renderingLayerMask = IsArmor(r) ? (r.renderingLayerMask | bit) : (r.renderingLayerMask & ~bit);
            if (overrideAmbient)
            {
                r.lightProbeUsage = LightProbeUsage.CustomProvided;
                r.GetPropertyBlock(_mpb);
                _mpb.CopySHCoefficientArraysFrom(_shArray);
                r.SetPropertyBlock(_mpb);
            }
            else if (r.lightProbeUsage == LightProbeUsage.CustomProvided)
            {
                r.lightProbeUsage = LightProbeUsage.BlendProbes;
            }
        }
    }

    // 三色環境光（天、地平線、地）近似成 SH
    private SphericalHarmonicsL2 BuildAmbientSH()
    {
        var sh = new SphericalHarmonicsL2();
        sh.Clear();
        float k = ambientIntensity;
        sh.AddAmbientLight(ambientEquator * k);
        sh.AddDirectionalLight(Vector3.up, (ambientSky - ambientEquator) * k, 1f);
        sh.AddDirectionalLight(Vector3.down, (ambientGround - ambientEquator) * k, 1f);
        return sh;
    }

    // ---------------------------------------------------------------- 攝影棚模式

    private void EnterStudio()
    {
        _studioMode = true;
        _sceneLights = FindObjectsByType<Light>(FindObjectsSortMode.None);
        _lightRefreshTimer = 2f;
        _savedFog = RenderSettings.fog;
        _savedSun = RenderSettings.sun;
        _disabledLights.Clear();
        Enforce(FirstActivePreviewCamera());
        _dirty = true;
        Debug.Log($"[PreviewStudio] 進入攝影棚模式：關掉場景的燈 {_disabledLights.Count} 盞，主光 = {(keyLight != null ? keyLight.name : "（沒有設定）")}", this);
    }

    private void ExitStudio()
    {
        _studioMode = false;
        SetStudioLights(false);
        for (int i = 0; i < _disabledLights.Count; i++)
            if (_disabledLights[i] != null) _disabledLights[i].enabled = true;
        _disabledLights.Clear();
        RenderSettings.fog = _savedFog;
        RenderSettings.sun = _savedSun;
    }

    private void DisableSceneLights()
    {
        for (int i = 0; i < _sceneLights.Length; i++)
        {
            var l = _sceneLights[i];
            if (l == null || !l.enabled || IsStudioLight(l)) continue;
            bool dir = l.type == LightType.Directional;
            if (dir ? !disableSceneDirectionalLights : !disableAllSceneLights) continue;
            if (!l.gameObject.activeInHierarchy) continue;
            l.enabled = false;
            if (!_disabledLights.Contains(l)) _disabledLights.Add(l);
        }
    }

    // 燈光組在相機真正渲染前再對齊一次（Cinemachine 在 LateUpdate 才移動相機，順序不一定在這個腳本之前）
    private void OnBeginCamera(ScriptableRenderContext ctx, Camera cam)
    {
        if (_studioMode && lightRig != null && IsPreviewCamera(cam)) lightRig.rotation = cam.transform.rotation;
    }

    private bool IsStudioLight(Light l)
    {
        if (l == keyLight) return true;
        for (int i = 0; i < extraLights.Length; i++)
            if (extraLights[i] == l) return true;
        for (int i = 0; i < armorLights.Length; i++)
            if (armorLights[i] == l) return true;
        return false;
    }

    private void SetStudioLights(bool on)
    {
        if (keyLight != null) keyLight.enabled = on;
        for (int i = 0; i < extraLights.Length; i++)
            if (extraLights[i] != null) extraLights[i].enabled = on;
        for (int i = 0; i < armorLights.Length; i++)
            if (armorLights[i] != null) armorLights[i].enabled = on;
    }
}
