using TMPro;
using UnityEngine;
using UnityEngine.Serialization;

/// <summary>
/// 迫擊砲鎖定模式（面罩 HUD）的小字資訊。每個欄位都可留空。
///
///   · Timer Text：進入鎖定模式後經過的時間「T+00:12」（這個物件被啟用時開始算）。
///   · Fcs Text：迫擊砲狀態「FCS READY」／「RELOAD」（冷卻中）／「BARRAGE」（炮擊中）。只顯示狀態，剩餘秒數看右下角的裝填條（MortarReloadHud）。
///   · Mode Text：鎖定模式的操作狀態「STANDBY」／「LOCK 2/4」（已鎖定 / 迫擊砲數）／「AREA 18m」（範圍半徑）。
///   · Heading Text：「HDG 312」，方位從 Heading Tape 讀。
///
/// 文字只在內容變了才重寫，用固定的 char 緩衝區，不會每幀產生字串。
/// Supply Manager 留空 = SupplyManager.Instance。
/// </summary>
public class MortarHudInfo : MonoBehaviour
{
    [SerializeField] private SupplyManager supplyManager;
    [SerializeField] private HudHeadingTape headingTape;

    [Header("Texts")]
    [SerializeField] private TMP_Text timerText;
    [SerializeField] private TMP_Text fcsText;
    [SerializeField] private TMP_Text modeText;
    [SerializeField] private TMP_Text headingText;

    [Header("Labels")]
    [SerializeField] private string timerPrefix = "T+";
    [SerializeField] private string fcsReadyLabel = "FCS READY";
    [FormerlySerializedAs("fcsReloadPrefix")]
    [SerializeField] private string fcsReloadLabel = "RELOAD";
    [SerializeField] private string fcsBarrageLabel = "BARRAGE";
    [SerializeField] private string standbyLabel = "STANDBY";
    [SerializeField] private string lockPrefix = "LOCK ";
    [SerializeField] private string areaPrefix = "AREA ";
    [SerializeField] private string headingPrefix = "HDG ";

    [Header("Colors")]
    [SerializeField] private Color normalColor = new Color32(0xE8, 0xF9, 0xFF, 0xB0);
    [Tooltip("鎖定中 / 範圍瞄準中。")]
    [SerializeField] private Color activeColor = new Color32(0xFF, 0x8A, 0x98, 0xFF);
    [Tooltip("冷卻中 / 炮擊中。")]
    [SerializeField] private Color warnColor = new Color32(0xFF, 0xB5, 0x47, 0xFF);

    private const int FcsReady = 0, FcsReload = 1, FcsBarrage = 2;

    private readonly char[] _buf = new char[48];
    private int _len;
    private float _startTime;
    private int _shownSeconds, _shownFcs, _shownMode, _shownA, _shownB, _shownHeading;

    private void OnEnable()
    {
        _startTime = Time.time;
        _shownSeconds = _shownFcs = _shownMode = _shownA = _shownB = _shownHeading = int.MinValue;
    }

    private void LateUpdate()
    {
        if (supplyManager == null) supplyManager = SupplyManager.Instance;

        UpdateTimer();
        if (supplyManager != null)
        {
            UpdateFcs();
            UpdateMode();
        }
        UpdateHeading();
    }

    private void UpdateTimer()
    {
        if (timerText == null) return;
        int sec = Mathf.FloorToInt(Time.time - _startTime);
        if (sec == _shownSeconds) return;
        _shownSeconds = sec;

        Begin();
        Append(timerPrefix);
        AppendInt(Mathf.Min(sec / 60, 99), 2);
        Append(":");
        AppendInt(sec % 60, 2);
        Flush(timerText);
    }

    private void UpdateFcs()
    {
        if (fcsText == null) return;
        int state;
        if (supplyManager.IsBarrageActive) state = FcsBarrage;
        else if (supplyManager.CooldownRemaining > 0f) state = FcsReload;
        else state = FcsReady;

        if (state == _shownFcs) return;
        _shownFcs = state;

        Begin();
        switch (state)
        {
            case FcsReload: Append(fcsReloadLabel); break;
            case FcsBarrage: Append(fcsBarrageLabel); break;
            default: Append(fcsReadyLabel); break;
        }
        Flush(fcsText);
        fcsText.color = state == FcsReady ? normalColor : warnColor;
    }

    private void UpdateMode()
    {
        if (modeText == null) return;
        var mode = supplyManager.Mode;
        int a = 0, b = 0;
        if (mode == SupplyManager.MortarMode.LockingTargets)
        {
            a = supplyManager.LockedTargets.Count;
            b = supplyManager.MortarCount;
        }
        else if (mode == SupplyManager.MortarMode.AimingArea)
        {
            a = supplyManager.TryGetAreaAim(out _, out float radius) ? Mathf.RoundToInt(radius) : -1;
        }

        if ((int)mode == _shownMode && a == _shownA && b == _shownB) return;
        _shownMode = (int)mode;
        _shownA = a;
        _shownB = b;

        Begin();
        bool active = true;
        switch (mode)
        {
            case SupplyManager.MortarMode.LockingTargets:
                Append(lockPrefix); AppendInt(a, 1); Append("/"); AppendInt(b, 1);
                break;
            case SupplyManager.MortarMode.AimingArea:
                Append(areaPrefix);
                if (a >= 0) { AppendInt(a, 1); Append("m"); } else Append("--");
                break;
            default:
                Append(standbyLabel);
                active = false;
                break;
        }
        Flush(modeText);
        modeText.color = active ? activeColor : normalColor;
    }

    private void UpdateHeading()
    {
        if (headingText == null || headingTape == null) return;
        int h = headingTape.HeadingInt;
        if (h == _shownHeading) return;
        _shownHeading = h;

        Begin();
        Append(headingPrefix);
        Append(HudHeadingTape.Label(h));
        Flush(headingText);
    }

    // ───────── char 緩衝區 ─────────

    private void Begin() => _len = 0;

    private void Append(string s)
    {
        if (s == null) return;
        for (int i = 0; i < s.Length && _len < _buf.Length; i++) _buf[_len++] = s[i];
    }

    private void AppendInt(int v, int minDigits)
    {
        if (v < 0) { if (_len < _buf.Length) _buf[_len++] = '-'; v = -v; }
        int digits = 1;
        for (int t = v; t >= 10; t /= 10) digits++;
        for (int i = digits; i < minDigits && _len < _buf.Length; i++) _buf[_len++] = '0';
        if (_len + digits > _buf.Length) return;
        for (int i = digits - 1; i >= 0; i--) { _buf[_len + i] = (char)('0' + v % 10); v /= 10; }
        _len += digits;
    }

    private void Flush(TMP_Text t) => t.SetCharArray(_buf, 0, _len);
}
