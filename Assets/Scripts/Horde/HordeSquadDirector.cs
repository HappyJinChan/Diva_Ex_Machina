using System.Collections.Generic;
using System.Reflection;
using DEM.Horde;
using UnityEngine;

/// <summary>
/// 遠距雜兵（ECS）的隊伍大腦。每隊（預設 10 隻，EnemySpawner 自己設）共用一份目標清單，
/// 規則跟 ModularEntityBrain + EnemySensor 一樣，數字直接從原本的敵人 prefab 讀：
///
///   偵測：以隊伍中心為圓心、原本感測器的半徑做 OverlapSphere。目標「剛進入」範圍才 AddTarget
///         （跟 EnemySensor 一樣，留在範圍裡不會一直把優先度補滿）。視角錐不做 —— 遠處的隊伍沒有明確的面向。
///   清單：AddTarget 去重、取較高優先度；超過一個目標時照 targetPreferences 衰減，歸零就移除；
///         目標離隊伍中心在 priorityRetentionRadius 內不衰減。挑優先度最高的。
///   船：EnemySpawner 勾了 setShipAsTarget 的，隊伍一成立就加船的 Core（優先度 30、不衰減，跟 EnemySpawner 一樣）。
///   被打：AddThreat（第四階段接上），公式跟 ModularEntityBrain.OnDamaged 一樣，整隊一起轉向攻擊者。
///
/// 結果寫進 HordeBridge.SquadGoals：跟玩家 / 跟船（用對應的移動視窗 flow field）、固定點（直線）、原地。
/// 目標是 Core 或船上的東西時，地面隊伍改成登船：沿船體輪廓（ShipHullOutline）繞到最近登船口的接近點，
/// 再走向登船口；走到登船口附近的隊員切換成船上模式，照船上的分層 flow field（HordeShipFlowSource）走向 Core。
/// Falcon 照舊飛向 Core（在船上方以甲板當地面）。
///
/// 升級 / 降級（第三階段）：
///   升級：HordePromoteSystem 把離玩家 farRange 內的隊員刪掉，這裡生回原本的 GameObject，
///         套上血量、速度，把整隊的目標清單抄進牠自己的 Brain（之後獨立判斷），交給原本的 EnemySpawner 計數。
///         GameObject 敵人（GameManager 裡全部，含 Direwolf）到 maxGameObjects 就不再升級，ECS 版照常靠近。
///   降級：勾了遠距生成的 EnemySpawner 生出來的 Hound / Falcon（含升級來的）離玩家超過 demoteRange，
///         記下血量、把牠 Brain 的目標併進隊伍，改成 ECS（在船上的直接生成船上模式），GameObject 回物件池。
///   船那邊不升級：船上可以有幾百隻 ECS 雜兵，GameObject（上限 maxGameObjects）只用在玩家身邊。
/// 這個元件放在 Assembly-CSharp（Assets/Scripts），因為要用到遊戲本身的型別；ECS 那邊只透過 HordeBridge 溝通。
/// </summary>
[DefaultExecutionOrder(-50)]
public class HordeSquadDirector : MonoBehaviour
{
    public static HordeSquadDirector Instance { get; private set; }

    [Tooltip("原本的敵人 prefab ↔ 遠距形態對照表（跟 SubScene 裡 HordeWorldAuthoring 用同一份）。")]
    [SerializeField] private HordeTypeTable typeTable;

    [Tooltip("離玩家超過這個距離（公尺），EnemySpawner 才改生遠距形態；遠距形態走到玩家這個距離內就升級成 GameObject。")]
    [SerializeField, Min(0f)] private float farRange = 150f;

    [Tooltip("離玩家超過這個距離（公尺），GameObject 敵人降級回遠距形態。要比 farRange 大，中間的差距避免來回轉換。")]
    [SerializeField, Min(0f)] private float demoteRange = 200f;

    [Tooltip("場上 GameObject 敵人（GameManager 裡全部，含 Direwolf）到這個數量就不再升級。")]
    [SerializeField, Min(0)] private int maxGameObjects = 60;

    [Tooltip("每幀最多升級幾隻（從物件池生 GameObject 有成本，分散到好幾幀）。")]
    [SerializeField, Min(1)] private int promotesPerFrame = 4;

    [Tooltip("升級成 GameObject 之後至少維持這麼久（秒）才能降級。在 150～200 m 之間繞的單位沒有這個會一直來回轉換。")]
    [SerializeField, Min(0f)] private float minGameObjectTime = 10f;

    [Tooltip("多久檢查一次要不要降級（秒）。")]
    [SerializeField, Min(0.05f)] private float demoteInterval = 0.5f;

    [Tooltip("每隊多久想一次（偵測、衰減、挑目標）。")]
    [SerializeField, Min(0.02f)] private float thinkInterval = 0.25f;

    [Header("Flow field 視窗")]
    [SerializeField] private HordeFlowWindow playerWindow;
    [SerializeField] private HordeFlowWindow shipWindow;

    [Tooltip("留空會找 tag = Player 的物件。")]
    [SerializeField] private Transform player;

    [Tooltip("船上的分層 flow field。留空會找場景裡的；它的船、分身船、Core、登船口沒指定的話，開場從 LandshipNavigation 補上。")]
    [SerializeField] private HordeShipFlowSource shipFlow;

    [Tooltip("登船隊伍（隊伍中心）離接近點這個距離（公尺）內，就改走向登船口。接近點跟著船在動，太小會一直差一點點走不到。")]
    [SerializeField, Min(1f)] private float approachReached = 20f;

    private const float ShipTargetPriority = 30f;          // 跟 EnemySpawner 一樣
    private const float ShipTargetDecayMultiplier = 0f;
    private const float DissolveGrace = 2f;                // 最後一次生成後至少等這麼久才解散（ECS 統計晚一幀）

    // ── 每種敵人從原本 prefab 讀出來的數字 ──
    private class TypeInfo
    {
        public int typeId;
        public string name;
        public GameObject source;      // 原本的敵人 prefab
        public float maxHealth, spawnHealth;
        public float speed;
        public float hoverHeight;      // > 0 = 飛行
        public float maxBank, bankPerDegPerSec;
        public float sensorRange;
        public LayerMask sensorLayers;
        public QueryTriggerInteraction sensorTriggers;
        public readonly List<EnemySensor.TagRule> rules = new List<EnemySensor.TagRule>();
        public readonly Dictionary<TargetType, float> decayByType = new Dictionary<TargetType, float>();
        public float retentionRadius;
        public bool damageThreat;
        public float maxThreatPriority, damagePercentPerPriority, threatDecay;
        public GameObject deathEffect;  // 死亡特效（ModularEntityStats.deathEffect）
        public float deathEffectLifetime;
        public LayerMask deathExplosionLayers;
    }

