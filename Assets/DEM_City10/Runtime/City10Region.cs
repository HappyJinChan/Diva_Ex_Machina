// Diva Ex Machina - 10 m 積木城市：一個「生成範圍」。
// 放在場景裡，Inspector 按「生成這一區」就會把高度圖上這個範圍的建築畫成網格，存成資料（Assets/DEM_City10/Baked/...）。
// 物件的原點 = 高度圖的西南角（格子 (0, 0)）。高度圖 1 像素 = 10 m，圖的上方是北（Unity +Z）。
// 生成邏輯在 Editor/City10Baker.cs，這個元件只存設定。遊戲執行時不會重新生成。
using UnityEngine;

namespace DivaExMachina.City10
{
    public class City10Region : MonoBehaviour
    {
        [Header("資料")]
        [Tooltip("DEM_ExportKit.py 匯出的 DEM_Kit.json")]
        public TextAsset kitJson;
        [Tooltip("地域設定檔（色票）。建築材質用 DEM/Building，顏色從這裡來；空著就用積木庫原本的灰盒材質。\n" +
                 "換了地域之後，按 Inspector 下面的「把地域套用到已經生成的建築」，不用重新生成")]
        public City10Biome biome;
        [Tooltip("灰階高度圖 PNG：1 像素 = 10 m，黑色 = 空地，亮度 × 2 m = 建築高度。圖的上方是北")]
        public Texture2D heightMap;
        public int seed = 1;

        [Header("這次要生成的範圍（格子，1 格 = 10 m）")]
        [Tooltip("範圍的西南角（格子座標）")]
        public Vector2Int regionMin = new Vector2Int(0, 0);
        [Tooltip("範圍大小（格子數）。100 × 100 = 1 km²")]
        public Vector2Int regionSize = new Vector2Int(100, 100);

        [Header("擺放")]
        [Tooltip("地面高度（世界座標 Y，相對於這個物件）。建築的地板頂面貼齊這個高度")]
        public float groundY = 6f;
        [Tooltip("加碰撞體（工廠每個量體一個方塊、大廈每一段一個凸多邊形柱體）")]
        public bool colliders = true;

        public enum SnapMode { 不貼地形, 最高點, 最低點, 平均 }
        [Header("貼齊地形")]
        [Tooltip("生成完把每棟建築的地板貼到底下的 Unity Terrain 上（取建築佔地範圍內的地形高度）。\n" +
                 "最高點：不會埋進土裡，斜坡低的那側會懸空；最低點：不會懸空，高的那側會埋進去。\n" +
                 "不貼地形：全部放在 Ground Y")]
        public SnapMode snapToTerrain = SnapMode.最高點;
        [Tooltip("貼齊之後再往上抬多少公尺。地板跟地形完全同高會互相打架閃爍（z-fighting），抬一點點就好（建議 0.02～0.1）")]
        [Min(0f)] public float snapLift = 0.05f;

        [Header("燈（v2.21）：工廠兵器門、格構塔頂的真光源（Spot Light，不開陰影）。改了馬上套用，不用重新生成")]
        [Tooltip("關掉就只剩發光材質，沒有照到地面的光（效能吃緊時用）")]
        public bool lampLights = true;
        [Tooltip("兵器門的燈：照到門口地面的亮度（1 = 大約跟夜晚的地球光一樣亮）")]
        [Min(0f)] public float doorLightIntensity = 1.5f;
        public Color doorLightColor = new Color(1.0f, 0.62f, 0.28f);
        [Tooltip("格構塔頂的探照燈：照到地面的亮度")]
        [Min(0f)] public float searchLightIntensity = 2.0f;
        public Color searchLightColor = new Color(0.85f, 0.92f, 1.0f);

        public enum LandmarkKind { 軌道電梯基座 }

        [System.Serializable]
        public class Landmark
        {
            public LandmarkKind kind = LandmarkKind.軌道電梯基座;
            [Tooltip("佔地的西南角（格子座標，跟生成範圍同一套）")]
            public Vector2Int cell;
            [Tooltip("佔地四周再空出幾格不放建築（1 格 = 10 m）")]
            public int margin = 2;
        }

        [Header("地標（佔地範圍內的高度圖會當成空地，城市生成時避開）")]
        public System.Collections.Generic.List<Landmark> landmarks = new System.Collections.Generic.List<Landmark>();

        [System.Serializable]
        public class EnterableBuilding
        {
            [Tooltip("建築 id：F<原點 x>_<原點 y>")]
            public string id;
            [Tooltip("上鎖的房間、辦公室 id：門關著、內部不展開，房間整塊是實心碰撞體")]
            public System.Collections.Generic.List<string> locked = new System.Collections.Generic.List<string>();
        }

        [Header("可進入的建築（在場景裡點工廠，Inspector 按「設為可進入」；只有工廠可以）")]
        public System.Collections.Generic.List<EnterableBuilding> enterable = new System.Collections.Generic.List<EnterableBuilding>();

        public EnterableBuilding FindEnterable(string id) { return enterable.Find(e => e.id == id); }

        /// <summary>把燈的設定（開關、亮度、顏色）套到這一區底下所有的 City10LampLight。生成完、改 Inspector 時自動呼叫。</summary>
        public void ApplyLampLights()
        {
            foreach (var l in GetComponentsInChildren<City10LampLight>(true))
            {
                bool door = l.kind == City10LampLight.Kind.兵器門;
                l.Apply(lampLights, door ? doorLightIntensity : searchLightIntensity, door ? doorLightColor : searchLightColor);
            }
        }

        void OnValidate() { ApplyLampLights(); }

        /// <summary>地標佔地邊長（格子數）。</summary>
        public static int LandmarkCells(LandmarkKind k) { return DrawLandmark.SIZE / 10; }

        public RectInt Region => new RectInt(regionMin, regionSize);

        void OnDrawGizmosSelected()
        {
            const float c = 10f;
            var o = transform.position + new Vector3(regionMin.x * c, groundY, regionMin.y * c);
            var s = new Vector3(regionSize.x * c, 0, regionSize.y * c);
            Gizmos.color = new Color(1f, 0.6f, 0.1f, 0.9f);
            Gizmos.DrawWireCube(o + s * 0.5f + Vector3.up * 50f, s + Vector3.up * 100f);
            if (heightMap != null)
            {
                Gizmos.color = new Color(1f, 1f, 1f, 0.3f);
                var m = new Vector3(heightMap.width * c, 0, heightMap.height * c);
                Gizmos.DrawWireCube(transform.position + new Vector3(0, groundY, 0) + m * 0.5f, m);
            }
            Gizmos.color = new Color(0.3f, 0.8f, 1f, 0.9f);
            foreach (var lm in landmarks)
            {
                float n = LandmarkCells(lm.kind) * c;
                var lo = transform.position + new Vector3(lm.cell.x * c, groundY, lm.cell.y * c);
                Gizmos.DrawWireCube(lo + new Vector3(n, 0, n) * 0.5f + Vector3.up * 100f, new Vector3(n, 200f, n));
            }
        }
    }
}
