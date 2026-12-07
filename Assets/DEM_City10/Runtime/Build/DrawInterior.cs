// Diva Ex Machina - 建築內部繪製（對應 Python：DEM_DrawInterior.py）
// 外殼（DrawMass，加量體共用牆的內門、必要時打開主門、上鎖房間的外門關起來）＋ 隔間牆（打通的畫柱列）
// ＋ 每間沒上鎖的房：機體物件、爬梯、夾層支援樓 v2（20 m 一層、坡道、辦公室、樓梯塔、貓道）、天車、功能區。
// 不用 UnityEngine。用法：DrawInterior.Draw(kit, shell, plan, ox, oy, locked) → [KitBuilder]
using System;
using System.Collections.Generic;
using System.Linq;
using Cell = System.ValueTuple<int, int>;

namespace DivaExMachina.City10
{
    public static class DrawInterior
    {
        const double C = 10.0, U = 5.0;
        const double MEZZ_H = 20.0;
        const double SLAB = KitBuilder.SLAB, BLW = KitBuilder.BLW;
        static readonly Dictionary<string, string> CLOSED = new Dictionary<string, string>
        { ["heavy"] = "W-HD-40_Closed", ["light"] = "W-HD-20_Closed", ["vehicle"] = "W-10-DR_Closed", ["person"] = "W-10-PD_Closed" };
        static readonly Dictionary<string, string> CRANE = new Dictionary<string, string> { ["Steel"] = "Door" };
        static readonly Dictionary<string, string> CABLE = new Dictionary<string, string> { ["Steel"] = "Cable" };
        static readonly Dictionary<string, string> ROOF2FLOOR = new Dictionary<string, string> { ["Roof"] = "Floor" };

        // ---- 平移到原點 ------------------------------------------------------------------------
        /// <summary>把一間房的資料平移到原點（物件繪製和功能區都假設房間在原點）。回傳新的 Room 和 RoomLayout，原資料不動。</summary>
        public static RoomLayout Shifted(RoomLayout lay)
        {
            var R0 = lay.Room.Rect;
            int di = R0.I0, dj = R0.J0;
            var room = new Room(lay.Room.Id, lay.Room.Kind, R0.Shift(di, dj), lay.Room.K, lay.Room.H)
            { Ports = lay.Room.Ports, Open = lay.Room.Open };
            var L2 = new RoomLayout(room) { Main = lay.Main, MetaStops = lay.MetaStops, Crane = lay.Crane, Catwalk = lay.Catwalk };
            foreach (var it in lay.Items)
                L2.Items.Add(new RoomItem(it.Kind, it.Rect.Shift(di, dj), it.K, it.H, it.Face, it.Solid.Select(r => r.Shift(di, dj)).ToList(), it.Meta));
            foreach (var kv in lay.Lane) L2.Lane[(kv.Key.Item1 - di, kv.Key.Item2 - dj)] = kv.Value;
            foreach (var c in lay.Reserved) L2.Reserved.Add((c.Item1 - di, c.Item2 - dj));
            foreach (var a in lay.Aisles) L2.Aisles.Add((a.rect.Shift(di, dj), a.cls));
            foreach (var p in lay.Platforms) L2.Platforms.Add((p.rect.Shift(di, dj), p.k));
            foreach (var cn in lay.Connectors) L2.Connectors.Add(new RoomConnector(cn.Id, cn.Via, cn.Rect.Shift(di, dj), cn.K0, cn.K1, cn.Dir));
            foreach (var d in lay.Dead) L2.Dead.Add(d.Shift(di, dj));
            foreach (var bd in lay.Bands) L2.Bands.Add((bd.rect.Shift(di, dj), bd.side));
            foreach (var mz in lay.MezzList)
                L2.MezzList.Add(new Mezz
                {
                    Rect = mz.Rect.Shift(di, dj), Stair = mz.Stair.Shift(di, dj), Ramp = mz.Ramp?.Shift(di, dj), Side = mz.Side,
                    StairEnd = mz.StairEnd, RampUp = mz.RampUp, Floors = mz.Floors, Combat = mz.Combat,
                    Offices = mz.Offices.Select(o => (o.id, o.rect.Shift(di, dj), o.k)).ToList(),
                });
            L2.Center = lay.Center?.Shift(di, dj);
            return L2;
        }

        // ---- 小工具 ------------------------------------------------------------------------------
        static Func<double, double, V2> Frame(string side, double W, double D)
        {
            switch (side)
            {
                case "S": return (u, v) => new V2(u, v);
                case "N": return (u, v) => new V2(u, D - v);
                case "W": return (u, v) => new V2(v, u);
                default: return (u, v) => new V2(W - v, u);
            }
        }

