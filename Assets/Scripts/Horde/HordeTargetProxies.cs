using System.Collections.Generic;
using DEM.Horde;
using Unity.Entities;
using UnityEngine;

/// <summary>
/// 砲塔打 ECS 雜兵：維護一池代理物件（HordeTargetProxy），跟著砲塔雷達範圍內最近的雜兵走。
///
///   範圍：場上每座 TurretRadar 的位置 + radarRange（每秒重找一次砲塔、每幀更新位置，船上的砲塔跟著船動），
///         加上玩家周圍、半徑 = 目前的鎖定距離（PlayerAiming.LockOnDistance，隨裝備變）。
///   挑誰：HordeProxySystem（ECS）每 0.2 秒挑，最多 maxProxies 隻。
///   跟隨：每幀（LateUpdate）把代理放到那隻的位置，速度用前後兩幀的位置算（含船速，砲塔的提前量才會準）。
///   被打：HordeTargetProxy.TakeDamage → HordeDamageSystem 扣血。
///   換人：代理換去跟另一隻時，舊的停用、至少 reuseDelay 秒後才重複使用 ——
///         追著它的子彈、飛彈、鎖定箭頭會當成目標消失，不會跟著瞬移到另一隻身上。
///   升級：跟著的那隻升級成 GameObject 時，代理先留著（不再被選、不吃傷害），
///         等 Director 生出 GameObject 呼叫 Handover → 發 TargetHandover（舊代理 → 新 GameObject），
///         PlayerAiming / SupplyManager 把手上的鎖定換過去，然後代理才放掉。
///
/// 代理不放進 GameManager.enemies（Direwolf 指揮、玩家瞄準、陰影 LOD、Director 的計數都在讀那份）；
/// TurretRadar 另外讀 ActiveTargets。
/// </summary>
[DisallowMultipleComponent]
public class HordeTargetProxies : MonoBehaviour
{
    [Tooltip("代理物件最多幾個（= 砲塔同時看得到的 ECS 雜兵上限）。")]
    [SerializeField, Range(0, HordeBridge.MaxProxies)] private int maxProxies = 128;

    [Tooltip("多久重找一次場上的砲塔（秒）。")]
    [SerializeField, Min(0.1f)] private float turretRefresh = 1f;

    [Tooltip("代理放掉之後，至少隔多久（秒）才拿去跟另一隻。")]
    [SerializeField, Min(0f)] private float reuseDelay = 0.5f;

    /// <summary>啟用中的代理物件。TurretRadar 建敵人快照時一起加進去。</summary>
    public static readonly List<GameObject> ActiveTargets = new List<GameObject>();

    /// <summary>
    /// 目標換人：(舊的代理, 新的 GameObject)。ECS 雜兵升級成 GameObject 時發出，
    /// 抓著舊代理 Transform 的鎖定改抓新的。
    /// </summary>
    public static event System.Action<Transform, Transform> TargetHandover;

    private static HordeTargetProxies s_instance;
    // 跟著的實體已經升級、等 Director 生出 GameObject 的代理（實體 → 代理、開始等的時間）
    private readonly Dictionary<Entity, HordeTargetProxy> _pending = new Dictionary<Entity, HordeTargetProxy>();
    private readonly Dictionary<Entity, float> _pendingSince = new Dictionary<Entity, float>();
    private readonly HashSet<Entity> _promoted = new HashSet<Entity>();
    private readonly List<Entity> _expired = new List<Entity>();
    private const float PendingTimeout = 1f;

