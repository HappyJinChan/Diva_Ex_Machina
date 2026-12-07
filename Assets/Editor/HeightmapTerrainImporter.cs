using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 把一張灰階高度圖（PNG / JPG，8 或 16 位元）轉成一整片切好塊的 Unity Terrain。
/// Tools > Diva Ex Machina > Heightmap → Terrain
///
/// · 圖片代表整張地圖（預設 33 × 33 km），切成 Tiles Per Side × Tiles Per Side 塊。
/// · 黑色最高（Black Is High，預設開）：高度 = (1 − 灰階) × Terrain Height。
///   Terrain Height 510 m、8 位元圖 → 每 1 個灰階剛好 2 m。
/// · 相鄰兩塊從同一張大圖的同一個位置取樣，交界那一排完全一樣 → 不會有接縫。
/// · 圖片下方 = 南（-Z），左方 = 西（-X）。
/// · 第一次：在 Root 底下建立 Tile_x_z 物件 + TerrainData 資產。
///   之後改圖重新匯入：同名的 TerrainData 只更新高度（材質、貼圖層、植被都保留）。
/// · 可以只匯入一個範圍（Tile 範圍），改一小區時比較快。
/// · 去除 8 位元台階（2026-12-01）：8 位元圖每個灰階 2 m，模糊過的高度圖（連續斜坡）會變成一階一階 2 m 的小台階。
///   讀圖後先對灰階做一次小半徑模糊（三次方框模糊 ≈ 高斯，直徑「去除台階」公尺），再取樣。0 = 關。
///   整張圖一起算，相鄰兩塊一樣不會有接縫。分層圖（只有幾個灰階、全平）用這個只會把牆角磨圓一點。
/// · 航線保護（2026-12-02）：母艦（ShipRouteFollower）固定在世界 y = 1.6、船體約 1 km 寬。高度圖模糊之後崖腳會伸進航線走廊。
///   沿場景裡 ShipRouteGraph 的航線，兩側「航線保護半寬」公尺內，高度壓到不超過「航線地面上限」（世界 y），
///   再往外「航線保護漸入」公尺慢慢接回高度圖。崖腳在走廊邊上會變陡，走廊本身是平的。
///   有「原始分層圖」（模糊前的 Terrain2，Assets/Terrain/Terrain2_Original.png）時，上限 = max(航線地面上限, 原始高度)：
///   只拿掉模糊溢進走廊的部分，原本就在走廊旁的牆照原設計留著（不然會把整片山削掉）。
/// </summary>
public class HeightmapTerrainImporter : EditorWindow
{
    [SerializeField] private Texture2D heightmap;
    [SerializeField] private bool blackIsHigh = true;

    [SerializeField] private Vector3 mapOrigin = Vector3.zero;   // 地圖西南角的世界座標（Y = 灰階最低處的高度）
    [SerializeField] private float mapSize = 33000f;             // 整張圖對應的世界大小（公尺）
    [SerializeField] private float terrainHeight = 510f;         // 灰階 0 → 1 對應的高度差
    [SerializeField] private int tilesPerSide = 33;
    [SerializeField] private int resolutionIndex = 2;            // 513
    [SerializeField] private float destepMeters = 15f;           // 去除 8 位元台階的模糊直徑（公尺），0 = 關
    [SerializeField] private bool protectRoute = false;
    [SerializeField] private float routeHalfWidth = 600f, routeFade = 200f;
    [SerializeField] private float routeMaxY = 0f;               // 走廊地面上限（世界 y）；母艦 y = 1.6
    [SerializeField] private string routeOriginalPath = "Assets/Terrain/Terrain2_Original.png";   // 模糊前的分層圖（留空 = 不用）

    [SerializeField] private bool limitRange = false;
    [SerializeField] private Vector2Int rangeMin = Vector2Int.zero;
    [SerializeField] private Vector2Int rangeMax = new Vector2Int(32, 32);

    [SerializeField] private Terrain template;                   // 複製材質、貼圖層、Pixel Error 等設定（可留空）
    [SerializeField] private int alphamapResolution = 256;
    [SerializeField] private string rootName = "Heightmap Terrain";
    [SerializeField] private string dataFolder = "Assets/Terrain/Heightmap";
    [SerializeField] private bool addStreamer = true;

