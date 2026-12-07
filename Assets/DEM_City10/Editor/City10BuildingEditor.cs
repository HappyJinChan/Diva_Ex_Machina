// Diva Ex Machina - 10 m 積木城市：City10Building 的 Inspector。
// 在場景裡點一棟工廠：「設為可進入」／「改回不能進入」，可進入的話每間房、每間夾層辦公室一個上鎖開關。
// 設定存在上層的 City10Region.enterable（重新生成也還在）；改完按「重新生成這棟」才會套用到網格。
using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace DivaExMachina.City10
{
    [CustomEditor(typeof(City10Building))]
    public class City10BuildingEditor : Editor
    {
        static readonly System.Collections.Generic.Dictionary<string, string> KIND = new System.Collections.Generic.Dictionary<string, string>
        {
            ["assembly"] = "組裝廠", ["hangar"] = "子機格納", ["bigbay"] = "大型格納庫", ["warehouse"] = "倉庫",
            ["machine"] = "機房", ["maint"] = "維修室", ["core"] = "樓梯核心",
        };
        bool showOffices;

        public override void OnInspectorGUI()
        {
            var cb = (City10Building)target;
            var r = cb.Region;
            EditorGUILayout.LabelField("建築", $"{cb.name}（{cb.id}，{cb.kind}）");
            if (r == null) { EditorGUILayout.HelpBox("不在 City10Region 底下。", MessageType.Warning); return; }
            if (cb.kind != "factory" || cb.rooms.Count == 0)
            {
                EditorGUILayout.HelpBox("目前只有工廠可以設成可進入（大廈內部還沒定義）。", MessageType.Info);
                return;
            }
            var ent = r.FindEnterable(cb.id);
            bool dirty = (ent != null) != cb.interiorBaked;
            EditorGUILayout.HelpBox(
                (ent != null ? "可進入。" : "不能進入（門全部關著，整棟方塊碰撞體）。") +
                $"房間 {cb.rooms.Count} 間、夾層辦公室 {cb.offices.Count} 間。" +
                (dirty || (ent != null && LockedChanged(cb, ent)) ? "\n設定改過了，按「重新生成這棟」才會套用。" : ""),
                dirty ? MessageType.Warning : MessageType.None);

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(ent == null ? "設為可進入" : "改回不能進入", GUILayout.Height(26)))
                {
                    Undo.RecordObject(r, "可進入的建築");
                    if (ent == null) r.enterable.Add(new City10Region.EnterableBuilding { id = cb.id });
                    else r.enterable.Remove(ent);
                    EditorUtility.SetDirty(r);
                    ent = r.FindEnterable(cb.id);
                }
                using (new EditorGUI.DisabledScope(r.kitJson == null || r.heightMap == null))
                    if (GUILayout.Button("重新生成這棟", GUILayout.Height(26)))
                    {
                        try { City10Baker.RegenerateBuilding(cb); }
                        catch (Exception e) { Debug.LogException(e); }
                        GUIUtility.ExitGUI();
                    }
            }
            if (ent == null) return;

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("房間（打勾 = 上鎖：門關著、內部不展開、整間實心）", EditorStyles.miniBoldLabel);
            for (int i = 0; i < cb.rooms.Count; i++)
            {
                string rid = cb.rooms[i];
                string k = i < cb.roomKinds.Count && KIND.TryGetValue(cb.roomKinds[i], out var kn) ? kn : "";
                Toggle(r, ent, rid, $"{rid.Substring(rid.IndexOf('/') + 1)}  {k}");
            }
            if (cb.offices.Count > 0)
            {
                showOffices = EditorGUILayout.Foldout(showOffices, $"夾層辦公室（{cb.offices.Count} 間，打勾 = 門關著）", true);
                if (showOffices)
                {
                    EditorGUI.indentLevel++;
                    foreach (var oid in cb.offices) Toggle(r, ent, oid, oid.Substring(oid.IndexOf('/') + 1));
                    EditorGUI.indentLevel--;
                }
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("全部解鎖")) Set(r, ent, () => ent.locked.Clear());
                if (GUILayout.Button("房間全鎖")) Set(r, ent, () => { foreach (var rid in cb.rooms) if (!ent.locked.Contains(rid)) ent.locked.Add(rid); });
            }
        }

        static bool LockedChanged(City10Building cb, City10Region.EnterableBuilding ent)
        {
            // 沒辦法從網格看出上一次用了哪份清單：只要有鎖住的房間還有網格子物件、或沒鎖的房間沒有子物件，就算改過
            foreach (var rid in cb.rooms)
            {
                bool has = cb.transform.Find($"Room_{rid}") != null;
                if (has == ent.locked.Contains(rid)) return true;
            }
            return false;
        }

        static void Toggle(City10Region r, City10Region.EnterableBuilding ent, string id, string label)
        {
            bool on = ent.locked.Contains(id);
            bool nv = EditorGUILayout.ToggleLeft(label, on);
            if (nv != on) Set(r, ent, () => { if (nv) ent.locked.Add(id); else ent.locked.Remove(id); });
        }

        static void Set(City10Region r, City10Region.EnterableBuilding ent, Action a)
        {
            Undo.RecordObject(r, "上鎖的房間");
            a();
            EditorUtility.SetDirty(r);
        }
    }
}
