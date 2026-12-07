// Diva Ex Machina - 超巨型工廠外殼生成器（對應 Python：DEM_Factory.py）
// 四種組合模板：一字／L 型（spine）、梳子型（comb）、十字型（cross）、中庭型（court）。
// 亂數呼叫的順序要跟 Python 完全一樣，改這裡的時候 Python 那邊也要一起改。
using System;
using System.Collections.Generic;
using System.Linq;

namespace DivaExMachina.City10
{
    public static class Factory
    {
        static readonly Dictionary<int, int[]> TIERS = new Dictionary<int, int[]>
        {
            { 40, new[] { 20, 20 } }, { 50, new[] { 30, 20 } }, { 60, new[] { 30, 30 } },
            { 70, new[] { 40, 30 } }, { 80, new[] { 40, 40 } }, { 90, new[] { 30, 30, 30 } },
        };
        static readonly Dictionary<string, (int lo, int hi)> STAGE_LEN = new Dictionary<string, (int, int)>
        {
            { "原料", (40, 100) }, { "加工", (60, 140) }, { "組裝", (80, 160) }, { "側翼", (40, 160) },
        };
        static readonly (string, int)[] TEMPLATES = { ("spine", 3), ("comb", 2), ("cross", 2), ("court", 2) };
        const string PD = "W-10-PD_OP";
        static readonly string[] XY = { "X", "Y" };

        static int Len(Rng rng, int lo, int hi) { return rng.Range(Py.Div(lo, 20), Py.Div(hi, 20)) * 20; }

        static Roof RoofOf(Rng rng, string kind, int w, int d)
        {
            if (kind == "flat") return Roof.MakeFlat();
            if (kind == "saw") return Roof.MakeSaw("N");
            if (kind == "gable") return Roof.MakeGable(rng.Choice(XY));
            int R = kind == "vault20" ? 20 : 10;
            var axes = new List<string>();
            if (Py.Mod(d, 2 * R) == 0) axes.Add("X");
            if (Py.Mod(w, 2 * R) == 0) axes.Add("Y");
            if (axes.Count == 0) { R = 10; axes.Add("X"); }
            return Roof.MakeVault(axes.Count == 1 ? axes[0] : rng.Choice(axes), R);
        }

        static int Dark(Rng rng, int wall) { return Math.Max(20, wall - rng.Choice(new[] { 10, 20, 30 })); }

        static Mass Power(Rng rng, string name, I4 rect, int wall)
        {
            I4? pent = null;
            if (rect.C - rect.A >= 60 && rect.D - rect.B >= 60)
            {
                int cx = Py.Div(rect.A + rect.C, 20) * 10, cy = Py.Div(rect.B + rect.D, 20) * 10;
                pent = new I4(cx - 20, cy - 20, cx + 20, cy + 20);
            }
            return new Mass(name, rect, wall, Dark(rng, wall), Roof.MakeFlat(pent));
        }

        class Sec { public string Kind, Dir; }

        static Sec SecRoof(Rng rng)
        {
            string kind = rng.Weighted(new[] { ("saw", 3), ("gable", 3), ("vault10", 1) });
            return new Sec { Kind = kind, Dir = rng.Choice(XY) };
        }

        static Roof SecRoofOf(Sec sec, string along = null)
        {
            if (sec.Kind == "saw") return Roof.MakeSaw("N");
            if (sec.Kind == "gable") return Roof.MakeGable(along ?? sec.Dir);
            return Roof.MakeVault(along ?? sec.Dir, 10);
        }

