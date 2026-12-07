# 素材來源紀錄（Assets/DEM_City10/Texture）

全部來自 Poly Haven（https://polyhaven.com），授權 CC0 1.0（公眾領域，可商用、不需標註）。Poly Haven 聲明素材是照片掃描與手工處理，不用程序化或生成式 AI 製作。
下載：2026-11-18，Jin。解析度 2K。原檔在 Source/（diffuse JPG、normal GL EXR）。

處理（2026-11-18，Claude 寫的腳本，確定性運算，沒有用生成式 AI）：
- *_detail.png：diffuse 轉線性亮度 → 除以大範圍高斯模糊（σ = 邊長 / 10，循環邊界，保持無縫）去掉拍攝時的光線漸層 → 對數空間標準化（標準差 0.16）→ 平均 0.5 的 8 位元灰階。顏色全部拿掉，顏色由地域設定檔決定。
- *_normal.png：normal GL EXR 直接轉 8 位元 PNG（數值不變）。

| 素材 | 網址 | 用在 |
| --- | --- | --- |
| concrete_wall_005 | https://polyhaven.com/a/concrete_wall_005 | 主牆 Ext |
| painted_concrete_02 | https://polyhaven.com/a/painted_concrete_02 | 次牆 Int、Ceil、RoofUnder、Prop |
| brushed_concrete_2 | https://polyhaven.com/a/brushed_concrete_2 | 深色結構 Dark |
| gravel_embedded_concrete | https://polyhaven.com/a/gravel_embedded_concrete | 屋頂 Roof |
| garage_floor | https://polyhaven.com/a/garage_floor | 地坪 Floor、Stair |
| rusty_metal_03 | https://polyhaven.com/a/rusty_metal_03 | 金屬 Steel、Cable、Rail、Door |
| brown_mud_leaves_01 | https://polyhaven.com/a/brown_mud_leaves_01 | 沼澤地面・主（Terrain，還沒接） |
| forest_ground_04 | https://polyhaven.com/a/forest_ground_04 | 沼澤地面・次（Terrain，還沒接） |
| dry_mud_field_001 | https://polyhaven.com/a/dry_mud_field_001 | 城市空地的泥土（Terrain 第 1 層，DEM_DryMud_TerrainLayer） |

2026-12-01 補充（Claude 下載，Jin 選定）：dry_mud_field_001 跟上面的不一樣，直接用 Poly Haven 的 2K 彩色 diffuse（jpg）和 normal GL（png），沒有轉灰階。
實際尺寸 3 m。匯入：diffuse = Default、sRGB；normal = Normal map；都開 mipmap、Repeat、最大 2048。顏色由 DEM_Terrain_Grass.mat 的 _L1Tint 調成跟原本黑沙一樣的平均色。
