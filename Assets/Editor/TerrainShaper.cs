using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 地形塑形（2026-12-01）：Tools > Diva Ex Machina > 地形塑形（Terrain Shaper）
///
/// Terrain2.png 是手繪的分層圖：只有 7 個灰階（0、22、54、168、227、249、255 → 510～0 m），每層全平、層和層之間是垂直的牆。
/// v2（2026-12-01，研究紀錄 note/RESEARCH.md「地形像餅乾模具壓出來的」）：分層圖只當「哪裡是山、大概多高」，山形用程式生成：
///   1. 山 = 原圖高於「地面高度上限」的地方；基準高度 T = 原圖在山裡做大半徑模糊（層和層之間變緩坡）。
///   2. 山高 = 山腳旁的地面高度 + (T − 地面) × 山坡剖面(到山腳的距離 / 山坡寬度) × ridged multifractal（domain warp）。
///      山坡寬度跟山高成比例，所以 500 m 的牆變成公里級的山坡；山腳不會長出原圖的山（遮罩外不動）。
///   3. 平地丘陵（低頻）。4. 水力侵蝕（水滴法，Lague / Beyer），做出溝和沖積扇。
/// 塑形的區域：Regions.png 的這個區域 ＋ 離區域「外圈牆納入寬度」以內的地圖外圈牆（Regions.png 黑色）。
/// 權重：區域邊界 400 m 漸入；城市範圍外 100 m 內完全照原圖（道路的斷崖坡道）。
/// 航線兩側 700 m（母艦 ShipRouteFollower 固定在 y = 1.6，船體約 1 km 寬，走廊必須全平）：不加丘陵、侵蝕的沉積不留。
/// 權重 0 的地方結果跟原圖一模一樣。
///
/// 寫入方式：新高度 = 地形目前的高度 + wS × (S − 原圖在這個點的精確高度)。S 是平滑的塑形高度，原圖照匯入工具一樣在原解析度雙線性取樣，
/// 所以原圖垂直牆的位置完全對得上（用粗網格的差值會在牆線上留下鰭片，2026-12-01 踩過）。原本的地面起伏（City10GrassTool）和手動修改都保留，
/// 「還原」用套用前的備份檔蓋回去（減回去在被截到 0／510 m 的地方會失真）。套用過的區域記在 Assets/Terrain/Shaped/Applied.json，不會重複疊。
/// 套用前先把要改的 TerrainData 檔案備份到「備份資料夾」。
/// 改完要重新填草（坡度變了）、重烘 NavMesh。
///
/// Unity 的 Texture2D.LoadImage 會把 16 位元 PNG 截成 8 位元，所以塑形結果不存成 PNG，直接寫進 TerrainData。
/// 取樣方式跟 HeightmapTerrainImporter 一樣：圖片像素 i 對應世界 X = Origin.x + i / (寬 − 1) × 地圖大小，圖片最下面一排是南。
/// </summary>
public class TerrainShaper : EditorWindow
{
    [System.Serializable]
    public class Settings
    {
        public string heightmapPath = "Assets/Terrain/Terrain2.png";
        public string regionsPath = "Assets/Terrain/Regions.png";
        public string regionsJsonPath = "Assets/Terrain/Regions.json";
        public string region = "Starter forest";
        public Vector3 mapOrigin = new Vector3(-16365f, -12f, -15199f);
        public float mapSize = 33000f, terrainHeight = 510f;
        public int tilesPerSide = 33;

        // 山形（v2）
        public float floorMax = 13f;                           // 高於這個高度（m）的原圖是「山」；0、12 m 是地面
        public float blur = 600f;                              // 基準高度 T 的模糊直徑（m）：層和層之間變緩坡
        public float slopeRatio = 0.7f, slopeMin = 60f, slopeMax = 900f;    // 山坡寬度 = 山高 × 比例（m，夾在上下限）
        // 地圖外圈牆（邊界）：玩家不能爬過、飛不過。PlayerMovement 的陡坡限制 45°；Jin 的飛行高度目標 450 m（2026-12-01）
        public float wallSlopeRatio = 0.5f;                    // 邊界的山坡寬度 = 山高 × 比例（0.5 ≈ 平均 63°；0.6 以上雜訊會留下 ≤ 45° 的路，爬得到山頂）
        public float wallRidgeMin = 0.8f;                      // 邊界的山脊雜訊最低留多少高度（稜線不會掉太低）
        public float wallCrestMin = 0f;                        // 邊界的山離開山腳之後最少多高（m，相對 Origin.y；世界高度 = 這個 − 12）
        public float pureBlur = 0f;                            // 純模糊模式（m，0 = 關）：塑形高度 = 原圖模糊（不加山脊、丘陵、侵蝕）。比較用
        public float talusAngle = 70f;                         // 熱侵蝕：比這個陡的地方往下滑（削掉侵蝕留下的針狀尖刺）
        public int talusPasses = 12;
        public float climbMaxSlope = 45f;                      // 可攀爬檢查用的坡度（跟 PlayerMovement.maxSlopeAngle 一樣）
        public float slopePow = 0.8f;                          // 山坡剖面（< 1 山腳緩、山頂附近陡）
        public float ridgeScale = 1400f, ridgeWarp = 1.2f;     // 山脊雜訊尺度（m）、domain warp 強度
        public float ridgeMin = 0.35f, peakScale = 1f;         // 山脊雜訊最低處留多少高度、整體高度倍數
        public float ridgeProbe = 600f, ridgeKeep = 0.85f;     // 山的半寬：在多大範圍找（m）；坡寬最多半寬的幾成
        public float footNoise = 150f;                         // 山腳線往山裡縮的雜訊（m）
        public float hills = 25f, hillScale = 900f;
        // 水力侵蝕（Lague / Beyer 水滴法）
        public float drops = 400000f;                          // 每一百萬格幾滴
        public int dropLife = 60, erodeRadius = 2;
        public float inertia = 0.1f, capacity = 4f, minCapacity = 0.01f, erodeSpeed = 0.3f, depositSpeed = 0.3f, evaporate = 0.01f, gravity = 4f;
        public float wallBand = 2500f;
        public int downsample = 2;

        public float regionFade = 400f;
        public float cityMargin = 100f, cityFade = 300f;
        public float routeHalf = 700f, routeFade = 300f;

        public bool useTestBox = true;
        public Vector2Int testMin = new Vector2Int(27, 14), testMax = new Vector2Int(30, 17);   // Tile 範圍（含）
        public string previewDir = "";
        public string backupDir = "";
        public int seed = 11;
    }

    const string PrefsKey = "DEM.TerrainShaper.Settings";
    const string AppliedPath = "Assets/Terrain/Shaped/Applied.json";
    Settings s = new Settings();
    Vector2 scroll;
    string report = "";

    [MenuItem("Tools/Diva Ex Machina/地形塑形（Terrain Shaper）")]
    static void Open() => GetWindow<TerrainShaper>("地形塑形");

