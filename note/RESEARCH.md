# 視覺研究紀錄

## 2026-11-30：高處俯瞰草地看起來很廉價（第二次提出）

### 缺陷描述
玩家在 15～40 m 高往下看（Jin 的遊戲截圖 OneDrive/圖片/Claude/PSO2 Refence/Screenshot 2026-11-30 230026.jpg），
草地像一張均勻的螢光綠絨布／人工草皮。截圖量測（草地區域）：色相約 73°（黃綠）、飽和度 0.63～0.69、
亮度標準差只有 0.027～0.032（幾乎沒有明暗變化）。

### 之前的做法為什麼失敗
1. 第一次（同日稍早，「30 m 以上地面很難看」）：判斷主因是甲乙色調切換的迷彩斑，把色調乙改成跟甲同色相、尺度拉到 160 m。
   迷彩斑沒了，但等於把唯一的中尺度變化也拿掉，結果更均勻。
2. 草地貼圖只有 4 m 一格（+ 0.27 倍旋轉疊層 ≈ 15 m，權重 0.3）。15 m 以外 4 m 那層的 mipmap 平均成單色，
   15 m 疊層權重太低，中遠距離的細節全部消失，只剩 240 m 的大範圍明暗雜訊（強度 0.12）→ 模糊的噴槍污漬。
3. 色調 (0.85,1.1,1.05) 把綠色往上推，加上沒有「乾／濕」之類的色相變化，整片同一個顏色。
4. 打光：兩色調卡通光 + 起伏誇張 2，緩坡讀得出來，但沒有中尺度的明暗結構。

### 參考來源
- Mason Stevenson, "Techniques for Hiding Repetitive Terrain Textures In Unreal" (2024)
  https://masonstevenson-dev.github.io/posts/2024-09-20-LandscapeTilingTechniques
  - 近（Detail）／中（Macro）／遠（Global）三個尺度。他認為效果最好的是「距離混合」：同一張貼圖用兩個尺度取樣，
    照相機距離（CameraDepthFade）混合；代價是 2～3 倍取樣。轉換距離要挑好，不然會看到交界。
  - 顏色變化用遮罩乘上色調；但「單純的雜訊遮罩看起來不自然」，用坡度、侵蝕、乾河床之類有意義的遮罩比較好。
  - 遠處靠草、建築、地形、霧遮住重複。
- Unity Shader Graph 17.3 Terrain Samples, "Problems and Solutions"
  https://docs.unity3d.com/Packages/com.unity.shadergraph@17.3/manual/Shader-Graph-Sample-Terrain-Solutions.html
  - Rotation：取樣兩次，第二次旋轉 90°，用大尺度遮罩混合（我們現在的 0.27 倍旋轉疊層就是這個，但是固定 0.3 權重）。
  - DistanceFade：近景 shader 跟遠景之間用距離淡入淡出（例：開始 60、長度 40）。
  - 不同層用不同的 tiling 倍率、用草遮蓋。
- Epic UDK Terrain Advanced Textures / Landscape Materials（https://docs.unrealengine.com/udk/Three/TerrainAdvancedTextures.html）
  - 照觀看距離從細節貼圖轉換到大尺度 macro 貼圖；單一尺寸的貼圖能裝的細節有限，放大尺度藏重複但近看糊。
- Project Magrathea grass（https://rspencer01.github.io/PM4/grass-bump.html）／UE 論壇「Getting ground color for grass」
  - 地面「乾燥度」決定草色：越乾越黃、越濕越深綠；草葉顏色跟著地面色圖（CryEngine 也這樣做）。

### 專業做法的關鍵步驟（套到本專案）
1. 距離混合三尺度：近 4 m（現有）、中 ≈ 15 m（現有旋轉層）、遠 ≈ 45 m（新增，再旋轉一次）。
   權重照相機距離：30 m 內近層為主；30～120 m 逐漸換成中、遠層為主（smoothstep），中遠距離保留貼圖本身的明暗結構，
   不再被 mipmap 平均成單色。成本：多 1 次取樣（草地權重 > 0 才取）。
