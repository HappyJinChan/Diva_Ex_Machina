using UnityEngine;

namespace DEM.Horde
{
    /// <summary>
    /// GameObject 世界和 ECS 世界之間的交換站。
    ///
    /// GameObject 這邊（地形、NavMesh、玩家／目標、HUD）把資料寫進來，ECS 的 System 讀走。
    /// 這裡只放 managed 陣列，System 看到 Version 變了才複製成自己持有的 NativeArray ——
    /// 這樣 MonoBehaviour 被銷毀時（例如離開 Play），不會有 job 還在讀一塊已經釋放的記憶體。
    /// </summary>
    public static class HordeBridge
    {
        // ── 目標（原型裡是 HordeTargetMover，之後換成 Bradamant）──
        public static bool HasTarget;
        public static Vector3 TargetPosition;

        // ── 數量控制（HordeDebugHUD 寫，HordeSpawnSystem 讀）。-1 = 用 HordeConfig.InitialCount ──
        public static int DesiredCount = -1;

        // ── 測試用：要殺掉幾隻（HordeDebugHUD 的 K 鍵寫，HordeDeathSystem 讀完歸零）──
        public static int KillRequest;

        // ── 地形高度（HordeTerrainSource 寫）。已換算成世界高度，索引 = z * Res + x ──
        public static float[] Heights;
        public static int HeightRes;
        public static Vector2 HeightOrigin;
        public static Vector2 HeightSize;
        public static int HeightVersion;

        // ── 可走格子（HordeFlowFieldSource 寫）。索引 = y * Dims.x + x ──
        public static byte[] Walkable;
        public static Vector2 GridOrigin;
        public static float GridCellSize;
        public static Vector2Int GridDims;
        public static int GridVersion;

        // ═══════════ 接進遊戲（Test）用 ═══════════

        /// <summary>隊伍編號的上限（陣列大小）。1000 多隻、每隊 10 隻約 100 隊，留很多餘裕。</summary>
        public const int MaxSquads = 2048;

        /// <summary>生成要求（HordeSquadDirector 寫，HordeSpawnSystem 讀完清空）。</summary>
        public struct SpawnRequest
        {
            public int TypeId;          // HordeTypeTable.entries 的索引
            public int SquadId;
            public Vector3 Position;
            public float Yaw;           // 度
            public float MaxSpeed;      // 公尺/秒（原本 prefab 的 ModularEntityStats.sprintSpeed）
            public float HoverHeight;   // > 0 = 飛行單位
            public float MaxBank;
            public float BankPerDegPerSec;
            public float Health;        // 目前血量
            public float MaxHealth;
            public bool OnShip;         // GameObject 在船上降級：第一幀照位置找出甲板上的格子，接著在船上走
        }
        public static readonly System.Collections.Generic.List<SpawnRequest> SpawnRequests = new System.Collections.Generic.List<SpawnRequest>();

        /// <summary>
        /// 每隊要去哪（HordeSquadDirector 每幀寫）。xyz = 目標位置，w = 模式：
        /// 0 = 原地不動、1 = 跟玩家的 flow field、2 = 跟船的 flow field、3 = 直線走向固定點、
        /// 4 = 登船（直線走向固定點——繞船的轉角、接近點或登船口——走到登船口附近就切換成船上模式）。
        /// 已經在船上的單位不看目標位置，照船上的分層 flow field 走（原地不動除外）。
        /// </summary>
        public static readonly Vector4[] SquadGoals = new Vector4[MaxSquads];
        public const int GoalHold = 0, GoalPlayer = 1, GoalShip = 2, GoalPoint = 3, GoalBoard = 4;

        /// <summary>每隊目前的狀況（HordeSquadSystem 每幀寫）：xyz = 活著的隊員平均位置，w = 活著的數量。</summary>
        public static readonly Vector4[] SquadStats = new Vector4[MaxSquads];
        /// <summary>每隊 ECS 實際生成過的累計數量（HordeSpawnSystem 寫）。Director 用「要求數 - 這個」算還沒生出來的。</summary>
        public static readonly int[] SquadSpawned = new int[MaxSquads];

        /// <summary>移動視窗（HordeFlowWindow 寫）。0 = 玩家，1 = 船。</summary>
        public class FlowWindow
        {
            public byte[] Walkable;
            public float[] Heights;
            public Vector2 Origin;
            public float CellSize;
            public Vector2Int Dims;
            public int Version;              // 視窗重建完成就 +1
            public bool HasTarget;
            public Vector3 TargetPosition;   // 每幀更新
        }
        public static readonly FlowWindow[] Windows = { new FlowWindow(), new FlowWindow() };

        /// <summary>整張地圖的粗高度圖（HordeCoarseHeightSource 寫），視窗外貼地用。索引 = z * ResX + x。</summary>
        public static float[] CoarseHeights;
        public static Vector2Int CoarseRes;
        public static Vector2 CoarseOrigin;
        public static float CoarseCell;
        public static int CoarseVersion;