    private class Squad
    {
        public int id;
        public EnemySpawner spawner;
        public TypeInfo type;
        public int requested;
        public int size;
        public bool shipTarget;
        public float lastSpawnTime;
        public float thinkTimer;
        public float lastThinkTime;
        public Transform current;                                  // 目前挑中的目標
        public int boardDock = -1;                                 // 已經走到接近點、正在走向的登船口（-1 = 還沒）
        public readonly List<Target> targets = new List<Target>();
        public readonly HashSet<Transform> inRange = new HashSet<Transform>();
        public readonly HashSet<Transform> scratch = new HashSet<Transform>();
    }

    // 勾了遠距生成的 EnemySpawner 生出來的 GameObject（降級候選）
    private class Tracked
    {
        public GameObject go;
        public ModularEntityStats stats;
        public ShipPassenger passenger;
        public int serial;
        public EnemySpawner spawner;
        public TypeInfo type;
        public int squadSize;
        public bool shipTarget;
        public float since;            // 開始追蹤（生成或升級）的時間
    }
    private readonly List<Tracked> _tracked = new List<Tracked>();
    private float _demoteTimer;
    private float _coreDamageTimer;
    private readonly TypeInfo[] _typeById = new TypeInfo[HordeBridge.MaxTypes];
    private static readonly Collider[] s_ExplosionHits = new Collider[128];
    private readonly List<ModularEntityStats> _victims = new List<ModularEntityStats>();
    private Transform _slotKey;   // 上次回報 ECS 名額給 GameManager 的目標（Core）
    private const float CoreDamageInterval = 0.25f;

    private readonly Dictionary<GameObject, TypeInfo> _types = new Dictionary<GameObject, TypeInfo>();
    private readonly List<Squad> _squads = new List<Squad>();
    private readonly Squad[] _byId = new Squad[HordeBridge.MaxSquads];
    private readonly Stack<int> _freeIds = new Stack<int>();
    private static readonly Collider[] s_Hits = new Collider[64];

    public int SquadCount => _squads.Count;
    public int TrackedCount => _tracked.Count;
    public int Promoted { get; private set; }
    public int Demoted { get; private set; }
    public int AliveTotal { get; private set; }

    // ═══════════════════════ 生命週期 ═══════════════════════

    private void Awake()
    {
        if (Instance != null && Instance != this) { Debug.LogWarning("[Horde] 場景裡有兩個 HordeSquadDirector", this); return; }
        Instance = this;
        for (int i = HordeBridge.MaxSquads - 1; i >= 0; i--) _freeIds.Push(i);
        if (typeTable != null)
            for (int i = 0; i < typeTable.entries.Length; i++)
            {
                HordeTypeTable.Entry e = typeTable.entries[i];
                if (e?.source == null || e.horde == null) continue;
                _types[e.source] = ReadType(e.source, i);
                if (i < _typeById.Length) _typeById[i] = _types[e.source];
                ReadAttack(e.source, i);
            }
    }

    private void Start()
    {
        if (player == null)
        {
            GameObject p = GameObject.FindWithTag("Player");
            if (p != null) player = p.transform;
        }
        if (playerWindow != null && playerWindow.follow == null) playerWindow.follow = player;
        if (shipWindow != null && shipWindow.follow == null && LandshipNavigation.Instance != null)
            shipWindow.follow = LandshipNavigation.Instance.core;
        FillShipFlow();
    }

    /// <summary>HordeShipFlowSource 沒指定的參照從 LandshipNavigation 補上（DEM.Horde 不能引用遊戲本身的型別）。烘焙前也可以在編輯器呼叫。</summary>
    [ContextMenu("Fill Ship Flow References")]
    private void FillShipFlow()
    {
        if (shipFlow == null) shipFlow = FindAnyObjectByType<HordeShipFlowSource>();
        LandshipNavigation nav = LandshipNavigation.Instance != null ? LandshipNavigation.Instance : FindAnyObjectByType<LandshipNavigation>();
        if (shipFlow == null || nav == null) return;
        if (shipFlow.shipRoot == null) shipFlow.shipRoot = nav.realShip != null ? nav.realShip : nav.transform;
        if (shipFlow.ghostRoot == null) shipFlow.ghostRoot = nav.ghostShip;
        if (shipFlow.core == null) shipFlow.core = nav.core;
        if (shipFlow.docks == null || shipFlow.docks.Length == 0) shipFlow.docks = nav.dockingPoints;
        WriteBoardPoints(nav);
    }

    /// <summary>
    /// 上船點（船本地座標）：每個登船口的坡道腳 + 登船口本身，坡道頂都是登船口。
    /// 登船口的坡道（DockingPoint 的碰撞體）從接近點那側的地面直線升到登船口；
    /// 船上 NavMesh 只鋪到坡道上半段，所以雜兵在坡道腳就切換成船上模式、沿直線爬上去，
    /// 不然會沿地面走到登船口、從坡道底下穿過去。
    /// </summary>
    private static void WriteBoardPoints(LandshipNavigation nav)
    {
        Transform ship = nav.realShip != null ? nav.realShip : nav.transform;
        ShipHullOutline hull = ShipHullOutline.Instance != null ? ShipHullOutline.Instance : FindAnyObjectByType<ShipHullOutline>();
        int k = 0;
        if (nav.dockingPoints != null)
            for (int i = 0; i < nav.dockingPoints.Length && k + 1 < HordeBridge.MaxBoardPoints; i++)
            {
                Transform d = nav.dockingPoints[i];
                if (d == null) continue;
                Vector3 top = ship.InverseTransformPoint(d.position);
                Transform a = hull != null ? hull.GetApproach(i) : null;
                if (a != null && RampFoot(ship, d, ship.InverseTransformPoint(a.position), top, out Vector3 foot))
                {
                    HordeBridge.ShipBoardPoints[k] = foot;
                    HordeBridge.ShipBoardTops[k++] = top;
                }
                HordeBridge.ShipBoardPoints[k] = top;
                HordeBridge.ShipBoardTops[k++] = top;
            }
        HordeBridge.ShipBoardCount = k;
    }

