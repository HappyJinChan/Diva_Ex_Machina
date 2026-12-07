// Diva Ex Machina - 地形材質（DEM/Terrain）：照地域設定檔上色，套到場景裡的 Unity Terrain（2026-11-22）。
// 材質是 Materials/<地域設定檔名稱>/DEM_Terrain.mat，跟建築材質放在一起；改地域設定檔、表面貼圖表會馬上套上去（City10BiomeTools.OnChanged）。
// 套用的方法（兩個都可以）：
//   1. 地域設定檔 Inspector 右上角的齒輪選單 → 「套用到場景裡所有的地形」
//   2. 選單 Tools/Diva Ex Machina/City10/地形：套用 City10Region 的地域（Project 視窗選取的地域設定檔優先，沒有就用場景裡的 City10Region）
// Terrain Layer 只決定哪裡是哪一層：第 0 層 = 地面・主、第 1 層 = 地面・次、第 2 層 = 岩壁、第 3 層 = 第四層；它們自己的貼圖不會被用到。
using UnityEditor;
using UnityEngine;

namespace DivaExMachina.City10
{
    public static class City10TerrainTools
    {
        public const string MatName = "DEM_Terrain";
        public const string ShaderName = "DEM/Terrain";

        // 表面貼圖表還沒有地形貼圖的時候，先用第一批素材（Poly Haven，CC0）：沼澤的兩張地面；岩壁還沒有專用的，先借深色結構的混凝土
        static readonly (string name, float scale)[] Defaults = { ("brown_mud_leaves_01", 4f), ("forest_ground_04", 5f), ("brushed_concrete_2", 8f) };

        /// <summary>這個地域的地形材質（沒有就建一個），顏色、貼圖套好。</summary>
        public static Material GetMaterial(City10Biome b)
        {
            string dir = $"{City10Baker.MatDir}/{b.name}";
            string path = $"{dir}/{MatName}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                var sh = Shader.Find(ShaderName);
                if (sh == null) throw new System.Exception($"找不到 Shader {ShaderName}（Shaders/Terrain.shader 還沒編譯好？）");
                System.IO.Directory.CreateDirectory(dir);
                AssetDatabase.Refresh();
                m = new Material(sh) { name = MatName };
                AssetDatabase.CreateAsset(m, path);
            }
            FillDefaults(b);
            ApplyBiome(m, b);
            return m;
        }

        static void FillDefaults(City10Biome b)
        {
            var s = b.surfaces;
            if (s == null) return;
            var slots = new[] { s.groundMain, s.groundSecond, s.rockFace };
            bool changed = false;
            for (int i = 0; i < 3; i++)
            {
                if (slots[i].detail != null || slots[i].normal != null) continue;
                slots[i].detail = AssetDatabase.LoadAssetAtPath<Texture2D>($"{City10BiomeTools.TexDir}/{Defaults[i].name}_detail.png");
                slots[i].normal = AssetDatabase.LoadAssetAtPath<Texture2D>($"{City10BiomeTools.TexDir}/{Defaults[i].name}_normal.png");
                slots[i].scale = Defaults[i].scale;
                changed |= slots[i].detail != null;
            }
            if (changed)
            {
                EditorUtility.SetDirty(s);
                Debug.Log($"[City10] 表面貼圖表 {s.name} 還沒有地形貼圖，先填上第一批素材：地面・主 {Defaults[0].name}、地面・次 {Defaults[1].name}、岩壁 {Defaults[2].name}（之後可以在表面貼圖表換）");
            }
        }

        /// <summary>地域設定檔 → 地形材質的參數。</summary>
        public static void ApplyBiome(Material m, City10Biome b)
        {
            if (m == null || b == null) return;
            m.SetColor("_GroundColor", b.groundMain);
            m.SetColor("_Ground2Color", b.groundSecond);
            m.SetColor("_RockColor", b.rock);
            var l3 = Color.Lerp(b.groundSecond, b.grime, 0.5f); l3.a = 1f;                      // 第四層：泥地、路肩，地面・次跟污漬色的中間
            m.SetColor("_Layer3Color", l3);
            m.SetColor("_ShadeColor", b.shadeColor);
            m.SetFloat("_ShadeStep", b.shadeStep);
            m.SetFloat("_ShadeFeather", b.shadeFeather);
            m.SetFloat("_LitFalloff", b.litFalloff);
            m.SetFloat("_NoiseScale", b.noiseScale * 2f);                                         // 地面一眼看得很遠，明暗的尺度比建築大一倍
            m.SetFloat("_NoiseStrength", b.noiseStrength);
            var s = b.surfaces;
            Set(m, "_Ground", s?.groundMain, 4f);
            Set(m, "_Ground2", s?.groundSecond, 5f);
            Set(m, "_Rock", s?.rockFace, 8f);
            if (s != null)
            {
                m.SetFloat("_HexCells", s.groundMain.hexCells);
                m.SetFloat("_HexRotation", s.groundMain.hexRotation);
            }
            EditorUtility.SetDirty(m);
        }

        static void Set(Material m, string p, City10SurfaceSet.Surface sf, float scale)
        {
            m.SetTexture(p + "Detail", sf?.detail);
            m.SetTexture(p + "Normal", sf?.normal);
            m.SetFloat(p + "Scale", sf != null ? sf.scale : scale);
            if (sf != null)
            {
                m.SetFloat(p + "DetailStrength", sf.detailStrength);
                m.SetFloat(p + "NormalStrength", sf.normalStrength);
            }
        }

        /// <summary>場景裡所有的 Terrain 換成這個地域的地形材質。回傳換了幾塊。</summary>
        public static int ApplyToScene(City10Biome b)
        {
            var m = GetMaterial(b);
            int n = 0;
            foreach (var t in Object.FindObjectsByType<Terrain>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                Undo.RecordObject(t, "地形材質");
                t.materialTemplate = m;
                // DEM/Terrain 沒有遠景的 Base Map，所有距離都用它畫；距離拉遠，免得遠處換成 Terrain 自己的 Base Map
                t.basemapDistance = Mathf.Max(t.basemapDistance, 20000f);
                EditorUtility.SetDirty(t);
                n++;
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"[City10] 地形材質：{b.name} → {n} 塊 Terrain（{AssetDatabase.GetAssetPath(m)}）");
            return n;
        }

        [MenuItem("CONTEXT/City10Biome/套用到場景裡所有的地形")]
        static void ApplyFromBiome(MenuCommand cmd)
        {
            if (cmd.context is City10Biome b) ApplyToScene(b);
        }

        [MenuItem("Tools/Diva Ex Machina/City10/地形：套用 City10Region 的地域")]
        static void ApplyFromRegion()
        {
            // 先看 Project 視窗選取的地域設定檔；沒有的話用場景裡（含停用的）City10Region 的地域
            // （遊戲場景通常沒有 City10Region，城市是另外烘焙好放進來的，Jin 2026-11-22）
            var b = Selection.activeObject as City10Biome;
            if (b == null)
            {
                var r = Object.FindFirstObjectByType<City10Region>(FindObjectsInactive.Include);
                if (r != null) b = r.biome;
            }
            if (b == null) { Debug.LogWarning("[City10] 不知道要用哪個地域：在 Project 視窗選一個地域設定檔（例如 Biomes/Biome_Swamp）再按一次，或在場景裡放一個有 biome 的 City10Region"); return; }
            ApplyToScene(b);
        }
    }
}
