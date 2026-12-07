// Diva Ex Machina - 10 m 積木城市：表面貼圖表。哪一類材質槽用哪張明暗貼圖、法線貼圖、一格幾公尺。
// 貼圖是形狀資訊，跟顏色無關，四個地域通常共用同一份；地域設定檔（City10Biome.surfaces）指到這裡。
// 明暗貼圖是灰階、平均 0.5（DEM/Building 把它當成乘數，0.5 = 不變），由 Poly Haven 的 diffuse 轉出來，顏色和光線都去掉了。
// 改了這裡馬上套到所有用它的地域材質上，不用重新生成。
using System;
using UnityEngine;

namespace DivaExMachina.City10
{
    [CreateAssetMenu(menuName = "Diva Ex Machina/City10 表面貼圖表", fileName = "SurfaceSet_新")]
    public class City10SurfaceSet : ScriptableObject
    {
        [Serializable]
        public class Surface
        {
            [Tooltip("明暗貼圖（灰階，平均 0.5）。匯入設定要關掉 sRGB（Texture 資料夾裡 _detail.png 結尾的會自動設好）")]
            public Texture2D detail;
            [Tooltip("法線貼圖（OpenGL 格式）")]
            public Texture2D normal;
            [Tooltip("貼圖一格幾公尺")]
            [Min(0.1f)] public float scale = 4f;
            [Range(0f, 1f)] public float detailStrength = 1f;
            [Range(0f, 2f)] public float normalStrength = 1f;
            [Tooltip("六角隨機排列：貼圖一格裡切幾格。越大打得越散，但貼圖本身的大塊特徵也會被切碎")]
            [Min(0.1f)] public float hexCells = 1f;
            [Tooltip("六角隨機排列：每格隨機旋轉。0 = 只平移（有方向的紋理，例如模板接縫、板條，用 0）；地面、屋頂可以用 1")]
            [Range(0f, 1f)] public float hexRotation = 0f;
        }

        [Tooltip("主牆：Ext")] public Surface wallMain = new Surface { scale = 6f };
        [Tooltip("次牆：Int、Ceil、RoofUnder、Prop")] public Surface wallSecond = new Surface();
        [Tooltip("深色結構：Dark")] public Surface dark = new Surface();
        [Tooltip("屋頂：Roof")] public Surface roof = new Surface();
        [Tooltip("地坪：Floor、Stair")] public Surface floor = new Surface();
        [Tooltip("金屬：Steel、Cable")] public Surface metal = new Surface { scale = 2f };
        [Tooltip("塗裝面：Rail、Door（Deusmech 的識別色）。大面積的飽和色上放鏽斑會像壁紙，預設不放貼圖（2026-11-18）")]
        public Surface paint = new Surface { detailStrength = 0.3f };

        [Header("地形（DEM/Terrain，2026-11-22）")]
        [Tooltip("地面・主：Terrain 第 0 層")] public Surface groundMain = new Surface { scale = 4f, detailStrength = 0.6f, normalStrength = 0.6f, hexRotation = 1f };
        [Tooltip("地面・次：Terrain 第 1 層、雜訊撒的斑塊；第 3 層也用這組貼圖")] public Surface groundSecond = new Surface { scale = 5f, detailStrength = 0.6f, normalStrength = 0.6f, hexRotation = 1f };
        [Tooltip("岩壁：Terrain 第 2 層、陡坡。三向投影，不做六角隨機")] public Surface rockFace = new Surface { scale = 8f, detailStrength = 0.7f, normalStrength = 0.8f };

        public static event Action<City10SurfaceSet> Changed;
        void OnValidate() { Changed?.Invoke(this); }

        /// <summary>材質槽 → 表面。跟 City10Biome.SlotColor 同一套分類；不歸 DEM/Building 管的槽回傳 null。</summary>
        public Surface For(string slot)
        {
            switch (slot)
            {
                case "Ext": return wallMain;
                case "Int": case "Ceil": case "RoofUnder": case "Prop": return wallSecond;
                case "Dark": return dark;
                case "Roof": return roof;
                case "Floor": case "Stair": return floor;
                case "Steel": case "Cable": return metal;
                case "Rail": case "Door": return paint;
            }
            return null;
        }
    }
}
