// Diva Ex Machina - 草地：自動填 Terrain 的 Paint Details（2026-11-27）
// 選單「Tools/Diva Ex Machina/City10/草地（自動填 Paint Details）」打開視窗。
//
// 1. 「建立 / 更新草的資產」：在 Assets/DEM_City10/Grass/ 產生草叢網格（GrassClump.asset）、材質（DEM_Grass.mat，DEM/Grass）、
//    prefab（GrassClump.prefab）。網格每次照視窗的參數重新產生（覆寫同一個檔，GUID 不變）；材質已經有的話不覆蓋顏色，只確保 shader 和 Instancing。
// 2. 「填草」：對選取的地形（或玩家所在的那一塊）逐格算草的密度，寫進 TerrainData 的 detail layer：
//      · 坡度：小於「開始變少的坡度」滿密度，到「完全沒有的坡度」歸零；
//      · 擋住：格子上（地面往上 0～2 m、往外多留「離障礙物的距離」）有碰撞體（建築、道路、廣場…，看「障礙物的層」）就不長；
//        Terrain 自己的碰撞體不算；
//      · 地形刷的層：只長在第 0 層（地面・主），照第 0 層的權重；材質開了第 1 層寫實（_L1Real）時，
//        第 1 層權重先照 DEM/Terrain 一樣加雜訊收邊（L1Edge），沙地上不長草、邊緣跟地面的交界對得上；
//      · 地形的洞不長；
//      · 世界座標雜訊：一片片的草地和空地（尺度、面積、邊緣軟硬可調）。
//    密度模式用 InstanceCount（每格幾叢），小數用隨機進位，沒有格線感。
//    同時把這塊地形的材質換成 Grass/<原材質>_Grass.mat（DEM/Terrain 開了草地地面）：有草的地方地面本身就是草地（PSO2 的做法），
//    草葉淡出、飛高時都不會露出泥土。空地斑塊跟 shader 同一個雜訊。沒填草的地形不受影響。填完要存場景（地形的材質存在場景裡）。
//    之後可以照常用 Terrain 的 Paint Details 局部補刷、擦掉；再按一次「填草」會整塊重算（手刷的會被蓋掉）。
//    「填草：場景裡全部的地形」：對場景裡每一塊有地形層的地形做一樣的事（不記 Undo，1000 多塊的完整 Undo 會把記憶體吃光；
//    要復原就用「清除草」或從 git 還原 TerrainData）。
//    「草的顯示距離」：填草時寫進 Terrain 的 Detail Distance，同時把 DEM_Grass.mat 的 _FadeEnd 設成距離 − 2、
//    _FadeStart 照 40/78 的比例跟著調（草在 Unity 切掉之前就已經淡完，不會出現硬邊）。
//    「只套用距離」：不重新填草，只改場景裡所有有這種草的地形的 Detail Distance 和材質的淡出。
// 3. 「地面起伏」（2026-11-30）：在高度圖上加起伏，平地看起來才不像一張桌面。兩層世界座標雜訊（相鄰地形接得上）：
//      · 小凸起：一顆顆土丘，高 0～「小凸起高度」、寬約「小凸起寬度」（高度圖每格約 2 m，寬度至少 8 m 才做得出來）；
//      · 大起伏：緩坡，高 0～「大起伏高度」、寬約「大起伏寬度」（飛高時看得到的起伏）。
//    只往上加，不往下挖。建築、道路等碰撞體（看「障礙物的層」）周圍「保持平的距離」內不動，再用「過渡距離」慢慢接上起伏。
//    每塊用的參數記在 Grass/GroundBumpRecord.asset，已經加過的不會再疊；「移除起伏」照紀錄重算後減回去。
//    紀錄也存加起伏時的障礙物格子（2026-12-02），所以之後蓋了新建築、道路也減得乾淨。
//    「更新起伏」：照現在的建築、道路重算（新建築、道路旁變平）。城市規劃視窗生成城市、重做道路之後會自動做，再重填那些地形的草。
//    城市規劃、建築貼地形、道路都照「扣掉起伏的地面」（BaseHeight）放，起伏更新後剛好貼合。
//    改完要重新烘焙 NavMesh。草不用重填（detail 會跟著地面高度）。
// 4. 「清除草」：把這個工具加的草 prototype（三種）拿掉，detail 解析度設回 0（資料量歸零），地形材質換回原本的。
// 5. 草的種類（2026-11-30）：除了高草（GrassClump），另外產生矮草（GrassShort）和小花（GrassFlower），三種共用 DEM_Grass.mat。
//    填草時每格算出來的叢數不變，用兩組世界座標雜訊把它分給三種：矮草成片出現（「矮草斑塊」），小花只在少數區域
//    （「小花斑塊」）裡佔一小部分。總叢數跟只有一種時一樣。小花網格的花瓣頂點色 a = 0，DEM/Grass 用花色畫。
//    一塊地形完全沒有某種草時不加那個 prototype（每種每塊多 解析度² byte）。
//
// 6. 草的來源（2026-12-01）：「DEM 自製」（上面 1～5）或「Pure Nature」（Assets/BK/PureNature 的草，BK/Grass shader）。
//    Pure Nature：「建立 Pure Nature 草的資產」在 Grass/PN/ 複製材質（DEM_PN_*.mat，已經有的不覆蓋顏色）並做 prefab variant：
//      PN_Grass01／PN_Grass01b（高草，各半）、PN_GrassShort（Grass01，prototype 縮小「矮草倍數」）、PN_Flowers01（小花）、
//      PN_Grass02（大叢；「大叢鋪底」把一部分高草換成它，8 換 1）、PN_Fern01（蕨類）。密度 ×「密度倍數」（每種草每格上限 16 叢），種類分配的雜訊跟 DEM 自製一樣；Grass02 和蕨類是點綴：
//      蕨類在離樹「蕨類半徑」內、Grass02 在離樹「大叢半徑」內各有機率出現（取代一叢高草），其他地方極少。樹的位置讀這塊地形的 TreeInstance。
//    淡出和風靠場景裡的 DemVegetationGlobals（Runtime/DemVegetationGlobals.cs）設全域變數，Pure Nature 的 Environment Manager 不用。
//    換來源後再填一次草：兩種來源的 prototype 都會先拿掉（不是這個工具加的 prototype 和資料保留），所以可以來回切換。
//    草葉的顏色不會自動讀地面（DEM/Grass 的 _UseGround），要調 DEM_PN_*.mat 的 Color 01／02 對齊地面。
// 資料量：每塊地形每種草 = 解析度² 個 byte（512 → 0.25 MB），存在 TerrainData 檔裡。
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace DivaExMachina.City10
{
    public class City10GrassTool : EditorWindow
    {
        public const string GrassDir = City10Baker.Root + "/Grass";
        const string MeshPath = GrassDir + "/GrassClump.asset";
        const string MatPath = GrassDir + "/DEM_Grass.mat";
        const string PrefabPath = GrassDir + "/GrassClump.prefab";
        const string ShortMeshPath = GrassDir + "/GrassShort.asset";
        const string ShortPrefabPath = GrassDir + "/GrassShort.prefab";
        const string FlowerMeshPath = GrassDir + "/GrassFlower.asset";
        const string FlowerPrefabPath = GrassDir + "/GrassFlower.prefab";
        const string PNDir = GrassDir + "/PN";
        const string PNSrc = "Assets/BK/PureNature/Prefabs/Vegetation/Grass/";
        // Pure Nature 的 prototype（順序固定：layer 陣列也照這個順序）：來源 prefab、DEM 版名稱
        static readonly string[,] PNKinds = {
            { "Grass01", "PN_Grass01" }, { "Grass01b", "PN_Grass01b" }, { "Grass01", "PN_GrassShort" },
            { "Flowers01", "PN_Flowers01" }, { "Grass02", "PN_Grass02" }, { "Fern01", "PN_Fern01" } };
        const string PrefsKey = "DEM.City10.GrassTool.Settings";

        [System.Serializable]
        class Settings
        {
            // 草叢網格
            public int blades = 22;
            public float clumpRadius = 0.32f;
            public float bladeHeightMin = 0.28f, bladeHeightMax = 0.55f;
            public float bladeWidth = 0.045f;
            public float bladeLean = 0.16f;
            public int seed = 1234;

            // 草的種類：矮草
            public int shortBlades = 28;
            public float shortRadius = 0.38f;
            public float shortHeightMin = 0.08f, shortHeightMax = 0.18f;
            public float shortWidth = 0.04f, shortLean = 0.12f;
            public float shortScale = 22f, shortCoverage = 0.45f, shortShare = 0.85f;
            // 草的種類：小花
            public int flowerStems = 6, flowerLeaves = 12;
            public float flowerHeightMin = 0.38f, flowerHeightMax = 0.6f;
            public float flowerSize = 0.035f;
            public float flowerScale = 45f, flowerCoverage = 0.3f, flowerShare = 0.2f;

            // Terrain detail
            public int detailResolution = 512;
            public float clumpsPerSquareMeter = 1.6f;
            public float sizeMin = 0.85f, sizeMax = 1.3f;
            public float alignToGround = 0.7f;
            public float detailDistance = 80f;

            // 地面起伏
            public float bumpHeight = 1f, bumpScale = 12f;
            public float rollHeight = 1.5f, rollScale = 100f;
            public float bumpClearance = 4f, bumpBlend = 12f;

            // 規則
            public float slopeStart = 22f, slopeEnd = 34f;
            public float clearance = 1.0f;
            public int obstacleMask = (1 << 0) | (1 << 7) | (1 << 13) | (1 << 14);
            public float patchScale = 28f;
            public float patchCoverage = 0.7f;
            public float patchSoftness = 0.12f;

            // 草的來源：0 = DEM 自製、1 = Pure Nature
            public int grassSource = 0;
            public float pnShortScale = 0.6f;                      // 矮草 = Grass01 縮小
            public float pnDensity = 2.5f;                         // 密度倍數（Pure Nature 的草叢小、面數少，同密度看起來很稀）
            public float pnSize = 1f;                              // 大小倍數（乘在「大小隨機」上，只影響 Pure Nature 的草）
            public float pnBigFill = 0f;                           // 大叢鋪底：高草有幾成換成 Grass02（8 叢高草 → 1 叢 Grass02）
            public float pnFernRadius = 5f, pnFernChance = 0.3f;   // 蕨類：離樹幾公尺內、每格機率
            public float pnBigRadius = 9f, pnBigChance = 0.12f;    // Grass02 大叢：離樹幾公尺內、每格機率
            public float pnBigElsewhere = 0.004f;                  // 離樹遠的地方偶爾一叢 Grass02
        }

        Settings s = new Settings();
        Vector2 scroll;
        string lastReport = "";

        [MenuItem("Tools/Diva Ex Machina/City10/草地（自動填 Paint Details）")]
        static void Open() => GetWindow<City10GrassTool>("草地");

        void OnEnable()
        {
            string json = EditorPrefs.GetString(PrefsKey, "");
            if (!string.IsNullOrEmpty(json)) JsonUtility.FromJsonOverwrite(json, s);
        }

        void OnDisable() => EditorPrefs.SetString(PrefsKey, JsonUtility.ToJson(s));

        void OnGUI()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);

            EditorGUILayout.LabelField("草叢網格", EditorStyles.boldLabel);
            s.blades = EditorGUILayout.IntSlider("一叢幾片葉子", s.blades, 4, 64);
            s.clumpRadius = EditorGUILayout.Slider("一叢的半徑（m）", s.clumpRadius, 0.05f, 1f);
            EditorGUILayout.MinMaxSlider("葉子高度（m）", ref s.bladeHeightMin, ref s.bladeHeightMax, 0.05f, 1.5f);
            EditorGUILayout.LabelField(" ", $"{s.bladeHeightMin:F2} ～ {s.bladeHeightMax:F2}");
            s.bladeWidth = EditorGUILayout.Slider("葉子寬度（m）", s.bladeWidth, 0.005f, 0.2f);
            s.bladeLean = EditorGUILayout.Slider("葉尖往外倒（m）", s.bladeLean, 0f, 0.5f);
            s.seed = EditorGUILayout.IntField("隨機種子", s.seed);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("草的種類：矮草（成片出現）", EditorStyles.boldLabel);
            s.shortBlades = EditorGUILayout.IntSlider("一叢幾片葉子", s.shortBlades, 4, 80);
            s.shortRadius = EditorGUILayout.Slider("一叢的半徑（m）", s.shortRadius, 0.05f, 1f);
            EditorGUILayout.MinMaxSlider("葉子高度（m）", ref s.shortHeightMin, ref s.shortHeightMax, 0.03f, 1f);
            EditorGUILayout.LabelField(" ", $"{s.shortHeightMin:F2} ～ {s.shortHeightMax:F2}");
            s.shortWidth = EditorGUILayout.Slider("葉子寬度（m）", s.shortWidth, 0.005f, 0.2f);
            s.shortLean = EditorGUILayout.Slider("葉尖往外倒（m）", s.shortLean, 0f, 0.5f);
            s.shortScale = EditorGUILayout.Slider("矮草斑塊的大小（m）", s.shortScale, 4f, 200f);
            s.shortCoverage = EditorGUILayout.Slider("矮草斑塊的面積", s.shortCoverage, 0f, 1f);
            s.shortShare = EditorGUILayout.Slider("斑塊裡矮草佔幾成", s.shortShare, 0f, 1f);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("草的種類：小花（顏色在 DEM_Grass.mat）", EditorStyles.boldLabel);
            s.flowerStems = EditorGUILayout.IntSlider("一叢幾朵花", s.flowerStems, 1, 16);
            s.flowerLeaves = EditorGUILayout.IntSlider("一叢幾片葉子", s.flowerLeaves, 0, 40);
            EditorGUILayout.MinMaxSlider("花莖高度（m）", ref s.flowerHeightMin, ref s.flowerHeightMax, 0.05f, 1f);
            EditorGUILayout.LabelField(" ", $"{s.flowerHeightMin:F2} ～ {s.flowerHeightMax:F2}");
            s.flowerSize = EditorGUILayout.Slider("花的半徑（m）", s.flowerSize, 0.005f, 0.1f);
            s.flowerScale = EditorGUILayout.Slider("小花斑塊的大小（m）", s.flowerScale, 4f, 300f);
            s.flowerCoverage = EditorGUILayout.Slider("小花斑塊的面積", s.flowerCoverage, 0f, 1f);
            s.flowerShare = EditorGUILayout.Slider("斑塊裡小花佔幾成", s.flowerShare, 0f, 1f);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("密度", EditorStyles.boldLabel);
            s.detailResolution = EditorGUILayout.IntPopup("Detail 解析度", s.detailResolution,
                new[] { "256", "512", "1024" }, new[] { 256, 512, 1024 });
            s.clumpsPerSquareMeter = EditorGUILayout.Slider("每平方公尺幾叢", s.clumpsPerSquareMeter, 0.1f, 8f);
            EditorGUILayout.MinMaxSlider("大小隨機", ref s.sizeMin, ref s.sizeMax, 0.3f, 2.5f);
            EditorGUILayout.LabelField(" ", $"{s.sizeMin:F2} ～ {s.sizeMax:F2}");
            s.alignToGround = EditorGUILayout.Slider("貼齊地面坡度", s.alignToGround, 0f, 1f);
            s.detailDistance = EditorGUILayout.Slider("草的顯示距離（m）", s.detailDistance, 20f, 250f);
            if (GUILayout.Button("只套用距離：場景裡全部有草的地形")) ApplyDistance();

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("哪裡長草", EditorStyles.boldLabel);
            s.slopeStart = EditorGUILayout.Slider("開始變少的坡度（度）", s.slopeStart, 0f, 90f);
            s.slopeEnd = EditorGUILayout.Slider("完全沒有的坡度（度）", s.slopeEnd, 0f, 90f);
            s.clearance = EditorGUILayout.Slider("離障礙物的距離（m）", s.clearance, 0f, 10f);
            s.obstacleMask = EditorGUILayout.MaskField("障礙物的層", s.obstacleMask, UnityEditorInternal.InternalEditorUtility.layers);
            s.patchScale = EditorGUILayout.Slider("草地斑塊的大小（m）", s.patchScale, 2f, 300f);
            s.patchCoverage = EditorGUILayout.Slider("草地的面積", s.patchCoverage, 0f, 1f);
            s.patchSoftness = EditorGUILayout.Slider("斑塊邊緣軟硬", s.patchSoftness, 0.01f, 0.5f);

            EditorGUILayout.Space();
            if (GUILayout.Button("建立 / 更新草的資產")) CreateAssets();

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("草的來源", EditorStyles.boldLabel);
            s.grassSource = EditorGUILayout.Popup("填草用", s.grassSource, new[] { "DEM 自製", "Pure Nature" });
            using (new EditorGUI.DisabledScope(s.grassSource != 1))
            {
                s.pnShortScale = EditorGUILayout.Slider("矮草倍數（Grass01 縮小）", s.pnShortScale, 0.2f, 1f);
                s.pnDensity = EditorGUILayout.Slider("密度倍數", s.pnDensity, 0.5f, 12f);
                s.pnSize = EditorGUILayout.Slider("大小倍數", s.pnSize, 0.5f, 3f);
                s.pnBigFill = EditorGUILayout.Slider("大叢鋪底（高草換成 Grass02 的比例）", s.pnBigFill, 0f, 1f);
                EditorGUILayout.HelpBox("Terrain 每種草每格最多 16 叢（解析度 256 時每平方公尺 1 叢），密度倍數超過上限沒有效果；要蓋滿地面靠大叢鋪底或大小倍數", MessageType.None);
                s.pnFernRadius = EditorGUILayout.Slider("蕨類半徑（離樹 m）", s.pnFernRadius, 0f, 20f);
                s.pnFernChance = EditorGUILayout.Slider("蕨類機率（每格）", s.pnFernChance, 0f, 1f);
                s.pnBigRadius = EditorGUILayout.Slider("大叢半徑（離樹 m）", s.pnBigRadius, 0f, 30f);
                s.pnBigChance = EditorGUILayout.Slider("大叢機率（每格）", s.pnBigChance, 0f, 1f);
                s.pnBigElsewhere = EditorGUILayout.Slider("離樹遠的大叢機率", s.pnBigElsewhere, 0f, 0.05f);
                if (GUILayout.Button("建立 Pure Nature 草的資產")) CreatePNAssets();
                if (FindFirstObjectByType<DemVegetationGlobals>(FindObjectsInactive.Include) == null)
                    EditorGUILayout.HelpBox("場景裡沒有 DemVegetationGlobals：Pure Nature 的草不會照距離淡出、也不會有風", MessageType.Warning);
            }

            EditorGUILayout.Space();
            var sel = SelectedTerrains();
            using (new EditorGUI.DisabledScope(sel.Count == 0))
            {
                if (GUILayout.Button($"填草：選取的地形（{sel.Count} 塊）")) Fill(sel);
                if (GUILayout.Button($"清除草：選取的地形（{sel.Count} 塊）")) Clear(sel);
            }
            if (GUILayout.Button("填草：場景裡全部的地形（不記 Undo）"))
            {
                var all = new List<Terrain>();
                foreach (var t in FindObjectsByType<Terrain>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                    if (t.terrainData != null && t.terrainData.terrainLayers.Length > 0) all.Add(t);
                all.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
                if (EditorUtility.DisplayDialog("填草", $"要對 {all.Count} 塊地形填草嗎？不能 Undo。", "填", "取消"))
                    Fill(all, false);
            }
            if (GUILayout.Button("填草：玩家所在的地形"))
            {
                var t = PlayerTerrain();
                if (t != null) Fill(new List<Terrain> { t });
                else lastReport = "找不到玩家（Tag = Player）或玩家底下沒有地形";
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("地面起伏（改高度圖，改完要重烘 NavMesh）", EditorStyles.boldLabel);
            s.bumpHeight = EditorGUILayout.Slider("小凸起高度（m）", s.bumpHeight, 0f, 2f);
            s.bumpScale = EditorGUILayout.Slider("小凸起寬度（m）", s.bumpScale, 4f, 60f);
            s.rollHeight = EditorGUILayout.Slider("大起伏高度（m）", s.rollHeight, 0f, 5f);
            s.rollScale = EditorGUILayout.Slider("大起伏寬度（m）", s.rollScale, 20f, 400f);
            s.bumpClearance = EditorGUILayout.Slider("建築旁保持平的距離（m）", s.bumpClearance, 0f, 20f);
            s.bumpBlend = EditorGUILayout.Slider("過渡距離（m）", s.bumpBlend, 1f, 40f);
            using (new EditorGUI.DisabledScope(sel.Count == 0))
            {
                if (GUILayout.Button($"加起伏：選取的地形（{sel.Count} 塊）")) AddBumps(sel, true, true);
                if (GUILayout.Button($"移除起伏：選取的地形（{sel.Count} 塊）")) RemoveBumps(sel, true);
                if (GUILayout.Button(new GUIContent($"更新起伏：選取的地形（{sel.Count} 塊）", "照現在的建築、道路重算起伏（新蓋的旁邊變平）。生成城市、重做道路之後會自動做。")))
                {
                    lastReport = RefreshBumps(sel, true) + "。記得重新烘焙 NavMesh。";
                    Debug.Log("[City10GrassTool] " + lastReport);
                }
            }
            if (GUILayout.Button("加起伏：場景裡全部的地形（不記 Undo）"))
            {
                var all = AllTerrains();
                if (EditorUtility.DisplayDialog("地面起伏", $"要對 {all.Count} 塊地形加起伏嗎？不能 Undo（可以用「移除起伏」或 git 還原）。", "加", "取消"))
                    AddBumps(all, false, true);
            }
            if (GUILayout.Button("移除起伏：場景裡全部的地形（不記 Undo）"))
            {
                var all = AllTerrains();
                if (EditorUtility.DisplayDialog("地面起伏", $"要移除 {all.Count} 塊地形的起伏嗎？不能 Undo。", "移除", "取消"))
                    RemoveBumps(all, false);
            }

            if (!string.IsNullOrEmpty(lastReport))
                EditorGUILayout.HelpBox(lastReport, MessageType.Info);
            EditorGUILayout.EndScrollView();
        }

        // ---------------------------------------------------------------- 資產

        void CreateAssets()
        {
            if (!AssetDatabase.IsValidFolder(GrassDir))
                AssetDatabase.CreateFolder(City10Baker.Root, "Grass");

            // 網格：已經有的話整份覆寫內容（GUID 不變）
            var mesh = SaveMesh(BuildClumpMesh(s.blades, s.clumpRadius, s.bladeHeightMin, s.bladeHeightMax, s.bladeWidth, s.bladeLean, s.seed),
                MeshPath, "GrassClump");
            var shortMesh = SaveMesh(BuildClumpMesh(s.shortBlades, s.shortRadius, s.shortHeightMin, s.shortHeightMax, s.shortWidth, s.shortLean, s.seed + 1),
                ShortMeshPath, "GrassShort");
            var flowerMesh = SaveMesh(BuildFlowerMesh(), FlowerMeshPath, "GrassFlower");

            // 材質：已經有的不動顏色
            var shader = Shader.Find("DEM/Grass");
            var mat = AssetDatabase.LoadAssetAtPath<Material>(MatPath);
            if (mat == null)
            {
                mat = new Material(shader) { name = "DEM_Grass" };
                var pt = PlayerTerrain();
                if (pt != null && pt.materialTemplate != null && pt.materialTemplate.HasProperty("_GroundColor"))
                    mat.SetColor("_RootColor", pt.materialTemplate.GetColor("_GroundColor"));
                AssetDatabase.CreateAsset(mat, MatPath);
            }
            else if (mat.shader != shader) mat.shader = shader;
            mat.enableInstancing = true;
            EditorUtility.SetDirty(mat);

            // prefab（三種共用材質）
            SavePrefab(mesh, mat, PrefabPath, "GrassClump");
            SavePrefab(shortMesh, mat, ShortPrefabPath, "GrassShort");
            SavePrefab(flowerMesh, mat, FlowerPrefabPath, "GrassFlower");

            AssetDatabase.SaveAssets();
            foreach (var t in Terrain.activeTerrains) if (t != null) t.terrainData.RefreshPrototypes();
            lastReport = $"草的資產已更新：高草 {mesh.triangles.Length / 3}、矮草 {shortMesh.triangles.Length / 3}、小花 {flowerMesh.triangles.Length / 3} 個三角形";
        }

        static Mesh SaveMesh(Mesh mesh, string path, string name)
        {
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing != null)
            {
                existing.Clear();
                existing.SetVertices(new List<Vector3>(mesh.vertices));
                existing.SetNormals(new List<Vector3>(mesh.normals));
                existing.SetColors(new List<Color>(mesh.colors));
                var uvs = new List<Vector4>();
                mesh.GetUVs(0, uvs);
                if (uvs.Count == mesh.vertexCount) existing.SetUVs(0, uvs);
                existing.SetTriangles(mesh.triangles, 0);
                existing.RecalculateBounds();
                EditorUtility.SetDirty(existing);
                DestroyImmediate(mesh);
                return existing;
            }
            mesh.name = name;
            AssetDatabase.CreateAsset(mesh, path);
            return mesh;
        }

        static void SavePrefab(Mesh mesh, Material mat, string path, string name)
        {
            var go = new GameObject(name);
            try
            {
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = mat;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = true;
                PrefabUtility.SaveAsPrefabAsset(go, path);
            }
            finally { DestroyImmediate(go); }
        }

        const int BladeSeg = 4;

        static Mesh ToMesh(List<Vector3> v, List<Vector3> n, List<Color> c, List<int> tri, List<Vector4> uv = null)
        {
            var m = new Mesh();
            m.SetVertices(v);
            m.SetNormals(n);
            m.SetColors(c);
            if (uv != null) m.SetUVs(0, uv);
            m.SetTriangles(tri, 0);
            m.RecalculateBounds();
            return m;
        }

        static Mesh BuildClumpMesh(int blades, float radius, float hMin, float hMax, float width, float lean, int seed)
        {
            var rnd = new System.Random(seed);
            var v = new List<Vector3>(); var n = new List<Vector3>(); var c = new List<Color>(); var tri = new List<int>();
            AddClumpBlades(rnd, blades, radius, hMin, hMax, width, lean, v, n, c, tri);
            return ToMesh(v, n, c, tri);
        }

        // 一叢細葉：根部在圓盤內偏中心，離中心越遠往外倒越多
        static void AddClumpBlades(System.Random rnd, int blades, float radius, float hMin, float hMax, float bladeWidth, float bladeLean,
            List<Vector3> v, List<Vector3> n, List<Color> c, List<int> tri)
        {
            float R() => (float)rnd.NextDouble();
            for (int b = 0; b < blades; b++)
            {
                // 根部位置：圓盤內，偏中心（sqrt 是均勻，這裡用 0.75 次方稍微集中）
                float ang = R() * Mathf.PI * 2f;
                float rad = Mathf.Pow(R(), 0.75f) * radius;
                var root = new Vector3(Mathf.Cos(ang) * rad, 0f, Mathf.Sin(ang) * rad);
                // 往外倒（離中心越遠倒越多），再加一點隨機方向
                var outDir = rad > 1e-4f ? new Vector3(root.x, 0, root.z).normalized : Vector3.forward;
                float rAng = (R() - 0.5f) * 1.2f;
                outDir = Quaternion.Euler(0, rAng * Mathf.Rad2Deg, 0) * outDir;
                float lean = bladeLean * (0.35f + 0.65f * (rad / Mathf.Max(radius, 1e-4f))) * (0.6f + 0.8f * R());
                float height = Mathf.Lerp(hMin, hMax, R());
                float width = bladeWidth * (0.7f + 0.6f * R());
                // 葉面朝向：大致面向外倒的方向，再隨機轉一點
                var side = Quaternion.Euler(0, (R() - 0.5f) * 70f, 0) * Vector3.Cross(Vector3.up, outDir).normalized;
                float rndG = R(), phase = R();
                AddBlade(root, outDir, side, lean, height, width, rndG, phase, v, n, c, tri);
            }
        }

        // 一片葉子（或花莖）：BladeSeg 節，葉尖收成一點。回傳葉尖位置
        static Vector3 AddBlade(Vector3 root, Vector3 outDir, Vector3 side, float lean, float height, float width, float rndG, float phase,
            List<Vector3> v, List<Vector3> n, List<Color> c, List<int> tri)
        {
            const int seg = BladeSeg;
            int start = v.Count;
            Vector3 tip = root;
            for (int k = 0; k <= seg; k++)
            {
                float t = k / (float)seg;
                // 彎曲：位移照 t² 增加，高度稍微被吃掉
                var center = root + outDir * (lean * t * t) + Vector3.up * (height * t * (1f - 0.15f * t * t * lean / Mathf.Max(height, 1e-3f)));
                float w = width * (1f - t) * (k == seg ? 0f : 1f);
                // 這一節的切線，算法線用
                var tangent = (outDir * (2f * lean * t) + Vector3.up * height).normalized;
                var normal = Vector3.Cross(side, tangent).normalized;
                if (k < seg)
                {
                    v.Add(center - side * (w * 0.5f)); n.Add(normal); c.Add(new Color(t, rndG, phase, 1));
                    v.Add(center + side * (w * 0.5f)); n.Add(normal); c.Add(new Color(t, rndG, phase, 1));
                }
                else
                {
                    v.Add(center); n.Add(normal); c.Add(new Color(1f, rndG, phase, 1));
                    tip = center;
                }
            }
            for (int k = 0; k < seg - 1; k++)
            {
                int a = start + k * 2;
                tri.Add(a); tri.Add(a + 2); tri.Add(a + 1);
                tri.Add(a + 1); tri.Add(a + 2); tri.Add(a + 3);
            }
            int last = start + (seg - 1) * 2;
            tri.Add(last); tri.Add(last + 2); tri.Add(last + 1);
            return tip;
        }

        // 小花：底部一小叢矮葉 + 幾支細莖，莖頂一朵五瓣小花（扇形，邊緣稍微翹起）。
        // 花瓣頂點色 a = 0（DEM/Grass 用花色畫），r = 1、相位跟花莖葉尖一樣，風吹時跟莖一起動
        Mesh BuildFlowerMesh()
        {
            var rnd = new System.Random(s.seed + 2);
            float R() => (float)rnd.NextDouble();
            var v = new List<Vector3>(); var n = new List<Vector3>(); var c = new List<Color>(); var tri = new List<int>();
            var uv = new List<Vector4>();   // 花的頂點：xyz = 花心位置、w = 半徑（DEM/Grass 遠處撐到最少幾個像素用）；葉、莖是 0
            AddClumpBlades(rnd, s.flowerLeaves, 0.22f, s.shortHeightMin, s.shortHeightMax, s.shortWidth, s.shortLean, v, n, c, tri);

            for (int f = 0; f < s.flowerStems; f++)
            {
                float ang = R() * Mathf.PI * 2f;
                float rad = Mathf.Sqrt(R()) * 0.18f;
                var root = new Vector3(Mathf.Cos(ang) * rad, 0f, Mathf.Sin(ang) * rad);
                var outDir = Quaternion.Euler(0, R() * 360f, 0) * Vector3.forward;
                var side = Vector3.Cross(Vector3.up, outDir).normalized;
                float height = Mathf.Lerp(s.flowerHeightMin, s.flowerHeightMax, R());
                float lean = 0.03f + 0.05f * R();
                float rndG = R(), phase = R();
                var tip = AddBlade(root, outDir, side, lean, height, 0.012f, rndG, phase, v, n, c, tri);

                // 花：花心 + 5 片圓頭花瓣（邊緣 20 點，半徑照 |cos| 變化，瓣間內縮），邊緣往上翹成淺碗狀，整朵隨機歪 5～25°。
                // 頂點色 a：花瓣邊緣 0、花心 0.25（DEM/Grass 花心用 _FlowerCenter）
                const int petals = 5, rim = petals * 4;
                float r = s.flowerSize * (0.8f + 0.4f * R());
                float rot = R() * Mathf.PI * 2f;
                var tilt = Quaternion.AngleAxis(5f + 20f * R(), Quaternion.Euler(0, R() * 360f, 0) * Vector3.forward);
                var up = tilt * Vector3.up;
                while (uv.Count < v.Count) uv.Add(Vector4.zero);
                var head = new Vector4(tip.x, tip.y, tip.z, r);
                int ci = v.Count;
                v.Add(tip + up * (r * 0.05f)); n.Add(up); c.Add(new Color(1f, rndG, phase, 0.25f));
                for (int k = 0; k < rim; k++)
                {
                    float a = k * Mathf.PI * 2f / rim;
                    float rr = r * (0.3f + 0.7f * Mathf.Pow(Mathf.Abs(Mathf.Cos(a * petals * 0.5f)), 0.6f));
                    var local = new Vector3(Mathf.Cos(a + rot) * rr, rr * 0.35f, Mathf.Sin(a + rot) * rr);
                    v.Add(tip + tilt * local); n.Add(up); c.Add(new Color(1f, rndG, phase, 0f));
                }
                while (uv.Count < v.Count) uv.Add(head);
                for (int k = 0; k < rim; k++)
                {
                    tri.Add(ci); tri.Add(ci + 1 + (k + 1) % rim); tri.Add(ci + 1 + k);
                }
            }
            while (uv.Count < v.Count) uv.Add(Vector4.zero);
            return ToMesh(v, n, c, tri, uv);
        }

        // ---------------------------------------------------------------- 填草

        static List<Terrain> SelectedTerrains()
        {
            var list = new List<Terrain>();
            foreach (var go in Selection.gameObjects)
            {
                var t = go.GetComponent<Terrain>();
                if (t != null && !list.Contains(t)) list.Add(t);
            }
            return list;
        }

        static Terrain PlayerTerrain()
        {
            var pl = GameObject.FindGameObjectWithTag("Player");
            if (pl == null) return null;
            var p = pl.transform.position;
            foreach (var t in FindObjectsByType<Terrain>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                var o = t.transform.position;
                var size = t.terrainData.size;
                if (p.x >= o.x && p.x < o.x + size.x && p.z >= o.z && p.z < o.z + size.z) return t;
            }
            return null;
        }

        static int FindPrototype(TerrainData d, GameObject prefab)
        {
            var protos = d.detailPrototypes;
            for (int i = 0; i < protos.Length; i++)
                if (protos[i].prototype == prefab) return i;
            return -1;
        }

        public void Fill(List<Terrain> terrains) => Fill(terrains, true);

        public void Fill(List<Terrain> terrains, bool undo)
        {
            bool pn = s.grassSource == 1;
            var prefabs = pn ? LoadPNPrefabs() : LoadPrefabs();
            if (prefabs == null) { if (pn) CreatePNAssets(); else CreateAssets(); prefabs = pn ? LoadPNPrefabs() : LoadPrefabs(); }
            if (prefabs == null) { lastReport = "草的 prefab 建立失敗"; return; }

            Physics.SyncTransforms();
            ApplyFade();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var sb = new System.Text.StringBuilder();
            long totalBytes = 0;
            int done = 0;
            try
            {
                for (int ti = 0; ti < terrains.Count; ti++)
                {
                    var t = terrains[ti];
                    if (EditorUtility.DisplayCancelableProgressBar("填草", t.name, ti / (float)terrains.Count)) break;
                    var stats = FillOne(t, prefabs, undo);
                    int kinds = 0;
                    foreach (var pf in prefabs) if (FindPrototype(t.terrainData, pf) >= 0) kinds++;
                    totalBytes += (long)s.detailResolution * s.detailResolution * kinds;
                    done++;
                    if (terrains.Count <= 20) sb.AppendLine($"{t.name}：有草的格子 {stats.cells:N0}／{s.detailResolution * s.detailResolution:N0}，約 {stats.clumps:N0} 叢" +
                        $"（矮草 {stats.shortClumps:N0}、小花 {stats.flowerClumps:N0}；擋住 {stats.blocked:N0} 格）");
                }
            }
            finally { EditorUtility.ClearProgressBar(); }
            AssetDatabase.SaveAssets();
            sb.Append($"填了 {done}／{terrains.Count} 塊，耗時 {sw.Elapsed.TotalSeconds:F1} 秒；detail 資料約 {totalBytes / (1024f * 1024f):F2} MB");
            lastReport = sb.ToString();
            Debug.Log("[City10GrassTool] " + lastReport.Replace("\n", "；"));
        }

        struct FillStats { public int cells, blocked; public long clumps, shortClumps, flowerClumps; }

        // 高草、矮草、小花（順序固定：layer 陣列也照這個順序）
        static GameObject[] LoadPrefabs()
        {
            var a = new[]
            {
                AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath),
                AssetDatabase.LoadAssetAtPath<GameObject>(ShortPrefabPath),
                AssetDatabase.LoadAssetAtPath<GameObject>(FlowerPrefabPath),
            };
            foreach (var p in a) if (p == null) return null;
            return a;
        }

        static GameObject[] LoadPNPrefabs()
        {
            var a = new GameObject[PNKinds.GetLength(0)];
            for (int k = 0; k < a.Length; k++)
            {
                a[k] = AssetDatabase.LoadAssetAtPath<GameObject>($"{PNDir}/{PNKinds[k, 1]}.prefab");
                if (a[k] == null) return null;
            }
            return a;
        }

        // 這個工具會加的所有 prototype（兩種來源）：填草時先拿掉，換來源才不會留下另一種的資料
        static HashSet<GameObject> AllToolPrefabs()
        {
            var set = new HashSet<GameObject>();
            foreach (var p in new[] { PrefabPath, ShortPrefabPath, FlowerPrefabPath }) { var g = AssetDatabase.LoadAssetAtPath<GameObject>(p); if (g) set.Add(g); }
            for (int k = 0; k < PNKinds.GetLength(0); k++) { var g = AssetDatabase.LoadAssetAtPath<GameObject>($"{PNDir}/{PNKinds[k, 1]}.prefab"); if (g) set.Add(g); }
            return set;
        }

        public void CreatePNAssets()
        {
            if (!AssetDatabase.IsValidFolder(PNDir)) AssetDatabase.CreateFolder(GrassDir, "PN");
            if (!AssetDatabase.IsValidFolder(PNDir + "/Materials")) AssetDatabase.CreateFolder(PNDir, "Materials");
            var copies = new Dictionary<Material, Material>();
            for (int k = 0; k < PNKinds.GetLength(0); k++)
            {
                var src = AssetDatabase.LoadAssetAtPath<GameObject>(PNSrc + PNKinds[k, 0] + ".prefab");
                if (src == null) { Debug.LogWarning("[City10GrassTool] 找不到 " + PNSrc + PNKinds[k, 0] + ".prefab"); continue; }
                var inst = (GameObject)PrefabUtility.InstantiatePrefab(src);
                try
                {
                    foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
                    {
                        var mats = r.sharedMaterials;
                        for (int i = 0; i < mats.Length; i++)
                        {
                            var m = mats[i];
                            if (m == null) continue;
                            if (!copies.TryGetValue(m, out var c))
                            {
                                string path = $"{PNDir}/Materials/DEM_PN_{m.name}.mat";
                                c = AssetDatabase.LoadAssetAtPath<Material>(path);   // 已經有的不覆蓋（顏色是對齊地面調過的）
                                if (c == null) { c = new Material(m); c.enableInstancing = true; AssetDatabase.CreateAsset(c, path); }
                                copies[m] = c;
                            }
                            mats[i] = c;
                        }
                        r.sharedMaterials = mats;
                    }
                    PrefabUtility.SaveAsPrefabAsset(inst, $"{PNDir}/{PNKinds[k, 1]}.prefab");
                }
                finally { DestroyImmediate(inst); }
            }
            AssetDatabase.SaveAssets();
            lastReport = $"Pure Nature 草的資產：{PNKinds.GetLength(0)} 個 prefab、{copies.Count} 個材質 → {PNDir}";
            Debug.Log("[City10GrassTool] " + lastReport);
        }

        // 這塊地形的樹（世界座標），10 m 一格的雜湊，找最近的樹用
        class TreeHash
        {
            readonly Dictionary<Vector2Int, List<Vector2>> map = new Dictionary<Vector2Int, List<Vector2>>();
            public TreeHash(Terrain t)
            {
                var d = t.terrainData; var o = t.transform.position; var size = d.size;
                foreach (var ti in d.treeInstances)
                {
                    var w = new Vector2(o.x + ti.position.x * size.x, o.z + ti.position.z * size.z);
                    var key = new Vector2Int(Mathf.FloorToInt(w.x / 10f), Mathf.FloorToInt(w.y / 10f));
                    if (!map.TryGetValue(key, out var l)) map[key] = l = new List<Vector2>();
                    l.Add(w);
                }
            }
            public bool Empty => map.Count == 0;
            public float Nearest(float x, float z, float max)
            {
                int cx = Mathf.FloorToInt(x / 10f), cz = Mathf.FloorToInt(z / 10f), r = Mathf.CeilToInt(max / 10f);
                float best = max * max; var p = new Vector2(x, z);
                for (int j = cz - r; j <= cz + r; j++)
                    for (int i = cx - r; i <= cx + r; i++)
                        if (map.TryGetValue(new Vector2Int(i, j), out var l))
                            foreach (var w in l) best = Mathf.Min(best, (w - p).sqrMagnitude);
                return Mathf.Sqrt(best);
            }
        }

        DetailPrototype MakePrototype(GameObject prefab, float scale = 1f) => new DetailPrototype
        {
            prototype = prefab,
            usePrototypeMesh = true,
            useInstancing = true,
            renderMode = DetailRenderMode.VertexLit,
            minWidth = s.sizeMin * scale, maxWidth = s.sizeMax * scale,
            minHeight = s.sizeMin * scale, maxHeight = s.sizeMax * scale,
            noiseSpread = 0.3f,
            alignToGround = s.alignToGround,
            positionJitter = 1f,
            healthyColor = Color.white, dryColor = Color.white,
        };

        // 草的種類分佈：跟草地斑塊同一種雜訊，換一組偏移
        static float VarietyPatch(float wx, float wz, float scale, float coverage, float offset)
        {
            float qx = wx / Mathf.Max(scale, 0.01f) + offset, qz = wz / Mathf.Max(scale, 0.01f) + offset * 0.7f;
            float pn = DemValueNoise(qx, qz) * 0.65f + DemValueNoise(qx * 2.9f + 3.3f, qz * 2.9f + 8.1f) * 0.35f;
            const float soft = 0.12f;
            float t = Mathf.Clamp01((pn - (1f - coverage) + soft) / (2f * soft));
            return t * t * (3f - 2f * t);
        }

        FillStats FillOne(Terrain t, GameObject[] prefabs, bool undo)
        {
            var d = t.terrainData;
            if (undo) Undo.RegisterCompleteObjectUndo(d, "填草");
            var stats = new FillStats();

            if (d.detailResolution != s.detailResolution || d.detailScatterMode != DetailScatterMode.InstanceCountMode)
            {
                d.SetDetailScatterMode(DetailScatterMode.InstanceCountMode);
                // 每個 patch 維持約 1/16 塊地形（1 km → 62.5 m），patch 太大會多送很多 80 m 外的草
                d.SetDetailResolution(s.detailResolution, Mathf.Clamp(s.detailResolution / 16, 8, 32));
            }

            int res = d.detailResolution;
            var size = d.size;
            var origin = t.transform.position;
            float cellX = size.x / res, cellZ = size.z / res;
            float perCell = s.clumpsPerSquareMeter * cellX * cellZ * (prefabs.Length == PNKinds.GetLength(0) ? s.pnDensity : 1f);

            // 「有草」的地形材質（第 1 層收邊的參數從它讀；填完之後換上）
            var gmat = GrassTerrainMaterial(t.materialTemplate, d);
            bool l1Edge = gmat != null && gmat.HasProperty("_L1Real") && gmat.GetFloat("_L1Real") > 0.001f;
            float l1Noise = l1Edge ? gmat.GetFloat("_L1EdgeNoise") : 0f;
            float l1Scale = l1Edge ? gmat.GetFloat("_L1EdgeScale") : 1f;
            float l1Soft = l1Edge ? gmat.GetFloat("_L1EdgeSoft") : 0.15f;

            // 地形刷的層（第 0 層的權重）
            int aRes = d.alphamapResolution;
            float[,,] alpha = d.alphamapLayers > 1 ? d.GetAlphamaps(0, 0, aRes, aRes) : null;
            // 洞
            int hRes = d.holesResolution;
            bool[,] holes = hRes > 0 ? d.GetHoles(0, 0, hRes, hRes) : null;

            var layers = new int[prefabs.Length][,];
            for (int k = 0; k < layers.Length; k++) layers[k] = new int[res, res];
            bool pn = prefabs.Length == PNKinds.GetLength(0);
            var trees = pn ? new TreeHash(t) : null;
            var totals = new long[prefabs.Length];
            float treeSearch = Mathf.Max(s.pnFernRadius, s.pnBigRadius);
            var buf = new Collider[16];
            var half = new Vector3(cellX * 0.5f + s.clearance, 1.0f, cellZ * 0.5f + s.clearance);
            float slopeSpan = Mathf.Max(s.slopeEnd - s.slopeStart, 0.01f);
            float patchSoft = Mathf.Max(s.patchSoftness, 0.001f);

            for (int y = 0; y < res; y++)
            {
                float nz = (y + 0.5f) / res;
                for (int x = 0; x < res; x++)
                {
                    float nx = (x + 0.5f) / res;
                    float dens = 1f;

                    float steep = d.GetSteepness(nx, nz);
                    dens *= 1f - Mathf.Clamp01((steep - s.slopeStart) / slopeSpan);
                    if (dens <= 0f) continue;

                    if (alpha != null)
                    {
                        int ax = Mathf.Min((int)(nx * aRes), aRes - 1), az = Mathf.Min((int)(nz * aRes), aRes - 1);
                        float a0 = alpha[az, ax, 0];
                        if (l1Edge)
                        {
                            float a1 = alpha[az, ax, 1];
                            if (a1 > 0.001f)
                                a0 = Mathf.Clamp01(a0 + a1 - L1Edge(a1, origin.x + nx * size.x, origin.z + nz * size.z, l1Noise, l1Scale, l1Soft));
                        }
                        dens *= a0;
                        if (dens <= 0f) continue;
                    }
                    if (holes != null)
                    {
                        int hx = Mathf.Min((int)(nx * hRes), hRes - 1), hz = Mathf.Min((int)(nz * hRes), hRes - 1);
                        if (!holes[hz, hx]) continue;
                    }

                    float wx = origin.x + nx * size.x, wz = origin.z + nz * size.z;
                    dens *= GrassPatch(wx, wz, s.patchScale, s.patchCoverage, patchSoft);
                    if (dens <= 0.001f) continue;

                    float wy = origin.y + d.GetInterpolatedHeight(nx, nz);
                    var center = new Vector3(wx, wy + 0.9f, wz);
                    int hitCount = Physics.OverlapBoxNonAlloc(center, half, buf, Quaternion.identity, s.obstacleMask, QueryTriggerInteraction.Ignore);
                    bool blocked = false;
                    for (int h = 0; h < hitCount; h++)
                        if (!(buf[h] is TerrainCollider)) { blocked = true; break; }
                    if (blocked) { stats.blocked++; continue; }

                    // 小數隨機進位（每格固定的雜湊，重算結果一樣）
                    float want = perCell * dens;
                    int count = Mathf.FloorToInt(want);
                    if (Hash01(x, y, s.seed) < want - count) count++;
                    if (count <= 0) continue;
                    stats.cells++; stats.clumps += count;

                    // 分給三種：先抽小花，剩下的在矮草斑塊裡大多換成矮草；小花斑塊裡也偏矮草，花才不會被高草蓋住
                    float fPatch = VarietyPatch(wx, wz, s.flowerScale, s.flowerCoverage, 311.7f);
                    float fShare = s.flowerShare * fPatch;
                    float sShare = Mathf.Max(s.shortShare * VarietyPatch(wx, wz, s.shortScale, s.shortCoverage, 157.3f), 0.7f * fPatch);
                    int nT = 0, nS = 0, nF = 0;
                    for (int k = 0; k < count; k++)
                    {
                        float r = Hash01(x * 64 + k, y, s.seed + 101);
                        if (r < fShare) nF++;
                        else if (r < fShare + (1f - fShare) * sShare) nS++;
                        else nT++;
                    }
                    stats.shortClumps += nS; stats.flowerClumps += nF;
                    if (!pn)
                    {
                        layers[0][y, x] = Mathf.Min(nT, 255);
                        layers[1][y, x] = Mathf.Min(nS, 255);
                        layers[2][y, x] = Mathf.Min(nF, 255);
                        totals[0] += nT; totals[1] += nS; totals[2] += nF;
                    }
                    else
                    {
                        // 點綴：蕨類在樹下、Grass02 在樹林邊，各取代一叢高草；離樹遠的地方極少
                        int nBig = 0, nFern = 0;
                        float dt = trees.Empty ? 999f : trees.Nearest(wx, wz, treeSearch);
                        if (nT > 0 && dt < s.pnFernRadius && Hash01(x, y, s.seed + 211) < s.pnFernChance) { nT--; nFern = 1; }
                        else if (nT > 0 && dt < s.pnBigRadius && Hash01(x, y, s.seed + 223) < s.pnBigChance) { nT--; nBig = 1; }
                        else if (nT > 0 && Hash01(x, y, s.seed + 227) < s.pnBigElsewhere) { nT--; nBig = 1; }
                        // 大叢鋪底：8 叢高草換 1 叢 Grass02（小數用固定雜湊進位）
                        if (s.pnBigFill > 0f && nT > 0)
                        {
                            float wantBig = nT * s.pnBigFill / 8f;
                            int fill = Mathf.FloorToInt(wantBig);
                            if (Hash01(x, y, s.seed + 331) < wantBig - fill) fill++;
                            nBig += fill; nT = Mathf.Max(0, nT - fill * 8);
                        }
                        int nA = 0;
                        for (int k = 0; k < nT; k++) if (Hash01(x * 64 + k, y, s.seed + 307) < 0.5f) nA++;
                        int[] n = { nA, nT - nA, nS, nF, nBig, nFern };
                        for (int k = 0; k < n.Length; k++) { layers[k][y, x] = Mathf.Min(n[k], 255); totals[k] += n[k]; }
                    }
                }
            }

            // prototype（2026-12-01 改）：這個工具的 prototype（兩種來源）全部重排，其他 prototype 連同資料保留在前面。
            // 有草的種類才加（第 0 種一定加）。先讀出保留的資料，換完陣列再全部寫回，不會錯位。
            var tool = AllToolPrefabs();
            var keepProtos = new List<DetailPrototype>(); var keepLayers = new List<int[,]>();
            var oldProtos = d.detailPrototypes;
            for (int i = 0; i < oldProtos.Length; i++)
            {
                if (oldProtos[i].prototype != null && tool.Contains(oldProtos[i].prototype)) continue;
                keepProtos.Add(oldProtos[i]);
                keepLayers.Add(d.GetDetailLayer(0, 0, res, res, i));
            }
            var protos = new List<DetailPrototype>(keepProtos);
            for (int k = 0; k < prefabs.Length; k++)
            {
                if (totals[k] <= 0 && k != 0) continue;
                float sc = !pn ? 1f : (k == 2 ? s.pnShortScale : 1f) * s.pnSize;
                protos.Add(MakePrototype(prefabs[k], sc));
            }
            d.detailPrototypes = protos.ToArray();
            for (int j = 0; j < keepLayers.Count; j++) d.SetDetailLayer(0, 0, j, keepLayers[j]);
            for (int k = 0; k < prefabs.Length; k++)
            {
                int i = FindPrototype(d, prefabs[k]);
                if (i >= 0) d.SetDetailLayer(0, 0, i, layers[k]);
            }
            EditorUtility.SetDirty(d);

            // 地形材質換成「有草」的版本（遠處草地色）
            if ((gmat != null && gmat != t.materialTemplate) || t.detailObjectDistance != s.detailDistance)
            {
                if (undo) Undo.RecordObject(t, "填草");
                if (gmat != null) t.materialTemplate = gmat;
                t.detailObjectDistance = s.detailDistance;
                EditorUtility.SetDirty(t);
                UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(t.gameObject.scene);
            }
            t.Flush();
            return stats;
        }

        // ---------------------------------------------------------------- 地面起伏

        const float BumpCell = 4f;   // 障礙物檢查的格子（m）
        const string BumpRecordPath = GrassDir + "/GroundBumpRecord.asset";

        static List<Terrain> AllTerrains()
        {
            var all = new List<Terrain>();
            foreach (var t in FindObjectsByType<Terrain>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (t.terrainData != null) all.Add(t);
            all.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            return all;
        }

        static City10GroundBumpRecord LoadBumpRecord(bool create)
        {
            var rec = AssetDatabase.LoadAssetAtPath<City10GroundBumpRecord>(BumpRecordPath);
            if (rec == null && create)
            {
                rec = CreateInstance<City10GroundBumpRecord>();
                AssetDatabase.CreateAsset(rec, BumpRecordPath);
            }
            return rec;
        }

        // 世界座標 → 那個位置的地形（地形是整齊排列的格子）
        class TerrainGrid
        {
            readonly Dictionary<Vector2Int, Terrain> map = new Dictionary<Vector2Int, Terrain>();
            readonly float rx, rz, sx, sz;
            public TerrainGrid()
            {
                var all = AllTerrains();
                if (all.Count == 0) return;
                rx = all[0].transform.position.x; rz = all[0].transform.position.z;
                sx = all[0].terrainData.size.x; sz = all[0].terrainData.size.z;
                foreach (var t in all)
                {
                    var o = t.transform.position;
                    map[new Vector2Int(Mathf.RoundToInt((o.x - rx) / sx), Mathf.RoundToInt((o.z - rz) / sz))] = t;
                }
            }
            public bool GroundY(float x, float z, out float y)
            {
                y = 0f;
                if (map.Count == 0) return false;
                if (!map.TryGetValue(new Vector2Int(Mathf.FloorToInt((x - rx) / sx), Mathf.FloorToInt((z - rz) / sz)), out var t)) return false;
                var o = t.transform.position;
                var size = t.terrainData.size;
                y = o.y + t.terrainData.GetInterpolatedHeight((x - o.x) / size.x, (z - o.z) / size.z);
                return true;
            }
        }

        City10GroundBumpRecord.Entry BumpParamsFromSettings(string tile) => new City10GroundBumpRecord.Entry
        {
            tile = tile,
            bumpHeight = s.bumpHeight, bumpScale = s.bumpScale,
            rollHeight = s.rollHeight, rollScale = s.rollScale,
            clearance = s.bumpClearance, blend = s.bumpBlend,
            obstacleMask = s.obstacleMask,
        };

        // record = false 只用在預覽：改高度但不記紀錄（呼叫的人自己備份、還原高度）
        public void AddBumps(List<Terrain> terrains, bool undo, bool record)
        {
            var rec = record ? LoadBumpRecord(true) : null;
            var grid = new TerrainGrid();
            Physics.SyncTransforms();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            int done = 0, skipped = 0;
            try
            {
                for (int ti = 0; ti < terrains.Count; ti++)
                {
                    var t = terrains[ti];
                    if (EditorUtility.DisplayCancelableProgressBar("地面起伏", t.name, ti / (float)terrains.Count)) break;
                    if (rec != null && rec.Find(t.name) != null) { skipped++; continue; }
                    var e = BumpParamsFromSettings(t.name);
                    var obs = ScanObstacles(t, e, grid);
                    ApplyHeightDelta(t, BumpOffsets(t, e, obs), 1f, undo);
                    if (rec != null)
                    {
                        if (undo) Undo.RecordObject(rec, "地面起伏");
                        StoreObstacles(e, obs);                                    // 記下當時的障礙物：之後移除、更新才減得乾淨
                        rec.entries.Add(e);
                        EditorUtility.SetDirty(rec);
                    }
                    done++;
                }
            }
            finally { EditorUtility.ClearProgressBar(); ClearBaseCache(); }
            if (record) AssetDatabase.SaveAssets();
            lastReport = $"加了起伏：{done} 塊；已經有起伏、跳過：{skipped} 塊；耗時 {sw.Elapsed.TotalSeconds:F1} 秒。記得重新烘焙 NavMesh。";
            Debug.Log("[City10GrassTool] " + lastReport);
        }

        public void RemoveBumps(List<Terrain> terrains, bool undo)
        {
            var rec = LoadBumpRecord(false);
            if (rec == null) { lastReport = "沒有起伏的紀錄（GroundBumpRecord.asset）"; return; }
            var grid = new TerrainGrid();
            Physics.SyncTransforms();
            int done = 0, legacy = 0;
            try
            {
                for (int ti = 0; ti < terrains.Count; ti++)
                {
                    var t = terrains[ti];
                    if (EditorUtility.DisplayCancelableProgressBar("移除起伏", t.name, ti / (float)terrains.Count)) break;
                    var e = rec.Find(t.name);
                    if (e == null) continue;
                    var obs = StoredObstacles(e);
                    if (obs == null) { obs = ScanObstacles(t, e, grid); legacy++; }   // 舊紀錄沒存障礙物：照現在的建築、道路重算
                    ApplyHeightDelta(t, BumpOffsets(t, e, obs), -1f, undo);
                    if (undo) Undo.RecordObject(rec, "移除起伏");
                    rec.entries.Remove(e);
                    EditorUtility.SetDirty(rec);
                    done++;
                }
            }
            finally { EditorUtility.ClearProgressBar(); ClearBaseCache(); }
            AssetDatabase.SaveAssets();
            lastReport = $"移除了 {done} 塊地形的起伏" +
                         (legacy > 0 ? $"（其中 {legacy} 塊是舊紀錄，沒存當時的障礙物，照現在的建築和道路重算；加起伏之後蓋過東西的話會減不乾淨）" : "") +
                         "。記得重新烘焙 NavMesh。";
            Debug.Log("[City10GrassTool] " + lastReport);
        }

        // ---------------------------------------------------------------- 起伏跟著建築、道路更新（2026-12-02）
        // Jin：重烘城市之後路跟著小凸起波浪，路上還長草；以後蓋新城市不要再發生。
        // 原因：起伏只避開「加的當下」場景裡的建築、道路；紀錄只存參數，移除時照現在的障礙物重算，跟當初加的對不上。
        // 做法：紀錄多存當時的障礙物格子（行程編碼），起伏可以一分不差地重算。
        //   · BaseHeight：地形高度扣掉起伏。城市規劃、建築貼地形、道路都照這個高度放。
        //   · RefreshBumps：照現在的障礙物重算起伏，新舊相減一次寫入。生成城市、重做道路之後自動呼叫，
        //     建築、道路旁「保持平的距離」內就回到 BaseHeight，剛好是建築、道路照的高度。
        //   · RefillGrass：更新起伏的地形，有草的重填（草避開新的建築、道路）。
        //   · ForgetBumps：Heightmap → Terrain 重新匯入的地形，高度已經沒有起伏，紀錄跟著刪。

        // 障礙物格子：這塊地形往外多 M 格（隔壁地形上的建築也算得到，邊界兩邊結果一樣），每格 BumpCell
        sealed class ObstacleGrid
        {
            public int W, H, M;
            public bool[] Hit;
        }

        static ObstacleGrid ScanObstacles(Terrain t, City10GroundBumpRecord.Entry e, TerrainGrid grid)
        {
            var size = t.terrainData.size;
            var o = t.transform.position;
            float reach = e.clearance + e.blend;
            int m = Mathf.CeilToInt(reach / BumpCell) + 1;
            int gx = Mathf.RoundToInt(size.x / BumpCell), gz = Mathf.RoundToInt(size.z / BumpCell);
            var g = new ObstacleGrid { W = gx + 1 + 2 * m, H = gz + 1 + 2 * m, M = m };
            g.Hit = new bool[g.W * g.H];
            var buf = new Collider[16];
            var half = new Vector3(BumpCell * 0.5f, 2f, BumpCell * 0.5f);
            for (int j = 0; j < g.H; j++)
            {
                float wz = o.z + (j - m) * BumpCell;
                for (int i = 0; i < g.W; i++)
                {
                    float wx = o.x + (i - m) * BumpCell;
                    if (!grid.GroundY(wx, wz, out float gy)) continue;
                    int n = Physics.OverlapBoxNonAlloc(new Vector3(wx, gy + 1f, wz), half, buf, Quaternion.identity, e.obstacleMask, QueryTriggerInteraction.Ignore);
                    for (int k = 0; k < n; k++)
                        if (!(buf[k] is TerrainCollider)) { g.Hit[j * g.W + i] = true; break; }
                }
            }
            return g;
        }

        // 行程編碼：從「不是障礙物」開始，輪流記連續幾格
        static void StoreObstacles(City10GroundBumpRecord.Entry e, ObstacleGrid g)
        {
            var runs = new List<int>();
            bool cur = false;
            int n = 0;
            foreach (bool b in g.Hit)
            {
                if (b == cur) n++;
                else { runs.Add(n); cur = b; n = 1; }
            }
            runs.Add(n);
            e.gridW = g.W; e.gridH = g.H; e.gridMargin = g.M;
            e.obstacleRuns = runs.ToArray();
        }

        static ObstacleGrid StoredObstacles(City10GroundBumpRecord.Entry e)
        {
            if (e.obstacleRuns == null || e.obstacleRuns.Length == 0 || e.gridW <= 0 || e.gridH <= 0) return null;
            var g = new ObstacleGrid { W = e.gridW, H = e.gridH, M = e.gridMargin, Hit = new bool[e.gridW * e.gridH] };
            int i = 0;
            bool cur = false;
            foreach (int n in e.obstacleRuns)
            {
                if (cur) for (int k = 0; k < n && i + k < g.Hit.Length; k++) g.Hit[i + k] = true;
                i += n;
                cur = !cur;
            }
            return g;
        }

        static bool SameObstacles(ObstacleGrid a, ObstacleGrid b)
        {
            if (a.W != b.W || a.H != b.H || a.M != b.M) return false;
            for (int i = 0; i < a.Hit.Length; i++) if (a.Hit[i] != b.Hit[i]) return false;
            return true;
        }

        // 高度 += sign × delta（公尺，[z, x]）
        static void ApplyHeightDelta(Terrain t, float[,] delta, float sign, bool undo)
        {
            var d = t.terrainData;
            if (undo) Undo.RegisterCompleteObjectUndo(d, "地面起伏");
            int r = d.heightmapResolution;
            var h = d.GetHeights(0, 0, r, r);
            float inv = 1f / d.size.y;
            for (int z = 0; z < r; z++)
                for (int x = 0; x < r; x++)
                    h[z, x] = Mathf.Clamp01(h[z, x] + sign * delta[z, x] * inv);
            d.SetHeights(0, 0, h);
            EditorUtility.SetDirty(d);
        }

        // 每個高度圖取樣點要加幾公尺（[z, x]）：雜訊 × 離障礙物的遮罩
        static float[,] BumpOffsets(Terrain t, City10GroundBumpRecord.Entry e, ObstacleGrid g)
        {
            var d = t.terrainData;
            int r = d.heightmapResolution;
            var size = d.size;
            var o = t.transform.position;
            int W = g.W, H = g.H, m = g.M;

            // 1. 到最近障礙物的距離（兩趟 chamfer）
            const float Far = 1e6f;
            var dist = new float[W * H];
            for (int i = 0; i < dist.Length; i++) dist[i] = g.Hit[i] ? 0f : Far;
            float c1 = BumpCell, c2 = BumpCell * 1.41421356f;
            for (int j = 0; j < H; j++)
                for (int i = 0; i < W; i++)
                {
                    int idx = j * W + i;
                    float v = dist[idx];
                    if (i > 0) v = Mathf.Min(v, dist[idx - 1] + c1);
                    if (j > 0)
                    {
                        v = Mathf.Min(v, dist[idx - W] + c1);
                        if (i > 0) v = Mathf.Min(v, dist[idx - W - 1] + c2);
                        if (i < W - 1) v = Mathf.Min(v, dist[idx - W + 1] + c2);
                    }
                    dist[idx] = v;
                }
            for (int j = H - 1; j >= 0; j--)
                for (int i = W - 1; i >= 0; i--)
                {
                    int idx = j * W + i;
                    float v = dist[idx];
                    if (i < W - 1) v = Mathf.Min(v, dist[idx + 1] + c1);
                    if (j < H - 1)
                    {
                        v = Mathf.Min(v, dist[idx + W] + c1);
                        if (i < W - 1) v = Mathf.Min(v, dist[idx + W + 1] + c2);
                        if (i > 0) v = Mathf.Min(v, dist[idx + W - 1] + c2);
                    }
                    dist[idx] = v;
                }

            // 2. 每個取樣點：雜訊 × 離障礙物的遮罩
            var off = new float[r, r];
            float blend = Mathf.Max(e.blend, 0.001f);
            for (int z = 0; z < r; z++)
            {
                float wz = o.z + z / (float)(r - 1) * size.z;
                float fz = (wz - o.z) / BumpCell + m;
                int j0 = Mathf.Clamp(Mathf.FloorToInt(fz), 0, H - 2);
                float tz = Mathf.Clamp01(fz - j0);
                for (int x = 0; x < r; x++)
                {
                    float wx = o.x + x / (float)(r - 1) * size.x;
                    float fx = (wx - o.x) / BumpCell + m;
                    int i0 = Mathf.Clamp(Mathf.FloorToInt(fx), 0, W - 2);
                    float tx = Mathf.Clamp01(fx - i0);
                    float dd = Mathf.Lerp(Mathf.Lerp(dist[j0 * W + i0], dist[j0 * W + i0 + 1], tx),
                                          Mathf.Lerp(dist[(j0 + 1) * W + i0], dist[(j0 + 1) * W + i0 + 1], tx), tz);
                    float mask = Mathf.Clamp01((dd - e.clearance) / blend);
                    mask = mask * mask * (3f - 2f * mask);
                    if (mask <= 0f) continue;
                    off[z, x] = mask * (e.bumpHeight * BumpNoise(wx, wz, e.bumpScale) + e.rollHeight * RollNoise(wx, wz, e.rollScale));
                }
            }
            return off;
        }

        /// <summary>照現在場景裡的建築、道路重算這些地形的起伏（舊的照紀錄裡存的障礙物減掉、新的加上，一次寫入）。
        /// 沒加過起伏的地形不動；障礙物沒變的跳過。舊紀錄（沒存障礙物）不改高度，只把現在的障礙物存起來。回傳報告。</summary>
        public static string RefreshBumps(List<Terrain> terrains, bool undo)
        {
            var rec = LoadBumpRecord(false);
            if (rec == null) return "沒有起伏的紀錄，不用更新";
            var grid = new TerrainGrid();
            Physics.SyncTransforms();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            int changed = 0, same = 0, legacy = 0, none = 0;
            try
            {
                for (int ti = 0; ti < terrains.Count; ti++)
                {
                    var t = terrains[ti];
                    if (EditorUtility.DisplayCancelableProgressBar("更新地面起伏", t.name, ti / (float)terrains.Count)) break;
                    var e = rec.Find(t.name);
                    if (e == null) { none++; continue; }
                    var now = ScanObstacles(t, e, grid);
                    var old = StoredObstacles(e);
                    if (old == null) legacy++;
                    else if (SameObstacles(old, now)) { same++; continue; }
                    else
                    {
                        var a = BumpOffsets(t, e, old);
                        var b = BumpOffsets(t, e, now);
                        int r = a.GetLength(0);
                        for (int z = 0; z < r; z++)
                            for (int x = 0; x < r; x++) b[z, x] -= a[z, x];
                        ApplyHeightDelta(t, b, 1f, undo);
                        changed++;
                    }
                    if (undo) Undo.RecordObject(rec, "更新地面起伏");
                    StoreObstacles(e, now);
                    EditorUtility.SetDirty(rec);
                }
            }
            finally { EditorUtility.ClearProgressBar(); ClearBaseCache(); }
            AssetDatabase.SaveAssets();
            string rep = $"更新起伏：{terrains.Count} 塊裡重算 {changed} 塊、障礙物沒變 {same} 塊、沒有起伏 {none} 塊；{sw.Elapsed.TotalSeconds:F1} 秒";
            if (legacy > 0) rep += $"。{legacy} 塊是舊紀錄（沒存加起伏時的障礙物）：高度沒改，只存了現在的障礙物；如果加起伏之後在那裡蓋過東西，那幾塊要重新匯入再加起伏";
            return rep;
        }

        // 起伏的快取（TerrainData → 公尺 [z, x]，沒有起伏 = null）。紀錄改了、Undo 之後清掉
        static readonly Dictionary<int, float[,]> baseCache = new Dictionary<int, float[,]>();
        static TerrainGrid baseGrid;

        static void ClearBaseCache() { baseCache.Clear(); baseGrid = null; }

        [InitializeOnLoadMethod]
        static void HookUndo() => Undo.undoRedoPerformed += ClearBaseCache;

        static float[,] CurrentOffsets(Terrain t)
        {
            int id = t.terrainData.GetInstanceID();
            if (baseCache.TryGetValue(id, out var off)) return off;
            off = null;
            var rec = LoadBumpRecord(false);
            var e = rec != null ? rec.Find(t.name) : null;
            if (e != null)
            {
                var g = StoredObstacles(e);
                if (g == null) g = ScanObstacles(t, e, baseGrid ??= new TerrainGrid());   // 舊紀錄：照現在的障礙物估
                off = BumpOffsets(t, e, g);
            }
            baseCache[id] = off;
            return off;
        }

        /// <summary>地形高度扣掉起伏（世界 y）。城市規劃、建築貼地形、道路都照這個高度放：
        /// 之後 RefreshBumps 把建築、道路旁的起伏拿掉，那裡的地面剛好就是這個高度。</summary>
        public static float BaseHeight(Terrain t, float wx, float wz)
        {
            var d = t.terrainData;
            var o = t.transform.position;
            var size = d.size;
            float u = (wx - o.x) / size.x, v = (wz - o.z) / size.z;
            float h = o.y + d.GetInterpolatedHeight(u, v);
            var off = CurrentOffsets(t);
            if (off == null) return h;
            int r = d.heightmapResolution;
            float fx = Mathf.Clamp01(u) * (r - 1), fz = Mathf.Clamp01(v) * (r - 1);
            int x0 = Mathf.Min((int)fx, r - 2), z0 = Mathf.Min((int)fz, r - 2);
            float tx = fx - x0, tz = fz - z0;
            return h - Mathf.Lerp(Mathf.Lerp(off[z0, x0], off[z0, x0 + 1], tx),
                                  Mathf.Lerp(off[z0 + 1, x0], off[z0 + 1, x0 + 1], tx), tz);
        }

        /// <summary>場景裡跟這個世界座標範圍（XZ，往外多 margin 公尺）重疊的地形（包含被 TerrainStreamer 關掉的）。</summary>
        public static List<Terrain> TerrainsOverlapping(Rect worldXZ, float margin)
        {
            var list = new List<Terrain>();
            float x0 = worldXZ.xMin - margin, x1 = worldXZ.xMax + margin, z0 = worldXZ.yMin - margin, z1 = worldXZ.yMax + margin;
            foreach (var t in AllTerrains())
            {
                var o = t.transform.position;
                var s = t.terrainData.size;
                if (o.x <= x1 && o.x + s.x >= x0 && o.z <= z1 && o.z + s.z >= z0) list.Add(t);
            }
            return list;
        }

        /// <summary>重填這些地形裡已經填過草的（沒有草的不動）。回傳報告。</summary>
        public static string RefillGrass(List<Terrain> terrains)
        {
            var has = new List<Terrain>();
            foreach (var t in terrains)
                if (t.terrainData != null && t.terrainData.detailPrototypes.Length > 0) has.Add(t);
            if (has.Count == 0) return "這些地形都沒填過草，不用重填";
            var w = CreateInstance<City10GrassTool>();
            try
            {
                w.Fill(has, false);
                return w.lastReport;
            }
            finally { DestroyImmediate(w); }
        }

        /// <summary>這些地形重新匯入了（高度已經沒有起伏）：刪掉它們的起伏紀錄。回傳刪了幾筆。</summary>
        public static int ForgetBumps(ICollection<string> tileNames)
        {
            var rec = LoadBumpRecord(false);
            ClearBaseCache();
            if (rec == null || tileNames.Count == 0) return 0;
            var set = new HashSet<string>(tileNames);
            int n = rec.entries.RemoveAll(e => set.Contains(e.tile));
            if (n > 0)
            {
                EditorUtility.SetDirty(rec);
                AssetDatabase.SaveAssets();
            }
            return n;
        }

        // 小凸起：一顆顆分開的土丘（雜訊低的地方是平的）
        static float BumpNoise(float wx, float wz, float scale)
        {
            float qx = wx / Mathf.Max(scale, 0.01f), qz = wz / Mathf.Max(scale, 0.01f);
            float n = DemValueNoise(qx + 31.7f, qz + 12.9f) * 0.65f + DemValueNoise(qx * 2.17f + 5.3f, qz * 2.17f + 71.1f) * 0.35f;
            float t = Mathf.Clamp01((n - 0.3f) / 0.5f);
            return t * t * (3f - 2f * t);
        }

        // 大起伏：連續的緩坡
        static float RollNoise(float wx, float wz, float scale)
        {
            float qx = wx / Mathf.Max(scale, 0.01f), qz = wz / Mathf.Max(scale, 0.01f);
            float n = DemValueNoise(qx + 211.3f, qz + 97.1f) * 0.7f + DemValueNoise(qx * 2.03f + 19.9f, qz * 2.03f + 3.7f) * 0.3f;
            return n * n * (3f - 2f * n);
        }

        // ---------------------------------------------------------------- 顯示距離

        // 草的淡出跟著顯示距離：_FadeEnd = 距離 − 2，_FadeStart 照原本 40/78 的比例
        void ApplyFade()
        {
            var gm = AssetDatabase.LoadAssetAtPath<Material>(MatPath);
            if (gm == null || !gm.HasProperty("_FadeEnd")) return;
            float end = Mathf.Max(s.detailDistance - 2f, 1f);
            Undo.RecordObject(gm, "草的顯示距離");
            gm.SetFloat("_FadeEnd", end);
            gm.SetFloat("_FadeStart", end * (40f / 78f));
            EditorUtility.SetDirty(gm);
        }

        void ApplyDistance()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (prefab == null) { lastReport = "找不到草的 prefab"; return; }
            var list = new List<Terrain>();
            foreach (var t in FindObjectsByType<Terrain>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (t.terrainData != null && FindPrototype(t.terrainData, prefab) >= 0) list.Add(t);
            Undo.RecordObjects(list.ToArray(), "草的顯示距離");
            foreach (var t in list)
            {
                t.detailObjectDistance = s.detailDistance;
                EditorUtility.SetDirty(t);
                UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(t.gameObject.scene);
            }
            ApplyFade();
            AssetDatabase.SaveAssets();
            lastReport = $"{list.Count} 塊地形的 Detail Distance 設成 {s.detailDistance:F0} m，草在 {s.detailDistance - 2f:F0} m 淡完（要存場景）";
        }

        // ---------------------------------------------------------------- 有草的地形材質
        // <原材質>_Grass.mat（放在 Grass 資料夾）：每次填草都從原材質重新複製全部屬性（地域顏色改了會跟上），
        // 再把 _Grass* 設回這個版本自己的值、打開 _GrassAmount。原材質的 GUID 記在 importer 的 userData，清除草時換回去。
        static readonly string[] GrassFloatProps = { "_GrassColorNoiseScale", "_GrassScale", "_GrassNormalStrength", "_GrassBare",
            "_L1Real", "_L1Scale", "_L1TintScale", "_L1NormalStrength", "_L1EdgeNoise", "_L1EdgeScale", "_L1EdgeSoft",
            "_ReliefExaggeration", "_ReliefFadeSlope",
            "_GrassDryCoverage", "_GrassDrySlope", "_GrassSaturation", "_GrassContrast", "_GrassContrastNear", "_GrassDarkContrastMax", "_GrassFarScale", "_GrassFarStart", "_GrassFarEnd" };
        static readonly string[] GrassColorProps = { "_GrassColor", "_GrassColor2", "_L1Tint", "_L1Tint2" };

        // 草地斑塊：跟 DEM/Terrain 的草地權重同一個算法（DemValueNoise 照抄），草葉的空地跟地面的空地才對得上
        static float Frac(float v) => v - Mathf.Floor(v);
        static float DemHash21(float px, float py)
        {
            px = Frac(px * 123.34f); py = Frac(py * 456.21f);
            float dd = px * (px + 45.32f) + py * (py + 45.32f);
            px += dd; py += dd;
            return Frac(px * py);
        }
        static float DemValueNoise(float x, float y)
        {
            float ix = Mathf.Floor(x), iy = Mathf.Floor(y), fx = x - ix, fy = y - iy;
            float ux = fx * fx * (3f - 2f * fx), uy = fy * fy * (3f - 2f * fy);
            float a = DemHash21(ix, iy), b = DemHash21(ix + 1, iy), c = DemHash21(ix, iy + 1), d = DemHash21(ix + 1, iy + 1);
            return Mathf.Lerp(Mathf.Lerp(a, b, ux), Mathf.Lerp(c, d, ux), uy);
        }
        static float GrassPatch(float wx, float wz, float scale, float coverage, float soft)
        {
            float qx = wx / Mathf.Max(scale, 0.01f), qz = wz / Mathf.Max(scale, 0.01f);
            float pn = DemValueNoise(qx + 101.3f, qz + 57.9f) * 0.65f + DemValueNoise(qx * 2.9f + 13.1f, qz * 2.9f + 7.7f) * 0.35f;
            float t = Mathf.Clamp01((pn - (1f - coverage) + soft) / (2f * soft));
            return t * t * (3f - 2f * t);
        }

        // 第 1 層權重加雜訊再收邊：跟 DEM/Terrain 的 DemL1Edge 同一個算法，改一邊要改另一邊
        public static float L1Edge(float wy, float wx, float wz, float noise, float scale, float soft)
        {
            float qx = wx / Mathf.Max(scale, 0.01f), qz = wz / Mathf.Max(scale, 0.01f);
            float n = DemValueNoise(qx + 53.1f, qz + 17.9f) * 0.6f + DemValueNoise(qx * 2.6f + 9.7f, qz * 2.6f + 61.3f) * 0.4f;
            float s = Mathf.Max(soft, 0.001f);
            float v = Mathf.Clamp01((wy + (n - 0.5f) * noise - (0.5f - s)) / (2f * s));
            return v * v * (3f - 2f * v);
        }

        static Material OriginalOf(Material m)
        {
            if (m == null) return null;
            var imp = AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(m));
            if (imp == null || string.IsNullOrEmpty(imp.userData)) return null;
            return AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(imp.userData));
        }

        Material GrassTerrainMaterial(Material current, TerrainData d)
        {
            if (current == null || !current.HasProperty("_GrassAmount")) return current;
            var orig = OriginalOf(current) ?? current;
            string path = $"{GrassDir}/{orig.name}_Grass.mat";
            var v = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (v == null)
            {
                v = new Material(orig) { name = orig.name + "_Grass" };
                AssetDatabase.CreateAsset(v, path);
                var imp = AssetImporter.GetAtPath(path);
                imp.userData = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(orig));
                imp.SaveAndReimport();
                v = AssetDatabase.LoadAssetAtPath<Material>(path);
                // 草地貼圖：預設用這塊地形第 0 層 Terrain Layer 的貼圖（Grass_A）
                var lay = d.terrainLayers.Length > 0 ? d.terrainLayers[0] : null;
                if (lay != null && lay.diffuseTexture != null) v.SetTexture("_GrassTex", lay.diffuseTexture);
                if (lay != null && lay.normalMapTexture != null) v.SetTexture("_GrassNormal", lay.normalMapTexture);
            }
            else
            {
                // 保留這個版本自己調過的草地色，其他照原材質
                var fl = new float[GrassFloatProps.Length];
                var co = new Color[GrassColorProps.Length];
                for (int i = 0; i < fl.Length; i++) fl[i] = v.GetFloat(GrassFloatProps[i]);
                for (int i = 0; i < co.Length; i++) co[i] = v.GetColor(GrassColorProps[i]);
                var gtex = v.GetTexture("_GrassTex");
                var gnrm = v.GetTexture("_GrassNormal");
                v.CopyPropertiesFromMaterial(orig);
                v.SetTexture("_GrassTex", gtex);
                v.SetTexture("_GrassNormal", gnrm);
                for (int i = 0; i < fl.Length; i++) v.SetFloat(GrassFloatProps[i], fl[i]);
                for (int i = 0; i < co.Length; i++) v.SetColor(GrassColorProps[i], co[i]);
            }
            v.SetFloat("_GrassAmount", 1f);
            v.SetFloat("_GrassSlopeStart", s.slopeStart);
            v.SetFloat("_GrassSlopeEnd", s.slopeEnd);
            v.SetFloat("_GrassPatchScale", s.patchScale);
            v.SetFloat("_GrassPatchCoverage", s.patchCoverage);
            v.SetFloat("_GrassPatchSoftness", Mathf.Max(s.patchSoftness, 0.001f));
            EditorUtility.SetDirty(v);
            SyncBladeMaterial(AssetDatabase.LoadAssetAtPath<Material>(MatPath), v);
            return v;
        }

        // 草葉的顏色改成讀地面：把地形草地的貼圖、尺度、色調、大範圍明暗抄到 DEM/Grass（兩邊同一套算法）
        public static void SyncBladeMaterial(Material gm, Material terrainGrass)
        {
            if (gm == null || terrainGrass == null || !gm.HasProperty("_UseGround")) return;
            Undo.RecordObject(gm, "同步草葉顏色");
            gm.SetFloat("_UseGround", 1f);
            gm.SetTexture("_GroundTex", terrainGrass.GetTexture("_GrassTex"));
            gm.SetFloat("_GroundScale", terrainGrass.GetFloat("_GrassScale"));
            gm.SetColor("_GroundTint", terrainGrass.GetColor("_GrassColor"));
            gm.SetColor("_GroundTint2", terrainGrass.GetColor("_GrassColor2"));
            gm.SetFloat("_ColorNoiseScale", terrainGrass.GetFloat("_GrassColorNoiseScale"));
            gm.SetFloat("_GroundMacroScale", terrainGrass.GetFloat("_NoiseScale"));
            gm.SetFloat("_GroundMacroStrength", terrainGrass.GetFloat("_NoiseStrength"));
            // 草地重建（2026-11-30）：乾濕、對比、飽和度、距離混合
            if (gm.HasProperty("_GroundDryCoverage") && terrainGrass.HasProperty("_GrassDryCoverage"))
            {
                gm.SetFloat("_GroundDryCoverage", terrainGrass.GetFloat("_GrassDryCoverage"));
                gm.SetFloat("_GroundDrySlope", terrainGrass.GetFloat("_GrassDrySlope"));
                gm.SetFloat("_GroundSaturation", terrainGrass.GetFloat("_GrassSaturation"));
                gm.SetFloat("_GroundContrast", terrainGrass.GetFloat("_GrassContrast"));
                gm.SetFloat("_GroundContrastNear", terrainGrass.GetFloat("_GrassContrastNear"));
                gm.SetFloat("_GroundDarkContrastMax", terrainGrass.GetFloat("_GrassDarkContrastMax"));
                gm.SetFloat("_GroundFarScale", terrainGrass.GetFloat("_GrassFarScale"));
                gm.SetFloat("_GroundFarStart", terrainGrass.GetFloat("_GrassFarStart"));
                gm.SetFloat("_GroundFarEnd", terrainGrass.GetFloat("_GrassFarEnd"));
            }
            EditorUtility.SetDirty(gm);
        }

        static float Hash01(int x, int y, int seed)
        {
            unchecked
            {
                uint h = (uint)(x * 73856093) ^ (uint)(y * 19349663) ^ (uint)(seed * 83492791);
                h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15;
                return (h & 0xFFFFFF) / 16777216f;
            }
        }

        void Clear(List<Terrain> terrains)
        {
            var tool = AllToolPrefabs();
            int n = 0;
            foreach (var t in terrains)
            {
                var d = t.terrainData;
                var protos = new List<DetailPrototype>(d.detailPrototypes);
                int before = protos.Count;
                protos.RemoveAll(pr => pr.prototype != null && tool.Contains(pr.prototype));
                if (protos.Count == before) continue;
                Undo.RegisterCompleteObjectUndo(d, "清除草");
                d.detailPrototypes = protos.ToArray();
                if (protos.Count == 0) d.SetDetailResolution(0, 8);
                EditorUtility.SetDirty(d);
                var orig = OriginalOf(t.materialTemplate);
                if (orig != null)
                {
                    Undo.RecordObject(t, "清除草");
                    t.materialTemplate = orig;
                    EditorUtility.SetDirty(t);
                    UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(t.gameObject.scene);
                }
                t.Flush();
                n++;
            }
            AssetDatabase.SaveAssets();
            lastReport = $"清除了 {n} 塊地形的草";
        }
    }
}
