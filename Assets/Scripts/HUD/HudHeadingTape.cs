using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 畫面上方的方位刻度帶：刻度依鏡頭朝向左右捲動，下方中間一個小三角指著目前方位，
/// Heading Text（可留空）顯示三位數的方位角（000～359）。
///
/// 方位：世界 +Z = 0°，順時針增加（+X = 90°），只看水平方向。
/// 刻度從 Rect 的上緣往下長；越靠兩端越淡。只在方位變了（每 0.25°）才重建網格。
/// Source 留空 = Camera.main。
/// </summary>
[RequireComponent(typeof(CanvasRenderer))]
[ExecuteAlways]
public class HudHeadingTape : MaskableGraphic
{
    [SerializeField] private Transform source;
    [Tooltip("可留空。顯示三位數方位角。")]
    [SerializeField] private TMP_Text headingText;

    [Header("Scale")]
    [Tooltip("整條刻度帶代表幾度。")]
    [Range(10f, 360f)] [SerializeField] private float visibleDegrees = 90f;
    [Min(1f)] [SerializeField] private float minorStep = 5f;
    [Min(1f)] [SerializeField] private float majorStep = 15f;
    [Min(0.1f)] [SerializeField] private float minorHeight = 3f;
    [Min(0.1f)] [SerializeField] private float majorHeight = 6f;
    [Min(0.1f)] [SerializeField] private float tickThickness = 1f;
    [Range(0f, 1f)] [SerializeField] private float minorAlpha = 0.5f;
    [Tooltip("從中間到兩端，從哪裡開始淡出（0～1）。")]
    [Range(0f, 1f)] [SerializeField] private float fadeStart = 0.55f;

    [Header("Caret")]
    [Tooltip("下方中間的小三角，0 = 不畫。")]
    [Min(0f)] [SerializeField] private float caretSize = 4f;

    [Header("Edge")]
    [Min(0f)] [SerializeField] private float feather = 0.5f;
    [Min(0f)] [SerializeField] private float glow = 1f;
    [Range(0f, 1f)] [SerializeField] private float glowAlpha = 0.25f;

    /// <summary>目前方位（0～360）。</summary>
    public float Heading { get; private set; }

    /// <summary>目前方位，四捨五入到整數（0～359）。</summary>
    public int HeadingInt => Mathf.RoundToInt(Heading) % 360;

    private int _builtKey = int.MinValue;
    private int _shownText = -1;

    private static string[] s_Labels;

    /// <summary>0～359 的三位數字串（例如 "007"），共用、不會每幀配置。</summary>
    public static string Label(int deg)
    {
        if (s_Labels == null)
        {
            s_Labels = new string[360];
            for (int i = 0; i < 360; i++) s_Labels[i] = i.ToString("000");
        }
        deg %= 360;
        if (deg < 0) deg += 360;
        return s_Labels[deg];
    }

    protected override void Awake()
    {
        base.Awake();
        raycastTarget = false;
    }

    protected override void OnEnable()
    {
        base.OnEnable();
        _builtKey = int.MinValue;
        _shownText = -1;
    }

    private void LateUpdate()
    {
        Transform t = source != null ? source : (Camera.main != null ? Camera.main.transform : null);
        if (t == null) return;

        Vector3 f = t.forward;
        if (f.x * f.x + f.z * f.z < 1e-6f) f = t.up;   // 正上 / 正下看的時候改用 up 判斷方向
        float h = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
        if (h < 0f) h += 360f;
        Heading = h;

        int key = Mathf.RoundToInt(h * 4f);
        if (key != _builtKey)
        {
            _builtKey = key;
            SetVerticesDirty();
        }

        int shown = HeadingInt;
        if (headingText != null && shown != _shownText)
        {
            _shownText = shown;
            headingText.SetText(Label(shown));
        }
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        Rect r = GetPixelAdjustedRect();
        if (r.width <= 1f || visibleDegrees <= 0f) return;

        var e = new HudMesh.Edge(feather, glow, glowAlpha);
        float half = visibleDegrees * 0.5f;
        float pxPerDeg = r.width * 0.5f / half;
        float cx = r.center.x;
        float top = r.yMax;

        float step = Mathf.Max(1f, minorStep);
        float first = Mathf.Ceil((Heading - half) / step) * step;
        for (float d = first; d <= Heading + half + 0.001f; d += step)
        {
            float off = d - Heading;
            float k = Mathf.Abs(off) / half;
            float fade = k <= fadeStart ? 1f : 1f - Mathf.SmoothStep(0f, 1f, (k - fadeStart) / Mathf.Max(0.0001f, 1f - fadeStart));
            if (fade <= 0.01f) continue;

            bool major = Mathf.Abs(Mathf.Repeat(d + 0.5f, majorStep) - 0.5f) < 0.01f;
            float len = major ? majorHeight : minorHeight;
            float a = (major ? 1f : minorAlpha) * fade;
            float x = cx + off * pxPerDeg;
            HudMesh.AddLine(vh, new Vector2(x, top), new Vector2(x, top - len), tickThickness, HudMesh.MulAlpha(color, a), e);
        }

        if (caretSize > 0f)
        {
            // 尖端朝上的小三角，底邊貼著 Rect 下緣
            Color32 c = color;
            float y0 = r.yMin;
            int s = vh.currentVertCount;
            vh.AddVert(new Vector3(cx - caretSize * 0.6f, y0), c, Vector4.zero);
            vh.AddVert(new Vector3(cx, y0 + caretSize), c, Vector4.zero);
            vh.AddVert(new Vector3(cx + caretSize * 0.6f, y0), c, Vector4.zero);
            vh.AddTriangle(s, s + 1, s + 2);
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