        static List<Mass> Spine(Rng rng, int D0, Sec sec)
        {
            bool raw = rng.Chance(0.7);
            var seq = raw ? new List<string> { "原料", "加工" } : Enumerable.Repeat("加工", rng.Range(1, 2)).ToList();
            var masses = new List<Mass>();
            int x = 0;
            int wall = rng.Range(3, 6) * 10;
            foreach (var stage in seq)
            {
                var (l0, l1) = STAGE_LEN[stage];
                int L = Len(rng, l0, l1);
                int D = D0 > 40 && rng.Chance(0.3) ? D0 - 40 : D0;
                masses.Add(new Mass($"{masses.Count}_{stage}", new I4(x, 0, x + L, D), wall, Dark(rng, wall), SecRoofOf(sec)));
                x += L;
            }
            int hmax = masses.Max(m => m.Wall);
            int La = Len(rng, Math.Max(80, masses.Max(m => m.W)), 160);
            int Da = rng.Chance(0.3) ? D0 + 40 : D0;
            wall = rng.Range(Py.Div(Math.Max(60, hmax + 20), 10), 9) * 10;
            masses.Add(new Mass($"{masses.Count}_組裝", new I4(x, 0, x + La, Da), wall, Dark(rng, wall), RoofOf(rng, "vault20", La, Da)));
            x += La;
            var opts = new[] { 40, 60, 80, 100 }.Where(v => v * D0 <= 0.6 * La * Da).ToList();
            int Lp = rng.Choice(opts);
            masses.Add(Power(rng, $"{masses.Count}_動力", new I4(x, 0, x + Lp, D0), wall + 20));
            return masses;
        }

        static List<Mass> TplSpine(Rng rng)
        {
            var sec = SecRoof(rng);
            var masses = Spine(rng, rng.Weighted(new[] { (40, 1), (80, 4), (120, 2) }), sec);
            var power = masses[masses.Count - 1];
            if (rng.Chance(0.5))
            {
                int Lw = Len(rng, 80, 160);
                int wall = masses[0].Wall;
                masses.Add(new Mass($"{masses.Count}_側翼", new I4(power.Rect.A, power.Rect.D, power.Rect.C, power.Rect.D + Lw),
                                    wall, Dark(rng, wall), SecRoofOf(sec, "Y")));
            }
            return masses;
        }

        static List<Mass> TplComb(Rng rng)
        {
            var sec = SecRoof(rng);
            var masses = Spine(rng, rng.Weighted(new[] { (40, 2), (80, 3) }), sec);
            var hosts = masses.Where(m => !m.Name.EndsWith("動力")).ToList();
            int th = rng.Choice(new[] { 20, 30, 40 }.Where(h => hosts.Any(m => m.Wall >= h + 20)).ToList());
            int tw = 40, Lt = Len(rng, 40, 100);
            bool both = rng.Chance(0.4);
            int want = both ? 2 : rng.Range(2, 4);
            var cand = new List<(Mass m, int tx)>();
            foreach (var m in hosts)
                if (m.Wall >= th + 20)
                    foreach (int tx in Py.Range(m.Rect.A + 20, m.Rect.C - 20 - tw + 1, 10)) cand.Add((m, tx));
            rng.Shuffle(cand);
            var picked = new List<(Mass m, int tx)>();
            foreach (var c in cand)
                if (picked.Count < want && picked.All(p => Math.Abs(c.tx - p.tx) >= tw + 20)) picked.Add(c);
            int n = masses.Count;
            foreach (var p in picked.OrderBy(t => t.tx))
                foreach (var side in both ? new[] { "N", "S" } : new[] { "N" })
                {
                    var rc = side == "N" ? new I4(p.tx, p.m.Rect.D, p.tx + tw, p.m.Rect.D + Lt) : new I4(p.tx, -Lt, p.tx + tw, 0);
                    masses.Add(new Mass($"{n}_側翼", rc, th, Dark(rng, th), SecRoofOf(sec, "Y")));
                    n++;
                }
            return masses;
        }

