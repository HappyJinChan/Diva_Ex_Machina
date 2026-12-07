// Diva Ex Machina - 城市繪製（對應 Python：DEM_DrawCity.py 的 draw_city）
// 每棟建築一個 KitBuilder（之後各自合併成一個網格），建築之間的管線橋、地面格構塔另外一個。
using System.Collections.Generic;

namespace DivaExMachina.City10
{
    public static class DrawCity
    {
        /// <summary>closeDoors：不能進去的建築門一律關起來（Jin 2026-11-16）。</summary>
        public static KitBuilder DrawBuilding(IKit kit, CityBuilding bd, bool closeDoors = true)
        {
            KitBuilder b;
            if (bd.Kind == "factory") b = DrawMass.DrawShellMass(kit, (Shell)bd.Desc, bd.Ox, bd.Oy);
            else if (bd.Kind == "frame") b = DrawTower.DrawFrame(kit, (FrameTower)bd.Desc, bd.Ox, bd.Oy);
            else b = DrawTower.DrawTowers(kit, (TowerSet)bd.Desc, bd.Ox, bd.Oy);
            b.Finish();
            if (closeDoors) b.CloseDoors();
            if (bd.Kind != "factory")                        // Jin 2026-11-17：住宅、大廈大部分沒電，只剩屋頂的航空警示燈
            {
                b.LampsOff();
                b.Beacons();
            }
            return b;
        }

        /// <summary>桁架管線橋、地面格構塔。原點在城市 (0, 0)。</summary>
        public static KitBuilder DrawLinks(IKit kit, CityDesc city)
        {
            var b = new KitBuilder($"{city.Name}_Links_{city.Region.A}_{city.Region.B}", 0, 0, kit);
            foreach (var (x0, y0, x1, y1, z) in city.Links)
            {
                if (x1 - x0 > y1 - y0)
                {
                    for (int x = x0; x < x1; x += 10) b.Cell("TB-10", x, y0, z, 0);
                    foreach (double off in new[] { 3.0, 7.0 })
                        for (int x = x0; x < x1; x += 10) b.PutBasis("PP-10", new V3(x, y0 + off, z + 2.2), new V3(0, 1, 0), new V3(0, 0, 1));
                }
                else
                {
                    for (int y = y0; y < y1; y += 10) b.Cell("TB-10", x0, y, z, 1);
                    foreach (double off in new[] { 3.0, 7.0 })
                        for (int y = y0; y < y1; y += 10) b.PutBasis("PP-10", new V3(x0 + off, y, z + 2.2), new V3(0, 0, 1), new V3(1, 0, 0));
                }
            }
            foreach (var (cx, cy, h) in city.Masts)
            {
                for (int z = 0; z < h; z += 10) b.Put("LT-10", cx, cy, z);
                b.Put("LT-TOP", cx, cy, h);
            }
            b.Finish();
            return b;
        }

        /// <summary>單一座管線橋（第 i 座），原點在城市 (0, 0)；Unity 那邊每座一個物件。</summary>
        public static KitBuilder DrawLink(IKit kit, CityDesc city, int i)
        {
            var (x0, y0, x1, y1, z) = city.Links[i];
            var b = new KitBuilder($"Link_{x0}_{y0}", 0, 0, kit);
            if (x1 - x0 > y1 - y0)
            {
                for (int x = x0; x < x1; x += 10) b.Cell("TB-10", x, y0, z, 0);
                foreach (double off in new[] { 3.0, 7.0 })
                    for (int x = x0; x < x1; x += 10) b.PutBasis("PP-10", new V3(x, y0 + off, z + 2.2), new V3(0, 1, 0), new V3(0, 0, 1));
            }
            else
            {
                for (int y = y0; y < y1; y += 10) b.Cell("TB-10", x0, y, z, 1);
                foreach (double off in new[] { 3.0, 7.0 })
                    for (int y = y0; y < y1; y += 10) b.PutBasis("PP-10", new V3(x0 + off, y, z + 2.2), new V3(0, 0, 1), new V3(1, 0, 0));
            }
            b.Finish();
            return b;
        }

        /// <summary>單一座地面格構塔（第 i 座），原點在城市 (0, 0)。</summary>
        public static KitBuilder DrawMast(IKit kit, CityDesc city, int i)
        {
            var (cx, cy, h) = city.Masts[i];
            var b = new KitBuilder($"Mast_{cx}_{cy}", 0, 0, kit);
            for (int z = 0; z < h; z += 10) b.Put("LT-10", cx, cy, z);
            b.Put("LT-TOP", cx, cy, h);
            b.Finish();
            return b;
        }

        public static List<KitBuilder> Draw(IKit kit, CityDesc city)
        {
            var outl = new List<KitBuilder>();
            foreach (var bd in city.Buildings) outl.Add(DrawBuilding(kit, bd));
            outl.Add(DrawLinks(kit, city));
            return outl;
        }
    }
}