    /// <summary>從接近點往登船口每 1 m 往下打射線（只打登船口的碰撞體），第一個打到的點往回退 1 m 就是坡道腳（船本地座標，高度 0）。</summary>
    private static bool RampFoot(Transform ship, Transform dock, Vector3 approachLocal, Vector3 dockLocal, out Vector3 foot)
    {
        foot = default;
        Collider col = dock.GetComponentInParent<Collider>();
        if (col == null) return false;
        Vector3 from = new Vector3(approachLocal.x, 0f, approachLocal.z), to = new Vector3(dockLocal.x, 0f, dockLocal.z);
        float len = Vector3.Distance(from, to);
        if (len < 1f) return false;
        for (float t = 0f; t <= len; t += 1f)
        {
            Vector3 l = Vector3.Lerp(from, to, t / len);
            Vector3 w = ship.TransformPoint(l + Vector3.up * 80f);
            if (col.Raycast(new Ray(w, -ship.up), out _, 160f))
            {
                foot = Vector3.Lerp(from, to, Mathf.Max(0f, t - 1f) / len);
                return true;
            }
        }
        return false;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (_slotKey != null && GameManager.Instance != null) GameManager.Instance.SetExternalAttackers(_slotKey, 0);
        HordeBridge.CoreActive = false;
    }

    private void Update()
    {
        ApplyPromotions();
        WritePromoteBudget();
        UpdateCoreAttack();
        ProcessDeaths();
        _demoteTimer -= Time.deltaTime;
        if (_demoteTimer <= 0f)
        {
            _demoteTimer = demoteInterval;
            CheckDemotions();
        }

        float now = Time.time;
        float dt = Time.deltaTime;
        int alive = 0;

        for (int i = _squads.Count - 1; i >= 0; i--)
        {
            Squad s = _squads[i];
            int count = AliveCount(s);
            alive += count;

            if (count == 0 && now - s.lastSpawnTime > DissolveGrace)
            {
                Dissolve(s);
                _squads.RemoveAt(i);
                continue;
            }

            s.thinkTimer -= dt;
            if (s.thinkTimer <= 0f)
            {
                s.thinkTimer += thinkInterval;
                Think(s, now);
            }
            WriteGoal(s);   // 玩家和船一直在動，位置每幀更新
        }
        AliveTotal = alive;
    }

    // ═══════════════════════ 給 EnemySpawner 用 ═══════════════════════

    /// <summary>
    /// 這隻要不要改生遠距形態：prefab 在對照表裡、而且生成點離玩家和船都超過 farRange。
    /// 是的話排進 ECS 的生成要求並回傳 true；否則回傳 false，由 EnemySpawner 照舊生 GameObject。
    /// </summary>
    public bool TrySpawnFar(EnemySpawner spawner, GameObject prefab, Vector3 position, Quaternion rotation,
                            int squadSize, bool shipTarget)
    {
        if (prefab == null || !_types.TryGetValue(prefab, out TypeInfo type)) return false;
        if (IsNear(position)) return false;
        return SpawnIntoSquad(spawner, type, position, rotation.eulerAngles.y, squadSize, shipTarget,
                              type.spawnHealth, type.maxHealth, null) != null;
    }

    /// <summary>排一隻 ECS 生成要求，編進這個生成器、這種敵人有空位的隊伍（沒有就開新隊）。回傳隊伍，隊伍數滿了回傳 null。</summary>
    private Squad SpawnIntoSquad(EnemySpawner spawner, TypeInfo type, Vector3 position, float yaw, int squadSize,
                                 bool shipTarget, float health, float maxHealth, Vector3? exactPosition, bool onShip = false)
    {
        Squad squad = FindOpenSquad(spawner, type, Mathf.Max(1, squadSize));
        if (squad == null)
        {
            if (_freeIds.Count == 0) return null;   // 隊伍數滿了（2048 隊）
            squad = new Squad { id = _freeIds.Pop(), spawner = spawner, type = type, size = Mathf.Max(1, squadSize), shipTarget = shipTarget };
            squad.thinkTimer = Random.Range(0f, thinkInterval);   // 錯開，不要所有隊伍同一幀想
            squad.lastThinkTime = Time.time;
            _byId[squad.id] = squad;
            _squads.Add(squad);
            HordeBridge.SquadSpawned[squad.id] = 0;
            HordeBridge.SquadGoals[squad.id] = Vector4.zero;
            if (shipTarget && LandshipNavigation.Instance != null && LandshipNavigation.Instance.core != null)
                AddTarget(squad, LandshipNavigation.Instance.core, TargetType.Core, ShipTargetPriority, ShipTargetDecayMultiplier);
        }

        squad.requested++;
        squad.lastSpawnTime = Time.time;
        HordeBridge.SpawnRequests.Add(new HordeBridge.SpawnRequest
        {
            TypeId = type.typeId,
            SquadId = squad.id,
            Position = exactPosition ?? position + Vector3.up * type.hoverHeight,
            Yaw = yaw,
            MaxSpeed = type.speed,
            HoverHeight = type.hoverHeight,
            MaxBank = type.maxBank,
            BankPerDegPerSec = type.bankPerDegPerSec,
            Health = health,
            MaxHealth = maxHealth,
            OnShip = onShip,
        });
        // 新隊伍第一次想之前就先有目標（例如船）
        if (squad.requested == 1) { Think(squad, Time.time); WriteGoal(squad); }
        return squad;
    }

    /// <summary>EnemySpawner 在近處生了 GameObject（勾了遠距生成時）就登記，之後走遠了可以降級。</summary>
    public void Track(EnemySpawner spawner, GameObject prefab, GameObject instance, int squadSize, bool shipTarget)
    {
        if (instance == null || prefab == null || !_types.TryGetValue(prefab, out TypeInfo type)) return;
        AddTracked(spawner, type, instance, squadSize, shipTarget);
    }

    private void AddTracked(EnemySpawner spawner, TypeInfo type, GameObject instance, int squadSize, bool shipTarget)
    {
        ModularEntityStats stats = instance.GetComponent<ModularEntityStats>();
        _tracked.Add(new Tracked
        {
            go = instance, stats = stats, passenger = instance.GetComponent<ShipPassenger>(), serial = stats != null ? stats.SpawnSerial : 0,
            spawner = spawner, type = type, squadSize = squadSize, shipTarget = shipTarget, since = Time.time,
        });
    }

    // ═══════════════════════ 升級 / 降級 ═══════════════════════

