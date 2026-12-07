// Diva Ex Machina - 量體描述（對應 Python：DEM_Mass.py）
// 一棟只有外殼的建築 = 幾個矩形量體 + 附掛物。座標單位公尺，量體邊界落在 10 m 格線上。
// 面：S (x0,y0)→(x1,y0)、E (x1,y0)→(x1,y1)、N (x1,y1)→(x0,y1)、W (x0,y1)→(x0,y0)，建築在左手邊。
using System;
using System.Collections.Generic;
using System.Linq;

namespace DivaExMachina.City10
{
    /// <summary>屋頂。Kind：flat、saw、gable、vault、groin。</summary>
    [Serializable]
    public class Roof
    {
        public string Kind;
        public bool HasPent;          // flat 才有這個欄位（值可以是 null）
        public I4? Pent;
        public string Rise;           // saw
        public string Ridge;          // gable
        public string Axis;           // vault
        public int R;                 // vault、groin
        public bool HasFlat;          // vault、groin 的 "flat" 欄位有沒有寫
        public int Flat;

        public static Roof MakeFlat(I4? pent = null) { return new Roof { Kind = "flat", HasPent = true, Pent = pent }; }
        public static Roof MakeSaw(string rise) { return new Roof { Kind = "saw", Rise = rise }; }
        public static Roof MakeGable(string ridge) { return new Roof { Kind = "gable", Ridge = ridge }; }
        public static Roof MakeVault(string axis, int r) { return new Roof { Kind = "vault", Axis = axis, R = r }; }
        public static Roof MakeVault(string axis, int r, int flat) { return new Roof { Kind = "vault", Axis = axis, R = r, HasFlat = true, Flat = flat }; }
        public static Roof MakeGroin(int r, int flat) { return new Roof { Kind = "groin", R = r, HasFlat = true, Flat = flat }; }

        public Roof Copy() { return (Roof)MemberwiseClone(); }

        /// <summary>比對兩個屋頂寫法是不是一樣（Python 用 str(roof)）。</summary>
        public string Key()
        {
            switch (Kind)
            {
                case "flat": return "flat:" + (Pent.HasValue ? Pent.Value.ToString() : "None");
                case "saw": return "saw:" + Rise;
                case "gable": return "gable:" + Ridge;
                case "vault": return "vault:" + Axis + ":" + R + (HasFlat ? ":" + Flat : "");
                default: return Kind + ":" + R + (HasFlat ? ":" + Flat : "");
            }
        }
    }

    /// <summary>開放框架：這幾段下半部不封牆，改用巨柱 + 大樑 + 交叉斜撐，上方只掛玻璃帶。</summary>
    [Serializable]
    public class Open
    {
        public int Seg, N, Zg;
        public int[] Tiers;
        public int[] Braces;
        public Open(int seg, int n, int zg, int[] tiers, int[] braces) { Seg = seg; N = n; Zg = zg; Tiers = tiers; Braces = braces; }
    }

    /// <summary>門：(段, 門模組) 或 (段, 門模組, 離地高度)。</summary>
    [Serializable]
    public class DoorSpec
    {
        public int Seg;
        public string Name;
        public bool HasZ;
        public int Z;
        public DoorSpec(int seg, string name) { Seg = seg; Name = name; }
        public DoorSpec(int seg, string name, int z) { Seg = seg; Name = name; HasZ = true; Z = z; }
    }

    [Serializable]
    public class Face
    {
        public List<DoorSpec> Doors = new List<DoorSpec>();
        public List<Open> Opens = new List<Open>();
    }

    [Serializable]
    public class Mass
    {
        public string Name;
        public I4 Rect;
        public int Wall;
        public int Dark;
        public Roof Roof;
        public Dictionary<string, Face> Faces = new Dictionary<string, Face>();
        public int[] Crane;          // (軌道高, 天車位置) 或 null

        public Mass(string name, I4 rect, int wall, int dark, Roof roof, Dictionary<string, Face> faces = null, int[] crane = null)
        {
            Name = name; Rect = rect; Wall = wall; Dark = dark; Roof = roof;
            if (faces != null) Faces = faces;
            Crane = crane;
        }