        static List<Mass> TplCross(Rng rng)
        {
            var sec = SecRoof(rng);
            int R = 20, W = rng.Range(6, 9) * 10;
            int fl = rng.Weighted(new[] { (0, 3), (10, 2), (20, 2), (40, 1) });
            int B = 2 * R + fl;
            var arm = new Dictionary<char, int>();
            foreach (char k in "WENS") arm[k] = Len(rng, 40, 120);
            var masses = new List<Mass>();
            var defs = new (string nm, I4 rc, Roof rf)[]
            {
                ("十字中央", new I4(0, 0, B, B), Roof.MakeGroin(R, fl)),
                ("十字西臂", new I4(-arm['W'], 0, 0, B), Roof.MakeVault("X", R, fl)),
                ("十字東臂", new I4(B, 0, B + arm['E'], B), Roof.MakeVault("X", R, fl)),
                ("十字北臂", new I4(0, B, B, B + arm['N']), Roof.MakeVault("Y", R, fl)),
                ("十字南臂", new I4(0, -arm['S'], B, 0), Roof.MakeVault("Y", R, fl)),
            };
            foreach (var d in defs) masses.Add(new Mass($"{masses.Count}_{d.nm}", d.rc, W, Dark(rng, W), d.rf.Copy()));
            var roles = new List<string> { "動力" };
            if (rng.Chance(0.7)) roles.Add("原料");
            if (rng.Chance(0.5)) roles.Add("加工");
            var notches = new List<string> { "NE", "NW", "SE", "SW" };
            rng.Shuffle(notches);
            int hc = rng.Range(3, Py.Div(W - 30, 10)) * 10;
            for (int i = 0; i < Math.Min(roles.Count, notches.Count); i++)
            {
                string role = roles[i], nt = notches[i];
                int a = rng.Range(2, Py.Div(Math.Min(arm[nt[1]], 80), 20)) * 20;
                int c = rng.Range(2, Py.Div(Math.Min(arm[nt[0]], 80), 20)) * 20;
                int x0 = nt[1] == 'E' ? B : -a;
                int y0 = nt[0] == 'N' ? B : -c;
                var rc = new I4(x0, y0, x0 + a, y0 + c);
                if (role == "動力") masses.Add(Power(rng, $"{masses.Count}_動力", rc, hc));
                else masses.Add(new Mass($"{masses.Count}_{role}", rc, hc, Dark(rng, hc), SecRoofOf(sec)));
            }
            return masses;
        }

        static List<Mass> TplCourt(Rng rng)
        {
            var sec = SecRoof(rng);
            int cw = Len(rng, 40, 100), cd = Len(rng, 40, 80);
            int ts = rng.Choice(new[] { 40, 60, 80 }), tn = rng.Choice(new[] { 40, 60 });
            int te = rng.Choice(new[] { 80, 120 });
            int tw = te == 80 ? 40 : rng.Choice(new[] { 40, 60 });
            int D = ts + cd + tn;
            int xe = tw + cw;
            var south = new List<(string, I4)>();
            if (cw >= 80 && rng.Chance(0.6))
            {
                int cut = tw + rng.Range(2, Py.Div(cw, 20) - 2) * 20;
                south.Add(("原料", new I4(tw, 0, cut, ts)));
                south.Add(("加工", new I4(cut, 0, xe, ts)));
            }
            else south.Add(("加工", new I4(tw, 0, xe, ts)));
            var masses = new List<Mass>();
            int wall = rng.Range(4, 6) * 10;
            south.Add(("加工", new I4(tw, ts + cd, xe, D)));
            foreach (var (stage, rc) in south)
                masses.Add(new Mass($"{masses.Count}_{stage}", rc, wall, Dark(rng, wall), SecRoofOf(sec)));
            wall = rng.Range(Py.Div(Math.Max(60, masses.Max(m => m.Wall) + 20), 10), 9) * 10;
            masses.Add(new Mass($"{masses.Count}_組裝", new I4(xe, 0, xe + te, D), wall, Dark(rng, wall), Roof.MakeVault("Y", 20)));
            masses.Add(Power(rng, $"{masses.Count}_動力", new I4(0, 0, tw, D), wall + 20));
            return masses;
        }

        // ---------------------------------------------------------------- 構圖檢查