    private void WritePromoteBudget()
    {
        // 只在玩家身邊升級（船那邊的 ECS 雜兵自己上船、在甲板上打）
        Vector4[] pts = HordeBridge.PromotePoints;
        System.Array.Clear(pts, 0, pts.Length);
        pts[0] = player != null && player.gameObject.activeInHierarchy ? (Vector4)player.position + new Vector4(0, 0, 0, 1) : Vector4.zero;
        HordeBridge.PromoteRange = farRange;

        int goCount = GameManager.Instance != null ? GameManager.Instance.GetEnemies().Count : 0;
        HordeBridge.PromoteBudget = _squads.Count == 0 ? 0 : Mathf.Clamp(maxGameObjects - goCount, 0, promotesPerFrame);
    }

    /// <summary>HordePromoteSystem 刪掉的實體換成 GameObject。</summary>
    private void ApplyPromotions()
    {
        List<HordeBridge.PromoteResult> results = HordeBridge.PromoteResults;
        for (int i = 0; i < results.Count; i++)
        {
            HordeBridge.PromoteResult r = results[i];
            Squad squad = (uint)r.SquadId < (uint)_byId.Length ? _byId[r.SquadId] : null;
            if (squad == null) { HordeTargetProxies.Handover(r.Entity, null); continue; }   // 隊伍已經解散（不該發生：實體還在，隊伍就還在）
            TypeInfo type = squad.type;

            // 根物件不能轉：原本的 Brain 把世界座標方向傳給 HorizontalMovement，它又會用 entityOrientation（跟著根物件）轉一次，
            // 根物件有旋轉，移動方向就整個偏掉（EnemySpawner 生的都是無旋轉）。朝向只套在模型上。
            GameObject go = PrefabPool.Spawn(type.source, r.Position, Quaternion.identity);
            if (go == null) { HordeTargetProxies.Handover(r.Entity, null); continue; }
            Transform mesh = MeshOf(go);
            if (mesh != null) mesh.rotation = Quaternion.Euler(0f, r.Yaw, 0f);
            if (GameManager.Instance != null) GameManager.Instance.AddEnemy(go);

            ModularEntityStats stats = go.GetComponent<ModularEntityStats>();
            if (stats != null && r.MaxHealth > 0f)
                stats.health = Mathf.Clamp(r.Health / r.MaxHealth * stats.maxHealth, 1f, stats.maxHealth);

            Rigidbody rb = go.GetComponent<Rigidbody>();
            if (rb != null && !rb.isKinematic) rb.linearVelocity = r.Velocity;

            // 整隊的目標清單抄進牠自己的 Brain（優先度、衰減照抄），之後由牠自己判斷
            ModularEntityBrain brain = go.GetComponentInChildren<ModularEntityBrain>();
            if (brain != null)
                for (int t = 0; t < squad.targets.Count; t++)
                {
                    Target e = squad.targets[t];
                    if (e?.targetTransform == null || !e.targetTransform.gameObject.activeInHierarchy) continue;
                    brain.AddTarget(e.targetTransform, e.type, e.targetPriority, e.priorityDecreaseMultiplier);
                }

            if (squad.spawner != null) squad.spawner.Adopt(go);
            AddTracked(squad.spawner, type, go, squad.size, squad.shipTarget);
            HordeTargetProxies.Handover(r.Entity, go.transform);   // 鎖著牠的代理的，換成鎖這個 GameObject
            Promoted++;
        }
        results.Clear();
    }

    /// <summary>離玩家和船都超過 demoteRange（水平距離）的 GameObject 改回 ECS。</summary>
    private void CheckDemotions()
    {
        if (player == null || !player.gameObject.activeInHierarchy) return;
        float now = Time.time;

        for (int i = _tracked.Count - 1; i >= 0; i--)
        {
            Tracked t = _tracked[i];
            bool alive = t.go != null && t.go.activeInHierarchy &&
                         (t.stats == null || (t.stats.SpawnSerial == t.serial && !t.stats.IsDead));
            if (!alive) { _tracked.RemoveAt(i); continue; }

            if (now - t.since < minGameObjectTime) continue;
            Vector3 pos = t.go.transform.position;
            if (NearPlayer(pos, demoteRange)) continue;
            if (HeldByPlayer(t.go.transform)) continue;   // 玩家鎖著的不降級（鎖定距離可能超過 demoteRange），放掉之後下一輪再降
            bool onShip = t.passenger != null && t.passenger.isOnShip && HordeBridge.ShipActive;

            float health = t.stats != null ? t.stats.health : t.type.spawnHealth;
            float max = t.stats != null ? t.stats.maxHealth : t.type.maxHealth;
            // 地面單位的 y 用現在的位置（steering 第一幀就會貼回地面）；飛行單位一樣，steering 會往懸停高度靠
            Transform mesh = MeshOf(t.go);   // 面向在模型上，根物件不轉
            float yaw = (mesh != null ? mesh : t.go.transform).eulerAngles.y;
            Squad squad = SpawnIntoSquad(t.spawner, t.type, pos, yaw, t.squadSize, t.shipTarget,
                                         health, max, pos, onShip && t.type.hoverHeight <= 0f);
            if (squad == null) continue;   // 隊伍數滿了，維持 GameObject

            // 牠 Brain 裡的目標併進隊伍（AddTarget 取較高優先度）
            ModularEntityBrain brain = t.go.GetComponentInChildren<ModularEntityBrain>();
            if (brain != null)
                foreach (Target e in brain.targets)
                    if (e?.targetTransform != null)
                        AddTarget(squad, e.targetTransform, e.type, e.targetPriority, e.priorityDecreaseMultiplier);

            if (GameManager.Instance != null) GameManager.Instance.RemoveEnemy(t.go);
            t.go.SetActive(false);   // 先停用（鎖著牠的東西會當成目標消失），隔一下才還給池子
            PrefabPool.Despawn(t.go, DemoteReuseDelay);
            _tracked.RemoveAt(i);
            Demoted++;
        }
    }

    /// <summary>玩家的鎖定 / 中鍵自動瞄準 / 迫擊砲鎖定清單正抓著這個目標。</summary>
    private static bool HeldByPlayer(Transform t)
    {
        PlayerAiming aiming = PlayerAiming.Instance;
        if (aiming != null && aiming.IsTargeting(t)) return true;
        SupplyManager supply = SupplyManager.Instance;
        if (supply != null)
        {
            IReadOnlyList<Transform> locks = supply.LockedTargets;
            for (int k = 0; k < locks.Count; k++)
                if (locks[k] == t) return true;
        }
        return false;
    }

    /// <summary>這個生成器生出來、還活著（含已排隊還沒生出來）的遠距雜兵數量。</summary>
    public int CountAlive(EnemySpawner spawner)
    {
        int n = 0;
        for (int i = 0; i < _squads.Count; i++)
            if (_squads[i].spawner == spawner) n += AliveCount(_squads[i]);
        return n;
    }