2. 有意義的顏色遮罩（乾／濕）：乾燥度 = 坡度（越陡越乾）+ 兩層世界座標雜訊（尺度 60 m / 18 m，用 domain warp 打散成不規則形狀）。
   濕 → 偏深、偏藍綠；乾 → 偏黃、去飽和、稍亮。取代現在的甲乙色調二選一。
3. 降飽和、拉開明暗：整體目標飽和度約 0.45～0.5（現在 0.65），亮度變化約是現在的 2 倍。
4. 草葉（DEM/Grass 的 GrassGroundColor）用同一套算法（兩邊要一起改），草葉跟地面同色的原則不變。
5. 驗證：跟 Jin 截圖同樣的高度（15～40 m）拍改前改後；量飽和度和亮度標準差；先拍遠景給 Jin 看才存進材質。

### 2026-11-30 補充：A／A2 被否決（「太暗，不像 PSO2」）→ 用 PSO2 截圖量目標值
- A／A2 照「降飽和 + 拉對比」做，草地變成暗橄欖色。Jin 補了 PSO2 NGS 截圖（OneDrive/圖片/Claude/PSO2 Refence/editor-*.png 等）。
- 量 PSO2 草地區域（5 張）：色相 88～105°（正綠，不是黃綠）、飽和度 0.19～0.35、亮度 0.49～0.63、亮度標準差 0.075～0.10；
  RGB 例 (0.47,0.53,0.38)，藍色通道高（天空色的環境光，整體偏淡、偏冷）。泥土 (0.51,0.47,0.41)～(0.73,0.69,0.60)，淺米色。
  我們原本：色相 74°、飽和度 0.69、亮度 0.44、標準差 0.027，藍色只有 0.13。
- 結論：PSO2 是「亮、低飽和、偏冷的綠，明暗變化大」，不是暗。之前降飽和的方向對，但亮度要拉高、色相要往綠／藍移。
- 做法：照目標值網格搜尋參數（drygrid 腳本，拍 15 m、30 m 高兩個角度量統計）。另外「遠處需要高對比、近處不需要」：
  mipmap 把遠處明暗平均掉，所以對比跟距離混合一起變（_GrassContrastNear 近、_GrassContrast 遠）。
- 版本 F：濕 (0.80,1.42,1.49)、乾 (1.35,1.46,1.34)、飽和度 0.5、對比 近 1.4／遠 2.8、乾面積 0.35、大範圍明暗 0.2、
  乾濕尺度 60 m、遠層 45 m（30～120 m）。量到：色相 92～94°、飽和度 0.31～0.32、亮度 0.54～0.57、標準差 0.046～0.075。
- 色相偏移原則（論壇建議）：暗部往藍、亮部往黃，不要只降亮度或飽和度，顏色會髒。

## 2026-12-01：泥土地（地形第 1 層）石頭放大很不自然、顏色被改太淡（Jin 否決一次）

### 缺陷描述
照 PSO2 的泥土數值把黑沙調成淡米色，又照草地的做法加了 0.27 倍旋轉層和 45 m 遠層。Jin：「沒說配色也要一樣，喜歡之前較深的泥土」「石頭看起來非常大，很不自然」。

### 之前的做法為什麼失敗
- 把「PSO2 的美術風格」當成要照抄 PSO2 的顏色。
- 黑沙貼圖裡有一顆顆獨立的石頭。草地貼圖沒有明顯的單一物件，放大取樣看不出來；黑沙放大 3.7 倍、15 倍以後，石頭變成 1～3 m 的石塊。

### 參考來源
- Epic UDK Terrain Advanced Textures（https://docs.unrealengine.com/udk/Three/TerrainAdvancedTextures.html）：UV 放大可以藏重複，但貼圖裡石頭、草的尺寸會走樣，近看變糊。
- Jay Versluis, "How to use Macro Variations for Unreal Engine Landscape Materials" (2023)
  https://versluis.com/2023/05/how-to-use-macro-variations-for-unreal-engine-landscape-materials
  - 另一張灰階貼圖（顏色不重要，只取一個通道），三個尺度取樣疊起來，再乘在底色上；預設太強，強度要減半。
- Unreal Answers（https://answers.unrealengine.com/questions/537325/view.html）：Macro Texture Variation，大尺度灰階乘上去打散重複。
- 80.lv（https://80.lv/articles/tutorial-fixing-landscape-texture-tiling-in-ue4）：Macro Variation 用在遠處，配合距離 tiling。

