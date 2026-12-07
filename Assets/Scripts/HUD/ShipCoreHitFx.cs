using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 戰艦核心被打中時，小地圖旁的戰艦 AP 弧線的受擊效果，以及低血量變色。掛在 Mini Map/Ship AP 上。
///
///   · 受損殘影（Trail）：扣掉的那一段先留著（白色），停 Hold Time 秒後以 Drain Speed 往回縮。
///     連續被打會重新計時。Trail 弧線要跟 Fill 同樣的形狀、畫在 Fill 底下。
///   · 填充閃光：Fill 瞬間變成 Flash Color，Flash Time 秒內退回原色。傷害越大越亮
///     （扣掉 Full Flash Damage 以上的比例 = 最亮，最少 Min Flash）。
///   · 圖示跳動：Icon 瞬間放大到 Punch Scale，Punch Time 秒內彈回。
///   · 小地圖外框閃紅：Frame Graphics 裡的每個 Graphic 閃成 Frame Flash Color，Frame Flash Time 秒內退回。
///   · 低血量變色：血量 ≤ Low Threshold → Low Color；≤ Critical Threshold → Critical Color 並閃爍。
///     其他時候是 Fill 在場景裡設定的顏色。跨過門檻時用 Color Blend Time 秒漸變。
///
/// 受擊用輪詢判斷（血量比上一幀低 = 被打中），不用管事件的訂閱時機。
/// 連續受擊時閃光和跳動只會重新開始，不會疊加。
/// Fill 的顏色只由這裡寫（低血量顏色 + 閃光疊在上面），所以 ShipHud 不要再改 Fill 的顏色。
/// Core 留空 = CoreStats.Instance。血量本身的填充還是由 ShipHud 寫，這裡只改顏色和殘影。
/// </summary>
public class ShipCoreHitFx : MonoBehaviour
{
    [SerializeField] private CoreStats core;

    [Header("Trail")]
    [SerializeField] private HudArcGraphic trail;
    [Min(0f)] [SerializeField] private float holdTime = 0.4f;
    [Tooltip("殘影每秒縮多少（血量比例）。")]
    [Min(0.01f)] [SerializeField] private float drainSpeed = 0.5f;

    [Header("Fill Flash")]
    [SerializeField] private HudArcGraphic fill;
    [SerializeField] private Color flashColor = Color.white;
    [Min(0.01f)] [SerializeField] private float flashTime = 0.15f;
    [Tooltip("一次扣掉這個比例以上的血量 = 最亮的閃光。")]
    [Range(0.001f, 1f)] [SerializeField] private float fullFlashDamage = 0.05f;
    [Range(0f, 1f)] [SerializeField] private float minFlash = 0.4f;

    [Header("Icon Punch")]
    [SerializeField] private RectTransform icon;
    [Min(1f)] [SerializeField] private float punchScale = 1.3f;
    [Min(0.01f)] [SerializeField] private float punchTime = 0.2f;

    [Header("Minimap Frame Flash")]
    [SerializeField] private Graphic[] frameGraphics = new Graphic[0];
    [SerializeField] private Color frameFlashColor = new Color32(0xFF, 0x5A, 0x6E, 0xFF);
    [Min(0.01f)] [SerializeField] private float frameFlashTime = 0.3f;

    [Header("Low Health")]
    [Tooltip("血量比例 ≤ 這個值 → Low Color。")]
    [Range(0f, 1f)] [SerializeField] private float lowThreshold = 0.5f;
    [Tooltip("血量比例 ≤ 這個值 → Critical Color 並閃爍。")]
    [Range(0f, 1f)] [SerializeField] private float criticalThreshold = 0.25f;
    [SerializeField] private Color lowColor = new Color32(0xFF, 0xB5, 0x47, 0xFF);
    [SerializeField] private Color criticalColor = new Color32(0xFF, 0x5A, 0x6E, 0xFF);
    [Tooltip("跨過門檻時漸變的秒數。")]
    [Min(0f)] [SerializeField] private float colorBlendTime = 0.2f;
    [Tooltip("危險時閃一次的秒數。")]
    [Min(0.05f)] [SerializeField] private float pulsePeriod = 0.8f;
    [Tooltip("危險時閃爍最暗的透明度（乘上原本的透明度）。")]
    [Range(0f, 1f)] [SerializeField] private float pulseMinAlpha = 0.35f;

    private const int HpNormal = 0, HpLow = 1, HpCritical = 2;

    private float _lastHealth = -1f;
    private float _trail;
    private float _holdUntil;

    private float _hitTime = float.NegativeInfinity;
    private float _flashStrength;
    private float _flashK;
    private bool _fxActive;

    private int _hpState = -1;
    private Color _blendFrom, _blendTo;
    private float _blendStart = float.NegativeInfinity;

    private Color _fillBase;
    private Color[] _frameBase;
    private Vector3 _iconBase = Vector3.one;