    /// <summary>
    /// 遠處的隊員被打（第四階段由遠距命中呼叫）。跟 ModularEntityBrain.OnDamaged 同一個公式，加在整隊的清單上。
    /// </summary>
    public void AddThreat(int squadId, GameObject attacker, float damage, float memberMaxHealth)
    {
        if ((uint)squadId >= (uint)_byId.Length || _byId[squadId] == null || attacker == null) return;
        Squad s = _byId[squadId];
        TypeInfo t = s.type;
        if (!t.damageThreat || damage <= 0f || memberMaxHealth <= 0f) return;
        if (attacker.GetComponentInParent<ModularEntityStats>() != null) return;   // 其他敵人造成的傷害不算

        float gain = (damage / memberMaxHealth * 100f) / Mathf.Max(0.01f, t.damagePercentPerPriority);
        Transform source = attacker.transform;
        for (int i = 0; i < s.targets.Count; i++)
        {
            Target e = s.targets[i];
            if (e == null || e.targetTransform != source) continue;
            if (e.targetPriority < t.maxThreatPriority) e.targetPriority = Mathf.Min(e.targetPriority + gain, t.maxThreatPriority);
            return;
        }
        TargetType type = attacker.CompareTag("Player") ? TargetType.Player : TargetType.Building;
        s.targets.Add(new Target(source, Mathf.Min(gain, t.maxThreatPriority), t.threatDecay) { type = type });
    }

    // ═══════════════════════ 隊伍大腦 ═══════════════════════

    private void Think(Squad s, float now)
    {
        float dt = Mathf.Max(0f, now - s.lastThinkTime);
        s.lastThinkTime = now;
        Vector4 stats = HordeBridge.SquadStats[s.id];
        bool hasCenter = stats.w > 0f;
        Vector3 center = new Vector3(stats.x, stats.y, stats.z);

        if (hasCenter) Sense(s, center);
        Decay(s, center, hasCenter, dt);

        // 挑優先度最高、還在場上的
        Target best = null;
        for (int i = 0; i < s.targets.Count; i++)
        {
            Target t = s.targets[i];
            if (t?.targetTransform == null || !t.targetTransform.gameObject.activeInHierarchy) continue;
            if (best == null || t.targetPriority > best.targetPriority) best = t;
        }
        s.current = best?.targetTransform;
    }

    /// <summary>以隊伍中心做一次 OverlapSphere，「剛進入」範圍的目標照 tag 規則加進清單。</summary>
    private void Sense(Squad s, Vector3 center)
    {
        TypeInfo t = s.type;
        if (t.sensorRange <= 0f) return;
        int n = Physics.OverlapSphereNonAlloc(center, t.sensorRange, s_Hits, t.sensorLayers, t.sensorTriggers);
        s.scratch.Clear();
        for (int i = 0; i < n; i++)
        {
            Collider c = s_Hits[i];
            if (c == null) continue;
            IDamageable d = c.GetComponentInParent<IDamageable>();
            Transform target = d is Component comp ? comp.transform : c.transform;
            if (!s.scratch.Add(target) || s.inRange.Contains(target)) continue;

            string tag = c.tag;
            for (int r = 0; r < t.rules.Count; r++)
            {
                EnemySensor.TagRule rule = t.rules[r];
                if (rule == null || rule.tag != tag) continue;
                AddTarget(s, target, rule.type, rule.priority, rule.priorityDecreaseMultiplier);
                break;
            }
        }
        // 下次只對新進來的反應
        s.inRange.Clear();
        foreach (Transform tr in s.scratch) s.inRange.Add(tr);
    }

    /// <summary>ModularEntityBrain.PriorityUpdate：清掉不在場上的；多於一個目標時衰減（近距離保留範圍內不衰減）。</summary>
    private static void Decay(Squad s, Vector3 center, bool hasCenter, float dt)
    {
        for (int i = s.targets.Count - 1; i >= 0; i--)
        {
            Target t = s.targets[i];
            if (t == null || t.targetTransform == null || !t.targetTransform.gameObject.activeInHierarchy) s.targets.RemoveAt(i);
        }
        if (s.targets.Count <= 1) return;

        float keepSqr = s.type.retentionRadius * s.type.retentionRadius;
        for (int i = s.targets.Count - 1; i >= 0; i--)
        {
            Target t = s.targets[i];
            if (keepSqr > 0f && hasCenter && (t.targetTransform.position - center).sqrMagnitude <= keepSqr) continue;
            float mult = s.type.decayByType.TryGetValue(t.type, out float m) ? m : 1f;
            t.targetPriority -= t.priorityDecreaseMultiplier * mult * dt;
            if (t.targetPriority <= 0f) s.targets.RemoveAt(i);
        }
    }

    /// <summary>ModularEntityBrain.AddTarget：已存在就更新類型、衰減速度，優先度取較高。</summary>
    private static void AddTarget(Squad s, Transform target, TargetType type, float priority, float decay)
    {
        if (target == null) return;
        for (int i = 0; i < s.targets.Count; i++)
        {
            Target e = s.targets[i];
            if (e == null || e.targetTransform != target) continue;
            e.type = type;
            e.priorityDecreaseMultiplier = decay;
            e.targetPriority = Mathf.Max(e.targetPriority, priority);
            return;
        }
        s.targets.Add(new Target(target, priority, decay) { type = type });
    }

    private void WriteGoal(Squad s)
    {
        Transform t = s.current;
        if (t == null || !t.gameObject.activeInHierarchy)
        {
            HordeBridge.SquadGoals[s.id] = new Vector4(0f, 0f, 0f, HordeBridge.GoalHold);
            return;
        }
        Vector3 p = t.position;
        int mode = HordeBridge.GoalPoint;
        Transform core = LandshipNavigation.Instance != null ? LandshipNavigation.Instance.core : null;
        bool isPlayer = player != null && (t == player || t.IsChildOf(player) || player.IsChildOf(t));
        if (isPlayer && !IsOnShip(t)) mode = HordeBridge.GoalPlayer;
        else if (core != null && (t == core || IsOnShip(t)))   // 玩家在船上也走這裡：先上船（不然會擠在船底下）
        {
            mode = HordeBridge.GoalShip;   // Falcon：直接飛向目標
            // 地面隊伍：繞船走到登船口，上船後照船上的 flow field 走（現在只有往 Core 的場）
            if (s.type.hoverHeight <= 0f && HordeBridge.ShipActive && BoardGoal(s, out Vector3 g)) { p = g; mode = HordeBridge.GoalBoard; }
        }
        HordeBridge.SquadGoals[s.id] = new Vector4(p.x, p.y, p.z, mode);
    }

