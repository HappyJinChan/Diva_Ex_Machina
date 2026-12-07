// Diva Ex Machina - 10 m 積木城市：City10Region 的 Inspector（生成、清除、移到下一區）。
using System;
using UnityEditor;
using UnityEngine;

namespace DivaExMachina.City10
{
    [CustomEditor(typeof(City10Region))]
    public class City10RegionEditor : Editor
    {
        public override void OnInspectorGUI()
        {
            var r = (City10Region)target;
            DrawDefaultInspector();
            EditorGUILayout.Space();

            var g = r.Region;
            EditorGUILayout.HelpBox(
                $"範圍：格子 ({g.xMin}, {g.yMin}) ～ ({g.xMax}, {g.yMax})，{g.width * 10} × {g.height * 10} m\n" +
                (r.heightMap != null ? $"高度圖：{City10Baker.PngSize(r.heightMap).x} × {City10Baker.PngSize(r.heightMap).y} 格（{City10Baker.PngSize(r.heightMap).x * 10 / 1000f:0.#} × {City10Baker.PngSize(r.heightMap).y * 10 / 1000f:0.#} km）\n" : "") +
                $"存放位置：{City10Baker.RegionDir(r)}\n" +
                "一棟建築屬於它最南一排最西邊那一格所在的區；分區生成跟一次生成整張圖的結果一樣。",
                MessageType.None);

            bool exists = City10Baker.FindRegionRoot(r) != null;
            using (new EditorGUI.DisabledScope(r.kitJson == null || r.heightMap == null))
            {
                if (GUILayout.Button(exists ? "重新生成這一區" : "生成這一區", GUILayout.Height(32)))
                {
                    try { City10Baker.Generate(r); }
                    catch (OperationCanceledException) { Debug.LogWarning("[City10] 取消了，這一區沒有存完，請重新生成"); }
                    catch (Exception e) { Debug.LogException(e); }
                    GUIUtility.ExitGUI();
                }
            }
            using (new EditorGUI.DisabledScope(!exists && !AssetDatabase.IsValidFolder(City10Baker.RegionDir(r))))
            {
                if (GUILayout.Button("清除這一區（刪掉場景物件和資產）"))
                {
                    if (EditorUtility.DisplayDialog("清除這一區", $"會刪掉 {City10Baker.RegionDir(r)} 和場景裡的 {City10Baker.RegionName(r)}。", "刪除", "取消"))
                        City10Baker.Clear(r);
                    GUIUtility.ExitGUI();
                }
            }
            using (new EditorGUI.DisabledScope(!exists && r.landmarks.Count == 0))
            {
                if (GUILayout.Button(r.biome != null ? $"把地域「{r.biome.name}」套用到已經生成的建築（換了地域之後用）" : "把材質換回灰盒（地域空著）"))
                {
                    int n = City10Baker.ApplyBiomeToScene(r);
                    Debug.Log($"[City10] 套用地域 {(r.biome != null ? r.biome.name : "（無）")}：換了 {n} 個材質槽位");
                    GUIUtility.ExitGUI();
                }
            }
            if (r.biome == null)
                EditorGUILayout.HelpBox("還沒選地域：建築用積木庫原本的灰盒材質。先用選單 Tools/Diva Ex Machina/City10/建立四個地域設定檔，再把其中一份拖到上面的 Biome。", MessageType.Info);
            using (new EditorGUI.DisabledScope(r.snapToTerrain == City10Region.SnapMode.不貼地形))
            {
                if (GUILayout.Button("把已經生成的每一區重新貼齊地形（移動過這個物件之後用）"))
                {
                    int n = 0;
                    foreach (Transform c in r.transform)
                    {
                        if (!c.name.StartsWith("R_")) continue;
                        n += City10Baker.SnapToTerrain(c, r.snapToTerrain, true, r.snapLift);
                        if (PrefabUtility.IsAnyPrefabInstanceRoot(c.gameObject))
                            PrefabUtility.ApplyPrefabInstance(c.gameObject, InteractionMode.UserAction);
                    }
                    foreach (var lm in r.landmarks)                                     // 地標整座一起貼
                    {
                        var c = City10Baker.FindLandmarkRoot(r, lm);
                        if (c != null && City10Baker.SnapLandmark(c, lm, r.snapToTerrain, true, r.snapLift)) n++;
                    }
                    Debug.Log($"[City10] 重新貼齊地形：{n} 棟");
                    GUIUtility.ExitGUI();
                }
            }
            using (new EditorGUI.DisabledScope(r.heightMap == null))
            {
                if (GUILayout.Button("匯出整張高度圖範圍底下的地形高度（給城市規劃圖用）"))
                {
                    try { City10Baker.ExportTerrain(r); }
                    catch (Exception e) { Debug.LogException(e); }
                    GUIUtility.ExitGUI();
                }
            }
            if (r.landmarks.Count > 0)
            {
                EditorGUILayout.Space();
                EditorGUILayout.LabelField("地標（改了位置之後，附近的區要重新生成才會讓出空地）", EditorStyles.miniBoldLabel);
                foreach (var lm in r.landmarks)
                {
                    bool has = City10Baker.FindLandmarkRoot(r, lm) != null;
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        EditorGUILayout.LabelField($"{lm.kind} ({lm.cell.x}, {lm.cell.y})", GUILayout.MinWidth(120));
                        using (new EditorGUI.DisabledScope(r.kitJson == null))
                            if (GUILayout.Button(has ? "重新生成" : "生成"))
                            {
                                try { City10Baker.GenerateLandmark(r, lm); }
                                catch (Exception e) { Debug.LogException(e); }
                                GUIUtility.ExitGUI();
                            }
                        using (new EditorGUI.DisabledScope(!has && !AssetDatabase.IsValidFolder(City10Baker.LandmarkDir(r, lm))))
                            if (GUILayout.Button("清除"))
                            {
                                City10Baker.ClearLandmark(r, lm);
                                GUIUtility.ExitGUI();
                            }
                    }
                }
            }
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("移到相鄰的區（同樣大小）", EditorStyles.miniBoldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("← 西")) Move(r, -1, 0);
                if (GUILayout.Button("東 →")) Move(r, 1, 0);
                if (GUILayout.Button("↓ 南")) Move(r, 0, -1);
                if (GUILayout.Button("北 ↑")) Move(r, 0, 1);
            }
        }

        static void Move(City10Region r, int dx, int dy)
        {
            Undo.RecordObject(r, "移動生成範圍");
            r.regionMin += new Vector2Int(dx * r.regionSize.x, dy * r.regionSize.y);
            if (r.regionMin.x < 0) r.regionMin.x = 0;
            if (r.regionMin.y < 0) r.regionMin.y = 0;
            EditorUtility.SetDirty(r);
            SceneView.RepaintAll();
        }

        [MenuItem("GameObject/DEM City10/城市生成範圍", false, 10)]
        static void Create(MenuCommand cmd)
        {
            var go = new GameObject("City10Region");
            GameObjectUtility.SetParentAndAlign(go, cmd.context as GameObject);
            var r = go.AddComponent<City10Region>();
            r.kitJson = AssetDatabase.LoadAssetAtPath<TextAsset>(City10Baker.Root + "/Data/DEM_Kit.json");
            Undo.RegisterCreatedObjectUndo(go, "建立城市生成範圍");
            Selection.activeObject = go;
        }
    }
}