    private static readonly int[] Resolutions = { 129, 257, 513, 1025, 2049 };
    private static readonly string[] ResolutionLabels = { "129", "257", "513", "1025", "2049" };

    private Vector2 _scroll;

    [MenuItem("Tools/Diva Ex Machina/Heightmap → Terrain")]
    private static void Open() => GetWindow<HeightmapTerrainImporter>("Heightmap → Terrain");

    private void OnGUI()
    {
        _scroll = EditorGUILayout.BeginScrollView(_scroll);

        EditorGUILayout.LabelField("高度圖", EditorStyles.boldLabel);
        heightmap = (Texture2D)EditorGUILayout.ObjectField("Heightmap", heightmap, typeof(Texture2D), false);
        blackIsHigh = EditorGUILayout.Toggle(new GUIContent("Black Is High", "黑色最高、白色最低。"), blackIsHigh);

        EditorGUILayout.Space(6);
        EditorGUILayout.LabelField("地圖", EditorStyles.boldLabel);
        mapOrigin = EditorGUILayout.Vector3Field(new GUIContent("Map Origin", "地圖西南角（圖片左下角）的世界座標。Y = 最低處的高度。"), mapOrigin);
        mapSize = EditorGUILayout.FloatField(new GUIContent("Map Size (m)", "整張圖對應的世界大小。"), mapSize);
        terrainHeight = EditorGUILayout.FloatField(new GUIContent("Terrain Height (m)", "最低到最高的高度差。510 + 8 位元圖 = 每個灰階 2 m。"), terrainHeight);
        tilesPerSide = EditorGUILayout.IntSlider(new GUIContent("Tiles Per Side", "每邊切幾塊。33 → 每塊 1 km。"), tilesPerSide, 1, 64);
        resolutionIndex = EditorGUILayout.Popup(new GUIContent("Heightmap Resolution", "每塊的高度圖解析度。"), resolutionIndex, ResolutionLabels);
        protectRoute = EditorGUILayout.Toggle(new GUIContent("航線保護", "沿 ShipRouteGraph 航線把地面壓到上限以下（母艦固定高度，走廊要平）。"), protectRoute);
        using (new EditorGUI.DisabledScope(!protectRoute))
        {
            routeHalfWidth = EditorGUILayout.FloatField("航線保護半寬（m）", routeHalfWidth);
            routeFade = EditorGUILayout.FloatField("航線保護漸入（m）", routeFade);
            routeMaxY = EditorGUILayout.FloatField("航線地面上限（世界 y）", routeMaxY);
            routeOriginalPath = EditorGUILayout.TextField(new GUIContent("原始分層圖", "模糊前的高度圖；有的話只拿掉模糊溢進走廊的部分"), routeOriginalPath);
        }
        destepMeters = EditorGUILayout.FloatField(new GUIContent("去除 8 位元台階（m）", "讀圖後先模糊這麼寬，把 8 位元圖的 2 m 小台階磨成連續的坡。0 = 關。台階間距大多 < 10 m，15 m 夠用。"), destepMeters);

        float tileSize = mapSize / Mathf.Max(1, tilesPerSide);
        int res = Resolutions[resolutionIndex];
        EditorGUILayout.HelpBox(
            $"每塊 {tileSize:0.#} m，高度點間距 {tileSize / (res - 1):0.##} m，共 {tilesPerSide * tilesPerSide} 塊。" +
            (blackIsHigh ? "\n灰階 v（0～255）的高度 = Origin.y + (255 − v) / 255 × Terrain Height。"
                         : "\n灰階 v（0～255）的高度 = Origin.y + v / 255 × Terrain Height。"),
            MessageType.None);

        EditorGUILayout.Space(6);
        EditorGUILayout.LabelField("範圍", EditorStyles.boldLabel);
        limitRange = EditorGUILayout.Toggle(new GUIContent("Only Some Tiles", "只匯入一個範圍（改一小區時比較快）。"), limitRange);
        using (new EditorGUI.DisabledScope(!limitRange))
        {
            rangeMin = EditorGUILayout.Vector2IntField("Tile Min (x, z)", rangeMin);
            rangeMax = EditorGUILayout.Vector2IntField("Tile Max (x, z)", rangeMax);
        }

        EditorGUILayout.Space(6);
        EditorGUILayout.LabelField("輸出", EditorStyles.boldLabel);
        template = (Terrain)EditorGUILayout.ObjectField(new GUIContent("Template Terrain", "從這塊 Terrain 複製材質、貼圖層、Layer、Pixel Error 等設定。可留空。"), template, typeof(Terrain), true);
        alphamapResolution = EditorGUILayout.IntPopup(new GUIContent("Alphamap Resolution", "貼圖層的解析度。越大檔案越大。"), alphamapResolution,
            new[] { new GUIContent("64"), new GUIContent("128"), new GUIContent("256"), new GUIContent("512"), new GUIContent("1024") },
            new[] { 64, 128, 256, 512, 1024 });
        rootName = EditorGUILayout.TextField(new GUIContent("Root Name", "所有 Tile 放在這個物件底下。"), rootName);
        dataFolder = EditorGUILayout.TextField(new GUIContent("Data Folder", "TerrainData 資產存放的資料夾（Assets 底下）。"), dataFolder);
        addStreamer = EditorGUILayout.Toggle(new GUIContent("Add TerrainStreamer", "在 Root 上加 TerrainStreamer（依距離開關 Tile）。"), addStreamer);

        EditorGUILayout.Space(10);
        using (new EditorGUI.DisabledScope(heightmap == null))
        {
            if (GUILayout.Button("匯入 / 更新地形", GUILayout.Height(32)))
                Import();
        }

        EditorGUILayout.EndScrollView();
    }