    void OnEnable() { var j = EditorPrefs.GetString(PrefsKey, ""); if (!string.IsNullOrEmpty(j)) JsonUtility.FromJsonOverwrite(j, s); }
    void OnDisable() => EditorPrefs.SetString(PrefsKey, JsonUtility.ToJson(s));

    void OnGUI()
    {
        scroll = EditorGUILayout.BeginScrollView(scroll);
        EditorGUILayout.LabelField("來源", EditorStyles.boldLabel);
        s.heightmapPath = EditorGUILayout.TextField("分層高度圖", s.heightmapPath);
        s.regionsPath = EditorGUILayout.TextField("區域圖", s.regionsPath);
        s.region = EditorGUILayout.TextField(new GUIContent("區域名稱", "Regions.json 裡的名稱；* = 整張地圖一次算（區域交界連續）"), s.region);
        EditorGUILayout.Space();
        EditorGUILayout.LabelField("塑形", EditorStyles.boldLabel);
        s.floorMax = EditorGUILayout.FloatField("地面高度上限（m）", s.floorMax);
        s.blur = EditorGUILayout.Slider("基準高度模糊（m）", s.blur, 0f, 3000f);
        s.slopeRatio = EditorGUILayout.Slider("山坡寬度（× 山高）", s.slopeRatio, 0.2f, 5f);
        s.slopeMin = EditorGUILayout.FloatField("山坡寬度下限（m）", s.slopeMin);
        s.slopeMax = EditorGUILayout.FloatField("山坡寬度上限（m）", s.slopeMax);
        s.slopePow = EditorGUILayout.Slider("山坡剖面", s.slopePow, 0.3f, 3f);
        s.ridgeScale = EditorGUILayout.Slider("山脊尺度（m）", s.ridgeScale, 200f, 5000f);
        s.ridgeWarp = EditorGUILayout.Slider("山脊扭曲", s.ridgeWarp, 0f, 4f);
        s.ridgeMin = EditorGUILayout.Slider("山脊最低留多少", s.ridgeMin, 0f, 1f);
        s.peakScale = EditorGUILayout.Slider("山高倍數", s.peakScale, 0.3f, 1.5f);
        s.footNoise = EditorGUILayout.Slider("山腳線雜訊（m）", s.footNoise, 0f, 600f);
        s.hills = EditorGUILayout.Slider("丘陵高度（m）", s.hills, 0f, 120f);
        s.hillScale = EditorGUILayout.Slider("丘陵尺度（m）", s.hillScale, 50f, 3000f);
        s.wallSlopeRatio = EditorGUILayout.Slider("邊界山坡寬度（× 山高）", s.wallSlopeRatio, 0.1f, 2f);
        s.wallRidgeMin = EditorGUILayout.Slider("邊界山脊最低留多少", s.wallRidgeMin, 0f, 1f);
        s.wallCrestMin = EditorGUILayout.FloatField("邊界稜線最低（m）", s.wallCrestMin);
        s.wallBand = EditorGUILayout.Slider("外圈牆納入寬度（m）", s.wallBand, 0f, 6000f);
        s.downsample = EditorGUILayout.IntSlider("計算解析度（倍數）", s.downsample, 1, 4);
        EditorGUILayout.LabelField("水力侵蝕", EditorStyles.boldLabel);
        s.drops = EditorGUILayout.FloatField("每百萬格水滴數", s.drops);
        s.dropLife = EditorGUILayout.IntField("水滴壽命（步）", s.dropLife);
        s.erodeRadius = EditorGUILayout.IntSlider("侵蝕半徑（格）", s.erodeRadius, 1, 6);
        s.inertia = EditorGUILayout.Slider("慣性", s.inertia, 0f, 1f);
        s.capacity = EditorGUILayout.FloatField("容量係數", s.capacity);
        s.erodeSpeed = EditorGUILayout.Slider("侵蝕速度", s.erodeSpeed, 0f, 1f);
        s.depositSpeed = EditorGUILayout.Slider("沉積速度", s.depositSpeed, 0f, 1f);
        EditorGUILayout.Space();
        EditorGUILayout.LabelField("保護", EditorStyles.boldLabel);
        s.regionFade = EditorGUILayout.FloatField("區域邊界漸入（m）", s.regionFade);
        s.cityMargin = EditorGUILayout.FloatField("城市外圍不動（m）", s.cityMargin);
        s.cityFade = EditorGUILayout.FloatField("城市漸入（m）", s.cityFade);
        s.routeHalf = EditorGUILayout.FloatField("航線兩側不動（m）", s.routeHalf);
        s.routeFade = EditorGUILayout.FloatField("航線漸入（m）", s.routeFade);
        s.useTestBox = EditorGUILayout.Toggle("只做測試範圍", s.useTestBox);
        using (new EditorGUI.DisabledScope(!s.useTestBox))
        {
            s.testMin = EditorGUILayout.Vector2IntField("Tile Min", s.testMin);
            s.testMax = EditorGUILayout.Vector2IntField("Tile Max", s.testMax);
        }
        s.seed = EditorGUILayout.IntField("種子", s.seed);
        EditorGUILayout.Space();
        s.previewDir = EditorGUILayout.TextField("預覽圖資料夾", s.previewDir);
        s.backupDir = EditorGUILayout.TextField("備份資料夾", s.backupDir);
        if (GUILayout.Button("預覽（山影圖：改前／改後／權重）")) report = Preview(s);
        if (GUILayout.Button("套用到地形")) report = Apply(s);
        if (GUILayout.Button("還原（用備份資料夾的檔案）")) report = Restore(s);
        EditorGUILayout.HelpBox(report, MessageType.None);
        EditorGUILayout.EndScrollView();
    }

    // ───────── 計算 ─────────

    public class Result
    {
        public int gw, gh;                // 網格大小
        public float ox, oz;              // 網格 (0, 0) 的世界座標
        public float cell;                // 公尺／格
        public float[] h0, h, weight;     // 公尺（相對 Origin.y）。h = 預覽用（h0 + wS × (S − h0)）
        public float[] S, wS;             // 寫入用：全強度的塑形高度、混合權重。新高度 = 目前高度 + wS × (S − 原圖精確高度)
        public byte[] gray; public int imgW, imgH;   // 原圖（寫入時照匯入工具一樣雙線性取樣）
        public float climbTop; public Vector2 climbTopAt;   // 可攀爬檢查：從地面只走 ≤ 45° 的坡能到的最高點（m，相對 Origin.y）
        public HashSet<Vector2Int> tiles = new HashSet<Vector2Int>();
    }

    static byte[] ReadGray8(string path, out int w, out int h)
    {
        var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
        tex.LoadImage(File.ReadAllBytes(path), false);
        w = tex.width; h = tex.height;
        var px = tex.GetPixels32();   // 第 0 列 = 最下面（南）
        DestroyImmediate(tex);
        var g = new byte[w * h];
        for (int i = 0; i < g.Length; i++) g[i] = px[i].r;
        return g;
    }

    static Color32[] ReadRGB(string path, out int w, out int h)
    {
        var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
        tex.LoadImage(File.ReadAllBytes(path), false);
        w = tex.width; h = tex.height;
        var px = tex.GetPixels32();
        DestroyImmediate(tex);
        return px;
    }