        static (double x0, double y0, double x1, double y1) Box(Func<double, double, V2> f, double ua, double va, double ub, double vb)
        {
            var p = f(ua, va); var q = f(ub, vb);
            return (Math.Min(p.X, q.X), Math.Min(p.Y, q.Y), Math.Max(p.X, q.X), Math.Max(p.Y, q.Y));
        }

        static double Cross(V2 P, V2 Q, V2 inside) { return (Q.X - P.X) * (inside.Y - P.Y) - (Q.Y - P.Y) * (inside.X - P.X); }

        /// <summary>任意長度的一段欄杆，身在 inside 那一側（10 m 的倍數用 Rails，零頭用縮放的 RL-10）。</summary>
        static void RailIn(KitBuilder b, V2 P, V2 Q, V2 inside, double z)
        {
            if ((Q - P).Length < 0.05) return;
            if (Cross(P, Q, inside) < 0) { var t = P; P = Q; Q = t; }
            double L = (Q - P).Length;
            if (Math.Abs(L / 10 - PyMath.Round(L / 10)) < 1e-6) { b.Rails(P, Q, z); return; }
            b.Put("RL-10", P.X, P.Y, z, Math.Atan2(Q.Y - P.Y, Q.X - P.X) * 180.0 / Math.PI).Sx = L / 10.0;
        }

        /// <summary>一道牆，牆身長在 inside 那一側；doorAt = 門靠近 P 端或 Q 端。</summary>
        static void WallIn(KitBuilder b, V2 P, V2 Q, V2 inside, double z, double H, string doorAt = null, string door = null, bool glass = false)
        {
            double c = Cross(P, Q, inside);
            int n = Math.Max(1, PyMath.Round((Q - P).Length / 10));
            int? seg = null;
            if (doorAt != null) seg = doorAt == "P" ? 0 : n - 1;
            if (c < 0)
            {
                var t = P; P = Q; Q = t;
                if (seg != null) seg = n - 1 - seg.Value;
            }
            b.Walls(P, Q, z, H, glass, door != null ? new List<(int, string)> { (seg ?? 0, door) } : null);
        }

        static void Slab(KitBuilder b, double x0, double y0, double x1, double y1, double z)
        {
            var p = b.PutBasis("F-SQ", new V3(x0, y0, z), new V3(1, 0, 0), new V3(0, 1, 0));
            p.Sx = (x1 - x0) / 10.0; p.Sy = (y1 - y0) / 10.0;
        }

        static void NarrowFlight(KitBuilder b, Func<double, double, V2> f, double uLo, double uHi, double va, double vb, double z, bool upPlus)
        {
            var Y = (f(uHi, va) - f(uLo, va)).Normalized() * (upPlus ? 1 : -1);
            var X = new V2(Y.Y, -Y.X);
            double startU = upPlus ? uLo : uHi;
            foreach (var vv in new[] { va, vb })
            {
                var o = f(startU, vv);
                var other = f(startU, vv == va ? vb : va);
                if ((other - o).Dot(X) > 0)
                {
                    b.PutBasis("S-N-H5-TH", new V3(o.X, o.Y, z), new V3(X.X, X.Y, 0), new V3(Y.X, Y.Y, 0));
                    return;
                }
            }
        }

        static bool UpBasis(V2 X, V2 Y) { return X.X * Y.Y - X.Y * Y.X < 0; }

        static void GapsRail(KitBuilder b, Func<double, double, V2> f, double u0, double u1, double v, List<(double a, double e)> gaps, V2 inside, double z)
        {
            var pts = new List<(double, double)>();
            double cur = u0;
            foreach (var (a, e) in gaps.OrderBy(g => g))
            {
                if (a > cur) pts.Add((cur, a));
                cur = Math.Max(cur, e);
            }
            if (cur < u1) pts.Add((cur, u1));
            foreach (var (a, e) in pts) RailIn(b, f(a, v), f(e, v), inside, z);
        }

        /// <summary>兩點之間一根鋼樑（縮放的 BL-10），截面置中在線上。</summary>
        static Piece Steel(KitBuilder b, V3 P0, V3 P1, double w = 0.5, double h = 0.5)
        {
            var X = (P1 - P0).Normalized();
            var Y = new V3(0, 0, 1).Cross(X);
            if (Y.Length < 1e-6) Y = new V3(0, 1, 0);
            Y = Y.Normalized();
            var p = b.PutBasis("BL-10", P0, X, Y);
            p.Sx = (P1 - P0).Length / 10.0; p.Sy = w / BLW; p.Sz = h / BLW;
            return p;
        }

