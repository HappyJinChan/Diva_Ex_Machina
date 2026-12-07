// Diva Ex Machina - 把角色的 UTS 材質換成 PotaToon 試看看（2026-11-22，先拿 Bradamant 測）。
// 1. 在 Hierarchy 選角色的根物件（Bradamant 的模型根物件，底下有 Body 等 SkinnedMeshRenderer）。
// 2. Tools/Diva Ex Machina/PotaToon/套用到選取的角色：
//    - 每個 UTS（Toon Motion Vectors）材質做一份 PotaToon 版，放在 Assets/DEM_Character/PotaToon/Materials/<原名>_Pota.mat。
//      原本的 .mat 完全不動。UTS 的設定盡量照搬（貼圖、底色、暗部色與暗部貼圖、明暗交界、固定暗部位置、環境光強度、
//      接收影子、高光、邊緣光、MatCap、自發光、描邊、Cull），PotaToon 才有的功能（中間調等）先關掉，之後一個一個開來比。
//      已經有同名的 _Pota.mat 就沿用，不覆蓋（你調過的值會留著）。
//      想照 UTS 重做：Tools/Diva Ex Machina/PotaToon/從 UTS 重新同步材質（覆蓋，GUID 不變）。
//    - 名稱判斷用途：含 Hair → 頭髮、含 Eye → 眼睛（不描邊、不收影子）、含 Cloth → 布料、其他 → 皮膚 / 一般。
//      皮膚材質用在「靠近頭骨、高度小於 0.5 m」的網格上時當成臉：另外做一份 <原名>_PotaFace.mat（Face 類型、2D 臉部陰影）。
//    - UTS 用多一個材質槽來畫描邊（槽數比子網格多）的，把那個多出來的槽拿掉；PotaToon 自己有描邊 pass。
//    - 根物件加 PotaToonCharacter（指定頭骨、開網點淡出）和 PotaToonCharacterSync（換裝備時重新收集、裝甲武器一起淡出）。
//    - 管這個角色的 CameraProximityFade 停用（淡出改由 PotaToon 負責）。
//    - ClothColorController 的 UTS 範本換成 PotaToon 版（布料執行時從範本複製）。
//    - URP Renderer 沒有 PotaToonFeature 的話自動加上。
//    - 場景的 Global Volume 加 PotaToon override，Max Toon Brightness = 1（等於 UTS 的 Is_Filter_LightColor，避免過曝）。
//    換之前的設定記在 Assets/DEM_Character/PotaToon/<根物件名>_backup.json。
// 3. Tools/Diva Ex Machina/PotaToon/還原選取的角色：照 backup.json 全部換回去（做好的 _Pota.mat 留著）。
//
// 裝甲（DEM/Armor）不換：繼續用自己的 shader，淡出由 PotaToonCharacterSync 用 _DitherFade 網點跟著做。
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PotaToon;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace DivaExMachina.Character
{
    public static class PotaToonSetupTool
    {
        const string Root = "Assets/DEM_Character/PotaToon";
        const string MatDir = Root + "/Materials";
        const string PotaShaderName = "PotaToon/Toon";
        const string Tag = "[PotaToon]";

        enum Kind { General, Skin, Face, Hair, Cloth, Eye }

        [Serializable] class Backup
        {
            public string root;
            public List<RendererEntry> renderers = new List<RendererEntry>();
            public bool addedCharacter, addedSync;
            public bool hadCharacter; public string prevHead; public bool prevUseDither; public float prevMinZ, prevMaxZ;
            public List<FadeEntry> proximity = new List<FadeEntry>();
            public List<ClothEntry> cloth = new List<ClothEntry>();
            public List<FeatureEntry> features = new List<FeatureEntry>();
            public List<VolumeEntry> volumes = new List<VolumeEntry>();
        }
        [Serializable] class VolumeEntry { public string profile; public bool added; public bool prevOverride; public float prevValue; }
        [Serializable] class RendererEntry { public string id; public List<string> mats = new List<string>(); }
        [Serializable] class FadeEntry { public string id; public bool enabled; }
        [Serializable] class ClothEntry { public string id; public string template; }
        [Serializable] class FeatureEntry { public string data; public string feature; }

        static string BackupPath(GameObject go) => $"{Root}/{go.name}_backup.json";
        static string Gid(UnityEngine.Object o) => o == null ? "" : GlobalObjectId.GetGlobalObjectIdSlow(o).ToString();
        static T FromGid<T>(string s) where T : UnityEngine.Object
            => !string.IsNullOrEmpty(s) && GlobalObjectId.TryParse(s, out var id) ? GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id) as T : null;

        static GameObject SelectedRoot()
        {
            var go = Selection.activeGameObject;
            return go != null && go.scene.IsValid() ? go : null;
        }

        // ============================================================ 套用

        [MenuItem("Tools/Diva Ex Machina/PotaToon/套用到選取的角色")]
        static void Apply()
        {
            var root = SelectedRoot();
            if (root == null) { Debug.LogWarning($"{Tag} 先在 Hierarchy 選角色的根物件"); return; }
            var shader = Shader.Find(PotaShaderName);
            if (shader == null) { Debug.LogError($"{Tag} 找不到 shader {PotaShaderName}，PotaToon 有裝好嗎？"); return; }

            EnsureFolder(Root); EnsureFolder(MatDir);
            string backupPath = BackupPath(root);
            bool firstTime = !File.Exists(backupPath);
            var backup = firstTime ? new Backup { root = Gid(root) } : JsonUtility.FromJson<Backup>(File.ReadAllText(backupPath));
            if (!firstTime) Debug.Log($"{Tag} {root.name} 已經套用過，這次只補上還沒換的部分（備份沿用第一次的）");

            var log = new List<string>();
            Undo.SetCurrentGroupName("PotaToon 套用");
            int undoGroup = Undo.GetCurrentGroup();

            Transform head = FindHead(root.transform);
            log.Add(head != null ? $"頭骨：{PathOf(head, root.transform)}" : "頭骨：找不到（臉部判斷和淡出會用根物件的位置）");

            // ---- 材質
            var made = new Dictionary<string, Material>();
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (!(r is SkinnedMeshRenderer || r is MeshRenderer)) continue;
                var mats = r.sharedMaterials;
                int subMeshes = SubMeshCount(r);
                var outMats = new List<Material>();
                bool changed = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    var m = mats[i];
                    if (IsUts(m))
                    {
                        if (i >= subMeshes)
                        {
                            changed = true;   // 多出來的描邊槽：拿掉
                            log.Add($"  {r.name} 槽 {i}（{m.name}）：UTS 描邊用的額外槽，拿掉");
                            continue;
                        }
                        Kind k = Classify(m, r, head);
                        var pm = GetOrCreate(m, k, shader, made, log);
                        outMats.Add(pm);
                        changed = true;
                        log.Add($"  {r.name} 槽 {i}：{m.name} → {pm.name}（{k}）");
                    }
                    else
                    {
                        outMats.Add(m);
                        if (m != null && !m.HasProperty("_UseDitherFade") && i < subMeshes)
                            log.Add($"  {r.name} 槽 {i}：{m.name}（{m.shader.name}）不是 UTS，保留");
                    }
                }
                if (!changed) continue;
                if (firstTime || !backup.renderers.Any(e => e.id == Gid(r)))
                    backup.renderers.Add(new RendererEntry { id = Gid(r), mats = mats.Select(Gid).ToList() });
                Undo.RecordObject(r, "PotaToon 材質");
                r.sharedMaterials = outMats.ToArray();
                PrefabUtility.RecordPrefabInstancePropertyModifications(r);
            }

            // ---- ClothColorController 的範本
            foreach (var cc in UnityEngine.Object.FindObjectsByType<ClothColorController>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                var so = new SerializedObject(cc);
                var rendererProp = so.FindProperty("clothRenderer");
                var r = rendererProp != null ? rendererProp.objectReferenceValue as Renderer : null;
                if (!cc.transform.IsChildOf(root.transform) && (r == null || !r.transform.IsChildOf(root.transform))) continue;
                var tp = so.FindProperty("uts3MaterialTemplate");
                var t = tp?.objectReferenceValue as Material;
                if (!IsUts(t)) continue;
                if (!backup.cloth.Any(e => e.id == Gid(cc))) backup.cloth.Add(new ClothEntry { id = Gid(cc), template = Gid(t) });
                var pm = GetOrCreate(t, Kind.Cloth, shader, made, log);
                tp.objectReferenceValue = pm;
                so.ApplyModifiedProperties();
                log.Add($"  ClothColorController（{cc.name}）範本：{t.name} → {pm.name}");
            }

            // ---- PotaToonCharacter
            var pc = root.GetComponent<PotaToonCharacter>();
            var proxList = FindProximityFades(root.transform);
            float minZ = 0.5f, maxZ = 1.2f;
            foreach (var cpf in proxList)
            {
                var so = new SerializedObject(cpf);
                minZ = so.FindProperty("fadeEndDistance").floatValue;
                maxZ = Mathf.Max(minZ + 0.05f, so.FindProperty("fadeStartDistance").floatValue);
                break;
            }
            if (pc == null)
            {
                pc = Undo.AddComponent<PotaToonCharacter>(root);
                backup.addedCharacter = true;
            }
            else if (firstTime)
            {
                backup.hadCharacter = true;
                backup.prevHead = Gid(pc.head);
                backup.prevUseDither = pc.useDitherFade;
                backup.prevMinZ = pc.ditherFadeMinZ;
                backup.prevMaxZ = pc.ditherFadeMaxZ;
            }
            Undo.RecordObject(pc, "PotaToonCharacter");
            if (head != null) pc.head = head;
            pc.useDitherFade = true;
            pc.ditherFadeMinZ = minZ;
            pc.ditherFadeMaxZ = maxZ;
            pc.UpdateMaterials();
            EditorUtility.SetDirty(pc);
            log.Add($"PotaToonCharacter：網點淡出 開，Min Z {minZ:0.##} m、Max Z {maxZ:0.##} m（量鏡頭到頭骨）");

            if (root.GetComponent<PotaToonCharacterSync>() == null)
            {
                Undo.AddComponent<PotaToonCharacterSync>(root);
                backup.addedSync = true;
            }

            // ---- CameraProximityFade
            foreach (var cpf in proxList)
            {
                if (!backup.proximity.Any(e => e.id == Gid(cpf))) backup.proximity.Add(new FadeEntry { id = Gid(cpf), enabled = cpf.enabled });
                Undo.RecordObject(cpf, "CameraProximityFade");
                cpf.enabled = false;
                log.Add($"CameraProximityFade（{cpf.name}）停用");
            }

            // ---- Volume：Max Toon Brightness = 1
            // UTS 的 Is_Filter_LightColor 會把燈光顏色夾在 1 以內；PotaToon 不夾，太陽強度 > 1 時皮膚直接過曝變白。
            // PotaToon 對應的是 Volume 的 Max Toon Brightness（受光面最亮 = 底色 × 這個值），設成 1 就跟 UTS 一樣。
            foreach (var vol in UnityEngine.Object.FindObjectsByType<Volume>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (!vol.isGlobal || vol.sharedProfile == null || vol.gameObject.scene != root.scene) continue;
                var profile = vol.sharedProfile;
                if (backup.volumes.Any(e => e.profile == Gid(profile))) continue;
                var entry = new VolumeEntry { profile = Gid(profile) };
                if (!profile.TryGet<global::PotaToon.PotaToon>(out var pt))
                {
                    pt = profile.Add<global::PotaToon.PotaToon>(false);
                    if (EditorUtility.IsPersistent(profile)) AssetDatabase.AddObjectToAsset(pt, profile);
                    entry.added = true;
                }
                else
                {
                    entry.prevOverride = pt.maxToonBrightness.overrideState;
                    entry.prevValue = pt.maxToonBrightness.value;
                }
                pt.maxToonBrightness.Override(1f);
                EditorUtility.SetDirty(pt);
                EditorUtility.SetDirty(profile);
                backup.volumes.Add(entry);
                log.Add($"Volume {vol.name}（{profile.name}）：PotaToon Max Toon Brightness = 1");
            }

            // ---- Renderer Feature
            foreach (var data in CurrentRendererDatas())
            {
                if (data.rendererFeatures.Any(f => f is PotaToonFeature)) { log.Add($"{data.name}：已經有 PotaToonFeature"); continue; }
                var f = AddFeature(data);
                backup.features.Add(new FeatureEntry { data = Gid(data), feature = Gid(f) });
                log.Add($"{data.name}：加上 PotaToonFeature");
            }

            Undo.CollapseUndoOperations(undoGroup);
            EditorSceneManager.MarkSceneDirty(root.scene);
            File.WriteAllText(backupPath, JsonUtility.ToJson(backup, true));
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"{Tag} 套用到 {root.name}：\n" + string.Join("\n", log));
        }

        // ============================================================ 還原

        [MenuItem("Tools/Diva Ex Machina/PotaToon/還原選取的角色")]
        static void Restore()
        {
            var root = SelectedRoot();
            if (root == null) { Debug.LogWarning($"{Tag} 先在 Hierarchy 選角色的根物件"); return; }
            string backupPath = BackupPath(root);
            if (!File.Exists(backupPath)) { Debug.LogWarning($"{Tag} 找不到 {backupPath}，{root.name} 沒有套用過"); return; }
            var b = JsonUtility.FromJson<Backup>(File.ReadAllText(backupPath));
            int n = 0;

            foreach (var e in b.renderers)
            {
                var r = FromGid<Renderer>(e.id);
                if (r == null) { Debug.LogWarning($"{Tag} 找不到 Renderer {e.id}"); continue; }
                Undo.RecordObject(r, "PotaToon 還原");
                r.sharedMaterials = e.mats.Select(FromGid<Material>).ToArray();
                PrefabUtility.RecordPrefabInstancePropertyModifications(r);
                n++;
            }
            foreach (var e in b.cloth)
            {
                var cc = FromGid<ClothColorController>(e.id);
                if (cc == null) continue;
                var so = new SerializedObject(cc);
                so.FindProperty("uts3MaterialTemplate").objectReferenceValue = FromGid<Material>(e.template);
                so.ApplyModifiedProperties();
            }
            foreach (var e in b.proximity)
            {
                var cpf = FromGid<CameraProximityFade>(e.id);
                if (cpf == null) continue;
                Undo.RecordObject(cpf, "PotaToon 還原");
                cpf.enabled = e.enabled;
            }

            var sync = root.GetComponent<PotaToonCharacterSync>();
            if (b.addedSync && sync != null) Undo.DestroyObjectImmediate(sync);
            var pc = root.GetComponent<PotaToonCharacter>();
            if (pc != null)
            {
                if (b.addedCharacter) Undo.DestroyObjectImmediate(pc);
                else if (b.hadCharacter)
                {
                    Undo.RecordObject(pc, "PotaToon 還原");
                    pc.head = FromGid<Transform>(b.prevHead);
                    pc.useDitherFade = b.prevUseDither;
                    pc.ditherFadeMinZ = b.prevMinZ;
                    pc.ditherFadeMaxZ = b.prevMaxZ;
                    pc.UpdateMaterials();
                }
            }

            foreach (var e in b.volumes)
            {
                var profile = FromGid<VolumeProfile>(e.profile);
                if (profile == null || !profile.TryGet<global::PotaToon.PotaToon>(out var pt)) continue;
                if (e.added)
                {
                    profile.Remove<global::PotaToon.PotaToon>();
                    UnityEngine.Object.DestroyImmediate(pt, true);
                }
                else
                {
                    pt.maxToonBrightness.overrideState = e.prevOverride;
                    pt.maxToonBrightness.value = e.prevValue;
                    EditorUtility.SetDirty(pt);
                }
                EditorUtility.SetDirty(profile);
            }

            foreach (var e in b.features)
            {
                var data = FromGid<ScriptableRendererData>(e.data);
                var f = FromGid<ScriptableRendererFeature>(e.feature);
                if (data != null && f != null) RemoveFeature(data, f);
            }

            EditorSceneManager.MarkSceneDirty(root.scene);
            AssetDatabase.DeleteAsset(backupPath);
            AssetDatabase.SaveAssets();
            Debug.Log($"{Tag} {root.name} 已還原（{n} 個 Renderer）。做好的 _Pota.mat 留在 {MatDir}");
        }

        // ============================================================ 材質

        static bool IsUts(Material m) => m != null && m.HasProperty("_1st_ShadeColor") && m.HasProperty("_BaseColor_Step");

        static int SubMeshCount(Renderer r)
        {
            Mesh mesh = null;
            if (r is SkinnedMeshRenderer s) mesh = s.sharedMesh;
            else { var mf = r.GetComponent<MeshFilter>(); if (mf != null) mesh = mf.sharedMesh; }
            return mesh != null ? Mathf.Max(1, mesh.subMeshCount) : int.MaxValue;
        }

        static Kind Classify(Material m, Renderer r, Transform head)
        {
            string n = m.name.ToLowerInvariant();
            if (n.Contains("eye")) return Kind.Eye;
            if (n.Contains("hair")) return Kind.Hair;
            if (n.Contains("cloth")) return Kind.Cloth;
            if (n.Contains("skin") || n.Contains("face"))
            {
                string rn = r.name.ToLowerInvariant();
                if (rn.Contains("face")) return Kind.Face;
                if (head != null)
                {
                    var bounds = r.bounds;
                    bounds.Expand(0.1f);
                    if (bounds.size.y < 0.6f && bounds.Contains(head.position)) return Kind.Face;
                }
                return Kind.Skin;
            }
            return Kind.General;
        }

        static bool s_Overwrite;   // 「從 UTS 重新同步」時為 true：已經有的 _Pota.mat 也照 UTS 重寫（GUID 不變，引用不會斷）

        static Material GetOrCreate(Material src, Kind k, Shader shader, Dictionary<string, Material> made, List<string> log)
        {
            string path = $"{MatDir}/{src.name}_{(k == Kind.Face ? "PotaFace" : "Pota")}.mat";
            if (made.TryGetValue(path, out var cached)) return cached;
            var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null && !s_Overwrite) { made[path] = existing; log.Add($"  沿用 {path}"); return existing; }

            var m = new Material(shader) { name = Path.GetFileNameWithoutExtension(path) };
            Preset(m, k);
            CopyFromUts(src, m, log);

            if (existing != null)
            {
                existing.shader = shader;
                existing.CopyPropertiesFromMaterial(m);
                existing.renderQueue = m.renderQueue;
                EditorUtility.SetDirty(existing);
                UnityEngine.Object.DestroyImmediate(m);
                made[path] = existing;
                log.Add($"  重新同步 {path}");
                return existing;
            }
            AssetDatabase.CreateAsset(m, path);
            made[path] = m;
            log.Add($"  新增 {path}");
            return m;
        }

        static Texture Tex(Material src, string prop) => src.HasProperty(prop) ? src.GetTexture(prop) : null;
        static float F(Material src, string prop, float def) => src.HasProperty(prop) ? src.GetFloat(prop) : def;
        static Color C(Material src, string prop, Color def) => src.HasProperty(prop) ? src.GetColor(prop) : def;

        // UTS（Toon Motion Vectors）的設定盡量照搬。UTS 的參數名稱 → PotaToon 的參數名稱：
        static void CopyFromUts(Material src, Material m, List<string> log)
        {
            // 底色貼圖、底色、暗部色
            string tex = Tex(src, "_MainTex") != null ? "_MainTex" : Tex(src, "_BaseMap") != null ? "_BaseMap" : null;
            if (tex != null)
            {
                m.SetTexture("_MainTex", src.GetTexture(tex));
                m.SetTextureScale("_MainTex", src.GetTextureScale(tex));
                m.SetTextureOffset("_MainTex", src.GetTextureOffset(tex));
            }
            m.SetColor("_BaseColor", C(src, "_BaseColor", Color.white));
            m.SetColor("_ShadeColor", C(src, "_1st_ShadeColor", Color.white));

            // 暗部貼圖 _1st_ShadeMap → _ShadeMap（頭髮的暗部用另一張貼圖）
            var shadeMap = Tex(src, "_1st_ShadeMap");
            bool useShade = shadeMap != null && shadeMap != Tex(src, "_MainTex");
            m.SetTexture("_ShadeMap", useShade ? shadeMap : null);
            m.SetInt("_UseShadeMap", useShade ? 1 : 0);

            // 明暗交界：UTS 是 LinearStep(Step - Feather, Step, HalfLambert)，PotaToon 是 LinearStep(BaseStep ± StepSmoothness)
            float step = F(src, "_BaseColor_Step", 0.5f), feather = F(src, "_BaseShade_Feather", 0.0001f);
            m.SetFloat("_BaseStep", Mathf.Clamp01(step - feather * 0.5f));
            m.SetFloat("_StepSmoothness", Mathf.Max(0.0005f, feather * 0.5f));

            // 固定暗部位置 _Set_1st_ShadePosition → AO Map（白 = 正常，黑 = 固定在暗部，兩邊意思一樣）
            var shadePos = Tex(src, "_Set_1st_ShadePosition");
            m.SetTexture("_ShadowBorderMask", shadePos);
            m.SetInt("_AOMapCH", 0);

            // 環境光：UTS GI_Intensity（大多是 0）→ Indirect Dimmer。PotaToon 預設 1，會把天空光整片加上去，看起來發光、變平
            m.SetFloat("_IndirectDimmer", F(src, "_GI_Intensity", 0f));
            // 接收場景影子：UTS Set_SystemShadowsToBase → Receive Light Shadow
            m.SetInt("_ReceiveLightShadow", F(src, "_Set_SystemShadowsToBase", 1f) > 0.5f ? 1 : 0);

            // 高光 HighColor → Specular。UTS 指數 2^(11 - 10·Power)，PotaToon 2^(10·Power + 1)
            Color hi = C(src, "_HighColor", Color.black);
            float hiPow = F(src, "_HighColor_Power", 0f);
            bool hiOn = hi.maxColorComponent > 0.001f;
            m.SetColor("_SpecularColor", hiOn ? hi : Color.black);
            m.SetFloat("_SpecularPower", Mathf.Clamp01(1f - hiPow));
            m.SetFloat("_SpecularSmoothness", F(src, "_Is_SpecularToHighColor", 0f) > 0.5f ? 0.5f : 0.01f);
            m.SetTexture("_SpecularMap", Tex(src, "_HighColor_Tex"));
            m.SetTexture("_SpecularMask", Tex(src, "_Set_HighColorMask"));
            m.SetInt("_SpecularMaskCH", 1);   // UTS 用 G

            // 邊緣光 RimLight → Rim。UTS 指數 2^(3 - 3·Power)，PotaToon 8·RimPower
            bool rim = F(src, "_RimLight", 0f) > 0.5f;
            m.SetColor("_RimColor", rim ? C(src, "_RimLightColor", Color.white) : Color.black);
            m.SetFloat("_RimPower", Mathf.Clamp01(Mathf.Pow(2f, 3f - 3f * F(src, "_RimLight_Power", 0.1f)) / 8f));
            m.SetFloat("_RimSmoothness", F(src, "_RimLight_FeatherOff", 0f) > 0.5f ? 0.01f : 0.5f);

            // MatCap
            var matcap = Tex(src, "_MatCap_Sampler");
            bool mc = F(src, "_MatCap", 0f) > 0.5f && matcap != null;
            m.SetInt("_MatCapMode", mc ? (F(src, "_Is_BlendAddToMatCap", 1f) > 0.5f ? 1 : 2) : 0);
            m.SetTexture("_MatCapTex", mc ? matcap : null);
            m.SetColor("_MatCapColor", C(src, "_MatCapColor", Color.white));
            m.SetFloat("_MatCapWeight", 1f);

            // 自發光 Emissive（頭髮的藍色、虹膜的亮度、眼白用來消掉陰影都靠這個）。
            // 沒指定 Emissive_Tex 時 UTS 當成整片白色，PotaToon 的 _EmissionMap 預設也是白色，留空就一樣
            var emTex = Tex(src, "_Emissive_Tex");
            Color em = C(src, "_Emissive_Color", Color.black);
            bool emOn = src.IsKeywordEnabled("_EMISSIVE_SIMPLE") && em.maxColorComponent > 0.001f;
            m.SetTexture("_EmissionMap", emOn ? emTex : null);
            // UTS 的自發光是 rgb × a（a 當遮罩）；PotaToon 是 EmissionMap.rgb × EmissionMask 的某個通道，所以同一張貼圖當遮罩、讀 A
            m.SetTexture("_EmissionMask", emOn ? emTex : null);
            m.SetInt("_EmissionMaskCH", emOn && emTex != null ? 3 : 1);
            m.SetColor("_EmissionColor", emOn ? new Color(em.r, em.g, em.b, 1f) : new Color(0, 0, 0, 1));

            // 描邊
            m.SetColor("_OutlineColor", C(src, "_Outline_Color", Color.black));
            m.SetFloat("_OutlineWidth", 0.1f * F(src, "_Outline_Width", 0f));   // UTS 1 ≒ PotaToon 0.1（範例的預設）
            m.SetInt("_OutlineMode", src.IsKeywordEnabled("_OUTLINE_POS") ? 1 : 0);

            if (src.HasProperty("_CullMode")) m.SetInt("_Cull", Mathf.RoundToInt(src.GetFloat("_CullMode")));
        }

        // 只放 UTS 沒有對應的 PotaToon 設定；能從 UTS 搬的都在 CopyFromUts
        static void Preset(Material m, Kind k)
        {
            // 不透明
            m.SetInt("_SurfaceType", 0);
            m.SetInt("_ZWriteMode", 1);
            m.SetInt("_AutoRenderQueue", 1);
            m.SetInt("_SrcBlend", (int)BlendMode.One);
            m.SetInt("_DstBlend", (int)BlendMode.Zero);
            m.SetInt("_SrcBlendAlpha", (int)BlendMode.One);
            m.SetInt("_DstBlendAlpha", (int)BlendMode.Zero);
            m.renderQueue = 2000;
            m.DisableKeyword("_ALPHATEST_ON");
            m.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");

            m.SetInt("_ToonType", k == Kind.Face ? 1 : 0);
            // 中間調：UTS 沒有，先關掉，跟原本長得一樣之後再一個一個開來比
            m.SetInt("_UseMidTone", 0);
            m.SetColor("_MidColor", Color.white);
            m.SetFloat("_MidWidth", 0.5f);

            bool face = k == Kind.Face;
            if (m.HasProperty("_CharShadowType")) m.SetInt("_CharShadowType", face ? 1 : 0);
            m.SetFloat("_2DFaceShadowWidth", face ? 0.25f : 0.1f);
            m.SetKeyword(new LocalKeyword(m.shader, "_USE_2D_FACE_SHADOW"), face);
            m.SetKeyword(new LocalKeyword(m.shader, "_USE_FACE_SDF"), false);
            m.SetKeyword(new LocalKeyword(m.shader, "_USE_GLITTER"), false);
        }

        // ============================================================ 從 UTS 重新同步

        [MenuItem("Tools/Diva Ex Machina/PotaToon/從 UTS 重新同步材質（覆蓋選取角色的 _Pota.mat）")]
        static void Resync()
        {
            var root = SelectedRoot();
            if (root == null) { Debug.LogWarning($"{Tag} 先在 Hierarchy 選角色的根物件"); return; }
            string backupPath = BackupPath(root);
            if (!File.Exists(backupPath)) { Debug.LogWarning($"{Tag} {root.name} 還沒套用過，直接用「套用到選取的角色」"); return; }
            var shader = Shader.Find(PotaShaderName);
            var b = JsonUtility.FromJson<Backup>(File.ReadAllText(backupPath));
            Transform head = FindHead(root.transform);
            var made = new Dictionary<string, Material>();
            var log = new List<string>();
            s_Overwrite = true;
            try
            {
                foreach (var e in b.renderers)
                {
                    var r = FromGid<Renderer>(e.id);
                    if (r == null) continue;
                    int subMeshes = SubMeshCount(r);
                    for (int i = 0; i < e.mats.Count && i < subMeshes; i++)
                    {
                        var src = FromGid<Material>(e.mats[i]);
                        if (IsUts(src)) GetOrCreate(src, Classify(src, r, head), shader, made, log);
                    }
                }
                foreach (var e in b.cloth)
                {
                    var src = FromGid<Material>(e.template);
                    if (IsUts(src)) GetOrCreate(src, Kind.Cloth, shader, made, log);
                }
            }
            finally { s_Overwrite = false; }
            AssetDatabase.SaveAssets();
            Debug.Log($"{Tag} 從 UTS 重新同步 {made.Count} 個材質：\n" + string.Join("\n", log));
        }

        // ============================================================ 其他

        static Transform FindHead(Transform root)
        {
            var anim = root.GetComponentInChildren<Animator>(true);
            if (anim != null && anim.isHuman)
            {
                var h = anim.GetBoneTransform(HumanBodyBones.Head);
                if (h != null) return h;
            }
            var all = root.GetComponentsInChildren<Transform>(true);
            var exact = all.FirstOrDefault(t => t.name.Equals("head", StringComparison.OrdinalIgnoreCase));
            if (exact != null) return exact;
            return all.FirstOrDefault(t =>
            {
                string n = t.name.ToLowerInvariant();
                return n.EndsWith("head") && !n.Contains("top") && !n.Contains("end") && !n.Contains("armor");
            });
        }

        static string PathOf(Transform t, Transform root)
        {
            var parts = new List<string>();
            for (var c = t; c != null && c != root; c = c.parent) parts.Insert(0, c.name);
            return string.Join("/", parts);
        }

        static List<CameraProximityFade> FindProximityFades(Transform root)
        {
            var list = new List<CameraProximityFade>();
            foreach (var cpf in UnityEngine.Object.FindObjectsByType<CameraProximityFade>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                var mr = new SerializedObject(cpf).FindProperty("modelRoot").objectReferenceValue as Transform;
                if (mr == null) mr = cpf.transform;
                if (mr == root || mr.IsChildOf(root) || root.IsChildOf(mr)) list.Add(cpf);
            }
            return list;
        }

        static IEnumerable<ScriptableRendererData> CurrentRendererDatas()
        {
            var asset = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (asset == null) yield break;
            var list = new SerializedObject(asset).FindProperty("m_RendererDataList");
            for (int i = 0; i < list.arraySize; i++)
                if (list.GetArrayElementAtIndex(i).objectReferenceValue is ScriptableRendererData d) yield return d;
        }

        // 跟 URP 的 Renderer 編輯器「Add Renderer Feature」做的事一樣
        static ScriptableRendererFeature AddFeature(ScriptableRendererData data)
        {
            var f = ScriptableObject.CreateInstance<PotaToonFeature>();
            f.name = "PotaToon";
            AssetDatabase.AddObjectToAsset(f, data);
            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(f, out string _, out long localId);
            var so = new SerializedObject(data);
            var list = so.FindProperty("m_RendererFeatures");
            var map = so.FindProperty("m_RendererFeatureMap");
            int i = list.arraySize;
            list.arraySize++; list.GetArrayElementAtIndex(i).objectReferenceValue = f;
            map.arraySize++; map.GetArrayElementAtIndex(i).longValue = localId;
            so.ApplyModifiedProperties();
            data.SetDirty();
            EditorUtility.SetDirty(data);
            AssetDatabase.SaveAssets();
            return f;
        }

        static void RemoveFeature(ScriptableRendererData data, ScriptableRendererFeature f)
        {
            var so = new SerializedObject(data);
            var list = so.FindProperty("m_RendererFeatures");
            var map = so.FindProperty("m_RendererFeatureMap");
            for (int i = list.arraySize - 1; i >= 0; i--)
            {
                if (list.GetArrayElementAtIndex(i).objectReferenceValue != f) continue;
                list.GetArrayElementAtIndex(i).objectReferenceValue = null;
                list.DeleteArrayElementAtIndex(i);
                if (i < map.arraySize) map.DeleteArrayElementAtIndex(i);
            }
            so.ApplyModifiedProperties();
            UnityEngine.Object.DestroyImmediate(f, true);
            data.SetDirty();
            EditorUtility.SetDirty(data);
            AssetDatabase.SaveAssets();
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
    }
}