        public int W => Rect.C - Rect.A;
        public int D => Rect.D - Rect.B;

        public int Top()
        {
            if (Roof.Kind == "saw" || Roof.Kind == "gable") return Wall + 10;
            if (Roof.Kind == "vault" || Roof.Kind == "groin") return Wall + Roof.R;
            return Wall;
        }

        public Face GetFace(string side) { return Faces.TryGetValue(side, out var f) ? f : new Face(); }

        public Face FaceSetDefault(string side)
        {
            if (!Faces.TryGetValue(side, out var f)) { f = new Face(); Faces[side] = f; }
            return f;
        }

        public bool Contains(double x, double y) { return Rect.A <= x && x <= Rect.C && Rect.B <= y && y <= Rect.D; }
    }

    [Serializable]
    public class Attach
    {
        public string Kind;          // chimney、silo
        public double X, Y;
        public int R = 10;
        public int H = 100;
        public int? Ring;
        public string RoofKind = "flat";
        public Attach(string kind, double x, double y, int r = 10, int h = 100, int? ring = null, string roof = "flat")
        { Kind = kind; X = x; Y = y; R = r; H = h; Ring = ring; RoofKind = roof; }
    }

    [Serializable]
    public class Stair
    {
        public string MassName, Side;
        public int Seg, Top;
        public Stair(string mass, string side, int seg, int top) { MassName = mass; Side = side; Seg = seg; Top = top; }
    }

    [Serializable]
    public class Shell
    {
        public string Name;
        public List<Mass> Masses;
        public List<Attach> Attach = new List<Attach>();
        public List<Stair> Stairs = new List<Stair>();
        public bool Buttress = false;
        public bool Glass = true;
        public int Tries = 1;

        public Shell(string name, List<Mass> masses, List<Attach> attach = null)
        {
            Name = name; Masses = masses;
            if (attach != null) Attach = attach;
        }

        public Mass GetMass(string name) { return Masses.First(m => m.Name == name); }
    }

    public struct Edge
    {
        public int Px, Py, Dx, Dy, N;
    }

    public static class MassUtil
    {
        public static readonly string[] Sides = { "S", "E", "N", "W" };
        public static readonly Dictionary<int, string> Vault = new Dictionary<int, string> { { 10, "R-VT-10-10" }, { 20, "R-VT-20-20" } };
        public static readonly Dictionary<int, string> VaultEnd = new Dictionary<int, string> { { 10, "F-QC-10" }, { 20, "F-QC-20" } };

        public static Edge GetEdge(I4 r, string side)
        {
            switch (side)
            {
                case "S": return new Edge { Px = r.A, Py = r.B, Dx = 1, Dy = 0, N = Py.Div(r.C - r.A, 10) };
                case "E": return new Edge { Px = r.C, Py = r.B, Dx = 0, Dy = 1, N = Py.Div(r.D - r.B, 10) };
                case "N": return new Edge { Px = r.C, Py = r.D, Dx = -1, Dy = 0, N = Py.Div(r.C - r.A, 10) };
                case "W": return new Edge { Px = r.A, Py = r.D, Dx = 0, Dy = -1, N = Py.Div(r.D - r.B, 10) };
            }
            throw new ArgumentException(side);
        }

        /// <summary>m 的 side 面第 i 段外側是哪個量體（沒有 = null，外牆）。</summary>
        public static Mass Neighbor(Shell shell, Mass m, string side, int i)
        {
            var e = GetEdge(m.Rect, side);
            int mx = e.Px + e.Dx * (i * 10 + 5), my = e.Py + e.Dy * (i * 10 + 5);
            int ox = mx + e.Dy * 5, oy = my - e.Dx * 5;
            foreach (var o in shell.Masses)
                if (o != m && o.Rect.A < ox && ox < o.Rect.C && o.Rect.B < oy && oy < o.Rect.D) return o;
            return null;
        }

        static int FlatOf(Roof r) { return r.HasFlat ? r.Flat : 0; }