### 套用到本專案
- 細節貼圖不放大：固定 _L1Scale 3 m；第二次取樣同尺寸（0.93 倍）旋轉 + 偏移，照位置雜訊切換（不是固定比例混）。
- 大範圍深淺：程序雜訊代替灰階貼圖（不多取樣），約 70／20／6.5 m 三尺度加權 0.5／0.3／0.2，乘上 1 ± 強度（_L1MacroStrength 0.25）。
- 顏色維持原本的。

### 2026-12-01 補充：泥土紋理仍然重複（Jin 否決）→ 彩色 Hex-Tiling
- 同尺寸旋轉 + 偏移的第二次取樣只有兩種排列，3 m 週期還在（石頭群排成格子）。
- 來源：Morten Mikkelsen, "Practical Real-Time Hex-Tiling", JCGT 11(3), 2022（https://jcgt.org/published/0011/03/05/paper.pdf），
  參考實作 https://github.com/mmikk/hextile-demo。Heitz & Neyret 2018 by-example noise 的即時簡化版。
- 關鍵：六角格每格隨機旋轉 + 偏移；彩色不用變異數保持混合（灰階才用），改用權重 W = lerp(1, 亮度, 0.6) × 重心座標^7 再正規化，
  交界窄、亮的那格優先、對比不掉。法線 xy 跟著旋轉。
- 本專案：DemHexColor（Terrain.shader），格子大小／旋轉共用 _HexCells、_HexRotation。量 3 m 週期自相關 0.057 → 0.008。
- 剩下的問題是貼圖本身（黑沙的紅褐石頭太搶眼），要換貼圖。
## 2026-12-01：遠處的樹突然換造型、像在跳（LOD 跳變，Jin 否決一次）

### 缺陷描述
Jin 的 Play 錄影（OneDrive/圖片/Claude/PSO2 Refence/2026-12-01 11-54-34.mkv）：遠處的樹在某個距離突然換造型。
樹是 Pure Nature 的 prefab variant（Assets/DEM_City10/Trees/），用 Terrain 的樹系統（TreeInstance）畫。
白樺、松樹、高樹、枯樹、灌木只有 LOD0（1400～11700 三角形）→ 面片（2 三角形），樹高佔畫面約 20%（灌木 10%）就切；橡樹多一層 LOD1。

### 之前的做法為什麼失敗
1. 先誤判成「紙片樹」：150 m 照片邊緣一棵斜躺的松樹，其實是完整模型被往下看的透視拉斜（LOD 偏移 4 倍時一樣）。
2. 接著只做了「面片顏色對齊完整模型」：解決了切換時的跳色，但造型還是在一幀之內整個換掉，所以還是在跳。
3. 根本原因：Pure Nature prefab 的 LODGroup 是 Fade Mode = Cross Fade、Animate Cross-fading = 開、每層 fadeTransitionWidth = 0。
   測試（2026-12-01，Tile_9_7 一棵 OakTree01，關掉草葉當對照組）：Terrain 的樹「有」照 fadeTransitionWidth 做 dither 淡化
   （寬度 0 → 0.8，對照組 0 像素變化、開了 162 像素變化，放大看得到 LOD1 的 dither），但動畫式淡化沒有作用，
   所以寬度 0 = 直接切換。另外 BK/Billboards 雖然 fragment 裡有 #ifdef LOD_FADE_CROSSFADE，卻沒有對應的 multi_compile，
   而且呼叫的是舊的 LODDitheringTransition，面片永遠不會淡化。

### 參考來源
- Unity Manual（Unity 6）LOD transitions：https://docs.unity3d.com/Manual/lod/lod-transitions-lod-group.html
  - URP Asset 開 LOD Cross Fade，LOD Group 設 Cross Fade；Unity 把混合係數放在 unity_LODFade.x，shader 自己做混合（dither）。
  - Fade Transition Width：例如 LOD0 設 0.4，代表在 LOD0 範圍的 40% 內轉換到 LOD1；只有關掉 Animate Cross-fading 時才有這個選項。