    // ── 匯入 ─────────────────────────────────────────────

    private void Import()
    {
        string texPath = AssetDatabase.GetAssetPath(heightmap);
        if (string.IsNullOrEmpty(texPath) || !File.Exists(texPath))
        {
            EditorUtility.DisplayDialog("Heightmap → Terrain", "找不到高度圖檔案。", "OK");
            return;
        }
        if (!dataFolder.StartsWith("Assets"))
        {
            EditorUtility.DisplayDialog("Heightmap → Terrain", "Data Folder 必須在 Assets 底下。", "OK");
            return;
        }

        int res = Resolutions[resolutionIndex];
        int tiles = Mathf.Max(1, tilesPerSide);
        float tileSize = mapSize / tiles;

        int x0 = 0, z0 = 0, x1 = tiles - 1, z1 = tiles - 1;
        if (limitRange)
        {
            x0 = Mathf.Clamp(rangeMin.x, 0, tiles - 1); z0 = Mathf.Clamp(rangeMin.y, 0, tiles - 1);
            x1 = Mathf.Clamp(rangeMax.x, x0, tiles - 1); z1 = Mathf.Clamp(rangeMax.y, z0, tiles - 1);
        }

        // 1. 讀圖（直接讀檔案，不需要在 Import Settings 開 Read/Write）
        ushort[] gray;
        int imgW, imgH;
        try
        {
            EditorUtility.DisplayProgressBar("Heightmap → Terrain", "讀取高度圖…", 0f);
            if (!ReadGray(texPath, out gray, out imgW, out imgH)) return;
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }
        if (destepMeters > 0f)
        {
            float px = mapSize / Mathf.Max(1, imgW - 1);
            int r = Mathf.Max(1, Mathf.RoundToInt(destepMeters / px / 3f));   // 三次方框模糊，總寬 ≈ 3 × (2r + 1) 像素
            EditorUtility.DisplayProgressBar("Heightmap → Terrain", "去除 8 位元台階…", 0f);
            try { Destep(gray, imgW, imgH, r); }
            finally { EditorUtility.ClearProgressBar(); }
        }
        if (protectRoute)
        {
            EditorUtility.DisplayProgressBar("Heightmap → Terrain", "航線保護…", 0f);
            try { Debug.Log("[Heightmap → Terrain] " + ProtectRoute(gray, imgW, imgH)); }
            finally { EditorUtility.ClearProgressBar(); }
        }

        EnsureFolder(dataFolder);
        Transform root = FindOrCreateRoot();

        int total = (x1 - x0 + 1) * (z1 - z0 + 1);
        int done = 0;
        var heights = new float[res, res];
        bool cancelled = false;
        var imported = new List<string>();

        try
        {
            for (int tz = z0; tz <= z1 && !cancelled; tz++)
            {
                for (int tx = x0; tx <= x1; tx++)
                {
                    if (EditorUtility.DisplayCancelableProgressBar("Heightmap → Terrain",
                            $"Tile {tx},{tz}（{done + 1} / {total}）", done / (float)total))
                    {
                        cancelled = true;
                        break;
                    }

                    FillHeights(gray, imgW, imgH, tx, tz, tiles, res, heights);
                    BuildTile(root, tx, tz, tileSize, res, heights);
                    imported.Add($"Tile_{tx}_{tz}");
                    done++;
                }
            }
        }
        finally
        {
            AssetDatabase.SaveAssets();
            EditorUtility.ClearProgressBar();
        }

        if (addStreamer && root.GetComponent<TerrainStreamer>() == null)
            Undo.AddComponent<TerrainStreamer>(root.gameObject);
        var streamer = root.GetComponent<TerrainStreamer>();
        if (streamer != null) streamer.RefreshTiles();

        EditorSceneMarkDirty(root.gameObject);
        Debug.Log($"[Heightmap → Terrain] 完成 {done} / {total} 塊{(cancelled ? "（已取消）" : "")}。圖片 {imgW} × {imgH}，每塊 {res} × {res}。");
        // 重新匯入的地形已經沒有地面起伏：刪掉它們的起伏紀錄（不然之後不能再加、移除會減成凹洞）
        int forgot = DivaExMachina.City10.City10GrassTool.ForgetBumps(imported);
        if (forgot > 0) Debug.Log($"[Heightmap → Terrain] 刪了 {forgot} 塊的地面起伏紀錄（高度已經重置）。要起伏的話用草地工具重新加。");
    }

