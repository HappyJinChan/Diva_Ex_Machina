using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 裝備頁的預覽角色：照著玩家身上的樣子抄一份，但自己不動、不受移動平台影響。
/// 掛在預覽角色的根物件上（Preview Studio 底下）。
///
/// 預覽角色本體（Preview Body）是編輯器工具從玩家的 Body 複製出來、拔掉所有腳本和碰撞體的副本，
/// 骨架和身體、頭髮、布料的 Renderer 一開始就有。執行時這裡負責：
///
/// 1. Renderer 鏡像（每隔 Rescan Interval 秒檢查一次，有變才重建）
///    · Body 底下的 SkinnedMeshRenderer / MeshRenderer：身體、布料、武器（武器是掛在 Body 裡的掛點下）。
///    · Player 底下其他地方的 SkinnedMeshRenderer：BoneCombiner 生成的裝甲（它們是 Player 的子物件）。
///    · 預覽裡已經有同路徑的物件就直接用；沒有的（執行時才裝上的武器、裝甲）照路徑補建，
///      只複製 Transform、Mesh 和材質，不帶任何腳本、Collider、特效。
///    · 材質直接共用玩家的 runtime 材質（ClothColorController / LayeredToonMaterialController 生成的那份），
///      ColorPicker 改顏色預覽會即時跟著變；材質被換掉時下一次檢查就會抄過來。
///    · 顯示狀態照抄（HideLegs 關掉的腿、隱藏的物件 → 預覽的 Renderer 關掉）。
///
/// 2. Animator 狀態
///    · 預覽用玩家同一個 Animator Controller。持武器的 Layer 權重、Int 參數（leftHandWeaponType 等）、
///      Bool / Float 參數全部照抄，所以手部 idle（徒手、單手、雙持、近戰）和下半身（雙足 / 浮游）
///      永遠和遊戲裡同一套規則。
///    · 移動、攻擊、衝刺、肩武器舉起這些用 Forced Bools / Forced Floats / Zero Weight Layers 蓋掉，
///      預覽永遠是站著不動的 idle。Trigger 不抄。
///    · Animation Event 關掉（預覽身上沒有接收的腳本）。
///    · Animation Rigging（2026-11-24）：預覽 Body 保留了 RigBuilder、Rig 和 Constraint（腰、頭的 Multi-Aim），
///      瞄準目標是副本自己的 Aim Rig Target（Body 裡，正前方），所以 Hover 腿那種會讓身體歪一邊的動畫也會被拉正。
///      Rig 和每個 Constraint 的 weight 每幀照抄玩家。打開頁面時先開 Animator 再開 RigBuilder，關掉時反過來。
///
/// 只在 Active When Cameras 其中一台啟用時（裝備頁打開）才做事，關著的時候 Animator 也停掉。
/// </summary>
[DefaultExecutionOrder(1050)]
public class PreviewCharacterMirror : MonoBehaviour
{
    [System.Serializable]
    public struct ForcedBool { public string name; public bool value; }
    [System.Serializable]
    public struct ForcedFloat { public string name; public float value; }

    [Header("來源（玩家）")]
    [Tooltip("玩家根物件（BoneCombiner 所在的 Player）。裝甲是它的子物件。")]
    [SerializeField] private Transform sourceRoot;
    [Tooltip("玩家的 Body（有 Animator 的那個）。")]
    [SerializeField] private Transform sourceBody;
    [Tooltip("這些物件底下的 Renderer 不抄（例如瞄準點、特效）。")]
    [SerializeField] private Transform[] excludeSources = new Transform[0];

    [Header("預覽")]
    [Tooltip("預覽角色的 Body 副本（編輯器工具建立）。它相對於這個物件的位置 = 玩家 Body 相對於 Player 的位置。")]
    [SerializeField] private Transform previewBody;
    [Tooltip("留空 = 從 Preview Body 上找。")]
    [SerializeField] private Animator previewAnimator;
    [Tooltip("留空 = 從玩家 Body 上找。")]
    [SerializeField] private Animator sourceAnimator;

    [Header("啟用條件")]
    [Tooltip("這些相機其中一台啟用時才同步（裝備頁的 UI Camera）。留空 = 一直同步。")]
    [SerializeField] private Camera[] activeWhenCameras = new Camera[0];
    [Tooltip("同屬一個攝影棚時填，鏡像重建後通知它重新套 Layer / 環境光。留空 = 往上層找。")]
    [SerializeField] private PreviewStudio studio;