- Unity Issue Tracker：Animated cross fade on LODGroups doesn't work with GPU Resident Drawer
  https://issuetracker.unity3d.com/issues/animated-cross-fade-on-lodgroups-doesnt-work-with-gpu-resident-drawer
  （動畫式淡化在新的繪製路徑上不可靠，照距離算的寬度淡化才穩。）
- Unity 論壇：LOD CrossFade Shader in URP https://discussions.unity.com/t/lod-crossfade-shader-in-urp/804022
  （自訂 shader 要依 unity_LODFade.x 自己 dither；URP 17 有 LODCrossFade.hlsl 的 LODFadeCrossFade(positionCS)。）
- Terrain.treeCrossFadeLength（Unity 6.0）https://docs.unity3d.com/kr//ScriptReference/Terrain-treeCrossFadeLength.html
  （只管 SpeedTree 面片轉向，跟 LODGroup prefab 無關。）
- 植被 LOD 的專業做法整理：Candussi et al. 2005（面片淡入淡出避免跳變）https://sites.cs.ucsb.edu/~holl/pubs/Candussi-2005-EG.pdf；
  Unity SpeedTree runtime SDK LOD（alpha-to-coverage 平滑過渡）https://docs.unity3d.com/speedtree-runtime-sdk/manual/level-of-detail.html；
  octahedral impostor（多角度面片，Ryan Brucks 2018）是更進一步的做法，這次不做。

### 專業做法的關鍵步驟
1. LOD Group：Fade Mode = Cross Fade，關掉 Animate Cross-fading，每一層設 Fade Transition Width（文件例子 0.4）。
2. URP Asset：LOD Cross Fade 開（專案 PC_RPAsset 已開，Dither 類型 Blue Noise）。
3. 每個 LOD 用的 shader 都要有 `#pragma multi_compile_fragment _ LOD_FADE_CROSSFADE`，
   include `Packages/com.unity.render-pipelines.universal/ShaderLibrary/LODCrossFade.hlsl`，
   fragment（含 ShadowCaster、DepthOnly）呼叫 `LODFadeCrossFade(positionCS)`。兩層用互補的 dither，切換帶內兩層都畫。
4. 代價：切換帶裡兩層同時畫，寬度越大越貴。

### 套用到本專案的方式
- BK/Billboards 是第三方 shader，不改原檔：複製成 Assets/DEM_City10/Shaders/TreeBillboard.shader（DEM/Tree Billboard），
  三個 pass 加 multi_compile + include，把 LODDitheringTransition 換成 LODFadeCrossFade。DEM 樹木資產的面片材質改用它。
  （Terrain 的樹不走 GPU Resident Drawer，不需要 DOTS 變體。）
- BK/Vegetation Leaves、BK/Vegetation Trunk 已經有完整的 LOD_FADE_CROSSFADE，不用改。
- City10TreeTool.BuildAssets：prefab variant 的 LODGroup 關掉 animateCrossFading，每層設 fadeTransitionWidth（寬度用試的，從 0.15～0.3 拍連續距離的畫面比較）。
## 2026-12-01：地形像餅乾模具壓出來的（平地＋垂直牆＋平頂），想要 Pure Nature／PSO2 那種山（第一次做法失敗後重做）

### 缺陷描述
Terrain2.png 是手繪分層圖：只有 7 個灰階（510、466、402、174、56、12、0 m），每層全平，層和層之間是幾個像素的垂直牆。
遊戲裡看到的是平地 → 一道筆直的牆 → 平頂。Jin 拿 Pure Nature 宣傳圖、PSO2 截圖比較，覺得場景很無聊，第一個原因就是地形。
限制：母艦（ShipRouteFollower）固定在 y = 1.6、船體約 1 km 寬，航線兩側 700 m 必須全平；城市範圍裡的崖有道路的斷崖坡道，不能動。
區域規劃（Jin 的 Area Refence.jpg）已切成 Assets/Terrain/Regions.png，每個區域的地形應該不同。

