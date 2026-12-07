// Diva Ex Machina - 10 m 積木城市：地域設定檔（色票 v1，2026-11-18 定案，見專案文件 地域色票_v1）。
// 一個地域一份。City10Region.biome 選哪一份，那個城市的建築材質（DEM/Building）就用這份的顏色。
// 改這裡的顏色會馬上套到這個地域的材質上（材質在 Materials/<設定檔名稱>/），不用重新生成。
// 天空、霧、地面、植被的顏色先記在這裡，之後的地形材質和天空會從這裡讀。
using System;
using UnityEngine;

namespace DivaExMachina.City10
{
    [CreateAssetMenu(menuName = "Diva Ex Machina/City10 地域設定檔", fileName = "Biome_新地域")]
    public class City10Biome : ScriptableObject
    {
        [Header("天空與霧（之後 MoonSky、霧色讀這裡）")]
        public Color zenith = Hex("#7A8C96");
        public Color horizon = Hex("#858A74");

        [Header("地面（之後 Terrain 讀這裡）")]
        public Color groundMain = Hex("#4A4535");
        public Color groundSecond = Hex("#3B4137");
        public Color rock = Hex("#5E5C52");
        public Color vegetation = Hex("#6A6743");

        [Header("建築（DEM/Building 的底色）")]
        [Tooltip("主牆：Ext")] public Color wallMain = Hex("#777A6F");
        [Tooltip("次牆：Int、Ceil、RoofUnder、Prop")] public Color wallSecond = Hex("#5B5E55");
        [Tooltip("深色結構：Dark")] public Color dark = Hex("#32342E");
        [Tooltip("屋頂：Roof")] public Color roof = Hex("#4C4E46");
        [Tooltip("地坪：Floor、Stair")] public Color floor = Hex("#75726A");
        [Tooltip("鋼構：Steel（Cable 用它的一半亮度）")] public Color steel = Hex("#4D5450");

        [Header("共用的工業識別色（四個地域相同，Deusmech 的顏色）")]
        public Color rail = Hex("#C7A03A");
        public Color door = Hex("#C0662F");

        [Header("貼圖（明暗、凹凸；四個地域通常共用同一份）")]
        [Tooltip("表面貼圖表。空著就是純色（只有污漬和大範圍明暗）")]
        public City10SurfaceSet surfaces;

        [Header("點綴")]
        [Tooltip("牆腳污漬的顏色（沙漠比牆亮，其他地域比牆暗）")]
        public Color grime = Hex("#3A3828");
        [Tooltip("地域強調色：條紋、門框（之後的貼花用）")]
        public Color accent = Hex("#A4532F");

        [Header("牆腳污漬")]
        [Tooltip("從建築地面往上多少公尺內有污漬")]
        [Min(0.1f)] public float grimeHeight = 8f;
        [Range(0f, 1f)] public float grimeStrength = 0.6f;

        [Header("卡通打光（照 UTS：亮面、陰影面兩個色調）")]
        [Tooltip("陰影面的光量，乘在主光的顏色上。越亮，陰影跟亮面差越少；偏一點藍，陰影才有天空的顏色。\n" +
                 "巨型建築的影子常常蓋住整條街，這裡太暗的話，玩家一走進影子整個畫面就變了")]
        public Color shadeColor = new Color(0.62f, 0.66f, 0.78f);
        [Tooltip("亮暗界線（N·L，0 = 跟光垂直的面）")]
        [Range(-1f, 1f)] public float shadeStep = 0f;
        [Tooltip("界線軟硬：越小越像動畫的色塊，越大越接近寫實的漸層")]
        [Range(0.001f, 1f)] public float shadeFeather = 0.25f;
        [Tooltip("亮面隨角度變暗的程度。0 = 亮面全平（最卡通），大一點不同方向的牆才分得出來")]
        [Range(0f, 1f)] public float litFalloff = 0.25f;

        [Header("髒污層（牆面是往下流的雨痕，地面、屋頂是一塊一塊的斑）")]
        [Range(0f, 1f)] public float dirtAmount = 0.35f;
        [Range(0f, 1f)] public float dirtStrength = 0.5f;
        [Tooltip("斑塊的大小（公尺）；雨痕的長度也跟著它")]
        [Min(1f)] public float dirtScale = 20f;