    // 三次方框模糊（≈ 高斯），結果寫回 16 位元（8 位元的灰階 × 257，模糊後中間值保留下來）
    private static void Destep(ushort[] gray, int w, int h, int r)
    {
        var a = new float[w * h]; var b = new float[w * h];
        for (int i = 0; i < a.Length; i++) a[i] = gray[i];
        for (int pass = 0; pass < 3; pass++)
        {
            for (int y = 0; y < h; y++)   // 水平：a → b
            {
                int o = y * w; double sum = 0; int n = 0;
                for (int x = 0; x <= r && x < w; x++) { sum += a[o + x]; n++; }
                for (int x = 0; x < w; x++)
                {
                    b[o + x] = (float)(sum / n);
                    int xa = x + r + 1, xr = x - r;
                    if (xa < w) { sum += a[o + xa]; n++; }
                    if (xr >= 0) { sum -= a[o + xr]; n--; }
                }
            }
            for (int x = 0; x < w; x++)   // 垂直：b → a
            {
                double sum = 0; int n = 0;
                for (int y = 0; y <= r && y < h; y++) { sum += b[y * w + x]; n++; }
                for (int y = 0; y < h; y++)
                {
                    a[y * w + x] = (float)(sum / n);
                    int ya = y + r + 1, yr = y - r;
                    if (ya < h) { sum += b[ya * w + x]; n++; }
                    if (yr >= 0) { sum -= b[yr * w + x]; n--; }
                }
            }
        }
        for (int i = 0; i < a.Length; i++) gray[i] = (ushort)Mathf.Clamp(Mathf.RoundToInt(a[i]), 0, 65535);
    }

