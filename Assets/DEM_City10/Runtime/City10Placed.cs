// Diva Ex Machina - 10 m 積木：把 Blender 蓋好的擺放結果（DEM_ExportPlacement.py 匯出的 .place.txt）烘焙進場景。
// 用途：玫瑰圖基底這種還只有 Python 版的生成器，先不移植演算法，直接把結果送進 Unity 測效能、碰撞、畫面。
// 這個物件的位置 = 擺放檔的原點（C 那一行，Blender 世界座標）在 Unity 裡要放的地方。
using UnityEngine;

namespace DivaExMachina.City10
{
    [DisallowMultipleComponent]
    public class City10Placed : MonoBehaviour
    {
        [Tooltip("DEM_Kit.json（積木庫，要 v2.24 以上：玫瑰圖基底用到 1:2 板塊、彎道、螺旋坡道、路口片）")]
        public TextAsset kitJson;

        [Tooltip("DEM_ExportPlacement.py 匯出的擺放檔（.place.txt）")]
        public TextAsset placement;

        [Tooltip("地域設定（空著 = 積木庫原本的灰盒材質）")]
        public City10Biome biome;

        [Tooltip("碰撞體用顯示網格（MeshCollider）。路面、螺旋坡道、斜坡都照形狀，Bradamant 和車輛走得上去")]
        public bool meshColliders = true;

        [Header("要烘焙哪些群組（測效能時可以分開看）")]
        public bool baseBody = true;
        public bool roofBuildings = true;
        public bool landmark = true;

        [Tooltip("群組名稱包含這段文字才烘焙（空著 = 全部）。例如只看某一棟屋頂建築")]
        public string groupFilter = "";

        [Header("城市規劃（Tools/Diva Ex Machina/City10/城市規劃）")]
        [Tooltip("城市規劃時在這個地標周圍留地：外圍環路以內不蓋城市建築，城市街道接到它的外圍環路。地標的位置就是這個物件的位置（可以旋轉）")]
        public bool reserveInPlan = true;

        [Tooltip("外圍環路外再清空多少公尺（城市建築離環路的距離）")]
        public float clearMargin = 40f;
    }
}