        static Piece SlopeRail(KitBuilder b, V3 P, V3 Q, V2 inside)
        {
            var d = Q - P;
            var left = new V3(-d.Y, d.X, 0).Normalized();
            if (left.X * (inside.X - P.X) + left.Y * (inside.Y - P.Y) < 0)
            {
                var t = P; P = Q; Q = t;
                d = -d; left = -left;
            }
            var p = b.PutBasis("RL-10", P, d.Normalized(), left);
            p.Sx = d.Length / 10.0;
            return p;
        }

        // ---- 坡道 ------------------------------------------------------------------------------
        /// <summary>z0：房間地板高度（2026-11-19 修正：之前一律從 z = 0 畫，二樓以上的房間坡道會畫到地面層）。</summary>
        static (double la, double lb) DrawRamp(KitBuilder b, Func<double, double, V2> f, Mezz mz, bool ns, double z0)
        {
            var r = mz.Ramp;
            double ru0 = (ns ? r.I0 : r.J0) * C, ru1 = (ns ? r.I1 : r.J1) * C;
            bool plus = mz.RampUp == "+";
            var (la, lb) = plus ? (ru1 - 10, ru1) : (ru0, ru0 + 10);
            int sgn = plus ? 1 : -1;
            double uLo = plus ? ru0 : ru1;
            for (int s = 0; s < 2; s++)
            {
                double ul = uLo + 20 * s * sgn;
                double z = z0 + 10 * s;
                var D = (f(ul + sgn, 20) - f(ul, 20)).Normalized();
                var X = new V2(D.Y, -D.X);
                var o = f(ul, 20); var other = f(ul, 30);
                if ((other - o).Dot(X) < 0) o = other;
                b.PutBasis("R-SH-L20", new V3(o.X, o.Y, z - SLAB), new V3(X.X, X.Y, 0), new V3(D.X, D.Y, 0), ROOF2FLOOR);
            }
            double drop = SLAB + 0.3;
            var edge = new[] { 20.4, 29.6 };
            foreach (var v in edge)
            {
                var P = f(uLo, v); var Q = f(uLo + 40 * sgn, v);
                Steel(b, new V3(P.X, P.Y, z0 - drop), new V3(Q.X, Q.Y, z0 + 20 - drop), 0.5, 0.6);
            }
            foreach (var v in new[] { 20.0, 30.0 })
            {
                var P = f(uLo, v); var Q = f(uLo + 40 * sgn, v);
                SlopeRail(b, new V3(P.X, P.Y, z0), new V3(Q.X, Q.Y, z0 + 20), f(uLo, 25));
            }
            for (int k = 1; k < 4; k++)
            {
                double u = uLo + 10 * k * sgn;
                double zt = z0 + 5 * k - drop - 0.3;
                var pts = new List<V2>();
                foreach (var v in edge)
                {
                    var p = f(u, v);
                    Steel(b, new V3(p.X, p.Y, z0), new V3(p.X, p.Y, zt), 0.4, 0.4);
                    pts.Add(p);
                }
                Steel(b, new V3(pts[0].X, pts[0].Y, zt), new V3(pts[1].X, pts[1].Y, zt), 0.4, 0.4);
                if (k >= 2)
                    foreach (var v in edge)
                    {
                        var p0 = f(u - 10 * sgn, v); var p1 = f(u, v);
                        b.RodLine(new V3(p0.X, p0.Y, z0 + 0.2), new V3(p1.X, p1.Y, zt));
                    }
            }
            double far = plus ? lb : la;
            var bx = Box(f, la, 20, lb, 30);
            Slab(b, bx.x0, bx.y0, bx.x1, bx.y1, z0 + 20);
            var mid = f((la + lb) / 2, 25);
            var corners = new[] { f(la, 20.4), f(lb, 20.4), f(lb, 29.6), f(la, 29.6) };
            foreach (var c in corners) b.Pillar(c.X, c.Y, z0, 20 - SLAB);
            for (int i = 0; i < 4; i++)
            {
                var c0 = corners[i]; var c1 = corners[(i + 1) % 4];
                Steel(b, new V3(c0.X, c0.Y, z0 + 20 - drop), new V3(c1.X, c1.Y, z0 + 20 - drop), 0.5, 0.6);
            }
            foreach (var (P, Q) in new[] { (f(la, 29.6), f(lb, 29.6)), (f(far, 20.4), f(far, 29.6)) })
                foreach (var z in new[] { z0, z0 + 10.0 })
                {
                    b.RodLine(new V3(P.X, P.Y, z), new V3(Q.X, Q.Y, z + 10));
                    b.RodLine(new V3(Q.X, Q.Y, z), new V3(P.X, P.Y, z + 10));
                }
            RailIn(b, f(la, 30), f(lb, 30), mid, z0 + 20);
            RailIn(b, f(far, 20), f(far, 30), mid, z0 + 20);
            return (la, lb);
        }