        static string Family(string kind)
        {
            switch (kind) { case "saw": return "saw"; case "gable": return "gable"; case "vault": case "groin": return "vault"; }
            return null;
        }

        static bool Touch(Mass a, Mass b)
        {
            var A = a.Rect; var B = b.Rect;
            return ((A.C == B.A || B.C == A.A) && Math.Min(A.D, B.D) > Math.Max(A.B, B.B))
                || ((A.D == B.B || B.D == A.B) && Math.Min(A.C, B.C) > Math.Max(A.A, B.A));
        }

        public static List<string> Taste(Shell shell)
        {
            var bad = new List<string>();
            var ms = shell.Masses;
            var fam = new HashSet<string>(ms.Select(m => Family(m.Roof.Kind)).Where(f => f != null));
            if (fam.Count > 2) bad.Add("屋頂超過兩種");
            for (int i = 0; i < ms.Count; i++)
                for (int j = i + 1; j < ms.Count; j++)
                {
                    int dh = Math.Abs(ms[i].Wall - ms[j].Wall);
                    if (Touch(ms[i], ms[j]) && 0 < dh && dh < 20) bad.Add($"{ms[i].Name} 跟 {ms[j].Name} 相鄰但高度只差 {dh}");
                }
            int nw = ms.Select(m => m.Wall).Distinct().Count();
            if (nw > (shell.Name.EndsWith("comb") ? 4 : 3)) bad.Add($"牆高有 {nw} 種，太多");
            var main = ms.Where(m => m.Name.Contains("組裝") || m.Name.Contains("十字")).ToList();
            int area = main.Sum(m => m.W * m.D);
            foreach (var m in ms)
            {
                if (main.Contains(m)) continue;
                if (m.Name.EndsWith("動力"))
                {
                    if (m.W * m.D > 0.6 * area) bad.Add("動力樓佔地超過主體六成");
                }
                else
                {
                    if (m.W * m.D > area) bad.Add($"{m.Name} 佔地比主體大");
                    if (m.Wall > main[0].Wall - 20) bad.Add($"{m.Name} 沒有比主體矮 20 m");
                }
            }
            var teeth = ms.Where(m => m.Name.Contains("側翼")).ToList();
            if (shell.Name.EndsWith("comb"))
            {
                if (!(2 <= teeth.Count && teeth.Count <= 4)) bad.Add($"梳齒 {teeth.Count} 支");
                if (teeth.Select(m => $"{m.W}|{m.D}|{m.Wall}|{m.Roof.Key()}").Distinct().Count() > 1) bad.Add("梳齒不一致");
            }
            return bad;
        }

        // ---------------------------------------------------------------- 外牆上的東西

        static List<(int, int)> ExtRuns(Shell shell, Mass m, string side, HashSet<(string, int)> used)
        {
            int n = MassUtil.GetEdge(m.Rect, side).N;
            var f = m.GetFace(side);
            var opened = new HashSet<int>();
            foreach (var op in f.Opens) for (int j = 0; j < op.N; j++) opened.Add(op.Seg + j);
            var ok = new bool[n];
            for (int i = 0; i < n; i++)
                ok[i] = MassUtil.Neighbor(shell, m, side, i) == null && !opened.Contains(i) && !used.Contains((side, i));
            var runs = new List<(int, int)>();
            int k = 0;
            while (k < n)
            {
                if (ok[k])
                {
                    int j = k;
                    while (j < n && ok[j]) j++;
                    runs.Add((k, j));
                    k = j;
                }
                else k++;
            }
            return runs;
        }

        static readonly string[] OpenClosed = { "Open", "Closed" };

