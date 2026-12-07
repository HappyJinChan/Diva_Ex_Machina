using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 敵人的金屬（DEM/Armor）流程，跟裝甲同一套（2026-11-25）。
///
/// 1. 模型：bevel_bake.py 跑出 &lt;名稱&gt;_PBR.fbx（倒角 + 頂點色 AO／凸邊／凹處），放在 Assets/Model/Enemy/PBR/。
/// 2. 匯入時（EnemyRestPosePostprocessor）：把靜止姿勢的位置寫進 UV2、法線寫進 UV3，給三平面細節貼圖用。
///    敵人不用像裝甲那樣綁到別的骨架上，匯入的 mesh 本身就是靜止姿勢，直接換算到模型根部的空間（公尺）就好。
/// 3. 選單（Tools/Diva Ex Machina/Enemy PBR/套用到選取的 Prefab）：
///    照名字把 Prefab 裡的 mesh 換成 _PBR 版本，材質換成 DEM/Armor（從 DEM_Armor.mat 複製設定，底色和自發光從舊的 UTS 材質搬過來）。
///    Prefab 的結構不動，舊材質也不動；沒有 _PBR 版本的零件（例如飛彈發射器）維持原樣。
/// </summary>
public static class EnemyPBRTool
{
    public const string PbrFolder = "Assets/Model/Enemy/PBR";
    const string MaterialFolder = "Assets/Material/Enemy/PBR";
    const string ArmorTemplate = "Assets/DEM_Character/Armor/DEM_Armor.mat";

    // 每個模型跑 bevel_bake.py 時用的倒角寬度（公尺）；材質的 _BevelWidth 要一樣，磨損的抗鋸齒才算得對
    static readonly Dictionary<string, float> BevelWidths = new Dictionary<string, float>
    {
        { "wolf3", 0.015f },
        { "Direwolf_Turret", 0.012f },
    };
    const float DefaultBevel = 0.015f;

    // 敵人比角色大很多：tile 放大，刮痕少一點
    const float EnemyDetailTile = 0.6f;
    const float EnemyDetailScratch = 0.9f;
    // 敵人專用細節貼圖（Tools/Blender/gen_enemy_detail_tex.py）：刮痕比較粗，10 m 外還看得到
    const string EnemyDetailMask = "Assets/Material/Enemy/PBR/Textures/Enemy_Detail_Mask.png";
    const string EnemyDetailNormal = "Assets/Material/Enemy/PBR/Textures/Enemy_Detail_Normal.png";

    [MenuItem("Tools/Diva Ex Machina/Enemy PBR/套用到選取的 Prefab")]
    static void ApplyToSelection()
    {
        var shader = Shader.Find("DEM/Armor");
        if (shader == null) { Debug.LogError("EnemyPBRTool: 找不到 DEM/Armor shader。"); return; }

        int done = 0;
        foreach (var obj in Selection.objects)
        {
            string path = AssetDatabase.GetAssetPath(obj);
            if (string.IsNullOrEmpty(path) || !path.EndsWith(".prefab"))
            {
                Debug.LogWarning($"EnemyPBRTool: 「{obj.name}」不是 Project 裡的 Prefab，跳過（請在 Project 視窗選 Prefab 檔）。", obj);
                continue;
            }
            if (ApplyToPrefab(path, shader)) done++;
        }
        AssetDatabase.SaveAssets();
        Debug.Log($"[EnemyPBRTool] 完成 {done} 個 Prefab。");
    }

    [MenuItem("Tools/Diva Ex Machina/Enemy PBR/套用到選取的 Prefab", true)]
    static bool ApplyToSelectionValidate() => Selection.objects.Length > 0;

