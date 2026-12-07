using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// HUD Graphic 共用的網格工具：把「一條帶狀區域」畫成有柔邊（抗鋸齒）和光暈的網格。
///
/// 做法：帶狀區域用兩個參數描述 —— u 沿著長度、v 橫跨粗細，由 map(u, v) 換算成畫面座標。
///   直線、平行四邊形、圓弧都是同一套，只差 map：
///     · 直線：p0 + 方向 × u + 法線 × v
///     · 平行四邊形：x 依 v 的高度往旁邊偏（斜切）
///     · 圓弧：中心 + (cos, sin)(u / 半徑) × v，u 是弧長
///   u、v 兩個方向各自算一條「透明度剖面」：
///     光暈外緣 0 → 邊緣 glowAlpha → 實心 1 → … → 1 → glowAlpha → 0
///   每個頂點的透明度 = u 剖面 × v 剖面，四個角自然會是圓滑的漸層。
///
/// 光暈直接做在網格裡（頂點 alpha 漸層到 0），不需要另外的 shader 或模糊後處理。
/// 所有長度單位都是 Canvas 的 UI 像素。
/// </summary>
public static class HudMesh
{
    public delegate Vector2 Map(float u, float v);

    public struct Edge
    {
        public float feather;    // 抗鋸齒的柔邊寬度（約 1）
        public float glow;       // 光暈往外延伸的寬度，0 = 沒有光暈
        public float glowAlpha;  // 光暈貼著邊緣那一圈的透明度（0～1）

        public Edge(float feather, float glow, float glowAlpha)
        {
            this.feather = Mathf.Max(0f, feather);
            this.glow = Mathf.Max(0f, glow);
            this.glowAlpha = Mathf.Clamp01(glowAlpha);
        }
    }

    // OnPopulateMesh 在主執行緒上一次只跑一個，共用暫存清單就不會每次配置記憶體
    private static readonly List<float> s_U = new List<float>(64);
    private static readonly List<float> s_UA = new List<float>(64);
    private static readonly List<float> s_V = new List<float>(16);
    private static readonly List<float> s_VA = new List<float>(16);

    /// <summary>
    /// 一條帶狀區域：u ∈ [u0, u1]、v ∈ [v0, v1]。
    /// uStep：實心段每隔多少 u 切一刀（直線給很大的值就好，圓弧要小才會圓）。
    /// softU：u 兩端要不要柔邊和光暈（整圈的圓不需要，接縫才不會有缺口）。
    /// uFade：可留空。沿著長度額外乘上的透明度（傳入 u，回傳 0～1），例如兩端慢慢淡出的線。
    /// </summary>
    public static void AddBand(VertexHelper vh, Map map, float u0, float u1, float v0, float v1,
                               Color32 col, Edge e, float uStep, bool softU = true,
                               System.Func<float, float> uFade = null)
    {
        if (u1 < u0) { float t = u0; u0 = u1; u1 = t; }
        if (v1 < v0) { float t = v0; v0 = v1; v1 = t; }
        if (col.a == 0) return;

        BuildProfile(s_U, s_UA, u0, u1, softU ? e : new Edge(0f, 0f, 0f), uStep);
        BuildProfile(s_V, s_VA, v0, v1, e, float.MaxValue);

        int nu = s_U.Count, nv = s_V.Count;
        if (nu < 2 || nv < 2) return;

        int start = vh.currentVertCount;
        for (int i = 0; i < nu; i++)
        {
            float fade = uFade != null ? Mathf.Clamp01(uFade(s_U[i])) : 1f;
            for (int j = 0; j < nv; j++)
            {
                Color32 c = col;
                c.a = (byte)Mathf.Clamp(Mathf.RoundToInt(col.a * s_UA[i] * s_VA[j] * fade), 0, 255);
                vh.AddVert(map(s_U[i], s_V[j]), c, Vector4.zero);
            }
        }
        for (int i = 0; i < nu - 1; i++)
        {
            for (int j = 0; j < nv - 1; j++)
            {
                int a = start + i * nv + j;
                int b = a + nv;
                vh.AddTriangle(a, b, a + 1);
                vh.AddTriangle(a + 1, b, b + 1);
            }
        }
    }