        public static bool Joined(Mass m, Mass o)
        {
            return o != null && m.Wall == o.Wall && (m.Roof.Kind == "vault" || m.Roof.Kind == "groin")
                && (o.Roof.Kind == "vault" || o.Roof.Kind == "groin") && m.Roof.R == o.Roof.R
                && FlatOf(m.Roof) == FlatOf(o.Roof);
        }

        /// <summary>樓梯塔局部座標：回傳原點、ex、ey，世界 = 原點 + ex·x' + ey·y'。</summary>
        public static ((int x, int y) o, (int x, int y) ex, (int x, int y) ey) StairFrame(Mass m, Stair st)
        {
            var e = GetEdge(m.Rect, st.Side);
            var ex = (-e.Dy, e.Dx);
            var ey = (-ex.Item2, ex.Item1);
            int s = (st.Seg + 4) * 10;
            return ((e.Px + e.Dx * s - ex.Item1 * 20, e.Py + e.Dy * s - ex.Item2 * 20), ex, ey);
        }

        public static I4 StairRect(Mass m, Stair st)
        {
            var f = StairFrame(m, st);
            int xmin = int.MaxValue, ymin = int.MaxValue, xmax = int.MinValue, ymax = int.MinValue;
            foreach (int a in new[] { 0, 20 })
                foreach (int c in new[] { 0, 40 })
                {
                    int x = f.o.x + f.ex.x * a + f.ey.x * c, y = f.o.y + f.ex.y * a + f.ey.y * c;
                    xmin = Math.Min(xmin, x); xmax = Math.Max(xmax, x); ymin = Math.Min(ymin, y); ymax = Math.Max(ymax, y);
                }
            return new I4(xmin, ymin, xmax, ymax);
        }

        /// <summary>共用牆歸誰：牆比較高的那個；一樣高時歸清單裡前面那個。</summary>
        public static bool Owns(Mass m, Mass o, Shell shell)
        {
            if (o == null) return true;
            if (m.Wall != o.Wall) return m.Wall > o.Wall;
            return shell.Masses.IndexOf(m) < shell.Masses.IndexOf(o);
        }

        static bool Overlap(I4 a, I4 b) { return !(b.C <= a.A || b.A >= a.C || b.D <= a.B || b.B >= a.D); }