        // ── 船上的分層 flow field（HordeShipFlowSource 寫）──
        //
        // 在船的本地座標（真船 = 分身船，本地座標一樣）畫格子，每格可以疊好幾層（不同甲板）。
        // 節點 = 某一格的某一層；ShipColStart[格] ～ ShipColStart[格 + 1] 是這一格的節點。

        public static int[] ShipColStart;      // 長度 = 格數 + 1
        public static float[] ShipNodeHeight;  // 本地 y
        public static byte[] ShipNodeDir;      // 往目標的鄰格方向 0～7（HordeShipField.DirOffset），255 = 目標格或走不到
        public static int[] ShipNodeCost;      // 到目標的距離（直線 10、斜線 14），int.MaxValue = 走不到
        public static Vector2Int ShipDims;
        public static Vector2 ShipOrigin;      // 第 0 格的本地 xz（格子角落）
        public static float ShipCell;
        public static float ShipClimb;         // 相鄰格高度差在這以內才算連通（每格）
        public static int ShipVersion;         // 資料換了就 +1

        public const int MaxShipDocks = 16;
        public static readonly Vector3[] ShipDocksLocal = new Vector3[MaxShipDocks];
        public static int ShipDockCount;

        /// <summary>
        /// 上船點（船本地座標，HordeSquadDirector 開場寫）：各登船口的坡道腳 + 登船口本身。
        /// 地面雜兵走到任一點附近就切換成船上模式，沿直線爬到 ShipBoardTops（坡道頂 = 登船口）附近最低的甲板節點。
        /// 0 個的話用 ShipDocksLocal（烘焙檔裡的登船口，坡道頂就是自己）。
        /// </summary>
        public const int MaxBoardPoints = 32;
        public static readonly Vector3[] ShipBoardPoints = new Vector3[MaxBoardPoints];
        public static readonly Vector3[] ShipBoardTops = new Vector3[MaxBoardPoints];
        public static int ShipBoardCount;

        /// <summary>真船這一幀的位置和旋轉（HordeShipFlowSource 每幀寫）。</summary>
        public static bool ShipActive;
        public static Vector3 ShipPosition;
        public static Quaternion ShipRotation = Quaternion.identity;

        // ── 攻擊 Core（HordeSquadDirector 寫類型數值和名額、HordeAttackSystem 出手、Director 結算傷害）──

        /// <summary>一種敵人的攻擊數值（Director 開場從 prefab 讀：TurretController + ModularEntityMeleeManager + Brain）。索引 = TypeId。</summary>
        public struct AttackType
        {
            public bool Valid;
            public Vector4 GunDamage;        // 一次射擊（全部砲塔、全部 round）的傷害：物理 / 爆炸 / 能量 / 冷凍
            public int GunMagazine;          // 一個彈匣幾次射擊，0 = 沒有槍
            public float GunInterval;        // 射擊間隔（秒）
            public float GunReload;          // 換彈（秒）
            public Vector4 MeleeDamage;      // 0 = 沒有近戰
            public float MeleeChance;        // 0～1
            public float MeleeCooldown;      // 出招到下一次出招（秒）
            public float MeleeGlobalCooldown;// 收招後至少隔多久（秒）
            public float MeleeEval;          // 多久擲一次骰（秒）
            public float SlotHold;           // 名額持有上限（秒，ModularEntityBrain.attackSlotHoldSeconds；0 = 不限）
        }
        public const int MaxTypes = 64;
        public static readonly AttackType[] AttackTypes = new AttackType[MaxTypes];

        public static bool CoreActive;          // Core 在、還沒被打爆
        public static Vector3 CorePosition;
        /// <summary>ECS 雜兵這一幀最多能持有幾個 Core 的名額（= 上限 − GameObject 持有的）。</summary>
        public static int CoreSlotBudget;
        /// <summary>ECS 雜兵實際持有幾個（HordeAttackSystem 寫，Director 回報給 GameManager）。</summary>
        public static int CoreHolders;
        /// <summary>累積的傷害（物理 / 爆炸 / 能量 / 冷凍），Director 結算後清 0。</summary>
        public static Vector4 CoreDamage;

        // ── 被打（砲塔 / 玩家的子彈打到代理物件）、死亡、死亡爆炸 ──

        /// <summary>一種敵人的防禦與死亡數值（Director 開場從 prefab 的 ModularEntityStats 讀）。索引 = TypeId。</summary>
        public struct DeathType
        {
            public bool Valid;
            public Vector4 Defense;          // 物理 / 爆炸 / 能量 / 冷凍
            public bool Explode;             // deathExplosion
            public float ExplosionRatio;     // 爆炸傷害 = 最大血量 × 這個
            public float ExplosionRadius;
            public float ChainDelay;         // 被炸死的延遲幾秒才爆
        }
        public static readonly DeathType[] DeathTypes = new DeathType[MaxTypes];

        /// <summary>代理物件收到的傷害（已經套過防禦）。HordeDamageSystem 每幀結算後清空。</summary>
        public struct DamageRequest
        {
            public Unity.Entities.Entity Entity;
            public float Amount;
        }
        public static readonly System.Collections.Generic.List<DamageRequest> DamageRequests = new System.Collections.Generic.List<DamageRequest>();