    [Header("Animator 覆蓋（讓預覽永遠站著 idle）")]
    [SerializeField] private ForcedFloat[] forcedFloats =
    {
        new ForcedFloat { name = "x", value = 0f },
        new ForcedFloat { name = "y", value = 0f },
    };
    [SerializeField] private ForcedBool[] forcedBools =
    {
        new ForcedBool { name = "onGround", value = true },
        new ForcedBool { name = "attacking", value = false },
        new ForcedBool { name = "dashing", value = false },
        new ForcedBool { name = "leftHandAttack", value = false },
        new ForcedBool { name = "leftShoulderAttacking", value = false },
        new ForcedBool { name = "rightShoulderAttacking", value = false },
    };
    [Tooltip("這些 Layer 的權重固定為 0（攻擊動作層）。")]
    [SerializeField] private string[] zeroWeightLayers = { "One_Hand_Melee_Attack" };

    [Header("檢查")]
    [Min(0.05f)] [SerializeField] private float rescanInterval = 0.25f;

    // 來源 Transform → 預覽 Transform
    private readonly Dictionary<Transform, Transform> _map = new Dictionary<Transform, Transform>();
    // 預覽 Body 副本的路徑表（"Armature/Hips/Spine" → Transform）
    private readonly Dictionary<string, Transform> _previewPaths = new Dictionary<string, Transform>();
    // 這裡補建的物件（來源 → 補建的預覽物件），來源不見了就刪掉
    private readonly Dictionary<Transform, Transform> _created = new Dictionary<Transform, Transform>();

    private readonly List<Renderer> _sourceRenderers = new List<Renderer>();
    private readonly List<Renderer> _scan = new List<Renderer>();
    private readonly List<Material> _matA = new List<Material>();
    private readonly List<Material> _matB = new List<Material>();
    private readonly HashSet<Renderer> _used = new HashSet<Renderer>();
    private readonly List<Renderer> _previewRenderers = new List<Renderer>();
    private readonly List<Transform> _toRemove = new List<Transform>();
    private readonly System.Text.StringBuilder _sb = new System.Text.StringBuilder(256);

    private bool _initialized;
    private bool _wasActive;
    private float _timer;
    private int _signature;

    // Animator
    private AnimatorControllerParameter[] _params;
    private int[] _zeroLayerIndices = new int[0];
    private int[] _forcedFloatHashes = new int[0];
    private int[] _forcedBoolHashes = new int[0];
    private bool _warnedController;

    // Animation Rigging（用反射，不必直接參照 Animation Rigging 的組件）
    private readonly List<Behaviour> _rigBuilders = new List<Behaviour>();
    private readonly List<RigWeightPair> _rigWeights = new List<RigWeightPair>();
    private struct RigWeightPair
    {
        public Component src, dst;
        public System.Reflection.PropertyInfo prop;
    }

    private void Awake()
    {
        if (studio == null) studio = GetComponentInParent<PreviewStudio>();
        Initialize();
    }

    private void Initialize()
    {
        _initialized = false;
        if (sourceRoot == null || sourceBody == null || previewBody == null)
        {
            Debug.LogWarning("PreviewCharacterMirror: Source Root / Source Body / Preview Body 沒有設定。", this);
            return;
        }
        if (previewAnimator == null) previewAnimator = previewBody.GetComponentInChildren<Animator>(true);
        if (sourceAnimator == null) sourceAnimator = sourceBody.GetComponentInChildren<Animator>(true);

        _previewPaths.Clear();
        BuildPaths(previewBody, "");

        _map.Clear();
        _map[sourceRoot] = transform;
        _map[sourceBody] = previewBody;

        if (previewAnimator != null)
        {
            previewAnimator.applyRootMotion = false;
            previewAnimator.fireEvents = false;
            previewAnimator.keepAnimatorStateOnDisable = true;
            previewAnimator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            previewAnimator.enabled = false;
        }
        CollectRig();
        SetRigBuilders(false);
        _initialized = true;
    }

    private void BuildPaths(Transform t, string path)
    {
        if (!_previewPaths.ContainsKey(path)) _previewPaths[path] = t;
        for (int i = 0; i < t.childCount; i++)
        {
            var c = t.GetChild(i);
            BuildPaths(c, path.Length == 0 ? c.name : path + "/" + c.name);
        }
    }

    private bool IsActive()
    {
        if (activeWhenCameras == null || activeWhenCameras.Length == 0) return true;
        for (int i = 0; i < activeWhenCameras.Length; i++)
            if (activeWhenCameras[i] != null && activeWhenCameras[i].isActiveAndEnabled) return true;
        return false;
    }

