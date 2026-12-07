using System.Collections.Generic;
using UnityEngine;
using PotaToon;

/// <summary>
/// 補 PotaToonCharacter 在我們遊戲裡不夠用的三件事。和 PotaToonCharacter 掛在同一個物件（角色根物件）上。
///
/// 1. 裝備會換：PotaToonCharacter 只在 Awake 收集一次 Renderer 和材質，之後裝上的武器、裝甲、
///    ClothColorController 執行時生成的布料材質都不會被收進去。這裡每隔 Rescan Interval 秒檢查一次，
///    Renderer 或材質有變就讓它重新收集（先停用再啟用，內部的 Renderer 登記才會跟著更新）。
///
/// 2. 不是 PotaToon 材質的東西也要一起淡出：PotaToon 的鏡頭淡出只對 PotaToon 材質有效。
///    裝甲（DEM/Armor）、武器（Toon Motion Vectors）用的是 _DitherFade 網點淡出，
///    這裡用和 PotaToon 一樣的距離曲線（頭部的 view depth，Min Z → Max Z 的 smoothstep）
///    算出淡出量，用 MaterialPropertyBlock 寫進去，兩邊同時開始、同時結束。
///    有了這個就不需要 CameraProximityFade。
///
/// 3. 角色影子的範圍只算 PotaToon 材質的 Renderer（裝甲、武器、Hitbox 不算），不然範圍太大。
///
/// 4. PotaToonCharacter 直接改材質（不是 MaterialPropertyBlock），而且淡出結束時
///    ResetDitherFadeProperties 不會把 UniversalForward pass 開回來。在編輯器裡這會改到 .mat 資產，
///    淡出中停止播放的話角色會整個隱形。所以：
///    · 播放時先把 PotaToon 材質換成執行時的複本（只在編輯器裡做，Instance Materials In Editor），
///      .mat 資產不會被改到；
///    · 重新收集前、停用時，把所有 PotaToon 材質的 pass 開關恢復原狀。
/// </summary>
[DefaultExecutionOrder(1000)]
[RequireComponent(typeof(PotaToonCharacter))]
public class PotaToonCharacterSync : MonoBehaviour
{
    [Tooltip("留空 = Camera.main（和 PotaToonCharacter 一樣）。")]
    [SerializeField] private Camera targetCamera;

    [Tooltip("每隔幾秒檢查一次 Renderer / 材質有沒有變（換裝備）。")]
    [Min(0.05f)] [SerializeField] private float rescanInterval = 0.5f;

    [Tooltip("非 PotaToon 材質（裝甲、武器）用 _DitherFade 網點跟著一起淡出。")]
    [SerializeField] private bool fadeOtherRenderers = true;

    [Tooltip("播放時把 PotaToon 材質換成執行時複本，PotaToonCharacter 就不會改到 .mat 資產。只在編輯器裡有作用。")]
#pragma warning disable 0414   // 建置版本裡用不到（只在 UNITY_EDITOR 裡讀）
    [SerializeField] private bool instanceMaterialsInEditor = true;
#pragma warning restore 0414

    private static readonly int UseDitherFadeId = Shader.PropertyToID("_UseDitherFade");
    private static readonly int DitherFadeId = Shader.PropertyToID("_DitherFade");

    private PotaToonCharacter _pota;
    private MaterialPropertyBlock _mpb;

    private readonly List<Renderer> _scan = new List<Renderer>();
    private readonly List<Material> _matBuffer = new List<Material>();
    private readonly List<Renderer> _others = new List<Renderer>();
    private readonly Dictionary<Material, Material> _instances = new Dictionary<Material, Material>();

    private int _signature;
    private bool _needRefresh = true;
    private float _timer;
    private float _appliedFade = -1f;

    /// <summary>目前非 PotaToon 物件的淡出量（0 = 完全顯示，1 = 完全消失）。</summary>
    public float CurrentFade { get; private set; }

    private void Awake()
    {
        _pota = GetComponent<PotaToonCharacter>();
        _mpb = new MaterialPropertyBlock();
    }

    private void OnEnable()
    {
        _needRefresh = true;
        _timer = 0f;
    }

    private void OnDisable()
    {
        if (_pota != null) RestorePasses(_pota.allMaterials);
        ApplyOthers(0f, force: true);
    }

    private void OnDestroy()
    {
        foreach (var inst in _instances.Values)
            if (inst != null) Destroy(inst);
        _instances.Clear();
    }

    private void LateUpdate()
    {
        if (_pota == null) return;

        _timer -= Time.unscaledDeltaTime;
        if (_needRefresh || _timer <= 0f)
        {
            _timer = rescanInterval;
            int sig = ComputeSignature();
            if (_needRefresh || sig != _signature)
            {
                _needRefresh = false;
                Refresh();
                _signature = ComputeSignature();   // Refresh 可能換了材質，重算
            }
        }

        UpdateOtherFade();
    }

    // ---------------------------------------------------------------- 收集

    // 和 PotaToonCharacter.UpdateMaterials 用一樣的範圍：GetComponentsInChildren<Renderer>()（不含停用的）
    private int ComputeSignature()
    {
        GetComponentsInChildren(false, _scan);
        unchecked
        {
            int h = 17;
            for (int i = 0; i < _scan.Count; i++)
            {
                var r = _scan[i];
                if (r == null) continue;
                h = h * 31 + r.GetInstanceID();
                r.GetSharedMaterials(_matBuffer);
                for (int j = 0; j < _matBuffer.Count; j++)
                    h = h * 31 + (_matBuffer[j] != null ? _matBuffer[j].GetInstanceID() : 0);
            }
            return h;
        }
    }