        // ---- 夾層支援樓 v2 -------------------------------------------------------------------------
        static List<(double, double, double, double, string)> DrawMezz(KitBuilder b, Room room, Mezz mz, ICollection<string> locked, RoomLayout lay)
        {
            var R = room.Rect;
            double W = R.W * C, D = R.D * C;
            string side = mz.Side;
            var f = Frame(side, W, D);
            bool ns = side == "S" || side == "N";
            double u0 = (ns ? mz.Rect.I0 : mz.Rect.J0) * C, u1 = (ns ? mz.Rect.I1 : mz.Rect.J1) * C;
            double Ulen = ns ? W : D;
            double s0 = (ns ? mz.Stair.I0 : mz.Stair.J0) * C;
            // z0：房間地板高度。mz.Floors 是絕對高度，貓道高度（RoomGen 的 upper）是從房間地板算的。
            // 2026-11-19 修正（Jin 在 Sample21 發現）：之前柱子、樓梯、坡道一律從 z = 0 畫，二樓以上的房間（K > 0）
            // 樓梯塔會從地面層一路穿過樓板，坡道也畫到地面層、跟一樓的支援樓疊在一起。
            double z0 = room.K * U;
            var floors = mz.Floors.Select(k => k * U).ToList();
            double top = floors[floors.Count - 1];
            double? zc = lay.Catwalk;
            if (zc == 0) zc = null;
            if (zc != null) zc = z0 + zc.Value;
            double stop = zc ?? top;
            var extra = new List<(double, double, double, double, string)>();
            foreach (var u in Py.Range((int)u0, (int)u1 + 1, 10))
            {
                var p = f(u, 20);
                b.Pillar(p.X, p.Y, z0, top - z0);
                extra.Add((p.X - 0.6, p.Y - 0.6, p.X + 0.6, p.Y + 0.6, "block"));
            }
            int nFl = PyMath.Round((stop - z0) / U);
            var land = new Dictionary<double, (double la, double lb)>();
            var landOrder = new List<double>();
            for (int i = 0; i < nFl; i++)
            {
                double z = z0 + U * i;
                if (i % 2 == 0) { NarrowFlight(b, f, s0 + 3, s0 + 13, 20.5, 23.5, z, true); Land(z + U, (s0 + 13, s0 + 16)); }
                else { NarrowFlight(b, f, s0 + 3, s0 + 13, 24.0, 27.0, z, false); Land(z + U, (s0, s0 + 3)); }
            }
            void Land(double z, (double, double) v) { if (!land.ContainsKey(z)) landOrder.Add(z); land[z] = v; }
            foreach (var z in landOrder)
            {
                var (la, lb) = land[z];
                var bx = Box(f, la, 20, lb, 27);
                Slab(b, bx.x0, bx.y0, bx.x1, bx.y1, z);
                var mid = f((la + lb) / 2, 23.5);
                RailIn(b, f(la, 27), f(lb, 27), mid, z);
                double far = la == s0 + 13 ? lb : la;
                RailIn(b, f(far, 20), f(far, 27), mid, z);
                if (zc != null && z == zc.Value) RailIn(b, f(la + 2.4, 20), f(lb, 20), mid, z);
                else if (!floors.Contains(z)) RailIn(b, f(la, 20), f(lb, 20), mid, z);
                if (z == stop)
                {
                    // 只圍下一段樓梯原本要出發的那條車道；最後一段樓梯上來的那條要留開（2026-11-19 修正，Jin：之前整端圍起來擋住樓梯）
                    double near = far == lb ? la : lb;
                    if ((nFl - 1) % 2 == 0) RailIn(b, f(near, 23.75), f(near, 27), mid, z);
                    else RailIn(b, f(near, 20), f(near, 23.75), mid, z);
                }
            }
            foreach (var (u, v) in new[] { (s0, 27.0), (s0 + 16, 27.0), (s0 + 16, 20.0) })
            {
                var p = f(u, v);
                b.Pillar(p.X, p.Y, z0, stop - z0);
            }
            var sb = Box(f, s0, 20, s0 + 20, 30);
            extra.Add((sb.x0, sb.y0, sb.x1, sb.y1, "stair"));
            (double, double)? rampGap = null;
            if (mz.Ramp != null)
            {
                rampGap = DrawRamp(b, f, mz, ns, z0);
                var rb = Box(f, (ns ? mz.Ramp.I0 : mz.Ramp.J0) * C, 20, (ns ? mz.Ramp.I1 : mz.Ramp.J1) * C, 30);
                extra.Add((rb.x0, rb.y0, rb.x1, rb.y1, "stair"));
            }
            var officeK = new HashSet<int>(mz.Offices.Select(o => o.k));
            var fb = Box(f, u0, 0, u1, 20);
            foreach (var z in floors)
            {
                b.Fill(KitBuilder.Rect(fb.x0, fb.y0, fb.x1, fb.y1), z);
                b.Beams(f(u0, 20), f(u1, 20), z - SLAB - 0.15);
                var inside = f((u0 + u1) / 2, 10);
                var gaps = new List<(double, double)>();
                if (land.ContainsKey(z)) gaps.Add(land[z]);
                if (rampGap != null && z == floors[0]) gaps.Add(rampGap.Value);
                GapsRail(b, f, u0, u1, 20, gaps, inside, z);
                double vtop = officeK.Contains(PyMath.Round(z / U)) ? 10 : 0;
                foreach (var ue in new[] { u0, u1 })
                    if (0 < ue && ue < Ulen) RailIn(b, f(ue, vtop), f(ue, 20), inside, z);
            }
            var byFloor = new List<(int k, List<(string id, CellRect r)> offs)>();
            foreach (var (oid, r, k) in mz.Offices)
            {
                int ix = byFloor.FindIndex(x => x.k == k);
                if (ix < 0) { byFloor.Add((k, new List<(string, CellRect)>())); ix = byFloor.Count - 1; }
                byFloor[ix].offs.Add((oid, r));
            }
            foreach (var (k, offs) in byFloor)
            {
                double z = k * U;
                foreach (var (oid, r) in offs)
                {
                    double ua = (ns ? r.I0 : r.J0) * C, ub = (ns ? r.I1 : r.J1) * C;
                    var inside = f((ua + ub) / 2, 5);
                    WallIn(b, f(ua, 10), f(ub, 10), inside, z, MEZZ_H, "P", locked.Contains(oid) ? "W-10-H5-PD_Closed" : "W-10-H5-PD_Open", true);
                    foreach (var ue in new[] { ua, ub })
                        if (0 < ue && ue < Ulen && (ue == u0 || ue == u1 || ue == ua))
                            WallIn(b, f(ue, 0), f(ue, 10), f(ue + (ue == ua ? 5 : -5), 5), z, MEZZ_H);
                }
            }
            var busy = new List<(double a, double e)> { (s0, s0 + 20) };
            if (rampGap != null) busy.Add(rampGap.Value);
            var bays = Py.Range((int)u0, (int)u1, 10).Where(u => busy.All(be => u + 10 <= be.a || u >= be.e)).ToList();
            if (bays.Count > 0)
            {
                int ue = bays[0];
                double bestK = Math.Abs(ue + 5 - (s0 + 10));
                foreach (var u in bays) { double kk = Math.Abs(u + 5 - (s0 + 10)); if (kk > bestK) { bestK = kk; ue = u; } }
                var Pd = f(ue + 10, 20) - f(ue, 20);
                double rot = Math.Atan2(Pd.Y, Pd.X) * 180.0 / Math.PI;
                foreach (var z in Py.Range((int)z0, (int)top, 5))
                {
                    var p = f(ue, 20); var q = f(ue + 10, 20);
                    b.Put("B-D10-H5", p.X, p.Y, z, rot);
                    b.Put("B-D10-H5", q.X, q.Y, z, rot + 180);
                }
            }
            if (zc != null)
            {
                double zcv = zc.Value;
                double H = z0 + room.H * U;                     // 屋頂（樓板）高度，絕對
                var Xu = f(1, 0) - f(0, 0);
                var Yv = f(0, 1) - f(0, 0);
                int n = PyMath.Round(Ulen / 10);
                double sc = (Ulen - 0.6) / Ulen;
                bool flip = UpBasis(Xu, Yv);
                var Yc = flip ? -Yv : Yv;
                for (int i = 0; i < n; i++)
                {
                    double u = 0.3 + 10 * i * sc;
                    var o = f(u, flip ? 3.0 : 0.6);
                    b.PutBasis("CW-10", new V3(o.X, o.Y, zcv), new V3(Xu.X, Xu.Y, 0), new V3(Yc.X, Yc.Y, 0)).Sx = sc;
                }
                foreach (var u in Py.Range(10, (int)Ulen, 20))
                    foreach (var v in new[] { 0.65, 2.95 })
                    {
                        var p = f(u, v);
                        b.RodLine(new V3(p.X, p.Y, zcv + 0.12), new V3(p.X, p.Y, H - SLAB), ov: CABLE);
                    }
                var (la, lb) = land[zcv];
                var Xb = -Yv;
                bool flipb = UpBasis(Xb, Xu);
                var ob = f(flipb ? la + 2.4 : la, 20);
                var Yb = flipb ? -Xu : Xu;
                b.PutBasis("CW-10", new V3(ob.X, ob.Y, zcv), new V3(Xb.X, Xb.Y, 0), new V3(Yb.X, Yb.Y, 0)).Sx = 17.0 / 10.0;
                foreach (var v in new[] { 8.0, 16.0 })
                    foreach (var uu in new[] { la + 0.05, la + 2.35 })
                    {
                        var p = f(uu, v);
                        b.RodLine(new V3(p.X, p.Y, zcv + 0.12), new V3(p.X, p.Y, H - SLAB), ov: CABLE);
                    }
            }
            return extra;
        }

