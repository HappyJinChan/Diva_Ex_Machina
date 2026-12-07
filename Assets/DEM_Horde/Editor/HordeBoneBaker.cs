using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace DEM.Horde.Editor
{
    /// <summary>
    /// 把一隻用 SkinnedMeshRenderer + Animator 的敵人 prefab 烘成 ECS 雜兵用的資源：
    ///
    ///   &lt;名稱&gt;_Bones.asset      骨頭貼圖。寬 = 骨頭數 × 3（每根骨頭一個 3×4 矩陣），高 = 全部 clip 的幀數（30 fps）。
    ///                            RGBAFloat、無 mipmap、Point、Clamp。存成 .asset，不走 PNG 匯入。
    ///   &lt;名稱&gt;_AnimSet.asset    每個 clip 在貼圖裡的起始列、幀數、是否循環，以及 Idle/Run/Attack/Stagger 對應哪個 clip。
    ///   &lt;名稱&gt;_LOD0..2.asset    雜兵網格（LODGroup 有 4 級，LOD1、LOD2 共用第 1 個網格）。原本的網格 + 掛在骨頭上的零件（砲塔，固定不動）合成一個，
    ///                            UV4 = 骨頭編號、UV5 = 權重；UV2/UV3（靜止姿勢，給三向細節貼圖）照舊。
    ///                            LOD 由 Unity 6.2 的 MeshLodUtility 自動減面，再拆成獨立網格給 LODGroup 用
    ///                            （Entities Graphics 1.5 只認 LODGroup，不認新的 Mesh LOD）。
    ///   &lt;名稱&gt;_Horde_*.mat      複製原本的 DEM/Armor 材質，打開 _HORDE_SKINNING、指定骨頭貼圖。
    ///                            原本是 UTS（Toon/Toon）或 URP Lit 的，改成 DEM/HordeToon，參數從原材質抄過來（Hound、Falcon）。
    ///   &lt;名稱&gt;_Horde_Lite_*.mat 同上再打開 _HORDE_SKIN_LITE（1 根骨頭、不交叉淡入），給 LOD2、LOD3 用。
    ///   &lt;名稱&gt;_Horde_BlobShadow.asset/.mat  遠距假影子（貼地 quad + DEM/HordeBlobShadow），LOD1 以後顯示。
    ///   &lt;名稱&gt;_Horde.prefab     根：HordeUnitAuthoring + HordeAnimationAuthoring + LODGroup；子物件 LOD0..3、BlobShadow。
    ///                            動畫參數（HordeAnimA/B）不在 bake 時加：多材質的 MeshRenderer 會拆成每個材質一個子 entity，
    ///                            由 HordeSpawnSystem 在第一次生成前補到 prefab 裡每個會畫的 entity 上。
    ///
    /// 沒有 SkinnedMeshRenderer、Animator 的硬體敵人（Falcon）：全部 MeshRenderer 合成一個網格綁在 1 根骨頭（根）上，
    /// 骨頭貼圖只有 1 幀單位矩陣，動畫表只有一個靜止 clip。傾斜、懸停之後由 ECS 轉根物件。
    ///
    /// 蒙皮矩陣 = 根.worldToLocal × 骨頭.localToWorld × bindpose，跟 SkinnedMeshRenderer 的算法一樣；
    /// 烘完會拿 SkinnedMeshRenderer.BakeMesh 的結果比對誤差，印在 Console。
    /// </summary>
    public static class HordeBoneBaker
    {
        private const float SampleRate = 30f;
        // 要產生的網格：想要的三角形比例（Direwolf：38782 → 2815 → 704）。Bake 可以每隻另外指定。
        // 再往下（1407、384）MeshLodUtility 減出來的已經是一堆碎片，2026-12-06 並排比對過，不用。
        private static readonly float[] LodTargets = { 1f, 0.07f, 0.018f };
        // LODGroup 每一級用哪個網格。LOD1、LOD2 共用同一個網格，差在 LOD2 開始用簡化蒙皮。
        private static readonly int[] LodMeshIndex = { 0, 1, 1, 2 };
        // 從這一級開始用簡化蒙皮材質（_HORDE_SKIN_LITE）
        private const int LiteFromLod = 2;
        // 從這一級開始不投影、改用假影子
        private const int BlobShadowFromLod = 1;
        // 切換的螢幕高度比例（LOD Bias = 1 時）。Direwolf 約 10 m、FOV 60° 時大約是：
        // LOD0 到 25 m、LOD1 到 45 m、LOD2 到 100 m、LOD3 到 2 km 以上（2026-12-06 實測 4000 隻時，25~80 m 有 1400 多隻，是三角形大宗）。
        // 烘的時候會再乘上目前品質等級的 LOD Bias（PC 是 2，會把所有切換距離拉長兩倍），讓雜兵的實際距離維持上面的設計；
        // 一大群擠在玩家周圍時，LOD0 太遠會讓上千隻都用 3.9 萬面的模型（2026-12-06 實測：1000 隻 1.77 億三角形）。
        private static readonly float[] LodScreenHeights = { 0.34f, 0.19f, 0.085f, 0.002f };

        [MenuItem("Tools/Diva Ex Machina/Horde/Bake Direwolf")]
        private static void BakeDirewolfMenu()
        {
            string report = Bake("Assets/Direwolf.prefab", "Assets/DEM_Horde/Baked/Direwolf", "Direwolf", 6f);
            Debug.Log(report);
        }

        [MenuItem("Tools/Diva Ex Machina/Horde/Bake Hound")]
        private static void BakeHoundMenu()
        {
            const string path = "Assets/Prefab/Enemy/Hound.prefab";
            // 小隻、只在 150 m 外用：5418 → 1408 面，再往下（704 以下）MeshLodUtility 減出來會破洞（2026-12-06 並排比對）
            Debug.Log(Bake(path, "Assets/DEM_Horde/Baked/Hound", "Hound", SprintSpeed(path, 25f), lodTargets: new[] { 1f, 0.26f }));
        }

        [MenuItem("Tools/Diva Ex Machina/Horde/Bake Falcon")]
        private static void BakeFalconMenu()
        {
            // Falcon 的根物件本身在空中，貼地假影子要等 ECS 知道地面高度後再做（第二階段）
            // 2638 → 704 面，384 以下會碎（2026-12-06 並排比對）
            Debug.Log(Bake("Assets/Prefab/Enemy/Falcon.prefab", "Assets/DEM_Horde/Baked/Falcon", "Falcon", 1f, blobShadow: false,
                lodTargets: new[] { 1f, 0.26f }));
        }

        /// <summary>
        /// 原本 prefab 的 ModularEntityStats.sprintSpeed（敵人實際的移動速度）。跑步動畫在這個速度下用原速播放。
        /// 這個組件在 Assembly-CSharp，編輯器組件參照不到型別，用名字找、用 SerializedObject 讀。
        /// </summary>
        private static float SprintSpeed(string prefabPath, float fallback)
        {
            GameObject p = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (p == null) return fallback;
            foreach (MonoBehaviour mb in p.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (mb == null || mb.GetType().Name != "ModularEntityStats") continue;
                SerializedProperty sp = new SerializedObject(mb).FindProperty("sprintSpeed");
                if (sp != null && sp.floatValue > 0f) return sp.floatValue;
            }
            return fallback;
        }

        public static string Bake(string prefabPath, string outDir, string name, float runSpeed, bool blobShadow = true, float[] lodTargets = null)
        {
            var log = new StringBuilder($"[HordeBoneBaker] {prefabPath}\n");
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null) return $"[HordeBoneBaker] 找不到 {prefabPath}";
            EnsureFolder(outDir);

            GameObject inst = Object.Instantiate(prefab);
            inst.hideFlags = HideFlags.HideAndDontSave;
            inst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

            try
            {
                SkinnedMeshRenderer smr = inst.GetComponentInChildren<SkinnedMeshRenderer>(true);
                Animator animator = inst.GetComponentInChildren<Animator>(true);
                bool rigid = smr == null;   // 硬體敵人：沒有骨架，整隻綁在根上
                if (!rigid && (animator == null || animator.runtimeAnimatorController == null))
                    return "[HordeBoneBaker] 有 SkinnedMeshRenderer 的 prefab 需要有 Controller 的 Animator";
                if (rigid) log.AppendLine("  沒有 SkinnedMeshRenderer：當成硬體敵人，1 根骨頭、1 幀靜止");

                Transform root = inst.transform;
                Transform[] bones = rigid ? new[] { root } : smr.bones;
                Matrix4x4[] bind = rigid ? new[] { Matrix4x4.identity } : smr.sharedMesh.bindposes;
                int boneCount = bones.Length;

                // ── 零件（砲塔等）：找出掛在哪根骨頭底下，算出固定的相對矩陣（在還沒取樣動畫前的姿勢算）──
                var parts = new List<(MeshFilter mf, MeshRenderer mr, int bone, Matrix4x4 toBind)>();
                foreach (MeshFilter mf in inst.GetComponentsInChildren<MeshFilter>(true))
                {
                    if (mf.sharedMesh == null || mf.sharedMesh.vertexCount == 0) continue;
                    if (!mf.TryGetComponent(out MeshRenderer mr) || !mr.enabled || !mf.gameObject.activeInHierarchy) continue;
                    int b = rigid ? 0 : FindBoneAncestor(mf.transform, bones);
                    if (b < 0) { log.AppendLine($"  略過零件 {mf.name}：不在任何骨頭底下"); continue; }
                    Matrix4x4 c = rigid ? root.worldToLocalMatrix * mf.transform.localToWorldMatrix
                                        : bones[b].worldToLocalMatrix * mf.transform.localToWorldMatrix;
                    parts.Add((mf, mr, b, bind[b].inverse * c));
                    log.AppendLine($"  零件 {mf.name}（{mf.sharedMesh.vertexCount} 頂點）→ 骨頭 {bones[b].name}");
                }

                // ── 動畫取樣 ──
                // SampleAnimation 只設定 clip 裡有曲線的屬性，沒有的會留著上一個 clip 的值；每次取樣前先還原成 prefab 的姿勢
                TransformSnapshot rest = TransformSnapshot.Take(inst.transform);
                AnimationClip[] clips = rigid ? new AnimationClip[0] : animator.runtimeAnimatorController.animationClips.Distinct().ToArray();
                var clipInfos = new List<HordeAnimSet.Clip>();
                var rows = new List<Matrix4x4[]>();
                var boneBoundsMin = Vector3.one * float.MaxValue;
                var boneBoundsMax = Vector3.one * float.MinValue;
                Transform rootBone = !rigid && smr.rootBone != null ? smr.rootBone : bones[0];
                if (rigid)
                {
                    clipInfos.Add(new HordeAnimSet.Clip { name = "Static", startRow = 0, frameCount = 1, frameRate = SampleRate, loop = true });
                    rows.Add(new[] { Matrix4x4.identity });
                    boneBoundsMin = boneBoundsMax = Vector3.zero;
                }

                foreach (AnimationClip clip in clips)
                {
                    bool loop = clip.isLooping;
                    int n = loop ? Mathf.Max(1, Mathf.RoundToInt(clip.length * SampleRate))
                                 : Mathf.RoundToInt(clip.length * SampleRate) + 1;
                    clipInfos.Add(new HordeAnimSet.Clip { name = clip.name, startRow = rows.Count, frameCount = n, frameRate = SampleRate, loop = loop });

                    Vector3 rootStart = Vector3.zero;
                    float rootDrift = 0f;
                    for (int f = 0; f < n; f++)
                    {
                        rest.Restore();
                        clip.SampleAnimation(animator.gameObject, Mathf.Min(f / SampleRate, clip.length));
                        var m = new Matrix4x4[boneCount];
                        for (int b = 0; b < boneCount; b++)
                        {
                            m[b] = root.worldToLocalMatrix * bones[b].localToWorldMatrix * bind[b];
                            Vector3 bp = root.InverseTransformPoint(bones[b].position);
                            boneBoundsMin = Vector3.Min(boneBoundsMin, bp);
                            boneBoundsMax = Vector3.Max(boneBoundsMax, bp);
                        }
                        rows.Add(m);

                        Vector3 rp = root.InverseTransformPoint(rootBone.position);
                        if (f == 0) rootStart = rp;
                        rootDrift = Mathf.Max(rootDrift, Vector3.Scale(rp - rootStart, new Vector3(1, 0, 1)).magnitude);
                    }
                    log.AppendLine($"  clip {clip.name}: {clip.length:F2}s → {n} 幀{(loop ? "（循環）" : "")}，根骨頭水平位移最大 {rootDrift:F2} m");
                }

                // ── 骨頭貼圖 ──
                int width = boneCount * 3, height = rows.Count;
                var data = new float[width * height * 4];
                for (int r = 0; r < height; r++)
                for (int b = 0; b < boneCount; b++)
                for (int k = 0; k < 3; k++)
                {
                    Vector4 row = rows[r][b].GetRow(k);
                    int i = ((r * width) + b * 3 + k) * 4;
                    data[i] = row.x; data[i + 1] = row.y; data[i + 2] = row.z; data[i + 3] = row.w;
                }
                var tex = new Texture2D(width, height, TextureFormat.RGBAFloat, false, true)
                {
                    name = name + "_Bones",
                    filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Clamp,
                    anisoLevel = 0,
                };
                tex.SetPixelData(data, 0);
                tex.Apply(false, false);
                string texPath = $"{outDir}/{name}_Bones.asset";
                tex = ReplaceAsset(tex, texPath);
                log.AppendLine($"  骨頭貼圖 {width}×{height}（{width * height * 16 / 1024f:F0} KB）");

                // ── 合併網格 ──
                Mesh combined = BuildCombinedMesh(smr, parts, out Material[] materials);
                combined.name = name + "_Horde";
                Bounds bounds = combined.bounds;
                Bounds bodyBounds = combined.bounds;   // 不含動作幅度，給假影子量大小
                bounds.Encapsulate(boneBoundsMin);
                bounds.Encapsulate(boneBoundsMax);
                bounds.Expand(0.5f);   // 動作幅度：讓 Entities Graphics 的剔除不會把伸出去的腳裁掉

                // ── 比對：自己算的蒙皮 vs SkinnedMeshRenderer.BakeMesh ──
                if (!rigid) log.AppendLine("  " + Validate(smr, root, bind, rows, clipInfos, clips, animator.gameObject, rest));

                // ── LOD ──
                MeshLodUtility.GenerateMeshLods(combined, 8);
                int[] picks = PickLods(combined, lodTargets ?? LodTargets, log);
                var lodMeshes = new Mesh[picks.Length];
                for (int l = 0; l < picks.Length; l++)
                {
                    Mesh lm = ExtractLod(combined, picks[l]);
                    lm.name = $"{name}_Horde_LOD{l}";
                    lm.bounds = bounds;
                    lodMeshes[l] = ReplaceAsset(lm, $"{outDir}/{name}_Horde_LOD{l}.asset");
                    log.AppendLine($"  LOD{l}：Mesh LOD 層級 {picks[l]}，{lodMeshes[l].vertexCount} 頂點、{TriCount(lodMeshes[l])} 三角形");
                }
                Object.DestroyImmediate(combined);

                // ── 材質 ──
                foreach (Material src in materials.Distinct())
                {
                    if (src == null) continue;
                    if (IsToonSource(src)) log.AppendLine($"  材質 {src.name}（{src.shader.name}）→ DEM/HordeToon");
                    else if (src.shader == null || src.shader.name != "DEM/Armor")
                        log.AppendLine($"  ⚠ 材質 {src.name} 不是 DEM/Armor、UTS 或 URP Lit，雜兵版會不動（shader 沒有骨頭蒙皮）");
                }
                Material[] hordeMats = MakeHordeMaterials(materials, tex, outDir, $"{name}_Horde_", false);
                Material[] liteMats = MakeHordeMaterials(materials, tex, outDir, $"{name}_Horde_Lite_", true);

                // ── 假影子 ──
                Mesh blobMesh = null;
                Material blobMat = null;
                if (blobShadow)
                {
                    blobMesh = ReplaceAsset(BuildBlobMesh(bodyBounds, prefab.transform.localScale), $"{outDir}/{name}_Horde_BlobShadow.asset");
                    Shader blobShader = Shader.Find("DEM/HordeBlobShadow");
                    if (blobShader == null) log.AppendLine("  ⚠ 找不到 DEM/HordeBlobShadow，假影子會是洋紅色");
                    log.AppendLine($"  假影子：{bodyBounds.size.x * prefab.transform.localScale.x * 1.1f:F1} × {bodyBounds.size.z * prefab.transform.localScale.z * 1.1f:F1} m（身體最低點 y = {bodyBounds.min.y * prefab.transform.localScale.y:F2} m）");
                    blobMat = ReplaceAsset(new Material(blobShader) { name = $"{name}_Horde_BlobShadow" }, $"{outDir}/{name}_Horde_BlobShadow.mat");
                }
                else log.AppendLine("  不做假影子");

                // ── 動畫表 ──
                var set = ScriptableObject.CreateInstance<HordeAnimSet>();
                set.boneTexture = tex;
                set.boneCount = boneCount;
                set.clips = clipInfos.ToArray();
                set.idleClip = FindClip(clipInfos, "Deafult", "Default", "Idle", "Sentry");
                set.runClip = FindClip(clipInfos, "Run");
                set.attackClip = FindClip(clipInfos, "Wolf_Attack", "Attack");
                set.staggerClip = FindClip(clipInfos, "Stagger");
                if (set.idleClip < 0 && set.runClip >= 0)
                {
                    set.idleClip = set.runClip;   // Hound 沒有待機動作：站著時也播跑步（ECS 照速度放慢）
                    log.AppendLine("  沒有待機 clip，Idle 用 Run");
                }
                set.runSpeed = runSpeed;
                set = ReplaceAsset(set, $"{outDir}/{name}_AnimSet.asset");
                log.AppendLine($"  角色：Idle={Name(clipInfos, set.idleClip)} Run={Name(clipInfos, set.runClip)} Attack={Name(clipInfos, set.attackClip)} Stagger={Name(clipInfos, set.staggerClip)}");

                // ── Prefab ──
                var go = new GameObject($"{name}_Horde");
                go.transform.localScale = prefab.transform.localScale;
                var unit = go.AddComponent<HordeUnitAuthoring>();
                unit.radius = Mathf.Clamp(Mathf.Max(bounds.extents.x, bounds.extents.z) * 0.45f, 0.3f, 3f);
                unit.maxSpeed = runSpeed;
                go.AddComponent<HordeAnimationAuthoring>().animSet = set;
                var lodGroup = go.AddComponent<LODGroup>();
                var lods = new LOD[LodMeshIndex.Length];
                for (int l = 0; l < lods.Length; l++)
                {
                    var child = new GameObject($"LOD{l}");
                    child.transform.SetParent(go.transform, false);
                    child.AddComponent<MeshFilter>().sharedMesh = lodMeshes[Mathf.Min(LodMeshIndex[l], lodMeshes.Length - 1)];
                    var mr = child.AddComponent<MeshRenderer>();
                    mr.sharedMaterials = l >= LiteFromLod ? liteMats : hordeMats;
                    // 只有 LOD0（約 25 m 內）投影；上千隻時陰影 pass 每個 cascade 都要再蒙皮畫一次，LOD1 以後改用假影子
                    // （沒有假影子的單位照樣只有 LOD0 投影，遠處本來就看不太到）
                    mr.shadowCastingMode = l < BlobShadowFromLod ? ShadowCastingMode.On : ShadowCastingMode.Off;
                    mr.motionVectorGenerationMode = MotionVectorGenerationMode.Camera;   // MotionVectors pass 不知道頂點在動
                    float h = LodScreenHeights[Mathf.Min(l, LodScreenHeights.Length - 1)] * QualitySettings.lodBias;
                    lods[l] = new LOD(Mathf.Min(h, 0.99f - 0.01f * l), new Renderer[] { mr });
                }

                // 假影子：同一個 renderer 放進 LOD1 以後的每一級
                if (blobShadow)
                {
                    var blob = new GameObject("BlobShadow");
                    blob.transform.SetParent(go.transform, false);
                    blob.AddComponent<MeshFilter>().sharedMesh = blobMesh;
                    var blobMr = blob.AddComponent<MeshRenderer>();
                    blobMr.sharedMaterial = blobMat;
                    blobMr.shadowCastingMode = ShadowCastingMode.Off;
                    blobMr.receiveShadows = false;
                    blobMr.lightProbeUsage = LightProbeUsage.Off;
                    blobMr.reflectionProbeUsage = ReflectionProbeUsage.Off;
                    blobMr.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
                    for (int l = BlobShadowFromLod; l < lods.Length; l++)
                        lods[l].renderers = lods[l].renderers.Append(blobMr).ToArray();
                }
                lodGroup.SetLODs(lods);
                lodGroup.RecalculateBounds();
                string prefabOut = $"{outDir}/{name}_Horde.prefab";
                PrefabUtility.SaveAsPrefabAsset(go, prefabOut);
                Object.DestroyImmediate(go);
                log.AppendLine($"  prefab → {prefabOut}（推擠半徑 {unit.radius:F2} m）");

                AssetDatabase.SaveAssets();
                return log.ToString();
            }
            finally
            {
                Object.DestroyImmediate(inst);
            }
        }

        // ───────────────────────────────────────────────────────────────

        /// <summary>複製一套雜兵材質（同一個來源材質只複製一次）。lite = 打開簡化蒙皮。</summary>
        private static Material[] MakeHordeMaterials(Material[] materials, Texture2D boneTex, string outDir, string prefix, bool lite)
        {
            var result = new Material[materials.Length];
            var made = new Dictionary<Material, Material>();
            for (int i = 0; i < materials.Length; i++)
            {
                Material src = materials[i];
                if (src == null) continue;
                if (!made.TryGetValue(src, out Material hm))
                {
                    hm = IsToonSource(src) ? MakeToonMaterial(src) : new Material(src);
                    hm.name = prefix + src.name;
                    hm.SetFloat("_HordeSkinning", 1f);
                    hm.EnableKeyword("_HORDE_SKINNING");
                    hm.SetFloat("_HordeSkinLite", lite ? 1f : 0f);
                    if (lite) hm.EnableKeyword("_HORDE_SKIN_LITE");
                    else hm.DisableKeyword("_HORDE_SKIN_LITE");
                    hm.SetTexture("_HordeBoneTex", boneTex);
                    hm = ReplaceAsset(hm, $"{outDir}/{hm.name}.mat");
                    made[src] = hm;
                }
                result[i] = hm;
            }
            return result;
        }

        private static bool IsToonSource(Material m) =>
            m.shader != null && (m.shader.name == "Toon/Toon" || m.shader.name == "Universal Render Pipeline/Lit");

        /// <summary>
        /// UTS 材質 → DEM/HordeToon，抄亮暗分界、邊緣光、MatCap 的參數（HordeToon.shader 檔頭有對應的 UTS 公式）。
        /// URP Lit（Hound 砲塔轉軸這種小零件）只有底色，暗部給一個固定的中灰。
        /// </summary>
        private static Material MakeToonMaterial(Material src)
        {
            var m = new Material(Shader.Find("DEM/HordeToon"));
            if (src.shader.name == "Toon/Toon")
            {
                m.SetTexture("_BaseMap", src.GetTexture("_MainTex"));
                m.SetTextureScale("_BaseMap", src.GetTextureScale("_MainTex"));
                m.SetTextureOffset("_BaseMap", src.GetTextureOffset("_MainTex"));
                m.SetColor("_BaseColor", src.GetColor("_BaseColor"));
                m.SetFloat("_UseBaseAsShade", src.GetFloat("_Use_BaseAs1st"));
                m.SetColor("_ShadeColor", src.GetColor("_1st_ShadeColor"));
                m.SetColor("_Shade2Color", src.GetColor("_2nd_ShadeColor"));
                m.SetFloat("_BaseStep", src.GetFloat("_BaseColor_Step"));
                m.SetFloat("_BaseFeather", src.GetFloat("_BaseShade_Feather"));
                m.SetFloat("_ShadeStep", src.GetFloat("_ShadeColor_Step"));
                m.SetFloat("_ShadeFeather", src.GetFloat("_1st2nd_Shades_Feather"));
                m.SetFloat("_RimLight", src.GetFloat("_RimLight"));
                m.SetColor("_RimLightColor", src.GetColor("_RimLightColor"));
                m.SetFloat("_RimLightPower", src.GetFloat("_RimLight_Power"));
                m.SetFloat("_MatCap", src.GetFloat("_MatCap"));
                m.SetTexture("_MatCapMap", src.GetTexture("_MatCap_Sampler"));
                m.SetColor("_MatCapColor", src.GetColor("_MatCapColor"));
                m.SetFloat("_MatCapBlur", src.GetFloat("_BlurLevelMatcap"));
            }
            else
            {
                m.SetTexture("_BaseMap", src.GetTexture("_BaseMap"));
                m.SetColor("_BaseColor", src.GetColor("_BaseColor"));
                m.SetFloat("_UseBaseAsShade", 1f);
                m.SetColor("_ShadeColor", new Color(0.6f, 0.6f, 0.6f, 1f));
                m.SetFloat("_BaseStep", 0.5f);
                m.SetFloat("_BaseFeather", 0.3f);
                m.SetFloat("_ShadeStep", 0f);
            }
            return m;
        }

        /// <summary>
        /// 假影子用的貼地 quad（根物件座標，y 略高於地面）。大小取身體水平範圍、稍微放大，
        /// 雜兵的根只會左右轉向，所以 quad 永遠是平的。prefab 根有縮放時，mesh 已在根座標裡，不用另外補償。
        /// </summary>
        private static Mesh BuildBlobMesh(Bounds body, Vector3 rootScale)
        {
            const float lift = 0.05f;   // 公尺；配合 shader 的 Offset 避免跟地面打架
            float y = lift / Mathf.Max(rootScale.y, 1e-4f);
            Vector3 c = body.center;
            float ex = body.extents.x * 1.1f, ez = body.extents.z * 1.1f;
            var m = new Mesh { name = "BlobShadow" };
            m.SetVertices(new[]
            {
                new Vector3(c.x - ex, y, c.z - ez), new Vector3(c.x + ex, y, c.z - ez),
                new Vector3(c.x - ex, y, c.z + ez), new Vector3(c.x + ex, y, c.z + ez),
            });
            m.SetNormals(new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up });
            m.SetUVs(0, new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 1) });
            m.SetTriangles(new[] { 0, 2, 1, 1, 2, 3 }, 0);
            m.RecalculateBounds();
            return m;
        }

        private static int FindBoneAncestor(Transform t, Transform[] bones)
        {
            for (Transform p = t.parent; p != null; p = p.parent)
            {
                int i = System.Array.IndexOf(bones, p);
                if (i >= 0) return i;
            }
            return -1;
        }

        private static Mesh BuildCombinedMesh(SkinnedMeshRenderer smr,
            List<(MeshFilter mf, MeshRenderer mr, int bone, Matrix4x4 toBind)> parts, out Material[] materials)
        {
            var pos = new List<Vector3>();
            var nrm = new List<Vector3>();
            var col = new List<Color>();
            var uv0 = new List<Vector4>();
            var uv2 = new List<Vector4>();
            var uv3 = new List<Vector4>();
            var bIdx = new List<Vector4>();
            var bWgt = new List<Vector4>();
            var subs = new List<List<int>>();
            var mats = new List<Material>();

            // 本體（硬體敵人沒有）
            int baseV = 0;
            if (smr != null)
            {
                Mesh body = smr.sharedMesh;
                AppendCommon(body, Matrix4x4.identity, pos, nrm, col, uv0, uv2, uv3);
                BoneWeight[] bw = body.boneWeights;
                for (int v = 0; v < body.vertexCount; v++)
                {
                    BoneWeight w = bw[v];
                    bIdx.Add(new Vector4(w.boneIndex0, w.boneIndex1, w.boneIndex2, w.boneIndex3));
                    bWgt.Add(new Vector4(w.weight0, w.weight1, w.weight2, w.weight3));
                }
                for (int s = 0; s < body.subMeshCount; s++)
                {
                    subs.Add(Offset(body.GetIndices(s), baseV));
                    mats.Add(s < smr.sharedMaterials.Length ? smr.sharedMaterials[s] : null);
                }
            }

            // 零件：轉到骨頭的 bind 空間，整塊綁在那根骨頭上
            foreach (var p in parts)
            {
                Mesh m = p.mf.sharedMesh;
                baseV = pos.Count;
                AppendCommon(m, p.toBind, pos, nrm, col, uv0, uv2, uv3);
                for (int v = 0; v < m.vertexCount; v++)
                {
                    bIdx.Add(new Vector4(p.bone, 0, 0, 0));
                    bWgt.Add(new Vector4(1, 0, 0, 0));
                }
                for (int s = 0; s < m.subMeshCount; s++)
                {
                    subs.Add(Offset(m.GetIndices(s), baseV));
                    mats.Add(s < p.mr.sharedMaterials.Length ? p.mr.sharedMaterials[s] : null);
                }
            }

            var mesh = new Mesh { indexFormat = IndexFormat.UInt32 };
            mesh.SetVertices(pos);
            mesh.SetNormals(nrm);
            mesh.SetColors(col);
            mesh.SetUVs(0, uv0);
            mesh.SetUVs(2, uv2);
            mesh.SetUVs(3, uv3);
            mesh.SetUVs(4, bIdx);
            mesh.SetUVs(5, bWgt);
            mesh.subMeshCount = subs.Count;
            for (int s = 0; s < subs.Count; s++) mesh.SetIndices(subs[s], MeshTopology.Triangles, s, false);
            mesh.RecalculateBounds();
            materials = mats.ToArray();
            return mesh;
        }

        private static void AppendCommon(Mesh m, Matrix4x4 xf, List<Vector3> pos, List<Vector3> nrm, List<Color> col,
            List<Vector4> uv0, List<Vector4> uv2, List<Vector4> uv3)
        {
            int n = m.vertexCount;
            var tv = new List<Vector3>(); m.GetVertices(tv);
            var tn = new List<Vector3>(); m.GetNormals(tn);
            var tc = new List<Color>(); m.GetColors(tc);
            var t0 = new List<Vector4>(); m.GetUVs(0, t0);
            var t2 = new List<Vector4>(); m.GetUVs(2, t2);
            var t3 = new List<Vector4>(); m.GetUVs(3, t3);
            for (int v = 0; v < n; v++)
            {
                pos.Add(xf.MultiplyPoint3x4(tv[v]));
                nrm.Add(tn.Count == n ? xf.MultiplyVector(tn[v]).normalized : Vector3.up);
                col.Add(tc.Count == n ? tc[v] : Color.white);
                uv0.Add(t0.Count == n ? t0[v] : Vector4.zero);
                uv2.Add(t2.Count == n ? t2[v] : Vector4.zero);   // 靜止姿勢的位置（模型自己的空間），細節貼圖照舊貼在原本的位置
                uv3.Add(t3.Count == n ? t3[v] : Vector4.zero);   // 沒有 UV3 = 0 → shader 不畫細節
            }
        }

        private static List<int> Offset(int[] indices, int baseV)
        {
            var l = new List<int>(indices.Length);
            foreach (int i in indices) l.Add(i + baseV);
            return l;
        }

        /// <summary>從自動產生的 Mesh LOD 裡，挑三角形比例最接近 LodTargets 的層級（不重複、遞增）。</summary>
        private static int[] PickLods(Mesh mesh, float[] targets, StringBuilder log)
        {
            int count = Mathf.Max(1, mesh.lodCount);
            var tris = new long[count];
            for (int l = 0; l < count; l++)
                for (int s = 0; s < mesh.subMeshCount; s++)
                    tris[l] += mesh.GetIndexCount(s, l) / 3;
            log.AppendLine($"  Mesh LOD 產生 {count} 層：{string.Join(" / ", tris)} 三角形");

            var picks = new List<int>();
            foreach (float target in targets)
            {
                int best = -1;
                float bestErr = float.MaxValue;
                for (int l = picks.Count == 0 ? 0 : picks[picks.Count - 1] + 1; l < count; l++)
                {
                    float err = Mathf.Abs(tris[l] / (float)tris[0] - target);
                    if (err < bestErr) { bestErr = err; best = l; }
                }
                if (best >= 0) picks.Add(best);
            }
            return picks.ToArray();
        }

        /// <summary>拆出一個 LOD 層級成獨立網格，只留用到的頂點。</summary>
        private static Mesh ExtractLod(Mesh src, int lod)
        {
            var remap = new Dictionary<int, int>();
            var order = new List<int>();
            var subs = new List<int[]>();
            for (int s = 0; s < src.subMeshCount; s++)
            {
                int[] idx = src.GetIndices(s, lod, true);
                for (int i = 0; i < idx.Length; i++)
                {
                    if (!remap.TryGetValue(idx[i], out int ni))
                    {
                        ni = order.Count;
                        remap[idx[i]] = ni;
                        order.Add(idx[i]);
                    }
                    idx[i] = ni;
                }
                subs.Add(idx);
            }

            var mesh = new Mesh { indexFormat = order.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.SetVertices(Pick(Get<Vector3>(src.GetVertices), order));
            mesh.SetNormals(Pick(Get<Vector3>(src.GetNormals), order));
            mesh.SetColors(Pick(Get<Color>(src.GetColors), order));
            foreach (int ch in new[] { 0, 2, 3, 4, 5 })
            {
                var uv = new List<Vector4>();
                src.GetUVs(ch, uv);
                mesh.SetUVs(ch, Pick(uv, order));
            }
            mesh.subMeshCount = subs.Count;
            for (int s = 0; s < subs.Count; s++) mesh.SetIndices(subs[s], MeshTopology.Triangles, s, false);
            return mesh;
        }

        private static List<T> Get<T>(System.Action<List<T>> getter)
        {
            var l = new List<T>();
            getter(l);
            return l;
        }

        private static List<T> Pick<T>(List<T> src, List<int> order)
        {
            var l = new List<T>(order.Count);
            foreach (int i in order) l.Add(src[i]);
            return l;
        }

        private static long TriCount(Mesh m)
        {
            long t = 0;
            for (int s = 0; s < m.subMeshCount; s++) t += m.GetIndexCount(s) / 3;
            return t;
        }

        /// <summary>挑幾個 clip 的中間幀，比對自己算的蒙皮跟 BakeMesh 的頂點位置。</summary>
        private static string Validate(SkinnedMeshRenderer smr, Transform root, Matrix4x4[] bind,
            List<Matrix4x4[]> rows, List<HordeAnimSet.Clip> infos, AnimationClip[] clips, GameObject animRoot, TransformSnapshot rest)
        {
            Mesh body = smr.sharedMesh;
            var verts = new List<Vector3>(); body.GetVertices(verts);
            BoneWeight[] bw = body.boneWeights;
            var baked = new Mesh();
            float maxErr = 0f;
            var perClip = new StringBuilder();
            int step = Mathf.Max(1, verts.Count / 2000);

            for (int c = 0; c < infos.Count; c++)
            {
                int f = infos[c].frameCount / 2;
                rest.Restore();
                clips[c].SampleAnimation(animRoot, Mathf.Min(f / SampleRate, clips[c].length));
                smr.BakeMesh(baked, true);
                var bv = new List<Vector3>(); baked.GetVertices(bv);
                Matrix4x4 smrNoScale = Matrix4x4.TRS(smr.transform.position, smr.transform.rotation, Vector3.one);
                Matrix4x4[] m = rows[infos[c].startRow + f];
                float clipErr = 0f;

                for (int v = 0; v < verts.Count; v += step)
                {
                    BoneWeight w = bw[v];
                    Vector3 p = m[w.boneIndex0].MultiplyPoint3x4(verts[v]) * w.weight0
                              + m[w.boneIndex1].MultiplyPoint3x4(verts[v]) * w.weight1
                              + m[w.boneIndex2].MultiplyPoint3x4(verts[v]) * w.weight2
                              + m[w.boneIndex3].MultiplyPoint3x4(verts[v]) * w.weight3;
                    Vector3 reference = root.InverseTransformPoint(smrNoScale.MultiplyPoint3x4(bv[v]));
                    float e = (p - reference).magnitude;
                    maxErr = Mathf.Max(maxErr, e);
                    clipErr = Mathf.Max(clipErr, e);
                }
                perClip.Append($" {infos[c].name}={clipErr * 1000f:F2}");
            }
            Object.DestroyImmediate(baked);
            return $"蒙皮比對（每個 clip 中間幀、約 2000 個頂點）：最大誤差 {maxErr * 1000f:F2} mm（各 clip mm:{perClip}）";
        }

        /// <summary>記下整個階層的 local TRS，取樣前還原。</summary>
        private sealed class TransformSnapshot
        {
            private readonly List<(Transform t, Vector3 p, Quaternion r, Vector3 s)> _items = new();

            public static TransformSnapshot Take(Transform root)
            {
                var snap = new TransformSnapshot();
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                    snap._items.Add((t, t.localPosition, t.localRotation, t.localScale));
                return snap;
            }

            public void Restore()
            {
                foreach (var i in _items)
                {
                    i.t.localPosition = i.p;
                    i.t.localRotation = i.r;
                    i.t.localScale = i.s;
                }
            }
        }

        private static int FindClip(List<HordeAnimSet.Clip> clips, params string[] keys)
        {
            foreach (string k in keys)
                for (int i = 0; i < clips.Count; i++)
                    if (clips[i].name.Contains(k)) return i;
            return -1;
        }

        private static string Name(List<HordeAnimSet.Clip> clips, int i) => i >= 0 ? clips[i].name : "（無）";

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }

        /// <summary>
        /// 網格不能用 CopySerialized 覆蓋：頂點數變了的話，編輯器裡已載入的網格 GPU 緩衝區不會跟著重建，
        /// 畫出來是用新索引去讀舊的頂點緩衝區，整隻碎掉（2026-12-06 Hound LOD1 從 655 → 2478 頂點時發生，重新匯入、MarkModified 都沒用）。
        /// 改用 Mesh API 整個重寫一次。
        /// </summary>
        private static void CopyMesh(Mesh src, Mesh dst)
        {
            dst.Clear();
            dst.indexFormat = src.indexFormat;
            dst.SetVertices(Get<Vector3>(src.GetVertices));
            dst.SetNormals(Get<Vector3>(src.GetNormals));
            dst.SetColors(Get<Color>(src.GetColors));
            foreach (int ch in new[] { 0, 2, 3, 4, 5 })
            {
                var uv = new List<Vector4>();
                src.GetUVs(ch, uv);
                if (uv.Count > 0) dst.SetUVs(ch, uv);
            }
            dst.subMeshCount = src.subMeshCount;
            for (int sm = 0; sm < src.subMeshCount; sm++) dst.SetIndices(src.GetIndices(sm), MeshTopology.Triangles, sm, false);
            dst.bounds = src.bounds;
        }

        /// <summary>覆蓋既有的資源但保留 GUID（重烘時 prefab、材質的參照不會斷）。</summary>
        private static T ReplaceAsset<T>(T obj, string path) where T : Object
        {
            T existing = AssetDatabase.LoadAssetAtPath<T>(path);
            if (existing == null)
            {
                AssetDatabase.CreateAsset(obj, path);
                return obj;
            }
            if (obj is Mesh srcMesh && existing is Mesh dstMesh) CopyMesh(srcMesh, dstMesh);
            else EditorUtility.CopySerialized(obj, existing);
            existing.name = Path.GetFileNameWithoutExtension(path);
            Object.DestroyImmediate(obj);
            EditorUtility.SetDirty(existing);
            return existing;
        }
    }
}
