using UnityEngine;

namespace DEM.Horde
{
    /// <summary>
    /// 原本的敵人 prefab（GameObject）↔ 遠距形態（HordeBoneBaker 烘出來的 *_Horde.prefab）對照表。
    ///
    /// 兩邊都會讀：
    ///   HordeWorldAuthoring（SubScene 裡）把 horde 欄位 bake 成 ECS prefab，順序就是 TypeId；
    ///   HordeSquadDirector 用 source 欄位查「這隻要不要、能不能改生 ECS 版」，並從原本的 prefab 讀速度、偵測規則等數字。
    /// 不在表裡的敵人（例如 Direwolf）照舊生 GameObject。
    /// </summary>
    [CreateAssetMenu(menuName = "Diva Ex Machina/Horde/Type Table", fileName = "HordeTypeTable")]
    public class HordeTypeTable : ScriptableObject
    {
        [System.Serializable]
        public class Entry
        {
            [Tooltip("原本的敵人 prefab（EnemySpawner 的 spawnEnemy 裡用的那個）。")]
            public GameObject source;

            [Tooltip("遠距形態 prefab（HordeBoneBaker 產生的 *_Horde.prefab）。")]
            public GameObject horde;
        }

        public Entry[] entries = new Entry[0];

        /// <summary>找 source 對應的 TypeId，找不到回傳 -1。</summary>
        public int IndexOf(GameObject source)
        {
            if (source == null) return -1;
            for (int i = 0; i < entries.Length; i++)
                if (entries[i] != null && entries[i].source == source && entries[i].horde != null) return i;
            return -1;
        }
    }
}
