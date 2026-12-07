// Diva Ex Machina - 量體繪製器（對應 Python：DEM_DrawMass.py）：把 Shell 描述畫成 10 m 積木。
using System;
using System.Collections.Generic;
using System.Linq;

namespace DivaExMachina.City10
{
    public static class DrawMass
    {
        static readonly Dictionary<string, (int, int)> DIR = new Dictionary<string, (int, int)>
        { { "N", (0, 1) }, { "S", (0, -1) }, { "E", (1, 0) }, { "W", (-1, 0) } };

        static double Rot(double dx, double dy) { return Math.Atan2(dy, dx) * 180.0 / Math.PI; }

        static V2 Pt(V2 P, (int x, int y) d, double s) { return new V2(P.X + d.x * s, P.Y + d.y * s); }

        public static int DoorSpan(string dname)
        {
            string prefix = dname.Split('_')[0];
            foreach (var (_, sf) in KitBuilder.WALL_THICK)
                if (sf.Length > 0 && prefix.EndsWith(sf)) prefix = prefix.Substring(0, prefix.Length - sf.Length);
            return KitBuilder.DOOR_INFO[prefix].seg;
        }

        /// <summary>把每段的分類併成連續段 (起, 終, k)；k 是 null 的段跳過。</summary>
        static List<(int i0, int i1, string k)> Runs(IList<string> keys)
        {
            var outl = new List<(int, int, string)>();
            int i = 0;
            while (i < keys.Count)
            {
                int j = i;
                while (j < keys.Count && keys[j] == keys[i]) j++;
                if (keys[i] != null) outl.Add((i, j, keys[i]));
                i = j;
            }
            return outl;
        }

        static (int, int) RoundPt(V2 p) { return ((int)Math.Round(p.X, MidpointRounding.ToEven), (int)Math.Round(p.Y, MidpointRounding.ToEven)); }

        /// <summary>所有量體聯集的外框（逆時針）；有中庭（不只一圈）時回傳 null。</summary>
        static (List<V2> poly, HashSet<(int, int)> nodes) Outline(Shell shell)
        {
            var segs = new Dictionary<(int, int), (int, int)>();
            var order = new List<(int, int)>();
            foreach (var m in shell.Masses)
                foreach (var side in MassUtil.Sides)
                {
                    var e = MassUtil.GetEdge(m.Rect, side);
                    for (int i = 0; i < e.N; i++)
                        if (MassUtil.Neighbor(shell, m, side, i) == null)
                        {
                            var a = (e.Px + e.Dx * 10 * i, e.Py + e.Dy * 10 * i);
                            if (!segs.ContainsKey(a)) order.Add(a);
                            segs[a] = (e.Px + e.Dx * 10 * (i + 1), e.Py + e.Dy * 10 * (i + 1));
                        }
                }
            var nodes = new HashSet<(int, int)>(segs.Keys);
            var start = segs.Keys.OrderBy(p => p.Item1).ThenBy(p => p.Item2).First();
            var loop = new List<(int, int)> { start };
            var q = segs[start];
            while (q != start)
            {
                loop.Add(q);
                q = segs[q];
            }
            if (loop.Count != segs.Count) return (null, nodes);
            var poly = new List<V2>();
            for (int i = 0; i < loop.Count; i++)
            {
                var a = loop[(i - 1 + loop.Count) % loop.Count]; var p = loop[i]; var c = loop[(i + 1) % loop.Count];
                if ((p.Item1 - a.Item1) * (c.Item2 - p.Item2) - (p.Item2 - a.Item2) * (c.Item1 - p.Item1) != 0) poly.Add(new V2(p.Item1, p.Item2));
            }
            return (poly, nodes);
        }

        static readonly Dictionary<string, string> DarkOv = new Dictionary<string, string> { { "Ext", "Dark" } };
        static readonly Dictionary<string, string> VaultEndOv = new Dictionary<string, string> { { "Floor", "Ext" }, { "Ceil", "Int" } };
        static readonly Dictionary<string, string> CraneOv = new Dictionary<string, string> { { "Steel", "Door" } };

