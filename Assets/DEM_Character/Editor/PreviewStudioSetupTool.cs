using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// 一鍵建立裝備頁 / 製作頁的預覽攝影棚。
/// Tools / Diva Ex Machina / Preview Studio / 建立預覽攝影棚
///
/// 做的事（全部可以 Ctrl+Z）：
///  1. 新增 Layer「Preview」（找第一個空的 User Layer）。
///  2. 建立「Preview Studio」，放在 Crafting Object 現在的位置（找不到就放在 (0, -100, 0)），
///     Crafting Object 搬進去當子物件（世界座標不變）。
///  3. 「Preview Character」：複製玩家的 Body，拔掉所有腳本、碰撞體、剛體、特效，
///     只留 Transform / Animator / SkinnedMeshRenderer / MeshRenderer / MeshFilter 和 Animation Rigging（腰、頭的 Multi-Aim），
///     掛上 PreviewCharacterMirror。已經建好的攝影棚可以用「重建預覽角色（保留燈光）」只換本體。
///  4. 「Equipment View Pivot」：取代 Player 底下的 UI Camera Orientation。
///     場景裡（玩家以外）引用舊 UI Camera Orientation 的欄位全部改指向新的 pivot
///     （CharacterUI 的 target、CinemachineCamera 的 Tracking Target），Console 會列出改了哪些。
///  5. 「Studio Lights」：主光、補光、輪廓光（都是平行光，預設關閉，只在預覽相機渲染時打開）。
///     預設只有主光有強度（0.55，不開陰影），補光和輪廓光是 0，要用再自己調。
///  6. 裝備頁 UI Camera、製作頁 Crafting Camera 的 Culling Mask 改成 Preview + UI Effect。
///  7. 預覽相機改用不含 SSAO 的 Renderer（另外也有單獨的選單，給已經建好的攝影棚用）。
///  8. 裝甲專用光：只照 DEM/Armor 的 Renderer（Light Layer 1），補足 PBR 裝甲和 UTS 皮膚對光強度的差別（也有單獨的選單）。
/// </summary>
public static class PreviewStudioSetupTool
{
    private const string Menu = "Tools/Diva Ex Machina/Preview Studio/";
    private const string PreviewLayerName = "Preview";
    private static readonly Vector3 CharacterOffset = new Vector3(-30f, 0f, 0f);
    private static readonly Vector3 FallbackStudioPosition = new Vector3(0f, -100f, 0f);

