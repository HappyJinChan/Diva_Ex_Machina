// Diva Ex Machina - 地面起伏的紀錄（2026-11-30）
// City10GrassTool 的「地面起伏」會改 TerrainData 的高度圖。每塊加過起伏的地形，用的參數記在這裡
// （Assets/DEM_City10/Grass/GroundBumpRecord.asset），「移除起伏」用同一組參數重算再減回去。
// 同一塊地形已經有紀錄就不會再加一次（不會疊兩層）。要換參數：先移除，再用新參數加。
// 2026-12-02：另外存加起伏時的障礙物格子（gridW × gridH，往外多 gridMargin 格，每格 4 m；obstacleRuns 是行程編碼，
// 從「不是障礙物」開始輪流記連續幾格）。移除、更新都照這份算，不受之後蓋的建築、道路影響。沒有這份的是舊紀錄。
using System.Collections.Generic;
using UnityEngine;

namespace DivaExMachina.City10
{
    public class City10GroundBumpRecord : ScriptableObject
    {
        [System.Serializable]
        public class Entry
        {
            public string tile;
            public float bumpHeight, bumpScale;
            public float rollHeight, rollScale;
            public float clearance, blend;
            public int obstacleMask;
            public int gridW, gridH, gridMargin;
            public int[] obstacleRuns;
        }

        public List<Entry> entries = new List<Entry>();

        public Entry Find(string tile)
        {
            foreach (var e in entries)
                if (e.tile == tile) return e;
            return null;
        }
    }
}
