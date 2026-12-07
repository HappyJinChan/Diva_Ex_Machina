// Diva Ex Machina - 10 m 積木：City10Placed 的烘焙（讀擺放檔 → 每個群組一個 KitBuilder → 沿用 City10Baker 的合併、切塊、碰撞體、道具實例化）。
// 擺放檔格式見 DEM_ExportPlacement.py。矩陣是 Blender 座標（Z 上），位置已經減掉原點 C。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace DivaExMachina.City10
{
    public static partial class City10Baker
    {
        public class PlacedGroup
        {
            public string Name;
            public double Ox, Oy;
            public readonly List<Piece> Pieces = new List<Piece>();
        }

        public class PlacedFile
        {
            public string Name = "Placed";
            public double Cx, Cy;
            public readonly List<PlacedGroup> Groups = new List<PlacedGroup>();
            public double[] Ring, Outline;                                                  // K ring／K outline：地標外圍環路中線、外輪廓（相對 C，x0, y0, x1, y1…）
            public int Count => Groups.Sum(g => g.Pieces.Count);
        }

        /// <summary>讀擺放檔。</summary>
        public static PlacedFile ReadPlacement(string text)
        {
            var f = new PlacedFile();
            var ovs = new Dictionary<string, Dictionary<string, string>>();
            PlacedGroup g = null;
            var ci = CultureInfo.InvariantCulture;
            int ln = 0;
            foreach (var raw in text.Split('\n'))
            {
                ln++;
                var line = raw.TrimEnd('\r');
                if (line.Length < 2 || line[0] == '#') continue;
                var t = line.Split(' ');
                switch (t[0])
                {
                    case "N": f.Name = t[1]; break;
                    case "K":
                        var vals = t.Skip(2).Select(v => double.Parse(v, ci)).ToArray();
                        if (t[1] == "ring") f.Ring = vals;
                        else if (t[1] == "outline") f.Outline = vals;
                        break;
                    case "C": f.Cx = double.Parse(t[1], ci); f.Cy = double.Parse(t[2], ci); break;
                    case "O":
                        var d = new Dictionary<string, string>();
                        foreach (var kv in t[2].Split(','))
                        {
                            int e = kv.IndexOf('=');
                            d[kv.Substring(0, e)] = kv.Substring(e + 1);
                        }
                        ovs[t[1]] = d;
                        break;
                    case "G":
                        g = new PlacedGroup { Name = t[1], Ox = double.Parse(t[2], ci), Oy = double.Parse(t[3], ci) };
                        f.Groups.Add(g);
                        break;
                    case "P":
                        if (g == null || t.Length != 15) throw new Exception($"擺放檔第 {ln} 行格式不對");
                        var m = new double[12];
                        for (int i = 0; i < 12; i++) m[i] = double.Parse(t[3 + i], ci);
                        var p = new Piece
                        {
                            Mesh = t[1],
                            Lx = m[3], Ly = m[7], Lz = m[11],
                            // Piece.Basis：Basis[c * 3 + r] = 第 r 列第 c 行（含縮放），Sx = Sy = Sz = 1
                            Basis = new[] { m[0], m[4], m[8], m[1], m[5], m[9], m[2], m[6], m[10] },
                            Override = t[2] == "-" ? null : ovs[t[2]],
                        };
                        g.Pieces.Add(p);
                        break;
                }
            }
            return f;
        }

        /// <summary>只讀擺放檔的 K 行（地標環路、外輪廓），不建積木清單。</summary>
        public static PlacedFile ReadPlacementMeta(string text)
        {
            var f = new PlacedFile();
            var ci = CultureInfo.InvariantCulture;
            foreach (var raw in text.Split('\n'))
            {
                if (raw.Length < 2 || raw[0] != 'K') continue;
                var t = raw.TrimEnd('\r').Split(' ');
                var vals = t.Skip(2).Select(v => double.Parse(v, ci)).ToArray();
                if (t[1] == "ring") f.Ring = vals;
                else if (t[1] == "outline") f.Outline = vals;
            }
            return f;
        }

        public static string PlacedRootName(City10Placed pl) { return "Baked_" + (pl.placement != null ? Path.GetFileNameWithoutExtension(pl.placement.name) : pl.name); }
        public static string PlacedDir(City10Placed pl) { return $"{BakedDir}/Placed/{SafeName(PlacedRootName(pl))}"; }
        public static Transform FindPlacedRoot(City10Placed pl) { return pl.transform.Find(PlacedRootName(pl)); }

        public static void ClearPlaced(City10Placed pl)
        {
            var old = FindPlacedRoot(pl);
            if (old != null) UnityEngine.Object.DestroyImmediate(old.gameObject);
            string dir = PlacedDir(pl);
            if (AssetDatabase.IsValidFolder(dir)) AssetDatabase.DeleteAsset(dir);
        }

        static string GroupKind(string name)
        {
            if (name.Contains("Elevator")) return "landmark";
            if (name.Contains("/")) return "roof";
            return "base";
        }

        public static void BakePlaced(City10Placed pl)
        {
            if (pl.kitJson == null) throw new Exception("還沒指定 DEM_Kit.json");
            if (pl.placement == null) throw new Exception("還沒指定擺放檔（.place.txt）");
            var sw = Stopwatch.StartNew();
            var kit = LoadKit(pl.kitJson);
            var file = ReadPlacement(pl.placement.text);
            var missing = file.Groups.SelectMany(g => g.Pieces).Select(p => p.Mesh).Distinct().Where(n => !kit.Has(n)).ToList();
            if (missing.Count > 0)
                throw new Exception($"積木庫（v{kit.Version}）裡沒有這些網格，請換成新匯出的 DEM_Kit.json：{string.Join("、", missing.Take(10))}");
            double tRead = sw.Elapsed.TotalSeconds;

            var old = FindPlacedRoot(pl);
            int keepIdx = old != null ? old.GetSiblingIndex() : -1;
            Vector3 keepPos = old != null ? old.localPosition : Vector3.zero;                // 重新烘焙時保留 Baked_xxx 被移動過的位置
            Quaternion keepRot = old != null ? old.localRotation : Quaternion.identity;
            ClearPlaced(pl);
            string dir = PlacedDir(pl);
            EnsureFolder(dir);
            var root = new GameObject(PlacedRootName(pl));
            root.transform.SetParent(pl.transform, false);
            if (keepIdx >= 0) root.transform.SetSiblingIndex(keepIdx);
            root.transform.localPosition = keepPos;
            root.transform.localRotation = keepRot;
            var parents = new Dictionary<string, Transform>();
            Transform Parent(string kind)
            {
                if (!parents.TryGetValue(kind, out var t))
                {
                    t = new GameObject(kind == "base" ? "Base" : kind == "roof" ? "RoofBuildings" : "Landmark").transform;
                    t.SetParent(root.transform, false);
                    parents[kind] = t;
                }
                return t;
            }

            var em = new Emitter { Kit = kit, Dir = dir, Biome = pl.biome };
            var per = new Dictionary<string, (int groups, int pieces, int verts, int tris, int props)>();
            var groups = file.Groups.Where(g =>
            {
                string k = GroupKind(g.Name);
                if (k == "base" && !pl.baseBody) return false;
                if (k == "roof" && !pl.roofBuildings) return false;
                if (k == "landmark" && !pl.landmark) return false;
                return string.IsNullOrEmpty(pl.groupFilter) || g.Name.Contains(pl.groupFilter);
            }).ToList();
            try
            {
                AssetDatabase.StartAssetEditing();
                for (int i = 0; i < groups.Count; i++)
                {
                    var g = groups[i];
                    if (EditorUtility.DisplayCancelableProgressBar("DEM City10", $"{g.Name}（{i + 1} / {groups.Count}，{g.Pieces.Count:N0} 件）", (float)i / groups.Count))
                        throw new OperationCanceledException();
                    string kind = GroupKind(g.Name);
                    string shortName = g.Name.Contains("/") ? g.Name.Substring(g.Name.LastIndexOf('/') + 1) : g.Name;
                    var b = new KitBuilder(shortName, g.Ox, g.Oy, kit);
                    b.Pieces.AddRange(g.Pieces);
                    var s0 = (em.St.Pieces, em.St.Verts, em.St.Tris, em.St.Props);
                    em.Emit(shortName, SafeName(shortName), b, g.Ox, g.Oy, null, Parent(kind),
                            new Vector3((float)g.Ox, 0, (float)g.Oy), pl.meshColliders);
                    per.TryGetValue(kind, out var a);
                    per[kind] = (a.groups + 1, a.pieces + em.St.Pieces - s0.Item1, a.verts + em.St.Verts - s0.Item2,
                                 a.tris + em.St.Tris - s0.Item3, a.props + em.St.Props - s0.Item4);
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
                EditorUtility.ClearProgressBar();
            }
            AssetDatabase.SaveAssets();
            PrefabUtility.SaveAsPrefabAssetAndConnect(root, $"{dir}/{PlacedRootName(pl)}.prefab", InteractionMode.AutomatedAction);

            int renderers = root.GetComponentsInChildren<MeshRenderer>().Length;
            int subs = root.GetComponentsInChildren<MeshFilter>().Sum(m => m.sharedMesh != null ? m.sharedMesh.subMeshCount : 0);
            long bytes = 0;
            foreach (var fp in Directory.GetFiles(dir)) if (!fp.EndsWith(".meta")) bytes += new FileInfo(fp).Length;
            var lines = per.OrderBy(k => k.Key).Select(kv =>
                $"  {(kv.Key == "base" ? "基底本體" : kv.Key == "roof" ? "屋頂建築" : "地標")}：{kv.Value.groups} 個群組，積木 {kv.Value.pieces:N0} 件 → 頂點 {kv.Value.verts:N0}、三角面 {kv.Value.tris:N0}；道具 {kv.Value.props:N0} 件");
            Debug.Log($"[City10] {file.Name}：{groups.Count} 個群組，積木 {em.St.Pieces:N0} 件 → 頂點 {em.St.Verts:N0}、三角面 {em.St.Tris:N0}；" +
                      $"MeshRenderer {renderers} 個（子網格 {subs}，約等於不合批時的繪製呼叫）；碰撞體 {em.NCol}；資產 {bytes / 1048576.0:0.0} MB；" +
                      $"讀檔 {tRead:0.0} 秒，全部 {sw.Elapsed.TotalSeconds:0.0} 秒 → {dir}\n" + string.Join("\n", lines));
        }
    }
}
