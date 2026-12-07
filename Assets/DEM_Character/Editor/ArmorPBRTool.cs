// Diva Ex Machina - 裝甲換成 PBR 版（2026-11-22，先拿 Armor Set 2 測）。
// 1. 在 Project 視窗選原本的裝甲 FBX（例如 Assets/Model/Armor Set 2.fbx），同一個資料夾要有 Blender 腳本做好的 <名稱>_PBR.fbx。
// 2. Tools/Diva Ex Machina/裝甲 PBR/建立並套用（選取的裝甲 FBX）：
//    - 每個零件做一個新的 Mesh：幾何、UV、頂點色（遮罩）、權重從 _PBR.fbx 來；骨頭順序和綁定姿勢（bindposes）照原本的 Mesh。
//      BoneCombiner 裝備時直接把身體的骨頭陣列塞給裝甲（inst.bones = 身體的 bones），所以骨頭順序一定要跟原本一模一樣；
//      _PBR.fbx 的骨頭照名稱對回原本的順序，綁定姿勢差太多會警告（代表 Blender 來回轉檔把骨架改了）。
//    - Armor 物品指到的是每件裝甲自己的 Prefab（例如 Assets/Prefab/Armor Set2/Chest Armor 2.prefab），它的網格來自這個 FBX。
//      把那個 Prefab 複製一份到 Assets/DEM_Character/Armor/<名稱>/，只換網格（Mix 材質照舊，換色系統要用），
//      Armor 物品的 skinnedMeshRenderer 指到複製的那份，uts3MaterialTemplate 換成 DEM_Armor.mat。原本的 Prefab 完全不動。
//      換之前的設定記在 <名稱>_backup.json。再按一次會先還原、清掉上次的輸出，再重做。
// 3. Tools/Diva Ex Machina/裝甲 PBR/還原（選取的裝甲 FBX）：照 backup.json 換回原本的 Prefab 和 UTS 材質。
// 2026-11-23：新網格多存兩組 UV 給 DEM/Armor 的細節貼圖（三平面投影）用：
//    UV2（TEXCOORD2）= 靜止姿勢的位置（公尺，角色空間），UV3（TEXCOORD3）= 靜止姿勢的法線。
//    裝甲的 UV 密度差很多，細節貼圖不能用 UV；用位置的話又因為蒙皮會動而滑動，所以用靜止姿勢的位置。
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.Collections;
using UnityEditor;
using UnityEngine;

namespace DivaExMachina.Character
{
    public static class ArmorPBRTool
    {
        const string Root = "Assets/DEM_Character";
        const string ArmorDir = Root + "/Armor";
        const string TemplatePath = ArmorDir + "/DEM_Armor.mat";
        const string ShaderName = "DEM/Armor";

        [Serializable] class Backup { public List<Entry> items = new List<Entry>(); }
        [Serializable] class Entry { public string armorGuid; public string smrPath; public string templateGuid; }

        static string SelectedModel()
        {
            string p = AssetDatabase.GetAssetPath(Selection.activeObject);
            return !string.IsNullOrEmpty(p) && p.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase) && !p.EndsWith("_PBR.fbx", StringComparison.OrdinalIgnoreCase) ? p : null;
        }