    // ═══════════════════════ 工具 ═══════════════════════

    /// <summary>離玩家在 farRange 內（水平距離）。船那邊不算：船上的 ECS 雜兵自己上船。</summary>
    private bool IsNear(Vector3 p) => NearPlayer(p, farRange);

    private static Vector2 XZ(Vector3 v) => new Vector2(v.x, v.z);

    private static bool IsOnShip(Transform t)
    {
        ShipPassenger sp = t.GetComponentInParent<ShipPassenger>();
        return sp != null && sp.isOnShip;
    }

    private Vector2[] _hullPoly;
    private readonly List<int> _hullRoute = new List<int>();

    /// <summary>
    /// 登船隊伍這一刻要走向哪：離隊伍中心最近的登船口（照它的接近點算），
    /// 還沒到接近點 → 沿船體輪廓的最短路線上下一個轉角（往外推 outlineMargin），看得到接近點就直接走過去；
    /// 到了接近點（approachReached 內）→ 登船口（隊員在登船口附近切換成船上模式）。
    /// 跟 PathFinder.FindDockPathAroundHull 同一套輪廓和接近點。
    /// </summary>
    private bool BoardGoal(Squad s, out Vector3 goal)
    {
        goal = default;
        LandshipNavigation nav = LandshipNavigation.Instance;
        if (nav == null || nav.dockingPoints == null || nav.realShip == null) return false;
        ShipHullOutline hull = ShipHullOutline.Instance;
        Vector4 st = HordeBridge.SquadStats[s.id];
        Vector2 from = st.w > 0f ? new Vector2(st.x, st.z) : (s.spawner != null ? XZ(s.spawner.transform.position) : Vector2.zero);

        int best = -1;
        float bestD = float.MaxValue;
        Vector3 app = default;
        for (int i = 0; i < nav.dockingPoints.Length; i++)
        {
            Transform d = nav.dockingPoints[i];
            if (d == null) continue;
            Transform a = hull != null ? hull.GetApproach(i) : null;
            Vector3 ap = a != null ? a.position : d.position;
            float dd = (XZ(ap) - from).sqrMagnitude;
            if (dd < bestD) { bestD = dd; best = i; app = ap; }
        }
        if (best < 0) return false;

        // 已經到過接近點：一直走向那個登船口，直到離它比「接近點到登船口」還遠 40 m 才重來。
        // 接近點跟登船口可能差一百多公尺，只看「離接近點多近」的話，一往登船口走就離開範圍、目標跳回接近點，整隊來回晃
        if (s.boardDock >= 0 && s.boardDock < nav.dockingPoints.Length && nav.dockingPoints[s.boardDock] != null)
        {
            Transform ld = nav.dockingPoints[s.boardDock];
            Transform la0 = hull != null ? hull.GetApproach(s.boardDock) : null;
            float span = la0 != null ? Vector2.Distance(XZ(la0.position), XZ(ld.position)) : 0f;
            float lim = span + 40f;
            if ((XZ(ld.position) - from).sqrMagnitude <= lim * lim) { goal = ld.position; return true; }
            s.boardDock = -1;
        }

        Vector3 dock = nav.dockingPoints[best].position;
        if (bestD <= approachReached * approachReached) { s.boardDock = best; goal = dock; return true; }
        goal = app;
        if (hull == null || !hull.IsValid) return true;

        Transform ship = nav.realShip;
        int n = hull.FillLocalPolygon(ship, ref _hullPoly);
        Vector3 la = ship.InverseTransformPoint(new Vector3(from.x, 0f, from.y));
        Vector3 lg = ship.InverseTransformPoint(app);
        Vector2 a2 = new Vector2(la.x, la.z), g2 = new Vector2(lg.x, lg.z);
        // 隊伍中心已經在輪廓裡（大部分上船了）就直接走接近點
        if (ShipHullOutline.PointInPolygon(_hullPoly, n, a2)) return true;
        if (!ShipHullOutline.ShortestRoute(_hullPoly, n, a2, g2, _hullRoute) || _hullRoute.Count == 0) return true;

        Vector2 centroid = Vector2.zero;
        for (int i = 0; i < n; i++) centroid += _hullPoly[i];
        centroid /= n;
        float margin = hull.outlineMargin + 4f;
        for (int k = 0; k < _hullRoute.Count; k++)
        {
            Vector2 c = _hullPoly[_hullRoute[k]];
            c += (c - centroid).normalized * margin;
            if ((c - a2).sqrMagnitude < 15f * 15f) continue;   // 已經到這個轉角了，看下一個
            goal = ship.TransformPoint(new Vector3(c.x, 0f, c.y));
            return true;
        }
        return true;
    }

    private static readonly FieldInfo s_EntityMesh =
        typeof(ModularEntityMovement).GetField("entityMesh", BindingFlags.Instance | BindingFlags.NonPublic);

    /// <summary>ModularEntityMovement.entityMesh（會轉向的模型）。protected 欄位，用反射讀，不改原本的腳本。</summary>
    private static Transform MeshOf(GameObject go)
    {
        ModularEntityMovement mv = go.GetComponent<ModularEntityMovement>();
        return mv != null && s_EntityMesh != null ? s_EntityMesh.GetValue(mv) as Transform : null;
    }

    private bool NearPlayer(Vector3 pos, float range)
    {
        return player != null && player.gameObject.activeInHierarchy && (XZ(player.position) - XZ(pos)).sqrMagnitude <= range * range;
    }

    private Squad FindOpenSquad(EnemySpawner spawner, TypeInfo type, int size)
    {
        for (int i = 0; i < _squads.Count; i++)
        {
            Squad s = _squads[i];
            if (s.spawner == spawner && s.type == type && s.requested < size) return s;
        }
        return null;
    }

    private static int AliveCount(Squad s)
    {
        int pending = Mathf.Max(0, s.requested - HordeBridge.SquadSpawned[s.id]);
        return (int)HordeBridge.SquadStats[s.id].w + pending;
    }

    private void Dissolve(Squad s)
    {
        HordeBridge.SquadGoals[s.id] = Vector4.zero;
        HordeBridge.SquadSpawned[s.id] = 0;
        _byId[s.id] = null;
        _freeIds.Push(s.id);
    }

    /// <summary>玩家（HordeTargetProxies 用來在玩家周圍掛代理物件）。</summary>
    public Transform Player => player;

