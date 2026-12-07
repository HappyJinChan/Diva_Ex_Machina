using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 整個畫面很淡的水平掃描線（鎖定模式的面罩質感）。一條線一個四邊形，只在 Rect 大小改變時重建。
/// 顏色的 alpha 就是線的濃度，建議 0.03～0.08。
/// </summary>
[RequireComponent(typeof(CanvasRenderer))]
[ExecuteAlways]
public class HudScanlines : MaskableGraphic
{
    [Tooltip("線與線的間距（UI 像素）。")]
    [Min(1f)] [SerializeField] private float spacing = 3f;
    [Tooltip("線的粗細（UI 像素）。")]
    [Min(0.1f)] [SerializeField] private float lineThickness = 1f;

    protected override void Awake()
    {
        base.Awake();
        raycastTarget = false;
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        Rect r = GetPixelAdjustedRect();
        if (r.width <= 0f || r.height <= 0f) return;

        Color32 c = color;
        float t = Mathf.Min(lineThickness, spacing);
        int count = Mathf.Min(2048, Mathf.FloorToInt(r.height / spacing));
        for (int i = 0; i < count; i++)
        {
            float y0 = r.yMin + i * spacing;
            float y1 = y0 + t;
            int s = vh.currentVertCount;
            vh.AddVert(new Vector3(r.xMin, y0), c, Vector4.zero);
            vh.AddVert(new Vector3(r.xMin, y1), c, Vector4.zero);
            vh.AddVert(new Vector3(r.xMax, y1), c, Vector4.zero);
            vh.AddVert(new Vector3(r.xMax, y0), c, Vector4.zero);
            vh.AddTriangle(s, s + 1, s + 2);
            vh.AddTriangle(s + 2, s + 3, s);
        }
    }

#if UNITY_EDITOR
    protected override void OnValidate()
    {
        base.OnValidate();
        SetVerticesDirty();
    }
#endif
}
