using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 用程式畫的四角框線（L 形）：準星角框、敵人鎖定框、畫面安全區的四個角。
/// 框的大小跟著 RectTransform 走，線寬和角的長度固定。
///
/// PlayerAiming 鎖定時會把準星轉 45 度，這個框跟著轉就變成菱形，不用另外做一張圖。
/// </summary>
[RequireComponent(typeof(CanvasRenderer))]
[ExecuteAlways]
public class HudCornerFrame : MaskableGraphic
{
    [Header("Shape")]
    [Tooltip("每個角的兩條邊各長幾像素。")]
    [Min(0.1f)] [SerializeField] private float armLength = 14f;
    [Min(0.1f)] [SerializeField] private float thickness = 2f;
    [Tooltip("框線往內縮幾像素。負數 = 往外擴。")]
    [SerializeField] private float inset = 0f;

    [Header("Corners")]
    [SerializeField] private bool topLeft = true;
    [SerializeField] private bool topRight = true;
    [SerializeField] private bool bottomLeft = true;
    [SerializeField] private bool bottomRight = true;

    [Header("Edge")]
    [Min(0f)] [SerializeField] private float feather = 1f;
    [Min(0f)] [SerializeField] private float glow = 0f;
    [Range(0f, 1f)] [SerializeField] private float glowAlpha = 0.35f;

    protected override void Awake()
    {
        base.Awake();
        raycastTarget = false;
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();

        Rect r = GetPixelAdjustedRect();
        float x0 = r.xMin + inset, x1 = r.xMax - inset;
        float y0 = r.yMin + inset, y1 = r.yMax - inset;
        if (x1 - x0 <= 0.01f || y1 - y0 <= 0.01f) return;

        var e = new HudMesh.Edge(feather, glow, glowAlpha);
        float len = Mathf.Min(armLength, (x1 - x0) * 0.5f, (y1 - y0) * 0.5f);

        if (topLeft) AddCorner(vh, new Vector2(x0, y1), 1f, -1f, len, e);
        if (topRight) AddCorner(vh, new Vector2(x1, y1), -1f, -1f, len, e);
        if (bottomLeft) AddCorner(vh, new Vector2(x0, y0), 1f, 1f, len, e);
        if (bottomRight) AddCorner(vh, new Vector2(x1, y0), -1f, 1f, len, e);
    }

    /// <summary>角的外側頂點在 p；sx、sy 是兩條邊往框內延伸的方向（±1）。</summary>
    private void AddCorner(VertexHelper vh, Vector2 p, float sx, float sy, float len, HudMesh.Edge e)
    {
        float t = thickness;
        float h = t * 0.5f;
        // 橫邊：整條長度；直邊：從橫邊的厚度之後才開始，兩條實心部分不重疊
        Vector2 hy = new Vector2(0f, sy * h);
        HudMesh.AddLine(vh, p + hy, p + hy + new Vector2(sx * len, 0f), t, color, e);
        Vector2 vx = new Vector2(sx * h, 0f);
        HudMesh.AddLine(vh, p + vx + new Vector2(0f, sy * t), p + vx + new Vector2(0f, sy * len), t, color, e);
    }

#if UNITY_EDITOR
    protected override void OnValidate()
    {
        base.OnValidate();
        SetVerticesDirty();
    }
#endif
}