    private void LateUpdate()
    {
        if (!_initialized) return;

        bool active = IsActive();
        if (!active)
        {
            if (_wasActive)
            {
                SetRigBuilders(false);
                if (previewAnimator != null) previewAnimator.enabled = false;
            }
            _wasActive = false;
            return;
        }

        bool justOpened = !_wasActive;
        _wasActive = true;

        _timer -= Time.unscaledDeltaTime;
        if (justOpened || _timer <= 0f)
        {
            _timer = rescanInterval;
            CollectSourceRenderers();
            int sig = ComputeSignature();
            if (justOpened || sig != _signature)
            {
                Sync();
                _signature = sig;
                if (studio != null) studio.MarkDirty();
            }
        }

        SyncAnimator(justOpened);
    }

    // ---------------------------------------------------------------- Renderer

    private void CollectSourceRenderers()
    {
        _sourceRenderers.Clear();
        sourceRoot.GetComponentsInChildren(true, _scan);
        for (int i = 0; i < _scan.Count; i++)
        {
            var r = _scan[i];
            if (r == null) continue;
            bool isSkinned = r is SkinnedMeshRenderer;
            bool isMesh = r is MeshRenderer;
            if (!isSkinned && !isMesh) continue;
            var t = r.transform;
            // MeshRenderer 只抄 Body 底下的（武器）；Player 底下其他的 MeshRenderer 是瞄準點之類的
            if (isMesh && !t.IsChildOf(sourceBody)) continue;
            if (IsExcluded(t)) continue;
            _sourceRenderers.Add(r);
        }
    }

    private bool IsExcluded(Transform t)
    {
        for (int i = 0; i < excludeSources.Length; i++)
            if (excludeSources[i] != null && t.IsChildOf(excludeSources[i])) return true;
        return false;
    }

    private int ComputeSignature()
    {
        unchecked
        {
            int h = 17;
            for (int i = 0; i < _sourceRenderers.Count; i++)
            {
                var r = _sourceRenderers[i];
                h = h * 31 + r.GetInstanceID();
                h = h * 31 + (IsVisible(r) ? 1 : 0);
                h = h * 31 + MeshId(r);
                r.GetSharedMaterials(_matA);
                for (int j = 0; j < _matA.Count; j++)
                    h = h * 31 + (_matA[j] != null ? _matA[j].GetInstanceID() : 0);
            }
            return h;
        }
    }

    private static bool IsVisible(Renderer r) => r.enabled && r.gameObject.activeInHierarchy;

    private static int MeshId(Renderer r)
    {
        Mesh m = null;
        if (r is SkinnedMeshRenderer smr) m = smr.sharedMesh;
        else if (r.TryGetComponent(out MeshFilter mf)) m = mf.sharedMesh;
        return m != null ? m.GetInstanceID() : 0;
    }

    private void Sync()
    {
        // 來源已經被刪掉的補建物件 → 刪掉
        _toRemove.Clear();
        foreach (var kv in _created)
            if (kv.Key == null) _toRemove.Add(kv.Key);
        foreach (var k in _toRemove)
        {
            if (_created.TryGetValue(k, out var dst) && dst != null) Destroy(dst.gameObject);
            _created.Remove(k);
        }
        PruneMap();

        _used.Clear();
        for (int i = 0; i < _sourceRenderers.Count; i++)
        {
            var src = _sourceRenderers[i];
            var dstT = EnsureMirror(src.transform);
            if (dstT == null) continue;

            Renderer dst = src is SkinnedMeshRenderer
                ? GetOrAdd<SkinnedMeshRenderer>(dstT)
                : (Renderer)GetOrAddMeshRenderer(dstT, src);
            if (dst == null) continue;

            CopyRenderer(src, dst);
            _used.Add(dst);
        }

        // 預覽裡沒有來源對應的 Renderer → 關掉（例如編輯器裡就放著、但執行時被卸下的東西）
        GetComponentsInChildren(true, _previewRenderers);
        for (int i = 0; i < _previewRenderers.Count; i++)
        {
            var r = _previewRenderers[i];
            if (r == null || _used.Contains(r)) continue;
            if (!(r is SkinnedMeshRenderer) && !(r is MeshRenderer)) continue;
            r.enabled = false;
        }
    }

    private void PruneMap()
    {
        _toRemove.Clear();
        foreach (var kv in _map)
            if (kv.Key == null || kv.Value == null) _toRemove.Add(kv.Key);
        foreach (var k in _toRemove) _map.Remove(k);
        _map[sourceRoot] = transform;
        _map[sourceBody] = previewBody;
    }

