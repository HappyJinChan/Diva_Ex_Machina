# Diva Ex Machina — Claude Code 工作規則

3D Action JRPG，玩家操控機娘 Bradamant 戰鬥。Unity 6000.2.7f2，URP 17.2，Windows。開發者 Jin（獨立開發）。

## 溝通
- 用繁體中文、一般台灣人講話的語氣回答，避免翻譯腔。Jin 也常用英文，跟著他切換。
- 直接講內容，不要「先說結論」「簡單來說」這類開場。
- 不要用「不是…而是…」「與其說…不如說…」的句型，除非真的在糾正錯誤觀念。
- 少用條列和粗體，能用段落講清楚就用段落。
- 不要提醒 Jin 路線圖、時程。

## 寫程式之前
- 先說明計畫（改哪些檔、為什麼、怎麼做），等 Jin 說 OK 才動手。
- 修改要最小、精準，不順手重構。
- 發現 bug 要告訴 Jin，不要默默修掉。不在這次範圍的 bug 先回報、不改。
- 判斷錯了被糾正時，直接承認並改方向，不要辯解。

## 檔案格式
- C#、shader、meta 一律 UTF-8 with BOM + CRLF。
- 交出完整檔案，不要只給片段。
- 新貼圖：專案預設匯入是 Sprite、沒有 mipmap。新貼圖要明確設成 Default（或 Normal map）、開 mipmap、設好 wrap mode（細節貼圖一定要 Repeat）。

## Unity 編輯器
- 用 unity CLI（Pipeline 套件已裝）讀 Console、查場景、跑 C#。改完東西先看 Console 有沒有錯誤或警告再回報。
- 專案開了 GPU Resident Drawer：自製 shader 一定要有 DOTS_INSTANCING_ON 變體（`#include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"`），不然 MeshRenderer 會畫成洋紅色。
- 不要動 Library、Temp、*.csproj。

## 重要系統位置
- 裝甲／敵人金屬 shader：Assets/DEM_Character/Shaders/Armor.shader（DEM/Armor，URP PBR + 頂點色遮罩 + 靜止姿勢三向細節貼圖 + 自發光）
- 裝甲工具：Assets/DEM_Character/Editor/ArmorPBRTool.cs；敵人工具：Assets/DEM_Character/Editor/EnemyPBRTool.cs
- 裝備頁攝影棚：Assets/Scripts/PreviewStudio.cs、PreviewCharacterMirror.cs
- 角色 toon 材質用 UTS（Unity Toon Shader）
- 城市生成器：Assets/DEM_City10/
- Blender 工具腳本：Tools/Blender/（bevel_bake.py 等，用法寫在檔頭）

## 交接文件
- 進行中的工作寫在 Docs/Handoff/。開始前先讀最新的那份。

## 視覺修改的研究規則

### 觸發條件一：我否決了一次視覺修改
當我對你做的視覺修改（材質、shader、光影、後處理、粒子、場景氣氛等）表示不滿意並要求重做時：
1. 動手之前，先用 WebSearch / WebFetch 研究專業 Unity 美術或技術美術怎麼做出這種效果。來源優先順序：官方文件與範例專案、GDC 或 Unite 演講、知名 TA 的技術拆解文章、附 Shader Graph 節點圖或 HLSL 的教學。
2. 照他們的做法實作，只在 URP 或專案限制需要時才調整，並在回覆裡說明參考了哪個來源、哪裡做了調整。

### 觸發條件二：同一個缺陷我第二次要求修正
1. 停止猜測和微調參數。
2. 先讀 note/RESEARCH.md，看之前是否研究過相關主題。
3. 重新研究，並把結果寫進 note/RESEARCH.md（資料夾不存在就建立），每筆包含：日期、缺陷描述、之前的做法為什麼失敗、參考來源連結、專業做法的關鍵步驟（節點設置、參數範圍、貼圖規格等）、套用到本專案的方式。
4. 依照紀錄的方法重新建構，不要在舊做法上修補。