using Unity.Entities;
using UnityEngine;

namespace DEM.Horde
{
    /// <summary>
    /// 原型測試用的畫面資訊：雜兵數量、FPS。
    /// 數字鍵 1~6 直接設定數量（0 / 250 / 500 / 1000 / 2000 / 4000），+ / - 增減 100，K 殺掉 100 隻（測試溶解）。
    /// </summary>
    public class HordeDebugHUD : MonoBehaviour
    {
        private static readonly int[] Presets = { 0, 250, 500, 1000, 2000, 4000 };

        private EntityQuery _query;
        private World _queryWorld;
        private float _smoothDt = 1f / 60f;
        private GUIStyle _style;

        private void Update()
        {
            _smoothDt = Mathf.Lerp(_smoothDt, Time.unscaledDeltaTime, 0.05f);

            for (int i = 0; i < Presets.Length; i++)
                if (Input.GetKeyDown(KeyCode.Alpha1 + i)) HordeBridge.DesiredCount = Presets[i];

            if (Input.GetKeyDown(KeyCode.Equals) || Input.GetKeyDown(KeyCode.KeypadPlus))
                HordeBridge.DesiredCount = Mathf.Max(0, HordeBridge.DesiredCount) + 100;
            if (Input.GetKeyDown(KeyCode.Minus) || Input.GetKeyDown(KeyCode.KeypadMinus))
                HordeBridge.DesiredCount = Mathf.Max(0, HordeBridge.DesiredCount - 100);

            if (Input.GetKeyDown(KeyCode.K)) HordeBridge.KillRequest += 100;
        }

        private int CountUnits()
        {
            World world = World.DefaultGameObjectInjectionWorld;
            if (world == null || !world.IsCreated) return 0;

            if (_queryWorld != world)
            {
                _query = world.EntityManager.CreateEntityQuery(ComponentType.ReadOnly<HordeUnit>());
                _queryWorld = world;
            }
            return _query.CalculateEntityCount();
        }

        private void OnGUI()
        {
            _style ??= new GUIStyle(GUI.skin.box) { fontSize = 16, alignment = TextAnchor.UpperLeft };

            string text =
                $"Horde units: {CountUnits()}  (target {HordeBridge.DesiredCount})\n" +
                $"FPS: {1f / _smoothDt:F0}   ({_smoothDt * 1000f:F1} ms)\n" +
                "1-6: 0/250/500/1000/2000/4000   +/-: ±100   K: kill 100\n" +
                "WASD: move target   Shift: sprint";

            GUI.Box(new Rect(10, 10, 420, 96), text, _style);
        }
    }
}
