// Diva Ex Machina - 10 m 積木城市：City10PlanArea 的 Scene 編輯（2026-11-22）。
// 選取範圍框之後，在 Scene 視窗：拖點移動（只動水平位置）；點邊中間的小 + 加一個點；按住 Ctrl 點一個點把它刪掉（至少留 3 點）。
// 框畫在地形表面上方一點（每個點取腳下的地形高度），俯視、斜看都看得到。
using UnityEditor;
using UnityEngine;

namespace DivaExMachina.City10
{
    [CustomEditor(typeof(City10PlanArea))]
    public class City10PlanAreaEditor : Editor
    {
        static float Ground(Vector3 p)
        {
            foreach (var t in Terrain.activeTerrains)
            {
                var tp = t.transform.position;
                var sz = t.terrainData.size;
                if (p.x >= tp.x && p.z >= tp.z && p.x <= tp.x + sz.x && p.z <= tp.z + sz.z) return t.SampleHeight(p) + tp.y;
            }
            return p.y;
        }

        void OnSceneGUI()
        {
            var a = (City10PlanArea)target;
            if (a.points == null || a.points.Count < 3) return;
            int n = a.points.Count;
            var w = new Vector3[n];
            for (int i = 0; i < n; i++) { w[i] = a.World(i); w[i].y = Ground(w[i]) + 5f; }
            Handles.color = a.Color;
            Handles.DrawAAPolyLine(4f, n + 1, Loop(w));

            var e = Event.current;
            for (int i = 0; i < n; i++)
            {
                float size = HandleUtility.GetHandleSize(w[i]) * 0.07f;
                if (e.control)
                {
                    Handles.color = Color.red;
                    if (n > 3 && Handles.Button(w[i], Quaternion.identity, size * 1.3f, size * 1.6f, Handles.SphereHandleCap))
                    {
                        Undo.RecordObject(a, "刪掉範圍框的點");
                        a.points.RemoveAt(i);
                        EditorUtility.SetDirty(a);
                        return;
                    }
                    continue;
                }
                Handles.color = a.Color;
                EditorGUI.BeginChangeCheck();
                var np = Handles.FreeMoveHandle(w[i], size * 1.5f, Vector3.zero, Handles.SphereHandleCap);
                if (EditorGUI.EndChangeCheck())
                {
                    Undo.RecordObject(a, "移動範圍框的點");
                    var local = a.transform.InverseTransformPoint(new Vector3(np.x, a.transform.position.y, np.z));
                    a.points[i] = new Vector3(local.x, 0, local.z);
                    EditorUtility.SetDirty(a);
                }
            }
            if (!e.control)
                for (int i = 0; i < n; i++)
                {
                    var m = (w[i] + w[(i + 1) % n]) * 0.5f;
                    float size = HandleUtility.GetHandleSize(m) * 0.05f;
                    Handles.color = Color.white;
                    if (Handles.Button(m, Quaternion.identity, size, size * 1.4f, Handles.CubeHandleCap))
                    {
                        Undo.RecordObject(a, "範圍框加點");
                        var local = a.transform.InverseTransformPoint(new Vector3(m.x, a.transform.position.y, m.z));
                        a.points.Insert(i + 1, new Vector3(local.x, 0, local.z));
                        EditorUtility.SetDirty(a);
                        return;
                    }
                }
        }

        static Vector3[] Loop(Vector3[] w)
        {
            var o = new Vector3[w.Length + 1];
            w.CopyTo(o, 0);
            o[w.Length] = w[0];
            return o;
        }

        public override void OnInspectorGUI()
        {
            EditorGUILayout.HelpBox("Scene 視窗：拖點移動；點邊中間的白色小方塊加點；按住 Ctrl 點一個點刪掉（至少留 3 點）。\n" +
                                    "城市規劃視窗「蓋建築的範圍」放進這個框才會用到。", MessageType.Info);
            DrawDefaultInspector();
            var a = (City10PlanArea)target;
            if (GUILayout.Button("把框移到 Scene 視窗中央"))
            {
                var sv = SceneView.lastActiveSceneView;
                if (sv != null)
                {
                    Undo.RecordObject(a.transform, "移動範圍框");
                    a.transform.position = new Vector3(sv.pivot.x, a.transform.position.y, sv.pivot.z);
                }
            }
        }

        [MenuItem("GameObject/Diva Ex Machina/城市範圍框", false, 10)]
        static void Create(MenuCommand cmd)
        {
            var go = new GameObject("City10PlanArea");
            var sv = SceneView.lastActiveSceneView;
            if (sv != null) go.transform.position = new Vector3(sv.pivot.x, 0, sv.pivot.z);
            go.AddComponent<City10PlanArea>();
            GameObjectUtility.SetParentAndAlign(go, cmd.context as GameObject);
            Undo.RegisterCreatedObjectUndo(go, "城市範圍框");
            Selection.activeGameObject = go;
        }
    }
}
