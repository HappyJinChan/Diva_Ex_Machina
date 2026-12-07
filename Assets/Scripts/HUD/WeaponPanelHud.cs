using TMPro;
using UnityEngine;

/// <summary>
/// 右下角的武器面板（2×2）：上排左肩 / 右肩，下排左手 / 右手。每格顯示武器名稱、彈數、一條細量條。
///
/// 資料每幀從 AttackManager 讀（跟 ShipHud 一樣用輪詢），文字只在顯示的內容變了才重寫，不會每幀產生字串。
/// 填滿比例和換彈判斷直接用 AttackManager.CalcAmmoBarFill / IsReloadingForUI，跟準星旁的彈藥弧一致。
///
/// 每格的狀態：
///   · 遠程（手、肩）：「24/30」；換彈中顯示 Reload Label（琥珀色），量條 = 換彈進度。
///   · 近戰：沒有彈匣，顯示 Ready Label；冷卻中顯示 Cooldown Label。量條 = 剩下的連段（barFill）。
///   · 沒裝武器：名稱顯示 Empty Name、彈數顯示 Empty Label，整格用 Canvas Group 調暗。
///
/// Attack Manager 留空 = 場上第一個 AttackManager。
/// </summary>
public class WeaponPanelHud : MonoBehaviour
{
    [System.Serializable]
    public class Slot
    {
        public AttackManager.WeaponSlot slot;
        [Tooltip("可留空。沒裝武器時調暗整格。")]
        public CanvasGroup group;
        public TMP_Text nameText;
        public TMP_Text countText;
        [Tooltip("可留空。")]
        public HudBarGraphic bar;

        // 上次顯示的內容（變了才重寫）
        [System.NonSerialized] public int shownState = -1;
        [System.NonSerialized] public int shownA = int.MinValue;
        [System.NonSerialized] public int shownB = int.MinValue;
        [System.NonSerialized] public string shownName;
    }

    [SerializeField] private AttackManager attackManager;
    [SerializeField] private Slot[] slots = new Slot[0];

    [Header("Labels")]
    [SerializeField] private string reloadLabel = "RELOAD";
    [SerializeField] private string readyLabel = "READY";
    [SerializeField] private string cooldownLabel = "COOLDOWN";
    [SerializeField] private string emptyLabel = "EMPTY";
    [SerializeField] private string emptyName = "—";
    [Tooltip("彈數的格式。{0} = 剩餘、{1} = 彈匣容量。")]
    [SerializeField] private string countFormat = "{0}<alpha=#80>/{1}";

    [Header("Colors")]
    [SerializeField] private Color normalColor = new Color32(0x5F, 0xE3, 0xFF, 0xFF);
    [SerializeField] private Color reloadColor = new Color32(0xFF, 0xB5, 0x47, 0xFF);
    [SerializeField] private Color countColor = Color.white;
    [Tooltip("沒裝武器時整格的透明度。")]
    [Range(0f, 1f)] [SerializeField] private float emptyAlpha = 0.35f;

    private const int StateEmpty = 0, StateAmmo = 1, StateReload = 2, StateReady = 3, StateCooldown = 4;

    private void OnEnable()
    {
        // 重新啟用時全部重寫一次
        foreach (var s in slots)
        {
            if (s == null) continue;
            s.shownState = -1;
            s.shownName = null;
        }
    }

    private void LateUpdate()
    {
        if (attackManager == null)
        {
            attackManager = FindFirstObjectByType<AttackManager>();
            if (attackManager == null) return;
        }

        foreach (var s in slots)
            if (s != null) Refresh(s);
    }

    private void Refresh(Slot s)
    {
        Weapon w = attackManager.GetSlotWeapon(s.slot);
        string name = attackManager.GetSlotDisplayName(s.slot);
        bool empty = w == null || name == null;
        bool melee = !empty && !w.isShoulder && w.kind == HandWeaponKind.Melee;
        bool reloading = !empty && AttackManager.IsReloadingForUI(w);

        int state, a = 0, b = 0;
        if (empty) state = StateEmpty;
        else if (melee) state = reloading ? StateCooldown : StateReady;
        else if (reloading) state = StateReload;
        else
        {
            state = StateAmmo;
            a = w.rangeRuntime.bulletsLeft;
            b = w.range.magazineSize;
        }

        // 名稱
        if (s.nameText != null && (s.shownState < 0 || !ReferenceEquals(name, s.shownName)))
        {
            s.shownName = name;
            s.nameText.text = empty ? emptyName : name;
        }

        // 彈數 / 狀態文字
        if (s.countText != null && (state != s.shownState || a != s.shownA || b != s.shownB))
        {
            switch (state)
            {
                case StateAmmo: s.countText.SetText(countFormat, a, b); break;
                case StateReload: s.countText.SetText(reloadLabel); break;
                case StateReady: s.countText.SetText(readyLabel); break;
                case StateCooldown: s.countText.SetText(cooldownLabel); break;
                default: s.countText.SetText(emptyLabel); break;
            }
            bool warn = state == StateReload || state == StateCooldown;
            s.countText.color = warn ? reloadColor : countColor;
        }

        if (state != s.shownState)
        {
            if (s.group != null) s.group.alpha = state == StateEmpty ? emptyAlpha : 1f;
            if (s.bar != null) s.bar.color = (state == StateReload || state == StateCooldown) ? reloadColor : normalColor;
        }

        if (s.bar != null) s.bar.fillAmount = empty ? 0f : AttackManager.CalcAmmoBarFill(w);

        s.shownState = state;
        s.shownA = a;
        s.shownB = b;
    }
}