    static bool ApplyToPrefab(string prefabPath, Shader shader)
    {
        var root = PrefabUtility.LoadPrefabContents(prefabPath);
        var matCache = new Dictionary<Material, Material>();
        int swapped = 0;
        try
        {
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                var smr = r as SkinnedMeshRenderer;
                var mf = smr == null ? r.GetComponent<MeshFilter>() : null;
                Mesh oldMesh = smr != null ? smr.sharedMesh : mf != null ? mf.sharedMesh : null;
                if (oldMesh == null || oldMesh.vertexCount < 3) continue;     // 定位點（單一頂點）不動

                string srcPath = AssetDatabase.GetAssetPath(oldMesh);
                string model;
                Mesh newMesh;
                if (srcPath.StartsWith(PbrFolder + "/"))
                {
                    newMesh = oldMesh;                                        // 已經換過，只補材質
                    model = Path.GetFileNameWithoutExtension(srcPath);
                    if (model.EndsWith("_PBR")) model = model.Substring(0, model.Length - 4);
                }
                else
                {
                    if (!srcPath.EndsWith(".fbx", System.StringComparison.OrdinalIgnoreCase)) continue;
                    model = Path.GetFileNameWithoutExtension(srcPath);
                    string pbrPath = $"{PbrFolder}/{model}_PBR.fbx";
                    if (AssetDatabase.LoadMainAssetAtPath(pbrPath) == null) continue;   // 這個零件沒有 _PBR 版本
                    newMesh = FindMesh(pbrPath, oldMesh.name);
                    if (newMesh == null)
                    {
                        Debug.LogWarning($"EnemyPBRTool: {pbrPath} 裡找不到叫「{oldMesh.name}」的 mesh，{r.name} 跳過。", r);
                        continue;
                    }
                    if (smr != null && !SameBindposes(oldMesh, newMesh))
                    {
                        Debug.LogWarning($"EnemyPBRTool: {r.name} 的骨頭綁定姿勢和 {pbrPath} 對不上（骨頭數 {oldMesh.bindposes.Length} → {newMesh.bindposes.Length}），跳過。" +
                                         "請確認 bevel_bake.py 的輸入是同一個 FBX。", r);
                        continue;
                    }
                    if (smr != null) smr.sharedMesh = newMesh; else mf.sharedMesh = newMesh;
                    swapped++;
                }

                float bevel = BevelWidths.TryGetValue(model, out var bw) ? bw : DefaultBevel;
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                    if (mats[i] != null && mats[i].shader != shader)
                        mats[i] = GetConverted(mats[i], shader, bevel, matCache);
                r.sharedMaterials = mats;
            }
            PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            Debug.Log($"[EnemyPBRTool] {prefabPath}：換了 {swapped} 個 mesh、{matCache.Count} 個材質。");
            return true;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    static Mesh FindMesh(string fbxPath, string name)
    {
        foreach (var a in AssetDatabase.LoadAllAssetsAtPath(fbxPath))
            if (a is Mesh m && m.name == name) return m;
        return null;
    }

    static bool SameBindposes(Mesh a, Mesh b)
    {
        var pa = a.bindposes; var pb = b.bindposes;
        if (pa.Length != pb.Length) return false;
        for (int i = 0; i < pa.Length; i++)
            for (int k = 0; k < 16; k++)
                if (Mathf.Abs(pa[i][k] - pb[i][k]) > 1e-3f * Mathf.Max(1f, Mathf.Abs(pa[i][k]))) return false;
        return true;
    }

    // 舊的 UTS 材質 → DEM_<名稱>.mat（已經有就沿用，不覆蓋你調過的數值）
    static Material GetConverted(Material src, Shader shader, float bevel, Dictionary<Material, Material> cache)
    {
        if (cache.TryGetValue(src, out var hit)) return hit;
        if (!AssetDatabase.IsValidFolder(MaterialFolder))
        {
            AssetDatabase.CreateFolder(Path.GetDirectoryName(MaterialFolder).Replace('\\', '/'), Path.GetFileName(MaterialFolder));
        }
        string path = $"{MaterialFolder}/DEM_{src.name}.mat";
        var dst = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (dst == null)
        {
            var template = AssetDatabase.LoadAssetAtPath<Material>(ArmorTemplate);
            dst = template != null ? new Material(template) : new Material(shader);
            dst.shader = shader;
            dst.name = "DEM_" + src.name;

            Texture baseTex = src.HasProperty("_MainTex") ? src.GetTexture("_MainTex") : null;
            if (baseTex == null && src.HasProperty("_BaseMap")) baseTex = src.GetTexture("_BaseMap");
            dst.SetTexture("_BaseMap", baseTex);

            Texture emi = src.HasProperty("_Emissive_Tex") ? src.GetTexture("_Emissive_Tex") : null;
            Color emiCol = src.HasProperty("_Emissive_Color") ? src.GetColor("_Emissive_Color") : Color.black;
            dst.SetTexture("_EmissionMap", emi);
            dst.SetColor("_EmissionColor", emi != null ? emiCol : Color.black);

            dst.SetFloat("_DetailTile", EnemyDetailTile);
            dst.SetFloat("_DetailScratch", EnemyDetailScratch);
            // 裝甲的低光滑度不適合敵人；這組是 Jin 在 Blender 預覽確認過的金屬感
            dst.SetFloat("_Smoothness", 0.6f);
            dst.SetFloat("_Metallic", 0.3f);
            dst.SetFloat("_EdgeSmoothness", 0.85f);
            dst.SetFloat("_DetailRoughness", 0.1f);
            dst.SetFloat("_DetailNormalStrength", 1f);
            dst.SetFloat("_ScratchMetal", 1f);
            var dMask = AssetDatabase.LoadAssetAtPath<Texture2D>(EnemyDetailMask);
            var dNormal = AssetDatabase.LoadAssetAtPath<Texture2D>(EnemyDetailNormal);
            if (dMask != null) dst.SetTexture("_DetailMask", dMask);
            if (dNormal != null) dst.SetTexture("_DetailNormal", dNormal);
            if (dMask == null || dNormal == null) Debug.LogWarning("[EnemyPBRTool] 找不到敵人細節貼圖，先用裝甲的；請跑 Tools/Blender/gen_enemy_detail_tex.py");
            dst.SetFloat("_BevelWidth", bevel);
            dst.SetFloat("_UseVertexMasks", 1f);

            AssetDatabase.CreateAsset(dst, path);
            Debug.Log($"[EnemyPBRTool] 建立材質 {path}（從 {src.name}；自發光 {(emi != null ? emi.name : "無")}）");
        }
        cache[src] = dst;
        return dst;
    }
}

/// <summary>
/// Assets/Model/Enemy/PBR/ 底下的 FBX 匯入時，把靜止姿勢的位置寫進 UV2、法線寫進 UV3（模型根部的空間，公尺）。
/// DEM/Armor 的三平面細節貼圖用它，敵人動起來貼圖才會黏在身上。
/// </summary>
public class EnemyRestPosePostprocessor : AssetPostprocessor
{
    public override uint GetVersion() => 1;

