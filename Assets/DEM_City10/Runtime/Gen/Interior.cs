// Diva Ex Machina - 建築內部（對應 Python：DEM_Interior.py）
// 把房間放進工廠外殼：每個量體切成格子狀的房間、分外門、決定房間類型、開隔間門或打通成柱列、量體共用牆開內門，
// 最後每間跑 RoomGen。純資料，不用 UnityEngine。房間 id「建築 id/量體序號 + 字母」，同一個種子永遠同一個 id，
// Unity 端照 id 記住哪幾間上鎖。
using System;
using System.Collections.Generic;
using System.Linq;

namespace DivaExMachina.City10
{
    public class InteriorPlan
    {
        public string Id;
        public List<Room> Rooms = new List<Room>();
        public Dictionary<string, RoomLayout> Layouts = new Dictionary<string, RoomLayout>();
        public Dictionary<string, int> MassOf = new Dictionary<string, int>();
        public List<(string a, string b, string kind)> Links = new List<(string, string, string)>();
        public List<(string a, string b, string side)> OpenLinks = new List<(string, string, string)>();   // 打通成柱列（兩邊都沒上鎖時）
        public List<(string rid, RoomPort port, bool open)> Entrances = new List<(string, RoomPort, bool)>();
        public List<(int mass, string side, int seg, string mod)> ShellDoors = new List<(int, string, int, string)>();
        public List<(int mass, string side, int seg)> Opened = new List<(int, string, int)>();
        public List<string> Notes = new List<string>();

        public InteriorPlan(string id) { Id = id; }
    }

    public static class Interior
    {
        static readonly Dictionary<string, string> DOOR_KIND = new Dictionary<string, string>
        { ["W-HD-40"] = "heavy", ["W-HD-20"] = "light", ["W-10-DR"] = "vehicle", ["W-10-PD"] = "person", ["W-10-H5-PD"] = "person" };
        public static readonly Dictionary<string, string> KIND_DOOR = new Dictionary<string, string>
        { ["heavy"] = "W-HD-40", ["light"] = "W-HD-20", ["vehicle"] = "W-10-DR", ["person"] = "W-10-PD" };
        const string LETTERS = "abcdefgh";
        static readonly string[] SIDES = { "S", "E", "N", "W" };

        static readonly string[] OPEN_KINDS = { "bigbay", "hangar", "warehouse" };
        const int OPEN_MAX_ROOMS = 3;
        const int OPEN_MAX_SPAN = 25;        // 250 m
        const double OPEN_CHANCE = 0.85;

        public static CellRect MassCells(Mass m)
        {
            return new CellRect(Py.Div(m.Rect.A, 10), Py.Div(m.Rect.B, 10), Py.Div(m.Rect.C, 10), Py.Div(m.Rect.D, 10));
        }

        /// <summary>外殼量體上的門 → (side, at, kind, open, seg)。離地的門（樓梯塔平台）不算。</summary>
        public static List<(string side, int at, string kind, bool open, int seg)> ShellPorts(Mass m)
        {
            var R = MassCells(m);
            var o = new List<(string, int, string, bool, int)>();
            foreach (var side in SIDES)
            {
                if (!m.Faces.TryGetValue(side, out var f)) continue;
                foreach (var d in f.Doors)
                {
                    if (d.HasZ && d.Z != 0) continue;
                    if (!DOOR_KIND.TryGetValue(d.Name.Split('_')[0], out var kind)) continue;
                    int span = Pass.Width(kind);
                    int at = side == "S" || side == "E" ? d.Seg : (side == "N" ? R.W : R.D) - d.Seg - span;
                    o.Add((side, at, kind, d.Name.EndsWith("_Open") || d.Name.EndsWith("_OP"), d.Seg));
                }
            }
            return o;
        }

        static string PrimaryKind(string role, int h, List<RoomPort> ports, CellRect R)
        {
            var kinds = new HashSet<string>(ports.Select(p => p.Kind));
            if (kinds.Contains("heavy") && h >= 8 && Math.Min(R.W, R.D) >= 6) return "bigbay";
            if ((kinds.Contains("heavy") || kinds.Contains("light")) && h >= 4) return "hangar";
            return role == "組裝" || R.W * R.D >= 40 ? "warehouse" : "maint";
        }

