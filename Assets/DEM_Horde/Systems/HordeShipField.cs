using Unity.Collections;
using Unity.Mathematics;

namespace DEM.Horde
{
    /// <summary>
    /// 船上的分層 flow field（Burst 用），資料來自 HordeShipFlowSource（HordeBridge.Ship*）。
    ///
    /// 格子在船的本地座標；節點 = 某一格的某一層（不同甲板），ColStart[格] ～ ColStart[格 + 1] 是這一格的節點。
    /// 在船上的雜兵記住自己站在哪個節點，移動時只在「下一格裡高度差在 Climb 以內」的節點之間換，
    /// 所以不會從上層甲板穿到下層、也不會穿過沒有 NavMesh 的牆。
    /// </summary>
    public struct HordeShipField
    {
        [ReadOnly] public NativeArray<int> ColStart;
        [ReadOnly] public NativeArray<float> Height;
        [ReadOnly] public NativeArray<byte> Dir;
        [ReadOnly] public NativeArray<int> Cost;
        [ReadOnly] public NativeArray<float3> Docks;
        public int DockCount;      // 上船點數量（坡道腳 + 登船口）
        [ReadOnly] public NativeArray<float3> Tops;   // 每個上船點的坡道頂（登船口）

        public int2 Dims;
        public float2 Origin;
        public float Cell;
        public float Climb;
        public bool Valid;            // 有資料、船在場上

        public float3 Pos;            // 真船這一幀的位置和旋轉
        public quaternion Rot;
        public quaternion InvRot;

        public float3 ToLocal(float3 world) => math.mul(InvRot, world - Pos);
        public float3 ToWorld(float3 local) => Pos + math.mul(Rot, local);
        public float2 DirToWorld(float2 local) => math.mul(Rot, new float3(local.x, 0f, local.y)).xz;
        public float2 DirToLocal(float2 world) => math.mul(InvRot, new float3(world.x, 0f, world.y)).xz;

        /// <summary>方向 0～7 的鄰格偏移（跟 HordeShipFlowBaker.Offsets 一致）。</summary>
        public static int2 DirOffset(int d)
        {
            switch (d)
            {
                case 0: return new int2(1, 0);
                case 1: return new int2(1, 1);
                case 2: return new int2(0, 1);
                case 3: return new int2(-1, 1);
                case 4: return new int2(-1, 0);
                case 5: return new int2(-1, -1);
                case 6: return new int2(0, -1);
                default: return new int2(1, -1);
            }
        }

        /// <summary>這個節點往目標的單位方向（本地 xz），目標格或走不到回傳 0。</summary>
        public float2 DirVector(int node)
        {
            byte d = Dir[node];
            if (d > 7) return float2.zero;
            return math.normalize((float2)DirOffset(d));
        }

