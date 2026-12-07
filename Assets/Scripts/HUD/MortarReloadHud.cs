using TMPro;
using UnityEngine;

/// <summary>
/// 迫擊砲模式右下角的裝填條（戰鬥模式時同一個位置是武器面板）。
///
///   · Count Text：「×4」= 場上可用的迫擊砲數量。
///   · Status Text：一個 TMP 顯示狀態 + 秒數，用 rich text 讓狀態字小一號、秒數大字：
///       可以發射「READY」（Ready Color）／裝填中「RELOAD 12s」（Reload Color）／炮擊中「BARRAGE 28s」（Barrage Color）。
///   · Fill：裝填進度 = 1 − 剩餘冷卻 ÷ 冷卻總長。可以發射時是 Ready Color，其他時候是 Reload Color。
///     冷卻從開火那一刻開始算，所以炮擊中量條已經在跑。
///
/// 文字只在內容變了才重寫，用固定的 char 緩衝區，不會每幀產生字串。
/// Supply Manager 留空 = SupplyManager.Instance。
/// </summary>
public class MortarReloadHud : MonoBehaviour
{
    [SerializeField] private SupplyManager supplyManager;

    [SerializeField] private TMP_Text countText;
    [SerializeField] private TMP_Text statusText;
    [SerializeField] private HudBarGraphic fill;

    [Header("Labels")]
    [SerializeField] private string countPrefix = "×";
    [SerializeField] private string readyLabel = "READY";
    [SerializeField] private string reloadLabel = "RELOAD";
    [SerializeField] private string barrageLabel = "BARRAGE";

    [Header("Look")]
    [Tooltip("狀態字相對於秒數的大小。")]
    [Range(0.2f, 1f)] [SerializeField] private float labelScale = 0.58f;
    [Tooltip("「s」相對於秒數的大小。")]
    [Range(0.2f, 1f)] [SerializeField] private float unitScale = 0.55f;
    [SerializeField] private Color readyColor = new Color32(0x5F, 0xE3, 0xFF, 0xFF);
    [SerializeField] private Color reloadColor = new Color32(0xFF, 0xB5, 0x47, 0xFF);
    [SerializeField] private Color barrageColor = new Color32(0xFF, 0x8A, 0x98, 0xFF);

    private const int StateReady = 0, StateReload = 1, StateBarrage = 2;

    private readonly char[] _buf = new char[128];
    private int _len;
    private int _shownState, _shownSeconds, _shownCount;

    // rich text 標籤（OnValidate / Awake 時組好，執行中不產生字串）
    private string _labelOpenReady, _labelOpenReload, _labelOpenBarrage, _labelClose, _unitOpen, _unitClose;

    private void Awake() => BuildTags();

    private void OnValidate()
    {
        BuildTags();
        _shownState = int.MinValue;
    }

    private void OnEnable()
    {
        _shownState = _shownSeconds = _shownCount = int.MinValue;
    }

    private void BuildTags()
    {
        string size = "<size=" + Mathf.RoundToInt(labelScale * 100f) + "%>";
        _labelOpenReady = size + "<color=#" + ColorUtility.ToHtmlStringRGBA(readyColor) + ">";
        _labelOpenReload = size + "<color=#" + ColorUtility.ToHtmlStringRGBA(reloadColor) + ">";
        _labelOpenBarrage = size + "<color=#" + ColorUtility.ToHtmlStringRGBA(barrageColor) + ">";
        _labelClose = "</color></size>";
        _unitOpen = "<size=" + Mathf.RoundToInt(unitScale * 100f) + "%><alpha=#99>";
        _unitClose = "</size>";
    }

    private void LateUpdate()
    {
        if (supplyManager == null)
        {
            supplyManager = SupplyManager.Instance;
            if (supplyManager == null) return;
        }

        float remaining = supplyManager.CooldownRemaining;
        float duration = supplyManager.CooldownDuration;
        int state = supplyManager.IsBarrageActive ? StateBarrage : remaining > 0f ? StateReload : StateReady;
        int seconds = state == StateReady ? 0 : Mathf.CeilToInt(remaining);

        if (fill != null)
        {
            fill.fillAmount = duration > 0f ? 1f - remaining / duration : 1f;
            if (state != _shownState) fill.color = state == StateReady ? readyColor : reloadColor;
        }

        if (statusText != null && (state != _shownState || seconds != _shownSeconds))
        {
            if (_labelClose == null) BuildTags();
            Begin();
            switch (state)
            {
                case StateReload: Append(_labelOpenReload); Append(reloadLabel); break;
                case StateBarrage: Append(_labelOpenBarrage); Append(barrageLabel); break;
                default: Append(_labelOpenReady); Append(readyLabel); break;
            }
            Append(_labelClose);
            if (state != StateReady && seconds > 0)
            {
                Append(" ");
                AppendInt(seconds);
                Append(_unitOpen); Append("s"); Append(_unitClose);
            }
            statusText.SetCharArray(_buf, 0, _len);
        }

        if (countText != null)
        {
            int count = supplyManager.MortarCount;
            if (count != _shownCount)
            {
                _shownCount = count;
                Begin();
                Append(countPrefix);
                AppendInt(count);
                countText.SetCharArray(_buf, 0, _len);
            }
        }

        _shownState = state;
        _shownSeconds = seconds;
    }

    // ───────── char 緩衝區 ─────────

    private void Begin() => _len = 0;

    private void Append(string s)
    {
        if (s == null) return;
        for (int i = 0; i < s.Length && _len < _buf.Length; i++) _buf[_len++] = s[i];
    }

    private void AppendInt(int v)
    {
        if (v < 0) { if (_len < _buf.Length) _buf[_len++] = '-'; v = -v; }
        int digits = 1;
        for (int t = v; t >= 10; t /= 10) digits++;
        if (_len + digits > _buf.Length) return;
        for (int i = digits - 1; i >= 0; i--) { _buf[_len + i] = (char)('0' + v % 10); v /= 10; }
        _len += digits;
    }
}