        // ---- 天車 --------------------------------------------------------------------------------
        static Piece Beam(KitBuilder b, V3 origin, V3 X, V3 Y, double L, double w, double h)
        {
            var p = b.PutBasis("BL-10", origin, X, Y, CRANE);
            p.Sx = L / 10.0; p.Sy = w / BLW; p.Sz = h / BLW;
            return p;
        }

        static void DrawCrane(KitBuilder b, Room room, RoomLayout lay)
        {
            var cr = lay.Crane;
            if (cr == null) return;
            var R = room.Rect;
            double W = R.W * C, D = R.D * C;
            bool axX = cr.Axis == "x";
            double La = axX ? W : D, Lc = axX ? D : W;
            V2 P(double a, double c) { return axX ? new V2(a, c) : new V2(c, a); }
            double zr = room.K * U + cr.Zr;                     // cr.Zr 從房間地板算（2026-11-19 修正：之前沒加房間地板高度）
            double zcb = zr - 1.2;
            var rots = axX ? (0.0, 180.0) : (-90.0, 90.0);
            foreach (var a in Py.Range(0, (int)La + 1, 10))
                foreach (var (c, rot) in new[] { (0.5, rots.Item1), (Lc - 0.5, rots.Item2) })
                {
                    var p = P(a, c);
                    b.Put("CB-1", p.X, p.Y, zcb, rot);
                }
            foreach (var c in new[] { 1.6, Lc - 1.6 })
            {
                b.Beams(P(0.5, c), P(La - 0.5, c), zcb + BLW / 2, large: true);
                b.Beams(P(0.5, c), P(La - 0.5, c), zcb + BLW + 0.15);
            }
            var stairs = new List<(double lo, double hi)>();
            foreach (var mz in lay.MezzList)
            {
                var sr = mz.Stair;
                int lo = axX ? sr.I0 : sr.J0, hi = axX ? sr.I1 : sr.J1;
                stairs.Add((lo * C - 5, hi * C + 5));
            }
            var cands = cr.Park == "lo" ? new[] { 15.0, La - 15.0 } : new[] { La - 15.0, 15.0 };
            double? a0n = null;
            foreach (var a in cands) if (stairs.All(s => !(s.lo - 3 < a && a < s.hi + 3))) { a0n = a; break; }
            if (a0n == null) return;
            double a0 = a0n.Value;
            var Xa = P(1, 0) - P(0, 0);
            var Xc = P(0, 1) - P(0, 0);
            var Xa3 = new V3(Xa.X, Xa.Y, 0); var Xc3 = new V3(Xc.X, Xc.Y, 0);
            var Yt = UpBasis(Xa, Xc) ? new V3(-Xc.X, -Xc.Y, 0) : Xc3;
            foreach (var c in new[] { 1.6, Lc - 1.6 })
            {
                var p = P(a0 - 3, c);
                Beam(b, new V3(p.X, p.Y, zr + 0.6), Xa3, Yt, 6, 1.2, 1.2);
            }
            double zg = zr + 1.2 + 1.25;
            var nXa = new V3(-Xa.X, -Xa.Y, 0);
            foreach (var da in new[] { -2.0, 2.0 })
            {
                var p = P(a0 + da, 1.6);
                Beam(b, new V3(p.X, p.Y, zg), Xc3, UpBasis(Xc, -Xa) ? Xa3 : nXa, Lc - 3.2, 1.0, 2.5);
            }
            double zt = zg + 1.25;
            double cm = Lc * 0.3;
            var pc = P(a0, cm);
            b.Put("GC-TRL", pc.X, pc.Y, zt, axX ? 0 : 90);
            double hz = zr - 15;
            foreach (var d in new[] { -0.35, 0.35 })
            {
                var q = P(a0 + d, cm);
                b.RodLine(new V3(q.X, q.Y, zt - 0.3), new V3(q.X, q.Y, hz), ov: CABLE);
            }
            b.Put("GC-HOOK", pc.X, pc.Y, hz, axX ? 0 : 90);
        }