        [Header("大範圍明暗變化（壓掉重複感）")]
        [Tooltip("雜訊的尺度（公尺）")]
        [Min(1f)] public float noiseScale = 120f;
        [Range(0f, 0.5f)] public float noiseStrength = 0.12f;

        /// <summary>編輯器訂閱：設定檔改了就把顏色套到這個地域的材質上。</summary>
        public static event Action<City10Biome> Changed;

        void OnValidate() { Changed?.Invoke(this); }

        /// <summary>材質槽 → 底色。不歸 DEM/Building 管的槽（Glass、Collider、Lamp*）回傳 false。</summary>
        public bool SlotColor(string slot, out Color c)
        {
            switch (slot)
            {
                case "Ext": c = wallMain; return true;
                case "Int": case "Ceil": case "RoofUnder": case "Prop": c = wallSecond; return true;
                case "Dark": c = dark; return true;
                case "Roof": c = roof; return true;
                case "Floor": case "Stair": c = floor; return true;
                case "Steel": c = steel; return true;
                case "Cable": c = steel * 0.5f; c.a = 1f; return true;
                case "Rail": c = rail; return true;
                case "Door": c = door; return true;
            }
            c = Color.white;
            return false;
        }

        /// <summary>四個地域的預設值（色票 v1）。</summary>
        public void SetPreset(string id)
        {
            string[] v;
            switch (id)
            {
                // zenith, horizon, g1, g2, rock, veg, ext, int, dark, roof, floor, steel, grime, accent
                case "forest": v = new[] { "#5F88B5", "#A7B6AA", "#5C6A44", "#5E5040", "#858275", "#3E5034", "#8C918A", "#6C736C", "#3B403C", "#565C55", "#8F8D83", "#56606A", "#4A4C34", "#B8792F" }; break;
                case "swamp": v = new[] { "#7A8C96", "#858A74", "#4A4535", "#3B4137", "#5E5C52", "#6A6743", "#777A6F", "#5B5E55", "#32342E", "#4C4E46", "#75726A", "#4D5450", "#3A3828", "#A4532F" }; break;
                case "desert": v = new[] { "#7199C2", "#D6CBB6", "#B9A98A", "#8F8676", "#A08668", "#7D7550", "#ADA79A", "#918B7F", "#4E4A44", "#857F73", "#B0A99A", "#6A665F", "#8C7658", "#B4432B" }; break;
                case "sakura": v = new[] { "#8EA5C6", "#E0D2D2", "#B39E9C", "#76805A", "#97908D", "#D8B3BC", "#A29D9C", "#85807F", "#3D393B", "#686264", "#ABA4A0", "#5A5960", "#6C5A58", "#8A4248" }; break;
                default: throw new ArgumentException("沒有這個地域：" + id);
            }
            zenith = Hex(v[0]); horizon = Hex(v[1]);
            groundMain = Hex(v[2]); groundSecond = Hex(v[3]); rock = Hex(v[4]); vegetation = Hex(v[5]);
            wallMain = Hex(v[6]); wallSecond = Hex(v[7]); dark = Hex(v[8]); roof = Hex(v[9]); floor = Hex(v[10]); steel = Hex(v[11]);
            grime = Hex(v[12]); accent = Hex(v[13]);
            rail = Hex("#C7A03A"); door = Hex("#C0662F");
            // 沙漠的沙塵比較淡、比較高；沼澤的淤泥最重
            grimeHeight = id == "desert" ? 6f : id == "swamp" ? 10f : 8f;
            grimeStrength = id == "desert" ? 0.45f : id == "swamp" ? 0.75f : 0.6f;
        }

        // 自己解析色碼：欄位初始值在建構子裡執行，那裡不能呼叫 Unity 的原生 API（ColorUtility）
        static Color Hex(string h)
        {
            int v = Convert.ToInt32(h.TrimStart('#'), 16);
            return new Color(((v >> 16) & 255) / 255f, ((v >> 8) & 255) / 255f, (v & 255) / 255f, 1f);
        }
    }
}