    static Color32 RegionColor(string jsonPath, string name)
    {
        // Regions.json："regions": { "名稱": [r, g, b], ... }（JsonUtility 讀不了字典，自己找）
        string t = File.ReadAllText(jsonPath);
        int i = t.IndexOf("\"" + name + "\"");
        if (i < 0) throw new System.Exception("Regions.json 裡沒有區域：" + name);
        int a = t.IndexOf('[', i), b = t.IndexOf(']', a);
        var p = t.Substring(a + 1, b - a - 1).Split(',');
        return new Color32(byte.Parse(p[0].Trim()), byte.Parse(p[1].Trim()), byte.Parse(p[2].Trim()), 255);
    }

    // Felzenszwalb 精確歐氏距離（平方），f：0 = 特徵、INF = 其他
    static void Edt1D(float[] f, int n, float[] d, int[] v, float[] z)
    {
        int k = 0; v[0] = 0; z[0] = float.NegativeInfinity; z[1] = float.PositiveInfinity;
        for (int q = 1; q < n; q++)
        {
            int p = v[k];
            double sx = (((double)f[q] + (double)q * q) - ((double)f[p] + (double)p * p)) / (2.0 * q - 2.0 * p);
            while (sx <= z[k])
            {
                k--; p = v[k];
                sx = (((double)f[q] + (double)q * q) - ((double)f[p] + (double)p * p)) / (2.0 * q - 2.0 * p);
            }
            k++; v[k] = q; z[k] = (float)sx; z[k + 1] = float.PositiveInfinity;
        }
        k = 0;
        for (int q = 0; q < n; q++)
        {
            while (z[k + 1] < q) k++;
            int p = v[k]; d[q] = (q - p) * (q - p) + f[p];
        }
    }

    /// <summary>到 mask = true 的最近距離（像素）。mask 裡的點是 0。</summary>
    static float[] Distance(bool[] mask, int w, int h)
    {
        const float INF = 1e20f;
        int n = Mathf.Max(w, h);
        var f = new float[n]; var d = new float[n]; var v = new int[n]; var z = new float[n + 1];
        var g = new float[w * h];
        for (int y = 0; y < h; y++)
        {
            int o = y * w;
            for (int x = 0; x < w; x++) f[x] = mask[o + x] ? 0f : INF;
            Edt1D(f, w, d, v, z);
            for (int x = 0; x < w; x++) g[o + x] = d[x];
        }
        for (int x = 0; x < w; x++)
        {
            for (int y = 0; y < h; y++) f[y] = g[y * w + x];
            Edt1D(f, h, d, v, z);
            for (int y = 0; y < h; y++) g[y * w + x] = Mathf.Sqrt(d[y]);
        }
        return g;
    }