        // ---- 一間房 --------------------------------------------------------------------------------
        public static KitBuilder DrawRoomContent(IKit kit, RoomLayout lay, double ox, double oy, ICollection<string> locked)
        {
            var L2 = Shifted(lay);
            var room = L2.Room;
            var R = lay.Room.Rect;
            var b = new KitBuilder($"Room_{room.Id}", ox + R.I0 * C, oy + R.J0 * C, kit, KitBuilder.T);
            var done = new HashSet<string>();
            int before = b.Pieces.Count;
            for (int n = 0; n < L2.Items.Count; n++)
            {
                var it = L2.Items[n];
                var rng = new Rng((long)DrawRoom.Crc32($"{room.Id}:{n}"));
                switch (it.Kind)
                {
                    case "dock": DrawRoom.DrawDock(b, it); break;
                    case "cell_row": DrawRoom.DrawCells(b, it, done, (room.K + room.H) * U); break;
                    case "bay_n": case "bay_f": DrawRoom.DrawBay(b, it, done, room.Rect, room.Open); break;
                    case "rack": DrawRoom.DrawRack(b, it, rng, done, room.Rect); break;
                    case "yard": DrawRoom.DrawYard(b, it, rng); break;
                    case "machine": DrawRoom.DrawMachine(b, it, rng); break;
                    case "service_bay": DrawRoom.DrawService(b, it, room.Rect, room.Open); break;
                    case "toolwall": DrawRoom.DrawToolwall(b, it); break;
                }
            }
            DrawRoom.DrawPlatformLadder(b, room, L2);
            DrawRoom.DropColliding(b, new HashSet<Piece>(b.Pieces.Skip(before)));
            var extra = new List<(double, double, double, double, string)>();
            foreach (var mz in L2.MezzList) extra.AddRange(DrawMezz(b, room, mz, locked, L2));
            DrawCrane(b, room, L2);
            double W = room.Rect.W * C, D = room.Rect.D * C;
            foreach (var sd in room.Open)
            {
                (double, double, double, double) r = sd == "S" ? (0.0, 0.0, W, 3.0) : sd == "N" ? (0.0, D - 3, W, D) : sd == "W" ? (0.0, 0.0, 3.0, D) : (W - 3, 0.0, W, D);
                extra.Add((r.Item1, r.Item2, r.Item3, r.Item4, "block"));
            }
            DrawRoom.DrawFunctions(b, room, L2, extra);
            return b;
        }