        /// <summary>節點所在格子的角落（本地 xz）。</summary>
        public float2 CellMin(int node)
        {
            // 二分搜尋 ColStart 找出節點屬於哪一格
            int lo = 0, hi = ColStart.Length - 2;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) >> 1;
                if (ColStart[mid] <= node) lo = mid; else hi = mid - 1;
            }
            return Origin + new float2(lo % Dims.x, lo / Dims.x) * Cell;
        }

        /// <summary>
        /// 把本地 xz 夾進節點那一格（留 1 cm，不能剛好在邊界上：floor 會把邊界算到隔壁格，
        /// 隔壁沒有甲板的話，每一步的起點格都錯，雜兵會永遠卡住）。
        /// </summary>
        public float2 ClampIntoCell(int node, float2 xz)
        {
            float2 lo = CellMin(node);
            const float m = 0.01f;
            return math.clamp(xz, lo + m, lo + Cell - m);
        }

        /// <summary>本地 xz 所在的格子是不是節點那一格。</summary>
        public bool InNodeColumn(int node, float2 xz)
        {
            if (!TryColumn(xz, out int2 c)) return false;
            int col = c.y * Dims.x + c.x;
            return ColStart[col] <= node && node < ColStart[col + 1];
        }

        public bool TryColumn(float2 local, out int2 cell)
        {
            cell = (int2)math.floor((local - Origin) / Cell);
            return math.all(cell >= 0) && math.all(cell < Dims);
        }

        /// <summary>格子 cell 裡跟高度 h 最接近、差距在 tol 以內的節點；沒有回傳 -1。</summary>
        public int Layer(int2 cell, float h, float tol)
        {
            if (math.any(cell < 0) || math.any(cell >= Dims)) return -1;
            int col = cell.y * Dims.x + cell.x;
            int best = -1;
            float bestD = tol;
            for (int n = ColStart[col]; n < ColStart[col + 1]; n++)
            {
                float d = math.abs(Height[n] - h);
                if (d <= bestD) { bestD = d; best = n; }
            }
            return best;
        }

        /// <summary>
        /// 從節點 node（高度 h）移到本地 xz 的 to：回傳新的節點，走不過去（沒有 NavMesh、高度差太大）回傳 -1。
        /// 一幀可能跨過一格以上，可爬高度照跨過的格數放寬。
        /// </summary>
        public int Step(float h, float2 from, float2 to)
        {
            if (!TryColumn(to, out int2 c)) return -1;
            TryColumn(from, out int2 c0);
            int2 span = math.abs(c - c0);
            int cells = math.max(1, math.max(span.x, span.y));
            return Layer(c, h, Climb * 1.5f * cells);
        }

        /// <summary>本地點 p 附近（radius 格內）的節點，高度差在 maxDy 以內，水平距離和高度差加起來最近的那個。</summary>
        public int NearestNode(float3 p, int radius, float maxDy)
        {
            if (!TryColumnClamped(p.xz, out int2 c)) return -1;
            int best = -1;
            float bestD = float.MaxValue;
            for (int dz = -radius; dz <= radius; dz++)
            for (int dx = -radius; dx <= radius; dx++)
            {
                int2 cc = c + new int2(dx, dz);
                if (math.any(cc < 0) || math.any(cc >= Dims)) continue;
                int col = cc.y * Dims.x + cc.x;
                for (int n = ColStart[col]; n < ColStart[col + 1]; n++)
                {
                    float dy = math.abs(Height[n] - p.y);
                    if (dy > maxDy) continue;
                    float d = dy + (math.abs(dx) + math.abs(dz)) * Cell;
                    if (d < bestD) { bestD = d; best = n; }
                }
            }
            return best;
        }

        /// <summary>這一格最上層的高度（本地）。飛行單位在船上方時用它當地面。</summary>
        public bool TryTop(float2 local, out float h)
        {
            h = 0f;
            if (!TryColumn(local, out int2 c)) return false;
            int col = c.y * Dims.x + c.x;
            int s = ColStart[col], e = ColStart[col + 1];
            if (e <= s) return false;
            h = Height[e - 1];   // 烘的時候由低到高排序
            return true;
        }

        /// <summary>
        /// 登船：世界座標 p 在某個上船點 radius 內：
        ///   腳邊（3 格、高度差 2.5 m 內）就有甲板節點 → 用它；
        ///   否則用坡道頂（登船口）附近 RampSearch 格內、走得到目標的最低節點（坡道上 NavMesh 的起點）。
        ///   船上的 NavMesh 只鋪到坡道上半段，起點比地面高 17 m 左右；
        ///   上船後 ShipMove 會讓雜兵直線朝那個節點走、高度照比例升上去（坡道是直的斜面，剛好貼著爬）。
        /// 回傳 -1 = 還不能上船。
        /// </summary>
        public int TryBoard(float3 world, float radius)
        {
            const int RampSearch = 25;
            float3 l = ToLocal(world);
            for (int i = 0; i < DockCount; i++)
            {
                float3 d = Docks[i];
                float distSq = math.distancesq(l.xz, d.xz);
                if (distSq > radius * radius) continue;
                int n = NearestNode(l, 3, 2.5f);
                if (n >= 0) return n;
                n = LowestReachable(Tops[i].xz, RampSearch);
                if (n >= 0) return n;
            }
            return -1;
        }

        /// <summary>本地 xz 周圍 radius 格內，走得到目標、高度最低的節點（同高度取近的）。</summary>
        public int LowestReachable(float2 xz, int radius)
        {
            if (!TryColumnClamped(xz, out int2 c)) return -1;
            int best = -1;
            float bestScore = float.MaxValue;
            for (int dz = -radius; dz <= radius; dz++)
            for (int dx = -radius; dx <= radius; dx++)
            {
                int2 cc = c + new int2(dx, dz);
                if (math.any(cc < 0) || math.any(cc >= Dims)) continue;
                int col = cc.y * Dims.x + cc.x;
                for (int n = ColStart[col]; n < ColStart[col + 1]; n++)
                {
                    if (Cost[n] == int.MaxValue) continue;
                    float score = Height[n] + (math.abs(dx) + math.abs(dz)) * Cell * 0.01f;
                    if (score < bestScore) { bestScore = score; best = n; }
                }
            }
            return best;
        }

        /// <summary>節點那一格的中心（本地 xz）。</summary>
        public float2 CellCenter(int node) => CellMin(node) + Cell * 0.5f;

        private bool TryColumnClamped(float2 local, out int2 cell)
        {
            cell = (int2)math.floor((local - Origin) / Cell);
            // 稍微在格子外（坡道底端、登船口）也可以，搜尋半徑會涵蓋回來
            return math.all(cell >= -4) && math.all(cell < Dims + 4);
        }
    }
}
