using UnityEngine;

namespace DEM.Horde
{
    /// <summary>
    /// 船上的分層 flow field（編輯器裡用 Tools > Diva Ex Machina > Horde > Bake Ship Flow 從分身船的 NavMesh 烘出來）。
    ///
    /// 分身船是靜止的，船上 NavMesh 烘在它上面；真船跟分身船的本地座標一樣，所以在本地座標烘一次，
    /// 執行時拿真船這一幀的位置和旋轉換算回世界座標就好，船怎麼開，甲板上的雜兵都貼著甲板。
    ///
    /// 這個元件放 DEM.Horde（不能引用遊戲本身的型別），所以分身船、Core、登船口直接在這裡指定；
    /// HordeSquadDirector 開場時如果還沒指定，會從 LandshipNavigation 補上。
    ///
    /// 檔案格式（little-endian）：
    ///   int32  魔術數字 0x31465348（"HSF1"）
    ///   int32  格數 X、Z
    ///   float  第 0 格的本地 x、z（格子角落）、格子大小、每格可爬高度
    ///   int32  節點數、登船口數
    ///   登船口數 × float3（本地座標）
    ///   (X × Z + 1) 個 int32：每格節點的起始索引
    ///   節點數 × float：本地高度
    ///   節點數 × byte：方向（0～7，255 = 目標格或走不到）
    ///   節點數 × int32：到目標的距離
    /// </summary>
    public class HordeShipFlowSource : MonoBehaviour
    {
        public const int Magic = 0x31465348;

        [Tooltip("HordeShipFlowBaker 產生的 .bytes。")]
        public TextAsset data;

        [Tooltip("真船的 root（LandshipNavigation.realShip）。")]
        public Transform shipRoot;

        [Header("烘焙用（Bake Ship Flow 讀這些）")]
        [Tooltip("分身船的 root（LandshipNavigation.ghostShip），船上的 NavMesh 烘在它上面。")]
        public Transform ghostRoot;

        [Tooltip("船的 Core（目標）。")]
        public Transform core;

        [Tooltip("登船口（LandshipNavigation.dockingPoints），在真船上。")]
        public Transform[] docks;

        [Tooltip("格子大小（公尺）。牆在 NavMesh 上的缺口只有一兩公尺，太大會穿牆連通。")]
        [Min(0.25f)] public float cellSize = 1f;

        [Tooltip("相鄰格的高度差在這以內才算連通（公尺，每格）。要能爬坡道，又不能把上下兩層甲板連起來。")]
        [Min(0.1f)] public float climb = 1.2f;

        [Tooltip("Core 周圍這個水平半徑（公尺）內、Core 下方的甲板都算目標格。雜兵走到這裡就停下來打。")]
        [Min(1f)] public float targetRadius = 15f;

        [Tooltip("目標格的高度範圍：Core 下方幾公尺內的甲板（Core 的 pivot 在甲板上方）。")]
        [Min(1f)] public float targetDepth = 30f;

        private void Awake() => Publish();

        private void Update()
        {
            HordeBridge.ShipActive = shipRoot != null && shipRoot.gameObject.activeInHierarchy && HordeBridge.ShipColStart != null;
            if (!HordeBridge.ShipActive) return;
            HordeBridge.ShipPosition = shipRoot.position;
            HordeBridge.ShipRotation = shipRoot.rotation;
        }

        public void Publish()
        {
            if (data == null) { Debug.LogWarning("[Horde] 沒有指定船上 flow field，遠距雜兵不會上船", this); return; }
            byte[] b = data.bytes;
            if (b.Length < 40 || System.BitConverter.ToInt32(b, 0) != Magic) { Debug.LogError("[Horde] 船上 flow field 格式不對", this); return; }

            int o = 4;
            int nx = ReadInt(b, ref o), nz = ReadInt(b, ref o);
            float ox = ReadFloat(b, ref o), oz = ReadFloat(b, ref o);
            float cell = ReadFloat(b, ref o), cl = ReadFloat(b, ref o);
            int nodes = ReadInt(b, ref o), dockCount = ReadInt(b, ref o);
            int cols = nx * nz;
            long need = o + (long)dockCount * 12 + (cols + 1L) * 4 + nodes * 9L;
            if (b.Length < need) { Debug.LogError("[Horde] 船上 flow field 長度不對", this); return; }

            dockCount = Mathf.Min(dockCount, HordeBridge.MaxShipDocks);
            for (int i = 0; i < dockCount; i++)
                HordeBridge.ShipDocksLocal[i] = new Vector3(ReadFloat(b, ref o), ReadFloat(b, ref o), ReadFloat(b, ref o));

            var colStart = new int[cols + 1];
            System.Buffer.BlockCopy(b, o, colStart, 0, (cols + 1) * 4); o += (cols + 1) * 4;
            var heights = new float[nodes];
            System.Buffer.BlockCopy(b, o, heights, 0, nodes * 4); o += nodes * 4;
            var dirs = new byte[nodes];
            System.Buffer.BlockCopy(b, o, dirs, 0, nodes); o += nodes;
            var cost = new int[nodes];
            System.Buffer.BlockCopy(b, o, cost, 0, nodes * 4);

            HordeBridge.ShipColStart = colStart;
            HordeBridge.ShipNodeHeight = heights;
            HordeBridge.ShipNodeDir = dirs;
            HordeBridge.ShipNodeCost = cost;
            HordeBridge.ShipDims = new Vector2Int(nx, nz);
            HordeBridge.ShipOrigin = new Vector2(ox, oz);
            HordeBridge.ShipCell = cell;
            HordeBridge.ShipClimb = cl;
            HordeBridge.ShipDockCount = dockCount;
            HordeBridge.ShipVersion++;
        }

        private void OnDestroy()
        {
            HordeBridge.ShipActive = false;
            HordeBridge.ShipColStart = null;
        }

        private static int ReadInt(byte[] b, ref int o) { int v = System.BitConverter.ToInt32(b, o); o += 4; return v; }
        private static float ReadFloat(byte[] b, ref int o) { float v = System.BitConverter.ToSingle(b, o); o += 4; return v; }
    }
}