        // ---- 隔間牆 ---------------------------------------------------------------------------------
        static void DrawPartitions(KitBuilder b, InteriorPlan it, ICollection<string> locked)
        {
            var rooms = it.Rooms.ToDictionary(r => r.Id);
            var opened = new HashSet<(string, string)>(it.OpenLinks.Select(l => (l.a, l.b)));
            foreach (var (a, c, kind) in it.Links)
            {
                var ra = rooms[a]; var rc = rooms[c];
                if (it.MassOf[a] != it.MassOf[c]) continue;
                var (side, lo, hi) = Interior.Shared(ra.Rect, rc.Rect).Value;
                double H = ra.H * U;
                bool ew = side == "E" || side == "W";
                if (opened.Contains((a, c)) && !locked.Contains(a) && !locked.Contains(c))
                {
                    int fixedv = ew ? (side == "E" ? ra.Rect.I1 : ra.Rect.I0) : (side == "N" ? ra.Rect.J1 : ra.Rect.J0);
                    V2 Pt(double t) { return ew ? new V2(fixedv * C, t) : new V2(t, fixedv * C); }
                    double t = lo * C + 20;
                    while (t < hi * C - 1) { var p = Pt(t); b.Pillar(p.X, p.Y, 0, H, large: true); t += 20; }
                    b.Beams(Pt(lo * C), Pt(hi * C), H - SLAB - BLW / 2 - 0.15, large: true);
                    continue;
                }
                var port = ra.Ports.First(p => p.Side == side && p.Kind == kind);
                int absAt = port.At + (side == "S" || side == "N" ? ra.Rect.I0 : ra.Rect.J0);
                V2 P, Q, inside;
                if (ew)
                {
                    double x = (side == "E" ? ra.Rect.I1 : ra.Rect.I0) * C;
                    P = new V2(x, lo * C); Q = new V2(x, hi * C);
                    inside = new V2(x + (side == "E" ? -5 : 5), (lo + hi) * C / 2);
                }
                else
                {
                    double y = (side == "N" ? ra.Rect.J1 : ra.Rect.J0) * C;
                    P = new V2(lo * C, y); Q = new V2(hi * C, y);
                    inside = new V2((lo + hi) * C / 2, y + (side == "N" ? -5 : 5));
                }
                string door = locked.Contains(a) || locked.Contains(c) ? CLOSED[kind] : DrawRoom.DOOR[kind];
                if (Cross(P, Q, inside) < 0) { var tt = P; P = Q; Q = tt; }
                int span = Pass.Width(kind);
                double pAx = (ew ? P.Y : P.X) / C;
                bool positive = (ew ? Q.Y - P.Y : Q.X - P.X) > 0;
                int seg = PyMath.Round(positive ? absAt - pAx : pAx - (absAt + span));
                b.Walls(P, Q, 0, H, false, new List<(int, string)> { (seg, door) });
            }
        }