        /// <summary>在 sides 其中一面找一段夠長的外牆放門（不碰轉角那一段）。放得下回傳 true。</summary>
        public static bool PutDoor(Rng rng, Shell shell, Mass m, IList<string> sides, string dname, int span, HashSet<(string, int)> used)
        {
            var cand = new List<(string, int)>();
            foreach (var side in sides)
                foreach (var (i0, i1) in ExtRuns(shell, m, side, used))
                {
                    int lo = i0 + (i0 == 0 ? 1 : 0), hi = i1 - span - (i1 == MassUtil.GetEdge(m.Rect, side).N ? 1 : 0);
                    for (int s = lo; s <= hi; s++) cand.Add((side, s));
                }
            if (cand.Count == 0) return false;
            var (sd, ss) = rng.Choice(cand);
            m.FaceSetDefault(sd).Doors.Add(new DoorSpec(ss, $"{dname}_{rng.Choice(OpenClosed)}"));
            for (int j = 0; j < span; j++) used.Add((sd, ss + j));
            return true;
        }

        static bool HitRect(I4 rc, Shell shell, int gap = 0)
        {
            foreach (var m in shell.Masses)
            {
                var r = m.Rect;
                if (r.A - gap < rc.C && r.C + gap > rc.A && r.B - gap < rc.D && r.D + gap > rc.B) return true;
            }
            return false;
        }

        static bool RectCircle(I4 rc, double x, double y, double R)
        {
            double dx = Math.Max(Math.Max(rc.A - x, 0), x - rc.C), dy = Math.Max(Math.Max(rc.B - y, 0), y - rc.D);
            return dx * dx + dy * dy < R * R - 1e-6;
        }

        static bool Clear(Shell shell, double x, double y, int R, int gap = 10)
        {
            foreach (var m in shell.Masses)
            {
                var r = m.Rect;
                if (r.A - R - gap < x && x < r.C + R + gap && r.B - R - gap < y && y < r.D + R + gap) return false;
            }
            if (shell.Stairs.Any(st => RectCircle(MassUtil.StairRect(shell.GetMass(st.MassName), st), x, y, R))) return false;
            return shell.Attach.All(a => (a.X - x) * (a.X - x) + (a.Y - y) * (a.Y - y) >= (a.R + R) * (a.R + R) - 1e-6);
        }

        static List<(double, double)> RowOutside(Shell shell, Mass m, HashSet<(string, int)> used, int n, int R, string[] sides)
        {
            foreach (var side in sides)
            {
                var e = MassUtil.GetEdge(m.Rect, side);
                foreach (var (i0, i1) in ExtRuns(shell, m, side, used))
                {
                    int L = (i1 - i0) * 10;
                    if (L < n * 2 * R) continue;
                    double s0 = i0 * 10 + (L - n * 2 * R) / 2.0 + R;
                    var pts = new List<(double, double)>();
                    for (int k = 0; k < n; k++)
                        pts.Add((e.Px + e.Dx * (s0 + k * 2 * R) + e.Dy * 2 * R, e.Py + e.Dy * (s0 + k * 2 * R) - e.Dx * 2 * R));
                    if (pts.All(p => Clear(shell, p.Item1, p.Item2, R)))
                    {
                        for (int j = i0; j < i1; j++) used.Add((side, j));
                        return pts;
                    }
                }
            }
            return new List<(double, double)>();
        }