    [MenuItem(Menu + "建立預覽攝影棚")]
    private static void Create()
    {
        if (Object.FindAnyObjectByType<PreviewStudio>(FindObjectsInactive.Include) != null)
        {
            EditorUtility.DisplayDialog("Preview Studio", "場景裡已經有 PreviewStudio 了。要重建的話先把它刪掉（Crafting Object 記得先搬出來）。", "OK");
            return;
        }

        var log = new StringBuilder();

        // ---------- 找玩家
        var boneCombiner = Object.FindAnyObjectByType<BoneCombiner>(FindObjectsInactive.Include);
        if (boneCombiner == null) { Fail("找不到 BoneCombiner（玩家根物件）。"); return; }
        Transform playerRoot = boneCombiner.transform;

        var playerAnim = playerRoot.GetComponentInChildren<PlayerAnimation>(true);
        Transform body = playerAnim != null ? playerAnim.transform : null;
        if (body == null)
        {
            var a = playerRoot.GetComponentsInChildren<Animator>(true).FirstOrDefault();
            body = a != null ? a.transform : null;
        }
        if (body == null) { Fail("在玩家底下找不到 Body（PlayerAnimation / Animator）。"); return; }

        // ---------- 找相機
        Camera equipCam = null, craftCam = null;
        var ui = Object.FindAnyObjectByType<UIManager>(FindObjectsInactive.Include);
        if (ui != null)
        {
            var so = new SerializedObject(ui);
            equipCam = FirstCamera(so.FindProperty("CharacterEquipmentCameraSet"));
            craftCam = FirstCamera(so.FindProperty("CharacterCraftingCameraSet"));
        }
        if (equipCam == null) log.AppendLine("· 警告：找不到裝備頁的相機（UIManager.CharacterEquipmentCameraSet），PreviewStudio 的 Preview Cameras 要自己填。");
        if (craftCam == null) log.AppendLine("· 警告：找不到製作頁的相機（UIManager.CharacterCraftingCameraSet）。");

        // ---------- 找 Crafting Object
        Transform craftRoot = null;
        var crafting = Object.FindAnyObjectByType<CraftingManager>(FindObjectsInactive.Include);
        if (crafting != null && crafting.weaponPreviewTransform != null)
        {
            // weaponPreviewTransform 就是 Crafting Object 本身（Weapon UI 的 target 是它的子物件）
            craftRoot = crafting.weaponPreviewTransform;
            if (craftRoot.IsChildOf(playerRoot)) craftRoot = null;
        }

        int previewLayer = EnsureLayer(PreviewLayerName);
        if (previewLayer < 0) { Fail("沒有空的 User Layer 可以放 Preview。"); return; }
        int uiEffectLayer = LayerMask.NameToLayer("UI Effect");

        Undo.IncrementCurrentGroup();
        int group = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("建立預覽攝影棚");

        // ---------- 攝影棚根
        var studioGo = new GameObject("Preview Studio");
        Undo.RegisterCreatedObjectUndo(studioGo, "Preview Studio");
        var studioT = studioGo.transform;
        studioT.position = craftRoot != null ? craftRoot.position : FallbackStudioPosition;
        studioT.rotation = Quaternion.identity;
        studioGo.layer = previewLayer;

        if (craftRoot != null)
        {
            Undo.SetTransformParent(craftRoot, studioT, "Move Crafting Object");
            log.AppendLine($"· {craftRoot.name} 搬進 Preview Studio（世界座標不變）。");
        }

        // ---------- 預覽角色
        var charGo = new GameObject("Preview Character");
        Undo.RegisterCreatedObjectUndo(charGo, "Preview Character");
        var charT = charGo.transform;
        charT.SetParent(studioT, false);
        charT.localPosition = CharacterOffset;
        charT.localRotation = Quaternion.identity;
        charGo.layer = previewLayer;

        var clone = CreatePreviewBody(charT, playerRoot, body, previewLayer, log);
        var cloneT = clone.transform;

        var mirror = Undo.AddComponent<PreviewCharacterMirror>(charGo);

        // ---------- 鏡頭 pivot
        Transform oldPivot = FindOldPivot(playerRoot);
        var pivotGo = new GameObject("Equipment View Pivot");
        Undo.RegisterCreatedObjectUndo(pivotGo, "Equipment View Pivot");
        var pivotT = pivotGo.transform;
        pivotT.SetParent(charT, false);
        pivotGo.layer = previewLayer;
        if (oldPivot != null)
        {
            pivotT.localPosition = playerRoot.InverseTransformPoint(oldPivot.position);
            pivotT.localRotation = Quaternion.Inverse(playerRoot.rotation) * oldPivot.rotation;
            int n = Retarget(oldPivot, pivotT, playerRoot, studioT, log);
            log.AppendLine($"· 鏡頭：{n} 個欄位從 {Path(oldPivot)} 改成 Equipment View Pivot。");
        }
        else
        {
            log.AppendLine("· 警告：找不到玩家底下被 CharacterUI 當 target 的物件，鏡頭和 CharacterUI 的目標要自己改成 Equipment View Pivot。");
        }

        // ---------- 燈光
        var rigGo = new GameObject("Studio Lights");
        Undo.RegisterCreatedObjectUndo(rigGo, "Studio Lights");
        var rigT = rigGo.transform;
        rigT.SetParent(studioT, false);
        rigGo.layer = previewLayer;
        // 相機空間：+Z = 鏡頭看的方向，+X = 畫面右邊，+Y = 上
        // 主光從畫面左上約 45° 打過來，讓陰影色出得來；強度 0.55：皮膚的 emission 疊上去才不會爆白。
        // 補光、輪廓光預設 0：UTS 的額外光源會把整個表面（連暗面）一起加亮，平行光又沒有衰減，很容易洗白。
        // 主光不開陰影：沒有地板，只會在自己身上打出 shadow acne。
        var key = MakeLight(rigT, "Key Light", new Vector3(0.75f, -0.65f, 0.7f), new Color(1f, 0.96f, 0.9f), 0.55f, LightShadows.None, previewLayer);
        var fill = MakeLight(rigT, "Fill Light", new Vector3(-0.8f, -0.15f, 1f), new Color(0.72f, 0.8f, 1f), 0f, LightShadows.None, previewLayer);
        var rim = MakeLight(rigT, "Rim Light", new Vector3(-0.45f, -0.5f, -1f), new Color(0.85f, 0.9f, 1f), 0f, LightShadows.None, previewLayer);

        // ---------- PreviewStudio
        var studio = Undo.AddComponent<PreviewStudio>(studioGo);
        var armorLight = MakeArmorLight(rigT, key, previewLayer);
        var cams = new List<Camera>();
        if (equipCam != null) cams.Add(equipCam);
        if (craftCam != null && craftCam != equipCam) cams.Add(craftCam);
        {
            var so = new SerializedObject(studio);
            SetArray(so.FindProperty("previewCameras"), cams.Cast<Object>().ToArray());
            so.FindProperty("previewLayerName").stringValue = PreviewLayerName;
            so.FindProperty("lightRig").objectReferenceValue = rigT;
            so.FindProperty("keyLight").objectReferenceValue = key;
            SetArray(so.FindProperty("extraLights"), new Object[] { fill, rim });
            SetArray(so.FindProperty("armorLights"), new Object[] { armorLight });
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        // ---------- PreviewCharacterMirror
        {
            var so = new SerializedObject(mirror);
            so.FindProperty("sourceRoot").objectReferenceValue = playerRoot;
            so.FindProperty("sourceBody").objectReferenceValue = body;
            so.FindProperty("previewBody").objectReferenceValue = cloneT;
            so.FindProperty("previewAnimator").objectReferenceValue = clone.GetComponentInChildren<Animator>(true);
            so.FindProperty("sourceAnimator").objectReferenceValue = body.GetComponentInChildren<Animator>(true);
            SetArray(so.FindProperty("activeWhenCameras"), equipCam != null ? new Object[] { equipCam } : new Object[0]);
            so.FindProperty("studio").objectReferenceValue = studio;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        // ---------- Culling Mask
        int mask = 1 << previewLayer;
        if (uiEffectLayer >= 0) mask |= 1 << uiEffectLayer;
        foreach (var cam in cams)
        {
            Undo.RecordObject(cam, "Culling Mask");
            cam.cullingMask = mask;
            log.AppendLine($"· {Path(cam.transform)} 的 Culling Mask → Preview + UI Effect。");
        }

        Undo.CollapseUndoOperations(group);
        SetupPreviewRenderer(cams, log);
        EditorSceneManager.MarkSceneDirty(studioGo.scene);
        Selection.activeGameObject = studioGo;

        Debug.Log("[Preview Studio] 建立完成\n" + log, studioGo);
        EditorUtility.DisplayDialog("Preview Studio", "建立完成。\n\n" + log, "OK");
    }

    // ================================================================ 預覽角色本體

    // 複製玩家的 Body，只留 Transform / Animator / Renderer / MeshFilter 和 Animation Rigging（腰、頭的 Multi-Aim）。
    private static GameObject CreatePreviewBody(Transform charT, Transform playerRoot, Transform body, int previewLayer, StringBuilder log)
    {
        var clone = Object.Instantiate(body.gameObject, charT, false);
        Undo.RegisterCreatedObjectUndo(clone, "Preview Body");
        clone.name = "Preview Body";
        clone.SetActive(true);
        var cloneT = clone.transform;
        cloneT.localPosition = playerRoot.InverseTransformPoint(body.position);
        cloneT.localRotation = Quaternion.Inverse(playerRoot.rotation) * body.rotation;
        cloneT.localScale = body.parent == playerRoot ? body.localScale : body.lossyScale;

        int removed = Strip(clone);
        SetLayerRecursive(cloneT, previewLayer);
        log.AppendLine($"· 預覽角色：複製 {body.name}，拔掉 {removed} 個元件（保留 Animation Rigging）。");
        CheckRigReferences(clone, log);
        return clone;
    }

    // Animation Rigging 的元件如果參照到副本外面的東西（例如玩家身上的瞄準點），預覽就會跟著玩家轉，列出來提醒。
    private static void CheckRigReferences(GameObject clone, StringBuilder log)
    {
        int bad = 0;
        foreach (var c in clone.GetComponentsInChildren<Component>(true))
        {
            if (c == null || !IsRigging(c)) continue;
            var it = new SerializedObject(c).GetIterator();
            while (it.Next(true))
            {
                if (it.propertyType != SerializedPropertyType.ObjectReference || it.objectReferenceValue == null) continue;
                Transform t = it.objectReferenceValue is Component rc ? rc.transform
                            : it.objectReferenceValue is GameObject g ? g.transform : null;
                if (t == null || t.IsChildOf(clone.transform)) continue;
                bad++;
                log.AppendLine($"    警告：{Path(c.transform)} / {c.GetType().Name}.{it.propertyPath} 參照到副本外面的 {Path(t)}");
            }
        }
        if (bad == 0) log.AppendLine("· Animation Rigging 的參照都在預覽角色自己身上。");
    }

    private static bool IsRigging(Component c) => c.GetType().Namespace == "UnityEngine.Animations.Rigging";

    [MenuItem(Menu + "重建預覽角色（保留燈光）")]
    private static void RebuildPreviewBody()
    {
        var mirror = Object.FindAnyObjectByType<PreviewCharacterMirror>(FindObjectsInactive.Include);
        if (mirror == null) { Fail("場景裡沒有 PreviewCharacterMirror。"); return; }
        var so = new SerializedObject(mirror);
        var playerRoot = so.FindProperty("sourceRoot").objectReferenceValue as Transform;
        var body = so.FindProperty("sourceBody").objectReferenceValue as Transform;
        var oldBody = so.FindProperty("previewBody").objectReferenceValue as Transform;
        if (playerRoot == null || body == null) { Fail("PreviewCharacterMirror 的 Source Root / Source Body 沒有設定。"); return; }

        Undo.IncrementCurrentGroup();
        int group = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("重建預覽角色");
        var log = new StringBuilder();
        int layer = oldBody != null ? oldBody.gameObject.layer : mirror.gameObject.layer;
        if (oldBody != null) Undo.DestroyObjectImmediate(oldBody.gameObject);

        var clone = CreatePreviewBody(mirror.transform, playerRoot, body, layer, log);
        Undo.RecordObject(mirror, "Preview Body");
        so.Update();
        so.FindProperty("previewBody").objectReferenceValue = clone.transform;
        so.FindProperty("previewAnimator").objectReferenceValue = clone.GetComponentInChildren<Animator>(true);
        so.ApplyModifiedProperties();
        Undo.CollapseUndoOperations(group);
        EditorSceneManager.MarkSceneDirty(mirror.gameObject.scene);
        Selection.activeGameObject = clone;
        Debug.Log("[Preview Studio] 重建預覽角色\n" + log, clone);
        EditorUtility.DisplayDialog("Preview Studio", "預覽角色重建完成（燈光、相機設定都沒動）。\n\n" + log, "OK");
    }

    // ================================================================ 裝甲專用光

    // 皮膚（UTS）把光截在 1，裝甲（PBR）沒有上限；場景的太陽是 2。攝影棚的主光為了皮膚只有 0.55，
    // 所以另外加一盞只照裝甲的光（Light Layer 1），方向和主光一樣，強度補到跟場景的太陽差不多。
    private const float ArmorLightIntensity = 1.45f;
    private const int ArmorRenderingLayer = 1;

    [MenuItem(Menu + "加入裝甲專用光")]
    private static void AddArmorLightMenu()
    {
        var studio = Object.FindAnyObjectByType<PreviewStudio>(FindObjectsInactive.Include);
        if (studio == null) { Fail("場景裡沒有 PreviewStudio。"); return; }
        var so = new SerializedObject(studio);
        var rig = so.FindProperty("lightRig").objectReferenceValue as Transform;
        var key = so.FindProperty("keyLight").objectReferenceValue as Light;
        if (rig == null) { Fail("PreviewStudio 的 Light Rig 是空的。"); return; }
        var arr = so.FindProperty("armorLights");
        for (int i = 0; i < arr.arraySize; i++)
            if (arr.GetArrayElementAtIndex(i).objectReferenceValue != null)
            { EditorUtility.DisplayDialog("Preview Studio", "已經有裝甲專用光了。", "OK"); return; }

        Undo.IncrementCurrentGroup();
        var l = MakeArmorLight(rig, key, studio.gameObject.layer);
        Undo.RecordObject(studio, "Armor Light");
        SetArray(arr, new Object[] { l });
        so.FindProperty("armorRenderingLayer").intValue = ArmorRenderingLayer;
        so.ApplyModifiedProperties();
        EditorSceneManager.MarkSceneDirty(studio.gameObject.scene);
        Selection.activeGameObject = l.gameObject;
        EditorUtility.DisplayDialog("Preview Studio",
            $"建立 {Path(l.transform)}：方向和主光一樣，強度 {ArmorLightIntensity}，只照 Rendering Layer {ArmorRenderingLayer}（裝甲）。\n\n" +
            "裝甲太亮或太暗調它的 Intensity；皮膚的亮度還是由 Key Light 決定。", "OK");
    }

    private static Light MakeArmorLight(Transform rig, Light key, int layer)
    {
        Vector3 dir = key != null ? key.transform.localRotation * Vector3.forward : new Vector3(0.75f, -0.65f, 0.7f);
        Color col = key != null ? key.color : new Color(1f, 0.96f, 0.9f);
        var l = MakeLight(rig, "Armor Light", dir, col, ArmorLightIntensity, LightShadows.None, layer);
        // URP 的 Additional Light Data 要先存在，renderingLayers 才設得進去
        if (l.GetComponents<Component>().All(c => c == null || c.GetType().Name != "UniversalAdditionalLightData"))
        {
            var t = AppDomain.CurrentDomain.GetAssemblies()
                .Select(asm => asm.GetType("UnityEngine.Rendering.Universal.UniversalAdditionalLightData"))
                .FirstOrDefault(x => x != null);
            if (t != null) l.gameObject.AddComponent(t);
        }
        PreviewStudio.SetLightRenderingLayers(l, 1u << ArmorRenderingLayer);
        return l;
    }

    // ================================================================ 預覽用 Renderer（不含 SSAO）

    [MenuItem(Menu + "預覽相機改用不含 SSAO 的 Renderer")]
    private static void SetupPreviewRendererMenu()
    {
        var studio = Object.FindAnyObjectByType<PreviewStudio>(FindObjectsInactive.Include);
        if (studio == null) { Fail("場景裡沒有 PreviewStudio。"); return; }

        var cams = new List<Camera>();
        var p = new SerializedObject(studio).FindProperty("previewCameras");
        for (int i = 0; i < p.arraySize; i++)
            if (p.GetArrayElementAtIndex(i).objectReferenceValue is Camera c && c != null) cams.Add(c);

        var log = new StringBuilder();
        SetupPreviewRenderer(cams, log);
        EditorSceneManager.MarkSceneDirty(studio.gameObject.scene);
        Debug.Log("[Preview Studio] 預覽 Renderer\n" + log, studio);
        EditorUtility.DisplayDialog("Preview Studio", log.ToString(), "OK");
    }

    // SSAO 在正交相機（Far 只有 10）下深度重建失準，平面上會出現一塊一塊的暗斑。
    // 複製目前的預設 Renderer → <名稱>_Preview，關掉裡面的 SSAO，加進 URP Asset 的 Renderer List，
    // 預覽相機改用它。遊戲畫面的 SSAO 不受影響。
    private static void SetupPreviewRenderer(List<Camera> cams, StringBuilder log)
    {
        var assets = new List<Object>();
        var def = UnityEngine.Rendering.GraphicsSettings.defaultRenderPipeline;
        if (def != null) assets.Add(def);
        for (int i = 0; i < QualitySettings.names.Length; i++)
        {
            var a = QualitySettings.GetRenderPipelineAssetAt(i);
            if (a != null && !assets.Contains(a)) assets.Add(a);
        }
        if (assets.Count == 0) { log.AppendLine("· 找不到 URP Asset，Renderer 沒有設定。"); return; }

        // 來源：第一個 URP Asset 的預設 Renderer
        var mainSo = new SerializedObject(assets[0]);
        var list = mainSo.FindProperty("m_RendererDataList");
        var defIdxProp = mainSo.FindProperty("m_DefaultRendererIndex");
        if (list == null || list.arraySize == 0) { log.AppendLine("· URP Asset 裡沒有 Renderer List。"); return; }
        int defIdx = defIdxProp != null ? Mathf.Clamp(defIdxProp.intValue, 0, list.arraySize - 1) : 0;
        var source = list.GetArrayElementAtIndex(defIdx).objectReferenceValue;
        if (source == null) { log.AppendLine("· 預設 Renderer 是空的。"); return; }

        string srcPath = AssetDatabase.GetAssetPath(source);
        string dstPath = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(srcPath),
            System.IO.Path.GetFileNameWithoutExtension(srcPath) + "_Preview.asset").Replace('\\', '/');

        var preview = AssetDatabase.LoadMainAssetAtPath(dstPath);
        if (preview == null)
        {
            if (!AssetDatabase.CopyAsset(srcPath, dstPath)) { log.AppendLine($"· 複製 {srcPath} 失敗。"); return; }
            AssetDatabase.ImportAsset(dstPath);
            preview = AssetDatabase.LoadMainAssetAtPath(dstPath);
            log.AppendLine($"· 建立 {dstPath}（複製自 {System.IO.Path.GetFileName(srcPath)}）。");
        }
        else log.AppendLine($"· 使用現有的 {dstPath}。");

        // 關掉 SSAO
        foreach (var sub in AssetDatabase.LoadAllAssetsAtPath(dstPath))
        {
            if (sub == null || sub.GetType().Name != "ScreenSpaceAmbientOcclusion") continue;
            var fso = new SerializedObject(sub);
            var active = fso.FindProperty("m_Active");
            if (active != null && active.boolValue)
            {
                active.boolValue = false;
                fso.ApplyModifiedPropertiesWithoutUndo();
                log.AppendLine("· 預覽 Renderer 的 SSAO 已關閉。");
            }
        }
        EditorUtility.SetDirty(preview);

        // 加進每個 URP Asset 的 Renderer List
        int index = -1;
        foreach (var a in assets)
        {
            var so = new SerializedObject(a);
            var l = so.FindProperty("m_RendererDataList");
            if (l == null) continue;
            int found = -1;
            for (int i = 0; i < l.arraySize; i++)
                if (l.GetArrayElementAtIndex(i).objectReferenceValue == preview) { found = i; break; }
            if (found < 0)
            {
                found = l.arraySize;
                l.arraySize++;
                l.GetArrayElementAtIndex(found).objectReferenceValue = preview;
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(a);
                log.AppendLine($"· {a.name} 的 Renderer List 加入第 {found} 個：{preview.name}。");
            }
            if (index < 0) index = found;
            else if (index != found)
                log.AppendLine($"· 警告：{a.name} 裡預覽 Renderer 的位置是 {found}，和其他 URP Asset（{index}）不同，切換畫質時相機會用到別的 Renderer。");
        }
        AssetDatabase.SaveAssets();
        if (index < 0) return;

        // 預覽相機改用它
        foreach (var cam in cams)
        {
            var data = cam.GetComponents<Component>().FirstOrDefault(c => c != null && c.GetType().Name == "UniversalAdditionalCameraData");
            if (data == null) { log.AppendLine($"· 警告：{Path(cam.transform)} 沒有 UniversalAdditionalCameraData。"); continue; }
            var so = new SerializedObject(data);
            var ri = so.FindProperty("m_RendererIndex");
            if (ri == null) continue;
            ri.intValue = index;
            so.ApplyModifiedProperties();
            log.AppendLine($"· {Path(cam.transform)} 的 Renderer → {preview.name}。");
        }
    }

    // ================================================================ helpers

    private static void Fail(string msg)
    {
        Debug.LogError("[Preview Studio] " + msg);
        EditorUtility.DisplayDialog("Preview Studio", msg, "OK");
    }

    private static Camera FirstCamera(SerializedProperty p)
    {
        var go = p != null ? p.objectReferenceValue as GameObject : null;
        return go != null ? go.GetComponentsInChildren<Camera>(true).FirstOrDefault() : null;
    }

    private static int EnsureLayer(string name)
    {
        int existing = LayerMask.NameToLayer(name);
        if (existing >= 0) return existing;

        var assets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset");
        if (assets == null || assets.Length == 0) return -1;
        var tm = new SerializedObject(assets[0]);
        var layers = tm.FindProperty("layers");
        for (int i = 8; i < layers.arraySize; i++)
        {
            var p = layers.GetArrayElementAtIndex(i);
            if (string.IsNullOrEmpty(p.stringValue))
            {
                p.stringValue = name;
                tm.ApplyModifiedProperties();
                Debug.Log($"[Preview Studio] 新增 Layer {i}: {name}");
                return i;
            }
        }
        return -1;
    }

    // 只留 Transform / Animator / Renderer / MeshFilter，其他全部拔掉
    private static readonly Type[] KeepTypes =
    {
        typeof(Transform), typeof(Animator), typeof(SkinnedMeshRenderer), typeof(MeshRenderer), typeof(MeshFilter)
    };

    private static int Strip(GameObject root)
    {
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
            GameObjectUtility.RemoveMonoBehavioursWithMissingScript(t.gameObject);

        int removed = 0;
        for (int pass = 0; pass < 12; pass++)
        {
            var list = root.GetComponentsInChildren<Component>(true)
                .Where(c => c != null && !KeepTypes.Any(k => k.IsInstanceOfType(c)) && !IsRigging(c))
                .OrderBy(Order)
                .ToList();
            if (list.Count == 0) break;

            bool any = false;
            foreach (var c in list)
            {
                if (c == null) continue;
                if (c is ParticleSystemRenderer && c.GetComponent<ParticleSystem>() != null) continue;
                if (IsRequiredByOther(c)) continue;
                Object.DestroyImmediate(c);
                removed++;
                any = true;
            }
            if (!any) break;
        }
        return removed;
    }

    private static int Order(Component c)
    {
        if (c is MonoBehaviour) return 0;
        if (c is Joint) return 1;
        if (c is Rigidbody) return 3;
        return 2;
    }

    private static bool IsRequiredByOther(Component c)
    {
        var type = c.GetType();
        foreach (var other in c.GetComponents<Component>())
        {
            if (other == null || other == c) continue;
            var attrs = (RequireComponent[])Attribute.GetCustomAttributes(other.GetType(), typeof(RequireComponent), true);
            foreach (var a in attrs)
            {
                if (a.m_Type0 != null && a.m_Type0.IsAssignableFrom(type)) return true;
                if (a.m_Type1 != null && a.m_Type1.IsAssignableFrom(type)) return true;
                if (a.m_Type2 != null && a.m_Type2.IsAssignableFrom(type)) return true;
            }
        }
        return false;
    }

    private static void SetLayerRecursive(Transform t, int layer)
    {
        foreach (var c in t.GetComponentsInChildren<Transform>(true)) c.gameObject.layer = layer;
    }

    // Player 底下被 CharacterUI 當 target 的物件（UI Camera Orientation）
    private static Transform FindOldPivot(Transform playerRoot)
    {
        foreach (var ui in Object.FindObjectsByType<CharacterUI>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            var p = new SerializedObject(ui).FindProperty("target");
            var t = p != null ? p.objectReferenceValue as Transform : null;
            if (t != null && t.IsChildOf(playerRoot)) return t;
        }
        return null;
    }

    // 玩家和攝影棚以外，引用 oldT 的欄位全部改成 newT
    private static int Retarget(Transform oldT, Transform newT, Transform playerRoot, Transform studioT, StringBuilder log)
    {
        int count = 0;
        foreach (var mb in Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (mb == null) continue;
            var t = mb.transform;
            if (t.IsChildOf(playerRoot) || t.IsChildOf(studioT)) continue;

            var so = new SerializedObject(mb);
            var it = so.GetIterator();
            bool changed = false;
            while (it.Next(true))
            {
                if (it.propertyType != SerializedPropertyType.ObjectReference) continue;
                if (it.objectReferenceValue != oldT) continue;
                it.objectReferenceValue = newT;
                changed = true;
                count++;
                log.AppendLine($"    {Path(t)} / {mb.GetType().Name}.{it.propertyPath}");
            }
            if (changed) so.ApplyModifiedProperties();
        }
        return count;
    }

    private static Light MakeLight(Transform parent, string name, Vector3 dirCameraSpace, Color color, float intensity, LightShadows shadows, int layer)
    {
        var go = new GameObject(name);
        Undo.RegisterCreatedObjectUndo(go, name);
        go.layer = layer;
        var t = go.transform;
        t.SetParent(parent, false);
        t.localRotation = Quaternion.LookRotation(dirCameraSpace.normalized, Vector3.up);
        var l = go.AddComponent<Light>();
        l.type = LightType.Directional;
        l.color = color;
        l.intensity = intensity;
        l.shadows = shadows;
        l.shadowStrength = 0.7f;
        l.enabled = false;   // 只在預覽相機渲染時由 PreviewStudio 打開
        return l;
    }

    private static void SetArray(SerializedProperty p, Object[] values)
    {
        p.arraySize = values.Length;
        for (int i = 0; i < values.Length; i++) p.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
    }

    private static string Path(Transform t)
    {
        var parts = new List<string>();
        for (; t != null; t = t.parent) parts.Insert(0, t.name);
        return string.Join("/", parts);
    }
}
