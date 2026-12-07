// Diva Ex Machina - 10 m 積木：一鍵把玫瑰圖基底（Sample24）放進城市 A 看 3D（2026-11-22）。
// 選單 Tools/Diva Ex Machina/City10/玫瑰圖基底放進城市 A：
//   1. 場景裡的 City10Region（有選取就用選取的）高度圖換成 City_plan_A_rose_height.png（基底附近已經清空、街道接到環路）。
//   2. 場景裡的 City10Placed（沒有就建一個，Kit Json、擺放檔自動指定），放到跟 City10Region 同一個父物件底下，
//      位置 = City10Region 的位置 + (6100, 0, 4300)，高度貼齊那裡的地形。
//   3. 重新生成城市那一區、烘焙基底（已經烘焙過的話不重烘）。
// 原本的高度圖記在 Console，要換回來把 City10Region 的 Height Map 拖回去就好。
using System;
using UnityEditor;
using UnityEngine;

namespace DivaExMachina.City10
{
    public static class City10RoseSetup
    {
        const string HeightPath = City10Baker.Root + "/Data/City_plan_A_rose_height.png";
        const string KitPath = City10Baker.Root + "/Data/DEM_Kit.json";
        const string PlacePath = City10Baker.Root + "/Data/Sample24.place.txt";
        static readonly Vector3 Center = new Vector3(6100f, 0f, 4300f);       // 基底中心（城市 A 的公尺座標，x 往東、z 往北）

        [MenuItem("Tools/Diva Ex Machina/City10/玫瑰圖基底放進城市 A")]
        static void Run()
        {
            var r = Selection.activeGameObject != null ? Selection.activeGameObject.GetComponent<City10Region>() : null;
            if (r == null) r = UnityEngine.Object.FindFirstObjectByType<City10Region>();
            if (r == null) { EditorUtility.DisplayDialog("玫瑰圖基底", "場景裡找不到 City10Region。", "好"); return; }
            var hm = AssetDatabase.LoadAssetAtPath<Texture2D>(HeightPath);
            if (hm == null) { EditorUtility.DisplayDialog("玫瑰圖基底", "找不到 " + HeightPath, "好"); return; }
            var pl = UnityEngine.Object.FindFirstObjectByType<City10Placed>();
            bool regen = EditorUtility.DisplayDialog("玫瑰圖基底放進城市 A",
                $"會把 {r.name} 的高度圖換成 City_plan_A_rose_height.png，並重新生成這一區（範圍不變：{r.Region.width * 10} × {r.Region.height * 10} m），" +
                "再把玫瑰圖基底放到 (6100, 4300)。\n\n範圍越大越久（整張圖約 100 秒）。", "開始", "取消");
            if (!regen) return;

            Undo.RecordObject(r, "玫瑰圖基底放進城市 A");
            Debug.Log($"[City10] {r.name} 原本的高度圖：{(r.heightMap != null ? AssetDatabase.GetAssetPath(r.heightMap) : "（無）")}");
            r.heightMap = hm;
            EditorUtility.SetDirty(r);

            if (pl == null)
            {
                var go = new GameObject("RoseBase_Sample24");
                Undo.RegisterCreatedObjectUndo(go, "玫瑰圖基底");
                pl = go.AddComponent<City10Placed>();
                pl.kitJson = AssetDatabase.LoadAssetAtPath<TextAsset>(KitPath);
                pl.placement = AssetDatabase.LoadAssetAtPath<TextAsset>(PlacePath);
                pl.biome = r.biome;
            }
            Undo.RecordObject(pl.transform, "玫瑰圖基底");
            pl.transform.SetParent(r.transform.parent, true);
            var p = r.transform.position + Center;
            foreach (var t in Terrain.activeTerrains)
            {
                var tp = t.transform.position;
                var sz = t.terrainData.size;
                if (p.x < tp.x || p.z < tp.z || p.x > tp.x + sz.x || p.z > tp.z + sz.z) continue;
                p.y = t.SampleHeight(p) + tp.y;
                break;
            }
            pl.transform.position = p;
            pl.transform.rotation = Quaternion.identity;

            try
            {
                City10Baker.Generate(r);
                if (City10Baker.FindPlacedRoot(pl) == null) City10Baker.BakePlaced(pl);
            }
            catch (OperationCanceledException) { Debug.LogWarning("[City10] 取消了，請重新執行"); return; }
            catch (Exception e) { Debug.LogException(e); return; }
            Selection.activeGameObject = pl.gameObject;
            SceneView.lastActiveSceneView?.FrameSelected();
            Debug.Log($"[City10] 玫瑰圖基底放在 {p}（城市 A 的 (6100, 4300)），城市 {r.name} 用 City_plan_A_rose_height.png 重新生成完成");
        }
    }
}
