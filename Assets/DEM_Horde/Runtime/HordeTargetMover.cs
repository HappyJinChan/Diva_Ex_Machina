using UnityEngine;

namespace DEM.Horde
{
    /// <summary>
    /// 原型用的「玩家」：WASD／方向鍵移動、Shift 加速，貼著地形走，位置每幀寫進 HordeBridge。
    /// 正式版改成由 Bradamant 寫入 HordeBridge.TargetPosition。
    /// </summary>
    public class HordeTargetMover : MonoBehaviour
    {
        [Min(0f)] public float speed = 12f;
        [Min(1f)] public float sprintMultiplier = 2.5f;

        private void Update()
        {
            Vector3 input = new Vector3(Input.GetAxisRaw("Horizontal"), 0f, Input.GetAxisRaw("Vertical"));
            if (input.sqrMagnitude > 1f) input.Normalize();

            float s = speed * (Input.GetKey(KeyCode.LeftShift) ? sprintMultiplier : 1f);
            Vector3 p = transform.position + input * (s * Time.deltaTime);

            Terrain terrain = Terrain.activeTerrain;
            if (terrain != null) p.y = terrain.SampleHeight(p) + terrain.transform.position.y;
            transform.position = p;

            HordeBridge.TargetPosition = p;
            HordeBridge.HasTarget = true;
        }

        private void OnDisable()
        {
            HordeBridge.HasTarget = false;
        }
    }
}
