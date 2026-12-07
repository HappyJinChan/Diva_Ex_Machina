using System.Collections.Generic;
using DEM.Horde;
using Unity.Entities;
using UnityEngine;

/// <summary>
/// 一隻 ECS 雜兵的代理物件：讓砲塔（TurretRadar）看得到、子彈打得到。由 HordeTargetProxies 建立和移動，不要手動掛。
///
/// 只有碰撞體（照原本 prefab 的非 trigger 碰撞體複製、改成 trigger）+ 不受重力的 Rigidbody（給砲塔算提前量的速度）。
/// 被打到時照原本 prefab 的防禦算實際傷害（DefenseFormula），交給 ECS 扣血（HordeDamageSystem），
/// 並給那一隊加威脅值（HordeSquadDirector.AddThreat，跟 ModularEntityBrain.OnDamaged 同一個公式）。
/// </summary>
[DisallowMultipleComponent]
public class HordeTargetProxy : MonoBehaviour, IDamageable
{
    public Entity Entity { get; private set; }
    public int TypeId { get; private set; } = -1;
    public Rigidbody Body { get; private set; }
    public int SquadId { get; private set; } = -1;
    public float MaxHealth { get; private set; }
    /// <summary>上次放掉的時間（HordeTargetProxies 隔一段時間才重複使用）。</summary>
    public float ReleasedAt { get; set; } = float.NegativeInfinity;

    private readonly Dictionary<int, GameObject> _shapes = new Dictionary<int, GameObject>();
    private readonly Dictionary<int, Vector3> _aimLocal = new Dictionary<int, Vector3>();
    private GameObject _activeShape;
    // 瞄準點（玩家的鎖定、砲塔都瞄 AimPoint；沒有的話瞄 root = 腳底，視線射線會先打到地面）。
    // 只有一個，換類型時移到該類型 prefab 的 AimPoint 位置（PlayerAiming / AimPoint 的快取是依 target 記的）。
    private Transform _aim;

    public static HordeTargetProxy Create(Transform parent, int index)
    {
        var go = new GameObject($"Horde Target Proxy {index}");
        go.transform.SetParent(parent, false);
        go.layer = LayerMask.NameToLayer("Enemy");
        var proxy = go.AddComponent<HordeTargetProxy>();
        Rigidbody rb = go.AddComponent<Rigidbody>();
        rb.useGravity = false;
        rb.isKinematic = false;
        rb.linearDamping = 0f;
        rb.angularDamping = 0f;
        rb.constraints = RigidbodyConstraints.FreezeRotation;
        rb.interpolation = RigidbodyInterpolation.None;
        rb.collisionDetectionMode = CollisionDetectionMode.Discrete;
        proxy.Body = rb;
        var aim = new GameObject("AimPoint");
        aim.layer = go.layer;
        aim.transform.SetParent(go.transform, false);
        aim.AddComponent<AimPoint>();
        proxy._aim = aim.transform;
        go.SetActive(false);
        return proxy;
    }

    /// <summary>換成跟著另一隻（換類型就換碰撞體形狀）。</summary>
    public void Assign(Entity entity, int typeId, GameObject source, int squadId, float maxHealth)
    {
        Entity = entity;
        SquadId = squadId;
        MaxHealth = maxHealth;
        if (typeId != TypeId || _activeShape == null)
        {
            if (_activeShape != null) _activeShape.SetActive(false);
            _activeShape = Shape(typeId, source);
            if (_activeShape != null) _activeShape.SetActive(true);
            TypeId = typeId;
            _aim.localPosition = _aimLocal.TryGetValue(typeId, out Vector3 a) ? a : Vector3.zero;
        }
    }

    public void Release()
    {
        Entity = Entity.Null;
    }

    public void TakeDamage(DamageInfo dmg, GameObject attacker)
    {
        if (Entity == Entity.Null || (uint)TypeId >= (uint)HordeBridge.MaxTypes) return;
        Vector4 def = HordeBridge.DeathTypes[TypeId].Defense;
        float amount = DefenseFormula.Apply(dmg, def.x, def.y, def.z, def.w);
        if (amount <= 0f) return;
        HordeBridge.DamageRequests.Add(new HordeBridge.DamageRequest { Entity = Entity, Amount = amount });
        if (HordeSquadDirector.Instance != null && SquadId >= 0)
            HordeSquadDirector.Instance.AddThreat(SquadId, attacker, amount, MaxHealth);
    }

    /// <summary>這個類型的碰撞體組（第一次用到時從 prefab 複製：Box / Sphere / Capsule / 凸 Mesh，位置照 prefab 根物件的相對位置）。</summary>
    private GameObject Shape(int typeId, GameObject source)
    {
        if (_shapes.TryGetValue(typeId, out GameObject shape)) return shape;

        shape = new GameObject($"Shape {typeId}");
        shape.layer = gameObject.layer;
        shape.transform.SetParent(transform, false);
        shape.SetActive(false);
        _shapes[typeId] = shape;
        if (source == null) return shape;

        Matrix4x4 rootInv = source.transform.worldToLocalMatrix;

        // 瞄準點：prefab 有 AimPoint 用它的相對位置，沒有就用碰撞體的中心
        AimPoint srcAim = source.GetComponentInChildren<AimPoint>(true);
        Bounds local = default;
        bool hasBounds = false;
        foreach (Collider c in source.GetComponentsInChildren<Collider>(true))
        {
            if (c.isTrigger || !c.enabled) continue;
            Matrix4x4 m = rootInv * c.transform.localToWorldMatrix;
            var child = new GameObject(c.name);
            child.layer = gameObject.layer;
            child.transform.SetParent(shape.transform, false);
            child.transform.localPosition = m.GetColumn(3);
            child.transform.localRotation = m.rotation;
            child.transform.localScale = m.lossyScale;

            Collider copy = null;
            switch (c)
            {
                case BoxCollider b:
                    var nb = child.AddComponent<BoxCollider>(); nb.center = b.center; nb.size = b.size; copy = nb; break;
                case SphereCollider s:
                    var ns = child.AddComponent<SphereCollider>(); ns.center = s.center; ns.radius = s.radius; copy = ns; break;
                case CapsuleCollider k:
                    var nk = child.AddComponent<CapsuleCollider>(); nk.center = k.center; nk.radius = k.radius; nk.height = k.height; nk.direction = k.direction; copy = nk; break;
                case MeshCollider mc when mc.sharedMesh != null:
                    var nm = child.AddComponent<MeshCollider>(); nm.sharedMesh = mc.sharedMesh; nm.convex = true; copy = nm; break;
            }
            if (copy != null)
            {
                copy.isTrigger = true;
                Vector3 c0 = m.MultiplyPoint3x4(ColliderCenter(copy));
                if (!hasBounds) { local = new Bounds(c0, Vector3.zero); hasBounds = true; }
                else local.Encapsulate(c0);
            }
            else Destroy(child);
        }
        _aimLocal[typeId] = srcAim != null ? (Vector3)(rootInv * srcAim.transform.localToWorldMatrix).GetColumn(3)
                                           : (hasBounds ? local.center : Vector3.zero);
        return shape;
    }

    private static Vector3 ColliderCenter(Collider c)
    {
        switch (c)
        {
            case BoxCollider b: return b.center;
            case SphereCollider s: return s.center;
            case CapsuleCollider k: return k.center;
            case MeshCollider mc when mc.sharedMesh != null: return mc.sharedMesh.bounds.center;
            default: return Vector3.zero;
        }
    }
}