    private void Refresh()
    {
        // 舊的材質先恢復，免得被丟出清單時還關著 UniversalForward
        RestorePasses(_pota.allMaterials);

        GetComponentsInChildren(false, _scan);

#if UNITY_EDITOR
        if (instanceMaterialsInEditor) InstancePersistentMaterials();
#endif

        // 先停用再啟用：OnDisable / OnEnable 會更新 PotaToon 內部的 Renderer 登記（角色影子、遮罩用）
        bool wasEnabled = _pota.enabled;
        if (wasEnabled) _pota.enabled = false;
        _pota.UpdateMaterials();
        if (wasEnabled) _pota.enabled = true;
        RestorePasses(_pota.allMaterials);

        // PotaToon 的角色影子用「所有登記的 Renderer」的範圍來決定影子相機要框多大。
        // 裝甲、武器、Hitbox、瞄準點這些不是 PotaToon 材質，本來就不會畫進角色影子，
        // 留著只會把範圍撐大（Console 一直跳「角色太大」的警告，影子解析度也變差），所以從登記裡拿掉。
        for (int i = 0; i < _scan.Count; i++)
        {
            var r = _scan[i];
            if (r == null || HasPotaMaterial(r)) continue;
            PotaToonCharacter.activeRenderers.Remove(r);
            PotaToonCharacter.headFromActiveRenderers.Remove(r);
        }

        // 非 PotaToon 的網格 Renderer（裝甲、武器）
        ApplyOthers(0f, force: true);
        _others.Clear();
        for (int i = 0; i < _scan.Count; i++)
        {
            var r = _scan[i];
            if (r == null || !(r is MeshRenderer || r is SkinnedMeshRenderer)) continue;
            if (!HasPotaMaterial(r)) _others.Add(r);
        }
        _appliedFade = -1f;
    }

    private bool HasPotaMaterial(Renderer r)
    {
        r.GetSharedMaterials(_matBuffer);
        for (int j = 0; j < _matBuffer.Count; j++)
            if (_matBuffer[j] != null && _matBuffer[j].HasProperty(UseDitherFadeId)) return true;
        return false;
    }

#if UNITY_EDITOR
    private void InstancePersistentMaterials()
    {
        for (int i = 0; i < _scan.Count; i++)
        {
            var r = _scan[i];
            if (r == null) continue;
            r.GetSharedMaterials(_matBuffer);
            bool changed = false;
            for (int j = 0; j < _matBuffer.Count; j++)
            {
                var m = _matBuffer[j];
                if (m == null || !m.HasProperty(UseDitherFadeId)) continue;
                if (!UnityEditor.EditorUtility.IsPersistent(m)) continue;
                if (!_instances.TryGetValue(m, out var inst) || inst == null)
                {
                    inst = new Material(m) { name = m.name + " (Runtime)" };
                    _instances[m] = inst;
                }
                _matBuffer[j] = inst;
                changed = true;
            }
            if (changed) r.sharedMaterials = _matBuffer.ToArray();
        }
    }
#endif

    // 補 PotaToonCharacter.ResetDitherFadeProperties 沒做的：把 UniversalForward / 描邊 pass 開回來
    private static void RestorePasses(List<Material> materials)
    {
        if (materials == null) return;
        for (int i = 0; i < materials.Count; i++)
        {
            var m = materials[i];
            if (m == null || !m.HasProperty(UseDitherFadeId)) continue;
            m.SetInt(UseDitherFadeId, 0);
            m.SetShaderPassEnabled("OpaqueDitherFade", false);
            m.SetShaderPassEnabled("OpaqueDitherFadeOutline", false);
            m.SetShaderPassEnabled("SRPDefaultUnlit", !m.HasProperty("_OutlineWidth") || m.GetFloat("_OutlineWidth") > 0f);
            if (m.renderQueue < 2501) m.SetShaderPassEnabled("UniversalForward", true);
        }
    }

    // ---------------------------------------------------------------- 非 PotaToon 物件的淡出

    private void UpdateOtherFade()
    {
        float target = 0f;
        Camera cam = targetCamera != null ? targetCamera : Camera.main;
        if (fadeOtherRenderers && _pota.useDitherFade && cam != null)
        {
            Vector3 head = _pota.head != null ? _pota.head.position : transform.position;
            // 和 PotaToonCharacter 一樣：鏡頭到頭部的距離 ≤ Max Z 才啟動
            if (Vector3.Distance(cam.transform.position, head) <= _pota.ditherFadeMaxZ)
            {
                // 和 PotaToonCommon.hlsl 的 DitherFade 一樣：頭部的 view depth 做 smoothstep
                float eyeDepth = Mathf.Abs(cam.worldToCameraMatrix.MultiplyPoint(head).z);
                float minZ = _pota.ditherFadeMinZ;
                float maxZ = Mathf.Max(_pota.ditherFadeMaxZ, minZ + 0.0001f);
                float t = Mathf.Clamp01((eyeDepth - minZ) / (maxZ - minZ));
                target = 1f - t * t * (3f - 2f * t);
            }
        }
        CurrentFade = target;
        ApplyOthers(target, force: false);
    }

    private void ApplyOthers(float fade, bool force)
    {
        if (!force && Mathf.Abs(fade - _appliedFade) < 0.001f) return;
        _appliedFade = fade;
        for (int i = 0; i < _others.Count; i++)
        {
            var r = _others[i];
            if (r == null) continue;
            r.GetPropertyBlock(_mpb);
            _mpb.SetFloat(DitherFadeId, fade);
            r.SetPropertyBlock(_mpb);
        }
    }
}