    /// <summary>找到（或補建）來源 Transform 在預覽裡對應的 Transform。不在玩家底下的回傳 null。</summary>
    private Transform EnsureMirror(Transform src)
    {
        if (src == null) return null;
        if (_map.TryGetValue(src, out var hit) && hit != null) return hit;

        // Body 副本裡本來就有的（骨架、身體、編輯器裡就掛著的東西）
        if (src.IsChildOf(sourceBody))
        {
            string path = RelativePath(src, sourceBody);
            if (_previewPaths.TryGetValue(path, out var existing) && existing != null)
            {
                _map[src] = existing;
                return existing;
            }
        }
        else if (!src.IsChildOf(sourceRoot))
        {
            return null;
        }

        var parent = EnsureMirror(src.parent);
        if (parent == null) return null;

        var go = new GameObject(src.name);
        var t = go.transform;
        t.SetParent(parent, false);
        t.localPosition = src.localPosition;
        t.localRotation = src.localRotation;
        t.localScale = src.localScale;
        go.layer = gameObject.layer;
        _map[src] = t;
        _created[src] = t;
        return t;
    }

    private string RelativePath(Transform t, Transform root)
    {
        _sb.Clear();
        while (t != null && t != root)
        {
            if (_sb.Length > 0) _sb.Insert(0, '/');
            _sb.Insert(0, t.name);
            t = t.parent;
        }
        return _sb.ToString();
    }

    private static T GetOrAdd<T>(Transform t) where T : Component
    {
        if (t.TryGetComponent(out T c)) return c;
        return t.gameObject.AddComponent<T>();
    }

    private static MeshRenderer GetOrAddMeshRenderer(Transform t, Renderer src)
    {
        var mf = GetOrAdd<MeshFilter>(t);
        if (src.TryGetComponent(out MeshFilter srcMf) && mf.sharedMesh != srcMf.sharedMesh)
            mf.sharedMesh = srcMf.sharedMesh;
        return GetOrAdd<MeshRenderer>(t);
    }

    private void CopyRenderer(Renderer src, Renderer dst)
    {
        dst.enabled = IsVisible(src);
        dst.shadowCastingMode = src.shadowCastingMode;
        dst.receiveShadows = src.receiveShadows;

        src.GetSharedMaterials(_matA);
        dst.GetSharedMaterials(_matB);
        bool same = _matA.Count == _matB.Count;
        for (int i = 0; same && i < _matA.Count; i++) same = _matA[i] == _matB[i];
        if (!same) dst.sharedMaterials = _matA.ToArray();

        if (src is SkinnedMeshRenderer s && dst is SkinnedMeshRenderer d)
        {
            bool meshChanged = d.sharedMesh != s.sharedMesh;
            if (meshChanged) d.sharedMesh = s.sharedMesh;

            // 骨頭：補建的（裝甲）或 Mesh 換過才重新對應；Body 副本本來的骨頭已經是對的
            bool isCreated = _created.ContainsValue(d.transform);
            if (meshChanged || isCreated)
            {
                var srcBones = s.bones;
                var bones = new Transform[srcBones.Length];
                for (int i = 0; i < srcBones.Length; i++) bones[i] = EnsureMirror(srcBones[i]);
                d.bones = bones;
                d.rootBone = EnsureMirror(s.rootBone);
            }
            d.updateWhenOffscreen = true;

            var mesh = s.sharedMesh;
            if (mesh != null)
            {
                int n = mesh.blendShapeCount;
                for (int i = 0; i < n; i++) d.SetBlendShapeWeight(i, s.GetBlendShapeWeight(i));
            }
        }
    }

    // ---------------------------------------------------------------- Animator

