using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 量條的受傷殘影：數值往下掉時，白色殘影先停在原本的位置，過 Hold Time 秒再慢慢追上。
/// 數值往上（回血）時殘影直接跟上，不顯示。
///
/// 放法：殘影是一個跟 Fill 一樣大、四角撐滿的 HudBarGraphic（白色、分段設定跟 Fill 一樣），
///   放在 Fill 的前面（畫在 Fill 後面），把它拖進 Trail。
///   這個元件每幀把殘影的 Fill Amount 設成「殘影數值」；Fill 蓋住前段，露出來的就是掉血的那一段。
///   殘影的 Source 要留空（不然會被 Slider 直接拉回目前數值）。
///
/// Slider 是 Right To Left 時，殘影的 Fill From Right 也要勾。
/// </summary>
public class HudBarTrail : MonoBehaviour
{
    [SerializeField] private Slider source;
    [SerializeField] private HudBarGraphic trail;

    [Tooltip("數值掉下來之後，殘影停住幾秒才開始追。")]
    [Min(0f)] [SerializeField] private float holdTime = 0.4f;

    [Tooltip("殘影追上的速度（每秒走多少比例，1 = 整條）。")]
    [Min(0.01f)] [SerializeField] private float drainSpeed = 0.6f;

    private float _trail = -1f;
    private float _last = -1f;
    private float _holdUntil;

    private void OnEnable()
    {
        // 重新啟用（例如從裝備介面回來）時不播殘影
        _trail = -1f;
        _last = -1f;
    }

    private void LateUpdate()
    {
        if (source == null || trail == null) return;

        float v = source.normalizedValue;
        float now = Time.unscaledTime;

        if (_trail < 0f || v >= _trail)
        {
            _trail = v;
        }
        else
        {
            if (v < _last - 0.0001f) _holdUntil = now + holdTime;   // 又受傷了：重新停住
            if (now >= _holdUntil)
                _trail = Mathf.MoveTowards(_trail, v, drainSpeed * Time.unscaledDeltaTime);
        }
        _last = v;

        trail.fillAmount = _trail;
    }
}