### 之前的做法為什麼失敗（TerrainShaper v1，2026-12-01，已還原）
在分層圖上「修牆」：崖線用雜訊推開、垂直牆換成「陡崖面 70%＋碎石坡 30%」剖面、平地加丘陵。
1. 剖面寬度跟崖高成比例但有上限（崖面 60 m、碎石坡 220 m），500 m 的外圈牆還是 83° 的牆，只多一條皺褶帶。
2. 崖線變形用最近點取樣，在 500 m 高差上偏移會把地面高度整條拉進牆裡 → 牆上出現直到地面的縫。
3. 丘陵疊在牆頂 → 一排三角尖峰；高度超過 510 m 被截掉 → 用「減回去」還原會失真（後來用備份檔還原）。
根本原因：山不是「有斜邊的牆」。山的特徵是公里級的坡面、山脊、山谷和侵蝕溝；在分層圖上加剖面做不出來。

### 參考來源
- Ridged multifractal（山脊雜訊）：每個 octave 取 1 − |noise| 再平方，上一層的值當下一層的權重；常用於崎嶇的山。
  Rust noise crate 文件 https://docs.rs/noise/latest/noise/struct.RidgedMulti.html ；
  Galin et al.「A Review of Digital Terrain Modeling」（多重分形山脊雜訊 + domain warp 避免格線感）https://wenku.csdn.net/doc/3h4apwpp1n
- 遮罩／距離衰減控制雜訊：低多邊形地形論文用到邊界的距離做 falloff，把地形壓回地面 https://arxiv.org/pdf/2505.09350
- Serious Sam 4（GDC 2019）：中尺度地形 = 曲線定的高度 + 多頻段碎形雜訊，高處和陡坡加更多雜訊 https://gpuopen.com/gdc-presentations/2019/gdc-2019-agtd2-4-million-acres-serious-sam-4.pdf
- Ghost Recon Wildlands：World Machine 雜訊 + 侵蝕，全部是美術控制的（不是隨機）https://80.lv/articles/procedural-technology-in-ghost-recon-wildlands?amp=1
- 水力侵蝕（水滴法）：Sebastian Lague「Coding Adventure: Hydraulic Erosion」（照 Hans Theobald Beyer 的論文）https://rosetta.to/u/sebastianlague/coding-adventure-hydraulic-erosion ；
  參數整理 https://www.github.com/guydols/HydraulicErosion 、Illinois CS418 講義 https://cs418.cs.illinois.edu/website/text/erosion.html ；
  Unity Terrain Tools 的 Hydraulic Erosion https://docs.unity3d.com/Packages/com.unity.terrain-tools@5.1/manual/erosion-hydraulic.html

### 專業做法的關鍵步驟
1. 大形由美術決定（遮罩／曲線／低解析度高度），細節用雜訊：分層圖只當「哪裡是山、大概多高」。
2. 山形 = 基準高度 × 距離衰減 × ridged multifractal：距離衰減讓山腳在遮罩邊界歸零（不會長出遮罩），ridged 給山脊；domain warp 打散格線感。
3. 侵蝕（水滴法）參數（Lague／Beyer 系）：慣性 0.05～0.3、容量係數 4、最小容量 0.01、侵蝕速度 0.3、沉積速度 0.3、蒸發 0.01、重力 4、
   水滴壽命 30～128 步、侵蝕半徑 3～4（用 1 − d/r 加權的圓盤，避免一格寬的針狀峽谷）。高度先正規化到 0～1。
4. 侵蝕會把沉積物帶到山腳形成沖積扇；保護區（走廊）在侵蝕後還原。

### 套用到本專案的方式（TerrainShaper v2）
- 遮罩：塑形區域（Regions.png + 外圈牆納入帶）裡，原圖高於地面（> 13 m）的地方是「山」；地面層（0、12 m）不變。
- 基準高度 T = 原圖高度做大半徑模糊（層和層之間變緩坡）；山高 = 地面 + (T − 地面) × 距離衰減(到山腳的距離 / 坡寬) × (0.35 + 0.65 × ridged)。
  坡寬跟高度成比例（500 m 的牆 → 約 500～900 m 的坡）。domain warp 只在離走廊遠的地方推開山腳。
- 水力侵蝕：正規化高度、8.6 m 網格，參數照上面，只保留塑形權重 > 0 的地方的變化。
- 平地丘陵：低頻、只在權重 > 0 的平地上。城市、走廊的權重 0 → 跟原圖一模一樣。
- 崖面質感之後用 Pure Nature 的 Cliff／Rock 模型沿山腳擺（下一步）。
