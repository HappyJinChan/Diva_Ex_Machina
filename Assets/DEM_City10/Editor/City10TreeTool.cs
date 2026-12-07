// Diva Ex Machina - 城市空地種樹（2026-12-01）
// 選單「Tools/Diva Ex Machina/City10/種樹（Pure Nature 樹和灌木）」打開視窗。
//
// 用 Unity Terrain 的樹（TreeInstance，寫進每塊地形的 TerrainData），樹是 Assets/BK/PureNature 的 prefab（有三層 LOD，最遠一層是面片）。
// Terrain 的樹不走 GPU Resident Drawer，所以 BK/Billboards 沒有 DOTS 變體也沒關係。
// 樹幹碰撞：prefab 有碰撞體的（白樺、松樹、高樹）會跟著 TerrainCollider 產生；橡樹、灌木沒有。種完全城要重烘 NavMesh。
//
// 哪裡可以種（讀城市規劃圖 Data/Plans/<名稱>_height / _roads / _clear / _preview.png，不重新規劃）：
//   · 規劃圖可蓋範圍內（preview 不是範圍外的顏色），不在航線走廊、地標保留地、路面上；
//   · 離建築格子至少「離建築」公尺（樹 15 m、灌木 12 m；外圍 10 m 留給碎石地），離道路格子至少「離道路」公尺；
//   · 坡度不超過「最大坡度」；地形第 1 層泥土（DEM_DryMud）權重小於 0.1；
//   · 樹幹位置（地面往上 0～4 m）沒有障礙物碰撞體（建築、道路…，Terrain 自己的不算）。
// 分布（主角、群組、填充）：
//   · 樹林：世界座標雜訊（「樹林尺度」）取面積「樹林覆蓋率」的區域，中心密、邊緣稀；邊緣多放灌木收邊；
//   · 樹林外：偶爾一棵獨立的樹（主角）或一叢灌木；
//   · 樹種：另一組大尺度雜訊決定每片樹林以哪種為主（橡樹／白樺／松樹），其他種混一點，枯樹很少。
//   · 離建築「離建築」～「離建築 + 漸入距離」之間密度慢慢增加，樹林不會貼著建築切齊。
// 用格子點 + 抖動擺位置，每格的亂數只跟世界座標和種子有關：先試種一小塊、之後種全城，同一塊地的結果一樣。
// 「種樹」會先拿掉範圍內這個工具種的樹再重種；「清除樹」拿掉範圍內的（全城範圍就是全部）。不記 Undo。
//
// DEM 樹木資產（2026-12-01）：Pure Nature 的樹葉比草地鮮豔很多（樹葉貼圖是灰階，顏色全部來自材質的主色、漸層色、色彩變化三個色調）。
// 「建立 / 更新 DEM 樹木資產」把樹葉（BK/Vegetation Leaves）和遠景面片（BK/Billboards）的材質複製到 Trees/Materials/，
// 三個色調照「顏色」參數轉換（色相往目標拉近、飽和度乘倍數、亮度往目標拉近再乘倍數），再做 prefab variant（Trees/<名稱>.prefab）換上複製的材質。
// 顏色每次都從 Pure Nature 原本的材質重算，可以反覆調；樹幹材質沿用原本的。種樹時有 DEM 版本就用 DEM 版本。
// 遠景面片（BK/Billboards）打光跟樹葉 shader 不同，同樣調色後還是比完整模型亮；建立資產後自動「對齊面片顏色」（量測完整模型和面片的平均色，按比例修正面片色調）。
// LOD 交叉淡化（2026-12-01）：面片材質改用 DEM/Tree Billboard（Shaders/TreeBillboard.shader），prefab variant 關掉動畫式淡化、每層設「LOD 淡化寬度」。
// 大小：樹林中心的樹比邊緣大（「樹林中心／邊緣大小」），樹林才有大樹在中間、小樹在外圍的層次。
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace DivaExMachina.City10
{
    public class City10TreeTool : EditorWindow
    {
        const string PrefsKey = "DEM.City10.TreeTool.Settings";
        const string PackDir = "Assets/BK/PureNature/Prefabs/Vegetation/";
        const string PlanDir = City10Baker.Root + "/Data/Plans";
        const string TreeDir = City10Baker.Root + "/Trees";
        const string TreeMatDir = TreeDir + "/Materials";
        static readonly string[] ColorProps = { "_MainColor", "_GradientColor", "_ColorVariation" };

        static readonly string[] Oaks = { "Trees/OakTree01", "Trees/OakTree02", "Trees/OakTree03", "Trees/OakTree04" };
        static readonly string[] Birches = { "Trees/BirchTree01", "Trees/BirchTree02", "Trees/BirchTree03", "Trees/BirchTree04" };
        // b 是積雪版、c 是結霜版，不用
        static readonly string[] Pines = { "Trees/PineTree01", "Trees/PineTree02", "Trees/PineTree03", "Trees/PineTree04" };
        static readonly string[] Talls = { "Trees/TallTree01", "Trees/TallTree02", "Trees/TallTree03" };
        static readonly string[] Deads = { "Trees/OakTreeDead01", "Trees/PineTreeDead01" };
        static readonly string[] Bushes = { "Bushes/Bush01", "Bushes/Bush02", "Bushes/Bush03" };

        [System.Serializable]
        class Settings
        {
            public int seed = 7;
            public Vector2Int areaMin = new Vector2Int(250, 200);     // 規劃圖格子（10 m）
            public Vector2Int areaSize = new Vector2Int(100, 100);
            public float spacing = 7f;                                 // 格子點間距（m）
            public float treeMinBuilding = 15f, bushMinBuilding = 12f, buildingFade = 10f;
            public float roadMargin = 5f;
            public float maxSlope = 28f;
            public float groveScale = 120f, groveCoverage = 0.25f, groveSoft = 0.08f;
            public float groveTreeChance = 0.45f;                      // 樹林中心每個格子點長樹的機率
            public float groveBushInner = 0.12f, groveBushEdge = 0.6f;
            public float loneTreeChance = 0.006f, loneBushChance = 0.01f;
            public float speciesScale = 220f, dominantShare = 0.7f, tallShare = 0.08f, deadShare = 0.02f;
            public float scaleMin = 1.2f, scaleMax = 1.8f;
            public float groveCoreScale = 1.15f, groveEdgeScale = 0.8f;   // 乘在隨機大小上：樹林中心／邊緣
            // 顏色（套到複製的材質）
            public float hueTarget = 0.27f;                            // 0～1（0.27 ≈ 97°，草地量到 92～94°）
            public float hueAmount = 0.6f;                             // 色相往目標拉近多少
            public float satMul = 0.5f, valMul = 0.9f;
            public float valueTarget = 0.55f, valuePull = 0.6f;        // 亮度往目標拉近（各樹種原本亮度差很多：灌木 0.9、橡樹 0.43）
            public float lodFadeWidth = 0.25f;                          // LOD 交叉淡化寬度（每層 LOD 範圍的比例；0 = 直接切換）
        }

        Settings s;
        Vector2 scroll;

        [MenuItem("Tools/Diva Ex Machina/City10/種樹（Pure Nature 樹和灌木）")]
        static void Open() { GetWindow<City10TreeTool>("種樹"); }

        void OnEnable()
        {
            s = new Settings();
            var json = EditorPrefs.GetString(PrefsKey, "");
            if (!string.IsNullOrEmpty(json)) JsonUtility.FromJsonOverwrite(json, s);
        }
        void OnDisable() { EditorPrefs.SetString(PrefsKey, JsonUtility.ToJson(s)); }

        void OnGUI()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.LabelField("範圍（規劃圖格子，1 格 = 10 m）", EditorStyles.boldLabel);
            s.areaMin = EditorGUILayout.Vector2IntField("西南角", s.areaMin);
            s.areaSize = EditorGUILayout.Vector2IntField("大小", s.areaSize);
            if (GUILayout.Button("範圍設成全城")) { var r = FindRegion(); if (r != null) { s.areaMin = r.regionMin; s.areaSize = r.regionSize; } }
            s.seed = EditorGUILayout.IntField("種子", s.seed);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("可以種的地方", EditorStyles.boldLabel);
            s.treeMinBuilding = EditorGUILayout.FloatField("樹離建築（m）", s.treeMinBuilding);
            s.bushMinBuilding = EditorGUILayout.FloatField("灌木離建築（m）", s.bushMinBuilding);
            s.buildingFade = EditorGUILayout.FloatField("離建築的漸入距離（m）", s.buildingFade);
            s.roadMargin = EditorGUILayout.FloatField("離道路（m）", s.roadMargin);
            s.maxSlope = EditorGUILayout.Slider("最大坡度（°）", s.maxSlope, 0f, 60f);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("分布", EditorStyles.boldLabel);
            s.spacing = EditorGUILayout.Slider("格子點間距（m）", s.spacing, 3f, 20f);
            s.groveScale = EditorGUILayout.FloatField("樹林尺度（m）", s.groveScale);
            s.groveCoverage = EditorGUILayout.Slider("樹林覆蓋率", s.groveCoverage, 0f, 1f);
            s.groveSoft = EditorGUILayout.Slider("樹林邊緣軟硬", s.groveSoft, 0.01f, 0.3f);
            s.groveTreeChance = EditorGUILayout.Slider("樹林中心長樹機率", s.groveTreeChance, 0f, 1f);
            s.groveBushInner = EditorGUILayout.Slider("樹林內灌木機率", s.groveBushInner, 0f, 1f);
            s.groveBushEdge = EditorGUILayout.Slider("樹林邊緣灌木機率", s.groveBushEdge, 0f, 1f);
            s.loneTreeChance = EditorGUILayout.Slider("樹林外獨立樹機率", s.loneTreeChance, 0f, 0.1f);
            s.loneBushChance = EditorGUILayout.Slider("樹林外灌木機率", s.loneBushChance, 0f, 0.1f);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("樹種", EditorStyles.boldLabel);
            s.speciesScale = EditorGUILayout.FloatField("樹種斑塊尺度（m）", s.speciesScale);
            s.dominantShare = EditorGUILayout.Slider("主要樹種比例", s.dominantShare, 0f, 1f);
            s.tallShare = EditorGUILayout.Slider("高樹比例", s.tallShare, 0f, 0.5f);
            s.deadShare = EditorGUILayout.Slider("枯樹比例", s.deadShare, 0f, 0.2f);
            s.scaleMin = EditorGUILayout.FloatField("大小（最小倍數）", s.scaleMin);
            s.scaleMax = EditorGUILayout.FloatField("大小（最大倍數）", s.scaleMax);
            s.groveCoreScale = EditorGUILayout.FloatField("樹林中心大小", s.groveCoreScale);
            s.groveEdgeScale = EditorGUILayout.FloatField("樹林邊緣大小", s.groveEdgeScale);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("顏色（DEM 樹木資產）", EditorStyles.boldLabel);
            s.hueTarget = EditorGUILayout.Slider("目標色相（0～1）", s.hueTarget, 0f, 1f);
            s.hueAmount = EditorGUILayout.Slider("色相拉近", s.hueAmount, 0f, 1f);
            s.satMul = EditorGUILayout.Slider("飽和度倍數", s.satMul, 0f, 2f);
            s.valMul = EditorGUILayout.Slider("亮度倍數", s.valMul, 0f, 2f);
            s.valueTarget = EditorGUILayout.Slider("目標亮度", s.valueTarget, 0f, 1f);
            s.valuePull = EditorGUILayout.Slider("亮度拉近", s.valuePull, 0f, 1f);
            s.lodFadeWidth = EditorGUILayout.Slider("LOD 淡化寬度", s.lodFadeWidth, 0f, 1f);
            if (GUILayout.Button("建立 / 更新 DEM 樹木資產（含顏色）")) BuildAssets(s);
            if (GUILayout.Button("只對齊面片顏色")) MatchBillboards();

            EditorGUILayout.Space();
            if (GUILayout.Button("種樹（範圍內，先清掉這個工具種過的）", GUILayout.Height(28))) Plant(s);
            if (GUILayout.Button("清除樹（範圍內）")) Clear(s);
            EditorGUILayout.EndScrollView();
        }

        // ───────── 資料 ─────────

        static City10Region FindRegion() { return FindFirstObjectByType<City10Region>(FindObjectsInactive.Include); }

        class Plan
        {
            public int nx, ny;
            public bool[] building, road, blocked;      // blocked = 範圍外、航線走廊、地標保留地
            public Vector3 origin;
        }

        static Plan LoadPlan(City10Region r)
        {
            string name = r.heightMap.name;
            if (name.EndsWith("_height")) name = name.Substring(0, name.Length - "_height".Length);
            Texture2D Load(string suffix)
            {
                string p = $"{PlanDir}/{name}{suffix}.png";
                if (!File.Exists(p)) throw new System.Exception("讀不到規劃圖 " + p);
                var t = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
                t.LoadImage(File.ReadAllBytes(p));
                return t;
            }
            var h = Load("_height"); var rd = Load("_roads"); var cl = Load("_clear"); var pv = Load("_preview");
            var plan = new Plan { nx = h.width, ny = h.height, origin = r.transform.position };
            int n = plan.nx * plan.ny;
            plan.building = new bool[n]; plan.road = new bool[n]; plan.blocked = new bool[n];
            var hp = h.GetPixels32(); var rp = rd.GetPixels32(); var cp = cl.GetPixels32(); var pp = pv.GetPixels32();
            for (int i = 0; i < n; i++)
            {
                plan.building[i] = hp[i].r > 0;
                plan.road[i] = rp[i].r > 127;
                bool outside = pp[i].r == 28 && pp[i].g == 32 && pp[i].b == 40;
                bool corridor = pp[i].r == 40 && pp[i].g == 70 && pp[i].b == 52;
                plan.blocked[i] = outside || corridor || cp[i].r > 127;
            }
            DestroyImmediate(h); DestroyImmediate(rd); DestroyImmediate(cl); DestroyImmediate(pv);
            return plan;
        }

        // 點到某種格子（建築或道路）最近的距離（m），只找 maxDist 以內，找不到回傳 maxDist
        static float DistToCells(Plan p, bool[] mask, float wx, float wz, float maxDist)
        {
            float lx = (wx - p.origin.x) / 10f, lz = (wz - p.origin.z) / 10f;
            int r = Mathf.CeilToInt(maxDist / 10f) + 1;
            int cx = Mathf.FloorToInt(lx), cz = Mathf.FloorToInt(lz);
            float best = maxDist * maxDist;
            for (int z = cz - r; z <= cz + r; z++)
            {
                if (z < 0 || z >= p.ny) continue;
                for (int x = cx - r; x <= cx + r; x++)
                {
                    if (x < 0 || x >= p.nx || !mask[z * p.nx + x]) continue;
                    float dx = Mathf.Max(x - lx, 0f, lx - (x + 1)) * 10f;
                    float dz = Mathf.Max(z - lz, 0f, lz - (z + 1)) * 10f;
                    best = Mathf.Min(best, dx * dx + dz * dz);
                }
            }
            return Mathf.Sqrt(best);
        }

        // ───────── 雜訊、亂數（跟 City10GrassTool 同一個 value noise） ─────────

        static float Frac(float v) { return v - Mathf.Floor(v); }
        static float Hash21(float px, float py)
        {
            px = Frac(px * 123.34f); py = Frac(py * 456.21f);
            float dd = px * (px + 45.32f) + py * (py + 45.32f);
            px += dd; py += dd;
            return Frac(px * py);
        }
        static float ValueNoise(float x, float y)
        {
            float ix = Mathf.Floor(x), iy = Mathf.Floor(y), fx = x - ix, fy = y - iy;
            float ux = fx * fx * (3f - 2f * fx), uy = fy * fy * (3f - 2f * fy);
            float a = Hash21(ix, iy), b = Hash21(ix + 1, iy), c = Hash21(ix, iy + 1), d = Hash21(ix + 1, iy + 1);
            return Mathf.Lerp(Mathf.Lerp(a, b, ux), Mathf.Lerp(c, d, ux), uy);
        }
        static float GroveNoise(Settings s, float wx, float wz)
        {
            float qx = wx / s.groveScale + s.seed * 17.3f, qz = wz / s.groveScale + s.seed * 5.9f;
            return ValueNoise(qx, qz) * 0.6f + ValueNoise(qx * 2.3f + 41.7f, qz * 2.3f + 13.1f) * 0.28f
                 + ValueNoise(qx * 5.1f + 7.7f, qz * 5.1f + 91.3f) * 0.12f;
        }
        static float SpeciesNoise(Settings s, float wx, float wz)
        {
            float qx = wx / s.speciesScale + s.seed * 3.1f + 200f, qz = wz / s.speciesScale + s.seed * 7.7f + 50f;
            return ValueNoise(qx, qz) * 0.75f + ValueNoise(qx * 2.7f + 3.3f, qz * 2.7f + 8.1f) * 0.25f;
        }

        // 每個格子點自己的亂數（只跟格子座標、種子有關）
        struct Rng
        {
            uint state;
            public Rng(int gx, int gz, int seed)
            {
                unchecked
                {
                    state = (uint)gx * 73856093u ^ (uint)gz * 19349663u ^ (uint)seed * 83492791u;
                    if (state == 0) state = 1;
                    Next(); Next();
                }
            }
            public float Next()
            {
                unchecked { state ^= state << 13; state ^= state >> 17; state ^= state << 5; }
                return (state & 0xFFFFFF) / 16777216f;
            }
        }

        // 樹林覆蓋率 → 雜訊門檻（取樣算分位數）
        static float GroveThreshold(Settings s)
        {
            var v = new List<float>(20000);
            var rng = new Rng(11, 23, s.seed);
            for (int i = 0; i < 20000; i++) v.Add(GroveNoise(s, rng.Next() * 50000f, rng.Next() * 50000f));
            v.Sort();
            int k = Mathf.Clamp(Mathf.RoundToInt((1f - s.groveCoverage) * (v.Count - 1)), 0, v.Count - 1);
            return v[k];
        }

        // ───────── 地形 ─────────

        class TerrainInfo
        {
            public Terrain t;
            public TerrainData d;
            public Rect rect;
            public float[,,] alpha;
            public int mudLayer = -1;
            public List<TreeInstance> trees;
            public Dictionary<GameObject, int> protoIndex;
            public List<TreePrototype> protos;
            public bool changed;
        }

        static List<TerrainInfo> CollectTerrains(Rect area)
        {
            var list = new List<TerrainInfo>();
            foreach (var t in FindObjectsByType<Terrain>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                var d = t.terrainData;
                if (d == null) continue;
                var p = t.transform.position;
                var r = new Rect(p.x, p.z, d.size.x, d.size.z);
                if (!r.Overlaps(area)) continue;
                list.Add(new TerrainInfo { t = t, d = d, rect = r });
            }
            return list;
        }

        static TerrainInfo FindTerrain(List<TerrainInfo> list, float wx, float wz)
        {
            foreach (var ti in list) if (ti.rect.Contains(new Vector2(wx, wz))) return ti;
            return null;
        }

        static void PrepareTrees(TerrainInfo ti)
        {
            if (ti.trees != null) return;
            ti.trees = new List<TreeInstance>(ti.d.treeInstances);
            ti.protos = new List<TreePrototype>(ti.d.treePrototypes);
            ti.protoIndex = new Dictionary<GameObject, int>();
            for (int i = 0; i < ti.protos.Count; i++) if (ti.protos[i].prefab != null && !ti.protoIndex.ContainsKey(ti.protos[i].prefab)) ti.protoIndex[ti.protos[i].prefab] = i;
        }

        static bool IsOurs(TerrainInfo ti, int proto)
        {
            if (proto < 0 || proto >= ti.protos.Count || ti.protos[proto].prefab == null) return false;
            string path = AssetDatabase.GetAssetPath(ti.protos[proto].prefab);
            return path.StartsWith(PackDir) || path.StartsWith(TreeDir + "/");
        }

        // 拿掉範圍內這個工具種的樹，再把沒用到的 Pure Nature prototype 拿掉（重排索引）
        static int RemoveOurs(TerrainInfo ti, Rect area)
        {
            PrepareTrees(ti);
            int removed = 0;
            var keep = new List<TreeInstance>(ti.trees.Count);
            var size = ti.d.size;
            foreach (var tr in ti.trees)
            {
                var w = new Vector2(ti.rect.x + tr.position.x * size.x, ti.rect.y + tr.position.z * size.z);
                if (IsOurs(ti, tr.prototypeIndex) && area.Contains(w)) { removed++; continue; }
                keep.Add(tr);
            }
            ti.trees = keep;
            if (removed > 0) ti.changed = true;
            return removed;
        }

        static void CompactPrototypes(TerrainInfo ti)
        {
            var used = new bool[ti.protos.Count];
            foreach (var tr in ti.trees) if (tr.prototypeIndex >= 0 && tr.prototypeIndex < used.Length) used[tr.prototypeIndex] = true;
            var remap = new int[ti.protos.Count];
            var np = new List<TreePrototype>();
            for (int i = 0; i < ti.protos.Count; i++)
            {
                if (!used[i] && IsOurs(ti, i)) { remap[i] = -1; continue; }
                remap[i] = np.Count; np.Add(ti.protos[i]);
            }
            for (int i = 0; i < ti.trees.Count; i++) { var tr = ti.trees[i]; tr.prototypeIndex = remap[tr.prototypeIndex]; ti.trees[i] = tr; }
            ti.protos = np;
        }

        static void Commit(TerrainInfo ti)
        {
            if (!ti.changed) return;
            CompactPrototypes(ti);
            // 先清空實例再換 prototype（prototype 變少時舊實例的索引會超出範圍）
            ti.d.SetTreeInstances(new TreeInstance[0], false);
            ti.d.treePrototypes = ti.protos.ToArray();
            ti.d.RefreshPrototypes();
            ti.d.SetTreeInstances(ti.trees.ToArray(), true);
            EditorUtility.SetDirty(ti.d);
            ti.t.Flush();
        }

        static int Proto(TerrainInfo ti, GameObject prefab)
        {
            PrepareTrees(ti);
            if (ti.protoIndex.TryGetValue(prefab, out int i)) return i;
            ti.protos.Add(new TreePrototype { prefab = prefab, bendFactor = 0f });
            i = ti.protos.Count - 1;
            ti.protoIndex[prefab] = i;
            return i;
        }

        static float MudWeight(TerrainInfo ti, float wx, float wz)
        {
            if (ti.alpha == null)
            {
                var layers = ti.d.terrainLayers;
                for (int i = 0; i < layers.Length; i++) if (layers[i] != null && layers[i].name.Contains("DryMud")) ti.mudLayer = i;
                int res = ti.d.alphamapResolution;
                ti.alpha = ti.mudLayer >= 0 ? ti.d.GetAlphamaps(0, 0, res, res) : new float[0, 0, 0];
            }
            if (ti.mudLayer < 0) return 0f;
            int ar = ti.d.alphamapResolution;
            int ax = Mathf.Clamp(Mathf.FloorToInt((wx - ti.rect.x) / ti.rect.width * ar), 0, ar - 1);
            int az = Mathf.Clamp(Mathf.FloorToInt((wz - ti.rect.y) / ti.rect.height * ar), 0, ar - 1);
            float m = 0f;   // 附近 3×3 取最大，邊緣不要剛好擦到
            for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int x = Mathf.Clamp(ax + dx, 0, ar - 1), z = Mathf.Clamp(az + dz, 0, ar - 1);
                    m = Mathf.Max(m, ti.alpha[z, x, ti.mudLayer]);
                }
            return m;
        }

        // ───────── 種樹 ─────────

        static GameObject[] LoadSet(string[] names)
        {
            var list = new List<GameObject>();
            foreach (var n in names)
            {
                var g = AssetDatabase.LoadAssetAtPath<GameObject>(TreeDir + "/" + Path.GetFileName(n) + ".prefab");   // 有 DEM 版本就用
                if (g == null) g = AssetDatabase.LoadAssetAtPath<GameObject>(PackDir + n + ".prefab");
                if (g == null) Debug.LogWarning("[種樹] 找不到 " + PackDir + n + ".prefab");
                else list.Add(g);
            }
            return list.ToArray();
        }

        static Rect AreaRect(Plan p, Settings s)
        {
            return new Rect(p.origin.x + s.areaMin.x * 10f, p.origin.z + s.areaMin.y * 10f, s.areaSize.x * 10f, s.areaSize.y * 10f);
        }

        static void Plant(Settings s)
        {
            if (EditorApplication.isPlaying) { Debug.LogWarning("[種樹] Play 模式中不能種樹"); return; }
            var region = FindRegion();
            if (region == null || region.heightMap == null) { Debug.LogError("[種樹] 場景裡找不到 City10Region（或沒有高度圖）"); return; }
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var plan = LoadPlan(region);
            var area = AreaRect(plan, s);
            var terrains = CollectTerrains(area);
            int removed = 0;
            foreach (var ti in terrains) removed += RemoveOurs(ti, area);

            var oaks = LoadSet(Oaks); var birches = LoadSet(Birches); var pines = LoadSet(Pines);
            var talls = LoadSet(Talls); var deads = LoadSet(Deads); var bushes = LoadSet(Bushes);
            var dominants = new[] { oaks, birches, pines };
            float thr = GroveThreshold(s);
            Physics.SyncTransforms();
            var buf = new Collider[16];
            int mask = (1 << 0) | (1 << 7) | (1 << 13) | (1 << 14);   // 跟 City10GrassTool 的「障礙物的層」預設一樣

            var counts = new Dictionary<string, int> { { "橡樹", 0 }, { "白樺", 0 }, { "松樹", 0 }, { "高樹", 0 }, { "枯樹", 0 }, { "灌木", 0 } };
            int skipPlan = 0, skipBuilding = 0, skipSlope = 0, skipMud = 0, skipHit = 0;
            float sp = s.spacing;
            int gx0 = Mathf.FloorToInt(area.xMin / sp), gz0 = Mathf.FloorToInt(area.yMin / sp);
            int gx1 = Mathf.CeilToInt(area.xMax / sp), gz1 = Mathf.CeilToInt(area.yMax / sp);
            int rows = gz1 - gz0 + 1;

            try
            {
                for (int gz = gz0; gz <= gz1; gz++)
                {
                    if ((gz - gz0) % 20 == 0 && EditorUtility.DisplayCancelableProgressBar("種樹", $"{gz - gz0} / {rows} 列", (gz - gz0) / (float)rows)) break;
                    for (int gx = gx0; gx <= gx1; gx++)
                    {
                        var rng = new Rng(gx, gz, s.seed);
                        float wx = (gx + 0.15f + rng.Next() * 0.7f) * sp;
                        float wz = (gz + 0.15f + rng.Next() * 0.7f) * sp;
                        if (!area.Contains(new Vector2(wx, wz))) continue;

                        // 先決定這一點要不要長、長什麼（便宜的先算）
                        float g = GroveNoise(s, wx, wz);
                        float inGrove = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(thr, thr + s.groveSoft, g));
                        float edge = Mathf.Clamp01(inGrove * (1f - inGrove) * 4f);
                        float pTree = inGrove * s.groveTreeChance + (inGrove < 0.05f ? s.loneTreeChance : 0f);
                        float pBush = inGrove * s.groveBushInner + edge * s.groveBushEdge + (inGrove < 0.05f ? s.loneBushChance : 0f);
                        float roll = rng.Next();
                        bool tree = roll < pTree;
                        bool bush = !tree && roll < pTree + pBush * (1f - pTree);
                        if (!tree && !bush) continue;

                        int cx = Mathf.FloorToInt((wx - plan.origin.x) / 10f), cz = Mathf.FloorToInt((wz - plan.origin.z) / 10f);
                        if (cx < 0 || cz < 0 || cx >= plan.nx || cz >= plan.ny) { skipPlan++; continue; }
                        int ci = cz * plan.nx + cx;
                        if (plan.blocked[ci] || plan.road[ci] || plan.building[ci]) { skipPlan++; continue; }
                        if (DistToCells(plan, plan.road, wx, wz, s.roadMargin) < s.roadMargin) { skipPlan++; continue; }
                        float minB = tree ? s.treeMinBuilding : s.bushMinBuilding;
                        float dB = DistToCells(plan, plan.building, wx, wz, minB + s.buildingFade);
                        if (dB < minB) { skipBuilding++; continue; }
                        if (s.buildingFade > 0f && rng.Next() > Mathf.InverseLerp(minB, minB + s.buildingFade, dB)) { skipBuilding++; continue; }

                        var ti = FindTerrain(terrains, wx, wz);
                        if (ti == null) { skipPlan++; continue; }
                        float nx = (wx - ti.rect.x) / ti.rect.width, nz = (wz - ti.rect.y) / ti.rect.height;
                        if (ti.d.GetSteepness(nx, nz) > s.maxSlope) { skipSlope++; continue; }
                        if (MudWeight(ti, wx, wz) > 0.1f) { skipMud++; continue; }
                        float gy = ti.t.transform.position.y + ti.d.GetInterpolatedHeight(nx, nz);
                        int hits = Physics.OverlapBoxNonAlloc(new Vector3(wx, gy + 2.2f, wz), new Vector3(1.5f, 2f, 1.5f), buf, Quaternion.identity, mask, QueryTriggerInteraction.Ignore);
                        bool blocked = false;
                        for (int h = 0; h < hits; h++) if (!(buf[h] is TerrainCollider)) { blocked = true; break; }
                        if (blocked) { skipHit++; continue; }

                        // 樹種
                        GameObject prefab; string kind;
                        if (bush) { prefab = bushes[Mathf.Min((int)(rng.Next() * bushes.Length), bushes.Length - 1)]; kind = "灌木"; }
                        else
                        {
                            float sn = SpeciesNoise(s, wx, wz);
                            int dom = sn < 0.42f ? 0 : sn < 0.62f ? 1 : 2;
                            float k = rng.Next();
                            GameObject[] set;
                            if (k < s.deadShare) { set = deads; kind = "枯樹"; }
                            else if (k < s.deadShare + s.tallShare) { set = talls; kind = "高樹"; }
                            else
                            {
                                int sp2 = rng.Next() < s.dominantShare ? dom : (dom + 1 + (int)(rng.Next() * 2f)) % 3;
                                set = dominants[sp2]; kind = sp2 == 0 ? "橡樹" : sp2 == 1 ? "白樺" : "松樹";
                            }
                            prefab = set[Mathf.Min((int)(rng.Next() * set.Length), set.Length - 1)];
                        }
                        float sc = Mathf.Lerp(s.scaleMin, s.scaleMax, rng.Next());
                        if (inGrove >= 0.05f) sc *= Mathf.Lerp(s.groveEdgeScale, s.groveCoreScale, inGrove);
                        var inst = new TreeInstance
                        {
                            position = new Vector3(nx, 0f, nz),
                            prototypeIndex = Proto(ti, prefab),
                            heightScale = sc,
                            widthScale = sc * Mathf.Lerp(0.95f, 1.05f, rng.Next()),
                            rotation = rng.Next() * Mathf.PI * 2f,
                            color = Color.white,
                            lightmapColor = Color.white,
                        };
                        ti.trees.Add(inst);
                        ti.changed = true;
                        counts[kind]++;
                    }
                }
                foreach (var ti in terrains) Commit(ti);
                AssetDatabase.SaveAssets();
            }
            finally { EditorUtility.ClearProgressBar(); }

            int total = 0; foreach (var c in counts.Values) total += c;
            var parts = new List<string>(); foreach (var kv in counts) parts.Add($"{kv.Key} {kv.Value}");
            Debug.Log($"[種樹] 範圍 {area.width / 1000f:0.##} × {area.height / 1000f:0.##} km（格子 {s.areaMin} 起 {s.areaSize}），種了 {total} 棵：{string.Join("、", parts)}；" +
                      $"先清掉舊的 {removed} 棵；略過：規劃圖 {skipPlan}、離建築太近 {skipBuilding}、坡度 {skipSlope}、泥土地 {skipMud}、碰撞體 {skipHit}；" +
                      $"樹林門檻 {thr:0.000}；{sw.Elapsed.TotalSeconds:0.0} 秒");
        }

        static void Clear(Settings s)
        {
            if (EditorApplication.isPlaying) { Debug.LogWarning("[種樹] Play 模式中不能清除"); return; }
            var region = FindRegion();
            if (region == null || region.heightMap == null) { Debug.LogError("[種樹] 場景裡找不到 City10Region"); return; }
            var plan = LoadPlan(region);
            var area = AreaRect(plan, s);
            int removed = 0;
            var terrains = CollectTerrains(area);
            foreach (var ti in terrains) removed += RemoveOurs(ti, area);
            foreach (var ti in terrains) Commit(ti);
            AssetDatabase.SaveAssets();
            Debug.Log($"[種樹] 清除 {removed} 棵（範圍 {area.width / 1000f:0.##} × {area.height / 1000f:0.##} km）");
        }

        // ───────── DEM 樹木資產（複製材質、調色、prefab variant） ─────────

        static Color ConvertColor(Settings s, Color c)
        {
            Color.RGBToHSV(c, out float h, out float sat, out float v);
            float d = Mathf.Repeat(s.hueTarget - h + 0.5f, 1f) - 0.5f;   // 最短的色相差
            h = Mathf.Repeat(h + d * s.hueAmount, 1f);
            v = Mathf.Lerp(v, s.valueTarget, s.valuePull) * s.valMul;
            var o = Color.HSVToRGB(h, Mathf.Clamp01(sat * s.satMul), v, true);
            o.a = c.a;
            return o;
        }

        static void BuildAssets(Settings s)
        {
            if (EditorApplication.isPlaying) { Debug.LogWarning("[種樹] Play 模式中不能建立資產"); return; }
            if (!AssetDatabase.IsValidFolder(TreeDir)) AssetDatabase.CreateFolder(City10Baker.Root, "Trees");
            if (!AssetDatabase.IsValidFolder(TreeMatDir)) AssetDatabase.CreateFolder(TreeDir, "Materials");
            var copies = new Dictionary<Material, Material>();
            var usedNames = new Dictionary<string, Material>();
            int prefabs = 0;
            var all = new List<string>();
            foreach (var set in new[] { Oaks, Birches, Pines, Talls, Deads, Bushes }) all.AddRange(set);
            var billboardShader = Shader.Find("DEM/Tree Billboard");
            if (billboardShader == null) Debug.LogWarning("[種樹] 找不到 DEM/Tree Billboard，面片沿用 BK/Billboards（不會淡化）");
            try
            {
                for (int i = 0; i < all.Count; i++)
                {
                    EditorUtility.DisplayProgressBar("DEM 樹木資產", all[i], i / (float)all.Count);
                    var src = AssetDatabase.LoadAssetAtPath<GameObject>(PackDir + all[i] + ".prefab");
                    if (src == null) { Debug.LogWarning("[種樹] 找不到 " + PackDir + all[i] + ".prefab"); continue; }
                    var inst = (GameObject)PrefabUtility.InstantiatePrefab(src);
                    try
                    {
                        foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
                        {
                            var mats = r.sharedMaterials;
                            bool changed = false;
                            for (int k = 0; k < mats.Length; k++)
                            {
                                var m = mats[k];
                                if (m == null) continue;
                                if (m.shader.name != "BK/Vegetation Leaves" && m.shader.name != "BK/Billboards") continue;
                                if (!copies.TryGetValue(m, out var copy))
                                {
                                    string name = m.name;
                                    if (usedNames.TryGetValue(name, out var other) && other != m) name += "_" + (m.shader.name == "BK/Billboards" ? "BB" : "Leaves");
                                    usedNames[name] = m;
                                    string path = $"{TreeMatDir}/DEM_{name}.mat";
                                    copy = AssetDatabase.LoadAssetAtPath<Material>(path);
                                    if (copy == null) { copy = new Material(m); AssetDatabase.CreateAsset(copy, path); }
                                    else { copy.shader = m.shader; copy.CopyPropertiesFromMaterial(m); }
                                    // 面片改用有 LOD 交叉淡化的 DEM/Tree Billboard（BK/Billboards 的淡化沒編進去）
                                    if (m.shader.name == "BK/Billboards" && billboardShader != null) copy.shader = billboardShader;
                                    foreach (var p in ColorProps) if (copy.HasProperty(p)) copy.SetColor(p, ConvertColor(s, m.GetColor(p)));
                                    EditorUtility.SetDirty(copy);
                                    copies[m] = copy;
                                }
                                mats[k] = copy; changed = true;
                            }
                            if (changed) r.sharedMaterials = mats;
                        }
                        // LOD 交叉淡化：Terrain 的樹不吃動畫式淡化，要用照距離算的淡化寬度（研究紀錄 note/RESEARCH.md 2026-12-01 LOD 跳變）
                        var lg = inst.GetComponent<LODGroup>();
                        if (lg != null)
                        {
                            lg.fadeMode = LODFadeMode.CrossFade;
                            lg.animateCrossFading = false;
                            var lods = lg.GetLODs();
                            for (int k = 0; k < lods.Length; k++) lods[k].fadeTransitionWidth = k < lods.Length - 1 ? s.lodFadeWidth : 0f;   // 最後一層（面片）到消失不淡化
                            lg.SetLODs(lods);
                        }
                        PrefabUtility.SaveAsPrefabAsset(inst, $"{TreeDir}/{Path.GetFileName(all[i])}.prefab");
                        prefabs++;
                    }
                    finally { DestroyImmediate(inst); }
                }
                AssetDatabase.SaveAssets();
            }
            finally { EditorUtility.ClearProgressBar(); }
            MatchBillboards();
            Debug.Log($"[種樹] DEM 樹木資產：{prefabs} 個 prefab variant、{copies.Count} 個材質 → {TreeDir}（色相 {s.hueTarget * 360f:0}° 拉近 {s.hueAmount:0.##}、飽和度 ×{s.satMul:0.##}、亮度往 {s.valueTarget:0.##} 拉近 {s.valuePull:0.##} 再 ×{s.valMul:0.##}）");
        }

        // ───────── 遠景面片顏色對齊完整模型（2026-12-01） ─────────
        // BK/Billboards 的打光跟樹葉 shader 不同，套同一套色調轉換後面片還是比完整模型亮很多（白樺最明顯），一切換就跳色。
        // 做法：每種樹在空中擺一棵（場景的太陽照得到、地面和霧不影響），在 LOD 切換的距離附近，
        // 分別強制畫完整模型（LOD0）和面片（最後一層），用「有樹 − 沒樹」找出樹冠像素，量平均色，
        // 按比例修正面片材質的色調（樹葉三個 + 樹幹），每輪走比例的 0.6 次方，最多 8 輪，用誤差最小的那一輪。兩個仰角（平視、往下 35°）取平均。相機開後處理（跟遊戲看到的一樣）。
        // 面片材質是每個 prefab 各一個，所以每個 prefab 各自對齊。顏色從 BuildAssets 重算後才對齊，所以每次建立資產都會重跑。

        const int MatchRes = 256;

        static Vector3 MeanColor(Color[] img, Color[] bg, out int count)
        {
            Vector3 m = Vector3.zero; count = 0;
            for (int i = 0; i < img.Length; i++)
            {
                var a = img[i]; var b = bg[i];
                if (Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) + Mathf.Abs(a.b - b.b) < 0.06f) continue;
                m += new Vector3(a.r, a.g, a.b); count++;
            }
            return count > 0 ? m / count : Vector3.zero;
        }

        public static void MatchBillboards()
        {
            if (EditorApplication.isPlaying) { Debug.LogWarning("[種樹] Play 模式中不能對齊面片顏色"); return; }
            var names = new List<string>();
            foreach (var set in new[] { Oaks, Birches, Pines, Talls, Deads, Bushes }) foreach (var n in set) names.Add(Path.GetFileName(n));
            var root = new GameObject("__BillboardMatch") { hideFlags = HideFlags.DontSave };
            root.transform.position = new Vector3(0f, 1500f, 0f);
            var camGo = new GameObject("cam") { hideFlags = HideFlags.DontSave };
            camGo.transform.SetParent(root.transform, false);
            camGo.tag = "MainCamera";
            var cam = camGo.AddComponent<Camera>();
            var acd = camGo.AddComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
            acd.renderPostProcessing = true;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.5f, 0.5f, 0.55f);
            var rt = new RenderTexture(MatchRes, MatchRes, 24);
            cam.targetTexture = rt;
            var tx = new Texture2D(MatchRes, MatchRes, TextureFormat.RGB24, false);
            var log = new List<string>();
            var done = new HashSet<Material>();
            Color[] Grab()
            {
                cam.Render(); cam.Render();
                RenderTexture.active = rt; tx.ReadPixels(new Rect(0, 0, MatchRes, MatchRes), 0, 0); tx.Apply(); RenderTexture.active = null;
                return tx.GetPixels();
            }
            try
            {
                for (int i = 0; i < names.Count; i++)
                {
                    EditorUtility.DisplayProgressBar("對齊面片顏色", names[i], i / (float)names.Count);
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{TreeDir}/{names[i]}.prefab");
                    if (prefab == null) continue;
                    var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                    inst.hideFlags = HideFlags.DontSave;
                    inst.transform.SetParent(root.transform, false);
                    try
                    {
                        var lg = inst.GetComponent<LODGroup>();
                        if (lg == null) continue;
                        var lods = lg.GetLODs();
                        int last = lods.Length - 1;
                        Material bb = null;
                        foreach (var r in lods[last].renderers) foreach (var m in r.sharedMaterials) if (m != null && m.shader.name == "BK/Billboards") bb = m;
                        if (bb == null || !AssetDatabase.GetAssetPath(bb).StartsWith(TreeMatDir) || !done.Add(bb)) continue;

                        var b = new Bounds(inst.transform.position, Vector3.zero);
                        foreach (var r in lods[0].renderers) if (r != null) b.Encapsulate(r.bounds);
                        float size = Mathf.Max(b.size.y, Mathf.Max(b.size.x, b.size.z));
                        float dist = size / (2f * Mathf.Tan(27.5f * Mathf.Deg2Rad) * 0.18f);   // 遊戲 FOV 55° 時差不多在 LOD 切換點
                        cam.fieldOfView = 2f * Mathf.Atan(size * 0.6f / dist) * Mathf.Rad2Deg;
                        cam.nearClipPlane = 0.5f; cam.farClipPlane = dist * 3f;

                        // 修正的色調：樹葉三個 + 樹幹（枯樹的面片只有樹幹色）
                        var props = new List<string>(ColorProps) { "_TrunkColor" };
                        props.RemoveAll(q => !bb.HasProperty(q));
                        var start = new Color[props.Count];
                        for (int q = 0; q < props.Count; q++) start[q] = bb.GetColor(props[q]);
                        Color[] bestCols = (Color[])start.Clone(); float bestErr = float.MaxValue;
                        Vector3 ratio = Vector3.one; string first = "", bestLine = "";
                        for (int it = 0; it < 8; it++)
                        {
                            Vector3 sumA = Vector3.zero, sumB = Vector3.zero;
                            foreach (float pitch in new[] { 5f, 35f })
                            {
                                var dir = new Vector3(0f, Mathf.Sin(pitch * Mathf.Deg2Rad), -Mathf.Cos(pitch * Mathf.Deg2Rad));
                                cam.transform.position = b.center + dir * dist;
                                cam.transform.LookAt(b.center);
                                inst.SetActive(false); var bg = Grab(); inst.SetActive(true);
                                lg.ForceLOD(0); var a = MeanColor(Grab(), bg, out _);
                                lg.ForceLOD(last); var c = MeanColor(Grab(), bg, out _);
                                sumA += a; sumB += c;
                            }
                            lg.ForceLOD(-1);
                            var A = sumA / 2f; var B = sumB / 2f;
                            string line = $"完整 ({A.x:0.000},{A.y:0.000},{A.z:0.000}) 面片 ({B.x:0.000},{B.y:0.000},{B.z:0.000})";
                            if (it == 0) first = line;
                            float err = Mathf.Abs(A.x - B.x) + Mathf.Abs(A.y - B.y) + Mathf.Abs(A.z - B.z);
                            if (err < bestErr) { bestErr = err; bestLine = line; for (int q = 0; q < props.Count; q++) bestCols[q] = bb.GetColor(props[q]); }
                            if (B.x <= 0f || B.y <= 0f || B.z <= 0f || err < 0.006f) break;
                            // 只走 0.6 次方：小數值的通道直接乘全比例會修過頭
                            ratio = new Vector3(Mathf.Pow(A.x / B.x, 0.6f), Mathf.Pow(A.y / B.y, 0.6f), Mathf.Pow(A.z / B.z, 0.6f));
                            foreach (var p in props)
                            {
                                var col = bb.GetColor(p);
                                bb.SetColor(p, new Color(col.r * ratio.x, col.g * ratio.y, col.b * ratio.z, col.a));
                            }
                        }
                        for (int q = 0; q < props.Count; q++) bb.SetColor(props[q], bestCols[q]);   // 用誤差最小的那一輪
                        EditorUtility.SetDirty(bb);
                        log.Add($"{names[i]}：對齊前 {first} → 對齊後 {bestLine}");
                    }
                    finally { DestroyImmediate(inst); }
                }
                AssetDatabase.SaveAssets();
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                cam.targetTexture = null;
                DestroyImmediate(rt); DestroyImmediate(tx); DestroyImmediate(root);
            }
            Debug.Log("[種樹] 面片顏色對齊完整模型：\n" + string.Join("\n", log));
        }

        // 給腳本呼叫（試種、批次）用
        public static void BuildAssetsWithFade(float lodFadeWidth)
        {
            var s = new Settings();
            var json = EditorPrefs.GetString(PrefsKey, "");
            if (!string.IsNullOrEmpty(json)) JsonUtility.FromJsonOverwrite(json, s);
            s.lodFadeWidth = lodFadeWidth;
            BuildAssets(s);
        }

        public static void BuildAssetsWithDefaults()
        {
            var s = new Settings();
            var json = EditorPrefs.GetString(PrefsKey, "");
            if (!string.IsNullOrEmpty(json)) JsonUtility.FromJsonOverwrite(json, s);
            BuildAssets(s);
        }
        public static void PlantWithDefaults(Vector2Int min, Vector2Int size)
        {
            var s = new Settings();
            var json = EditorPrefs.GetString(PrefsKey, "");
            if (!string.IsNullOrEmpty(json)) JsonUtility.FromJsonOverwrite(json, s);
            s.areaMin = min; s.areaSize = size;
            Plant(s);
        }
    }
}