        static bool AddStair(Rng rng, Shell shell, Dictionary<string, HashSet<(string, int)>> used)
        {
            var cand = new List<(Mass, Stair)>();
            foreach (var m in shell.Masses)
            {
                if (m.Wall < 30 || m.Roof.Kind == "groin") continue;
                foreach (var side in MassUtil.Sides)
                {
                    int n = MassUtil.GetEdge(m.Rect, side).N;
                    foreach (var (i0, i1) in ExtRuns(shell, m, side, used[m.Name]))
                        for (int s = Math.Max(i0, 1); s < Math.Min(i1, n - 1) - 4 + 1; s++)
                        {
                            var st = new Stair(m.Name, side, s, m.Wall);
                            var rc = MassUtil.StairRect(m, st);
                            bool near = shell.Masses.Any(o => o != m && o.Rect.A - 10 < rc.C && o.Rect.C + 10 > rc.A
                                                              && o.Rect.B - 10 < rc.D && o.Rect.D + 10 > rc.B);
                            if (near || HitRect(rc, shell) || shell.Attach.Any(a => RectCircle(rc, a.X, a.Y, a.R))) continue;
                            if (shell.Stairs.Select(t => MassUtil.StairRect(shell.GetMass(t.MassName), t))
                                .Any(o => !(rc.C <= o.A || rc.A >= o.C || rc.D <= o.B || rc.B >= o.D))) continue;
                            cand.Add((m, st));
                        }
                }
            }
            if (cand.Count == 0) return false;
            var (mm, stt) = rng.Choice(cand);
            shell.Stairs.Add(stt);
            var f = mm.FaceSetDefault(stt.Side);
            for (int z = 0; z < stt.Top - 9; z += 10)
            {
                int seg = Py.Mod(Py.Div(z, 10), 2) == 0 ? stt.Seg + 3 : stt.Seg;
                f.Doors.Add(new DoorSpec(seg, PD, z));
            }
            for (int j = 0; j < 4; j++) used[mm.Name].Add((stt.Side, stt.Seg + j));
            return true;
        }

        /// <summary>同一個種子永遠得到同一棟：構圖不合格（Taste）就換下一個子種子重抽。</summary>
        public static Shell GenFactory(long seed, string template = null, int tries = 200)
        {
            var rng = new Rng(seed).Fork("factory");
            template = template ?? rng.Weighted(TEMPLATES);
            for (int n = 0; n < tries; n++)
            {
                var shell = Build(rng.Fork($"{template}{n}"), seed, template);
                if (MassUtil.Validate(shell).Count == 0 && Taste(shell).Count == 0)
                {
                    shell.Tries = n + 1;
                    return shell;
                }
            }
            throw new Exception($"種子 {seed} {template}：重抽 {tries} 次都不合格");
        }

        static string Stage(Mass m) { return m.Name.Split('_')[1]; }