    /// <summary>從 p0 到 p1 的直線，粗細 thickness。</summary>
    public static void AddLine(VertexHelper vh, Vector2 p0, Vector2 p1, float thickness, Color32 col, Edge e)
    {
        Vector2 d = p1 - p0;
        float len = d.magnitude;
        if (len < 0.0001f || thickness <= 0f) return;
        Vector2 dir = d / len;
        Vector2 n = new Vector2(-dir.y, dir.x);
        float h = thickness * 0.5f;
        AddBand(vh, (u, v) => p0 + dir * u + n * v, 0f, len, -h, h, col, e, float.MaxValue);
    }

    /// <summary>
    /// 斜切的平行四邊形：底邊 x0～x1、高度 y0～y1。
    /// skew = 頂邊相對底邊往右偏幾像素（負數往左）；以高度中線為準，上下各偏一半。
    /// </summary>
    public static void AddSkewRect(VertexHelper vh, float x0, float x1, float y0, float y1, float skew,
                                   Color32 col, Edge e)
    {
        if (x1 - x0 <= 0.001f || y1 - y0 <= 0.001f) return;
        float h = y1 - y0;
        float yMid = (y0 + y1) * 0.5f;
        float k = skew / h;
        AddBand(vh, (u, v) => new Vector2(u + (v - yMid) * k, v), x0, x1, y0, y1, col, e, float.MaxValue);
    }

    /// <summary>
    /// 圓弧：角度 deg0 → deg1（0 = 右、90 = 上，逆時針為正），半徑 rIn～rOut。
    /// fullCircle = true 時兩端不做柔邊（整圈接起來）。
    /// </summary>
    public static void AddArc(VertexHelper vh, Vector2 center, float rIn, float rOut, float deg0, float deg1,
                              Color32 col, Edge e, float segmentLength, bool fullCircle = false)
    {
        if (rOut <= 0f || rOut - rIn <= 0f) return;
        rIn = Mathf.Max(0f, rIn);
        if (deg1 < deg0) { float t = deg0; deg0 = deg1; deg1 = t; }
        float rm = (rIn + rOut) * 0.5f;
        float u0 = deg0 * Mathf.Deg2Rad * rm;
        float u1 = deg1 * Mathf.Deg2Rad * rm;
        AddBand(vh, (u, v) =>
        {
            float a = u / rm;
            return center + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * Mathf.Max(0f, v);
        }, u0, u1, rIn, rOut, col, e, Mathf.Max(1f, segmentLength), !fullCircle);
    }

    public static Color32 MulAlpha(Color c, float a)
    {
        Color32 c32 = c;
        c32.a = (byte)Mathf.Clamp(Mathf.RoundToInt(c.a * a * 255f), 0, 255);
        return c32;
    }

    // ───────── 一維透明度剖面 ─────────

    private static void BuildProfile(List<float> pos, List<float> alpha, float a, float b, Edge e, float step)
    {
        pos.Clear();
        alpha.Clear();

        float h = e.feather * 0.5f;
        float g = e.glow;
        float ga = g > 0f ? e.glowAlpha : 0f;
        float w = b - a;

        if (h <= 0f && g <= 0f)
        {
            // 完全不柔化：兩端就是實心邊
            AddRun(pos, alpha, a, b, 1f, step);
            return;
        }

        if (w < e.feather)
        {
            // 比柔邊還細：縮成一條線，用透明度代表剩下的粗細
            float m = (a + b) * 0.5f;
            float c = e.feather > 0f ? Mathf.Max(0.0001f, w / e.feather) : 1f;
            if (g > 0f) Add(pos, alpha, m - h - g, 0f);
            Add(pos, alpha, m - h, ga * c);
            Add(pos, alpha, m, c);
            Add(pos, alpha, m + h, ga * c);
            if (g > 0f) Add(pos, alpha, m + h + g, 0f);
            return;
        }

        if (g > 0f) Add(pos, alpha, a - h - g, 0f);
        Add(pos, alpha, a - h, ga);
        AddRun(pos, alpha, a + h, b - h, 1f, step);
        Add(pos, alpha, b + h, ga);
        if (g > 0f) Add(pos, alpha, b + h + g, 0f);
    }

    private static void AddRun(List<float> pos, List<float> alpha, float a, float b, float value, float step)
    {
        int n = (step >= float.MaxValue || step <= 0f) ? 1 : Mathf.Clamp(Mathf.CeilToInt((b - a) / step), 1, 512);
        for (int i = 0; i <= n; i++)
            Add(pos, alpha, Mathf.Lerp(a, b, i / (float)n), value);
    }

    private static void Add(List<float> pos, List<float> alpha, float p, float a)
    {
        pos.Add(p);
        alpha.Add(a);
    }
}
