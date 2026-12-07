using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 用程式畫的斜切量條（AP、EN、武器格的細條）。填滿 RectTransform，兩端是斜的。
///
/// 兩種模式：
///   · Solid：實心。可以用 Segments / Segment Gap 切成一格一格，Fill Amount 決定填到哪。
///   · Outline：只畫外框（量條的框線）。Fill Amount 和分段在這個模式不作用。
///
/// 搭配 Slider：把 Slider 拖進 Source，Fill Amount 就跟著 Slider 的數值（normalizedValue）走。
///   這時 Slider 的 Fill Rect 要留空、這個物件四角撐滿：寬度固定，分段的格線才不會跟著數值移動。
///   背景、外框各放一個 Solid / Outline（不接 Source）。
/// 單獨使用（例如武器格）：程式直接設 fillAmount。
///
/// Skew = 頂邊相對底邊往右偏幾像素（負數往左）。同一組量條的 Skew 要一樣，斜線才會平行。
/// </summary>
[RequireComponent(typeof(CanvasRenderer))]
[ExecuteAlways]
public class HudBarGraphic : MaskableGraphic
{
    public enum Mode { Solid, Outline }

    [Header("Shape")]
    [SerializeField] private Mode mode = Mode.Solid;
    [SerializeField] private float skew = 6f;
    [Tooltip("Outline 模式的線寬。")]
    [Min(0.1f)] [SerializeField] private float outlineThickness = 1f;

    [Header("Fill (Solid)")]
    [Tooltip("可留空。接了之後 Fill Amount 每幀跟著這個 Slider 的數值走。")]
    [SerializeField] private Slider source;
    [Range(0f, 1f)] [SerializeField] private float m_FillAmount = 1f;
    [SerializeField] private bool fillFromRight = false;
    [Tooltip("切成幾格。1 = 不切。")]
    [Min(1)] [SerializeField] private int segments = 1;
    [Tooltip("格與格之間的空隙（像素）。")]
    [Min(0f)] [SerializeField] private float segmentGap = 2f;

    [Header("Edge")]
    [Min(0f)] [SerializeField] private float feather = 1f;
    [Min(0f)] [SerializeField] private float glow = 0f;
    [Range(0f, 1f)] [SerializeField] private float glowAlpha = 0.35f;

    public float fillAmount
    {
        get => m_FillAmount;
        set
        {
            float v = Mathf.Clamp01(value);
            if (Mathf.Approximately(v, m_FillAmount)) return;
            m_FillAmount = v;
            SetVerticesDirty();
        }
    }

    protected override void Awake()
    {
        base.Awake();
        raycastTarget = false;
    }

    // 每幀讀一個 float；數值沒變時 fillAmount 不會重建網格。
    // 用輪詢不用 onValueChanged：只改 maxValue 時 Slider 不一定會發事件。
    private void LateUpdate()
    {
        if (source != null) fillAmount = source.normalizedValue;
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();

        Rect r = GetPixelAdjustedRect();
        if (r.width <= 0.01f || r.height <= 0.01f) return;

        var e = new HudMesh.Edge(feather, glow, glowAlpha);
        float x0 = r.xMin, x1 = r.xMax, y0 = r.yMin, y1 = r.yMax;

        if (mode == Mode.Outline)
        {
            float t = outlineThickness;
            float k = skew / r.height;          // 每往上一像素，x 偏多少
            // 線的中心往內縮半個線寬，整個外框才會落在 RectTransform 裡
            float yb = y0 + t * 0.5f, yt = y1 - t * 0.5f;
            float xbOff = (yb - (y0 + y1) * 0.5f) * k;
            float xtOff = (yt - (y0 + y1) * 0.5f) * k;
            Vector2 bl = new Vector2(x0 + t * 0.5f + xbOff, yb);
            Vector2 br = new Vector2(x1 - t * 0.5f + xbOff, yb);
            Vector2 tl = new Vector2(x0 + t * 0.5f + xtOff, yt);
            Vector2 tr = new Vector2(x1 - t * 0.5f + xtOff, yt);
            HudMesh.AddLine(vh, bl, br, t, color, e);
            HudMesh.AddLine(vh, tl, tr, t, color, e);
            HudMesh.AddLine(vh, bl, tl, t, color, e);
            HudMesh.AddLine(vh, br, tr, t, color, e);
            return;
        }

        if (m_FillAmount <= 0f) return;

        float w = x1 - x0;
        float cut = fillFromRight ? x1 - w * m_FillAmount : x0 + w * m_FillAmount;
        int n = Mathf.Max(1, segments);
        float gap = n > 1 ? segmentGap : 0f;
        float segW = (w - gap * (n - 1)) / n;
        if (segW <= 0f) return;

        for (int i = 0; i < n; i++)
        {
            float sx0 = x0 + i * (segW + gap);
            float sx1 = sx0 + segW;
            if (fillFromRight) sx0 = Mathf.Max(sx0, cut);
            else sx1 = Mathf.Min(sx1, cut);
            if (sx1 - sx0 <= 0.01f) continue;
            HudMesh.AddSkewRect(vh, sx0, sx1, y0, y1, skew, color, e);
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
