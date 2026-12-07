using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace DEM.Horde
{
    /// <summary>每隻雜兵的移動參數（由 HordeUnitAuthoring bake）。</summary>
    public struct HordeUnit : IComponentData
    {
        public float MaxSpeed;
        public float Acceleration;
        /// <summary>推擠用的半徑。兩隻雜兵中心距離小於 2 × Radius 就會互相推開。</summary>
        public float Radius;
    }

    /// <summary>目前速度（只用 xz，y 永遠是 0；高度由地形取樣決定）。</summary>
    public struct HordeVelocity : IComponentData
    {
        public float3 Value;
    }

    /// <summary>
    /// 生成與群體參數的 singleton（由 HordeSpawnerAuthoring bake）。
    /// 場上只應該有一個。
    /// </summary>
    public struct HordeConfig : IComponentData
    {
        public Entity Prefab;
        public float3 SpawnCenter;
        public float SpawnRadius;
        public int InitialCount;

        /// <summary>空間雜湊的格子大小。應 ≥ 2 × 最大的 HordeUnit.Radius，鄰居才查得到。</summary>
        public float NeighborCellSize;
        /// <summary>離目標多近就停下來（公尺）。</summary>
        public float ArriveRadius;
        /// <summary>推擠力換算成速度的倍率（公尺/秒）。</summary>
        public float SeparationStrength;
        /// <summary>每隻雜兵最多檢查幾個鄰居。擠成一團時用來限制最壞情況的成本。</summary>
        public int MaxNeighbors;
    }

    /// <summary>
    /// Flow field 的資料 singleton，由 HordeFlowFieldSystem 建立和寫入，HordeSteeringSystem 讀取。
    ///
    /// 這裡放 NativeArray 是 Entities 官方支援的「singleton 帶容器」做法：
    /// 寫入端用 GetSingletonRW、讀取端用 GetSingleton，依賴關係會照元件型別自動排好。
    /// </summary>
    public struct FlowFieldData : IComponentData
    {
        public NativeArray<int> Cost;          // 到目標的距離（直線 10、斜線 14），int.MaxValue = 走不到
        public NativeArray<float2> Direction;  // 每格往目標的單位方向，0 = 目標格或走不到
        public NativeArray<byte> Walkable;     // 1 = 可走

        public float2 Origin;   // 格子左下角（世界 xz）
        public float CellSize;
        public int2 Dims;
        public int2 TargetCell;
        public bool Valid;
    }
    // ═══════════════════════ 接進遊戲（Test）：隊伍、飛行、類型表、移動視窗 ═══════════════════════

    /// <summary>
    /// 這隻屬於哪一隊。隊伍的目標清單（priority system）在 GameObject 那邊的 HordeSquadDirector，
    /// 每幀把「這隊要去哪」寫進 HordeBridge.SquadGoals[Id]。
    /// </summary>
    /// <summary>血量（從 GameObject 降級時帶過來，升級時帶回去）。第四階段遠距命中扣這個。</summary>
    public struct HordeHealth : IComponentData
    {
        public float Current;
        public float Max;
    }

    public struct HordeSquad : IComponentData
    {
        public int Id;
    }

    /// <summary>飛行單位（Falcon）：不走 flow field，直線飛、維持離地高度，轉彎時傾斜。</summary>
    public struct HordeFlyer : IComponentData
    {
        public float HoverHeight;       // 離地高度（公尺）
        public float MaxBank;           // 最大傾斜角（度）
        public float BankPerDegPerSec;  // 迴轉率（度/秒）→ 傾斜角 的比例
        public float Bank;              // 目前傾斜角（度）
        public float PrevYaw;           // 上一幀的朝向（弧度），算迴轉率用
    }

    /// <summary>
    /// 地面單位在不在船上（遊戲場景的隊員都有，飛行單位沒有）。
    /// Node：船上分層 flow field 的節點（HordeShipField）；-1 = 在地面；-2 = 剛生成、照位置找甲板上的節點（GameObject 在船上降級）。
    /// Local：在船上時的船本地座標。每幀從這裡接著走、再換成世界座標——不能從世界座標反推，
    /// 上一幀的世界座標用這一幀的船位置換算，會把船這一幀的位移扣掉，雜兵就被船甩在後面。
    /// </summary>
    public struct HordeOnShip : IComponentData
    {
        public int Node;
        public float3 Local;
        public byte Arrived;   // 1 = 到了目標格（Core 周圍），播攻擊動畫
    }

    /// <summary>
    /// 攻擊 Core（遊戲場景的隊員都有）。跟 GameObject 敵人共用 GameManager 的攻擊名額：
    /// 只有拿到名額的才出手（槍 + 近戰，數值照原本的 prefab，見 HordeBridge.AttackTypes），沒拿到的照常站著。
    /// HordeAttackSystem 更新，HordeAnimationSystem 看 AnimLeft 播攻擊動畫。
    /// </summary>
    public struct HordeAttack : IComponentData
    {
        public int TypeId;
        public byte Slot;          // 1 = 持有 Core 的攻擊名額
        public float SlotLeft;     // 名額還能持有幾秒
        public float Rest;         // 交還名額後隔多久才能再拿（讓給別隻）
        public int Ammo;           // 彈匣剩幾次射擊，-1 = 還沒初始化
        public float GunTimer;     // 到 0 開下一槍
        public float MeleeTimer;   // 到 0 擲一次出招骰
        public float AnimLeft;     // > 0 = 出招中（播攻擊動畫，槍停火）
    }

    /// <summary>
    /// 被死亡爆炸炸死、等一下才真正死亡並引爆（跟 ModularEntityStats.chainExplosionDelay 一樣，連鎖看起來一個接一個）。
    /// 這段時間不再吃傷害、也不當砲塔目標。HordeDamageSystem 倒數。
    /// </summary>
    public struct HordeChainDeath : IComponentData
    {
        public float Left;
    }

    /// <summary>類型表（HordeWorldAuthoring bake）。索引 = HordeTypeTable 的 entries 索引 = 生成要求的 TypeId。</summary>
    public struct HordeRegistryEntry : IBufferElementData
    {
        public Entity Prefab;
    }

    /// <summary>一張跟著目標移動的 flow field（玩家用一張、船用一張）。</summary>
    public struct FlowLayer
    {
        // [ReadOnly]：這個 struct 只會整個放進 steering job 讀（平行 job 裡沒標 ReadOnly 的陣列只能讀自己那一格）。
        // 寫入的 job（HordeFlowWindowSystem）拿的是個別的 NativeArray 欄位，不受影響。
        [ReadOnly] public NativeArray<int> Cost;
        [ReadOnly] public NativeArray<float2> Direction;
        [ReadOnly] public NativeArray<byte> Walkable;
        [ReadOnly] public NativeArray<float> Heights;     // 每格 NavMesh 高度（可走的格子才有意義）

        public float2 Origin;
        public float CellSize;
        public int2 Dims;
        public float2 IntegratedTarget;        // 上次算距離場時的目標位置（xz）
        public bool Valid;                     // 距離場算好了

        public bool TryCellIndex(float2 xz, out int index)
        {
            index = -1;
            if (!Valid) return false;
            int2 c = (int2)math.floor((xz - Origin) / CellSize);
            if (math.any(c < 0) || math.any(c >= Dims)) return false;
            index = c.y * Dims.x + c.x;
            return true;
        }
    }

    /// <summary>移動視窗 flow field 的 singleton（HordeFlowWindowSystem 寫、HordeSteeringSystem 讀）。0 = 玩家，1 = 船。</summary>
    public struct HordeFlowLayers : IComponentData
    {
        public FlowLayer Player;
        public FlowLayer Ship;
    }
}

