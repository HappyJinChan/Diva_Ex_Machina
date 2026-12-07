// Diva Ex Machina - 10 m 積木城市：城市規劃的範圍框（2026-11-22）。
// 在場景裡框出「要蓋建築」或「不要蓋」的多邊形，像 Polygon Collider 一樣拖點調整（編輯方式見 City10PlanAreaEditor）。
// 城市規劃（City10PlanWindow）產生規劃圖時：有「蓋建築」的框 → 只在框裡蓋；沒有 → 整個範圍都可以蓋。「不要蓋」的框一律挖掉（湖、保留地）。
// 點存在物件自己的座標裡（只用 x、z），移動或旋轉這個物件整個框一起動。
using System.Collections.Generic;
using UnityEngine;

namespace DivaExMachina.City10
{
    public class City10PlanArea : MonoBehaviour
    {
        public enum AreaMode { 蓋建築, 不要蓋 }

        [Tooltip("蓋建築：只在框裡蓋（可以放好幾個框）；不要蓋：框裡挖空（湖、保留地）")]
        public AreaMode mode = AreaMode.蓋建築;

        [Tooltip("多邊形的點（物件自己的座標，只用 x、z）。在 Scene 視窗拖點；點邊中間的 + 加點；按住 Ctrl 點一個點刪掉")]
        public List<Vector3> points = new List<Vector3>
        {
            new Vector3(-1000, 0, -1000), new Vector3(1000, 0, -1000), new Vector3(1000, 0, 1000), new Vector3(-1000, 0, 1000),
        };

        public Color Color => mode == AreaMode.蓋建築 ? new Color(0.35f, 0.9f, 1f, 1f) : new Color(1f, 0.35f, 0.35f, 1f);

        public Vector3 World(int i) { return transform.TransformPoint(points[i]); }

        /// <summary>世界座標 (x, z) 在不在框裡（偶奇規則）。</summary>
        public bool Contains(float x, float z, Vector2[] cache = null)
        {
            var w = cache ?? WorldXZ();
            bool c = false;
            for (int i = 0, j = w.Length - 1; i < w.Length; j = i++)
                if ((w[i].y > z) != (w[j].y > z) && x < (w[j].x - w[i].x) * (z - w[i].y) / (w[j].y - w[i].y) + w[i].x)
                    c = !c;
            return c;
        }

        public Vector2[] WorldXZ()
        {
            var w = new Vector2[points.Count];
            for (int i = 0; i < points.Count; i++) { var p = World(i); w[i] = new Vector2(p.x, p.z); }
            return w;
        }

        void OnDrawGizmos()
        {
            if (points == null || points.Count < 2) return;
            Gizmos.color = Color;
            for (int i = 0; i < points.Count; i++) Gizmos.DrawLine(World(i), World((i + 1) % points.Count));
        }
    }
}
