using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class UIManager : MonoBehaviour
{
    public static UIManager Instance { get; private set; }
    [SerializeField] private GameObject CombatCameraSet;
    [SerializeField] private GameObject BuildingCameraSet;
    [SerializeField] private GameObject CharacterEquipmentCameraSet;
    [SerializeField] private GameObject CharacterCraftingCameraSet;

    [SerializeField] private GameObject CombatUICanvas;
    [SerializeField] private GameObject CharacterEquipmentCanvas;
    [SerializeField] private GameObject CharacterCraftingCanvas;
    [SerializeField] private GameObject BuildingUICanvas;

    [SerializeField] private BuildSystem buildSystem; // Reference to the BuildSystem script
    public int currentCameraSet = 0; // 0: Combat, 1: Equipment, 2: Crafting
    [Header("Combat UI")]
    public TextMeshProUGUI speedText;
    public TextMeshProUGUI distanceText;
    public TextMeshProUGUI healthText;
    public RectTransform speedInfo;
    public RectTransform distanceInfo;
    public Color lockonColor;
    public Color normalColor;
    public Slider energyBar;
    public Slider healthBar; // 玩家血量條（把 AP Bar 拖進來）
    [Tooltip("可留空。AP 上限，顯示成「/ 1000」。")]
    public TextMeshProUGUI healthMaxText;
    [Tooltip("可留空。EN 數值，顯示成「412 / 1200」。")]
    public TextMeshProUGUI energyText;
    // 文字只在顯示的數字變了才重寫，不會每幀產生字串
    private int _shownHealthMax = int.MinValue;
    private int _shownEnergy = int.MinValue;
    private int _shownEnergyMax = int.MinValue;


    [Header("Ammo Bar")]
    // 彈藥弧：程式畫的圓弧（HudArcGraphic），線寬不會跟著鎖定範圍變粗
    public HudArcGraphic leftHandAmmoBar;
    public HudArcGraphic rightHandAmmoBar;
    public HudArcGraphic leftShoulderAmmoBar;
    public HudArcGraphic rightShoulderAmmoBar;
    public HudArcGraphic leftHandAmmoFrame;
    public HudArcGraphic rightHandAmmoFrame;
    public HudArcGraphic leftShoulderAmmoFrame;
    public HudArcGraphic rightShoulderAmmoFrame;
    public Color ammoNormalColor;
    public Color ammoReloadColor;
    [Tooltip("換彈時在 Ammo Reload Color 和這個顏色之間閃爍。")]
    public Color ammoReloadPulseColor = Color.red;
    public float ammoReloadFlashSpeed = 6f;
    // hand reload state
    private bool _leftReloading;
    private bool _rightReloading;
    // shoulder reload state
    private bool _leftShoulderReloading;
    private bool _rightShoulderReloading;
    // Start is called once before the first execution of Update after the MonoBehaviour is created
    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
    }
    private void Start()
    {
        if (energyBar != null)
        {
            energyBar.minValue = 0f;
            energyBar.wholeNumbers = false;
        }

        RefreshEnergyBar();
    }
    // Update is called once per frame
    void Update()
    {
        if (Input.GetKeyDown(KeyCode.Keypad1))
        {
            currentCameraSet = 0;
        }
        else if (Input.GetKeyDown(KeyCode.Keypad2))
        {
            currentCameraSet = 1;
        }
        else if (Input.GetKeyDown(KeyCode.Keypad3))
        {
            currentCameraSet = 2;
        }
        else if (Input.GetKeyDown(KeyCode.Keypad4))
        {
            currentCameraSet = 3;
        }
        switch (currentCameraSet)
        {
            case 0:
                CombatCameraSet.SetActive(true);
                BuildingCameraSet.SetActive(false);
                CharacterEquipmentCameraSet.SetActive(false);
                CharacterCraftingCameraSet.SetActive(false);
                CombatUICanvas.SetActive(true);
                CharacterEquipmentCanvas.SetActive(false);
                CharacterCraftingCanvas.SetActive(false);
                BuildingUICanvas.SetActive(false);
                buildSystem.enabled = false; // Disable BuildSystem in combat mode
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
                break;
            case 1:
                CombatCameraSet.SetActive(false);
                BuildingCameraSet.SetActive(false);
                CharacterEquipmentCameraSet.SetActive(true);
                CharacterCraftingCameraSet.SetActive(false);
                CombatUICanvas.SetActive(false);
                CharacterEquipmentCanvas.SetActive(true);
                CharacterCraftingCanvas.SetActive(false);
                BuildingUICanvas.SetActive(false);
                buildSystem.enabled = false; // Disable BuildSystem in equipment mode
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
                break;
            case 2:
                CombatCameraSet.SetActive(false);
                BuildingCameraSet.SetActive(false);
                CharacterEquipmentCameraSet.SetActive(false);
                CharacterCraftingCameraSet.SetActive(true);
                CombatUICanvas.SetActive(false);
                CharacterEquipmentCanvas.SetActive(true);
                CharacterCraftingCanvas.SetActive(true);
                BuildingUICanvas.SetActive(false);
                buildSystem.enabled = false; // Disable BuildSystem in crafting mode
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
                break;
            case 3:
                CombatCameraSet.SetActive(false);
                BuildingCameraSet.SetActive(true);
                CharacterEquipmentCameraSet.SetActive(false);
                CharacterCraftingCameraSet.SetActive(false);
                CombatUICanvas.SetActive(false);
                CharacterEquipmentCanvas.SetActive(false);
                CharacterCraftingCanvas.SetActive(false);
                BuildingUICanvas.SetActive(true);
                buildSystem.enabled = true; // Enable BuildSystem in building mode
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
                break;
        }
    }
    private void LateUpdate()
    {
        if (currentCameraSet != 0) return;

        RefreshEnergyBar();
        RefreshHealthBar();
        UpdateAmmoBarColors();
    }
    public void RefreshEnergyBar()
    {
        if (energyBar == null) return;

        var stats = PlayerStats.Instance;
        if (stats == null) return;

        float max = Mathf.Max(1f, stats.maxEnergy); // �קK maxEnergy = 0 �y�����X�z���A
        energyBar.maxValue = max;
        energyBar.value = Mathf.Clamp(stats.currentEnergy, 0f, max);

        if (energyText != null)
        {
            int cur = Mathf.RoundToInt(energyBar.value);
            int maxInt = Mathf.RoundToInt(max);
            if (cur != _shownEnergy || maxInt != _shownEnergyMax)
            {
                _shownEnergy = cur;
                _shownEnergyMax = maxInt;
                energyText.SetText("{0} / {1}", cur, maxInt);
            }
        }
    }
    public void RefreshHealthBar()
    {
        if (healthBar == null) return;

        var stats = PlayerStats.Instance;
        if (stats == null) return;

        float max = Mathf.Max(1f, stats.maxHealth); // 避免 maxHealth = 0 造成除零/異常
        healthBar.maxValue = max;
        healthBar.value = Mathf.Clamp(stats.currentHealth, 0f, max);
        if (healthText != null)
        {
            // 四捨五入（Mathf.RoundToInt 是銀行家捨入，.5 會跑到偶數，所以用 Floor + 0.5）；SetText 不會每幀產生字串
            healthText.SetText("{0}", Mathf.FloorToInt(stats.currentHealth + 0.5f));
        }
        if (healthMaxText != null)
        {
            int maxInt = Mathf.RoundToInt(max);
            if (maxInt != _shownHealthMax)
            {
                _shownHealthMax = maxInt;
                healthMaxText.SetText("/ {0}", maxInt);
            }
        }
    }
    public void SwitchToCombatUI()
    {
        currentCameraSet = 0;
    }
    public void SwitchToCharacterEquipmentUI()
    {
        currentCameraSet = 1;
    }
    public void SwitchToCharacterCraftingUI()
    {
        currentCameraSet = 2;
    }
    public void changeLeftHandAmmoBar(float fillAmount)
    {
        if (leftHandAmmoBar != null)
        {
            leftHandAmmoBar.fillAmount = Mathf.Clamp01(fillAmount);
        }
    }
    public void changeRightHandAmmoBar(float fillAmount)
    {
        if (rightHandAmmoBar != null)
        {
            rightHandAmmoBar.fillAmount = Mathf.Clamp01(fillAmount);
        }
    }
    public void changeLeftShoulderAmmoBar(float fillAmount)
    {
        if (leftShoulderAmmoBar != null)
            leftShoulderAmmoBar.fillAmount = Mathf.Clamp01(fillAmount);
    }

    public void changeRightShoulderAmmoBar(float fillAmount)
    {
        if (rightShoulderAmmoBar != null)
            rightShoulderAmmoBar.fillAmount = Mathf.Clamp01(fillAmount);
    }

    public void SetAmmoState(
    float leftHandFill, bool leftHandReloading,
    float rightHandFill, bool rightHandReloading,
    float leftShoulderFill, bool leftShoulderReloading,
    float rightShoulderFill, bool rightShoulderReloading)
    {
        _leftReloading = leftHandReloading;
        _rightReloading = rightHandReloading;
        _leftShoulderReloading = leftShoulderReloading;
        _rightShoulderReloading = rightShoulderReloading;

        changeLeftHandAmmoBar(leftHandFill);
        changeRightHandAmmoBar(rightHandFill);
        changeLeftShoulderAmmoBar(leftShoulderFill);
        changeRightShoulderAmmoBar(rightShoulderFill);

        UpdateAmmoBarColors();
    }

    public void SetAmmoNormalized(float leftFill, float rightFill)
    {
        changeLeftHandAmmoBar(leftFill);
        changeRightHandAmmoBar(rightFill);
    }

    private void UpdateAmmoBarColors()
    {
        float pulse = (Mathf.Sin(Time.unscaledTime * ammoReloadFlashSpeed * Mathf.PI * 2f) + 1f) * 0.5f; // 0..1

        if (leftHandAmmoBar != null)
            leftHandAmmoBar.color = _leftReloading ? Color.Lerp(ammoReloadColor, ammoReloadPulseColor, pulse) : ammoNormalColor;

        if (rightHandAmmoBar != null)
            rightHandAmmoBar.color = _rightReloading ? Color.Lerp(ammoReloadColor, ammoReloadPulseColor, pulse) : ammoNormalColor;

        // ✅ NEW: shoulder colors
        if (leftShoulderAmmoBar != null)
            leftShoulderAmmoBar.color = _leftShoulderReloading ? Color.Lerp(ammoReloadColor, ammoReloadPulseColor, pulse) : ammoNormalColor;

        if (rightShoulderAmmoBar != null)
            rightShoulderAmmoBar.color = _rightShoulderReloading ? Color.Lerp(ammoReloadColor, ammoReloadPulseColor, pulse) : ammoNormalColor;
    }
    public void SetAmmoBarSize(float lockOnRange)
    {

        float newSize = lockOnRange * 0.533f;
        float newSize2 = lockOnRange * 0.566f;
        leftHandAmmoFrame.rectTransform.sizeDelta = new Vector2(newSize, newSize);
        leftHandAmmoFrame.rectTransform.anchoredPosition = new Vector2(-(newSize / 2), -(newSize / 2));
        leftHandAmmoBar.rectTransform.sizeDelta = new Vector2(newSize, newSize);
        rightHandAmmoFrame.rectTransform.sizeDelta = new Vector2(newSize, newSize);
        rightHandAmmoFrame.rectTransform.anchoredPosition = new Vector2((newSize / 2), -(newSize / 2));
        rightHandAmmoBar.rectTransform.sizeDelta = new Vector2(newSize, newSize);
        leftShoulderAmmoFrame.rectTransform.sizeDelta = new Vector2(newSize2, newSize2);
        leftShoulderAmmoFrame.rectTransform.anchoredPosition = new Vector2(-(newSize2 / 2), -(newSize2 / 2));
        leftShoulderAmmoBar.rectTransform.sizeDelta = new Vector2(newSize2, newSize2);
        rightShoulderAmmoFrame.rectTransform.sizeDelta = new Vector2(newSize2, newSize2);
        rightShoulderAmmoFrame.rectTransform.anchoredPosition = new Vector2((newSize2 / 2), -(newSize2 / 2));
        rightShoulderAmmoBar.rectTransform.sizeDelta = new Vector2(newSize2, newSize2);
    }
}