    /// <summary>降級的 GameObject 停用後隔多久才還給物件池（秒）。跟 ModularEntityStats.despawnReuseDelay 同一個理由：
    /// 還追著牠的追蹤飛彈、鎖定箭頭不會在同一瞬間跳到池子重新生成的另一隻身上。</summary>
    private const float DemoteReuseDelay = 0.5f;

    /// <summary>這個類型原本的敵人 prefab（HordeTargetProxy 照它複製碰撞體）。</summary>
    public GameObject TypeSource(int typeId)
    {
        return (uint)typeId < (uint)_typeById.Length && _typeById[typeId] != null ? _typeById[typeId].source : null;
    }

    /// <summary>
    /// ECS 雜兵死亡（HordeDamageSystem 發的事件），照 ModularEntityStats.Die：
    ///   死亡特效 —— 走 PrefabPool；在船上死亡的掛到船底下跟著船走（縮放反算回 prefab 的世界大小）。
    ///   死亡爆炸 —— ECS 雜兵之間 HordeDamageSystem 已經算了，這裡炸半徑內的 GameObject 敵人（ModularEntityStats）。
    /// </summary>
    private void ProcessDeaths()
    {
        List<HordeBridge.DeathEvent> events = HordeBridge.DeathEvents;
        if (events.Count == 0) return;
        LandshipNavigation nav = LandshipNavigation.Instance;
        Transform ship = nav != null ? nav.realShip : null;

        for (int k = 0; k < events.Count; k++)
        {
            HordeBridge.DeathEvent ev = events[k];
            TypeInfo t = (uint)ev.TypeId < (uint)_typeById.Length ? _typeById[ev.TypeId] : null;
            if (t == null) continue;
            SpawnDeathEffect(t, ev.Position, ev.OnShip ? ship : null);
            if (ev.ExplosionDamage > 0f && ev.ExplosionRadius > 0f)
                ExplodeOnGameObjects(t, ev.Position, ev.ExplosionDamage, ev.ExplosionRadius);
        }
        events.Clear();
    }

    private static void SpawnDeathEffect(TypeInfo t, Vector3 pos, Transform follow)
    {
        if (t.deathEffect == null) return;
        GameObject fx = PrefabPool.Spawn(t.deathEffect, pos, Quaternion.identity, follow);
        if (fx == null) return;
        if (follow != null)
        {
            Vector3 want = t.deathEffect.transform.localScale;
            Vector3 s = follow.lossyScale;
            fx.transform.localScale = new Vector3(
                Mathf.Approximately(s.x, 0f) ? want.x : want.x / s.x,
                Mathf.Approximately(s.y, 0f) ? want.y : want.y / s.y,
                Mathf.Approximately(s.z, 0f) ? want.z : want.z / s.z);
        }
        ExplosionEffect explosion = fx.GetComponent<ExplosionEffect>();
        if (explosion != null)
        {
            if (!explosion.DespawnWhenFinished) PrefabPool.Despawn(fx, explosion.GetDuration());
        }
        else PrefabPool.Despawn(fx, t.deathEffectLifetime);
    }

    private void ExplodeOnGameObjects(TypeInfo t, Vector3 center, float damage, float radius)
    {
        int mask = t.deathExplosionLayers.value != 0 ? t.deathExplosionLayers.value : LayerMask.GetMask("Enemy");
        int count = Physics.OverlapSphereNonAlloc(center, radius, s_ExplosionHits, mask, QueryTriggerInteraction.Collide);
        _victims.Clear();
        for (int i = 0; i < count; i++)
        {
            Collider col = s_ExplosionHits[i];
            if (col == null) continue;
            ModularEntityStats other = col.GetComponentInParent<ModularEntityStats>();
            if (other == null || other.IsDead || _victims.Contains(other)) continue;
            _victims.Add(other);
        }
        var info = new DamageInfo(0f, damage, 0f, 0f);
        for (int i = 0; i < _victims.Count; i++)
            if (_victims[i] != null && !_victims[i].IsDead) _victims[i].TakeDamage(info, gameObject);
    }

    /// <summary>
    /// ECS 雜兵攻擊 Core（HordeAttackSystem）：
    ///   名額 —— Core 的上限（GameManager.maxAttackersPerTarget）減掉 GameObject 持有的，就是 ECS 能拿的；
    ///           ECS 實際持有幾個回報給 GameManager，GameObject 搶名額時一起算。
    ///   傷害 —— 累積的命中每 0.25 秒對 CoreStats.TakeDamage 結算一次（照常吃防禦、觸發受擊回饋）。
    /// 沒有 GameManager 時不限名額（跟 ModularEntityBrain 一樣）。
    /// </summary>
    private void UpdateCoreAttack()
    {
        CoreStats core = CoreStats.Instance;
        bool on = core != null && !core.IsDead;
        Transform key = on ? core.transform : null;
        GameManager gm = GameManager.Instance;

        // Core 換了 / 沒了：舊的回報清掉
        if (_slotKey != null && _slotKey != key && gm != null) gm.SetExternalAttackers(_slotKey, 0);
        _slotKey = key;

        HordeBridge.CoreActive = on;
        if (!on)
        {
            HordeBridge.CoreSlotBudget = 0;
            HordeBridge.CoreDamage = Vector4.zero;
            return;
        }
        HordeBridge.CorePosition = key.position;

        if (gm != null)
        {
            // 先回報 ECS 上一幀持有的，再算 GameObject 持有幾個
            gm.SetExternalAttackers(key, HordeBridge.CoreHolders);
            int goHolders = gm.GetAttackerCount(key) - HordeBridge.CoreHolders;
            HordeBridge.CoreSlotBudget = Mathf.Max(0, gm.maxAttackersPerTarget - goHolders);
        }
        else HordeBridge.CoreSlotBudget = int.MaxValue;

        _coreDamageTimer -= Time.deltaTime;
        if (_coreDamageTimer > 0f) return;
        _coreDamageTimer = CoreDamageInterval;
        Vector4 d = HordeBridge.CoreDamage;
        HordeBridge.CoreDamage = Vector4.zero;
        if (d.x > 0f || d.y > 0f || d.z > 0f || d.w > 0f)
            core.TakeDamage(new DamageInfo(d.x, d.y, d.z, d.w), gameObject);
    }