        // ---- 外殼 -----------------------------------------------------------------------------------
        static Shell CloneShell(Shell s)
        {
            var masses = s.Masses.Select(m =>
            {
                var faces = new Dictionary<string, Face>();
                foreach (var kv in m.Faces)
                    faces[kv.Key] = new Face
                    {
                        Doors = kv.Value.Doors.Select(d => d.HasZ ? new DoorSpec(d.Seg, d.Name, d.Z) : new DoorSpec(d.Seg, d.Name)).ToList(),
                        Opens = kv.Value.Opens.ToList(),
                    };
                return new Mass(m.Name, m.Rect, m.Wall, m.Dark, m.Roof, faces, m.Crane);
            }).ToList();
            return new Shell(s.Name, masses, s.Attach.ToList())
            { Stairs = s.Stairs.ToList(), Buttress = s.Buttress, Glass = s.Glass, Tries = s.Tries };
        }

        static DoorSpec Rename(DoorSpec d, string name) { return d.HasZ ? new DoorSpec(d.Seg, name, d.Z) : new DoorSpec(d.Seg, name); }

        /// <summary>可進入的建築用的外殼：量體共用牆加內門（這一面沒有 Face 就建一個），整棟沒有開著的外門就打開主門，上鎖房間的外門關起來。</summary>
        public static Shell ShellFor(Shell shell, InteriorPlan it, ICollection<string> locked)
        {
            var sh = CloneShell(shell);
            var cross = it.Links.Where(l => it.MassOf[l.a] != it.MassOf[l.b]).ToList();
            for (int i = 0; i < Math.Min(it.ShellDoors.Count, cross.Count); i++)
            {
                var (mi, side, seg, mod0) = it.ShellDoors[i];
                var (a, c, _) = cross[i];
                string mod = mod0;
                if (locked.Contains(a) || locked.Contains(c)) mod = mod.Replace("_Open", "_Closed").Replace("_OP", "_Closed");
                sh.Masses[mi].FaceSetDefault(side).Doors.Add(new DoorSpec(seg, mod));       // 2026-11-17 修正：GetFace 會把門丟掉
            }
            foreach (var (mi, side, seg) in it.Opened)
            {
                var f = sh.Masses[mi].GetFace(side);
                f.Doors = f.Doors.Select(d => d.Seg == seg ? Rename(d, d.Name.Replace("_Closed", "_Open")) : d).ToList();
            }
            foreach (var (rid, p, op) in it.Entrances)
                if (locked.Contains(rid) && p.HasMetaSeg)
                {
                    var f = sh.Masses[p.SegMass].GetFace(p.SegSide);
                    f.Doors = f.Doors.Select(d => d.Seg == p.Seg ? Rename(d, d.Name.Replace("_Open", "_Closed").Replace("_OP", "_Closed")) : d).ToList();
                }
            return sh;
        }

        public static List<KitBuilder> Draw(IKit kit, Shell shell, InteriorPlan it, double ox = 0.0, double oy = 0.0, ICollection<string> locked = null)
        {
            locked = locked ?? new HashSet<string>();
            var sh = ShellFor(shell, it, locked);
            var bs = new List<KitBuilder> { DrawMass.DrawShellMass(kit, sh, ox, oy) };
            var pb = new KitBuilder($"Partitions_{it.Id}", ox, oy, kit, KitBuilder.T);
            DrawPartitions(pb, it, locked);
            bs.Add(pb);
            foreach (var room in it.Rooms)
            {
                if (locked.Contains(room.Id)) continue;
                bs.Add(DrawRoomContent(kit, it.Layouts[room.Id], ox, oy, locked));
            }
            return bs;
        }
    }
}
