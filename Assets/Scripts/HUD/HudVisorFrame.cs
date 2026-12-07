using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 鎖定模式的「面罩」框線：上下各一條很淺的弧線橫跨畫面，左右各一條微彎的直線，線的兩端慢慢淡出。
/// 框的大小跟著 RectTransform 走（通常撐滿整個 Canvas），線寬固定。
///
/// 上弧中間最高、兩端往下彎；下弧中間最低、兩端往上彎；左右兩條中間往外凸，看起來像透過弧面鏡片。
/// </summary>
[RequireComponent(typeof(CanvasRenderer))]
[ExecuteAlways]
public class HudVisorFrame : MaskableGraphic
{
    [Header("Top / Bottom")]
    [SerializeField] private bool drawTop = true;
    [SerializeField] private bool drawBottom = true;
    [Tooltip("弧線中間那一點離 Rect 上 / 下緣幾像素。")]
    [SerializeField] private float edgeInset = 3f;
    [Tooltip("弧線兩端比中間往內彎幾像素。")]
    [SerializeField] private float sag = 5f;
    [Tooltip("弧線佔 Rect 寬度的比例。")]
    [Range(0.1f, 1f)] [SerializeField] private float curveWidth = 0.94f;
    [Range(0f, 1f)] [SerializeField] private float curveAlpha = 0.55f;

    [Header("Sides")]
    [SerializeField] private bool drawSides = true;
    [Tooltip("左右直線離 Rect 左 / 右緣幾像素（兩端的位置）。")]
    [SerializeField] private float sideInset = 10f;
    [Tooltip("左右直線中間往外凸幾像素。")]
    [SerializeField] private float sideBow = 4f;
    [Tooltip("左右直線佔 Rect 高度的比例。")]
    [Range(0.1f, 1f)] [SerializeField] private float sideHeight = 0.7f;
    [Range(0f, 1f)] [SerializeField] private float sideAlpha = 0.3f;

    [Header("Line")]
    [Min(0.1f)] [SerializeField] private float thickness = 1f;
    [Tooltip("兩端淡出的長度，佔整條線的比例。")]
    [Range(0f, 0.5f)] [SerializeField] private float endFade = 0.2f;
    [Min(1f)] [SerializeField] private float segmentLength = 8f;
    [Min(0f)] [SerializeField] private float feather = 0.5f;
    [Min(0f)] [SerializeField] private float glow = 2f;
    [Range(0f, 1f)] [SerializeField] private float glowAlpha = 0.3f;

    protected override void Awake()
    {
        base.Awake();
        raycastTarget = false;
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        Rect r = GetPixelAdjustedRect();
        if (r.width <= 1f || r.height <= 1f) return;

        var e = new HudMesh.Edge(feather, glow, glowAlpha);
        float halfW = r.width * curveWidth * 0.5f;
        float cx = r.center.x;

        // a、b 放在「兩端」的高度，往外凸 sag → 中間那一點剛好在 edgeInset
        if (drawTop)
        {
            float y = r.yMax - edgeInset - sag;
            AddCurve(vh, new Vector2(cx - halfW, y), new Vector2(cx + halfW, y), Vector2.up, sag, curveAlpha, e);
        }
        if (drawBottom)
        {
            float y = r.yMin + edgeInset + sag;
            AddCurve(vh, new Vector2(cx - halfW, y), new Vector2(cx + halfW, y), Vector2.down, sag, curveAlpha, e);
        }
        if (drawSides)
        {
            float halfH = r.height * sideHeight * 0.5f;
            float cy = r.center.y;
            float xl = r.xMin + sideInset, xr = r.xMax - sideInset;
            AddCurve(vh, new Vector2(xl, cy - halfH), new Vector2(xl, cy + halfH), Vector2.left, sideBow, sideAlpha, e);
            AddCurve(vh, new Vector2(xr, cy - halfH), new Vector2(xr, cy + halfH), Vector2.right, sideBow, sideAlpha, e);
        }
    }

    /// <summary>
    /// a → b 的弧線，中間往 bulgeDir 凸出 bulge 像素（拋物線，兩端剛好在 a、b 上）。
    /// </summary>
    private void AddCurve(VertexHelper vh, Vector2 a, Vector2 b, Vector2 bulgeDir, float bulge, float alpha, HudMesh.Edge e)
    {
        float len = Vector2.Distance(a, b);
        if (len < 1f || alpha <= 0f) return;

        Vector2 P(float t) => Vector2.Lerp(a, b, t) + bulgeDir * (bulge * (1f - (2f * t - 1f) * (2f * t - 1f)));

        float fadeLen = endFade * len;
        float h = thickness * 0.5f;
        HudMesh.AddBand(vh, (u, v) =>
        {
            float t = u / len;
            const float dt = 0.001f;
            Vector2 d = P(Mathf.Min(1f, t + dt)) - P(Mathf.Max(0f, t - dt));
            Vector2 n = new Vector2(-d.y, d.x).normalized;
            return P(t) + n * v;
        }, 0f, len, -h, h, HudMesh.MulAlpha(color, alpha), e, segmentLength, false,
        u =>
        {
            if (fadeLen <= 0f) return 1f;
            float k = Mathf.Min(u, len - u) / fadeLen;
            return Mathf.SmoothStep(0f, 1f, k);
        });
    }

#if UNITY_EDITOR
    protected override void OnValidate()
    {
        base.OnValidate();
        SetVerticesDirty();
    }
#endif
}