    void OnPostprocessModel(GameObject g)
    {
        if (!assetPath.StartsWith(EnemyPBRTool.PbrFolder + "/")) return;
        var rootInv = g.transform.worldToLocalMatrix;
        int count = 0;
        foreach (var smr in g.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            if (Write(smr.sharedMesh, rootInv * smr.transform.localToWorldMatrix)) count++;
        foreach (var mf in g.GetComponentsInChildren<MeshFilter>(true))
            if (Write(mf.sharedMesh, rootInv * mf.transform.localToWorldMatrix)) count++;
        Debug.Log($"[EnemyRestPose] {assetPath}：{count} 個 mesh 寫入靜止姿勢 UV2/UV3。");
    }

    static bool Write(Mesh m, Matrix4x4 toRoot)
    {
        if (m == null || m.vertexCount < 3) return false;
        var v = m.vertices; var n = m.normals;
        var nm = toRoot.inverse.transpose;
        var pos = new Vector3[v.Length];
        var nor = new Vector3[v.Length];
        for (int i = 0; i < v.Length; i++)
        {
            pos[i] = toRoot.MultiplyPoint3x4(v[i]);
            nor[i] = n.Length == v.Length ? nm.MultiplyVector(n[i]).normalized : Vector3.up;
        }
        m.SetUVs(2, pos);
        m.SetUVs(3, nor);
        return true;
    }
}