        /// <summary>死亡事件（HordeDamageSystem 寫，Director 讀完清空）：生成死亡特效、死亡爆炸炸 GameObject 敵人。</summary>
        public struct DeathEvent
        {
            public Vector3 Position;
            public int TypeId;
            public bool OnShip;
            public float ExplosionDamage;    // 0 = 不爆
            public float ExplosionRadius;
        }
        public static readonly System.Collections.Generic.List<DeathEvent> DeathEvents = new System.Collections.Generic.List<DeathEvent>();

        // ── 砲塔目標的代理物件（HordeTargetProxies 寫範圍、HordeProxySystem 挑單位和寫位置）──

        /// <summary>砲塔的雷達範圍（xyz = 位置，w = 半徑）。這些範圍內的雜兵才掛代理。</summary>
        public const int MaxProxyZones = 64;
        public static readonly Vector4[] ProxyZones = new Vector4[MaxProxyZones];
        public static int ProxyZoneCount;
        /// <summary>代理物件最多幾個（HordeTargetProxies 寫）。</summary>
        public const int MaxProxies = 256;
        public static int ProxyCap;
        /// <summary>每個代理目前跟著哪一隻（Entity.Null = 沒有）。HordeProxySystem 寫。</summary>
        public static readonly Unity.Entities.Entity[] ProxyEntity = new Unity.Entities.Entity[MaxProxies];
        public static readonly Vector3[] ProxyPosition = new Vector3[MaxProxies];
        public static readonly Quaternion[] ProxyRotation = new Quaternion[MaxProxies];
        public static readonly int[] ProxyType = new int[MaxProxies];
        public static readonly int[] ProxySquad = new int[MaxProxies];        // 被打時加威脅值用
        public static readonly float[] ProxyMaxHealth = new float[MaxProxies];
        /// <summary>換了一隻就 +1（代理用來重設速度估計、換碰撞體）。</summary>
        public static readonly int[] ProxySerial = new int[MaxProxies];

        // ── 升級（ECS → GameObject），HordePromoteSystem 做、HordeSquadDirector 收 ──

        /// <summary>升級的中心點（Director 每幀寫，目前只有 0 = 玩家）。w = 1 有效。</summary>
        public const int MaxPromotePoints = 16;
        public static readonly Vector4[] PromotePoints = new Vector4[MaxPromotePoints];
        /// <summary>離任一中心點這個距離（公尺）內的隊員要升級。</summary>
        public static float PromoteRange = 150f;
        /// <summary>這一幀最多升級幾隻（Director 依 GameObject 上限和每幀上限算好）。0 = 不升級。</summary>
        public static int PromoteBudget;

        public struct PromoteResult
        {
            public Unity.Entities.Entity Entity;   // 已刪除的原實體（找跟著牠的代理，把鎖定交接給新的 GameObject）
            public int SquadId;
            public Vector3 Position;
            public float Yaw;           // 度
            public Vector3 Velocity;
            public float Health;
            public float MaxHealth;     // 0 = 實體沒有血量資料（當作滿血）
        }
        /// <summary>這一幀升級的隊員（實體已刪除），Director 讀完清空。</summary>
        public static readonly System.Collections.Generic.List<PromoteResult> PromoteResults = new System.Collections.Generic.List<PromoteResult>();

        /// <summary>關掉 Domain Reload 時，靜態欄位會留到下一次 Play，這裡手動清掉。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            HasTarget = false;
            TargetPosition = Vector3.zero;
            DesiredCount = -1;
            KillRequest = 0;
            Heights = null;
            HeightRes = 0;
            HeightVersion = 0;
            Walkable = null;
            GridDims = Vector2Int.zero;
            GridVersion = 0;

            SpawnRequests.Clear();
            System.Array.Clear(SquadGoals, 0, SquadGoals.Length);
            System.Array.Clear(SquadStats, 0, SquadStats.Length);
            System.Array.Clear(SquadSpawned, 0, SquadSpawned.Length);
            for (int i = 0; i < Windows.Length; i++) Windows[i] = new FlowWindow();
            CoarseHeights = null;
            CoarseVersion = 0;
            System.Array.Clear(PromotePoints, 0, PromotePoints.Length);
            System.Array.Clear(AttackTypes, 0, AttackTypes.Length);
            System.Array.Clear(DeathTypes, 0, DeathTypes.Length);
            DamageRequests.Clear();
            DeathEvents.Clear();
            ProxyZoneCount = 0;
            ProxyCap = 0;
            System.Array.Clear(ProxyEntity, 0, ProxyEntity.Length);
            System.Array.Clear(ProxySerial, 0, ProxySerial.Length);
            CoreActive = false;
            CoreSlotBudget = 0;
            CoreHolders = 0;
            CoreDamage = Vector4.zero;
            PromoteRange = 150f;
            PromoteBudget = 0;
            PromoteResults.Clear();
            ShipColStart = null;
            ShipNodeHeight = null;
            ShipNodeDir = null;
            ShipNodeCost = null;
            ShipVersion = 0;
            ShipDockCount = 0;
            ShipBoardCount = 0;
            ShipActive = false;
            ShipRotation = Quaternion.identity;
        }
    }
}