    // 航線保護：粗網格（約 20 m）畫航線 → chamfer 距離 → 每個像素照距離把灰階壓到上限（黑 = 高 → 灰階不小於 gCap）
    private string ProtectRoute(ushort[] gray, int w, int h)
    {
        var graph = FindFirstObjectByType<ShipRouteGraph>(FindObjectsInactive.Include);
        if (graph == null) return "航線保護：場景裡沒有 ShipRouteGraph，略過";
        float px = mapSize / Mathf.Max(1, w - 1);
        int k = Mathf.Max(1, Mathf.RoundToInt(20f / px));       // 粗網格一格幾個像素
        int cw = (w + k - 1) / k, ch = (h + k - 1) / k; float cell = px * k;
        var d = new float[cw * ch];
        for (int i = 0; i < d.Length; i++) d[i] = 1e9f;
        int segs = 0;
        foreach (var node in graph.GetComponentsInChildren<ShipRouteNode>(true))
            foreach (var nx in node.next)
            {
                if (nx == null) continue; segs++;
                Vector3 a = node.transform.position, b = nx.transform.position;
                int steps = Mathf.CeilToInt(Vector3.Distance(a, b) / (cell * 0.5f)) + 1;
                for (int s = 0; s <= steps; s++)
                {
                    var p = Vector3.Lerp(a, b, s / (float)steps);
                    int cx = Mathf.RoundToInt((p.x - mapOrigin.x) / cell), cz = Mathf.RoundToInt((p.z - mapOrigin.z) / cell);
                    if (cx >= 0 && cz >= 0 && cx < cw && cz < ch) d[cz * cw + cx] = 0f;
                }
            }
        // 兩趟 chamfer（3-4 → 1、1.414）
        const float A = 1f, B = 1.41421f;
        for (int z = 0; z < ch; z++) for (int x = 0; x < cw; x++)
        {
            int i = z * cw + x; float v = d[i];
            if (x > 0) v = Mathf.Min(v, d[i - 1] + A);
            if (z > 0) { v = Mathf.Min(v, d[i - cw] + A); if (x > 0) v = Mathf.Min(v, d[i - cw - 1] + B); if (x < cw - 1) v = Mathf.Min(v, d[i - cw + 1] + B); }
            d[i] = v;
        }
        for (int z = ch - 1; z >= 0; z--) for (int x = cw - 1; x >= 0; x--)
        {
            int i = z * cw + x; float v = d[i];
            if (x < cw - 1) v = Mathf.Min(v, d[i + 1] + A);
            if (z < ch - 1) { v = Mathf.Min(v, d[i + cw] + A); if (x < cw - 1) v = Mathf.Min(v, d[i + cw + 1] + B); if (x > 0) v = Mathf.Min(v, d[i + cw - 1] + B); }
            d[i] = v;
        }
        // 上限：世界 y → 灰階
        float hRel = Mathf.Clamp01((routeMaxY - mapOrigin.y) / terrainHeight);
        float gCap = (blackIsHigh ? 1f - hRel : hRel) * 65535f;
        ushort[] orig = null;
        if (!string.IsNullOrEmpty(routeOriginalPath) && File.Exists(routeOriginalPath) && ReadGray(routeOriginalPath, out orig, out int ow, out int oh) && (ow != w || oh != h)) orig = null;
        int changed = 0; float maxDrop = 0f;
        for (int y = 0; y < h; y++)
        {
            float cz = y / (float)k;
            int z0 = Mathf.Min((int)cz, ch - 1), z1 = Mathf.Min(z0 + 1, ch - 1); float fz = cz - z0;
            for (int x = 0; x < w; x++)
            {
                float cx = x / (float)k;
                int x0 = Mathf.Min((int)cx, cw - 1), x1 = Mathf.Min(x0 + 1, cw - 1); float fx = cx - x0;
                float dist = Mathf.Lerp(Mathf.Lerp(d[z0 * cw + x0], d[z0 * cw + x1], fx), Mathf.Lerp(d[z1 * cw + x0], d[z1 * cw + x1], fx), fz) * cell;
                if (dist >= routeHalfWidth + routeFade) continue;
                float t = Mathf.Clamp01((dist - routeHalfWidth) / Mathf.Max(routeFade, 1e-3f)); t = t * t * (3f - 2f * t);
                int i = y * w + x; float g = gray[i];
                float cap = gCap;
                if (orig != null) cap = blackIsHigh ? Mathf.Min(gCap, orig[i]) : Mathf.Max(gCap, orig[i]);   // 原本就高的地方不壓
                bool tooHigh = blackIsHigh ? g < cap : g > cap;
                if (!tooHigh) continue;
                float ng = Mathf.Lerp(cap, g, t);
                maxDrop = Mathf.Max(maxDrop, Mathf.Abs(ng - g) / 65535f * terrainHeight);
                gray[i] = (ushort)Mathf.Clamp(Mathf.RoundToInt(ng), 0, 65535);
                changed++;
            }
        }
        return $"航線保護（{(orig != null ? "照原始分層圖" : "沒有原始分層圖，全部壓平")}）：{segs} 段航線、半寬 {routeHalfWidth:0} m＋漸入 {routeFade:0} m、上限世界 y {routeMaxY:0.#}；壓低 {changed:N0} 個像素，最多 {maxDrop:0.0} m";
    }