        [MenuItem("Tools/Diva Ex Machina/裝甲 PBR/建立並套用（選取的裝甲 FBX）")]
        static void BuildAndApply()
        {
            string orig = SelectedModel();
            if (orig == null) { Debug.LogWarning("[ArmorPBR] 先在 Project 視窗選原本的裝甲 FBX（不是 _PBR 那個）"); return; }
            string name = Path.GetFileNameWithoutExtension(orig);
            string pbrPath = $"{Path.GetDirectoryName(orig).Replace('\\', '/')}/{name}_PBR.fbx";
            var origGo = AssetDatabase.LoadAssetAtPath<GameObject>(orig);
            var pbrGo = AssetDatabase.LoadAssetAtPath<GameObject>(pbrPath);
            if (pbrGo == null) { Debug.LogWarning($"[ArmorPBR] 找不到 {pbrPath}（Blender 腳本 bevel_bake.py 的輸出）"); return; }

            string dir = $"{ArmorDir}/{name}";
            string backupPath = $"{dir}/{name}_backup.json";
            // 上次套用過：先還原，再清掉上次的輸出（backup.json 留著）
            if (File.Exists(backupPath)) RestoreFrom(backupPath, false);
            if (AssetDatabase.IsValidFolder(dir))
                foreach (var g in AssetDatabase.FindAssets("", new[] { dir }))
                {
                    string ap = AssetDatabase.GUIDToAssetPath(g);
                    if (!AssetDatabase.IsValidFolder(ap)) AssetDatabase.DeleteAsset(ap);
                }
            Directory.CreateDirectory(dir);
            AssetDatabase.Refresh();
            var template = EnsureTemplate();
            var log = new System.Text.StringBuilder();

            // 1. 每個零件的新網格（照 FBX 裡的零件名稱對應）
            var pbrByName = pbrGo.GetComponentsInChildren<SkinnedMeshRenderer>(true).GroupBy(r => r.name).ToDictionary(g => g.Key, g => g.First());
            var byMesh = new Dictionary<Mesh, Mesh>();                                   // 原本的網格 → 新網格
            foreach (var o in origGo.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (o.sharedMesh == null || byMesh.ContainsKey(o.sharedMesh)) continue;
                if (!pbrByName.TryGetValue(o.name, out var p)) { log.AppendLine($"  {o.name}：_PBR.fbx 裡沒有同名零件，跳過"); continue; }
                var m = BuildMesh(o, p, out string msg);
                log.AppendLine($"  {o.name}：{msg}");
                if (m == null) continue;
                m.name = Safe(o.name) + "_PBR";
                AssetDatabase.CreateAsset(m, $"{dir}/{m.name}.asset");                    // 檔名跟網格名稱一樣（不然 Unity 會警告）
                byMesh[o.sharedMesh] = m;
            }

            // 2. 網格來自這個 FBX 的 Armor 物品：複製它的 Prefab、換網格、物品指過去
            var backup = new Backup();
            int n = 0;
            // 腿甲、推進器是 Armor 的子類別（LegArmor、Thruster），一起找
            foreach (var guid in AssetDatabase.FindAssets("t:Armor t:LegArmor t:Thruster").Distinct())
            {
                var a = AssetDatabase.LoadAssetAtPath<Armor>(AssetDatabase.GUIDToAssetPath(guid));
                if (a == null || a.skinnedMeshRenderer == null || a.skinnedMeshRenderer.sharedMesh == null) continue;
                if (!byMesh.TryGetValue(a.skinnedMeshRenderer.sharedMesh, out var nm)) continue;
                string srcPrefab = AssetDatabase.GetAssetPath(a.skinnedMeshRenderer);
                string relPath = RelativePath(a.skinnedMeshRenderer.transform);
                string dstPrefab = $"{dir}/{Path.GetFileNameWithoutExtension(srcPrefab)}_PBR.prefab";
                if (!File.Exists(dstPrefab) && !AssetDatabase.CopyAsset(srcPrefab, dstPrefab)) { log.AppendLine($"  物品 {a.name}：複製 {srcPrefab} 失敗"); continue; }
                var root = PrefabUtility.LoadPrefabContents(dstPrefab);
                var t = string.IsNullOrEmpty(relPath) ? root.transform : root.transform.Find(relPath);
                var r = t != null ? t.GetComponent<SkinnedMeshRenderer>() : null;
                if (r == null) { PrefabUtility.UnloadPrefabContents(root); log.AppendLine($"  物品 {a.name}：複製的 Prefab 裡找不到 {relPath}"); continue; }
                r.sharedMesh = nm;
                r.localBounds = nm.bounds;
                PrefabUtility.SaveAsPrefabAsset(root, dstPrefab);
                PrefabUtility.UnloadPrefabContents(root);
                var saved = AssetDatabase.LoadAssetAtPath<GameObject>(dstPrefab);
                var nr = string.IsNullOrEmpty(relPath) ? saved.GetComponent<SkinnedMeshRenderer>() : saved.transform.Find(relPath)?.GetComponent<SkinnedMeshRenderer>();

                backup.items.Add(new Entry
                {
                    armorGuid = guid,
                    smrPath = GlobalObjectId.GetGlobalObjectIdSlow(a.skinnedMeshRenderer).ToString(),
                    templateGuid = a.uts3MaterialTemplate != null ? AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(a.uts3MaterialTemplate)) : ""
                });
                Undo.RecordObject(a, "裝甲 PBR");
                a.skinnedMeshRenderer = nr;
                a.uts3MaterialTemplate = template;
                EditorUtility.SetDirty(a);
                log.AppendLine($"  物品 {a.name}：{srcPrefab} → {dstPrefab}");
                n++;
            }
            File.WriteAllText(backupPath, JsonUtility.ToJson(backup, true));
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[ArmorPBR] {name}：{byMesh.Count} 個零件網格、{n} 個 Armor 物品換成 PBR 版 → {dir}\n{log}");
        }

        [MenuItem("Tools/Diva Ex Machina/裝甲 PBR/還原（選取的裝甲 FBX）")]
        static void Restore()
        {
            string orig = SelectedModel();
            if (orig == null) { Debug.LogWarning("[ArmorPBR] 先在 Project 視窗選原本的裝甲 FBX"); return; }
            string name = Path.GetFileNameWithoutExtension(orig);
            string backupPath = $"{ArmorDir}/{name}/{name}_backup.json";
            if (!File.Exists(backupPath)) { Debug.LogWarning($"[ArmorPBR] 沒有 {backupPath}，沒有東西可以還原"); return; }
            RestoreFrom(backupPath, true);
        }

        // 2026-11-27：重跑 bevel_bake.py 之後用這個。照新的 _PBR.fbx 重算網格，直接覆寫進現有的 <零件>_PBR.asset，
        // 檔案、GUID、fileID 都不變（Prefab、Armor 物品、場景和 Easy Save 的參照都不用動）。「建立並套用」會刪掉重建，GUID 會變。
        [MenuItem("Tools/Diva Ex Machina/裝甲 PBR/只更新網格（保留 GUID，選取的裝甲 FBX）")]
        static void UpdateMeshesOnly()
        {
            string orig = SelectedModel();
            if (orig == null) { Debug.LogWarning("[ArmorPBR] 先在 Project 視窗選原本的裝甲 FBX（不是 _PBR 那個）"); return; }
            string name = Path.GetFileNameWithoutExtension(orig);
            string pbrPath = $"{Path.GetDirectoryName(orig).Replace('\\', '/')}/{name}_PBR.fbx";
            var origGo = AssetDatabase.LoadAssetAtPath<GameObject>(orig);
            var pbrGo = AssetDatabase.LoadAssetAtPath<GameObject>(pbrPath);
            if (pbrGo == null) { Debug.LogWarning($"[ArmorPBR] 找不到 {pbrPath}（Blender 腳本 bevel_bake.py 的輸出）"); return; }
            string dir = $"{ArmorDir}/{name}";
            var log = new System.Text.StringBuilder();
            var pbrByName = pbrGo.GetComponentsInChildren<SkinnedMeshRenderer>(true).GroupBy(r => r.name).ToDictionary(g => g.Key, g => g.First());
            var updated = new HashSet<Mesh>();
            var done = new HashSet<Mesh>();
            foreach (var o in origGo.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (o.sharedMesh == null || !done.Add(o.sharedMesh)) continue;
                string path = $"{dir}/{Safe(o.name)}_PBR.asset";
                var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
                if (existing == null) { log.AppendLine($"  {o.name}：沒有 {path}，先用「建立並套用」"); continue; }
                if (!pbrByName.TryGetValue(o.name, out var p)) { log.AppendLine($"  {o.name}：_PBR.fbx 裡沒有同名零件，跳過"); continue; }
                int before = existing.vertexCount;
                var m = BuildMesh(o, p, out string msg);
                if (m == null) { log.AppendLine($"  {o.name}：{msg}"); continue; }
                m.name = existing.name;
                // 不能用 EditorUtility.CopySerialized：頂點格式描述跟資料會對不起來，SkinnedMeshRenderer 會拒絕畫（2026-11-27 踩到）。
                // 改成先用 CreateAsset 存一個暫存檔，再整份蓋掉舊檔（.meta 不動 → GUID 不變；網格的 fileID 固定是 4300000）
                // 暫存檔要用一樣的檔名（CreateAsset 會把網格改名成檔名），放在暫存資料夾
                string tmpDir = $"{dir}/__tmp_update";
                if (!AssetDatabase.IsValidFolder(tmpDir)) AssetDatabase.CreateFolder(dir, "__tmp_update");
                string tmp = $"{tmpDir}/{Path.GetFileName(path)}";
                AssetDatabase.CreateAsset(m, tmp);
                AssetDatabase.SaveAssets();
                File.Copy(tmp, path, true);
                AssetDatabase.DeleteAsset(tmp);
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
                existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
                updated.Add(existing);
                log.AppendLine($"  {o.name}：{msg}（覆寫前 {before} 頂點）");
            }
            if (AssetDatabase.IsValidFolder($"{dir}/__tmp_update")) AssetDatabase.DeleteAsset($"{dir}/__tmp_update");
            // Prefab 裡的 localBounds 跟著新網格更新（GUID 不變）
            int nPrefab = 0;
            if (AssetDatabase.IsValidFolder(dir))
                foreach (var g in AssetDatabase.FindAssets("t:Prefab", new[] { dir }))
                {
                    string pp = AssetDatabase.GUIDToAssetPath(g);
                    var root = PrefabUtility.LoadPrefabContents(pp);
                    bool changed = false;
                    foreach (var r in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                        if (r.sharedMesh != null && updated.Contains(r.sharedMesh)) { r.localBounds = r.sharedMesh.bounds; changed = true; }
                    if (changed) { PrefabUtility.SaveAsPrefabAsset(root, pp); nPrefab++; }
                    PrefabUtility.UnloadPrefabContents(root);
                }
            AssetDatabase.SaveAssets();
            Debug.Log($"[ArmorPBR] {name}：{updated.Count} 個網格照新的 _PBR.fbx 覆寫（GUID 不變），{nPrefab} 個 Prefab 更新 bounds → {dir}\n{log}");
        }

        static void RestoreFrom(string backupPath, bool log)
        {
            var backup = JsonUtility.FromJson<Backup>(File.ReadAllText(backupPath));
            int n = 0;
            foreach (var e in backup.items)
            {
                var a = AssetDatabase.LoadAssetAtPath<Armor>(AssetDatabase.GUIDToAssetPath(e.armorGuid));
                if (a == null || !GlobalObjectId.TryParse(e.smrPath, out var id)) continue;
                var r = GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id) as SkinnedMeshRenderer;
                if (r == null) continue;
                Undo.RecordObject(a, "裝甲 PBR 還原");
                a.skinnedMeshRenderer = r;
                a.uts3MaterialTemplate = string.IsNullOrEmpty(e.templateGuid) ? null : AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(e.templateGuid));
                EditorUtility.SetDirty(a);
                n++;
            }
            AssetDatabase.SaveAssets();
            if (log) Debug.Log($"[ArmorPBR] {n} 個 Armor 物品換回原本的 Prefab 和材質（{backupPath} 留著，可以再套用）");
        }

        static string RelativePath(Transform t)
        {
            var parts = new List<string>();
            for (var c = t; c.parent != null; c = c.parent) parts.Insert(0, c.name);
            return string.Join("/", parts);
        }

        static Material EnsureTemplate()
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(TemplatePath);
            if (m != null) return m;
            var sh = Shader.Find(ShaderName);
            if (sh == null) throw new Exception($"找不到 Shader {ShaderName}（Assets/DEM_Character/Shaders/Armor.shader 還沒編譯好？）");
            Directory.CreateDirectory(ArmorDir);
            m = new Material(sh) { name = "DEM_Armor" };
            AssetDatabase.CreateAsset(m, TemplatePath);
            return m;
        }

        /// <summary>幾何、權重從 pbr 來；骨頭順序、綁定姿勢照 orig。</summary>
        static Mesh BuildMesh(SkinnedMeshRenderer orig, SkinnedMeshRenderer pbr, out string msg)
        {
            var om = orig.sharedMesh; var pm = pbr.sharedMesh;
            if (om == null || pm == null) { msg = "沒有網格"; return null; }
            var m = UnityEngine.Object.Instantiate(pm);
            var ob = orig.bones; var pb = pbr.bones;
            var oBind = om.bindposes; var pBind = pm.bindposes;
            float bindDiff = 0f;
            if (pm.bindposes.Length > 0 && ob != null && ob.Length > 0)
            {
                var index = new Dictionary<string, int>();
                for (int i = 0; i < ob.Length; i++) if (ob[i] != null && !index.ContainsKey(ob[i].name)) index[ob[i].name] = i;
                var map = new int[pb.Length];
                for (int i = 0; i < pb.Length; i++)
                {
                    if (pb[i] == null || !index.TryGetValue(pb[i].name, out map[i])) { map[i] = -1; continue; }
                    if (i < pBind.Length && map[i] < oBind.Length)
                        for (int k = 0; k < 16; k++) bindDiff = Mathf.Max(bindDiff, Mathf.Abs(pBind[i][k] - oBind[map[i]][k]));
                }
                var per = pm.GetBonesPerVertex();
                var bw = pm.GetAllBoneWeights();
                var nbw = new NativeArray<BoneWeight1>(bw.Length, Allocator.Temp);
                int missing = 0;
                for (int i = 0; i < bw.Length; i++)
                {
                    var w = bw[i];
                    int t = w.boneIndex < map.Length ? map[w.boneIndex] : -1;
                    if (t < 0) { missing++; t = 0; }
                    w.boneIndex = t;
                    nbw[i] = w;
                }
                var nper = new NativeArray<byte>(per, Allocator.Temp);
                m.SetBoneWeights(nper, nbw);
                WriteRestPose(m, nper, nbw, ob, oBind, orig.transform);
                nper.Dispose(); nbw.Dispose();
                m.bindposes = oBind;
                msg = $"頂點 {om.vertexCount} → {m.vertexCount}，綁定姿勢最大差 {bindDiff:0.0000}" + (missing > 0 ? $"，{missing} 個權重找不到骨頭（掛到第 0 根）" : "");
                if (bindDiff > 0.01f) msg += "  ⚠ 綁定姿勢差太多，裝上去可能會偏";
            }
            else
            {
                m.bindposes = oBind;
                WriteRestPose(m, default, default, null, null, orig.transform);
                msg = $"頂點 {om.vertexCount} → {m.vertexCount}（沒有權重）";
            }
            if (m.colors32 == null || m.colors32.Length == 0) msg += "  ⚠ 沒有頂點色（遮罩），材質要關掉「用頂點色的遮罩」";
            return m;
        }

        /// <summary>
        /// 靜止姿勢的位置、法線寫進 UV2、UV3（DEM/Armor 細節貼圖用）。
        /// 用原本 FBX 的骨頭（靜止姿勢）照蒙皮公式算：Σ 權重 × 骨頭.localToWorld × bindpose × 頂點。
        /// 骨頭全部在綁定姿勢時就等於「網格在綁定時的位置」，所有零件共用同一個角色空間，花紋大小一致。
        /// </summary>
        static void WriteRestPose(Mesh m, NativeArray<byte> per, NativeArray<BoneWeight1> bw, Transform[] bones, Matrix4x4[] bind, Transform meshTransform)
        {
            var verts = m.vertices;
            var norms = m.normals;
            bool hasNormals = norms != null && norms.Length == verts.Length;
            var rp = new Vector3[verts.Length];
            var rn = new Vector3[verts.Length];
            var fallback = meshTransform != null ? meshTransform.localToWorldMatrix : Matrix4x4.identity;

            Matrix4x4[] skin = null;
            if (bones != null && bind != null && per.IsCreated && bw.IsCreated)
            {
                skin = new Matrix4x4[bones.Length];
                for (int b = 0; b < bones.Length; b++)
                    skin[b] = bones[b] != null && b < bind.Length ? bones[b].localToWorldMatrix * bind[b] : fallback;
            }

            int k = 0;
            for (int v = 0; v < verts.Length; v++)
            {
                Vector3 p = Vector3.zero, n = Vector3.zero;
                Vector3 n0 = hasNormals ? norms[v] : Vector3.up;
                int count = skin != null && v < per.Length ? per[v] : 0;
                float total = 0f;
                for (int j = 0; j < count; j++, k++)
                {
                    var w = bw[k];
                    if (w.boneIndex < 0 || w.boneIndex >= skin.Length) continue;
                    p += skin[w.boneIndex].MultiplyPoint3x4(verts[v]) * w.weight;
                    n += skin[w.boneIndex].MultiplyVector(n0) * w.weight;
                    total += w.weight;
                }
                if (total < 1e-4f)
                {
                    p = fallback.MultiplyPoint3x4(verts[v]);
                    n = fallback.MultiplyVector(n0);
                }
                else if (Mathf.Abs(total - 1f) > 1e-3f)
                {
                    p /= total;
                }
                rp[v] = p;
                rn[v] = n.sqrMagnitude > 1e-12f ? n.normalized : Vector3.up;
            }
            m.SetUVs(2, rp);
            m.SetUVs(3, rn);
        }

        static string Safe(string s) { foreach (var c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_'); return s; }
    }
}