    static float Hash(int x, int y, int seed)
    {
        unchecked
        {
            uint h = (uint)(x * 73856093) ^ (uint)(y * 19349663) ^ (uint)(seed * 83492791);
            h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15;
            return (h & 0xFFFFFF) / 16777216f;
        }
    }
    static float Noise(float x, float y, int seed)
    {
        int ix = Mathf.FloorToInt(x), iy = Mathf.FloorToInt(y);
        float fx = x - ix, fy = y - iy;
        fx = fx * fx * (3 - 2 * fx); fy = fy * fy * (3 - 2 * fy);
        float a = Hash(ix, iy, seed), b = Hash(ix + 1, iy, seed), c = Hash(ix, iy + 1, seed), d = Hash(ix + 1, iy + 1, seed);
        return Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy);
    }
    static float Fbm(float x, float y, int seed)
    {
        return Noise(x, y, seed) * 0.55f + Noise(x * 2.07f + 5.3f, y * 2.07f + 1.7f, seed + 1) * 0.28f
             + Noise(x * 4.13f + 9.1f, y * 4.13f + 3.9f, seed + 2) * 0.17f;
    }
    static float Smooth(float a, float b, float x) { float t = Mathf.Clamp01((x - a) / Mathf.Max(b - a, 1e-4f)); return t * t * (3 - 2 * t); }

    // ───────── v2：山形用程式生成（研究紀錄 note/RESEARCH.md 2026-12-01 地形） ─────────

    static void BoxBlur(float[] src, float[] dst, int w, int h, int rad)
    {
        var tmp = new float[w * h];
        for (int y = 0; y < h; y++)
        {
            int o = y * w; double sum = 0; int n = 0;
            for (int x = -rad; x <= rad; x++) if (x >= 0 && x < w) { sum += src[o + x]; n++; }
            for (int x = 0; x < w; x++)
            {
                tmp[o + x] = (float)(sum / n);
                int xr = x - rad, xa = x + rad + 1;
                if (xr >= 0) { sum -= src[o + xr]; n--; }
                if (xa < w) { sum += src[o + xa]; n++; }
            }
        }
        for (int x = 0; x < w; x++)
        {
            double sum = 0; int n = 0;
            for (int y = -rad; y <= rad; y++) if (y >= 0 && y < h) { sum += tmp[y * w + x]; n++; }
            for (int y = 0; y < h; y++)
            {
                dst[y * w + x] = (float)(sum / n);
                int yr = y - rad, ya = y + rad + 1;
                if (yr >= 0) { sum -= tmp[yr * w + x]; n--; }
                if (ya < h) { sum += tmp[ya * w + x]; n++; }
            }
        }
    }

    // Ridged multifractal：每層 1 − |n|，平方，上一層的值當下一層的權重（0～1）
    static float Ridged(float x, float y, int seed, int octaves)
    {
        float sum = 0f, amp = 0.5f, weight = 1f, norm = 0f, f = 1f;
        for (int o = 0; o < octaves; o++)
        {
            float n = Noise(x * f + o * 17.3f, y * f + o * 9.1f, seed + o) * 2f - 1f;
            n = 1f - Mathf.Abs(n); n *= n;
            n *= weight; weight = Mathf.Clamp01(n * 2f);
            sum += n * amp; norm += amp;
            amp *= 0.5f; f *= 2.03f;
        }
        return sum / norm;
    }

    // 水力侵蝕（水滴法，Lague / Beyer）。h：正規化高度（0～1），w × hgt。
    static void Erode(float[] h, int w, int hgt, int drops, Settings s, float[] mask)
    {
        int R = Mathf.Max(1, s.erodeRadius);
        // 侵蝕刷子：1 − d/r 加權、正規化
        var bo = new List<Vector2Int>(); var bw = new List<float>(); float bs = 0f;
        for (int dy = -R; dy <= R; dy++) for (int dx = -R; dx <= R; dx++)
        {
            float d = Mathf.Sqrt(dx * dx + dy * dy);
            if (d > R) continue;
            float ww = 1f - d / R; bo.Add(new Vector2Int(dx, dy)); bw.Add(ww); bs += ww;
        }
        for (int i = 0; i < bw.Count; i++) bw[i] /= bs;
        var rng = new System.Random(s.seed);
        for (int it = 0; it < drops; it++)
        {
            float px = (float)rng.NextDouble() * (w - 2), py = (float)rng.NextDouble() * (hgt - 2);
            if (mask[(int)py * w + (int)px] <= 0f) continue;
            float dirX = 0, dirY = 0, speed = 1f, water = 1f, sediment = 0f;
            for (int life = 0; life < s.dropLife; life++)
            {
                int nx = (int)px, ny = (int)py;
                float cx = px - nx, cy = py - ny;
                int i00 = ny * w + nx;
                float h00 = h[i00], h10 = h[i00 + 1], h01 = h[i00 + w], h11 = h[i00 + w + 1];
                float gx = (h10 - h00) * (1 - cy) + (h11 - h01) * cy;
                float gy = (h01 - h00) * (1 - cx) + (h11 - h10) * cx;
                float hOld = h00 * (1 - cx) * (1 - cy) + h10 * cx * (1 - cy) + h01 * (1 - cx) * cy + h11 * cx * cy;
                dirX = dirX * s.inertia - gx * (1 - s.inertia);
                dirY = dirY * s.inertia - gy * (1 - s.inertia);
                float len = Mathf.Sqrt(dirX * dirX + dirY * dirY);
                if (len < 1e-7f) break;
                dirX /= len; dirY /= len;
                px += dirX; py += dirY;
                if (px < 1 || py < 1 || px >= w - 2 || py >= hgt - 2) break;
                int mx = (int)px, my = (int)py; float fx = px - mx, fy = py - my; int j = my * w + mx;
                float hNew = h[j] * (1 - fx) * (1 - fy) + h[j + 1] * fx * (1 - fy) + h[j + w] * (1 - fx) * fy + h[j + w + 1] * fx * fy;
                float dh = hNew - hOld;
                float cap = Mathf.Max(-dh * speed * water * s.capacity, s.minCapacity);
                if (sediment > cap || dh > 0)
                {
                    float dep = dh > 0 ? Mathf.Min(dh, sediment) : (sediment - cap) * s.depositSpeed;
                    sediment -= dep;
                    h[i00] += dep * (1 - cx) * (1 - cy); h[i00 + 1] += dep * cx * (1 - cy);
                    h[i00 + w] += dep * (1 - cx) * cy; h[i00 + w + 1] += dep * cx * cy;
                }
                else
                {
                    float er = Mathf.Min((cap - sediment) * s.erodeSpeed, -dh);
                    for (int b = 0; b < bo.Count; b++)
                    {
                        int bx = nx + bo[b].x, by = ny + bo[b].y;
                        if (bx < 0 || by < 0 || bx >= w || by >= hgt) continue;
                        int k = by * w + bx;
                        float take = Mathf.Min(er * bw[b], h[k]);
                        h[k] -= take; sediment += take;
                    }
                }
                speed = Mathf.Sqrt(Mathf.Max(0f, speed * speed + dh * s.gravity));
                water *= 1 - s.evaporate;
            }
        }
    }

    public static Result Compute(Settings s)
    {
        var gray = ReadGray8(s.heightmapPath, out int W, out int H);
        var reg = ReadRGB(s.regionsPath, out int RW, out int RH);
        bool allMap = s.region == "*";   // 整張地圖：所有區域＋外圈邊界一起算，區域交界沒有漸變帶
        var rc = allMap ? new Color32(0, 0, 0, 255) : RegionColor(s.regionsJsonPath, s.region);
        float baseCell = s.mapSize / (W - 1);
        int ds = Mathf.Max(1, s.downsample);
        float cell = baseCell * ds;
        float tile = s.mapSize / s.tilesPerSide;
        float rs = (float)W / RW;

        int rx0 = RW, rz0 = RH, rx1 = -1, rz1 = -1;
        if (allMap) { rx0 = 0; rz0 = 0; rx1 = RW - 1; rz1 = RH - 1; }
        else for (int y = 0; y < RH; y++) for (int x = 0; x < RW; x++)
        {
            var c = reg[y * RW + x];
            if (c.r != rc.r || c.g != rc.g || c.b != rc.b) continue;
            rx0 = Mathf.Min(rx0, x); rx1 = Mathf.Max(rx1, x); rz0 = Mathf.Min(rz0, y); rz1 = Mathf.Max(rz1, y);
        }
        if (rx1 < 0) throw new System.Exception("區域圖裡找不到這個區域的顏色：" + s.region);

        float pad = s.wallBand + s.blur + 600f;
        float wx0 = s.mapOrigin.x + rx0 * rs * baseCell - pad, wx1 = s.mapOrigin.x + (rx1 + 1) * rs * baseCell + pad;
        float wz0 = s.mapOrigin.z + rz0 * rs * baseCell - pad, wz1 = s.mapOrigin.z + (rz1 + 1) * rs * baseCell + pad;
        if (s.useTestBox)
        {
            float m = s.blur + 600f;
            wx0 = Mathf.Max(wx0, s.mapOrigin.x + s.testMin.x * tile - m); wx1 = Mathf.Min(wx1, s.mapOrigin.x + (s.testMax.x + 1) * tile + m);
            wz0 = Mathf.Max(wz0, s.mapOrigin.z + s.testMin.y * tile - m); wz1 = Mathf.Min(wz1, s.mapOrigin.z + (s.testMax.y + 1) * tile + m);
        }
        wx0 = Mathf.Max(wx0, s.mapOrigin.x); wz0 = Mathf.Max(wz0, s.mapOrigin.z);
        wx1 = Mathf.Min(wx1, s.mapOrigin.x + s.mapSize); wz1 = Mathf.Min(wz1, s.mapOrigin.z + s.mapSize);
        var r = new Result { cell = cell, ox = wx0, oz = wz0 };
        r.gw = Mathf.FloorToInt((wx1 - wx0) / cell) + 1; r.gh = Mathf.FloorToInt((wz1 - wz0) / cell) + 1;
        int N = r.gw * r.gh;
        float WorldX(int gx) => r.ox + gx * cell;
        float WorldZ(int gz) => r.oz + gz * cell;
        int ImgX(int gx) => Mathf.Clamp(Mathf.RoundToInt((WorldX(gx) - s.mapOrigin.x) / baseCell), 0, W - 1);
        int ImgZ(int gz) => Mathf.Clamp(Mathf.RoundToInt((WorldZ(gz) - s.mapOrigin.z) / baseCell), 0, H - 1);

        r.h0 = new float[N];
        for (int z = 0; z < r.gh; z++) { int iz = ImgZ(z); for (int x = 0; x < r.gw; x++) r.h0[z * r.gw + x] = (255 - gray[iz * W + ImgX(x)]) / 255f * s.terrainHeight; }

        // ── 權重（跟 v1 一樣：區域＋外圈牆納入帶、城市、測試範圍、航線走廊） ──
        var inReg = new bool[N]; var wall = new bool[N];
        for (int z = 0; z < r.gh; z++) for (int x = 0; x < r.gw; x++)
        {
            int ix = Mathf.Min(RW - 1, (int)(ImgX(x) / rs)), iz = Mathf.Min(RH - 1, (int)(ImgZ(z) / rs));
            var c = reg[iz * RW + ix];
            inReg[z * r.gw + x] = allMap || (c.r == rc.r && c.g == rc.g && c.b == rc.b);
            wall[z * r.gw + x] = c.r < 8 && c.g < 8 && c.b < 8;
        }
        if (s.wallBand > 0f && !allMap)
        {
            var dReg = Distance(inReg, r.gw, r.gh);
            for (int i = 0; i < N; i++) if (wall[i] && dReg[i] * cell < s.wallBand) inReg[i] = true;
        }
        var outReg = new bool[N]; for (int i = 0; i < N; i++) outReg[i] = !inReg[i];
        var dIn = Distance(outReg, r.gw, r.gh);

        var city = Object.FindFirstObjectByType<DivaExMachina.City10.City10Region>(FindObjectsInactive.Include);
        Rect cityRect = new Rect(float.MaxValue, float.MaxValue, 0, 0);
        if (city != null)
        {
            var o = city.transform.position;
            cityRect = new Rect(o.x + city.regionMin.x * 10f, o.z + city.regionMin.y * 10f, city.regionSize.x * 10f, city.regionSize.y * 10f);
        }
        // 城市實際的範圍：規劃圖（Data/Plans/<名稱>_preview.png）裡不是「範圍外」顏色的格子 ＋ 道路（_roads.png，含斷崖坡道）。
        // 城市長方形裡沒有規劃的山一樣塑形（整個長方形保護會把中央台地切成兩半）。
        float[] dCity = null;
        if (city != null && city.heightMap != null)
        {
            string pn = city.heightMap.name; if (pn.EndsWith("_height")) pn = pn.Substring(0, pn.Length - 7);
            string dir = Path.GetDirectoryName(AssetDatabase.GetAssetPath(city.heightMap)).Replace(Path.DirectorySeparatorChar, '/');
            string pvPath = dir + "/" + pn + "_preview.png", rdPath = dir + "/" + pn + "_roads.png";
            if (File.Exists(pvPath))
            {
                var pv = ReadRGB(pvPath, out int PW, out int PH);
                var rd = File.Exists(rdPath) ? ReadRGB(rdPath, out _, out _) : null;
                var cm = new bool[N]; var o = city.transform.position;
                for (int z = 0; z < r.gh; z++) for (int x = 0; x < r.gw; x++)
                {
                    int px = Mathf.FloorToInt((WorldX(x) - o.x) / 10f), pz = Mathf.FloorToInt((WorldZ(z) - o.z) / 10f);
                    if (px < 0 || pz < 0 || px >= PW || pz >= PH) continue;
                    var c = pv[pz * PW + px];
                    bool outside = c.r == 28 && c.g == 32 && c.b == 40;
                    bool road = rd != null && rd[pz * PW + px].r > 127;
                    cm[z * r.gw + x] = !outside || road;
                }
                dCity = Distance(cm, r.gw, r.gh);
            }
        }
        var route = new bool[N]; bool anyRoute = false;
        var graph = Object.FindFirstObjectByType<ShipRouteGraph>(FindObjectsInactive.Include);
        if (graph != null)
            foreach (var node in graph.GetComponentsInChildren<ShipRouteNode>(true))
                foreach (var nx in node.next)
                {
                    if (nx == null) continue;
                    Vector3 a = node.transform.position, b = nx.transform.position;
                    int steps = Mathf.CeilToInt(Vector3.Distance(a, b) / (cell * 0.5f)) + 1;
                    for (int k = 0; k <= steps; k++)
                    {
                        var p = Vector3.Lerp(a, b, k / (float)steps);
                        int gx = Mathf.RoundToInt((p.x - r.ox) / cell), gz = Mathf.RoundToInt((p.z - r.oz) / cell);
                        if (gx >= 0 && gz >= 0 && gx < r.gw && gz < r.gh) { route[gz * r.gw + gx] = true; anyRoute = true; }
                    }
                }
        var dRoute = anyRoute ? Distance(route, r.gw, r.gh) : null;
        Rect testRect = new Rect(s.mapOrigin.x + s.testMin.x * tile, s.mapOrigin.z + s.testMin.y * tile,
                                 (s.testMax.x - s.testMin.x + 1) * tile, (s.testMax.y - s.testMin.y + 1) * tile);
        var wShape = new float[N]; var wRoute = new float[N]; r.weight = new float[N];
        for (int z = 0; z < r.gh; z++) for (int x = 0; x < r.gw; x++)
        {
            int i = z * r.gw + x;
            float wx = WorldX(x), wz = WorldZ(z);
            float w = inReg[i] ? Smooth(0f, s.regionFade, dIn[i] * cell) : 0f;
            float dCityM;
            if (dCity != null) dCityM = dCity[i] * cell;
            else { float dx = Mathf.Max(cityRect.xMin - wx, 0f, wx - cityRect.xMax), dz = Mathf.Max(cityRect.yMin - wz, 0f, wz - cityRect.yMax); dCityM = Mathf.Sqrt(dx * dx + dz * dz); }
            w *= Smooth(s.cityMargin, s.cityMargin + s.cityFade, dCityM);
            if (s.useTestBox)
            {
                float tx = Mathf.Min(wx - testRect.xMin, testRect.xMax - wx), tz = Mathf.Min(wz - testRect.yMin, testRect.yMax - wz);
                w *= Smooth(0f, s.regionFade, Mathf.Min(tx, tz));
            }
            wShape[i] = w;
            wRoute[i] = dRoute != null ? Smooth(s.routeHalf, s.routeHalf + s.routeFade, dRoute[i] * cell) : 1f;
            r.weight[i] = w * wRoute[i];
        }

        // ── 1. 山的遮罩、地面高度、基準高度 T ──
        // 山 = 高於地面（> floorMax m）的地方。地面就是原圖（0 或 12 m）。
        var mtn = new bool[N]; var notMtn = new bool[N];
        for (int i = 0; i < N; i++) { mtn[i] = r.h0[i] > s.floorMax; notMtn[i] = !mtn[i]; }
        var dFoot = Distance(notMtn, r.gw, r.gh);           // 山裡到山腳的距離（格）
        // 山的半寬：dFoot 在附近（ridgeProbe）的最大值。細長的分隔山脊半寬小，山坡寬度不能超過它，不然兩側的坡碰在一起、山脊被削矮
        var halfW = new float[N];
        {
            int rad = Mathf.Max(1, Mathf.RoundToInt(s.ridgeProbe / cell));
            var tmpM = new float[N];
            for (int z = 0; z < r.gh; z++) for (int x = 0; x < r.gw; x++)
            {
                float m = 0f; int x0 = Mathf.Max(0, x - rad), x1 = Mathf.Min(r.gw - 1, x + rad);
                for (int xx = x0; xx <= x1; xx++) m = Mathf.Max(m, dFoot[z * r.gw + xx]);
                tmpM[z * r.gw + x] = m;
            }
            for (int z = 0; z < r.gh; z++) for (int x = 0; x < r.gw; x++)
            {
                float m = 0f; int z0 = Mathf.Max(0, z - rad), z1 = Mathf.Min(r.gh - 1, z + rad);
                for (int zz = z0; zz <= z1; zz++) m = Mathf.Max(m, tmpM[zz * r.gw + x]);
                halfW[z * r.gw + x] = m * cell;
            }
        }
        // 地面高度：山外就是原圖；山裡用模糊後的「非山」高度（山腳旁地面的高度）
        var floorH = new float[N]; var floorW = new float[N];
        for (int i = 0; i < N; i++) { floorH[i] = mtn[i] ? 0f : r.h0[i]; floorW[i] = mtn[i] ? 0f : 1f; }
        int fr = Mathf.Max(1, Mathf.RoundToInt(600f / cell));
        var fb = new float[N]; var fwb = new float[N];
        BoxBlur(floorH, fb, r.gw, r.gh, fr); BoxBlur(fb, floorH, r.gw, r.gh, fr);
        BoxBlur(floorW, fwb, r.gw, r.gh, fr); BoxBlur(fwb, floorW, r.gw, r.gh, fr);
        for (int i = 0; i < N; i++) floorH[i] = floorW[i] > 1e-4f ? floorH[i] / floorW[i] : s.floorMax;
        // T：原圖高度大半徑模糊（只在山裡取平均，層和層之間變緩坡）
        var T = new float[N]; var tb = new float[N];
        var hm = new float[N]; var mw = new float[N];
        for (int i = 0; i < N; i++) { hm[i] = mtn[i] ? r.h0[i] : 0f; mw[i] = mtn[i] ? 1f : 0f; }
        int br = Mathf.Max(1, Mathf.RoundToInt(s.blur / cell / 2f));
        BoxBlur(hm, tb, r.gw, r.gh, br); BoxBlur(tb, hm, r.gw, r.gh, br);
        BoxBlur(mw, tb, r.gw, r.gh, br); BoxBlur(tb, mw, r.gw, r.gh, br);
        for (int i = 0; i < N; i++) T[i] = mw[i] > 1e-4f ? hm[i] / mw[i] : r.h0[i];

        // ── 2. 山形 ──
        // S：全強度的塑形高度（平滑，沒有原圖的垂直牆）；最後用 wShape 跟原圖混合
        var S = new float[N];
        for (int z = 0; z < r.gh; z++) for (int x = 0; x < r.gw; x++)
        {
            int i = z * r.gw + x;
            if (!mtn[i]) { S[i] = r.h0[i]; continue; }
            float rise = Mathf.Max(T[i] - floorH[i], 0f);
            bool bound = wall[i];
            // 坡寬跟山高成比例；邊界的山更陡
            float slopeW = Mathf.Clamp(rise * (bound ? s.wallSlopeRatio : s.slopeRatio), s.slopeMin, s.slopeMax);
            slopeW = Mathf.Min(slopeW, Mathf.Max(halfW[i] * s.ridgeKeep, cell * 2f));   // 細山脊：坡寬不超過半寬，山頂保持原高
            float qx = WorldX(x) / s.ridgeScale, qz = WorldZ(z) / s.ridgeScale;
            // domain warp：山腳線、山脊不規則（離走廊遠才推）
            float wx2 = qx + (Fbm(qx * 0.5f, qz * 0.5f, s.seed + 3) - 0.5f) * s.ridgeWarp;
            float wz2 = qz + (Fbm(qx * 0.5f + 19.7f, qz * 0.5f + 4.1f, s.seed + 4) - 0.5f) * s.ridgeWarp;
            float rid = Ridged(wx2, wz2, s.seed + 50, 6);
            // 到山腳的距離也加雜訊，山腳線才不是原圖的光滑曲線（只往山裡縮，不會長出遮罩）
            float footN = Fbm(qx * 3f + 7.1f, qz * 3f + 2.2f, s.seed + 9);
            float d = dFoot[i] * cell - footN * s.footNoise * wRoute[i];
            float p = Smooth(0f, slopeW, d);
            p = Mathf.Pow(p, s.slopePow);
            float mtnH = floorH[i] + rise * p * Mathf.Lerp(bound ? s.wallRidgeMin : s.ridgeMin, 1f, rid) * s.peakScale;
            // 邊界：離開山坡之後（p 接近 1）高度不低於 wallCrestMin，稜線不會出現能飛過、走過的缺口
            if (bound) mtnH = Mathf.Max(mtnH, floorH[i] + (s.wallCrestMin - floorH[i]) * p);
            S[i] = mtnH;
        }

        // 純模糊模式：S = 原圖做兩次方框模糊（≈ 高斯），直徑 pureBlur
        if (s.pureBlur > 0f)
        {
            int pr = Mathf.Max(1, Mathf.RoundToInt(s.pureBlur / cell / 2f));
            var tmpB = new float[N];
            BoxBlur(r.h0, tmpB, r.gw, r.gh, pr); BoxBlur(tmpB, S, r.gw, r.gh, pr);
        }

        // ── 3. 平地丘陵（低頻，只往上加；走廊、城市權重 0） ──
        if (s.hills > 0f)
            for (int z = 0; z < r.gh; z++) for (int x = 0; x < r.gw; x++)
            {
                int i = z * r.gw + x;
                if (mtn[i] || wShape[i] <= 0f || wRoute[i] <= 0f) continue;
                float qx = WorldX(x) / s.hillScale + 101.7f, qz = WorldZ(z) / s.hillScale + 53.3f;
                float n = Noise(qx, qz, s.seed + 31) * 0.8f + Noise(qx * 2.3f + 7.7f, qz * 2.3f + 2.9f, s.seed + 32) * 0.2f;
                S[i] += s.hills * Smooth(0.3f, 0.8f, n) * wRoute[i];
            }

        // ── 4. 水力侵蝕（正規化高度），只保留權重 > 0 的地方的變化 ──
        if (s.drops > 0)
        {
            var hn = new float[N];
            for (int i = 0; i < N; i++) hn[i] = (r.h0[i] + wShape[i] * (S[i] - r.h0[i])) / s.terrainHeight;
            var before = (float[])hn.Clone();
            Erode(hn, r.gw, r.gh, Mathf.RoundToInt(s.drops * N / 1e6f), s, wShape);
            for (int i = 0; i < N; i++)
            {
                float er = (hn[i] - before[i]) * s.terrainHeight;
                // 侵蝕在走廊裡（沉積的沖積扇）不留（最後還會再乘 wShape）
                float keepE = mtn[i] ? 1f : wRoute[i];
                S[i] += er * keepE;
            }
        }
        // ── 5. 熱侵蝕：比 talusAngle 陡的地方，把多出來的一半移給較低的鄰格（只在塑形範圍裡） ──
        if (s.talusPasses > 0)
        {
            float tal = Mathf.Tan(s.talusAngle * Mathf.Deg2Rad) * cell;
            var delta = new float[N];
            for (int pass = 0; pass < s.talusPasses; pass++)
            {
                System.Array.Clear(delta, 0, N);
                for (int z = 1; z < r.gh - 1; z++) for (int x = 1; x < r.gw - 1; x++)
                {
                    int i = z * r.gw + x;
                    if (wShape[i] <= 0f) continue;
                    float hi = S[i];
                    int lo = -1; float maxDrop = 0f;
                    int[] nb = { i - 1, i + 1, i - r.gw, i + r.gw };
                    foreach (int j in nb) { float dd = hi - S[j]; if (dd > maxDrop) { maxDrop = dd; lo = j; } }
                    if (lo >= 0 && maxDrop > tal && wShape[lo] > 0f) { float mv = (maxDrop - tal) * 0.5f; delta[i] -= mv; delta[lo] += mv; }
                }
                for (int i = 0; i < N; i++) S[i] += delta[i];
            }
        }

        r.h = new float[N];
        for (int i = 0; i < N; i++)
        {
            if (wall[i] && mtn[i] && dFoot[i] * cell > Mathf.Max(T[i] - floorH[i], 0f) * s.wallSlopeRatio * 1.2f) S[i] = Mathf.Max(S[i], s.wallCrestMin);   // 侵蝕之後再保一次稜線
            S[i] = Mathf.Clamp(S[i], 0f, s.terrainHeight); r.h[i] = r.h0[i] + wShape[i] * (S[i] - r.h0[i]);
        }
        // 可攀爬檢查：從地面（≤ 20 m）出發，只走坡度 ≤ climbMaxSlope 的相鄰格，看最高能到哪
        {
            float tanMax = Mathf.Tan(s.climbMaxSlope * Mathf.Deg2Rad) * cell;
            var seen = new bool[N]; var q = new Queue<int>();
            for (int i = 0; i < N; i++) if (r.h[i] <= 20f) { seen[i] = true; q.Enqueue(i); }
            float top = 0f; int topI = -1;
            while (q.Count > 0)
            {
                int i = q.Dequeue(); int x = i % r.gw, z = i / r.gw;
                if (r.h[i] > top) { top = r.h[i]; topI = i; }
                for (int k = 0; k < 4; k++)
                {
                    int xx = x + (k == 0 ? 1 : k == 1 ? -1 : 0), zz = z + (k == 2 ? 1 : k == 3 ? -1 : 0);
                    if (xx < 0 || zz < 0 || xx >= r.gw || zz >= r.gh) continue;
                    int j = zz * r.gw + xx;
                    if (seen[j] || r.h[j] - r.h[i] > tanMax) continue;
                    seen[j] = true; q.Enqueue(j);
                }
            }
            r.climbTop = top;
            if (topI >= 0) r.climbTopAt = new Vector2(WorldX(topI % r.gw), WorldZ(topI / r.gw));
        }
        r.S = S; r.wS = wShape; r.gray = gray; r.imgW = W; r.imgH = H;

        for (int z = 0; z < r.gh; z += 2) for (int x = 0; x < r.gw; x += 2)
            if (wShape[z * r.gw + x] > 0f && Mathf.Abs(S[z * r.gw + x] - r.h0[z * r.gw + x]) > 0.01f)
                r.tiles.Add(new Vector2Int(Mathf.FloorToInt((WorldX(x) - s.mapOrigin.x) / tile), Mathf.FloorToInt((WorldZ(z) - s.mapOrigin.z) / tile)));
        return r;
    }

    // ───────── 預覽 ─────────

    static void Hillshade(float[] h, int w, int hgt, float cell, int step, Color32[] dst, int dw, int dxo, Color32 tint, float[] weight)
    {
        var L = new Vector3(-1f, 1.2f, 1f).normalized;   // 西北方的光
        for (int z = 0; z < hgt / step; z++) for (int x = 0; x < w / step; x++)
        {
            int gx = x * step, gz = z * step;
            int xa = Mathf.Max(gx - step, 0), xb = Mathf.Min(gx + step, w - 1), za = Mathf.Max(gz - step, 0), zb = Mathf.Min(gz + step, hgt - 1);
            float dhdx = (h[gz * w + xb] - h[gz * w + xa]) / ((xb - xa) * cell);
            float dhdz = (h[zb * w + gx] - h[za * w + gx]) / ((zb - za) * cell);
            var n = new Vector3(-dhdx, 1f, -dhdz).normalized;
            float sh = Mathf.Clamp01(Vector3.Dot(n, L));
            float e = h[gz * w + gx] / 510f;
            float v = (0.25f + 0.75f * sh) * (0.75f + 0.25f * e);
            var c = new Color(v, v, v);
            if (weight != null) c = Color.Lerp(new Color(0.9f, 0.25f, 0.25f) * v, new Color(0.3f, 0.85f, 0.35f) * v, weight[gz * w + gx]);
            dst[z * dw + dxo + x] = c;
        }
    }

    public static string Preview(Settings s)
    {
        if (string.IsNullOrEmpty(s.previewDir)) return "先填預覽圖資料夾";
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var r = Compute(s);
        int step = Mathf.Max(1, Mathf.CeilToInt(Mathf.Max(r.gw, r.gh) / 1100f));
        int pw = r.gw / step, ph = r.gh / step;
        var img = new Color32[(pw * 3 + 20) * ph];
        for (int i = 0; i < img.Length; i++) img[i] = new Color32(20, 20, 20, 255);
        int dw = pw * 3 + 20;
        Hillshade(r.h0, r.gw, r.gh, r.cell, step, img, dw, 0, default, null);
        Hillshade(r.h, r.gw, r.gh, r.cell, step, img, dw, pw + 10, default, null);
        Hillshade(r.h, r.gw, r.gh, r.cell, step, img, dw, pw * 2 + 20, default, r.weight);
        var tex = new Texture2D(dw, ph, TextureFormat.RGBA32, false);
        tex.SetPixels32(img); tex.Apply();
        Directory.CreateDirectory(s.previewDir);
        string path = Path.Combine(s.previewDir, $"shape_{(s.region == "*" ? "AllMap" : s.region.Replace(' ', '_'))}.png");
        File.WriteAllBytes(path, tex.EncodeToPNG());
        DestroyImmediate(tex);
        float maxUp = 0, maxDown = 0;
        for (int i = 0; i < r.h.Length; i++) { float d = r.h[i] - r.h0[i]; maxUp = Mathf.Max(maxUp, d); maxDown = Mathf.Min(maxDown, d); }
        var tl = new List<string>(); foreach (var t in r.tiles) tl.Add($"{t.x}_{t.y}");
        tl.Sort();
        return $"可攀爬檢查：從地面只走 ≤ {s.climbMaxSlope:0}° 的坡，最高到 {r.climbTop:0} m（世界 y {r.climbTop + s.mapOrigin.y:0}，在 {r.climbTopAt}）\n預覽 → {path}\n網格 {r.gw} × {r.gh}（{r.gw * r.cell / 1000f:0.0} × {r.gh * r.cell / 1000f:0.0} km），最多加高 {maxUp:0} m、降低 {-maxDown:0} m；" +
               $"會改到 {r.tiles.Count} 塊：{string.Join(" ", tl)}；{sw.Elapsed.TotalSeconds:0.0} 秒";
    }

    // ───────── 套用 ─────────

    [System.Serializable] class AppliedList { public List<string> keys = new List<string>(); }

    static string Key(Settings s)
    {
        var c = JsonUtility.FromJson<Settings>(JsonUtility.ToJson(s));
        c.previewDir = ""; c.backupDir = "";
        return JsonUtility.ToJson(c);
    }

    /// <summary>用備份資料夾裡的 TerrainData 檔案蓋回去（「減回去」在高度被截到 0／510 m 的地方會失真，所以不用）。</summary>
    public static string Restore(Settings s)
    {
        if (EditorApplication.isPlaying) return "Play 模式中不能改地形";
        if (string.IsNullOrEmpty(s.backupDir) || !Directory.Exists(s.backupDir)) return "備份資料夾不存在";
        int n = 0;
        foreach (var f in Directory.GetFiles(s.backupDir, "*.asset"))
        {
            string dst = "Assets/Terrain/Heightmap/" + Path.GetFileName(f);
            if (!File.Exists(dst)) continue;
            File.Copy(f, dst, true);
            AssetDatabase.ImportAsset(dst, ImportAssetOptions.ForceUpdate);
            n++;
        }
        foreach (var t in Object.FindObjectsByType<Terrain>(FindObjectsInactive.Include, FindObjectsSortMode.None)) t.Flush();
        if (File.Exists(AppliedPath))
        {
            var applied = JsonUtility.FromJson<AppliedList>(File.ReadAllText(AppliedPath));
            applied.keys.Remove(Key(s));
            File.WriteAllText(AppliedPath, JsonUtility.ToJson(applied, true));
        }
        return $"從備份還原 {n} 塊地形（{s.backupDir}）";
    }

    public static string Apply(Settings s)
    {
        const int sign = 1;
        return ApplyImpl(s, sign);
    }

    static string ApplyImpl(Settings s, int sign)
    {
        if (EditorApplication.isPlaying) return "Play 模式中不能改地形";
        var applied = File.Exists(AppliedPath) ? JsonUtility.FromJson<AppliedList>(File.ReadAllText(AppliedPath)) : new AppliedList();
        string key = Key(s);
        bool has = applied.keys.Contains(key);
        if (sign > 0 && has) return "這組參數已經套用過了（要換參數：先用原參數還原）";
        if (sign < 0 && !has) return "這組參數沒有套用過，不能還原";
        if (sign > 0 && string.IsNullOrEmpty(s.backupDir)) return "先填備份資料夾";

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var r = Compute(s);
        float tile = s.mapSize / s.tilesPerSide;
        var terrains = new Dictionary<string, Terrain>();
        foreach (var t in Object.FindObjectsByType<Terrain>(FindObjectsInactive.Include, FindObjectsSortMode.None)) terrains[t.name] = t;

        // 備份
        if (sign > 0)
        {
            Directory.CreateDirectory(s.backupDir);
            AssetDatabase.SaveAssets();
            foreach (var tc in r.tiles)
                if (terrains.TryGetValue($"Tile_{tc.x}_{tc.y}", out var t))
                {
                    string p = AssetDatabase.GetAssetPath(t.terrainData);
                    File.Copy(p, Path.Combine(s.backupDir, Path.GetFileName(p)), true);
                }
        }

        int done = 0;
        try
        {
            foreach (var tc in r.tiles)
            {
                if (!terrains.TryGetValue($"Tile_{tc.x}_{tc.y}", out var t)) continue;
                EditorUtility.DisplayProgressBar("地形塑形", t.name, done / (float)r.tiles.Count);
                var d = t.terrainData;
                int res = d.heightmapResolution;
                var hs = d.GetHeights(0, 0, res, res);
                var o = t.transform.position;
                for (int j = 0; j < res; j++)
                {
                    float wz = o.z + j / (float)(res - 1) * tile;
                    float pz = (wz - r.oz) / r.cell;
                    int z0 = Mathf.Clamp((int)pz, 0, r.gh - 1), z1 = Mathf.Min(z0 + 1, r.gh - 1);
                    float fz = Mathf.Clamp01(pz - z0);
                    if (pz < 0 || pz > r.gh - 1) continue;
                    for (int i = 0; i < res; i++)
                    {
                        float wx = o.x + i / (float)(res - 1) * tile;
                        float px = (wx - r.ox) / r.cell;
                        if (px < 0 || px > r.gw - 1) continue;
                        int x0 = Mathf.Clamp((int)px, 0, r.gw - 1), x1 = Mathf.Min(x0 + 1, r.gw - 1);
                        float fx = Mathf.Clamp01(px - x0);
                        float B(float[] a) => Mathf.Lerp(Mathf.Lerp(a[z0 * r.gw + x0], a[z0 * r.gw + x1], fx), Mathf.Lerp(a[z1 * r.gw + x0], a[z1 * r.gw + x1], fx), fz);
                        float wsb = B(r.wS);
                        if (wsb <= 0f) continue;
                        // 原圖在這個點的精確高度：跟 HeightmapTerrainImporter 一樣，在原解析度上雙線性
                        float ipx = (wx - s.mapOrigin.x) / s.mapSize * (r.imgW - 1), ipz = (wz - s.mapOrigin.z) / s.mapSize * (r.imgH - 1);
                        int ia = Mathf.Clamp((int)ipx, 0, r.imgW - 1), ib = Mathf.Min(ia + 1, r.imgW - 1);
                        int ja = Mathf.Clamp((int)ipz, 0, r.imgH - 1), jb = Mathf.Min(ja + 1, r.imgH - 1);
                        float ifx = ipx - ia, ifz = ipz - ja;
                        float gq = Mathf.Lerp(Mathf.Lerp(r.gray[ja * r.imgW + ia], r.gray[ja * r.imgW + ib], ifx), Mathf.Lerp(r.gray[jb * r.imgW + ia], r.gray[jb * r.imgW + ib], ifx), ifz);
                        float orig = (255f - gq) / 255f * s.terrainHeight;
                        hs[j, i] = Mathf.Clamp01(hs[j, i] + wsb * (B(r.S) - orig) / d.size.y);
                    }
                }
                d.SetHeights(0, 0, hs);
                EditorUtility.SetDirty(d);
                t.Flush();
                done++;
            }
        }
        finally { EditorUtility.ClearProgressBar(); }
        AssetDatabase.SaveAssets();

        if (sign > 0) applied.keys.Add(key); else applied.keys.Remove(key);
        Directory.CreateDirectory(Path.GetDirectoryName(AppliedPath));
        File.WriteAllText(AppliedPath, JsonUtility.ToJson(applied, true));
        AssetDatabase.ImportAsset(AppliedPath);
        string msg = $"{(sign > 0 ? "套用" : "還原")} {done} 塊地形（{s.region}{(s.useTestBox ? $"，測試範圍 {s.testMin}～{s.testMax}" : "")}），{sw.Elapsed.TotalSeconds:0.0} 秒。" +
                     (sign > 0 ? $"備份在 {s.backupDir}。" : "") + "接著要重新填草、重烘 NavMesh。";
        Debug.Log("[地形塑形] " + msg);
        return msg;
    }
}