    /// <summary>給腳本呼叫：照目前的設定匯入（欄位用 SerializedObject 或反射設好再呼叫）。</summary>
    public void ImportNow() => Import();

    // 讀檔 → 每個像素一個 0～65535 的灰階值（y = 0 是圖片最下面一排）
    private static bool ReadGray(string path, out ushort[] gray, out int w, out int h)
    {
        gray = null; w = h = 0;
        var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
        try
        {
            if (!tex.LoadImage(File.ReadAllBytes(path), false))
            {
                EditorUtility.DisplayDialog("Heightmap → Terrain", "無法讀取圖片（支援 PNG / JPG）。", "OK");
                return false;
            }
            w = tex.width; h = tex.height;
            gray = new ushort[w * h];
            for (int y = 0; y < h; y++)
            {
                Color[] row = tex.GetPixels(0, y, w, 1);
                int o = y * w;
                for (int x = 0; x < w; x++)
                {
                    // 只用紅色通道：灰階圖 R = G = B；16 位元灰階 PNG 載入成單通道格式時只有 R 有值
                    float g = row[x].r;
                    gray[o + x] = (ushort)Mathf.Clamp(Mathf.RoundToInt(g * 65535f), 0, 65535);
                }
                if ((y & 255) == 0)
                    EditorUtility.DisplayProgressBar("Heightmap → Terrain", "讀取高度圖…", y / (float)h);
            }
            return true;
        }
        finally
        {
            DestroyImmediate(tex);
        }
    }

    // 從整張圖取樣這一塊的高度（雙線性）。用整張地圖的全域座標取樣，所以相鄰兩塊的交界完全一樣。
    private void FillHeights(ushort[] gray, int w, int h, int tx, int tz, int tiles, int res, float[,] heights)
    {
        int globalSamples = tiles * (res - 1);   // 整張地圖每邊的高度點間隔數
        for (int j = 0; j < res; j++)
        {
            float v = (tz * (res - 1) + j) / (float)globalSamples;    // 0 = 南
            float py = v * (h - 1);
            int y0 = Mathf.Clamp((int)py, 0, h - 1), y1 = Mathf.Min(y0 + 1, h - 1);
            float fy = py - y0;

            for (int i = 0; i < res; i++)
            {
                float u = (tx * (res - 1) + i) / (float)globalSamples; // 0 = 西
                float px = u * (w - 1);
                int xa = Mathf.Clamp((int)px, 0, w - 1), xb = Mathf.Min(xa + 1, w - 1);
                float fx = px - xa;

                float a = Mathf.Lerp(gray[y0 * w + xa], gray[y0 * w + xb], fx);
                float b = Mathf.Lerp(gray[y1 * w + xa], gray[y1 * w + xb], fx);
                float g = Mathf.Lerp(a, b, fy) / 65535f;

                heights[j, i] = blackIsHigh ? 1f - g : g;              // [z, x]
            }
        }
    }

