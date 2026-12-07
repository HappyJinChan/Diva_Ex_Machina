// Diva Ex Machina - 房間內容繪製（對應 Python：DEM_Draw.py 的物件繪製、功能區、爬梯、drop_colliding）
// 讀 RoomLayout（房間在原點的座標），用積木和 PR- 道具蓋出機體物件（組裝塔、格納格、格納庫、貨架、堆場、機台、維修位、工具牆），
// 再把車道、物件、夾層當成已佔用，交給 Layout.Auto 排功能區。繪製用的亂數：Rng(crc32("房間 id:物件序號"))。
// 不用 UnityEngine。
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace DivaExMachina.City10
{
    public static class DrawRoom
    {
        public const double C = 10.0, U = 5.0;
        public static readonly Dictionary<string, string> DOOR = new Dictionary<string, string>
        { ["heavy"] = "W-HD-40_Open", ["light"] = "W-HD-20_Open", ["vehicle"] = "W-10-DR_Open", ["person"] = "W-10-PD_OP" };
        static readonly Dictionary<string, string> ORANGE = new Dictionary<string, string> { ["Steel"] = "Door" };
        static readonly Dictionary<string, V2> VEC = new Dictionary<string, V2>
        { ["S"] = new V2(0, -1), ["N"] = new V2(0, 1), ["W"] = new V2(-1, 0), ["E"] = new V2(1, 0) };
        public static readonly List<string> WARN = new List<string>();

        static double Face(V2 v) { return LayoutKit.Face(v.X, v.Y); }

        // ---- CRC32（zlib.crc32）-----------------------------------------------------------------
        static uint[] crcTable;
        public static uint Crc32(string s)
        {
            if (crcTable == null)
            {
                crcTable = new uint[256];
                for (uint i = 0; i < 256; i++)
                {
                    uint c = i;
                    for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                    crcTable[i] = c;
                }
            }
            uint crc = 0xFFFFFFFFu;
            foreach (var bt in Encoding.UTF8.GetBytes(s)) crc = crcTable[(crc ^ bt) & 0xFF] ^ (crc >> 8);
            return crc ^ 0xFFFFFFFFu;
        }

        public static void RailsIn(KitBuilder b, V2 P, V2 Q, V2 inside, double z)
        {
            double c = (Q.X - P.X) * (inside.Y - P.Y) - (Q.Y - P.Y) * (inside.X - P.X);
            if (c > 0) b.Rails(P, Q, z); else b.Rails(Q, P, z);
        }

        static (int i, int j) PortOrigin(CellRect r, string side, int at, out V2 t, out V2 n)
        {
            switch (side)
            {
                case "S": t = new V2(1, 0); n = new V2(0, 1); return (r.I0 + at, r.J0);
                case "N": t = new V2(1, 0); n = new V2(0, -1); return (r.I0 + at, r.J1 - 1);
                case "W": t = new V2(0, 1); n = new V2(1, 0); return (r.I0, r.J0 + at);
                default: t = new V2(0, 1); n = new V2(-1, 0); return (r.I1 - 1, r.J0 + at);
            }
        }

        // ---- 功能區（交給 Layout.Auto）---------------------------------------------------------
        static readonly Dictionary<string, (int racks, bool maint, bool machine)> PROG = new Dictionary<string, (int, bool, bool)>
        {
            ["assembly"] = (0, true, true), ["hangar"] = (0, true, false), ["bigbay"] = (0, true, true),
            ["warehouse"] = (2, false, false), ["machine"] = (0, false, true), ["maint"] = (1, true, false),
        };
        static bool Big(string kind) { return kind == "tarasque" || kind == "heavy" || kind == "light"; }

        /// <summary>room、lay 都是平移到原點的資料。extra：夾層柱、樓梯塔、坡道、打通那一面（房間內公尺座標）。</summary>
        public static Layout DrawFunctions(KitBuilder b, Room room, RoomLayout lay, List<(double, double, double, double, string)> extra)
        {
            var R = room.Rect;
            double W = R.W * C, D = R.D * C;
            double top = (room.K + room.H) * U;
            var (walls, loop) = LayoutKit.RectWalls(W, D);
            var widx = new Dictionary<string, int> { ["S"] = 0, ["E"] = 1, ["N"] = 2, ["W"] = 3 };
            var doors = new List<LDoor>();
            foreach (var p in room.Ports)
            {
                if (!widx.ContainsKey(p.Side) || p.K != room.K) continue;
                double s0 = p.At * C, s1 = (p.At + p.Span) * C;
                if (Big(p.Kind)) doors.Add(new LDoor { Kind = "hangar", Wall = widx[p.Side], S0 = s0, S1 = s1, Top = Pass.Info[p.Kind].h });
                else doors.Add(new LDoor { Kind = "door", Wall = widx[p.Side], S0 = s0, S1 = s1, Top = p.Kind == "vehicle" ? 6.0 : 3.8 + p.Sill / 100.0 });
            }
            var blocks = new List<(double, double, double, double, string)>();
            foreach (var it in lay.Items)
                foreach (var r in it.Solid)
                    blocks.Add((r.I0 * C - R.I0 * C, r.J0 * C - R.J0 * C, r.I1 * C - R.I0 * C, r.J1 * C - R.J0 * C, "block"));
            foreach (var kv in lay.Lane)
            {
                var (i, j) = kv.Key;
                blocks.Add(((i - R.I0) * C, (j - R.J0) * C, (i - R.I0 + 1) * C, (j - R.J0 + 1) * C, Big(kv.Value) ? "corr:hangar" : "corr:lane"));
            }
            foreach (var (r, k) in lay.Platforms)
                blocks.Add(((r.I0 - R.I0) * C, (r.J0 - R.J0) * C, (r.I1 - R.I0) * C, (r.J1 - R.J0) * C, "block"));
            foreach (var cn in lay.Connectors)
            {
                var r = cn.Rect;
                blocks.Add(((r.I0 - R.I0) * C, (r.J0 - R.J0) * C, (r.I1 - R.I0) * C, (r.J1 - R.J0) * C, "stair"));
            }
            if (extra != null) blocks.AddRange(extra);
            var pr = PROG[room.Kind];
            var L = new Layout(b, walls, doors, LayoutKit.GridCells((int)W, (int)D), new List<List<(int, int)>> { loop }, blocks,
                               Crc32(room.Id), room.K * U, room.Id);
            bool hasBig = doors.Any(d => d.Kind == "hangar");
            Layout.Auto(L, new LayoutProg
            {
                StagingNear = hasBig ? "corr:hangar" : "corr", Racks = pr.racks, Maint = pr.maint, Machine = pr.machine,
                Ceiling = new CeilSpec { Z = top - KitBuilder.SLAB, Axis = W >= D ? 0 : 1, BeamBottom = top - KitBuilder.SLAB },
            });
            return L;
        }

        // ---- 內容物 -------------------------------------------------------------------------------
        public static void DrawDock(KitBuilder b, RoomItem it)
        {
            var r = it.Rect;
            string ax = (string)it.Meta["axis"];
            double Lm = (ax == "y" ? r.D : r.W) * C;
            double Wm = (ax == "y" ? r.W : r.D) * C;
            double top = it.H * U;
            double z0 = it.K * U;
            V2 W(double u, double v) { return ax == "y" ? new V2(r.I0 * C + v, r.J0 * C + u) : new V2(r.I0 * C + u, r.J0 * C + v); }
            double rot = ax == "y" ? 90 : 0;
            var us = Py.RangeList(0, (int)Lm + 1, 20);
            if (us[us.Count - 1] != Lm) us.Add((int)Lm);
            foreach (var (v, inward) in new[] { (0.0, 1), (Wm, -1) })
            {
                foreach (var u in us) { var p = W(u, v); b.Pillar(p.X, p.Y, z0, top, large: true); }
                foreach (var z in Py.Range(20, (int)top + 1, 20)) b.Beams(W(0, v), W(Lm, v), z0 + z - KitBuilder.SLAB - 0.45, large: true);
                foreach (var z in Py.Range(0, (int)top, 20))
                    for (int k = 0; k + 1 < us.Count; k++)
                        if (us[k + 1] - us[k] == 20)
                        {
                            var p = W(us[k], v); var q = W(us[k + 1], v);
                            b.Put("B-D20-H20", p.X, p.Y, z0 + z, rot);
                            b.Put("B-D20-H20", q.X, q.Y, z0 + z, rot + 180);
                        }
                foreach (var z in new[] { 20, 40, 60 })
                {
                    if (z >= top) continue;
                    foreach (var u in Py.Range(0, (int)Lm, 10))
                    {
                        var c0 = W(u, inward > 0 ? v : v - 10); var c1 = W(u + 10, inward > 0 ? v + 10 : v);
                        b.Cell("F-SQ", Math.Min(c0.X, c1.X), Math.Min(c0.Y, c1.Y), z0 + z, 0);
                    }
                    RailsIn(b, W(0, v + 10 * inward), W(Lm, v + 10 * inward), W(Lm / 2, v + 5 * inward), z0 + z);
                }
            }
            foreach (var g in new[] { Wm / 2 - 3, Wm / 2 + 3 })
            {
                var p = W(0, g); var q = W(Lm, g);
                b.RodLine(new V3(p.X, p.Y, z0 + 0.15), new V3(q.X, q.Y, z0 + 0.15), ov: ORANGE);
            }
            foreach (var (uEnd, sgn) in new[] { (0.0, 1), (Lm, -1) })
            {
                var c = W(uEnd + sgn * 4.0, Wm - 14.0);
                var fv = W(uEnd + sgn * 5.0, Wm - 14.0) - c;
                fv = sgn > 0 ? -fv : fv;
                double rr = Face(fv);
                b.Put("PR-FX06", c.X, c.Y, z0, rr);
                foreach (var k in new[] { -2.4, 2.4 })
                {
                    var q = c + W(0, k) - W(0, 0) - fv * 1.8;
                    b.Put("PR-CT03", q.X, q.Y, z0, rr);
                }
                foreach (var v in new[] { 12.0, Wm - 12.0 })
                {
                    var q = W(uEnd + sgn * 1.0, v);
                    b.Put("PR-SF04", q.X, q.Y, z0, 0);
                }
            }
        }

        static (V2 P, V2 Q, V2 dp) Front(RoomItem it)
        {
            var r = it.Rect;
            double x0 = r.I0 * C, y0 = r.J0 * C, x1 = r.I1 * C, y1 = r.J1 * C;
            switch (it.Face)
            {
                case "S": return (new V2(x0, y0), new V2(x1, y0), new V2(0, 1));
                case "N": return (new V2(x0, y1), new V2(x1, y1), new V2(0, -1));
                case "W": return (new V2(x0, y0), new V2(x0, y1), new V2(1, 0));
                default: return (new V2(x1, y0), new V2(x1, y1), new V2(-1, 0));
            }
        }

        static string Key2(string tag, double x, double y) { return tag + Math.Round(x, 2).ToString("R") + "," + Math.Round(y, 2).ToString("R"); }

        /// <summary>堆疊格納格。ceil：房間天花（樓板）高度，絕對；格納格頂端比天花低就在頂上加一層樓板
        /// （不然最上面一層只有斜撐、沒有平台，2026-11-19，Jin），頂到天花的不加。</summary>
        public static void DrawCells(KitBuilder b, RoomItem it, HashSet<string> done, double? ceil = null)
        {
            var (P, Q, dp) = Front(it);
            var d = (Q - P).Normalized();
            int n = (int)PyMath.Round((Q - P).Length / C);
            int depth = it.Face == "S" || it.Face == "N" ? it.Rect.D : it.Rect.W;
            double rotD = Math.Atan2(dp.Y, dp.X) * 180.0 / Math.PI;
            double z0 = it.K * U;
            var cols = new List<bool>();
            for (int i = 0; i <= n; i++)
            {
                var p = P + d * C * i;
                string key = Key2("col", p.X, p.Y);
                cols.Add(!done.Contains(key));
                done.Add(key);
            }
            foreach (var lv in Py.Range(0, (int)(it.H * U), 10))
            {
                double z = z0 + lv;
                for (int i = 0; i <= n; i++)
                {
                    var p = P + d * C * i;
                    if (cols[i]) b.Pillar(p.X, p.Y, z, 10);
                    if (i < n) b.Put("B-D10", p.X, p.Y, z, rotD);
                    if (i < n && lv > 0)
                        for (int k = 0; k < depth; k++)
                        {
                            var c = p + dp * C * k;
                            var e = c + d * C + dp * C;
                            b.Cell("F-SQ", Math.Min(c.X, e.X), Math.Min(c.Y, e.Y), z, 0);
                        }
                }
                b.Beams(P, Q, z + 10 - 0.15);
            }
            double top = z0 + it.H * U;
            if (ceil != null && top < ceil.Value - 0.5)
                for (int i = 0; i < n; i++)
                {
                    var p = P + d * C * i;
                    for (int k = 0; k < depth; k++)
                    {
                        var c = p + dp * C * k;
                        var e = c + d * C + dp * C;
                        b.Cell("F-SQ", Math.Min(c.X, e.X), Math.Min(c.Y, e.Y), top, 0);
                    }
                }
            for (int i = 0; i <= n; i++)
                if (cols[i])
                {
                    var p = P + d * C * i - dp * 0.9;
                    b.Put("PR-SF04", p.X, p.Y, z0, 0);
                }
        }

        // 維修升降平台 PR-ST06 的電纜在背面（局部 y = 0）、末端約 (1.5, 0, 4.1)，原本設計是背貼牆接進牆裡。
        // 有牆就貼牆；沒牆就在電纜末端立一根電源柱 PR-PWR（2026-11-19，Jin）。跟 Python 的 DEM_BuildingKit.lift / DEM_Draw.back_on_wall 對應。
        public static readonly (double x, double y) PWR_AT = (1.5, 0.6);
        static readonly Dictionary<string, string> BACK = new Dictionary<string, string> { ["S"] = "N", ["N"] = "S", ["W"] = "E", ["E"] = "W" };

        /// <summary>物件背面（正面的對邊）是不是貼著房間的牆：背面那條邊在房間邊上，而且那一面不是打通的（open）。</summary>
        public static bool BackOnWall(RoomItem it, CellRect R, IList<string> open)
        {
            string back = BACK[it.Face];
            var r = it.Rect;
            bool on = back == "N" ? r.J1 == R.J1 : back == "S" ? r.J0 == R.J0 : back == "E" ? r.I1 == R.I1 : r.I0 == R.I0;
            return on && (open == null || !open.Contains(back));
        }

        /// <summary>放一台維修升降平台。wall = 背面（電纜那一側）貼著牆；沒貼牆就在電纜末端放一根電源柱。</summary>
        public static void Lift(KitBuilder b, double x, double y, double z, double rot, bool wall)
        {
            b.Put("PR-ST06", x, y, z, rot);
            if (!wall)
            {
                var (px, py) = LayoutKit.Xform(x, y, rot, PWR_AT.x, PWR_AT.y);
                b.Put("PR-PWR", px, py, z, rot);
            }
        }

        public static void DrawBay(KitBuilder b, RoomItem it, HashSet<string> done, CellRect R, IList<string> open = null)
        {
            var (P, Q, dp) = Front(it);
            var d = (Q - P).Normalized();
            double depth = (it.Face == "S" || it.Face == "N" ? it.Rect.D : it.Rect.W) * C;
            double H = it.H * U;
            double z0 = it.K * U;
            foreach (var e in new[] { P, Q })
            {
                var A = e; var Bp = e + dp * depth;
                string key = $"bay{PyMath.Round(A.X)},{PyMath.Round(A.Y)},{PyMath.Round(Bp.X)},{PyMath.Round(Bp.Y)}";
                bool onEdge = (Math.Abs(A.X - Bp.X) < 0.01 && Math.Min(Math.Abs(A.X - R.I0 * C), Math.Abs(A.X - R.I1 * C)) < 0.01) ||
                              (Math.Abs(A.Y - Bp.Y) < 0.01 && Math.Min(Math.Abs(A.Y - R.J0 * C), Math.Abs(A.Y - R.J1 * C)) < 0.01);
                if (onEdge)
                {
                    // 房間打通（open）的那一面沒有牆：照樣畫隔牆，不然頭頂的吊架一邊浮空（2026-11-19，Jin）
                    string sd = Math.Abs(A.X - Bp.X) < 0.01 ? (Math.Abs(A.X - R.I0 * C) < 0.01 ? "W" : "E")
                                                            : (Math.Abs(A.Y - R.J0 * C) < 0.01 ? "S" : "N");
                    if (open == null || !open.Contains(sd)) continue;
                }
                // 隔牆蓋滿 H（2026-11-19 修正，Jin：之前蓋 H − SLAB，19.8 m 只蓋到 15 m，頭頂的吊架浮在牆頂上 4.6 m）
                if (!done.Contains(key)) { done.Add(key); b.Walls(A, Bp, z0, H); }
            }
            var r = it.Rect;
            double x0 = r.I0 * C, y0 = r.J0 * C;
            double zc = z0 + H - KitBuilder.SLAB - 0.15;
            if (it.Face == "S" || it.Face == "N")
            {
                foreach (var xx in Py.Range((int)x0, (int)(r.I1 * C), 20))
                    for (int k = 0; k < r.D; k++)
                        foreach (var nm in new[] { "B-C20_R", "B-C20_L" }) b.Put(nm, xx, y0 + C * k, zc, 0);
            }
            else
            {
                foreach (var yy in Py.Range((int)y0, (int)(r.J1 * C), 20))
                    for (int k = 0; k < r.W; k++)
                        foreach (var nm in new[] { "B-C20_R", "B-C20_L" }) b.Put(nm, x0 + C * (k + 1), yy, zc, 90);
            }
            var mid = (P + Q) / 2;
            foreach (var off in new[] { -3, 3 })
            {
                var a = mid + d * off;
                var e = a + dp * (depth - 1);
                b.RodLine(new V3(a.X, a.Y, z0 + 0.15), new V3(e.X, e.Y, z0 + 0.15), ov: ORANGE);
            }
            var f = -dp;
            double rot = Face(f);
            double Wb = (Q - P).Length;
            foreach (var (e, sgn) in new[] { (P, 1), (Q, -1) })
            {
                var q = e + d * sgn * 1.3 + dp * 1.0;
                b.Put("PR-SF02", q.X, q.Y, z0, LayoutKit.Face(-d.X * sgn, -d.Y * sgn) + (sgn > 0 ? 45 : -45));
                q = e + d * sgn * 1.3 + dp * 3.0;
                b.Put("PR-SF04", q.X, q.Y, z0, 0);
            }
            var q2 = P + d * 2.2 + dp * 5.0;
            b.Put("PR-FX06", q2.X, q2.Y, z0, LayoutKit.Face(d.X, d.Y));
            q2 = P + d * 2.2 + dp * 8.5;
            b.Put("PR-CT03", q2.X, q2.Y, z0, LayoutKit.Face(d.X, d.Y));
            if (Wb >= 40)
            {
                // 庫位後面有牆：電纜那側背貼牆；沒牆（格納庫只有兩側隔牆）：留在離後緣 4 m，配電源柱
                bool wall = BackOnWall(it, R, open);
                q2 = mid + dp * (wall ? depth - KitBuilder.T : depth - 4.0);
                Lift(b, q2.X, q2.Y, z0, rot, wall);
                q2 = mid + d * 6.0 + dp * (depth - 1.2);
                b.Put("PR-CT04", q2.X, q2.Y, z0, rot);
            }
        }

        static (V2 o, V2 t, double L, V2 f, double D) LongAxis(RoomItem it)
        {
            var r = it.Rect;
            var f = VEC[it.Face];
            if (it.Face == "E" || it.Face == "W")
                return (new V2(r.I0 * C + r.W * C / 2, r.J0 * C), new V2(0, 1), r.D * C, f, r.W * C);
            return (new V2(r.I0 * C, r.J0 * C + r.D * C / 2), new V2(1, 0), r.W * C, f, r.D * C);
        }

        /// <summary>這個位置有多常被用到（0～1）：離出入口越遠越少用。Python 這裡用 mathutils.Vector（單精度），照樣用 float 算。</summary>
        static double Usage(RoomItem it, V2 o, V2 t, double s)
        {
            if (!it.Meta.TryGetValue("access", out var acc)) return 0.8;
            string side = (string)acc;
            float fs = (float)s;
            float qx = (float)((float)o.X + (float)((float)t.X * fs));
            float qy = (float)((float)o.Y + (float)((float)t.Y * fs));
            var r = it.Rect;
            double edge = side == "S" ? r.J0 * C : side == "N" ? r.J1 * C : side == "W" ? r.I0 * C : r.I1 * C;
            int v0 = it.Meta.TryGetValue("v0", out var vv) ? Convert.ToInt32(vv) : 0;
            double dist = Math.Abs((side == "S" || side == "N" ? (double)qy : qx) - edge) / C + v0;
            return Math.Max(0.25, Math.Min(0.95, 0.95 - 0.09 * dist));
        }

        static readonly char[] ABCE = "ABCE".ToCharArray(), ABC = "ABC".ToCharArray(), ABCEE = "ABCEE".ToCharArray();

        public static void DrawRack(KitBuilder b, RoomItem it, Rng rng, HashSet<string> done, CellRect R = null)
        {
            var (o, t, L, f, D) = LongAxis(it);
            if (R != null)
                foreach (int sgn in new[] { 1, -1 })
                {
                    var edge = o + f * sgn * D / 2;
                    if ((Math.Abs(f.X) > 0.5 && Math.Min(Math.Abs(edge.X - R.I0 * C), Math.Abs(edge.X - R.I1 * C)) < 0.01) ||
                        (Math.Abs(f.Y) > 0.5 && Math.Min(Math.Abs(edge.Y - R.J0 * C), Math.Abs(edge.Y - R.J1 * C)) < 0.01))
                        o = o - f * sgn * 0.3;
                }
            double z0 = it.K * U;
            int n = (int)PyMath.FloorDiv(L - 1.0, 12.4);
            if (n == 0) { DrawYard(b, it, rng, "pallet"); return; }
            double start = (L - n * 12.4) / 2 + 6.2;
            foreach (var (sgn, s_) in new[] { (1, start - 6.2 - 0.6), (-1, start + 12.4 * (n - 1) + 6.2 + 0.6) })
            {
                foreach (int side in new[] { 1, -1 })
                {
                    var q = o + t * s_ + f * side * 3.4;
                    b.Put("PR-SF02", q.X, q.Y, z0, LayoutKit.Face(-t.X * sgn + f.X * side, -t.Y * sgn + f.Y * side));
                }
                var q2 = o + t * (s_ - sgn * 0.8);
                string key = "post" + Math.Round(q2.X, 1).ToString("R") + "," + Math.Round(q2.Y, 1).ToString("R");
                if (!done.Contains(key)) { done.Add(key); b.Put("PR-SF04", q2.X, q2.Y, z0, 0); }
            }
            for (int i = 0; i < n; i++)
                foreach (int sgn in new[] { 1, -1 })
                {
                    var c = o + t * (start + 12.4 * i) + f * sgn * 1.9;
                    double rot = LayoutKit.Face(f.X * sgn, f.Y * sgn);
                    b.Put("PR-ST10", c.X, c.Y, z0, rot);
                    double fill = Usage(it, o, t, start + 12.4 * i) * (0.7 + rng.Unit() * 0.5);
                    foreach (var bay in LayoutKit.RACK_BAYS)
                        for (int li = 0; li < LayoutKit.RACK_LEVELS.Length; li++)
                        {
                            double lz = LayoutKit.RACK_LEVELS[li];
                            foreach (var lx in bay)
                                if (rng.Chance(fill * new[] { 1.0, 0.75, 0.45 }[li]))
                                {
                                    var (wx, wy) = LayoutKit.Xform(c.X, c.Y, rot, lx, 0);
                                    LayoutKit.PalletLoad(b, rng.Choice(ABCE), wx, wy, z0 + lz + (lz != 0 ? 0.12 : 0), rot);
                                }
                        }
                }
        }

        public static void DrawYard(KitBuilder b, RoomItem it, Rng rng, string variant = null)
        {
            var (o, t, L, f, D) = LongAxis(it);
            double z0 = it.K * U;
            variant = variant ?? (it.Meta.TryGetValue("variant", out var vr) ? (string)vr : "pallet");
            double rot = Face(f);
            double s = 0.8 + rng.Unit() * 1.5;
            while (s < L - 1.5)
            {
                double u = Usage(it, o, t, s);
                if (!rng.Chance(u)) { s += 1.5 + rng.Unit() * 2.5; continue; }
                double side = rng.Unit() * 1.2 - 0.6;
                var c = o + t * s + f * side;
                if (variant == "barrel")
                {
                    int ni = rng.Range(2, u > 0.6 ? 4 : 3), nj = rng.Range(2, 3);
                    ni = Math.Min(ni, (int)PyMath.FloorDiv(L - 0.4 - s, 0.68));
                    if (ni < 1) break;
                    for (int i = 0; i < ni; i++)
                        for (int j = 0; j < nj; j++)
                        {
                            if (rng.Chance(0.12 + (1 - u) * 0.2)) continue;
                            var q = c + t * (i * 0.68 + rng.Unit() * 0.06) + f * ((j - (nj - 1) / 2.0) * 0.68);
                            b.Put("PR-CT07", q.X, q.Y, z0, rng.Range(0, 359));
                        }
                    s += ni * 0.68 + 1.4 + rng.Unit() * 1.6;
                }
                else if (variant == "crate")
                {
                    int nk = Math.Min(rng.Range(1, 2), (int)PyMath.FloorDiv(L - 1.9 - s, 2.0) + 1);
                    if (nk < 1) break;
                    for (int k = 0; k < nk; k++)
                    {
                        var b0 = c + t * (k * 2.0);
                        foreach (var (lt, lf, lz) in new[] { (0.0, -0.45, 0.0), (0.0, 0.45, 0.0), (0.9, -0.45, 0.0), (0.9, 0.45, 0.0), (0.45, 0.0, 0.917) })
                        {
                            if (lz != 0 && !rng.Chance(u)) continue;
                            if (lz == 0 && rng.Chance(0.1)) continue;
                            var q = b0 + t * lt + f * lf;
                            b.Put("PR-CT01", q.X, q.Y, z0 + lz, rot + rng.Range(-5, 5));
                        }
                    }
                    s += 4.0 + rng.Unit() * 2.0;
                }
                else if (variant == "cage")
                {
                    int n = Math.Min(rng.Range(1, 3), (int)PyMath.FloorDiv(L - 0.2 - s, 2.25));
                    if (n < 1) break;
                    for (int k = 0; k < n; k++)
                    {
                        var q = c + t * (k * 2.25 + 1.0) + f * (rng.Unit() * 0.4 - 0.2);
                        b.Put(rng.Chance(u) ? "PR-CT12" : "PR-CT13", q.X, q.Y, z0, rot + rng.Range(-4, 4));
                    }
                    s += n * 2.25 + 1.0 + rng.Unit() * 2.0;
                }
                else
                {
                    int n = Math.Min(rng.Range(1, 3), (int)PyMath.FloorDiv(L - 0.3 - s, 1.35));
                    if (n < 1) break;
                    for (int k = 0; k < n; k++)
                        foreach (var lf in new[] { -0.9, 0.9 })
                        {
                            if (rng.Chance(0.2)) continue;
                            var q = c + t * (k * 1.35 + 0.7) + f * lf;
                            if (rng.Chance(0.08))
                            {
                                int hn = rng.Range(3, 8);
                                for (int h = 0; h < hn; h++)
                                    b.Put("PR-CT14", q.X, q.Y, z0 + h * LayoutKit.PALLET_TOP, rot + 90 + rng.Range(-3, 3));
                            }
                            else
                            {
                                char kind = rng.Choice(u > 0.5 ? ABC : ABCEE);
                                LayoutKit.PalletLoad(b, kind, q.X, q.Y, z0, rot + 90 + rng.Range(-3, 3));
                            }
                        }
                    s += n * 1.35 + 1.0 + rng.Unit() * 2.0;
                }
            }
        }

        static readonly Dictionary<string, string[]> MACHINE_SETS = new Dictionary<string, string[]>
        {
            ["generator"] = new[] { "generator", "generator", "tank" },
            ["battery"] = new[] { "battery", "battery", "transformer" },
            ["transformer"] = new[] { "transformer", "transformer", "battery" },
            ["tank"] = new[] { "tank", "tank", "generator" },
        };

        public static void DrawMachine(KitBuilder b, RoomItem it, Rng rng)
        {
            var (o, t, L, f, D) = LongAxis(it);
            double z0 = it.K * U;
            double rot = Face(f);
            var pool = MACHINE_SETS[it.Meta.TryGetValue("variant", out var vr) ? (string)vr : "generator"];
            for (int i = 0; i < (int)PyMath.FloorDiv(L, C); i++)
            {
                if (rng.Chance(0.12)) continue;
                string v = rng.Choice(pool);
                var c0 = o + t * (C * i + 5.0);
                var c = c0 + t * (rng.Unit() * 1.6 - 0.8);
                bool pulled = rng.Chance(0.12);
                if (pulled) c = c + f * 2.0;
                if (v == "generator")
                {
                    b.Put("PR-MC01", c.X, c.Y, z0, rot + (pulled ? rng.Range(-6, 6) : 0));
                    var q = c + t * 3.6 - f * 2.0;
                    b.Put("PR-MC06", q.X, q.Y, z0, rot);
                }
                else if (v == "battery")
                {
                    foreach (var lt in rng.Chance(0.7) ? new[] { -2.3, 2.3 } : new[] { 0.0 })
                    {
                        var q = c + t * lt;
                        b.Put("PR-MC02", q.X, q.Y, z0, rot);
                    }
                }
                else if (v == "transformer")
                {
                    var lts = new[] { -3, -1, 1, 3 };
                    int cnt = rng.Range(2, 4);
                    for (int k = 0; k < cnt; k++)
                    {
                        var q = c + t * lts[k] - f * 1.5;
                        b.Put("PR-MC06", q.X, q.Y, z0, rot);
                    }
                    var q2 = c + f * 1.0;
                    b.Put("PR-CT03", q2.X, q2.Y, z0, rot);
                }
                else
                {
                    b.Put("PR-MC04", c.X, c.Y, z0, rot);
                    if (rng.Chance(0.6)) { var q = c - f * 2.5; b.Put("PR-MC05", q.X, q.Y, z0, rot); }
                }
                if (pulled)
                {
                    var q = c + f * 2.6 + t * 1.0;
                    b.Put("PR-CT02", q.X, q.Y, z0, rot + rng.Range(-25, 25));
                    q = c + f * 3.2 - t * 3.0;
                    b.Put("PR-LT01", q.X, q.Y, z0, LayoutKit.Face(t.X - f.X, t.Y - f.Y) + 180);
                }
                else if (rng.Chance(0.3))
                {
                    var q = c + t * 3.6 + f * 2.4;
                    b.Put("PR-CT02", q.X, q.Y, z0, rot + rng.Range(-20, 20));
                }
                foreach (var (lt, code) in new[] { (-4.3, "PR-CT03"), (4.3, "PR-CT05") })
                    if (rng.Chance(0.7)) { var q = c + t * lt - f * 3.6; b.Put(code, q.X, q.Y, z0, rot); }
                if (!pulled)
                    foreach (var lt in new[] { -4.6, 4.6 }) { var q = c0 + t * lt + f * 3.8; b.Put("PR-SF04", q.X, q.Y, z0, 0); }
            }
        }

        /// <summary>維修位。背面貼牆：升降平台推到牆邊，平台後面那兩個置物櫃不放；沒貼牆：配電源柱。</summary>
        public static void DrawService(KitBuilder b, RoomItem it, CellRect R = null, IList<string> open = null)
        {
            var (P, Q, dp) = Front(it);
            var d = (Q - P).Normalized();
            var f = -dp;
            double z0 = it.K * U;
            var mid = (P + Q) / 2;
            double rot = Face(f);
            bool wall = R != null && BackOnWall(it, R, open);
            double depth = (it.Face == "S" || it.Face == "N" ? it.Rect.D : it.Rect.W) * C;
            var c = mid + dp * (wall ? depth - KitBuilder.T : 13.0);
            Lift(b, c.X, c.Y, z0, rot, wall);
            foreach (var (lt, code) in new[] { (-7.5, "PR-CT04"), (-5.0, "PR-CT02"), (7.5, "PR-CT05") })
            {
                var q = mid + d * lt + dp * 17.5;
                b.Put(code, q.X, q.Y, z0, rot);
            }
            var q1 = mid + d * 6.0 + dp * 6.0;
            b.Put("PR-LT01", q1.X, q1.Y, z0, rot + 30);
            foreach (var (lu, lv, code, r) in new[] { (-7.0, 8.0, "PR-MC05", 90), (-7.5, 12.5, "PR-CT03", 90), (7.6, 12.0, "PR-ST01", -90),
                                                     (7.6, 9.4, "PR-ST01", -90), (7.6, 2.8, "PR-CT12", 0), (-6.0, 3.0, "PR-CT02", 20),
                                                     (-4.8, 2.4, "PR-CT02", -10), (-6.0, 15.5, "PR-FX06", 90), (5.0, 2.0, "PR-SF04", 0),
                                                     (-1.0, 18.5, "PR-CT05", 0), (1.0, 18.5, "PR-CT05", 0), (-3.0, 6.0, "PR-LT01", 60) })
            {
                if (wall && lv == 18.5) continue;                 // 升降平台推到牆邊，這兩個置物櫃的位置被平台佔掉
                var q = mid + d * lu + dp * lv;
                b.Put(code, q.X, q.Y, z0, rot + r);
            }
            for (int bi = 0; bi < 4; bi++)
            {
                var q = mid + d * (7.8 - 0.7 * (bi % 2)) + dp * (15.5 + 0.7 * (bi / 2));
                b.Put("PR-CT07", q.X, q.Y, z0, bi * 47);
            }
        }

        public static void DrawToolwall(KitBuilder b, RoomItem it)
        {
            var (o, t, L, f, D) = LongAxis(it);
            double z0 = it.K * U;
            double rot = Face(f);
            double s = 1.5;
            int n = 0;
            var codes = new[] { "PR-CT04", "PR-ST01", "PR-CT05", "PR-ST01" };
            while (s < L - 1.5)
            {
                var q = o + t * s - f * 3.0;
                b.Put(codes[n % 4], q.X, q.Y, z0, rot);
                s += 2.6;
                n++;
            }
        }

        const double STEP_H = 0.371, STEP_D = 0.73;

        public static double StepFlight(KitBuilder b, V2 topMid, V2 inward, V2 across, double rise, double zBase, double width = 4.0)
        {
            int n = Math.Max(1, PyMath.Round(rise / STEP_H));
            double hstep = rise / n;
            double tread = n > 1 ? Math.Min(STEP_D, 9.6 / n) : STEP_D;
            double rot = Face(inward);
            for (int j = 0; j < n; j++)
            {
                double top = rise - hstep * j;
                var c = topMid + inward * (tread * (j + 0.5));
                foreach (var w in width > 2.1 ? new[] { -width / 4, width / 4 } : new[] { 0.0 })
                {
                    var q = c + across * w;
                    var p = b.Put("PR-ST08", q.X, q.Y, zBase, rot);
                    p.Sy = tread / STEP_D;
                    p.Sz = top / STEP_H;
                }
            }
            return tread * n;
        }

        public static void DrawPlatformLadder(KitBuilder b, Room room, RoomLayout lay)
        {
            var R = room.Rect;
            var high = room.Ports.Where(p => p.IsWall && p.K > room.K).ToList();
            int cnt = Math.Min(high.Count, Math.Min(lay.Platforms.Count, lay.Connectors.Count));
            for (int idx = 0; idx < cnt; idx++)
            {
                var p = high[idx];
                var (pr, pk) = lay.Platforms[idx];
                var cn = lay.Connectors[idx];
                double z = pk * U;
                double x0 = pr.I0 * C, y0 = pr.J0 * C;
                b.Cell("F-SQ", x0, y0, z, 0);
                var (oi, oj) = PortOrigin(R, p.Side, p.At, out var t, out var nv);
                var ctr = new V2(x0 + 5, y0 + 5);
                var e0 = ctr + nv * 5 - t * 5;
                var e1 = ctr + nv * 5 + t * 5;
                RailsIn(b, e0, e1, ctr, z);
                var lc = new V2(cn.Rect.I0 * C + 5, cn.Rect.J0 * C + 5);
                bool onWall = (cn.Rect.I0, cn.Rect.J0) != (oi + (int)nv.X, oj + (int)nv.Y);
                V2 bse;
                double rot;
                if (onWall)
                {
                    bse = lc - nv * 5 + (ctr - lc).Normalized() * 4.2;
                    var s0 = ctr + (ctr - lc).Normalized() * 5 - nv * 5;
                    var s1 = ctr + (ctr - lc).Normalized() * 5 + nv * 5;
                    RailsIn(b, s0, s1, ctr, z);
                    rot = Face(nv);
                }
                else { bse = lc - nv * 4.6; rot = Face(nv); }
                double Ht = (pk - room.K) * U;
                if (Ht <= 5.0 + 1e-6)
                {
                    var toward = (ctr - lc).Normalized();
                    var across = new V2(-toward.Y, toward.X);
                    var topMid = ctr - toward * 5 - (onWall ? nv * 2.6 : new V2(0, 0));
                    StepFlight(b, topMid, -toward, across, Ht, room.K * U);
                    continue;
                }
                if (!onWall) WARN.Add($"{room.Id}：{p.Side}{p.At} 的爬梯在平台正前方");
                int k = Math.Max(1, PyMath.Round(Ht / 3.122));
                for (int i = 0; i < k; i++)
                {
                    var pc = b.Put("PR-ST02", bse.X, bse.Y, room.K * U + Ht * i / k, rot);
                    pc.Sz = Ht / k / 3.122;
                }
            }
        }

        // ---- 道具撞牆就拿掉 ----------------------------------------------------------------------
        static (double[] mn, double[] mx) BBox(KitBuilder b, Piece p)
        {
            var (bmn, bmx) = b.Kit.Bounds(p.Mesh);
            var M = p.Matrix();
            var mn = new[] { double.MaxValue, double.MaxValue, double.MaxValue };
            var mx = new[] { double.MinValue, double.MinValue, double.MinValue };
            for (int c = 0; c < 8; c++)
            {
                double x = (c & 1) != 0 ? bmx[0] : bmn[0], y = (c & 2) != 0 ? bmx[1] : bmn[1], z = (c & 4) != 0 ? bmx[2] : bmn[2];
                for (int r = 0; r < 3; r++)
                {
                    double v = M[r * 4] * x + M[r * 4 + 1] * y + M[r * 4 + 2] * z + M[r * 4 + 3];
                    if (v < mn[r]) mn[r] = v;
                    if (v > mx[r]) mx[r] = v;
                }
            }
            return (mn, mx);
        }

        static int FDiv10(double v) { return (int)Math.Floor(v / 10); }

        /// <summary>newPieces 裡的 PR- 道具，包圍盒跟牆（W-）或柱（P-、PL-、PX-）重疊超過 3 cm 就拿掉。</summary>
        public static void DropColliding(KitBuilder b, ICollection<Piece> newPieces)
        {
            var grid = new Dictionary<(int, int), List<(double[], double[])>>();
            foreach (var p in b.Pieces)
            {
                string n = p.Mesh;
                if (!(n.StartsWith("W-") || n.StartsWith("P-") || n.StartsWith("PL-") || n.StartsWith("PX-"))) continue;
                var (mn, mx) = BBox(b, p);
                for (int gx = FDiv10(mn[0] - b.Ox); gx <= FDiv10(mx[0] - b.Ox); gx++)
                    for (int gy = FDiv10(mn[1] - b.Oy); gy <= FDiv10(mx[1] - b.Oy); gy++)
                    {
                        if (!grid.TryGetValue((gx, gy), out var l)) grid[(gx, gy)] = l = new List<(double[], double[])>();
                        l.Add((mn, mx));
                    }
            }
            var gone = new List<Piece>();
            foreach (var p in b.Pieces)
            {
                if (!newPieces.Contains(p) || !p.Mesh.StartsWith("PR-")) continue;
                var (mn, mx) = BBox(b, p);
                bool hit = false;
                for (int gx = FDiv10(mn[0] - b.Ox); gx <= FDiv10(mx[0] - b.Ox) && !hit; gx++)
                    for (int gy = FDiv10(mn[1] - b.Oy); gy <= FDiv10(mx[1] - b.Oy) && !hit; gy++)
                        if (grid.TryGetValue((gx, gy), out var l))
                            foreach (var (a0, a1) in l)
                                if (Math.Min(mx[0], a1[0]) - Math.Max(mn[0], a0[0]) > 0.03 && Math.Min(mx[1], a1[1]) - Math.Max(mn[1], a0[1]) > 0.03 &&
                                    Math.Min(mx[2], a1[2]) - Math.Max(mn[2], a0[2]) > 0.03) { hit = true; break; }
                if (hit) gone.Add(p);
            }
            if (gone.Count > 0)
            {
                var gs = new HashSet<Piece>(gone);
                b.Pieces.RemoveAll(gs.Contains);
                WARN.Add($"{b.Name}：碰到牆或柱、拿掉的道具 {gone.Count} 件");
            }
        }
    }
}
