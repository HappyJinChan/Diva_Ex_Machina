// Diva Ex Machina - 10 m 積木城市：地域設定檔的編輯器工具。
// 1. 選單「Tools/Diva Ex Machina/City10/建立四個地域設定檔」：照色票 v1 建好森林、沼澤、沙漠、櫻花林四份（已經有的不覆蓋）。
// 2. 設定檔改了顏色，馬上套到 Materials/<設定檔名稱>/ 底下的 DEM/Building 材質（不用重新生成）。
using System.IO;
using UnityEditor;
using UnityEngine;

namespace DivaExMachina.City10
{
    [InitializeOnLoad]
    public static class City10BiomeTools
    {
        public const string BiomeDir = City10Baker.Root + "/Biomes";

        public const string TexDir = City10Baker.Root + "/Texture";

        static City10BiomeTools()
        {
            City10Biome.Changed += OnChanged;
            City10SurfaceSet.Changed += OnSurfacesChanged;
        }

        // 表面貼圖表改了：所有指到它的地域都重新套一次
        static void OnSurfacesChanged(City10SurfaceSet s)
        {
            foreach (var guid in AssetDatabase.FindAssets("t:City10Biome"))
            {
                var b = AssetDatabase.LoadAssetAtPath<City10Biome>(AssetDatabase.GUIDToAssetPath(guid));
                if (b != null && b.surfaces == s) OnChanged(b);
            }
        }

        static void OnChanged(City10Biome b)
        {
            if (b == null) return;
            string dir = $"{City10Baker.MatDir}/{b.name}";
            if (!AssetDatabase.IsValidFolder(dir)) return;
            foreach (var guid in AssetDatabase.FindAssets("t:Material", new[] { dir }))
            {
                var m = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid));
                if (m == null || !m.name.StartsWith("DEM_")) continue;
                if (m.name == City10TerrainTools.MatName) { City10TerrainTools.ApplyBiome(m, b); continue; }   // 地形材質（DEM/Terrain）
                City10Baker.ApplyBiome(m, m.name.Substring(4), b);
            }
        }

        [MenuItem("Tools/Diva Ex Machina/City10/建立表面貼圖表（第一批素材）")]
        static void CreateSurfaceSet()
        {
            string path = $"{TexDir}/SurfaceSet_Default.asset";
            var s = AssetDatabase.LoadAssetAtPath<City10SurfaceSet>(path);
            if (s == null)
            {
                s = ScriptableObject.CreateInstance<City10SurfaceSet>();
                // 第一批素材（Poly Haven，CC0，2026-11-18）
                Fill(s.wallMain, "concrete_wall_005", 6f);
                Fill(s.wallSecond, "painted_concrete_02", 4f);
                Fill(s.dark, "brushed_concrete_2", 4f);
                Fill(s.roof, "gravel_embedded_concrete", 4f);
                Fill(s.floor, "garage_floor", 4f);
                Fill(s.metal, "rusty_metal_03", 2f);
                AssetDatabase.CreateAsset(s, path);
            }
            // 還沒有表面貼圖表的地域都指到這一份
            int n = 0;
            foreach (var guid in AssetDatabase.FindAssets("t:City10Biome"))
            {
                var b = AssetDatabase.LoadAssetAtPath<City10Biome>(AssetDatabase.GUIDToAssetPath(guid));
                if (b == null || b.surfaces != null) continue;
                b.surfaces = s;
                EditorUtility.SetDirty(b);
                OnChanged(b);
                n++;
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"[City10] 表面貼圖表：{path}；指定給 {n} 份地域設定檔");
            EditorGUIUtility.PingObject(s);
        }

        static void Fill(City10SurfaceSet.Surface sf, string name, float scale)
        {
            sf.detail = AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexDir}/{name}_detail.png");
            sf.normal = AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexDir}/{name}_normal.png");
            sf.scale = scale;
            if (sf.detail == null || sf.normal == null) Debug.LogWarning($"[City10] 找不到 {TexDir}/{name}_detail.png 或 _normal.png");
        }

        [MenuItem("Tools/Diva Ex Machina/City10/建立四個地域設定檔")]
        static void CreatePresets()
        {
            Directory.CreateDirectory(BiomeDir);
            var made = new System.Text.StringBuilder();
            foreach (var (id, file) in new[] { ("forest", "Biome_Forest"), ("swamp", "Biome_Swamp"), ("desert", "Biome_Desert"), ("sakura", "Biome_Sakura") })
            {
                string path = $"{BiomeDir}/{file}.asset";
                if (AssetDatabase.LoadAssetAtPath<City10Biome>(path) != null) continue;
                var b = ScriptableObject.CreateInstance<City10Biome>();
                b.SetPreset(id);
                AssetDatabase.CreateAsset(b, path);
                made.Append(file).Append(' ');
            }
            AssetDatabase.SaveAssets();
            Debug.Log(made.Length > 0 ? $"[City10] 建好地域設定檔：{made}（{BiomeDir}）" : $"[City10] 四份地域設定檔都已經有了（{BiomeDir}）");
            EditorGUIUtility.PingObject(AssetDatabase.LoadAssetAtPath<Object>(BiomeDir));
        }
    }
}