    private HordeTargetProxy[] _slotProxy;   // 每個位子目前用的代理
    private readonly List<HordeTargetProxy> _free = new List<HordeTargetProxy>();
    private int _created;
    private int[] _serial;
    private Vector3[] _lastPos;
    private TurretRadar[] _radars = new TurretRadar[0];
    private float _radarTimer;
    private HordeSquadDirector _director;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        ActiveTargets.Clear();
        TargetHandover = null;
        s_instance = null;
    }

    private void Awake()
    {
        _slotProxy = new HordeTargetProxy[HordeBridge.MaxProxies];
        _serial = new int[HordeBridge.MaxProxies];
        _lastPos = new Vector3[HordeBridge.MaxProxies];
        for (int i = 0; i < _serial.Length; i++) _serial[i] = -1;
        _director = GetComponent<HordeSquadDirector>();
    }

    private void OnEnable() => s_instance = this;

    private void OnDisable()
    {
        if (s_instance == this) s_instance = null;
        HordeBridge.ProxyCap = 0;
        HordeBridge.ProxyZoneCount = 0;
        _promoted.Clear();
        for (int i = 0; i < _slotProxy.Length; i++) ReleaseSlot(i);
        foreach (HordeTargetProxy p in _pending.Values) Retire(p);
        _pending.Clear();
        _pendingSince.Clear();
    }

    /// <summary>
    /// 實體 e 升級成 to（GameObject）了：跟著 e 的代理有被誰鎖著，就交接給 to。
    /// to 為 null（升級失敗）就只放掉代理。Director 處理升級結果時每一隻都呼叫。
    /// </summary>
    public static void Handover(Entity e, Transform to)
    {
        HordeTargetProxies self = s_instance;
        if (self == null || e == Entity.Null) return;

        HordeTargetProxy p;
        if (self._pending.TryGetValue(e, out p))
        {
            self._pending.Remove(e);
            self._pendingSince.Remove(e);
            if (to != null) TargetHandover?.Invoke(p.transform, to);
            self.Retire(p);
            return;
        }

        // 升級結果在代理同步之前就處理到了：代理還掛在位子上，交接完由 LateUpdate 照常放掉
        if (to == null) return;
        for (int i = 0; i < self._slotProxy.Length; i++)
        {
            p = self._slotProxy[i];
            if (p != null && p.Entity == e) { TargetHandover?.Invoke(p.transform, to); return; }
        }
    }

    private void LateUpdate()
    {
        HordeBridge.ProxyCap = maxProxies;
        UpdateZones();

        // 這一幀升級的實體（Director 下一幀才生 GameObject）：跟著牠們的代理先不要停用
        _promoted.Clear();
        List<HordeBridge.PromoteResult> promoted = HordeBridge.PromoteResults;
        for (int k = 0; k < promoted.Count; k++) _promoted.Add(promoted[k].Entity);

        // 等太久（Director 沒處理到）就放掉
        if (_pending.Count > 0)
        {
            _expired.Clear();
            foreach (KeyValuePair<Entity, float> kv in _pendingSince)
                if (Time.time - kv.Value > PendingTimeout) _expired.Add(kv.Key);
            for (int k = 0; k < _expired.Count; k++) Handover(_expired[k], null);
        }

        float dt = Mathf.Max(Time.deltaTime, 1e-4f);
        for (int i = 0; i < HordeBridge.MaxProxies; i++)
        {
            Entity e = HordeBridge.ProxyEntity[i];
            if (i >= maxProxies || e == Entity.Null) { ReleaseSlot(i); continue; }

            Vector3 pos = HordeBridge.ProxyPosition[i];
            Quaternion rot = HordeBridge.ProxyRotation[i];
            Vector3 vel;
            HordeTargetProxy p = _slotProxy[i];
            if (p == null || _serial[i] != HordeBridge.ProxySerial[i])
            {
                // 換了一隻：舊的代理放掉，拿一個閒置夠久的（沒有就新建），速度估計重來
                ReleaseSlot(i);
                _serial[i] = HordeBridge.ProxySerial[i];
                p = _slotProxy[i] = TakeFree();
                int type = HordeBridge.ProxyType[i];
                p.Assign(e, type, _director != null ? _director.TypeSource(type) : null,
                         HordeBridge.ProxySquad[i], HordeBridge.ProxyMaxHealth[i]);
                p.transform.SetPositionAndRotation(pos, rot);
                p.gameObject.SetActive(true);
                ActiveTargets.Add(p.gameObject);
                vel = Vector3.zero;
            }
            else vel = (pos - _lastPos[i]) / dt;
            _lastPos[i] = pos;

            p.transform.SetPositionAndRotation(pos, rot);
            p.Body.position = pos;
            p.Body.rotation = rot;
            p.Body.linearVelocity = vel;
        }
    }

    private void ReleaseSlot(int i)
    {
        HordeTargetProxy p = _slotProxy[i];
        if (p == null) return;
        _slotProxy[i] = null;
        ActiveTargets.Remove(p.gameObject);   // 不再被選成新目標

        Entity e = p.Entity;
        if (e != Entity.Null && _promoted.Contains(e) && !_pending.ContainsKey(e))
        {
            // 升級中：物件留著讓鎖著它的東西撐到交接；Entity 清掉，這段時間打到的不算
            p.Release();
            _pending[e] = p;
            _pendingSince[e] = Time.time;
            return;
        }
        Retire(p);
    }

    private void Retire(HordeTargetProxy p)
    {
        p.Release();
        p.gameObject.SetActive(false);
        ActiveTargets.Remove(p.gameObject);
        p.ReleasedAt = Time.time;
        _free.Add(p);
    }

    /// <summary>閒置超過 reuseDelay 的代理；沒有就新建一個。</summary>
    private HordeTargetProxy TakeFree()
    {
        float now = Time.time;
        for (int k = 0; k < _free.Count; k++)
        {
            if (now - _free[k].ReleasedAt < reuseDelay) continue;
            HordeTargetProxy p = _free[k];
            _free.RemoveAt(k);
            return p;
        }
        return HordeTargetProxy.Create(transform, _created++);
    }

    /// <summary>砲塔的雷達範圍寫進 HordeBridge.ProxyZones。</summary>
    private void UpdateZones()
    {
        _radarTimer -= Time.deltaTime;
        if (_radarTimer <= 0f)
        {
            _radarTimer = turretRefresh;
            _radars = FindObjectsByType<TurretRadar>(FindObjectsSortMode.None);
        }

        int n = 0;
        for (int i = 0; i < _radars.Length && n < HordeBridge.MaxProxyZones; i++)
        {
            TurretRadar r = _radars[i];
            if (r == null || !r.isActiveAndEnabled) continue;
            Vector3 p = r.transform.position;
            HordeBridge.ProxyZones[n++] = new Vector4(p.x, p.y, p.z, r.radarRange);
        }

        // 玩家周圍：鎖定距離內的雜兵要選得到、打得到（鎖定距離隨裝備變）
        Transform player = _director != null ? _director.Player : null;
        PlayerAiming aiming = PlayerAiming.Instance;
        if (player != null && player.gameObject.activeInHierarchy && aiming != null && aiming.LockOnDistance > 0f && n < HordeBridge.MaxProxyZones)
        {
            Vector3 pp = player.position;
            HordeBridge.ProxyZones[n++] = new Vector4(pp.x, pp.y, pp.z, aiming.LockOnDistance);
        }
        HordeBridge.ProxyZoneCount = n;
    }
}