    private void SyncAnimator(bool justOpened)
    {
        if (previewAnimator == null || sourceAnimator == null) return;

        if (previewAnimator.runtimeAnimatorController != sourceAnimator.runtimeAnimatorController)
        {
            if (!_warnedController)
            {
                _warnedController = true;
                Debug.LogWarning("PreviewCharacterMirror: 預覽和玩家的 Animator Controller 不同，改成和玩家一樣。", this);
            }
            previewAnimator.runtimeAnimatorController = sourceAnimator.runtimeAnimatorController;
            _params = null;
        }
        if (previewAnimator.runtimeAnimatorController == null) return;

        if (!previewAnimator.enabled) previewAnimator.enabled = true;
        if (justOpened) SetRigBuilders(true);   // Animator 先開，RigBuilder 再開（它在 OnEnable 建動畫圖）
        CopyRigWeights();

        if (_params == null)
        {
            _params = sourceAnimator.parameters;
            _zeroLayerIndices = new int[zeroWeightLayers.Length];
            for (int i = 0; i < zeroWeightLayers.Length; i++)
                _zeroLayerIndices[i] = previewAnimator.GetLayerIndex(zeroWeightLayers[i]);
            _forcedFloatHashes = new int[forcedFloats.Length];
            for (int i = 0; i < forcedFloats.Length; i++) _forcedFloatHashes[i] = Animator.StringToHash(forcedFloats[i].name);
            _forcedBoolHashes = new int[forcedBools.Length];
            for (int i = 0; i < forcedBools.Length; i++) _forcedBoolHashes[i] = Animator.StringToHash(forcedBools[i].name);
        }

        // 參數
        for (int i = 0; i < _params.Length; i++)
        {
            var p = _params[i];
            switch (p.type)
            {
                case AnimatorControllerParameterType.Int:
                    previewAnimator.SetInteger(p.nameHash, sourceAnimator.GetInteger(p.nameHash));
                    break;
                case AnimatorControllerParameterType.Bool:
                    previewAnimator.SetBool(p.nameHash, sourceAnimator.GetBool(p.nameHash));
                    break;
                case AnimatorControllerParameterType.Float:
                    previewAnimator.SetFloat(p.nameHash, sourceAnimator.GetFloat(p.nameHash));
                    break;
            }
        }
        for (int i = 0; i < _forcedFloatHashes.Length; i++)
            if (HasParam(_forcedFloatHashes[i], AnimatorControllerParameterType.Float))
                previewAnimator.SetFloat(_forcedFloatHashes[i], forcedFloats[i].value);
        for (int i = 0; i < _forcedBoolHashes.Length; i++)
            if (HasParam(_forcedBoolHashes[i], AnimatorControllerParameterType.Bool))
                previewAnimator.SetBool(_forcedBoolHashes[i], forcedBools[i].value);

        // Layer 權重
        int layers = Mathf.Min(previewAnimator.layerCount, sourceAnimator.layerCount);
        for (int i = 1; i < layers; i++)
        {
            float w = sourceAnimator.GetLayerWeight(i);
            for (int k = 0; k < _zeroLayerIndices.Length; k++)
                if (_zeroLayerIndices[k] == i) { w = 0f; break; }
            previewAnimator.SetLayerWeight(i, w);
        }

        // 剛打開時先算一次，免得第一幀是 T-pose 或上次關掉時的姿勢
        if (justOpened) previewAnimator.Update(0f);
    }

    // ---------------------------------------------------------------- Animation Rigging

    private const string RiggingNamespace = "UnityEngine.Animations.Rigging";

    private void CollectRig()
    {
        _rigBuilders.Clear();
        _rigWeights.Clear();
        foreach (var c in previewBody.GetComponentsInChildren<Component>(true))
        {
            if (c == null) continue;
            var t = c.GetType();
            if (t.Namespace != RiggingNamespace) continue;
            if (t.Name == "RigBuilder" && c is Behaviour b) _rigBuilders.Add(b);

            var prop = t.GetProperty("weight", typeof(float));
            if (prop == null || !prop.CanRead || !prop.CanWrite) continue;
            // 玩家那邊同路徑、同型別的元件
            string path = RelativePath(c.transform, previewBody);
            Transform srcT = path.Length == 0 ? sourceBody : sourceBody.Find(path);
            Component src = srcT != null ? srcT.GetComponent(t) : null;
            if (src != null) _rigWeights.Add(new RigWeightPair { src = src, dst = c, prop = prop });
        }
    }

    private void SetRigBuilders(bool on)
    {
        for (int i = 0; i < _rigBuilders.Count; i++)
            if (_rigBuilders[i] != null && _rigBuilders[i].enabled != on) _rigBuilders[i].enabled = on;
    }

    private void CopyRigWeights()
    {
        for (int i = 0; i < _rigWeights.Count; i++)
        {
            var w = _rigWeights[i];
            if (w.src == null || w.dst == null) continue;
            float v = (float)w.prop.GetValue(w.src);
            if (Mathf.Abs((float)w.prop.GetValue(w.dst) - v) > 1e-4f) w.prop.SetValue(w.dst, v);
        }
    }

    private bool HasParam(int hash, AnimatorControllerParameterType type)
    {
        for (int i = 0; i < _params.Length; i++)
            if (_params[i].nameHash == hash && _params[i].type == type) return true;
        return false;
    }
}