    private void Awake()
    {
        if (fill != null) _fillBase = fill.color;
        _blendFrom = _blendTo = _fillBase;
        if (icon != null) _iconBase = icon.localScale;
        _frameBase = new Color[frameGraphics.Length];
        for (int i = 0; i < frameGraphics.Length; i++)
            if (frameGraphics[i] != null) _frameBase[i] = frameGraphics[i].color;
    }

    private void OnDisable()
    {
        // 關掉時（例如切到裝備介面）直接回到原狀，殘影收掉
        _fxActive = false;
        _flashK = 0f;
        _blendStart = float.NegativeInfinity;   // 再打開時顏色直接到位，不漸變
        ResetVisuals();
        if (trail != null) trail.fillAmount = _lastHealth >= 0f ? _lastHealth : 0f;
        _trail = _lastHealth;
    }

    private void LateUpdate()
    {
        if (core == null)
        {
            core = CoreStats.Instance;
            if (core == null) return;
        }

        float hp = core.HealthNormalized;
        if (_lastHealth < 0f)
        {
            // 第一幀：不算受擊
            _lastHealth = hp;
            _trail = hp;
        }

        if (hp < _lastHealth - 0.00001f) OnHit(_lastHealth - hp);
        _lastHealth = hp;

        UpdateHealthState(hp);
        UpdateTrail(hp);
        UpdateFx();
        ApplyFillColor();
    }

    private void OnHit(float damage)
    {
        _holdUntil = Time.time + holdTime;
        _hitTime = Time.time;
        _flashStrength = Mathf.Lerp(minFlash, 1f, Mathf.Clamp01(damage / fullFlashDamage));
        _fxActive = true;
    }

    private void UpdateHealthState(float hp)
    {
        int state = hp <= criticalThreshold ? HpCritical : hp <= lowThreshold ? HpLow : HpNormal;
        if (state == _hpState) return;

        Color target = state == HpCritical ? criticalColor : state == HpLow ? lowColor : _fillBase;
        if (_hpState < 0 || colorBlendTime <= 0f)
        {
            // 第一次：直接套用
            _blendFrom = _blendTo = target;
            _blendStart = float.NegativeInfinity;
        }
        else
        {
            _blendFrom = CurrentBaseColor();
            _blendTo = target;
            _blendStart = Time.time;
        }
        _hpState = state;
    }

    private Color CurrentBaseColor()
    {
        if (colorBlendTime <= 0f) return _blendTo;
        return Color.Lerp(_blendFrom, _blendTo, Mathf.Clamp01((Time.time - _blendStart) / colorBlendTime));
    }

    private void UpdateTrail(float hp)
    {
        if (hp >= _trail) _trail = hp;   // 回血：殘影直接跟上
        else if (Time.time >= _holdUntil) _trail = Mathf.MoveTowards(_trail, hp, drainSpeed * Time.deltaTime);
        if (trail != null) trail.fillAmount = _trail;
    }

    private void UpdateFx()
    {
        if (!_fxActive) return;
        float t = Time.time - _hitTime;

        // 填充閃光：一開始最亮，線性退回（顏色在 ApplyFillColor 裡疊上去）
        _flashK = (1f - Mathf.Clamp01(t / flashTime)) * _flashStrength;

        // 圖示跳動：瞬間放大，用 ease-out 彈回
        if (icon != null)
        {
            float p = Mathf.Clamp01(t / punchTime);
            float s = Mathf.Lerp(punchScale, 1f, 1f - (1f - p) * (1f - p));
            icon.localScale = _iconBase * s;
        }

        // 小地圖外框閃紅
        float f = 1f - Mathf.Clamp01(t / frameFlashTime);
        for (int i = 0; i < frameGraphics.Length; i++)
            if (frameGraphics[i] != null)
                frameGraphics[i].color = Color.Lerp(_frameBase[i], frameFlashColor, f);

        if (t >= Mathf.Max(flashTime, punchTime, frameFlashTime))
        {
            _flashK = 0f;
            ResetVisuals();
            _fxActive = false;
        }
    }

    private void ApplyFillColor()
    {
        if (fill == null) return;
        Color c = CurrentBaseColor();
        if (_hpState == HpCritical)
        {
            // 0.5 + 0.5·cos：從最亮開始，一個週期暗一次
            float w = 0.5f + 0.5f * Mathf.Cos(Time.time * (2f * Mathf.PI / pulsePeriod));
            c.a *= Mathf.Lerp(pulseMinAlpha, 1f, w);
        }
        if (_flashK > 0f) c = Color.Lerp(c, flashColor, _flashK);
        fill.color = c;
    }

    private void ResetVisuals()
    {
        if (fill != null) fill.color = CurrentBaseColor();
        if (icon != null) icon.localScale = _iconBase;
        if (_frameBase != null)
            for (int i = 0; i < frameGraphics.Length && i < _frameBase.Length; i++)
                if (frameGraphics[i] != null) frameGraphics[i].color = _frameBase[i];
    }
}