        /// <summary>L 格切成 n 段（沒給就照長度，最多 4 段）：每段至少 3 格；切線不能穿過邊上的門。</summary>
        static List<(int a, int b)> Splits(int L, List<(int at, int span)> longPorts, int? nGiven = null)
        {
            int n = nGiven ?? Math.Max(1, Math.Min(4, L / 9));
            var bad = new HashSet<int>();
            foreach (var (at, span) in longPorts) for (int c = at + 1; c < at + span; c++) bad.Add(c);
            for (int n_ = n; n_ >= 1; n_--)
            {
                var cuts = new List<int>();
                bool ok = true;
                for (int q = 1; q < n_; q++)
                {
                    int target = (int)Math.Round((double)L * q / n_, MidpointRounding.ToEven);
                    int? best = null;
                    for (int dlt = 0; dlt < L && best == null; dlt++)
                        foreach (var c in new[] { target - dlt, target + dlt })
                        {
                            int lo = (cuts.Count > 0 ? cuts[cuts.Count - 1] : 0) + 3;
                            if (lo <= c && c <= L - 3 * (n_ - q) && !bad.Contains(c)) { best = c; break; }
                        }
                    if (best == null) { ok = false; break; }
                    cuts.Add(best.Value);
                }
                if (ok)
                {
                    var b = new List<int> { 0 };
                    b.AddRange(cuts);
                    b.Add(L);
                    var o = new List<(int, int)>();
                    for (int i = 0; i + 1 < b.Count; i++) o.Add((b[i], b[i + 1]));
                    return o;
                }
            }
            return new List<(int, int)> { (0, L) };
        }

        static RoomPort PortFor(Room room, string side, int atAbs, string kind)
        {
            var R = room.Rect;
            return new RoomPort(side, atAbs - (side == "S" || side == "N" ? R.I0 : R.J0), kind);
        }

        /// <summary>A、B 共用的牆：(A 的哪一面, 沿邊絕對座標起, 止)，沒有共用回傳 null。</summary>
        public static (string side, int lo, int hi)? Shared(CellRect A, CellRect B)
        {
            int j0 = Math.Max(A.J0, B.J0), j1 = Math.Min(A.J1, B.J1);
            if (j1 > j0)
            {
                if (A.I1 == B.I0) return ("E", j0, j1);
                if (B.I1 == A.I0) return ("W", j0, j1);
            }
            int i0 = Math.Max(A.I0, B.I0), i1 = Math.Min(A.I1, B.I1);
            if (i1 > i0)
            {
                if (A.J1 == B.J0) return ("N", i0, i1);
                if (B.J1 == A.J0) return ("S", i0, i1);
            }
            return null;
        }

        /// <summary>絕對格子座標換回外殼面的段號（逆時針，從這一面的起點數）。</summary>
        public static int SegOf(CellRect R, string side, int absAt, int span)
        {
            switch (side)
            {
                case "S": return absAt - R.I0;
                case "E": return absAt - R.J0;
                case "N": return R.I1 - absAt - span;
                default: return R.J1 - absAt - span;
            }
        }

        static string Opp(string s) { return s == "S" ? "N" : s == "N" ? "S" : s == "E" ? "W" : "E"; }

