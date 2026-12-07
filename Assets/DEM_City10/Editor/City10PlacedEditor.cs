// Diva Ex Machina - 10 m 積木：City10Placed 的 Inspector（烘焙、清除）。
using System;
using UnityEditor;
using UnityEngine;

namespace DivaExMachina.City10
{
    [CustomEditor(typeof(City10Placed))]
    public class City10PlacedEditor : Editor
    {
        public override void OnInspectorGUI()
        {
            var pl = (City10Placed)target;
            DrawDefaultInspector();
            EditorGUILayout.Space();
            EditorGUILayout.HelpBox(
                "基底中心 = 烘焙出來的 Baked_xxx 的位置（還沒烘焙就是這個物件的位置）。移動這個物件或 Baked_xxx 都可以，城市規劃以 Baked_xxx 為準。\n" +
                $"存放位置：{City10Baker.PlacedDir(pl)}\n" +
                "群組：基底本體、軌道電梯各一個，屋頂每棟建築一個；大的群組照 200 m 水平 × 40 m 一層切塊（跟 1 km 工廠一樣）。",
                MessageType.None);
            if (GUILayout.Button("高度貼齊腳下的地形（用基底中心的 x、z 取地形高度）"))
            {
                var tf = City10Baker.FindPlacedRoot(pl) ?? pl.transform;
                var p = tf.position;
                foreach (var t in Terrain.activeTerrains)
                {
                    var tp = t.transform.position;
                    var sz = t.terrainData.size;
                    if (p.x < tp.x || p.z < tp.z || p.x > tp.x + sz.x || p.z > tp.z + sz.z) continue;
                    Undo.RecordObject(tf, "貼齊地形");
                    tf.position = new Vector3(p.x, t.SampleHeight(p) + tp.y, p.z);
                    Debug.Log($"[City10] {pl.name} 高度 → {tf.position.y:0.00}（地形 {t.name}）");
                    break;
                }
                GUIUtility.ExitGUI();
            }
            bool exists = City10Baker.FindPlacedRoot(pl) != null;
            using (new EditorGUI.DisabledScope(pl.kitJson == null || pl.placement == null))
            {
                if (GUILayout.Button(exists ? "重新烘焙" : "烘焙", GUILayout.Height(32)))
                {
                    try { City10Baker.BakePlaced(pl); }
                    catch (OperationCanceledException) { Debug.LogWarning("[City10] 取消了，沒有存完，請重新烘焙"); }
                    catch (Exception e) { Debug.LogException(e); }
                    GUIUtility.ExitGUI();
                }
            }
            using (new EditorGUI.DisabledScope(!exists && !AssetDatabase.IsValidFolder(City10Baker.PlacedDir(pl))))
            {
                if (GUILayout.Button("清除（刪掉場景物件和資產）"))
                {
                    if (EditorUtility.DisplayDialog("清除", $"會刪掉 {City10Baker.PlacedDir(pl)} 和場景裡的 {City10Baker.PlacedRootName(pl)}。", "刪除", "取消"))
                        City10Baker.ClearPlaced(pl);
                    GUIUtility.ExitGUI();
                }
            }
        }
    }
}
