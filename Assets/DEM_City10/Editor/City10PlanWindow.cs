// Diva Ex Machina - 10 m 積木城市：選地形範圍 → 城市規劃圖 → 生成（2026-11-22）。
// 選單 Tools/Diva Ex Machina/City10/城市規劃（選地形範圍）。
//   1. 選範圍：填左上角、右下角兩塊 Tile 再按「確定範圍」（改數字時不會做任何運算）（Heightmap → Terrain 匯入的 Tile_x_z，x 往東、z 往北），或在場景裡選兩塊按「用選取的兩塊 Tile」。
//   2. 產生規劃圖：在範圍裡每 10 m 取一次地形高度（連被 TerrainStreamer 關掉的 Tile 也讀得到），加上場景裡的貝努鳥號航線，
//      用 CityPlan（city_plan.py 的 C# 版）排街道和建築，存成 Data/Plans/<名稱>_height.png、_roads.png、_preview.png。
//   3. 生成城市：City10Region 的位置自動放在範圍的西南角（就是左下那塊 Tile 的原點），高度圖、範圍自動填好，然後生成；
//      最後用規劃圖的路面做 3D 道路（City10RoadBaker / CityRoads，放在 City10Region 底下的 CityRoads）。
//      所以不用再手動移動城市：Tile 的座標一給，建築就跟地形對齊。
//      地形高度一律取「扣掉地面起伏」的高度（City10GrassTool.BaseHeight）。生成城市、只重做道路之後，
//      自動照新的建築、道路更新起伏（旁邊變平，剛好是建築、道路照的高度），再重填那些地形的草（2026-12-02）。
//   範圍框：City10PlanArea（GameObject/Diva Ex Machina/城市範圍框，或視窗裡的「新增範圍框」），在 Scene 拖點調整，放進「範圍框」清單。
//   地標（軌道電梯／玫瑰圖基底）：場景裡的 City10Placed 勾 Reserve In Plan，放到想要的位置（可以旋轉），
//      規劃時外圍環路以內不蓋城市建築、城市街道接到它的環路；生成城市後它自動貼齊地形（還沒烘焙就烘焙）。
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace DivaExMachina.City10
{
    public class City10PlanWindow : EditorWindow
    {
        [SerializeField] Transform terrainRoot;
        [SerializeField] Vector2Int topLeft = new Vector2Int(0, 7);
        [SerializeField] Vector2Int bottomRight = new Vector2Int(12, 0);
        [SerializeField] int seed = 7;
        [SerializeField] ShipRouteGraph route;
        [SerializeField] bool useMaxGround;
        [SerializeField] float maxGround = 100f;
        [SerializeField] City10Region region;
        [SerializeField] List<City10PlanArea> areas = new List<City10PlanArea>();
        SerializedObject so;
        [SerializeField] string planName = "";
        [SerializeField] Texture2D preview;
        // 按「確定範圍」時才算一次，之後畫介面只讀這些（改數字不會觸發任何運算）
        [SerializeField] bool rangeOk;
        [SerializeField] Vector2Int appliedTL = new Vector2Int(int.MinValue, 0), appliedBR;
        [SerializeField] Vector3 rSw;
        [SerializeField] float rTile;
        [SerializeField] int rNx, rNy;
        [SerializeField] string rErr;
        Dictionary<Vector2Int, Terrain> tileCache;
        Vector2 scroll;

        const string PlanDir = City10Baker.Root + "/Data/Plans";
        static readonly Regex TileName = new Regex(@"^Tile_(-?\d+)_(-?\d+)$");

        [MenuItem("Tools/Diva Ex Machina/City10/城市規劃（選地形範圍）")]
        static void Open() { GetWindow<City10PlanWindow>("城市規劃"); }

        List<string> placedNames;
        void RefreshPlaced()
        {
            placedNames = FindObjectsByType<City10Placed>(FindObjectsSortMode.None).Where(p => p.reserveInPlan && p.placement != null).Select(p => p.name).ToList();
        }
        void OnFocus() { RefreshPlaced(); }

        void OnEnable()
        {
            if (terrainRoot == null)
            {
                var go = GameObject.Find("Heightmap Terrain");
                if (go != null) terrainRoot = go.transform;
            }
            if (route == null) route = FindFirstObjectByType<ShipRouteGraph>();
        }

        // ---------------------------------------------------------------- 範圍

        Dictionary<Vector2Int, Terrain> Tiles(bool rescan = false)
        {
            if (tileCache != null && !rescan) return tileCache;
            var d = tileCache = new Dictionary<Vector2Int, Terrain>();
            if (terrainRoot == null) return d;
            foreach (var t in terrainRoot.GetComponentsInChildren<Terrain>(true))
            {
                var m = TileName.Match(t.name);
                if (m.Success) d[new Vector2Int(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value))] = t;
            }
            return d;
        }

        int X0 => Mathf.Min(topLeft.x, bottomRight.x);
        int X1 => Mathf.Max(topLeft.x, bottomRight.x);
        int Z0 => Mathf.Min(topLeft.y, bottomRight.y);
        int Z1 => Mathf.Max(topLeft.y, bottomRight.y);
        string AutoName => $"Plan_{X0}_{Z0}_{X1}_{Z1}_s{seed}";
        string Name => string.IsNullOrWhiteSpace(planName) ? AutoName : planName.Trim();

        bool Range(Dictionary<Vector2Int, Terrain> tiles, out Vector3 sw, out float tileSize, out int nx, out int ny, out string err)
        {
            sw = Vector3.zero; tileSize = 0; nx = ny = 0; err = null;
            if ((long)(X1 - X0 + 1) * (Z1 - Z0 + 1) > 64 * 64)
            {
                err = $"範圍 {X1 - X0 + 1} × {Z1 - Z0 + 1} 塊太大了。要填的是 Tile 的編號（名字是 Tile_18_5 就填 18、5），不是座標（18000、5000）";
                return false;
            }
            if (!tiles.TryGetValue(new Vector2Int(X0, Z0), out var t0)) { err = $"找不到 Tile_{X0}_{Z0}（範圍的西南角）"; return false; }
            tileSize = t0.terrainData.size.x;
            sw = t0.transform.position;
            nx = Mathf.RoundToInt((X1 - X0 + 1) * tileSize / 10f);
            ny = Mathf.RoundToInt((Z1 - Z0 + 1) * tileSize / 10f);
            int missing = 0;
            for (int x = X0; x <= X1; x++) for (int z = Z0; z <= Z1; z++) if (!tiles.ContainsKey(new Vector2Int(x, z))) missing++;
            if (missing > 0) err = $"範圍裡有 {missing} 塊 Tile 不存在（那裡當成沒有地形，不蓋）";
            return true;
        }

        // ---------------------------------------------------------------- 介面

        void OnGUI()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.LabelField("地形範圍", EditorStyles.boldLabel);
            terrainRoot = (Transform)EditorGUILayout.ObjectField(new GUIContent("Terrain Root", "Heightmap → Terrain 匯入的根物件（底下是 Tile_x_z）"), terrainRoot, typeof(Transform), true);
            EditorGUILayout.HelpBox("填 Tile 的編號，不是座標：Tile_18_5 就填 x 18、z 5。也可以在 Hierarchy 選兩塊 Tile 再按下面的按鈕。", MessageType.None);
            topLeft = EditorGUILayout.Vector2IntField(new GUIContent("左上角 Tile 編號 (x, z)", "x 往東、z 往北。左上 = 西北角那一塊"), topLeft);
            bottomRight = EditorGUILayout.Vector2IntField(new GUIContent("右下角 Tile 編號 (x, z)", "東南角那一塊"), bottomRight);
            if (GUILayout.Button("用選取的兩塊 Tile（在場景或 Hierarchy 裡選兩塊）"))
            {
                var picked = Selection.gameObjects.Select(g => TileName.Match(g.name)).Where(m => m.Success)
                    .Select(m => new Vector2Int(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value))).ToList();
                if (picked.Count >= 2)
                {
                    topLeft = new Vector2Int(picked.Min(p => p.x), picked.Max(p => p.y));
                    bottomRight = new Vector2Int(picked.Max(p => p.x), picked.Min(p => p.y));
                }
                else ShowNotification(new GUIContent("要選兩塊名字是 Tile_x_z 的地形"));
            }
            if (GUILayout.Button("確定範圍", GUILayout.Height(24)))
            {
                appliedTL = topLeft; appliedBR = bottomRight;
                rangeOk = Range(Tiles(true), out rSw, out rTile, out rNx, out rNy, out rErr);
            }
            bool applied = appliedTL.x != int.MinValue;
            bool changed = applied && (appliedTL != topLeft || appliedBR != bottomRight);
            bool ok = applied && rangeOk && !changed;
            if (!applied) EditorGUILayout.HelpBox("填好兩塊 Tile 之後按「確定範圍」。", MessageType.None);
            else if (changed) EditorGUILayout.HelpBox("範圍改了，按「確定範圍」才會套用。", MessageType.Warning);
            else if (rangeOk)
                EditorGUILayout.HelpBox($"範圍：Tile x {X0}～{X1}、z {Z0}～{Z1}（{X1 - X0 + 1} × {Z1 - Z0 + 1} 塊，每塊 {rTile:0} m）\n" +
                                        $"= {rNx * 10 / 1000f:0.#} × {rNy * 10 / 1000f:0.#} km，高度圖 {rNx} × {rNy} 格\n" +
                                        $"西南角（City10Region 會放在這裡）：({rSw.x:0}, {rSw.z:0})" + (rErr != null ? "\n⚠ " + rErr : ""),
                                        rErr != null ? MessageType.Warning : MessageType.Info);
            else EditorGUILayout.HelpBox(rErr ?? "還沒指定 Terrain Root", MessageType.Error);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("規劃", EditorStyles.boldLabel);
            seed = EditorGUILayout.DelayedIntField("種子", seed);
            route = (ShipRouteGraph)EditorGUILayout.ObjectField(new GUIContent("貝努鳥號航線", "沿航線兩側各 250 m 是走廊（不蓋），1.8 km 內街道順著航線走。空著 = 整片方格街道"), route, typeof(ShipRouteGraph), true);
            useMaxGround = EditorGUILayout.Toggle(new GUIContent("限制地面高度", "只在地形低於這個高度的地方蓋（例如只蓋河谷、不蓋台地）"), useMaxGround);
            using (new EditorGUI.DisabledScope(!useMaxGround))
                maxGround = EditorGUILayout.DelayedFloatField("  地面高度上限 (m)", maxGround);
            planName = EditorGUILayout.DelayedTextField(new GUIContent("名稱", "空著 = " + AutoName), planName);
            if (so == null || so.targetObject != this) so = new SerializedObject(this);
            so.Update();
            EditorGUILayout.PropertyField(so.FindProperty("areas"), new GUIContent("範圍框", "City10PlanArea。有「蓋建築」的框就只在框裡蓋；「不要蓋」的框挖掉。空著 = 整個範圍"), true);
            so.ApplyModifiedProperties();
            if (GUILayout.Button("新增範圍框（放在範圍中央，四角內縮 1 km）") && ok)
            {
                var go = new GameObject("City10PlanArea");
                Undo.RegisterCreatedObjectUndo(go, "城市範圍框");
                float w = rNx * 10f, h = rNy * 10f;
                go.transform.position = new Vector3(rSw.x + w / 2, rSw.y, rSw.z + h / 2);
                var a = go.AddComponent<City10PlanArea>();
                float ix = Mathf.Max(100, w / 2 - 1000), iz = Mathf.Max(100, h / 2 - 1000);
                a.points = new List<Vector3> { new Vector3(-ix, 0, -iz), new Vector3(ix, 0, -iz), new Vector3(ix, 0, iz), new Vector3(-ix, 0, iz) };
                areas.Add(a);
                Selection.activeGameObject = go;
            }
            if (placedNames == null) RefreshPlaced();
            EditorGUILayout.HelpBox(placedNames.Count == 0 ? "場景裡沒有要留地的地標（City10Placed 勾「Reserve In Plan」就會在規劃時留地、接路）。"
                : "會留地的地標：" + string.Join("、", placedNames) + "（位置 = 烘焙出來的 Baked_xxx 的位置；範圍外的不算）", MessageType.None);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("城市", EditorStyles.boldLabel);
            region = (City10Region)EditorGUILayout.ObjectField(new GUIContent("City10Region", "空著 = 新建一個（積木庫、地域從場景裡現有的 City10Region 複製）"), region, typeof(City10Region), true);

            EditorGUILayout.Space();
            using (new EditorGUI.DisabledScope(!ok))
            {
                if (GUILayout.Button("1. 產生規劃圖", GUILayout.Height(28))) Safe(() => MakePlan(Tiles()));
                if (GUILayout.Button("2. 生成城市（City10Region 對齊範圍的西南角，填好高度圖後生成）", GUILayout.Height(28))) Safe(() => Generate(Tiles(), true));
                if (GUILayout.Button("只對齊位置、換高度圖（不生成）")) Safe(() => Generate(Tiles(), false));
                if (GUILayout.Button("只重做 3D 道路（城市、地標不動）")) Safe(() => RoadsOnly(Tiles()));
            }
            if (preview != null)
            {
                EditorGUILayout.Space();
                float w = position.width - 20, h = w * preview.height / preview.width;
                var rc = GUILayoutUtility.GetRect(w, h);
                EditorGUI.DrawPreviewTexture(rc, preview, null, ScaleMode.ScaleToFit);
                EditorGUILayout.LabelField("灰：走廊（綠）旁的路；橘：工廠；藍：大廈；灰白：低矮；黃：聚落；紅：地標大廈", EditorStyles.miniLabel);
            }
            EditorGUILayout.EndScrollView();
        }

        void Safe(Action a)
        {
            try { a(); }
            catch (OperationCanceledException) { Debug.LogWarning("[City10] 取消了"); }
            catch (Exception e) { Debug.LogException(e); }
            finally { EditorUtility.ClearProgressBar(); }
            GUIUtility.ExitGUI();
        }

        // ---------------------------------------------------------------- 1. 規劃圖

        void MakePlan(Dictionary<Vector2Int, Terrain> tiles)
        {
            Range(tiles, out var sw, out var tileSize, out int nx, out int ny, out _);
            var T = new float[nx * ny];
            for (int y = 0; y < ny; y++)
            {
                if ((y & 31) == 0 && EditorUtility.DisplayCancelableProgressBar("城市規劃", $"取樣地形 {y} / {ny}", (float)y / ny))
                    throw new OperationCanceledException();
                for (int x = 0; x < nx; x++)
                {
                    float wx = sw.x + x * 10 + 5, wz = sw.z + y * 10 + 5;
                    int tx = X0 + Mathf.FloorToInt((wx - sw.x) / tileSize), tz = Z0 + Mathf.FloorToInt((wz - sw.z) / tileSize);
                    if (!tiles.TryGetValue(new Vector2Int(tx, tz), out var t) || t.terrainData == null) { T[y * nx + x] = float.NaN; continue; }
                    T[y * nx + x] = City10GrassTool.BaseHeight(t, wx, wz);
                }
            }
            var segs = new List<(double, double, double, double)>();
            if (route != null)
                foreach (var a in route.Nodes)
                    foreach (var b in a.next)
                        if (b != null)
                            segs.Add(((a.Position.x - sw.x) / 10.0, (a.Position.z - sw.z) / 10.0, (b.Position.x - sw.x) / 10.0, (b.Position.z - sw.z) / 10.0));
            // 範圍框
            bool[] allow = null;
            var inc = areas.Where(a => a != null && a.points.Count >= 3 && a.mode == City10PlanArea.AreaMode.蓋建築).Select(a => a.WorldXZ()).ToList();
            var exc = areas.Where(a => a != null && a.points.Count >= 3 && a.mode == City10PlanArea.AreaMode.不要蓋).Select(a => a.WorldXZ()).ToList();
            if (inc.Count > 0 || exc.Count > 0)
            {
                allow = new bool[nx * ny];
                var probe = areas.FirstOrDefault(a => a != null);
                for (int y = 0; y < ny; y++)
                    for (int x = 0; x < nx; x++)
                    {
                        float wx = sw.x + x * 10 + 5, wz = sw.z + y * 10 + 5;
                        bool ok_ = inc.Count == 0 || inc.Any(w => probe.Contains(wx, wz, w));
                        if (ok_ && exc.Any(w => probe.Contains(wx, wz, w))) ok_ = false;
                        allow[y * nx + x] = ok_;
                    }
            }
            // 地標保留地（場景裡勾了 Reserve In Plan 的 City10Placed）
            var reserves = new List<(double[] ring, double margin)>();
            var reservedNames = new List<string>();
            foreach (var pl in FindObjectsByType<City10Placed>(FindObjectsSortMode.None))
            {
                if (!pl.reserveInPlan || pl.placement == null) continue;
                var meta = City10Baker.ReadPlacementMeta(pl.placement.text);
                if (meta.Ring == null) { Debug.LogWarning($"[City10] {pl.name} 的擺放檔沒有 K ring（外圍環路），用 DEM_ExportPlacement.py --rose 重新匯出"); continue; }
                var root = City10Baker.FindPlacedRoot(pl);                                     // 烘焙出來的 Baked_xxx 被單獨移動過的話，以它為準
                var tf = root != null ? root : pl.transform;
                var cells = new double[meta.Ring.Length];
                bool overlaps = false;
                for (int k = 0; k < meta.Ring.Length / 2; k++)
                {
                    var wp = tf.TransformPoint(new Vector3((float)meta.Ring[2 * k], 0, (float)meta.Ring[2 * k + 1]));   // Blender (x, y) → Unity (x, z)
                    cells[2 * k] = (wp.x - sw.x) / 10.0;
                    cells[2 * k + 1] = (wp.z - sw.z) / 10.0;
                    if (cells[2 * k] > -50 && cells[2 * k] < nx + 50 && cells[2 * k + 1] > -50 && cells[2 * k + 1] < ny + 50) overlaps = true;
                }
                if (!overlaps)
                {
                    Debug.LogWarning($"[City10] 地標 {pl.name} 的中心在 ({tf.position.x:0}, {tf.position.z:0})，不在範圍 ({sw.x:0}, {sw.z:0})～({sw.x + nx * 10:0}, {sw.z + ny * 10:0}) 裡，沒有留地");
                    continue;
                }
                reserves.Add((cells, pl.clearMargin / 10.0));
                reservedNames.Add(pl.name);
            }
            EditorUtility.DisplayProgressBar("城市規劃", "排街道和建築…", 0.9f);
            var sw2 = System.Diagnostics.Stopwatch.StartNew();
            var res = CityPlan.Plan(nx, ny, T, segs, seed, Mathf.RoundToInt(sw.x / 10f), Mathf.RoundToInt(sw.z / 10f),
                                    useMaxGround ? maxGround : float.NaN, allow, reserves);

            Directory.CreateDirectory(PlanDir);
            var hPx = new Color32[nx * ny];
            var rPx = new Color32[nx * ny];
            var pPx = new Color32[nx * ny];
            var cPx = new Color32[nx * ny];
            var col = new Dictionary<int, Color32>
            {
                { 1, new Color32(196, 120, 60, 255) }, { 2, new Color32(90, 150, 210, 255) }, { 3, new Color32(150, 150, 140, 255) },
                { 4, new Color32(210, 190, 90, 255) }, { 5, new Color32(230, 70, 70, 255) },
            };
            int inside = 0, built = 0;
            for (int i = 0; i < nx * ny; i++)
            {
                byte v = res.Height[i];
                hPx[i] = new Color32(v, v, v, 255);
                byte r = res.Roads[i] ? (byte)255 : (byte)0;
                rPx[i] = new Color32(r, r, r, 255);
                Color32 c = new Color32(28, 32, 40, 255);
                if (res.Inside[i]) { c = new Color32(52, 58, 70, 255); inside++; }
                if (res.Clear[i]) c = new Color32(70, 40, 80, 255);
                if (res.Corridor[i]) c = new Color32(40, 70, 52, 255);
                if (res.Roads[i]) c = new Color32(120, 126, 138, 255);                          // 路畫在走廊上面（垂直街會穿過走廊）
                if (res.Roads[i] && res.Clear[i]) c = new Color32(200, 200, 210, 255);
                if (res.Kind[i] != 0)
                {
                    built++;
                    var k = col[res.Kind[i]];
                    float sh = Mathf.Clamp(0.55f + 0.45f * v / 160f, 0.4f, 1f);
                    c = new Color32((byte)(k.r * sh), (byte)(k.g * sh), (byte)(k.b * sh), 255);
                }
                pPx[i] = c;
                byte cl = res.Clear[i] ? (byte)255 : (byte)0;
                cPx[i] = new Color32(cl, cl, cl, 255);
            }
            Save($"{PlanDir}/{Name}_height.png", nx, ny, hPx);
            Save($"{PlanDir}/{Name}_roads.png", nx, ny, rPx);
            Save($"{PlanDir}/{Name}_preview.png", nx, ny, pPx);
            Save($"{PlanDir}/{Name}_clear.png", nx, ny, cPx);                                   // 地標保留地（3D 道路接基底用）
            File.WriteAllText($"{PlanDir}/{Name}_net.txt", res.Net.Save());                     // 街道網（向量，3D 道路用）
            File.WriteAllText($"{PlanDir}/{Name}_plan.json",
                $"{{\"tiles\": [{X0}, {Z0}, {X1}, {Z1}], \"tileSize\": {tileSize}, \"southWest\": [{sw.x}, {sw.z}], \"cells\": [{nx}, {ny}], " +
                $"\"seed\": {seed}, \"maxGround\": {(useMaxGround ? maxGround.ToString(System.Globalization.CultureInfo.InvariantCulture) : "null")}, \"routeSegments\": {segs.Count}}}");
            AssetDatabase.Refresh();
            foreach (var p in new[] { "_height", "_roads", "_preview", "_clear" })
            {
                var imp = AssetImporter.GetAtPath($"{PlanDir}/{Name}{p}.png") as TextureImporter;
                if (imp == null) continue;
                imp.sRGBTexture = p == "_preview";
                imp.mipmapEnabled = false;
                imp.filterMode = FilterMode.Point;
                imp.textureCompression = TextureImporterCompression.Uncompressed;
                imp.npotScale = TextureImporterNPOTScale.None;
                imp.maxTextureSize = 8192;
                imp.SaveAndReimport();
            }
            preview = AssetDatabase.LoadAssetAtPath<Texture2D>($"{PlanDir}/{Name}_preview.png");
            Debug.Log($"[City10] 規劃圖 {Name}：{nx} × {ny} 格（{nx / 100f:0.#} × {ny / 100f:0.#} km），可蓋 {inside * 100f / (nx * ny):0}%，" +
                      $"建築 {res.Buildings} 塊地（{built * 100f / Mathf.Max(1, inside):0}% 的可蓋範圍），航線 {segs.Count} 段，街道網 {res.NetStats.Parts} 段（路口 {res.NetStats.Junctions}、接上的 T 字路口 {res.NetStats.Snapped}、拿掉重疊 {res.NetStats.Dedup}、拿掉死路 {res.NetStats.Pruned}、斷崖坡道 {res.NetStats.Ramps}（跨過路口 {res.NetStats.Crossed}、會斷路不蓋 {res.NetStats.Blocked}）），範圍框 {inc.Count} 個（挖掉 {exc.Count} 個），留地的地標 {(reservedNames.Count == 0 ? "無" : string.Join("、", reservedNames))}；{sw2.Elapsed.TotalSeconds:0.0} 秒 → {PlanDir}");
        }

        static void Save(string path, int nx, int ny, Color32[] px)
        {
            var t = new Texture2D(nx, ny, TextureFormat.RGBA32, false, true);
            t.SetPixels32(px);                                                            // 由下往上：第 0 列是南
            File.WriteAllBytes(path, t.EncodeToPNG());
            DestroyImmediate(t);
        }

        // ---------------------------------------------------------------- 2. 生成

        void Generate(Dictionary<Vector2Int, Terrain> tiles, bool generate)
        {
            Range(tiles, out var sw, out var tileSize, out int nx, out int ny, out _);
            var hm = AssetDatabase.LoadAssetAtPath<Texture2D>($"{PlanDir}/{Name}_height.png");
            if (hm == null) throw new Exception("先按「1. 產生規劃圖」");
            var size = City10Baker.PngSize(hm);
            if (size.x != nx || size.y != ny) throw new Exception($"高度圖 {size.x} × {size.y} 跟範圍 {nx} × {ny} 對不上，請重新產生規劃圖");
            if (region == null)
            {
                var src = FindObjectsByType<City10Region>(FindObjectsSortMode.None).FirstOrDefault();
                var go = new GameObject("City10_" + Name);
                Undo.RegisterCreatedObjectUndo(go, "城市規劃");
                region = go.AddComponent<City10Region>();
                region.kitJson = src != null ? src.kitJson : AssetDatabase.LoadAssetAtPath<TextAsset>(City10Baker.Root + "/Data/DEM_Kit.json");
                if (src != null)
                {
                    region.biome = src.biome;
                    region.colliders = src.colliders;
                    region.snapToTerrain = src.snapToTerrain;
                    region.snapLift = src.snapLift;
                    if (src.transform.parent != null) go.transform.SetParent(src.transform.parent, true);
                }
            }
            Undo.RecordObject(region, "城市規劃");
            Undo.RecordObject(region.transform, "城市規劃");
            region.transform.rotation = Quaternion.identity;
            region.transform.position = new Vector3(sw.x, sw.y, sw.z);                        // 範圍的西南角 = 左下那塊 Tile 的原點
            region.heightMap = hm;
            region.seed = seed;
            region.regionMin = Vector2Int.zero;
            region.regionSize = new Vector2Int(nx, ny);
            EditorUtility.SetDirty(region);
            Selection.activeGameObject = region.gameObject;
            Debug.Log($"[City10] {region.name} 放在 ({sw.x:0}, {sw.y:0}, {sw.z:0})，高度圖 {hm.name}，範圍 {nx} × {ny} 格");
            if (!generate) return;
            City10Baker.Generate(region);
            var landmarks = new List<Vector3>();
            foreach (var pl in FindObjectsByType<City10Placed>(FindObjectsSortMode.None))           // 留地的地標：高度貼齊地形，還沒烘焙的烘焙
            {
                if (!pl.reserveInPlan || pl.placement == null) continue;
                var root = City10Baker.FindPlacedRoot(pl);
                var tf = root != null ? root : pl.transform;
                var p = tf.position;
                if (p.x < sw.x || p.z < sw.z || p.x > sw.x + nx * 10 || p.z > sw.z + ny * 10) continue;
                var t = City10Baker.TerrainAt(p);                                                     // 包含被 TerrainStreamer 關掉的地形
                if (t != null)
                {
                    Undo.RecordObject(tf, "地標貼齊地形");
                    tf.position = new Vector3(p.x, City10GrassTool.BaseHeight(t, p.x, p.z), p.z);
                }
                if (City10Baker.FindPlacedRoot(pl) == null) City10Baker.BakePlaced(pl);
                var root2 = City10Baker.FindPlacedRoot(pl);
                landmarks.Add(root2 != null ? root2.position : tf.position);
                Debug.Log($"[City10] 地標 {pl.name} 放在 {tf.position}");
            }
            City10Baker.BakeRoads(region, PlanDir, Name, TerrainSampler(tiles, sw, tileSize), landmarks);
            AfterBake(sw, nx, ny);
        }

        // 建築、道路都照扣掉起伏的地面放好了 → 照新的建築、道路更新起伏（旁邊變平），再重填這些地形的草
        static void AfterBake(Vector3 sw, int nx, int ny)
        {
            var tiles = City10GrassTool.TerrainsOverlapping(new Rect(sw.x, sw.z, nx * 10f, ny * 10f), 50f);
            string bumps = City10GrassTool.RefreshBumps(tiles, false);
            string grass = City10GrassTool.RefillGrass(tiles);
            Debug.Log("[City10] " + bumps + "；草：" + grass + "。記得重新烘焙 NavMesh、存場景。");
        }

        /// <summary>只重做 3D 道路（City10Region 要已經對齊這個範圍）。</summary>
        void RoadsOnly(Dictionary<Vector2Int, Terrain> tiles)
        {
            Range(tiles, out var sw, out var tileSize, out int nx, out int ny, out _);
            if (region == null) throw new Exception("先指定 City10Region（或按「2. 生成城市」）");
            if ((region.transform.position - sw).sqrMagnitude > 1f)
                throw new Exception($"{region.name} 的位置 {region.transform.position} 不在這個範圍的西南角 {sw}，先按「只對齊位置、換高度圖」或「2. 生成城市」");
            var landmarks = new List<Vector3>();
            foreach (var pl in FindObjectsByType<City10Placed>(FindObjectsSortMode.None))
            {
                if (!pl.reserveInPlan || pl.placement == null) continue;
                var root = City10Baker.FindPlacedRoot(pl);
                landmarks.Add(root != null ? root.position : pl.transform.position);
            }
            City10Baker.BakeRoads(region, PlanDir, Name, TerrainSampler(tiles, sw, tileSize), landmarks);
            AfterBake(sw, nx, ny);
        }

        Func<float, float, float> TerrainSampler(Dictionary<Vector2Int, Terrain> tiles, Vector3 sw, float tileSize)
        {
            int x0 = X0, z0 = Z0;
            return (wx, wz) =>
            {
                int tx = x0 + Mathf.FloorToInt((wx - sw.x) / tileSize), tz = z0 + Mathf.FloorToInt((wz - sw.z) / tileSize);
                if (!tiles.TryGetValue(new Vector2Int(tx, tz), out var t) || t.terrainData == null) return float.NaN;
                return City10GrassTool.BaseHeight(t, wx, wz);
            };
        }
    }
}
