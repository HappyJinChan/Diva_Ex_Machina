using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 用程式畫的圓弧（彈藥弧、小地圖外框）。線寬固定，不會跟著 RectTransform 的大小一起變粗。
///
/// 圓心與半徑：
///   · Center：圓心在這個 RectTransform 裡的位置（0～1）。(0.5, 0.5) = 正中央。
///     彈藥弧沿用 UIManager.SetAmmoBarSize 的擺法（四個正方形各佔一個象限，內角對著準星中心），
///     所以左下那塊要設 (1, 1)、右下那塊設 (0, 1)，圓心才會落在準星中心。
///   · Radius = min(寬, 高) × Radius Factor − Inset。置中的圓用 0.5；象限擺法用 1。
///
/// 角度：0 = 右、90 = 上、180 = 左、270 = 下（逆時針為正）。左下弧例如 180 → 240。
///
/// Fill Amount（0～1）跟 Image 的 fillAmount 用法一樣，UIManager 可以直接設。
///   Fill From End = 勾選時從 End Angle 那一端開始填。
/// End Caps：在整段弧（不是填滿的那段）的兩端畫一道橫跨的短刻度。
/// </summary>
[RequireComponent(typeof(CanvasRenderer))]
[ExecuteAlways]
public class HudArcGraphic : MaskableGraphic
{
    [Header("Circle")]
    [SerializeField] private Vector2 center = new Vector2(0.5f, 0.5f);
    [Min(0f)] [SerializeField] private float radiusFactor = 0.5f;
    [Tooltip("半徑再往內縮幾像素（線的中心線位置）。負數 = 往外。")]
    [SerializeField] private float inset = 0f;
    [Min(0.1f)] [SerializeField] private float thickness = 4f;

    [Header("Arc (degrees, 0 = right, CCW)")]
    [SerializeField] private float startAngle = 180f;
    [SerializeField] private float endAngle = 240f;

    [Header("Fill")]
    [Range(0f, 1f)] [SerializeField] private float m_FillAmount = 1f;
    [SerializeField] private bool fillFromEnd = false;

    [Header("End Caps")]
    [Tooltip("兩端刻度往弧的內外各伸出幾像素。0 = 不畫。")]
    [Min(0f)] [SerializeField] private float capLength = 0f;
    [Min(0.1f)] [SerializeField] private float capThickness = 1.5f;
    [Range(0f, 1f)] [SerializeField] private float capAlpha = 1f;

    [Header("Edge")]
    [Min(0f)] [SerializeField] private float feather = 1f;
    [Min(0f)] [SerializeField] private float glow = 0f;
    [Range(0f, 1f)] [SerializeField] private float glowAlpha = 0.35f;
    [Tooltip("圓弧每隔幾像素切一段。越小越圓滑。")]
    [Min(1f)] [SerializeField] private float segmentLength = 4f;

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

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();

        Rect r = GetPixelAdjustedRect();
        float size = Mathf.Min(r.width, r.height);
        if (size <= 0.01f) return;

        Vector2 c = new Vector2(r.x + r.width * center.x, r.y + r.height * center.y);
        float radius = size * radiusFactor - inset;
        if (radius <= 0f) return;

        float half = thickness * 0.5f;
        var e = new HudMesh.Edge(feather, glow, glowAlpha);

        float a0 = startAngle, a1 = endAngle;
        bool full = Mathf.Abs(a1 - a0) >= 359.99f;

        if (m_FillAmount > 0f)
        {
            float f0 = a0, f1 = a1;
            if (fillFromEnd) f0 = Mathf.Lerp(a1, a0, m_FillAmount);
            else f1 = Mathf.Lerp(a0, a1, m_FillAmount);
            bool fullFill = full && m_FillAmount >= 0.9999f;
            HudMesh.AddArc(vh, c, radius - half, radius + half, f0, f1, color, e, segmentLength, fullFill);
        }

        if (capLength > 0f && !full)
        {
            Color32 cc = HudMesh.MulAlpha(color, capAlpha);
            var ce = new HudMesh.Edge(feather, glow, glowAlpha);
            AddCap(vh, c, radius, half + capLength, a0, cc, ce);
            AddCap(vh, c, radius, half + capLength, a1, cc, ce);
        }
    }

    private void AddCap(VertexHelper vh, Vector2 c, float radius, float reach, float deg, Color32 col, HudMesh.Edge e)
    {
        float a = deg * Mathf.Deg2Rad;
        Vector2 dir = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
        HudMesh.AddLine(vh, c + dir * (radius - reach), c + dir * (radius + reach), capThickness, col, e);
    }

#if UNITY_EDITOR
    protected override void OnValidate()
    {
        base.OnValidate();
        SetVerticesDirty();
    }
#endif
}