        public static KitBuilder DrawShellMass(IKit kit, Shell shell, double ox = 0.0, double oy = 0.0)
        {
            var b = new KitBuilder(shell.Name, ox, oy, kit);
            var (poly, nodes) = Outline(shell);
            if (poly != null) b.Fill(poly, 0);
            else
                foreach (var m in shell.Masses)
                    b.Fill(KitBuilder.Rect(m.Rect.A, m.Rect.B, m.Rect.C, m.Rect.D), 0,
                           alsoInside: shell.Masses.Where(o => o != m).Select(o => (IList<V2>)KitBuilder.Rect(o.Rect.A, o.Rect.B, o.Rect.C, o.Rect.D)).ToList());
            var skipNodes = new HashSet<(int, int)>();
            var openNodes = new HashSet<(int, int)>();

            int HAt(double x, double y) { return shell.Masses.Where(m => m.Contains(x, y)).Max(m => m.Wall); }

            void Upper(V2 P, V2 Q, double z0, double z1)
            {
                if (shell.Glass) b.Walls(P, Q, z0, z1 - z0, glass: true);
                else if (z1 - z0 >= 10)
                {
                    b.Walls(P, Q, z0, z1 - z0 - 5);
                    b.Walls(P, Q, z1 - 5, 5, glass: true);
                }
                else b.Walls(P, Q, z0, z1 - z0);
            }

            void Stack(V2 P, V2 Q, double hDark, double hTop, IList<(int, string)> doors = null)
            {
                b.Walls(P, Q, 0, hDark, mat: "Dark", doors: doors);
                if (hTop > hDark) Upper(P, Q, hDark, hTop);
            }

            void Band(V2 P, V2 Q, double z0, double z1, double dark)
            {
                if (z0 < Math.Min(z1, dark)) b.Walls(P, Q, z0, Math.Min(z1, dark) - z0, mat: "Dark");
                if (z1 > Math.Max(z0, dark)) Upper(P, Q, Math.Max(z0, dark), z1);
            }

            // ---- 牆
            foreach (var m in shell.Masses)
                foreach (var side in MassUtil.Sides)
                {
                    var e = MassUtil.GetEdge(m.Rect, side);
                    var P = new V2(e.Px, e.Py);
                    var d = (e.Dx, e.Dy);
                    var f = m.GetFace(side);
                    var opened = new HashSet<int>();
                    foreach (var op in f.Opens) for (int j = 0; j < op.N; j++) opened.Add(op.Seg + j);
                    var high = new Dictionary<int, List<(string, int)>>();
                    foreach (var dd in f.Doors)
                        if (dd.HasZ && dd.Z > 0)
                        {
                            if (!high.TryGetValue(dd.Seg, out var l)) high[dd.Seg] = l = new List<(string, int)>();
                            l.Add((dd.Name, dd.Z));
                        }
                    var keys = new List<string>();
                    for (int i = 0; i < e.N; i++)
                    {
                        var o = MassUtil.Neighbor(shell, m, side, i);
                        if (!MassUtil.Owns(m, o, shell) || MassUtil.Joined(m, o)) keys.Add(null);
                        else if (opened.Contains(i)) keys.Add("\u0001open");
                        else if (o == null && high.ContainsKey(i)) keys.Add("\u0001up" + i);
                        else keys.Add(o != null ? o.Name : "\u0001ext");
                    }
                    foreach (var (i0, i1, k) in Runs(keys))
                    {
                        V2 A = Pt(P, d, 10 * i0), B = Pt(P, d, 10 * i1);
                        if (k == "\u0001open")
                        {
                            int zg = f.Opens.First(op => op.Seg <= i0 && i0 < op.Seg + op.N).Zg;
                            Upper(A, B, zg, m.Wall);
                        }
                        else if (k.StartsWith("\u0001up"))
                        {
                            double z = 0;
                            var ground = f.Doors.Where(dd => dd.Seg == i0 && (!dd.HasZ || dd.Z == 0)).Select(dd => (0, dd.Name)).ToList();
                            foreach (var (dn, zd) in high[i0].OrderBy(t => t.Item2))
                            {
                                if (ground.Count > 0 && z == 0)
                                {
                                    b.Walls(A, B, 0, 10, doors: ground);
                                    z = 10;
                                }
                                Band(A, B, z, zd, m.Dark);
                                b.Walls(A, B, zd, 10, doors: new List<(int, string)> { (0, dn) });
                                z = zd + 10;
                            }
                            if (ground.Count > 0 && z == 0)
                            {
                                b.Walls(A, B, 0, 10, doors: ground);
                                z = 10;
                            }
                            Band(A, B, z, m.Wall, m.Dark);
                        }
                        else if (k == "\u0001ext")
                        {
                            var doors = new List<(int, string)>();
                            foreach (var dd in f.Doors)
                                if (i0 <= dd.Seg && dd.Seg < i1 && (!dd.HasZ || dd.Z == 0)) doors.Add((dd.Seg - i0, dd.Name));
                            foreach (var (s, dn) in doors)
                                for (int j = 1; j < DoorSpan(dn); j++) skipNodes.Add(RoundPt(Pt(A, d, 10 * (s + j))));
                            Stack(A, B, m.Dark, m.Wall, doors);
                            var taken = new HashSet<int>();
                            foreach (var (s, dn) in doors) for (int j = 0; j < DoorSpan(dn); j++) taken.Add(s + j);
                            for (int i = 0; i < i1 - i0; i++)
                            {
                                var q = Pt(A, d, 10 * i);
                                if (!shell.Glass) b.Put("FR-10", q.X, q.Y, m.Wall - 1, Rot(d.Item1, d.Item2));
                                if (shell.Buttress && (i0 + i) % 2 == 1 && !taken.Contains(i) && m.Dark >= 20)
                                {
                                    q = Pt(A, d, 10 * i + 5);
                                    for (int z = 0; z < m.Dark - 10; z += 10) b.Put("BT-10", q.X, q.Y, z, Rot(d.Item1, d.Item2));
                                    b.Put("BT-10-T", q.X, q.Y, m.Dark - 10, Rot(d.Item1, d.Item2));
                                }
                            }
                        }
                        else
                        {
                            var o = shell.Masses.First(x => x.Name == k);
                            // 共用牆上的內門（DEM_Interior 加的，量體之間的通道；外觀看不到）。2026-11-17 補移植 DEM_DrawMass.py 的這一段
                            var doors = new List<(int, string)>();
                            foreach (var dd in f.Doors)
                                if (i0 <= dd.Seg && dd.Seg < i1 && (!dd.HasZ || dd.Z == 0)) doors.Add((dd.Seg - i0, dd.Name));
                            foreach (var (s, dn) in doors)
                                for (int j = 1; j < DoorSpan(dn); j++) skipNodes.Add(RoundPt(Pt(A, d, 10 * (s + j))));
                            Stack(A, B, Math.Min(m.Wall, Math.Max(m.Dark, o.Top())), m.Wall, doors);
                        }
                    }
                }

            // ---- 屋頂
            foreach (var m in shell.Masses)
            {
                int x0 = m.Rect.A, y0 = m.Rect.B, x1 = m.Rect.C, y1 = m.Rect.D;
                var r = m.Roof;
                int z = m.Wall;
                if (r.Kind == "flat")
                {
                    var C = KitBuilder.Rect(x0, y0, x1, y1);
                    b.Fill(C, z, roof: true);
                    for (int i = 0; i < 4; i++) b.Rails(C[i], C[(i + 1) % 4], z);
                    if (r.Pent.HasValue)
                    {
                        var pr = r.Pent.Value;
                        var pent = KitBuilder.Rect(pr.A, pr.B, pr.C, pr.D);
                        b.OutlineWalls(pent, z, 10, mat: "Dark", doors: new Dictionary<int, List<(int, string)>> { { 0, new List<(int, string)> { (1, "W-10-DR_Closed") } } });
                        b.Fill(pent, z + 10, roof: true);
                    }
                }
                else if (r.Kind == "saw" || r.Kind == "gable")
                {
                    string hi;
                    string[] triSides;
                    Func<V2, double> height;
                    if (r.Kind == "saw")
                    {
                        var rv = DIR[r.Rise];
                        var RISE_K = new Dictionary<(int, int), int> { { (0, 1), 0 }, { (-1, 0), 1 }, { (0, -1), 2 }, { (1, 0), 3 } };
                        for (int cy = y0; cy < y1; cy += 10)
                            for (int cx = x0; cx < x1; cx += 10) b.Cell("R-SH-10", cx, cy, z, RISE_K[rv]);
                        var v = (-rv.Item2, rv.Item1);
                        var lines = new List<(V2, V2)>();
                        if (rv.Item2 != 0)
                        {
                            var cs = rv.Item2 > 0 ? Py.Range(y0 + 10, y1, 10) : Py.Range(y1 - 10, y0, -10);
                            foreach (int c in cs) lines.Add(v.Item1 < 0 ? (new V2(x1, c), new V2(x0, c)) : (new V2(x0, c), new V2(x1, c)));
                        }
                        else
                        {
                            var cs = rv.Item1 > 0 ? Py.Range(x0 + 10, x1, 10) : Py.Range(x1 - 10, x0, -10);
                            foreach (int c in cs) lines.Add(v.Item2 > 0 ? (new V2(c, y0), new V2(c, y1)) : (new V2(c, y1), new V2(c, y0)));
                        }
                        foreach (var (A, B) in lines) b.Walls(A, B, z, 10, glass: true);
                        hi = r.Rise;
                        triSides = rv.Item2 != 0 ? new[] { "E", "W" } : new[] { "S", "N" };
                        height = p => p.X * rv.Item1 + p.Y * rv.Item2;
                    }
                    else
                    {
                        string ridge = r.Ridge;
                        for (int cy = y0; cy < y1; cy += 10)
                            for (int cx = x0; cx < x1; cx += 10)
                            {
                                int k = ridge == "Y" ? (Py.Mod(cx - x0, 20) == 0 ? 3 : 1) : (Py.Mod(cy - y0, 20) == 0 ? 0 : 2);
                                b.Cell("R-SH-10", cx, cy, z, k);
                            }
                        hi = null;
                        triSides = ridge == "Y" ? new[] { "S", "N" } : new[] { "E", "W" };
                        height = p =>
                        {
                            double c = ridge == "Y" ? p.X : p.Y, c0 = ridge == "Y" ? x0 : y0;
                            double md = ((c - c0) % 20 + 20) % 20;
                            return md != 0 || c == c0 ? -Math.Abs(md - 10) : -10;
                        };
                    }
                    if (hi != null)
                    {
                        var e = MassUtil.GetEdge(m.Rect, hi);
                        var keys = new List<string>();
                        for (int i = 0; i < e.N; i++)
                        {
                            var o = MassUtil.Neighbor(shell, m, hi, i);
                            keys.Add(o == null || o.Wall < z + 10 ? "y" : null);
                        }
                        foreach (var (i0, i1, _) in Runs(keys))
                            b.Walls(Pt(new V2(e.Px, e.Py), (e.Dx, e.Dy), 10 * i0), Pt(new V2(e.Px, e.Py), (e.Dx, e.Dy), 10 * i1), z, 10, mat: "Dark");
                    }
                    foreach (var side in triSides)
                    {
                        var e = MassUtil.GetEdge(m.Rect, side);
                        for (int i = 0; i < e.N; i++)
                        {
                            var o = MassUtil.Neighbor(shell, m, side, i);
                            if (o != null && o.Wall >= z + 10) continue;
                            V2 A = Pt(new V2(e.Px, e.Py), (e.Dx, e.Dy), 10 * i), B = Pt(new V2(e.Px, e.Py), (e.Dx, e.Dy), 10 * (i + 1));
                            b.Put(height(B) > height(A) ? "G-10-H10_R" : "G-10-H10_L", A.X, A.Y, z, Rot(e.Dx, e.Dy));
                        }
                    }
                }
                else if (r.Kind == "vault")
                {
                    int R = r.R;
                    var up = new V3(0, 0, 1);
                    int fl = r.HasFlat ? r.Flat : 0;
                    string mesh = MassUtil.Vault[R];
                    int one = 2 * R + fl;
                    double h = R + fl / 2.0;
                    var axes = new List<(V3 ax, V3 E0, V3 E1, int L)>();
                    if (r.Axis == "X")
                        for (int a = y0; a < y1; a += one) axes.Add((new V3(1, 0, 0), new V3(x0, a + h, 0), new V3(x1, a + h, 0), x1 - x0));
                    else
                        for (int a = x0; a < x1; a += one) axes.Add((new V3(0, 1, 0), new V3(a + h, y0, 0), new V3(a + h, y1, 0), y1 - y0));
                    foreach (var (ax, E0, E1, L) in axes)
                    {
                        double rot = Rot(ax.X, ax.Y);
                        var perp = new V3(-ax.Y, ax.X, 0);
                        for (int s = 0; s < L; s += 10)
                        {
                            var p = E0 + ax * s + perp * (fl / 2.0);
                            b.Put(mesh, p.X, p.Y, z, rot);
                            p = E0 + ax * (s + 10) - perp * (fl / 2.0);
                            b.Put(mesh, p.X, p.Y, z, rot + 180);
                        }
                        if (fl != 0)
                        {
                            var c0 = E0 - perp * (fl / 2.0);
                            var c1 = E1 + perp * (fl / 2.0);
                            int ax0 = (int)Math.Round(Math.Min(c0.X, c1.X), MidpointRounding.ToEven), ax1 = (int)Math.Round(Math.Max(c0.X, c1.X), MidpointRounding.ToEven);
                            int ay0 = (int)Math.Round(Math.Min(c0.Y, c1.Y), MidpointRounding.ToEven), ay1 = (int)Math.Round(Math.Max(c0.Y, c1.Y), MidpointRounding.ToEven);
                            for (int cx = ax0; cx < ax1; cx += 10)
                                for (int cy = ay0; cy < ay1; cy += 10) b.Cell("F-SQ", cx, cy, z + R, 0, KitBuilder.RoofOv);
                        }
                        foreach (var (e, n_) in new[] { (E0, ax), (E1, -ax) })
                        {
                            var q = e - n_ * 5;
                            if (shell.Masses.Any(o => o != m && o.Contains(q.X, q.Y) && MassUtil.Joined(m, o))) continue;
                            if (fl != 0)
                            {
                                var dv = new V3(n_.Y, -n_.X, 0);
                                var A = e - dv * (fl / 2.0); var B = e + dv * (fl / 2.0);
                                b.Walls(new V2(A.X, A.Y), new V2(B.X, B.Y), z, R);
                            }
                            foreach (var sg in new[] { perp, -perp })
                            {
                                var Z = sg.Cross(up);
                                var org = (-Z - n_).Length < 1e-6 ? e + sg * (fl / 2.0) : e + sg * (fl / 2.0) + n_ * KitBuilder.T;
                                b.PutBasis(MassUtil.VaultEnd[R], new V3(org.X, org.Y, z), sg, up, VaultEndOv);
                            }
                        }
                    }
                }
                else if (r.Kind == "groin")
                {
                    int R = r.R, fl = r.HasFlat ? r.Flat : 0;
                    var cs = new[] { (x1 - R, y1 - R), (x0 + R, y1 - R), (x0 + R, y0 + R), (x1 - R, y0 + R) };
                    for (int k = 0; k < 4; k++) b.Put($"R-GV-{R}-{R}", cs[k].Item1, cs[k].Item2, z, 90 * k);
                    if (fl != 0)
                        for (int cx = x0; cx < x1; cx += 10)
                            for (int cy = y0; cy < y1; cy += 10)
                                if ((x0 + R <= cx && cx < x1 - R) || (y0 + R <= cy && cy < y1 - R)) b.Cell("F-SQ", cx, cy, z + R, 0, KitBuilder.RoofOv);
                }
            }

            // ---- 開放框架
            foreach (var m in shell.Masses)
                foreach (var side in MassUtil.Sides)
                {
                    var e = MassUtil.GetEdge(m.Rect, side);
                    foreach (var op in m.GetFace(side).Opens)
                    {
                        var P = Pt(new V2(e.Px, e.Py), (e.Dx, e.Dy), 10 * op.Seg);
                        var dv = new V2(e.Dx, e.Dy);
                        int L = op.N * 10;
                        double rot = Rot(e.Dx, e.Dy);
                        for (int k = 0; k <= L; k += 10) openNodes.Add(RoundPt(P + dv * k));
                        for (int k = 0; k <= L; k += 20)
                        {
                            var q = P + dv * k;
                            b.Pillar(q.X, q.Y, 0, HAt(q.X, q.Y), huge: true);
                        }
                        for (int k = 0; k < L; k += 10)
                        {
                            var q = P + dv * k;
                            foreach (double zb in new[] { op.Tiers[0], op.Zg - KitBuilder.BLW / 2 }) b.Put("BL-10", q.X, q.Y, zb, rot);
                        }
                        foreach (int k in op.Braces)
                        {
                            V2 q0 = P + dv * k, q1 = P + dv * (k + 20);
                            int zz = 0;
                            foreach (int hh in op.Tiers)
                            {
                                b.Put($"BL-D20-H{hh}", q0.X, q0.Y, zz, rot);
                                b.Put($"BL-D20-H{hh}", q1.X, q1.Y, zz, rot + 180);
                                zz += hh;
                            }
                        }
                    }
                }

            // ---- 室內天車
            foreach (var m in shell.Masses)
            {
                if (m.Crane == null) continue;
                int zc = m.Crane[0], at = m.Crane[1];
                int x0 = m.Rect.A, y0 = m.Rect.B, x1 = m.Rect.C, y1 = m.Rect.D;
                if (m.W >= m.D)
                {
                    foreach (int y in new[] { y0 + 10, y1 - 10 }) b.Beams(new V2(x0, y), new V2(x1, y), zc, large: true);
                    for (int y = y0 + 10; y < y1 - 10; y += 10) b.Put("BL-10", x0 + at, y, zc + 1, 90, CraneOv);
                }
                else
                {
                    foreach (int x in new[] { x0 + 10, x1 - 10 }) b.Beams(new V2(x, y0), new V2(x, y1), zc, large: true);
                    for (int x = x0 + 10; x < x1 - 10; x += 10) b.Put("BL-10", x, y0 + at, zc + 1, 0, CraneOv);
                }
            }

            // ---- 外圍柱
            var nodeList = nodes.Where(p => !skipNodes.Contains(p) && !openNodes.Contains(p)).OrderBy(p => p.Item1).ThenBy(p => p.Item2);
            foreach (var (x, y) in nodeList) b.Pillar(x, y, 0, HAt(x, y), large: true);

            // ---- 外掛樓梯塔
            foreach (var st in shell.Stairs)
            {
                var m = shell.GetMass(st.MassName);
                var fr = MassUtil.StairFrame(m, st);
                var (ox_, oy_) = fr.o; var ex = fr.ex; var ey = fr.ey;
                double th = Rot(ex.x, ex.y);
                V2 Tt(double a, double c) => new V2(ox_ + ex.x * a + ey.x * c, oy_ + ex.y * a + ey.y * c);
                void PutL(string mesh, double a, double c, double zz, double rot = 0.0) { var p = Tt(a, c); b.Put(mesh, p.X, p.Y, zz, rot + th); }

                PutL("F-SQ", 0, 0, 0);
                PutL("F-SQ", 10, 0, 0);
                int level = 0, top = st.Top;
                while (level + 10 <= top)
                {
                    PutL("S-2-TH", 0, 10, level, 0);
                    PutL("B-D20", -0.15, 10, level, 90);
                    PutL("F-SQ", 0, 30, level + 10);
                    PutL("F-SQ", 10, 30, level + 10);
                    b.Rails(Tt(20, 40), Tt(0, 40), level + 10);
                    if (level + 20 > top) break;
                    PutL("S-2-TH", 20, 30, level + 10, 180);
                    PutL("F-SQ", 0, 0, level + 20);
                    PutL("F-SQ", 10, 0, level + 20);
                    b.Rails(Tt(0, 0), Tt(20, 0), level + 20);
                    level += 20;
                }
                foreach (int c in new[] { 0, 40, 10, 30 })
                {
                    var p = Tt(0, c);
                    b.Pillar(p.X, p.Y, 0, top + 5, large: true);
                }
                for (int zz = 0; zz < top; zz += 10)
                {
                    foreach (var (c0, c1, beam) in new[] { (0, 10, "B-D10"), (10, 30, "B-D20"), (30, 40, "B-D10") })
                    {
                        PutL(beam, -0.45, c0, zz, 90);
                        PutL(beam, -0.45, c1, zz, 270);
                    }
                    foreach (var (c, off) in new[] { (0, -0.45), (40, 0.45) })
                    {
                        PutL("B-D20", 0, c + off, zz, 0);
                        PutL("B-D20", 20, c + off, zz, 180);
                    }
                }
            }

            // ---- 附掛物
            foreach (var a in shell.Attach)
            {
                if (a.Kind == "chimney")
                {
                    b.RoundTower(new V2(a.X, a.Y), a.R, 0, a.H, roof: null);
                    if (a.Ring.HasValue && a.Ring.Value != 0)              // Python 的 if a.ring：0 不算
                    {
                        b.Put("F-RG-10", a.X, a.Y, a.Ring.Value, 180, KitBuilder.RoofOv);
                        b.Put("F-RG-10", a.X, a.Y, a.Ring.Value, 270, KitBuilder.RoofOv);
                    }
                }
                else if (a.Kind == "silo") b.RoundTower(new V2(a.X, a.Y), a.R, 0, a.H, roof: a.RoofKind);
            }
            return b;
        }
    }
}
