// Diva Ex Machina - 10 m 積木城市：城市裡的真光源（工廠兵器門、格構塔頂的探照燈）。
// City10Baker 生成時掛在燈的位置；亮度、顏色、開關由上層 City10Region 統一設定（ApplyLampLights）。
// 光源強度照「照到地面的亮度」換算：Unity 的點光、聚光燈照距離平方衰減，所以 intensity = 亮度 × 距離²，
// 距離是生成時算好的（燈到地面的長度），不同高度的燈照到地面一樣亮。
using UnityEngine;

namespace DivaExMachina.City10
{
    [RequireComponent(typeof(Light))]
    public class City10LampLight : MonoBehaviour
    {
        public enum Kind { 兵器門, 探照燈 }
        public Kind kind;
        [Tooltip("燈到照射地面的距離（公尺），生成時算好")]
        public float distance = 10f;

        public void Apply(bool on, float groundBrightness, Color color)
        {
            var l = GetComponent<Light>();
            if (l == null) return;
            l.enabled = on && groundBrightness > 0f;
            l.intensity = groundBrightness * distance * distance;
            l.color = color;
        }
    }
}