    /// <summary>
    /// 攻擊數值（HordeBridge.AttackTypes）：
    ///   槍 —— 全部 TurretController 一次射擊的傷害加總；一次射擊 = roundsPerFire 個 round，每個 round bulletPerRound 發子彈。
    ///   近戰 —— ModularEntityMeleeManager 第一招啟用、有傷害的攻擊。
    ///   名額持有時間 —— ModularEntityBrain.attackSlotHoldSeconds。
    /// </summary>
    private static void ReadAttack(GameObject source, int typeId)
    {
        if ((uint)typeId >= (uint)HordeBridge.MaxTypes) { Debug.LogWarning($"[Horde] 類型 {typeId} 超過 {HordeBridge.MaxTypes}，不會攻擊"); return; }
        var a = new HordeBridge.AttackType { Valid = true };

        TurretController[] turrets = source.GetComponentsInChildren<TurretController>(true);
        if (turrets.Length > 0)
        {
            TurretController t0 = turrets[0];
            float per = Mathf.Max(1f, t0.bulletPerRound) * Mathf.Max(1f, t0.roundsPerFire);
            Vector4 sum = Vector4.zero;
            foreach (TurretController t in turrets)
                sum += new Vector4(t.physicalDamage, t.explosionDamage, t.energyDamage, t.coldDamage) * per;
            a.GunDamage = sum;
            a.GunMagazine = Mathf.Max(1, Mathf.CeilToInt(t0.magazineSize / Mathf.Max(1f, t0.roundsPerFire)));
            a.GunInterval = Mathf.Max(0.02f, t0.timeBetweenShooting + t0.timeBetweenShots * (Mathf.Max(1f, t0.roundsPerFire) - 1f));
            a.GunReload = Mathf.Max(0f, t0.reloadTime);
        }

        ModularEntityMeleeManager mm = source.GetComponentInChildren<ModularEntityMeleeManager>(true);
        if (mm != null)
        {
            EntityMeleeAttack[] attacks = Field<EntityMeleeAttack[]>(mm, "attacks", null);
            if (attacks != null)
                foreach (EntityMeleeAttack m in attacks)
                {
                    if (m == null || !m.enabled) continue;
                    Vector4 dmg = new Vector4(m.physicalDamage, m.explosionDamage, m.energyDamage, m.coldDamage);
                    if (dmg == Vector4.zero) continue;
                    a.MeleeDamage = dmg;
                    a.MeleeChance = Mathf.Clamp01(m.chance / 100f);
                    a.MeleeCooldown = m.cooldown;
                    break;
                }
            a.MeleeEval = Field(mm, "evaluationInterval", 0.5f);
            a.MeleeGlobalCooldown = Field(mm, "globalCooldown", 1f);
        }

        ModularEntityBrain brain = source.GetComponentInChildren<ModularEntityBrain>(true);
        a.SlotHold = brain != null ? brain.attackSlotHoldSeconds : 8f;
        HordeBridge.AttackTypes[typeId] = a;
    }

    /// <summary>從原本的敵人 prefab 讀出遠距形態要用的數字。私有欄位用反射讀，不改原本的腳本。</summary>
    private static TypeInfo ReadType(GameObject source, int typeId)
    {
        var t = new TypeInfo { typeId = typeId, name = source.name, source = source };

        ModularEntityStats stats = source.GetComponentInChildren<ModularEntityStats>(true);
        t.speed = stats != null ? stats.sprintSpeed : 6f;
        t.maxHealth = stats != null ? stats.maxHealth : 0f;
        t.spawnHealth = stats != null ? (stats.health > 0f ? stats.health : stats.maxHealth) : 0f;
        if (stats != null)
        {
            t.deathEffect = stats.deathEffect;
            t.deathEffectLifetime = stats.deathEffectLifetime;
            t.deathExplosionLayers = stats.deathExplosionLayers;
            if ((uint)typeId < (uint)HordeBridge.MaxTypes)
                HordeBridge.DeathTypes[typeId] = new HordeBridge.DeathType
                {
                    Valid = true,
                    Defense = new Vector4(stats.physicalDefense, stats.explosionDefense, stats.energyDefense, stats.coldDefense),
                    Explode = stats.deathExplosion,
                    ExplosionRatio = stats.deathExplosionHealthRatio,
                    ExplosionRadius = stats.deathExplosionRadius,
                    ChainDelay = stats.chainExplosionDelay,
                };
        }

        EnemySensor sensor = source.GetComponentInChildren<EnemySensor>(true);
        if (sensor != null)
        {
            t.sensorRange = Mathf.Max(sensor.UseProximity ? sensor.ProximityRadius : 0f, sensor.UseSight ? sensor.SightRange : 0f);
            t.sensorLayers = Field(sensor, "targetLayers", (LayerMask)0);
            t.sensorTriggers = Field(sensor, "triggerInteraction", QueryTriggerInteraction.Collide);
            List<EnemySensor.TagRule> rules = Field<List<EnemySensor.TagRule>>(sensor, "tagRules", null);
            if (rules != null) t.rules.AddRange(rules);
        }
        if (t.sensorLayers.value == 0) t.sensorLayers = LayerMask.GetMask("Player", "Defence Fortifications", "Obstacle");   // 跟 EnemySensor 的預設一樣

        ModularEntityBrain brain = source.GetComponentInChildren<ModularEntityBrain>(true);
        if (brain != null)
        {
            foreach (TargetPreference p in brain.targetPreferences)
                if (p != null) t.decayByType[p.targetType] = p.priorityDecreaseMultiplier;
            t.retentionRadius = Field(brain, "priorityRetentionRadius", 0f);
            t.damageThreat = brain.damageThreat;
            t.maxThreatPriority = brain.maxThreatPriority;
            t.damagePercentPerPriority = brain.damagePercentPerPriority;
            t.threatDecay = brain.threatPriorityDecreaseMultiplier;
        }

        FalconMovement fm = source.GetComponentInChildren<FalconMovement>(true);
        if (fm != null)
        {
            // 遠距形態都在趕路，用追擊高度
            FalconBrain fb = source.GetComponentInChildren<FalconBrain>(true);
            t.hoverHeight = fb != null ? Field(fb, "chaseHeight", 10f) : 10f;
            t.maxBank = Field(fm, "maxBankAngle", 35f);
            t.bankPerDegPerSec = Field(fm, "bankPerDegPerSec", 0.5f);
        }
        return t;
    }

    private static T Field<T>(object obj, string name, T fallback)
    {
        for (System.Type ty = obj.GetType(); ty != null; ty = ty.BaseType)
        {
            FieldInfo f = ty.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            if (f != null && f.GetValue(obj) is T v) return v;
        }
        Debug.LogWarning($"[Horde] 讀不到 {obj.GetType().Name}.{name}，用預設值 {fallback}");
        return fallback;
    }
}