        public static List<string> Validate(Shell shell)
        {
            var err = new List<string>();
            foreach (var m in shell.Masses)
            {
                var rc = m.Rect;
                if (rc.A % 10 != 0 || rc.B % 10 != 0 || rc.C % 10 != 0 || rc.D % 10 != 0 || rc.C <= rc.A || rc.D <= rc.B)
                    err.Add($"{m.Name}：邊界不在 10 m 格線上");
                if (m.Wall % 5 != 0 || !(0 < m.Dark && m.Dark <= m.Wall))
                    err.Add($"{m.Name}：牆高 {m.Wall} / 深色段 {m.Dark} 不合理");
                var r = m.Roof;
                if (r.Kind == "vault")
                {
                    int span = r.Axis == "X" ? m.D : m.W;
                    int one = 2 * r.R + FlatOf(r);
                    if (!Vault.ContainsKey(r.R) || FlatOf(r) % 10 != 0 || Py.Mod(span, one) != 0)
                        err.Add($"{m.Name}：拱頂 R{r.R} 寬 {one}，量體寬 {span} 不是它的倍數");
                }
                if (r.Kind == "groin")
                {
                    int one = 2 * r.R + FlatOf(r);
                    if (!Vault.ContainsKey(r.R) || FlatOf(r) % 10 != 0 || m.W != one || m.D != one)
                        err.Add($"{m.Name}：交叉拱要 {one} × {one} 正方形");
                }
                if (r.Kind == "gable")
                {
                    int span = r.Ridge == "Y" ? m.W : m.D;
                    if (Py.Mod(span, 20) != 0) err.Add($"{m.Name}：人字頂每跨 20 m，量體寬 {span} 不是 20 的倍數");
                }
                foreach (var kv in m.Faces)
                {
                    int n = GetEdge(m.Rect, kv.Key).N;
                    foreach (var d in kv.Value.Doors)
                    {
                        int z = d.HasZ ? d.Z : 0;
                        if (d.Seg < 0 || d.Seg >= n || z + 10 > m.Wall)
                            err.Add($"{m.Name} {kv.Key}：門 {d.Name} 在第 {d.Seg} 段、離地 {z}，超出範圍");
                    }
                    foreach (var op in kv.Value.Opens)
                        if (op.Seg + op.N > n || op.Tiers.Sum() != op.Zg)
                            err.Add($"{m.Name} {kv.Key}：開放框架範圍或分層不對");
                }
                if (r.Kind == "flat" && r.Pent.HasValue)
                {
                    var p = r.Pent.Value;
                    if (!(rc.A < p.A && p.A < p.C && p.C < rc.C && rc.B < p.B && p.B < p.D && p.D < rc.D))
                        err.Add($"{m.Name}：屋頂機房不在屋頂上");
                }
                foreach (var o in shell.Masses)
                    if (o != m && Overlap(m.Rect, o.Rect)) err.Add($"{m.Name} 跟 {o.Name} 重疊");
            }
            foreach (var st in shell.Stairs)
            {
                var m = shell.GetMass(st.MassName);
                int n = GetEdge(m.Rect, st.Side).N;
                if (st.Seg < 0 || st.Seg + 4 > n || st.Top > m.Wall)
                    err.Add($"樓梯塔 {st.MassName} {st.Side}{st.Seg}：超出牆面或比牆高");
                bool any = false;
                for (int j = 0; j < 4; j++) if (Neighbor(shell, m, st.Side, st.Seg + j) != null) any = true;
                if (any) err.Add($"樓梯塔 {st.MassName} {st.Side}{st.Seg}：貼的不是外牆");
                var sr = StairRect(m, st);
                foreach (var o in shell.Masses)
                    if (Overlap(sr, o.Rect)) err.Add($"樓梯塔 {st.MassName} {st.Side}{st.Seg} 跟 {o.Name} 重疊");
            }
            return err;
        }

        static Dictionary<string, Face> F(params (string side, Face f)[] faces)
        {
            var d = new Dictionary<string, Face>();
            foreach (var x in faces) d[x.side] = x.f;
            return d;
        }

        static Face Doors(params (int s, string n)[] ds)
        {
            var f = new Face();
            foreach (var d in ds) f.Doors.Add(new DoorSpec(d.s, d.n));
            return f;
        }

        /// <summary>手寫 Sample12（L 型巨型生產廠）的量體描述。</summary>
        public static Shell Sample12()
        {
            var dW = Doors((10, "W-HD-20_Closed"));
            dW.Opens.Add(new Open(0, 8, 50, new[] { 30, 20 }, new[] { 0, 60 }));
            var bS = new Face();
            bS.Opens.Add(new Open(0, 10, 60, new[] { 30, 30 }, new[] { 0, 80 }));
            return new Shell("Gen_Sample12", new List<Mass>
            {
                new Mass("A_鋸齒", new I4(0, 0, 120, 80), 50, 40, Roof.MakeSaw("N"),
                         F(("S", Doors((4, "W-HD-20_Open"))), ("W", Doors((2, "W-HD-40_Open"))))),
                new Mass("B_雙拱", new I4(120, 0, 220, 80), 80, 60, Roof.MakeVault("X", 20), F(("S", bS)), new[] { 55, 50 }),
                new Mass("C_角樓", new I4(220, 0, 300, 80), 90, 60, Roof.MakeFlat(new I4(240, 20, 280, 60)),
                         F(("E", Doors((1, "W-10-DR_Closed"), (6, "W-10-DR_Open"))))),
                new Mass("D_北翼", new I4(220, 80, 300, 240), 70, 50, Roof.MakeGable("Y"),
                         F(("E", Doors((4, "W-10-DR_Closed"), (11, "W-10-DR_Open"))), ("N", Doors((2, "W-HD-40_Closed"))), ("W", dW)),
                         new[] { 45, 120 }),
            }, new List<Attach> { new Attach("chimney", 40, 100, 10, 100, 60), new Attach("chimney", 80, 100, 10, 100, 60) });
        }
    }
}
