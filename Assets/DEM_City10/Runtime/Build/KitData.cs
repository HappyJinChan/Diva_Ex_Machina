// Diva Ex Machina - 積木庫資料（讀 DEM_ExportKit.py 匯出的 DEM_Kit.json）
// 座標是 Blender 的（Z 上）。這一層不用 UnityEngine；Unity 那邊的匯入工具也用這個類別讀檔。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace DivaExMachina.City10
{
    public class KitMesh
    {
        public string Name;
        public string Category;
        public float[] V;                                   // x0, y0, z0, x1, ...
        public List<string> Slots = new List<string>();     // 材質槽名稱（照匯出順序）
        public List<int[]> Tris = new List<int[]>();        // 每個槽的三角形頂點索引
        public double[] Size;                               // 道具標稱尺寸（v2.19 起匯出）
        public double[] BMin, BMax;                         // 包圍盒
    }

    public class KitData : IKit
    {
        public string Version;
        public readonly Dictionary<string, KitMesh> Meshes = new Dictionary<string, KitMesh>();
        public readonly Dictionary<string, (float r, float g, float b, float rough, float metal)> Materials =
            new Dictionary<string, (float, float, float, float, float)>();

        public bool Has(string mesh) { return Meshes.ContainsKey(mesh); }
        public IList<string> Slots(string mesh) { return Meshes[mesh].Slots; }
        public IList<float> Verts(string mesh) { return Meshes[mesh].V; }
        public double[] Size(string mesh)
        {
            var s = Meshes[mesh].Size;
            if (s == null) throw new InvalidOperationException($"{mesh} 沒有標稱尺寸（DEM_Kit.json 要用 v2.19 以後、帶 --props 匯出）");
            return s;
        }
        public (double[] mn, double[] mx) Bounds(string mesh) { var m = Meshes[mesh]; return (m.BMin, m.BMax); }

        public static KitData Parse(string json)
        {
            var root = (Dictionary<string, object>)MiniJson.Parse(json);
            var kit = new KitData { Version = root.TryGetValue("version", out var ver) ? (string)ver : "" };
            foreach (var kv in (Dictionary<string, object>)root["materials"])
            {
                var d = (Dictionary<string, object>)kv.Value;
                var c = (List<object>)d["color"];
                kit.Materials[kv.Key] = ((float)(double)c[0], (float)(double)c[1], (float)(double)c[2], (float)(double)d["rough"], (float)(double)d["metal"]);
            }
            foreach (var kv in (Dictionary<string, object>)root["meshes"])
            {
                var d = (Dictionary<string, object>)kv.Value;
                var v = (List<object>)d["v"];
                var m = new KitMesh { Name = kv.Key, Category = d.TryGetValue("cat", out var cat) ? (string)cat : "", V = new float[v.Count] };
                for (int i = 0; i < v.Count; i++) m.V[i] = (float)(double)v[i];
                if (d.TryGetValue("size", out var sz) && sz is List<object> szl) m.Size = szl.Select(x => (double)x).ToArray();
                if (d.TryGetValue("bmin", out var bn) && bn is List<object> bnl) m.BMin = bnl.Select(x => (double)x).ToArray();
                if (d.TryGetValue("bmax", out var bx) && bx is List<object> bxl) m.BMax = bxl.Select(x => (double)x).ToArray();
                foreach (var s in (Dictionary<string, object>)d["sub"])
                {
                    var ix = (List<object>)s.Value;
                    var tri = new int[ix.Count];
                    for (int i = 0; i < ix.Count; i++) tri[i] = (int)(double)ix[i];
                    m.Slots.Add(s.Key);
                    m.Tris.Add(tri);
                }
                kit.Meshes[kv.Key] = m;
            }
            return kit;
        }
    }

    /// <summary>很小的 JSON 讀取器：物件 → Dictionary（保留順序）、陣列 → List、數字 → double。</summary>
    public static class MiniJson
    {
        public static object Parse(string s)
        {
            int i = 0;
            var v = Value(s, ref i);
            return v;
        }

        static void Ws(string s, ref int i) { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }

        static object Value(string s, ref int i)
        {
            Ws(s, ref i);
            char c = s[i];
            if (c == '{')
            {
                i++;
                var d = new Dictionary<string, object>();
                Ws(s, ref i);
                if (s[i] == '}') { i++; return d; }
                while (true)
                {
                    Ws(s, ref i);
                    string k = Str(s, ref i);
                    Ws(s, ref i);
                    i++;                                    // :
                    d[k] = Value(s, ref i);
                    Ws(s, ref i);
                    if (s[i] == ',') { i++; continue; }
                    i++;                                    // }
                    return d;
                }
            }
            if (c == '[')
            {
                i++;
                var l = new List<object>();
                Ws(s, ref i);
                if (s[i] == ']') { i++; return l; }
                while (true)
                {
                    l.Add(Value(s, ref i));
                    Ws(s, ref i);
                    if (s[i] == ',') { i++; continue; }
                    i++;
                    return l;
                }
            }
            if (c == '"') return Str(s, ref i);
            if (s.Length - i >= 4 && string.CompareOrdinal(s, i, "true", 0, 4) == 0) { i += 4; return true; }
            if (s.Length - i >= 5 && string.CompareOrdinal(s, i, "false", 0, 5) == 0) { i += 5; return false; }
            if (s.Length - i >= 4 && string.CompareOrdinal(s, i, "null", 0, 4) == 0) { i += 4; return null; }
            int j = i;
            while (j < s.Length && "+-0123456789.eE".IndexOf(s[j]) >= 0) j++;
            double num = double.Parse(s.Substring(i, j - i), NumberStyles.Float, CultureInfo.InvariantCulture);
            i = j;
            return num;
        }

        static string Str(string s, ref int i)
        {
            i++;                                            // "
            var sb = new StringBuilder();
            while (s[i] != '"')
            {
                char c = s[i++];
                if (c != '\\') { sb.Append(c); continue; }
                char e = s[i++];
                switch (e)
                {
                    case 'n': sb.Append('\n'); break;
                    case 't': sb.Append('\t'); break;
                    case 'r': sb.Append('\r'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'u': sb.Append((char)Convert.ToInt32(s.Substring(i, 4), 16)); i += 4; break;
                    default: sb.Append(e); break;
                }
            }
            i++;
            return sb.ToString();
        }
    }
}