    private void BuildTile(Transform root, int tx, int tz, float tileSize, int res, float[,] heights)
    {
        string name = $"Tile_{tx}_{tz}";
        string assetPath = $"{dataFolder.TrimEnd('/')}/{name}.asset";

        Transform t = root.Find(name);
        TerrainData data = AssetDatabase.LoadAssetAtPath<TerrainData>(assetPath);
        bool isNew = data == null;

        // 新建的資產或場景物件要複製設定：Template 沒指定時，改用最近的現有 Tile（不然會變成 Unity 預設材質和設定）
        Terrain source = template;
        if (source == null && (isNew || t == null))
            source = FindNearestTile(root, mapOrigin + new Vector3(tx * tileSize, 0f, tz * tileSize));

        if (isNew)
        {
            data = new TerrainData();
            data.heightmapResolution = res;
            data.alphamapResolution = alphamapResolution;
            data.baseMapResolution = Mathf.Min(1024, alphamapResolution * 2);
            data.size = new Vector3(tileSize, terrainHeight, tileSize);
            if (source != null && source.terrainData != null)
                data.terrainLayers = source.terrainData.terrainLayers;
            AssetDatabase.CreateAsset(data, assetPath);
        }
        else
        {
            if (data.heightmapResolution != res) data.heightmapResolution = res;
            data.size = new Vector3(tileSize, terrainHeight, tileSize);   // 改解析度會重設 size，所以每次都設
        }

        data.SetHeights(0, 0, heights);
        EditorUtility.SetDirty(data);

        // 場景物件
        Terrain terrain;
        if (t == null)
        {
            GameObject go = Terrain.CreateTerrainGameObject(data);
            go.name = name;
            Undo.RegisterCreatedObjectUndo(go, "Import Heightmap");
            go.transform.SetParent(root, false);
            terrain = go.GetComponent<Terrain>();
            if (source != null)
            {
                ApplyTemplate(terrain, source);
                if (template == null)
                    Debug.Log($"[Heightmap → Terrain] {name} 是新建的，Template 沒指定，設定改從最近的 {source.name} 複製。");
            }
            else
            {
                Debug.LogWarning($"[Heightmap → Terrain] {name} 是新建的，但沒有 Template 也找不到其他 Tile 可以複製設定，材質和 Layer 會是 Unity 預設值，請手動設定。", go);
            }
        }
        else
        {
            terrain = t.GetComponent<Terrain>();
            if (terrain == null) terrain = t.gameObject.AddComponent<Terrain>();
            if (terrain.terrainData != data) terrain.terrainData = data;
            var col = t.GetComponent<TerrainCollider>();
            if (col == null) col = t.gameObject.AddComponent<TerrainCollider>();
            col.terrainData = data;
        }

        terrain.transform.position = mapOrigin + new Vector3(tx * tileSize, 0f, tz * tileSize);
        terrain.allowAutoConnect = true;
        terrain.groupingID = 0;
    }

    private static void ApplyTemplate(Terrain terrain, Terrain source)
    {
        terrain.materialTemplate = source.materialTemplate;
        terrain.heightmapPixelError = source.heightmapPixelError;
        terrain.basemapDistance = source.basemapDistance;
        terrain.drawInstanced = source.drawInstanced;
        terrain.shadowCastingMode = source.shadowCastingMode;
        terrain.detailObjectDistance = source.detailObjectDistance;
        terrain.treeDistance = source.treeDistance;
        terrain.gameObject.layer = source.gameObject.layer;
        terrain.gameObject.tag = source.gameObject.tag;
    }

    // 找 root 底下離 position 最近、而且有材質的 Tile（包含被 TerrainStreamer 關掉的）
    private static Terrain FindNearestTile(Transform root, Vector3 position)
    {
        Terrain best = null;
        float bestSq = float.MaxValue;
        foreach (Terrain other in root.GetComponentsInChildren<Terrain>(true))
        {
            if (other.materialTemplate == null || other.terrainData == null) continue;
            float sq = (other.transform.position - position).sqrMagnitude;
            if (sq < bestSq) { bestSq = sq; best = other; }
        }
        return best;
    }

    private Transform FindOrCreateRoot()
    {
        GameObject root = GameObject.Find(rootName);
        if (root == null)
        {
            root = new GameObject(rootName);
            Undo.RegisterCreatedObjectUndo(root, "Import Heightmap");
        }
        return root.transform;
    }

    private static void EditorSceneMarkDirty(GameObject go)
    {
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(go.scene);
    }

    private static void EnsureFolder(string folder)
    {
        folder = folder.TrimEnd('/');
        if (AssetDatabase.IsValidFolder(folder)) return;
        string parent = Path.GetDirectoryName(folder)?.Replace('\\', '/');
        if (!string.IsNullOrEmpty(parent)) EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
    }
}