        static Shell Build(Rng rng, long seed, string template)
        {
            List<Mass> masses;
            switch (template)
            {
                case "spine": masses = TplSpine(rng); break;
                case "comb": masses = TplComb(rng); break;
                case "cross": masses = TplCross(rng); break;
                case "court": masses = TplCourt(rng); break;
                default: throw new ArgumentException(template);
            }
            if (rng.Chance(0.5))                                         // 鏡像
            {
                int W = masses.Max(m => m.Rect.C) + masses.Min(m => m.Rect.A);
                foreach (var m in masses)
                {
                    var r = m.Rect;
                    m.Rect = new I4(W - r.C, r.B, W - r.A, r.D);
                    if (m.Roof.Pent.HasValue)
                    {
                        var p = m.Roof.Pent.Value;
                        m.Roof.Pent = new I4(W - p.C, p.B, W - p.A, p.D);
                    }
                }
            }
            var shell = new Shell($"Factory_{seed}_{template}", masses);
            shell.Glass = rng.Chance(0.15);
            shell.Buttress = !shell.Glass && rng.Chance(0.5);
            var used = new Dictionary<string, HashSet<(string, int)>>();
            foreach (var m in masses) used[m.Name] = new HashSet<(string, int)>();

            foreach (var m in masses)                                    // 天車、開放框架
            {
                string stage = Stage(m);
                if ((stage == "組裝" || stage == "側翼") && Math.Min(m.W, m.D) >= 40 && m.Dark >= 30)
                    m.Crane = new[] { m.Dark - 5, rng.Range(2, Py.Div(Math.Max(m.W, m.D), 10) - 2) * 10 };
                if (stage == "組裝" && TIERS.ContainsKey(m.Dark) && rng.Chance(0.5))
                {
                    var faces = MassUtil.Sides.Where(s =>
                    {
                        int n = MassUtil.GetEdge(m.Rect, s).N;
                        if (n < 4 || n % 2 != 0) return false;
                        for (int i = 0; i < n; i++) if (MassUtil.Neighbor(shell, m, s, i) != null) return false;
                        return true;
                    }).ToList();
                    if (faces.Count > 0)
                    {
                        string side = faces[0];
                        foreach (var s in faces) if (MassUtil.GetEdge(m.Rect, s).N > MassUtil.GetEdge(m.Rect, side).N) side = s;
                        int n = MassUtil.GetEdge(m.Rect, side).N;
                        var f = new Face();
                        f.Opens.Add(new Open(0, n, m.Dark, TIERS[m.Dark], new[] { 0, n * 10 - 20 }));
                        m.Faces[side] = f;
                    }
                }
            }

            var allSides = new[] { "N", "E", "W", "S" };
            foreach (var m in masses)                                    // 附掛物
            {
                string stage = Stage(m);
                if (stage == "原料")
                {
                    int n = rng.Range(2, 4), H = rng.Range(3, 6) * 10;
                    string roof = rng.Choice(new[] { "S", "T", "flat" });
                    foreach (var (px, py) in RowOutside(shell, m, used[m.Name], n, 10, allSides))
                        shell.Attach.Add(new Attach("silo", px, py, 10, H, null, roof));
                }
                else if (stage == "動力")
                {
                    int n = rng.Range(1, 2);
                    int H = Math.Min(m.Wall + rng.Range(1, 3) * 10, 140);
                    foreach (var (px, py) in RowOutside(shell, m, used[m.Name], n, 10, allSides))
                        shell.Attach.Add(new Attach("chimney", px, py, 10, H, H - 40));
                }
            }

            if (rng.Chance(0.7))                                         // 外掛樓梯塔
            {
                int k = rng.Range(1, 2);
                for (int i = 0; i < k; i++) AddStair(rng, shell, used);
            }

            foreach (var m in masses)                                    // 門
            {
                string stage = Stage(m);
                var u = used[m.Name];
                // Python 的 dict 字面值每次都會算 "加工" 那一項，所以每個量體都會抽一次亂數
                var jiagong = rng.Chance(0.6) ? new List<string> { "W-HD-20" } : new List<string>();
                List<string> big = null;
                switch (stage)
                {
                    case "原料": big = new List<string> { "W-HD-20" }; break;
                    case "加工": big = jiagong; break;
                    case "組裝": big = new List<string> { "W-HD-40", "W-HD-20" }; break;
                    case "側翼": big = new List<string> { m.W >= 60 ? "W-HD-40" : "W-HD-20" }; break;
                    case "動力": big = new List<string>(); break;
                }
                IList<string> sides = stage == "側翼" ? new[] { "E", "W", "N", "S" } : new[] { "S", "E", "W" };
                if (stage.Contains("臂"))
                {
                    var c = masses.First(o => o.Name.Contains("中央")).Rect;
                    sides = new[] { m.Rect.C <= c.A ? "W" : m.Rect.A >= c.C ? "E" : m.Rect.B >= c.D ? "N" : "S" };
                }
                string armDoor = Math.Min(m.W, m.D) >= 60 ? "W-HD-40" : "W-HD-20";
                var dflt = stage.Contains("臂") && rng.Chance(0.7) ? new List<string> { armDoor } : new List<string>();
                foreach (var dn0 in big ?? dflt)
                {
                    string dname = dn0;
                    int span = dname == "W-HD-20" ? 2 : 4, hd = dname == "W-HD-20" ? 20 : 40;
                    if (hd > m.Dark) { dname = "W-HD-20"; span = 2; hd = 20; }
                    if (hd <= m.Dark) PutDoor(rng, shell, m, sides, dname, span, u);
                }
                if (stage.Contains("中央")) continue;
                int cnt = stage == "動力" || stage == "側翼" ? rng.Range(1, 2) : rng.Range(0, 1);
                for (int i = 0; i < cnt; i++) PutDoor(rng, shell, m, MassUtil.Sides, "W-10-DR", 1, u);
            }
            return shell;
        }
    }
}