        public static InteriorPlan Plan(Shell shell, string bid, Rng rng)
        {
            var it = new InteriorPlan(bid);
            var masses = shell.Masses;
            for (int mi = 0; mi < masses.Count; mi++)
            {
                var m = masses[mi];
                var R = MassCells(m);
                int h = Py.Div(m.Wall, 5);
                string role = m.Name.Contains("_") ? m.Name.Substring(m.Name.IndexOf('_') + 1) : m.Name;
                var ports = ShellPorts(m);
                bool alongX = R.W >= R.D;
                int L = alongX ? R.W : R.D;
                int S = alongX ? R.D : R.W;
                var longSides = alongX ? new[] { "S", "N" } : new[] { "E", "W" };
                var shortSides = alongX ? new[] { "E", "W" } : new[] { "S", "N" };
                var segs = Splits(L, ports.Where(p => longSides.Contains(p.side)).Select(p => (p.at, Pass.Width(p.kind))).ToList());
                var cross = Splits(S, ports.Where(p => shortSides.Contains(p.side)).Select(p => (p.at, Pass.Width(p.kind))).ToList(),
                                   S < 14 ? 1 : 2);
                var rooms = new List<Room>();
                foreach (var (c0, c1) in cross)
                    foreach (var (a, b) in segs)
                    {
                        var rr = alongX ? new CellRect(R.I0 + a, R.J0 + c0, R.I0 + b, R.J0 + c1)
                                        : new CellRect(R.I0 + c0, R.J0 + a, R.I0 + c1, R.J0 + b);
                        rooms.Add(new Room($"{bid}/{mi}{LETTERS[rooms.Count]}", "", rr, 0, h));
                    }
                // 外殼的門分給所在的那間房
                foreach (var (side, at, kind, op, seg) in ports)
                {
                    int absAt = at + (side == "S" || side == "N" ? R.I0 : R.J0);
                    foreach (var room in rooms)
                    {
                        var rr = room.Rect;
                        int lo = side == "S" || side == "N" ? rr.I0 : rr.J0;
                        int hi = side == "S" || side == "N" ? rr.I1 : rr.J1;
                        bool edgeOk = side == "S" ? rr.J0 == R.J0 : side == "N" ? rr.J1 == R.J1 : side == "W" ? rr.I0 == R.I0 : rr.I1 == R.I1;
                        if (edgeOk && lo <= absAt && absAt + Pass.Width(kind) <= hi)
                        {
                            var p = PortFor(room, side, absAt, kind);
                            p.HasMetaSeg = true; p.SegMass = mi; p.SegSide = side; p.Seg = seg;
                            room.Ports.Add(p);
                            it.Entrances.Add((room.Id, p, op));
                            break;
                        }
                    }
                }
                // 房間類型：有最大門的那間是主房，其他依序是倉庫、維修室、機房
                int Best(Room room) { return room.Ports.Count == 0 ? 99 : room.Ports.Min(p => Pass.Index(p.Kind)); }
                var order = Enumerable.Range(0, rooms.Count).OrderBy(i => (Best(rooms[i]), i)).ToList();
                var rest = new List<string> { "warehouse", "maint", "machine" };
                rng.Fork($"kinds{mi}").Shuffle(rest);
                for (int n = 0; n < order.Count; n++)
                {
                    var room = rooms[order[n]];
                    if (n == 0) room.Kind = PrimaryKind(role, h, room.Ports, room.Rect);
                    else
                    {
                        room.Kind = rest[(n - 1) % rest.Count];
                        if (room.Kind == "machine" && room.Rect.W * room.Rect.D > 60) room.Kind = "warehouse";
                    }
                }
                // 隔間牆的門（或打通成柱列）
                var group = new Dictionary<string, HashSet<string>>();
                foreach (var r in rooms) group[r.Id] = new HashSet<string> { r.Id };
                var orng = rng.Fork($"open{mi}");
                for (int x = 0; x < rooms.Count; x++)
                    for (int y = x + 1; y < rooms.Count; y++)
                    {
                        var ra = rooms[x]; var rb = rooms[y];
                        var sa = Shared(ra.Rect, rb.Rect);
                        if (sa == null) continue;
                        var (side, lo, hi) = sa.Value;
                        string kind = Pass.Lower(RoomGen.KINDS[ra.Kind].main, RoomGen.KINDS[rb.Kind].main);
                        while ((Pass.DoorUnits(kind) > h || Pass.Width(kind) > hi - lo) && kind != "person")
                            kind = Pass.Order[Pass.Index(kind) + 1];
                        int at = lo + Py.Div(hi - lo - Pass.Width(kind), 2);
                        ra.Ports.Add(PortFor(ra, side, at, kind));
                        rb.Ports.Add(PortFor(rb, Opp(side), at, kind));
                        it.Links.Add((ra.Id, rb.Id, kind));
                        var g = new HashSet<string>(group[ra.Id]);
                        g.UnionWith(group[rb.Id]);
                        var gr = rooms.Where(r => g.Contains(r.Id)).Select(r => r.Rect).ToList();
                        int span = Math.Max(gr.Max(r => r.I1) - gr.Min(r => r.I0), gr.Max(r => r.J1) - gr.Min(r => r.J0));
                        if (OPEN_KINDS.Contains(ra.Kind) && OPEN_KINDS.Contains(rb.Kind) && !ReferenceEquals(group[ra.Id], group[rb.Id])
                            && g.Count <= OPEN_MAX_ROOMS && span <= OPEN_MAX_SPAN && orng.Chance(OPEN_CHANCE))
                        {
                            foreach (var rid in g) group[rid] = g;
                            ra.Open.Add(side);
                            rb.Open.Add(Opp(side));
                            it.OpenLinks.Add((ra.Id, rb.Id, side));
                        }
                    }
                foreach (var room in rooms) { it.Rooms.Add(room); it.MassOf[room.Id] = mi; }
            }
            // 整棟一扇開著的外門都沒有：把最大的那扇打開
            if (it.Entrances.Count > 0 && !it.Entrances.Any(e => e.open))
            {
                int nb = Enumerable.Range(0, it.Entrances.Count).OrderBy(i => (Pass.Index(it.Entrances[i].port.Kind), i)).First();
                var (rid, p, _) = it.Entrances[nb];
                it.Entrances[nb] = (rid, p, true);
                it.Opened.Add((p.SegMass, p.SegSide, p.Seg));
            }
            // 量體之間的共用牆：找兩邊各一間房共用夠長的一段，開一扇內門
            for (int mi = 0; mi < masses.Count; mi++)
                for (int oi = mi + 1; oi < masses.Count; oi++)
                {
                    var A = it.Rooms.Where(r => it.MassOf[r.Id] == mi).ToList();
                    var B = it.Rooms.Where(r => it.MassOf[r.Id] == oi).ToList();
                    bool done = false;
                    foreach (var ra in A)
                    {
                        foreach (var rb in B)
                        {
                            if (done) break;
                            var sa = Shared(ra.Rect, rb.Rect);
                            if (sa == null) continue;
                            var (side, lo, hi) = sa.Value;
                            string kind = Pass.Lower(RoomGen.KINDS[ra.Kind].main, RoomGen.KINDS[rb.Kind].main);
                            while ((Pass.DoorUnits(kind) > Math.Min(ra.H, rb.H) || Pass.Width(kind) + 2 > hi - lo) && kind != "person")
                                kind = Pass.Order[Pass.Index(kind) + 1];
                            if (Pass.Width(kind) + 2 > hi - lo) continue;
                            int at = lo + Py.Div(hi - lo - Pass.Width(kind), 2);
                            string opp = Opp(side);
                            ra.Ports.Add(PortFor(ra, side, at, kind));
                            rb.Ports.Add(PortFor(rb, opp, at, kind));
                            it.Links.Add((ra.Id, rb.Id, kind));
                            // 外殼：門開在擁有這面牆的量體上（牆比較高的那個）
                            bool mine = masses[mi].Wall >= masses[oi].Wall;
                            int own = mine ? mi : oi;
                            string oside = mine ? side : opp;
                            it.ShellDoors.Add((own, oside, SegOf(MassCells(masses[own]), oside, at, Pass.Width(kind)), KIND_DOOR[kind] + "_Open"));
                            done = true;
                        }
                    }
                }
            foreach (var room in it.Rooms)
            {
                RoomLayout lay = null;
                for (int attempt = 0; attempt < 6; attempt++)
                {
                    try { lay = RoomGen.Generate(room, rng.Fork($"room{room.Id}{attempt}")); break; }
                    catch (RoomGenException e) { it.Notes.Add($"{room.Id} 第 {attempt} 次：{e.Message}"); }
                }
                if (lay == null) throw new RoomGenException($"{room.Id} 排不出來：{it.Notes[it.Notes.Count - 1]}");
                it.Layouts[room.Id] = lay;
            }
            return it;
        }
    }
}
