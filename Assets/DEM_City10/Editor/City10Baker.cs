// Diva Ex Machina - 10 m 積木城市：在編輯器裡生成一區、合併網格、加碰撞體、存成資產與預製物。
// 流程：高度圖 → CityGen.GenCity（只算這一區）→ 每棟 KitBuilder 擺放清單 → 合併成一個網格（每種材質一個子網格）。
// 積木資料、擺放清單都是 Blender 座標（Z 上）；只有合併網格這一步換成 Unity 座標：(x, y, z) → (x, z, y)，
// 這是鏡射，三角形頂點順序要反過來。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;

namespace DivaExMachina.City10
{
    public static partial class City10Baker
    {
        public const string Root = "Assets/DEM_City10";
        public const string MatDir = Root + "/Materials";
        public const string BakedDir = Root + "/Baked";
        public const string PropDir = Root + "/Props";              // 道具網格（實例化用，每種一份）

        // ---------------------------------------------------------------- 積木庫快取

        /// <summary>一個積木的平面著色版本：同一個平面上的三角形共用頂點，不同面各自一份（法線不同）。</summary>
        class FlatMesh
        {
            public Vector3[] P;      // Blender 座標
            public Vector3[] N;
            public int[][] Tris;     // 每個材質槽
            public string[] Slots;
        }

        static KitData cachedKit;
        static string cachedKitKey;
        static readonly Dictionary<string, FlatMesh> flat = new Dictionary<string, FlatMesh>();

        public static KitData LoadKit(TextAsset json)
        {
            string key = AssetDatabase.GetAssetPath(json) + "|" + json.text.Length + "|" + json.text.GetHashCode();
            if (cachedKit != null && cachedKitKey == key) return cachedKit;
            cachedKit = KitData.Parse(json.text);
            cachedKitKey = key;
            flat.Clear();
            propMeshes.Clear();
            return cachedKit;
        }

        static FlatMesh Flat(KitData kit, string name)
        {
            if (flat.TryGetValue(name, out var f)) return f;
            var km = kit.Meshes[name];
            var P = new List<Vector3>();
            var N = new List<Vector3>();
            var map = new Dictionary<(int, int, int, int), int>();
            var tris = new int[km.Tris.Count][];
            for (int s = 0; s < km.Tris.Count; s++)
            {
                var src = km.Tris[s];
                var dst = new List<int>(src.Length);
                for (int t = 0; t + 2 < src.Length; t += 3)
                {
                    Vector3 a = V(km.V, src[t]), b = V(km.V, src[t + 1]), c = V(km.V, src[t + 2]);
                    // 法線用 double 算：道具上很小的三角形（螺栓、鐵絲網）外積長度只有 1e-6～1e-5，
                    // Unity 的 Vector3.Normalize 小於 1e-5 會變成零向量 → 光照算出 NaN → Bloom 把它放大成一團白光（2026-11-17）
                    double ux = b.x - a.x, uy = b.y - a.y, uz = b.z - a.z, wx = c.x - a.x, wy = c.y - a.y, wz = c.z - a.z;
                    double nx = uy * wz - uz * wy, ny = uz * wx - ux * wz, nz = ux * wy - uy * wx;
                    double nl = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                    if (nl < 1e-12) continue;                            // 退化三角形
                    var n = new Vector3((float)(nx / nl), (float)(ny / nl), (float)(nz / nl));
                    var qn = (Mathf.RoundToInt(n.x * 1000), Mathf.RoundToInt(n.y * 1000), Mathf.RoundToInt(n.z * 1000));
                    for (int k = 0; k < 3; k++)
                    {
                        int vi = src[t + k];
                        var key = (vi, qn.Item1, qn.Item2, qn.Item3);
                        if (!map.TryGetValue(key, out int idx))
                        {
                            idx = P.Count;
                            map[key] = idx;
                            P.Add(V(km.V, vi));
                            N.Add(n);
                        }
                        dst.Add(idx);
                    }
                }
                tris[s] = dst.ToArray();
            }
            f = new FlatMesh { P = P.ToArray(), N = N.ToArray(), Tris = tris, Slots = km.Slots.ToArray() };
            flat[name] = f;
            return f;
        }

        static Vector3 V(float[] v, int i) { return new Vector3(v[i * 3], v[i * 3 + 1], v[i * 3 + 2]); }

        // ---------------------------------------------------------------- 材質

        /// <summary>地域材質（v2.21）：有地域設定檔、而且這個槽歸 DEM/Building 管，就用 Materials/&lt;地域&gt;/DEM_&lt;槽&gt;.mat，
        /// 顏色每次都從設定檔重新套（設定檔是唯一的顏色來源）。其他情況照舊。</summary>
        public static Material GetMaterial(KitData kit, string slot, City10Biome biome)
        {
            var sh = Shader.Find("DEM/Building");
            if (biome == null || sh == null || !biome.SlotColor(slot, out _)) return GetMaterial(kit, slot);
            string dir = $"{MatDir}/{biome.name}";
            string path = $"{dir}/DEM_{slot}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                Directory.CreateDirectory(dir);
                m = new Material(sh) { name = "DEM_" + slot, enableInstancing = true };
                if (kit != null && kit.Materials.TryGetValue(slot, out var c))
                {
                    m.SetFloat("_Smoothness", Mathf.Clamp01(1f - c.rough));
                    m.SetFloat("_Metallic", c.metal);
                }
                AssetDatabase.CreateAsset(m, path);
            }
            ApplyBiome(m, slot, biome);
            return m;
        }

        /// <summary>把地域設定檔的顏色、污漬、雜訊寫進一個 DEM/Building 材質。</summary>
        public static void ApplyBiome(Material m, string slot, City10Biome b)
        {
            if (m == null || b == null || !b.SlotColor(slot, out var col)) return;
            m.SetColor("_BaseColor", col);
            m.SetColor("_GrimeColor", b.grime);
            m.SetFloat("_GrimeHeight", b.grimeHeight);
            // 欄杆、門是 Deusmech 的識別色，污漬淡一點；鋼構、鋼纜在高處居多，照樣套
            m.SetFloat("_GrimeStrength", slot == "Rail" || slot == "Door" ? b.grimeStrength * 0.5f : b.grimeStrength);
            m.SetFloat("_NoiseScale", b.noiseScale);
            m.SetFloat("_NoiseStrength", b.noiseStrength);
            m.SetColor("_ShadeColor", b.shadeColor);
            m.SetFloat("_ShadeStep", b.shadeStep);
            m.SetFloat("_ShadeFeather", b.shadeFeather);
            m.SetFloat("_LitFalloff", b.litFalloff);
            m.SetFloat("_DirtAmount", b.dirtAmount);
            m.SetFloat("_DirtStrength", b.dirtStrength);
            m.SetFloat("_DirtScale", b.dirtScale);
            // 貼圖（表面貼圖表）：沒有就清掉，Shader 會用預設的灰色和平面法線（= 純色）
            var sf = b.surfaces != null ? b.surfaces.For(slot) : null;
            m.SetTexture("_DetailMap", sf?.detail);
            m.SetTexture("_NormalMap", sf?.normal);
            m.SetFloat("_TexScale", sf != null ? sf.scale : 4f);
            m.SetFloat("_DetailStrength", sf != null ? sf.detailStrength : 1f);
            m.SetFloat("_NormalStrength", sf != null ? sf.normalStrength : 1f);
            m.SetFloat("_HexCells", sf != null ? sf.hexCells : 1f);
            m.SetFloat("_HexRotation", sf != null ? sf.hexRotation : 0f);
            EditorUtility.SetDirty(m);
        }

        /// <summary>換了地域：把這個 City10Region 底下所有建築、地標的材質換成新地域的那一組（照材質名稱 DEM_&lt;槽&gt; 對應）。回傳換了幾個槽位。</summary>
        public static int ApplyBiomeToScene(City10Region r)
        {
            var kit = r.kitJson != null ? LoadKit(r.kitJson) : null;
            var cache = new Dictionary<string, Material>();
            int n = 0;
            foreach (var mr in r.GetComponentsInChildren<MeshRenderer>(true))
            {
                var ms = mr.sharedMaterials;
                bool changed = false;
                for (int i = 0; i < ms.Length; i++)
                {
                    if (ms[i] == null || !ms[i].name.StartsWith("DEM_")) continue;
                    string slot = ms[i].name.Substring(4);
                    if (!cache.TryGetValue(slot, out var nm)) cache[slot] = nm = GetMaterial(kit, slot, r.biome);
                    if (nm != null && nm != ms[i]) { ms[i] = nm; changed = true; n++; }
                }
                if (changed) { Undo.RecordObject(mr, "套用地域"); mr.sharedMaterials = ms; }
            }
            foreach (Transform c in r.transform)
                if (PrefabUtility.IsAnyPrefabInstanceRoot(c.gameObject))
                    PrefabUtility.ApplyPrefabInstance(c.gameObject, InteractionMode.UserAction);
            AssetDatabase.SaveAssets();
            return n;
        }

        public static Material GetMaterial(KitData kit, string slot)
        {
            string path = $"{MatDir}/DEM_{slot}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m != null) return m;
            Directory.CreateDirectory(MatDir);
            if (slot.StartsWith("Lamp") && Shader.Find("DEM/Lamp") != null)
            {
                // 燈（v2.20）：自發光，不受光照。建好以後在材質上調顏色、亮度、閃爍，重新生成不會覆蓋
                m = new Material(Shader.Find("DEM/Lamp")) { name = "DEM_" + slot };
                if (kit.Materials.TryGetValue(slot, out var lc)) m.SetColor("_Color", new Color(lc.r, lc.g, lc.b, 1f));
                m.SetFloat("_Intensity", slot == "LampRed" ? 8f : slot == "LampSearch" ? 6f : 4f);
                if (slot == "LampRed") m.SetFloat("_BlinkRate", 0.67f);          // 每分鐘 40 次（航空警示燈的常見頻率）
                m.enableInstancing = true;
                AssetDatabase.CreateAsset(m, path);
                return m;
            }
            Shader sh = GraphicsSettings.defaultRenderPipeline != null && GraphicsSettings.defaultRenderPipeline.defaultMaterial != null
                ? GraphicsSettings.defaultRenderPipeline.defaultMaterial.shader
                : Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            m = new Material(sh) { name = "DEM_" + slot };
            if (kit.Materials.TryGetValue(slot, out var c))
            {
                var col = new Color(c.r, c.g, c.b, 1f);
                if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", col);
                if (m.HasProperty("_Color")) m.SetColor("_Color", col);
                if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 1f - c.rough);
                if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", 1f - c.rough);
                if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", c.metal);
            }
            m.enableInstancing = true;
            AssetDatabase.CreateAsset(m, path);
            return m;
        }

        // ---------------------------------------------------------------- 合併網格

        public class MergeStats { public int Pieces, Verts, Tris, Props; }

        // ---------------------------------------------------------------- 道具實例化（2026-11-20）
        // PR- 道具不再合併進建築網格：每種道具一份網格資產（Unity 座標、原點在道具自己的 pivot），
        // 每一件存一個矩陣，由 City10PropInstances 用 GPU 實例化畫。

        static readonly Dictionary<string, (Mesh mesh, string[] slots)> propMeshes = new Dictionary<string, (Mesh, string[])>();

        /// <summary>一種道具的網格資產（第一次用到時建；積木資料換了會重建，資產路徑不變，引用不會斷）。</summary>
        static (Mesh mesh, string[] slots) PropMesh(KitData kit, string name)
        {
            if (propMeshes.TryGetValue(name, out var pm)) return pm;
            var fm = Flat(kit, name);
            var pos = new Vector3[fm.P.Length];
            var nrm = new Vector3[fm.P.Length];
            var uv = new Vector2[fm.P.Length];
            for (int i = 0; i < fm.P.Length; i++)
            {
                var v = fm.P[i]; var n = fm.N[i];
                pos[i] = new Vector3(v.x, v.z, v.y);                               // Blender → Unity
                nrm[i] = new Vector3(n.x, n.z, n.y);
                float ax = Mathf.Abs(nrm[i].x), ay = Mathf.Abs(nrm[i].y), az = Mathf.Abs(nrm[i].z);
                var pu = pos[i];
                uv[i] = ay >= ax && ay >= az ? new Vector2(pu.x, pu.z) * 0.1f : ax >= az ? new Vector2(pu.z, pu.y) * 0.1f : new Vector2(pu.x, pu.y) * 0.1f;
            }
            Directory.CreateDirectory(PropDir);
            string path = $"{PropDir}/{name}.asset";
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            bool fresh = mesh == null;
            if (fresh) mesh = new Mesh();
            mesh.Clear();
            mesh.name = name;
            if (pos.Length > 65535) mesh.indexFormat = IndexFormat.UInt32;
            mesh.vertices = pos;
            mesh.normals = nrm;
            mesh.uv = uv;
            mesh.subMeshCount = fm.Tris.Length;
            for (int s = 0; s < fm.Tris.Length; s++)
            {
                var t = fm.Tris[s];
                var tri = new int[t.Length - t.Length % 3];
                for (int k = 0; k + 2 < t.Length; k += 3) { tri[k] = t[k]; tri[k + 1] = t[k + 2]; tri[k + 2] = t[k + 1]; }   // 鏡射：頂點順序反過來
                mesh.SetTriangles(tri, s, false);
            }
            mesh.RecalculateBounds();
            if (fresh) AssetDatabase.CreateAsset(mesh, path);
            else EditorUtility.SetDirty(mesh);
            propMeshes[name] = pm = (mesh, fm.Slots);
            return pm;
        }

        /// <summary>道具一件的矩陣（Unity 座標，相對建築物件）：Blender 的 A·v + (t − 原點)，前後各換一次 y、z。</summary>
        static Matrix4x4 PropMatrix(Piece p, double ox, double oy)
        {
            var M = p.Matrix();
            int[] s = { 0, 2, 1 };
            double[] t = { M[3] - ox, M[7] - oy, M[11] };
            var m = Matrix4x4.identity;
            for (int r = 0; r < 3; r++)
            {
                for (int c = 0; c < 3; c++) m[r, c] = (float)M[s[r] * 4 + s[c]];
                m[r, 3] = (float)t[s[r]];
            }
            return m;
        }

        const float PropCell = 100f;                                             // 道具分組的格子（公尺）

        // 外殼切塊（2026-11-20）：一棟 1 km 的工廠合成一個網格的話，只要看得到一角整塊都要畫，遮擋剔除也剔不掉。
        // 水平每 200 m 一塊（對齊 1 km 工廠的街廓）；可進入的建築再每 40 m 一層（一層樓）。比這小的建築還是一塊。
        const double ChunkXY = 200, ChunkZ = 40;

        /// <summary>把一棟的擺放清單合併成一個網格。頂點相對於 (ox, oy)（Blender 座標），輸出 Unity 座標。</summary>
        public static Mesh Merge(KitData kit, KitBuilder b, double ox, double oy, out List<string> mats, MergeStats st)
        {
            var pos = new List<Vector3>();
            var nrm = new List<Vector3>();
            var uv = new List<Vector2>();
            var sub = new Dictionary<string, List<int>>();
            var order = new List<string>();
            foreach (var p in b.Pieces)
            {
                var fm = Flat(kit, p.Mesh);
                var M = p.Matrix();
                // 線性部分 A（3 × 3）與它的餘因子矩陣（= 逆轉置 × 行列式），法線用餘因子矩陣轉換
                double a00 = M[0], a01 = M[1], a02 = M[2], a10 = M[4], a11 = M[5], a12 = M[6], a20 = M[8], a21 = M[9], a22 = M[10];
                double c00 = a11 * a22 - a12 * a21, c01 = a12 * a20 - a10 * a22, c02 = a10 * a21 - a11 * a20;
                double c10 = a02 * a21 - a01 * a22, c11 = a00 * a22 - a02 * a20, c12 = a01 * a20 - a00 * a21;
                double c20 = a01 * a12 - a02 * a11, c21 = a02 * a10 - a00 * a12, c22 = a00 * a11 - a01 * a10;
                double tx = M[3] - ox, ty = M[7] - oy, tz = M[11];
                int baseIdx = pos.Count;
                // 閃爍的燈（BC-）：UV 放每棟一個的閃爍相位（DEM/Lamp 讀 UV0.x），同一棟的燈一起閃
                bool blink = p.Mesh.StartsWith("BC-");
                float phase = blink ? Mathf.Repeat(Mathf.Sin((float)(ox * 12.9898 + oy * 78.233)) * 43758.5453f, 1f) : 0f;
                for (int i = 0; i < fm.P.Length; i++)
                {
                    var v = fm.P[i];
                    double x = a00 * v.x + a01 * v.y + a02 * v.z + tx;
                    double y = a10 * v.x + a11 * v.y + a12 * v.z + ty;
                    double z = a20 * v.x + a21 * v.y + a22 * v.z + tz;
                    var n = fm.N[i];
                    double bx = c00 * n.x + c01 * n.y + c02 * n.z, by = c10 * n.x + c11 * n.y + c12 * n.z, bz = c20 * n.x + c21 * n.y + c22 * n.z;
                    double bl = Math.Sqrt(bx * bx + by * by + bz * bz);   // 一樣不用 Vector3.normalized（縮很小的積木會變零向量）
                    var nb = bl > 1e-30 ? new Vector3((float)(bx / bl), (float)(by / bl), (float)(bz / bl)) : n;
                    var pu = new Vector3((float)x, (float)z, (float)y);            // Blender → Unity
                    var nu = new Vector3(nb.x, nb.z, nb.y);
                    pos.Add(pu);
                    nrm.Add(nu);
                    float ax = Mathf.Abs(nu.x), ay = Mathf.Abs(nu.y), az = Mathf.Abs(nu.z);   // 盒狀投影 UV，1 單位 = 10 m
                    if (blink) { uv.Add(new Vector2(phase, 0f)); continue; }
                    uv.Add(ay >= ax && ay >= az ? new Vector2(pu.x, pu.z) * 0.1f : ax >= az ? new Vector2(pu.z, pu.y) * 0.1f : new Vector2(pu.x, pu.y) * 0.1f);
                }
                for (int s = 0; s < fm.Slots.Length; s++)
                {
                    string slot = fm.Slots[s];
                    string mat = p.Override != null && p.Override.TryGetValue(slot, out var to) ? to : slot;
                    if (!sub.TryGetValue(mat, out var lst)) { sub[mat] = lst = new List<int>(); order.Add(mat); }
                    var t = fm.Tris[s];
                    for (int k = 0; k + 2 < t.Length; k += 3)
                    {
                        lst.Add(baseIdx + t[k]);                                    // 鏡射：頂點順序反過來
                        lst.Add(baseIdx + t[k + 2]);
                        lst.Add(baseIdx + t[k + 1]);
                    }
                }
            }
            order.Sort(StringComparer.Ordinal);
            var mesh = new Mesh { name = b.Name };
            if (pos.Count > 65535) mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(pos);
            mesh.SetNormals(nrm);
            mesh.SetUVs(0, uv);
            mesh.subMeshCount = order.Count;
            int tris = 0;
            for (int i = 0; i < order.Count; i++)
            {
                mesh.SetTriangles(sub[order[i]], i, false);
                tris += sub[order[i]].Count / 3;
            }
            mesh.RecalculateBounds();
            mats = order;
            if (st != null) { st.Pieces += b.Pieces.Count; st.Verts += pos.Count; st.Tris += tris; }
            return mesh;
        }

        // ---------------------------------------------------------------- 碰撞體（建築局部座標，Blender 軸）

        class Col
        {
            public readonly List<(Vector3 c, Vector3 s)> Boxes = new List<(Vector3, Vector3)>();
            public readonly List<Mesh> Hulls = new List<Mesh>();
            public void Box(double x0, double y0, double z0, double x1, double y1, double z1)
            {
                if (x1 - x0 < 1e-3 || y1 - y0 < 1e-3 || z1 - z0 < 1e-3) return;
                Boxes.Add((new Vector3((float)((x0 + x1) / 2), (float)((z0 + z1) / 2), (float)((y0 + y1) / 2)),
                           new Vector3((float)(x1 - x0), (float)(z1 - z0), (float)(y1 - y0))));
            }
            /// <summary>凸多邊形（Blender XY，逆時針）從 z0 擠到 z1。</summary>
            public void Prism(IList<V2> poly, double z0, double z1, string name)
            {
                if (z1 - z0 < 1e-3) return;
                Loft(poly.Select(p => new V3(p.X, p.Y, z0)).ToList(), poly.Select(p => new V3(p.X, p.Y, z1)).ToList(), name);
            }
            /// <summary>凸體：底面一圈點、頂面一圈點（Blender 座標，點數相同、同樣順序）。</summary>
            public void Loft(IList<V3> lo, IList<V3> hi, string name)
            {
                var v = new List<Vector3>();
                foreach (var p in lo) v.Add(new Vector3((float)p.X, (float)p.Z, (float)p.Y));
                foreach (var p in hi) v.Add(new Vector3((float)p.X, (float)p.Z, (float)p.Y));
                var poly = lo;
                var m = new Mesh { name = name };
                m.SetVertices(v);
                var t = new List<int>();
                int n = poly.Count;
                for (int i = 1; i + 1 < n; i++) { t.Add(0); t.Add(i); t.Add(i + 1); t.Add(n); t.Add(n + i + 1); t.Add(n + i); }
                for (int i = 0; i < n; i++) { int j = (i + 1) % n; t.Add(i); t.Add(n + i); t.Add(j); t.Add(j); t.Add(n + i); t.Add(n + j); }
                m.SetTriangles(t, 0);
                m.RecalculateBounds();
                Hulls.Add(m);
            }
        }

        static List<V2> Poly(IList<OutlineEdge> edges) { return edges.Select(e => new V2(e.A.x, e.A.y)).ToList(); }

        static Col CollidersOf(CityBuilding bd)
        {
            var c = new Col();
            if (bd.Desc is Shell sh)
            {
                foreach (var m in sh.Masses)
                {
                    c.Box(m.Rect.A, m.Rect.B, 0, m.Rect.C, m.Rect.D, m.Top());
                    if (m.Roof.Kind == "flat" && m.Roof.Pent.HasValue)
                    {
                        var p = m.Roof.Pent.Value;
                        c.Box(p.A, p.B, m.Wall, p.C, p.D, m.Wall + 10);
                    }
                }
                foreach (var a in sh.Attach) c.Box(a.X - a.R, a.Y - a.R, 0, a.X + a.R, a.Y + a.R, a.H);
                foreach (var st in sh.Stairs)
                {
                    var r = MassUtil.StairRect(sh.GetMass(st.MassName), st);
                    c.Box(r.A, r.B, 0, r.C, r.D, st.Top);
                }
            }
            else if (bd.Desc is TowerSet ts)
            {
                int k = 0;
                foreach (var blk in ts.Blocks)
                    foreach (var t in blk.Tiers)
                    {
                        if (t.Cuts == I4.Zero) c.Box(t.Rect.A, t.Rect.B, t.Z0, t.Rect.C, t.Rect.D, t.Z1);
                        else c.Prism(Poly(Tower.Outline(t)), t.Z0, t.Z1, $"{ts.Name}_Col{k++}");
                    }
                foreach (var br in ts.Bridges)
                {
                    var ta = ts.Blocks[br.A].Tiers.First(t => t.Z0 <= br.Z && br.Z < t.Z1);
                    var tb = ts.Blocks[br.B].Tiers.First(t => t.Z0 <= br.Z && br.Z < t.Z1);
                    c.Box(ta.Rect.C, br.Y0, br.Z - KitBuilder.SLAB, tb.Rect.A, br.Y0 + br.Width, br.Z + 10.2);
                }
            }
            else if (bd.Desc is FrameTower ft)
            {
                int W = ft.W, cut = ft.Cut, Ht = ft.Decks[ft.Decks.Count - 1];
                var poly = cut != 0
                    ? new List<V2> { new V2(cut, 0), new V2(W - cut, 0), new V2(W, cut), new V2(W, W - cut), new V2(W - cut, W), new V2(cut, W), new V2(0, W - cut), new V2(0, cut) }
                    : null;
                int k = 0;
                void Slab(double z0, double z1)
                {
                    if (poly == null) c.Box(0, 0, z0, W, W, z1);
                    else c.Prism(poly, z0, z1, $"{ft.Name}_Col{k++}");
                }
                Slab(0, ft.Hb + KitBuilder.SLAB);
                foreach (int zd in ft.Decks) Slab(zd - KitBuilder.SLAB, zd);
                c.Box(ft.Core.A, ft.Core.B, ft.Hb, ft.Core.C, ft.Core.D, Ht);
                foreach (var (x0, y0, z0) in ft.Pods) c.Box(x0, y0, z0, x0 + 20, y0 + 20, z0 + 20);
                int s0 = Py.Div(W - 40, 2);
                foreach (var (side, zp) in ft.Pads)
                {
                    if (side == 0) c.Box(s0, -20, zp - KitBuilder.SLAB, s0 + 40, 0, zp);
                    else c.Box(-20, s0, zp - KitBuilder.SLAB, 0, s0 + 40, zp);
                }
                foreach (int y0 in ft.Shafts) c.Box(W + 10, y0, 0, W + 20, y0 + 10, Ht + 10);
                if (ft.Stair) c.Box(W, s0, 0, W + 20, s0 + 40, ft.Hb);
                foreach (var (cx, cy, h, _) in ft.Chimneys) c.Box(cx - 10, cy - 10, 0, cx + 10, cy + 10, h);
            }
            return c;
        }

        static float MaxZ(KitMesh m) { float z = float.MinValue; for (int i = 2; i < m.V.Length; i += 3) z = Mathf.Max(z, m.V[i]); return z; }

        // ---------------------------------------------------------------- 高度圖

        /// <summary>PNG 原始的寬高（Unity 匯入時可能把貼圖縮成 2 的次方，那個尺寸不能用）。</summary>
        public static Vector2Int PngSize(Texture2D tex)
        {
            string path = tex != null ? AssetDatabase.GetAssetPath(tex) : null;
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return Vector2Int.zero;
            using (var f = File.OpenRead(path))
            {
                var h = new byte[24];
                if (f.Read(h, 0, 24) < 24 || h[1] != 'P' || h[2] != 'N' || h[3] != 'G') return new Vector2Int(tex.width, tex.height);
                return new Vector2Int(h[16] << 24 | h[17] << 16 | h[18] << 8 | h[19], h[20] << 24 | h[21] << 16 | h[22] << 8 | h[23]);
            }
        }

        /// <summary>把高度圖整個範圍底下的 Unity Terrain 高度取樣出來（每格 10 m 取格子中心），給城市規劃圖避開地形高低差。
        /// 存成 float32 小端序，由南往北一列一列、每列由西往東；高度是相對於 City10Region 物件的 Y，沒有地形的格子是 NaN。</summary>
        public static string ExportTerrain(City10Region r)
        {
            var size = PngSize(r.heightMap);
            if (size.x <= 0) throw new Exception("讀不到高度圖的尺寸");
            var o = r.transform.position;
            var buf = new byte[size.x * size.y * 4];
            int miss = 0;
            for (int y = 0; y < size.y; y++)
                for (int x = 0; x < size.x; x++)
                {
                    var p = new Vector3(o.x + x * 10 + 5, 0, o.z + y * 10 + 5);
                    var t = TerrainAt(p);
                    float h = t != null ? City10GrassTool.BaseHeight(t, p.x, p.z) - o.y : float.NaN;
                    if (t == null) miss++;
                    Buffer.BlockCopy(BitConverter.GetBytes(h), 0, buf, (y * size.x + x) * 4, 4);
                }
            string dir = Root + "/Data";
            Directory.CreateDirectory(dir);
            string path = $"{dir}/{r.heightMap.name}_terrain_{size.x}x{size.y}.f32";
            File.WriteAllBytes(path, buf);
            Debug.Log($"[City10] 地形高度 {size.x} × {size.y} 格 → {path}" + (miss > 0 ? $"（{miss} 格底下沒有地形）" : ""));
            return path;
        }

        public static HeightMap ReadHeightMap(Texture2D tex)
        {
            string path = AssetDatabase.GetAssetPath(tex);
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            if (string.IsNullOrEmpty(path) || !t.LoadImage(File.ReadAllBytes(path)))
                throw new Exception("讀不到高度圖：" + path);
            var px = t.GetPixels32();
            var g = new HeightMap(t.width, t.height);
            for (int y = 0; y < t.height; y++)                                        // GetPixels32 由下往上，剛好 y 往北
                for (int x = 0; x < t.width; x++) g[x, y] = px[y * t.width + x].r;
            UnityEngine.Object.DestroyImmediate(t);
            return g;
        }

        // ---------------------------------------------------------------- 貼齊地形

        // 場景裡全部的地形，包含被 TerrainStreamer 關掉的（Terrain.activeTerrains 只有開著的，關掉的 Tile 上的建築會貼不到）。
        // 建築每棟要取樣很多點，所以快取；找不到時重新搜尋一次（新加的地形也找得到）。2026-12-02
        static Terrain[] allTerrains;

        public static Terrain TerrainAt(Vector3 p)
        {
            for (int pass = 0; pass < 2; pass++)
            {
                if (allTerrains == null || pass == 1)
                    allTerrains = UnityEngine.Object.FindObjectsByType<Terrain>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                foreach (var t in allTerrains)
                {
                    if (t == null || t.terrainData == null) continue;
                    var o = t.transform.position;
                    var s = t.terrainData.size;
                    if (p.x >= o.x && p.x <= o.x + s.x && p.z >= o.z && p.z <= o.z + s.z) return t;
                }
            }
            return null;
        }

        /// <summary>把 root 底下每棟建築（直接子物件）的地板貼到地形上：每 10 m 取一次佔地範圍內的地形高度。
        /// 只改 Y，不動 X、Z。回傳貼了幾棟（底下沒有地形的不動）。</summary>
        public static int SnapToTerrain(Transform root, City10Region.SnapMode mode, bool undo, float lift = 0f)
        {
            if (mode == City10Region.SnapMode.不貼地形) return 0;
            int n = 0;
            foreach (Transform b in root)
            {
                var mr = b.GetComponent<MeshRenderer>();
                Bounds bd;
                if (mr != null) bd = mr.bounds;
                else
                {
                    var rs = b.GetComponentsInChildren<MeshRenderer>();             // 可進入的建築：外殼、隔間、每間房各一個子物件
                    if (rs.Length == 0) continue;
                    bd = rs[0].bounds;
                    foreach (var x in rs) bd.Encapsulate(x.bounds);
                }
                float hi = float.MinValue, lo = float.MaxValue, sum = 0;
                int cnt = 0;
                for (float x = bd.min.x; x <= bd.max.x + 0.01f; x += Mathf.Min(10f, Mathf.Max(1f, bd.size.x)))
                    for (float z = bd.min.z; z <= bd.max.z + 0.01f; z += Mathf.Min(10f, Mathf.Max(1f, bd.size.z)))
                    {
                        var p = new Vector3(Mathf.Min(x, bd.max.x), 0, Mathf.Min(z, bd.max.z));
                        var t = TerrainAt(p);
                        if (t == null) continue;
                        float h = City10GrassTool.BaseHeight(t, p.x, p.z);        // 扣掉地面起伏（起伏更新後建築旁剛好是這個高度）
                        hi = Mathf.Max(hi, h); lo = Mathf.Min(lo, h); sum += h; cnt++;
                    }
                if (cnt == 0) continue;
                float y = mode == City10Region.SnapMode.最高點 ? hi : mode == City10Region.SnapMode.最低點 ? lo : sum / cnt;
                if (undo) Undo.RecordObject(b, "貼齊地形");
                var wp = b.position;
                b.position = new Vector3(wp.x, y + lift, wp.z);
                n++;
            }
            return n;
        }

        // ---------------------------------------------------------------- 生成一區

        public static string RegionName(City10Region r)
        {
            var g = r.Region;
            return $"R_{g.xMin}_{g.yMin}_{g.xMax}_{g.yMax}";
        }

        public static string RegionDir(City10Region r)
        {
            string map = r.heightMap != null ? r.heightMap.name : "random";
            return $"{BakedDir}/{map}_s{r.seed}/{RegionName(r)}";
        }

        public static Transform FindRegionRoot(City10Region r) { return r.transform.Find(RegionName(r)); }

        public static void Clear(City10Region r)
        {
            var old = FindRegionRoot(r);
            if (old != null) UnityEngine.Object.DestroyImmediate(old.gameObject);
            string dir = RegionDir(r);
            if (AssetDatabase.IsValidFolder(dir)) AssetDatabase.DeleteAsset(dir);
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }

        const StaticEditorFlags Flags = StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic
                                      | StaticEditorFlags.ReflectionProbeStatic | StaticEditorFlags.ContributeGI;

        /// <summary>把擺放清單合併成網格、存成資產、放進場景。</summary>
        class Emitter
        {
            public KitData Kit;
            public string Dir;
            public City10Biome Biome;
            public readonly MergeStats St = new MergeStats();
            readonly Dictionary<string, Material> mats = new Dictionary<string, Material>();
            public int NCol;
            public Material Mat(string s) { if (!mats.TryGetValue(s, out var m)) mats[s] = m = GetMaterial(Kit, s, Biome); return m; }

            /// <summary>asset：資產檔名（不含副檔名）；pos：放在 parent 底下的位置。meshCollider：用顯示網格當碰撞體（可進入的建築）。</summary>
            public GameObject Emit(string name, string asset, KitBuilder b, double ox, double oy, Col col, Transform parent, Vector3 pos, bool meshCollider = false)
            {
                if (b.Pieces.Count == 0) return null;
                // 外殼合併成網格；PR- 道具另外用 GPU 實例化畫（2026-11-20）。外殼網格本來就不含道具，可以直接當碰撞網格。
                var props = b.Pieces.Where(p => p.Mesh.StartsWith("PR-")).ToList();
                var shell = b;
                if (props.Count > 0)
                {
                    shell = new KitBuilder(b.Name, b.Ox, b.Oy, Kit);
                    shell.Pieces.AddRange(b.Pieces.Where(p => !p.Mesh.StartsWith("PR-")));
                }
                var go = new GameObject(name);
                go.transform.SetParent(parent, false);
                go.transform.localPosition = pos;
                var chunks = shell.Pieces.Count > 0 ? Chunks(shell, ox, oy, meshCollider) : null;
                if (chunks != null && chunks.Count == 1)
                {
                    var mesh = Merge(Kit, shell, ox, oy, out var ms, St);
                    AssetDatabase.CreateAsset(mesh, $"{Dir}/{asset}.asset");
                    go.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var mr = go.AddComponent<MeshRenderer>();
                    mr.sharedMaterials = ms.Select(Mat).ToArray();
                    if (col != null) AddColliders(go, col, mesh);
                    if (meshCollider) { go.AddComponent<MeshCollider>().sharedMesh = mesh; NCol++; }
                }
                else if (chunks != null)
                {
                    // 大建築切塊（2026-11-20）：每塊一個子物件，各自的顯示網格、碰撞網格，視錐剔除、遮擋剔除才能一塊一塊剔掉。
                    // 所有塊的網格存在同一個資產檔裡（第一塊是主資產）。
                    Mesh first = null;
                    foreach (var kv in chunks.OrderBy(k => k.Key))
                    {
                        var cb = new KitBuilder($"{b.Name}_{kv.Key}", b.Ox, b.Oy, Kit);
                        cb.Pieces.AddRange(kv.Value);
                        var mesh = Merge(Kit, cb, ox, oy, out var ms, St);
                        if (first == null) { first = mesh; AssetDatabase.CreateAsset(mesh, $"{Dir}/{asset}.asset"); }
                        else AssetDatabase.AddObjectToAsset(mesh, first);
                        var cgo = new GameObject(kv.Key);
                        cgo.transform.SetParent(go.transform, false);
                        cgo.AddComponent<MeshFilter>().sharedMesh = mesh;
                        cgo.AddComponent<MeshRenderer>().sharedMaterials = ms.Select(Mat).ToArray();
                        if (meshCollider) { cgo.AddComponent<MeshCollider>().sharedMesh = mesh; NCol++; }
                        GameObjectUtility.SetStaticEditorFlags(cgo, Flags);
                    }
                    if (col != null) AddColliders(go, col, first);
                }
                if (props.Count > 0) AddProps(go, props, ox, oy);
                GameObjectUtility.SetStaticEditorFlags(go, Flags);
                AddLampLights(Kit, b, ox, oy, go.transform);
                return go;
            }

            /// <summary>外殼切塊：照積木的位置（相對建築原點）分到 ChunkXY 的水平格子；可進入的建築（vertical）再照 ChunkZ 分層。
            /// 小建築只會有一塊，跟以前一樣。塊名 "c{x}_{y}_{z}"。</summary>
            static Dictionary<string, List<Piece>> Chunks(KitBuilder shell, double ox, double oy, bool vertical)
            {
                var d = new Dictionary<string, List<Piece>>();
                foreach (var p in shell.Pieces)
                {
                    int cx = (int)Math.Floor((p.Lx - ox) / ChunkXY), cy = (int)Math.Floor((p.Ly - oy) / ChunkXY);
                    int cz = vertical ? (int)Math.Floor((p.Lz + 0.01) / ChunkZ) : 0;
                    string k = $"c{cx}_{cy}_{cz}";
                    if (!d.TryGetValue(k, out var l)) d[k] = l = new List<Piece>();
                    l.Add(p);
                }
                return d;
            }

            /// <summary>道具：每種一份網格（同一種道具、同一組材質覆寫算一種），每 100 m 一格分組，掛 City10PropInstances。</summary>
            void AddProps(GameObject go, List<Piece> props, double ox, double oy)
            {
                var pi = go.AddComponent<City10PropInstances>();
                var typeIx = new Dictionary<string, int>();
                var cellIx = new Dictionary<(int, int), int>();
                var batchIx = new Dictionary<(int, int), City10PropInstances.Batch>();
                foreach (var p in props)
                {
                    var (mesh, slots) = PropMesh(Kit, p.Mesh);
                    var mats = slots.Select(sl => p.Override != null && p.Override.TryGetValue(sl, out var to) ? to : sl).ToArray();
                    string key = p.Mesh + "|" + string.Join(",", mats);
                    if (!typeIx.TryGetValue(key, out int ti))
                    {
                        ti = pi.types.Count;
                        typeIx[key] = ti;
                        pi.types.Add(new City10PropInstances.PropType { mesh = mesh, materials = mats.Select(Mat).ToArray() });
                    }
                    var m = PropMatrix(p, ox, oy);
                    var c = (Vector3)m.GetColumn(3);
                    var ck = (Mathf.FloorToInt(c.x / PropCell), Mathf.FloorToInt(c.z / PropCell));
                    var wb = TransformBoundsLocal(m, mesh.bounds);
                    if (!cellIx.TryGetValue(ck, out int ci))
                    {
                        ci = pi.cells.Count;
                        cellIx[ck] = ci;
                        pi.cells.Add(new City10PropInstances.Cell { bounds = wb });
                    }
                    else pi.cells[ci].bounds.Encapsulate(wb);
                    if (!batchIx.TryGetValue((ti, ci), out var bt))
                    {
                        bt = new City10PropInstances.Batch { type = ti, cell = ci };
                        batchIx[(ti, ci)] = bt;
                        pi.batches.Add(bt);
                    }
                    bt.local.Add(m);
                }
                St.Props += props.Count;
            }

            static Bounds TransformBoundsLocal(Matrix4x4 m, Bounds b)
            {
                var c = m.MultiplyPoint3x4(b.center);
                var e = b.extents;
                var ax = m.GetColumn(0) * e.x; var ay = m.GetColumn(1) * e.y; var az = m.GetColumn(2) * e.z;
                return new Bounds(c, 2f * new Vector3(Mathf.Abs(ax.x) + Mathf.Abs(ay.x) + Mathf.Abs(az.x),
                                                      Mathf.Abs(ax.y) + Mathf.Abs(ay.y) + Mathf.Abs(az.y),
                                                      Mathf.Abs(ax.z) + Mathf.Abs(ay.z) + Mathf.Abs(az.z)));
            }

            public void AddColliders(GameObject go, Col col, UnityEngine.Object owner)
            {
                foreach (var (c, s) in col.Boxes)
                {
                    var bc = go.AddComponent<BoxCollider>();
                    bc.center = c; bc.size = s;
                    NCol++;
                }
                foreach (var h in col.Hulls)
                {
                    AssetDatabase.AddObjectToAsset(h, owner);
                    var mc = go.AddComponent<MeshCollider>();
                    mc.sharedMesh = h;
                    mc.convex = true;
                    NCol++;
                }
            }
        }

        // ---------------------------------------------------------------- 燈的真光源（v2.21）

        /// <summary>在亮著的燈旁邊放 Spot Light（不開陰影）：兵器門（W-HD-，LampAmber 沒被 lamps_off 換掉）往門口地面打；
        /// 格構塔頂（LT-TOP）往 -Y 那一面的探照燈方向、斜 40° 往下打。光源放在燈面的中心，方向用積木的旋轉轉到世界。
        /// 亮度、顏色、開關由 City10Region.ApplyLampLights() 套用。回傳放了幾盞。</summary>
        static int AddLampLights(KitData kit, KitBuilder b, double ox, double oy, Transform parent)
        {
            int n = 0;
            foreach (var p in b.Pieces)
            {
                bool door = p.Mesh.StartsWith("W-HD-");
                bool search = p.Mesh == "LT-TOP";
                if (!door && !search) continue;
                string slot = door ? "LampAmber" : "LampSearch";
                if (p.Override != null && p.Override.ContainsKey(slot)) continue;      // 大廈的門：燈關著
                var fm = Flat(kit, p.Mesh);
                int si = Array.IndexOf(fm.Slots, slot);
                if (si < 0) continue;
                // 燈面的中心（積木本身的座標）；探照燈只取 -Y 那一面
                Vector3 c = Vector3.zero; int cnt = 0;
                foreach (int vi in fm.Tris[si].Distinct())
                {
                    var v = fm.P[vi];
                    if (search && v.y > 0) continue;
                    c += v; cnt++;
                }
                if (cnt == 0) continue;
                c /= cnt;
                // 方向（積木座標）：兵器門往下、稍微往外（外側是 -Y）；探照燈往 -Y、往下 40°
                Vector3 d = door ? new Vector3(0, -0.35f, -1f).normalized
                                 : new Vector3(0, -Mathf.Cos(40f * Mathf.Deg2Rad), -Mathf.Sin(40f * Mathf.Deg2Rad));
                var M = p.Matrix();
                double wx = M[0] * c.x + M[1] * c.y + M[2] * c.z + M[3] - ox;
                double wy = M[4] * c.x + M[5] * c.y + M[6] * c.z + M[7] - oy;
                double wz = M[8] * c.x + M[9] * c.y + M[10] * c.z + M[11];
                var dw = new Vector3((float)(M[0] * d.x + M[1] * d.y + M[2] * d.z),
                                     (float)(M[4] * d.x + M[5] * d.y + M[6] * d.z),
                                     (float)(M[8] * d.x + M[9] * d.y + M[10] * d.z)).normalized;
                var posU = new Vector3((float)wx, (float)wz, (float)wy);                // Blender → Unity
                var dirU = new Vector3(dw.x, dw.z, dw.y);
                // 燈到地面（這棟的地面 z = 0）的距離：沿著光的方向
                float h = Mathf.Max(2f, (float)wz);
                float dist = Mathf.Clamp(h / Mathf.Max(0.2f, -dw.z), 2f, 400f);

                var go = new GameObject(door ? "LampLight_Door" : "LampLight_Search");
                go.transform.SetParent(parent, false);
                go.transform.localPosition = posU;
                go.transform.localRotation = Quaternion.LookRotation(dirU, Mathf.Abs(dirU.y) > 0.99f ? Vector3.forward : Vector3.up);
                var l = go.AddComponent<Light>();
                l.type = LightType.Spot;
                l.shadows = LightShadows.None;
                l.lightmapBakeType = LightmapBakeType.Realtime;
                l.range = dist * 1.6f;
                l.spotAngle = door ? 110f : 32f;
                l.innerSpotAngle = door ? 60f : 18f;
                var ll = go.AddComponent<City10LampLight>();
                ll.kind = door ? City10LampLight.Kind.兵器門 : City10LampLight.Kind.探照燈;
                ll.distance = dist;
                n++;
            }
            return n;
        }

        public static string FactoryId(CityBuilding bd) { return $"F{bd.Ox}_{bd.Oy}"; }
        static string SafeName(string s) { return s.Replace('/', '_').Replace('.', '_'); }

        /// <summary>一棟建築。工廠先排內部（很快，0.5 秒 200 棟），把房間清單存進 City10Building；
        /// 在 City10Region.enterable 裡的工廠畫內部：外殼、隔間、每間沒上鎖的房各一個子物件，碰撞體用網格；
        /// 上鎖的房間整塊是實心方塊。其他建築照舊一棟一個網格、方塊碰撞體。</summary>
        static GameObject EmitBuilding(Emitter em, City10Region r, CityBuilding bd, Transform root, List<string> warn)
        {
            InteriorPlan plan = null;
            string fid = FactoryId(bd);
            if (bd.Kind == "factory" && bd.Desc is Shell)
            {
                try { plan = Interior.Plan((Shell)bd.Desc, fid, new Rng(r.seed).Fork(fid)); }
                catch (Exception e) { warn.Add($"{fid} 排不出內部：{e.Message}"); }
            }
            var ent = plan != null ? r.FindEnterable(fid) : null;
            GameObject go;
            if (ent == null)
            {
                go = em.Emit(bd.Name, bd.Name, DrawCity.DrawBuilding(em.Kit, bd), bd.Ox, bd.Oy, r.colliders ? CollidersOf(bd) : null,
                             root, new Vector3((float)bd.Ox, 0, (float)bd.Oy));
                if (go == null) return null;
            }
            else
            {
                go = new GameObject(bd.Name);
                go.transform.SetParent(root, false);
                go.transform.localPosition = new Vector3((float)bd.Ox, 0, (float)bd.Oy);
                GameObjectUtility.SetStaticEditorFlags(go, Flags);
                var locked = new HashSet<string>(ent.locked);
                foreach (var b in DrawInterior.Draw(em.Kit, (Shell)bd.Desc, plan, bd.Ox, bd.Oy, locked))
                {
                    b.Finish();
                    em.Emit(b.Name, $"{bd.Name}__{SafeName(b.Name)}", b, bd.Ox, bd.Oy, null, go.transform, Vector3.zero, r.colliders);
                }
                if (r.colliders)
                {
                    var col = new Col();
                    foreach (var room in plan.Rooms)
                        if (locked.Contains(room.Id))
                            col.Box(room.Rect.I0 * 10, room.Rect.J0 * 10, 0, room.Rect.I1 * 10, room.Rect.J1 * 10, room.H * 5);
                    if (col.Boxes.Count > 0) em.AddColliders(go, col, null);
                }
                foreach (var w in DrawRoom.WARN) warn.Add(w);
                DrawRoom.WARN.Clear();
            }
            var cb = go.AddComponent<City10Building>();
            cb.id = fid;
            cb.kind = bd.Kind;
            cb.interiorBaked = ent != null;
            if (plan != null)
            {
                foreach (var room in plan.Rooms) { cb.rooms.Add(room.Id); cb.roomKinds.Add(room.Kind); }
                foreach (var lay in plan.Layouts.Values)
                    foreach (var mz in lay.MezzList)
                        foreach (var o in mz.Offices) cb.offices.Add(o.id);
            }
            return go;
        }

        /// <summary>只重新生成一棟（改了可進入、上鎖之後用）。同一區的其他建築不動。</summary>
        public static void RegenerateBuilding(City10Building cb)
        {
            var r = cb.Region;
            if (r == null) throw new Exception("這棟建築不在 City10Region 底下");
            var root = cb.transform.parent;
            var parts = root.name.Split('_');
            if (parts.Length != 5 || parts[0] != "R") throw new Exception($"上層物件 {root.name} 不是生成的區（R_x0_y0_x1_y1）");
            var rg = new I4(int.Parse(parts[1]), int.Parse(parts[2]), int.Parse(parts[3]), int.Parse(parts[4]));
            var sw = Stopwatch.StartNew();
            var kit = LoadKit(r.kitJson);
            var grid = ReadHeightMap(r.heightMap);
            ClearLandmarkCells(grid, r);
            var city = CityGen.GenCity(grid, r.seed, "City", rg);
            var bd = city.Buildings.FirstOrDefault(x => x.Name == cb.name);
            if (bd == null) throw new Exception($"重新生成的城市裡找不到 {cb.name}（高度圖、種子或地標改過了？請整區重新生成）");
            string dir = $"{BakedDir}/{(r.heightMap != null ? r.heightMap.name : "random")}_s{r.seed}/{root.name}";
            EnsureFolder(dir);
            foreach (var f in Directory.GetFiles(dir, $"{bd.Name}*.asset"))
            {
                string fn = Path.GetFileNameWithoutExtension(f);
                if (fn == bd.Name || fn.StartsWith(bd.Name + "__")) AssetDatabase.DeleteAsset(f.Replace('\\', '/'));
            }
            // 區是預製物實例，實例裡的子物件不能刪：先解開，改完再存回同一個預製物
            bool wasPrefab = PrefabUtility.IsPartOfPrefabInstance(root.gameObject);
            if (wasPrefab)
            {
                var pr = PrefabUtility.GetOutermostPrefabInstanceRoot(root.gameObject);
                PrefabUtility.UnpackPrefabInstance(pr, PrefabUnpackMode.OutermostRoot, InteractionMode.AutomatedAction);
            }
            int idx = cb.transform.GetSiblingIndex();
            UnityEngine.Object.DestroyImmediate(cb.gameObject);
            var em = new Emitter { Kit = kit, Dir = dir, Biome = r.biome };
            var warn = new List<string>();
            GameObject go;
            try
            {
                AssetDatabase.StartAssetEditing();
                go = EmitBuilding(em, r, bd, root, warn);
            }
            finally { AssetDatabase.StopAssetEditing(); }
            AssetDatabase.SaveAssets();
            if (go != null)
            {
                go.transform.SetSiblingIndex(idx);
                var tmp = new GameObject("_snap");                                   // SnapToTerrain 只看直接子物件
                tmp.transform.SetParent(root, false);
                go.transform.SetParent(tmp.transform, true);
                SnapToTerrain(tmp.transform, r.snapToTerrain, false, r.snapLift);
                go.transform.SetParent(root, true);
                go.transform.SetSiblingIndex(idx);
                UnityEngine.Object.DestroyImmediate(tmp);
                Selection.activeGameObject = go;
            }
            r.ApplyLampLights();
            if (wasPrefab) PrefabUtility.SaveAsPrefabAssetAndConnect(root.gameObject, $"{dir}/{root.name}.prefab", InteractionMode.AutomatedAction);
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(root.gameObject.scene);
            Debug.Log($"[City10] 重新生成 {bd.Name}：積木 {em.St.Pieces:N0} 件 → 頂點 {em.St.Verts:N0}、三角面 {em.St.Tris:N0}；道具 {em.St.Props:N0} 件（實例化）；碰撞體 {em.NCol}；{sw.Elapsed.TotalSeconds:0.0} 秒");
            foreach (var w in warn) Debug.LogWarning("[City10] " + w);
        }

        public static void Generate(City10Region r)
        {
            if (r.kitJson == null) throw new Exception("還沒指定 DEM_Kit.json");
            if (r.heightMap == null) throw new Exception("還沒指定高度圖");
            var sw = Stopwatch.StartNew();
            var kit = LoadKit(r.kitJson);
            var grid = ReadHeightMap(r.heightMap);
            int cleared = ClearLandmarkCells(grid, r);
            var g = r.Region;
            var rg = new I4(Mathf.Clamp(g.xMin, 0, grid.Nx), Mathf.Clamp(g.yMin, 0, grid.Ny), Mathf.Clamp(g.xMax, 0, grid.Nx), Mathf.Clamp(g.yMax, 0, grid.Ny));
            if (rg.C <= rg.A || rg.D <= rg.B) throw new Exception($"範圍在高度圖（{grid.Nx} × {grid.Ny}）外面");
            var city = CityGen.GenCity(grid, r.seed, "City", rg);
            double tGen = sw.Elapsed.TotalSeconds;

            // 已經生成過的話，記住這一區根物件的位置、旋轉、縮放和排列順序，重新生成後放回原處（Jin 2026-11-18：手動擺過的位置不要被歸零）
            var oldRoot = FindRegionRoot(r);
            bool keep = oldRoot != null;
            Vector3 keepPos = keep ? oldRoot.localPosition : Vector3.zero;
            Quaternion keepRot = keep ? oldRoot.localRotation : Quaternion.identity;
            Vector3 keepScale = keep ? oldRoot.localScale : Vector3.one;
            int keepIdx = keep ? oldRoot.GetSiblingIndex() : -1;
            Clear(r);
            string dir = RegionDir(r);
            EnsureFolder(dir);
            var root = new GameObject(RegionName(r));
            root.transform.SetParent(r.transform, false);
            if (keep)
            {
                root.transform.localPosition = keepPos;
                root.transform.localRotation = keepRot;
                root.transform.localScale = keepScale;
                root.transform.SetSiblingIndex(keepIdx);
            }
            else root.transform.localPosition = new Vector3(0, r.groundY, 0);
            var em = new Emitter { Kit = kit, Dir = dir, Biome = r.biome };
            var st = em.St;
            var warn = new List<string>();
            int nEnt = 0;
            void Emit(string name, KitBuilder b, double ox, double oy, Col col)
            {
                em.Emit(name, name, b, ox, oy, col, root.transform, new Vector3((float)ox, 0, (float)oy));
            }

            try
            {
                AssetDatabase.StartAssetEditing();
                int i = 0;
                foreach (var bd in city.Buildings)
                {
                    if (EditorUtility.DisplayCancelableProgressBar("DEM City10", $"{bd.Name}（{i + 1} / {city.Buildings.Count}）", (float)i / Math.Max(1, city.Buildings.Count)))
                        throw new OperationCanceledException();
                    var go = EmitBuilding(em, r, bd, root.transform, warn);
                    if (go != null && go.GetComponent<City10Building>().interiorBaked) nEnt++;
                    i++;
                }
                float tb = kit.Has("TB-10") ? MaxZ(kit.Meshes["TB-10"]) : 5f;
                for (int k = 0; k < city.Links.Count; k++)                     // 管線橋、格構塔各自一個物件，才能各自貼地形、跟著區域載入
                {
                    var (x0, y0, x1, y1, z) = city.Links[k];
                    Col c = null;
                    if (r.colliders) { c = new Col(); c.Box(0, 0, z, x1 - x0, y1 - y0, z + tb); }
                    Emit($"Link_{x0}_{y0}", DrawCity.DrawLink(kit, city, k), x0, y0, c);
                }
                for (int k = 0; k < city.Masts.Count; k++)
                {
                    var (cx, cy, h) = city.Masts[k];
                    Col c = null;
                    if (r.colliders) { c = new Col(); c.Box(-1.5, -1.5, 0, 1.5, 1.5, h); }
                    Emit($"Mast_{cx}_{cy}", DrawCity.DrawMast(kit, city, k), cx, cy, c);
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
                EditorUtility.ClearProgressBar();
            }
            AssetDatabase.SaveAssets();
            int snapped = SnapToTerrain(root.transform, r.snapToTerrain, false, r.snapLift);
            string prefabPath = $"{dir}/{RegionName(r)}.prefab";
            r.ApplyLampLights();
            PrefabUtility.SaveAsPrefabAssetAndConnect(root, prefabPath, InteractionMode.AutomatedAction);
            double tAll = sw.Elapsed.TotalSeconds;

            long bytes = 0;
            foreach (var f in Directory.GetFiles(dir)) if (!f.EndsWith(".meta")) bytes += new FileInfo(f).Length;
            var kinds = string.Join("、", city.Buildings.GroupBy(b => b.Kind).Select(x => $"{x.Key} {x.Count()}"));
            float km2 = (rg.C - rg.A) * (rg.D - rg.B) / 10000f;
            Debug.Log($"[City10] {RegionName(r)}（{km2:0.##} km²）：建築 {city.Buildings.Count} 棟（{kinds}），管線橋 {city.Links.Count}，格構塔 {city.Masts.Count}；" +
                      $"可進入 {nEnt} 棟；積木 {st.Pieces:N0} 件 → 頂點 {st.Verts:N0}、三角面 {st.Tris:N0}；道具 {st.Props:N0} 件（實例化）；碰撞體 {em.NCol}；" +
                      $"資產 {bytes / 1048576.0:0.0} MB；貼齊地形 {snapped} 棟；地標空出 {cleared} 格；生成描述 {tGen:0.00} 秒，全部 {tAll:0.0} 秒 → {dir}");
            foreach (var w in city.Warnings) Debug.LogWarning("[City10] " + w);
            foreach (var w in warn) Debug.LogWarning("[City10] " + w);
        }

        // ---------------------------------------------------------------- 地標

        /// <summary>把每個地標佔地（加四周空出的格子）在高度圖上設成空地，城市生成就會避開。回傳設了幾格。
        /// 每一區生成都會套同一份地標清單，所以分區生成的結果還是一致。</summary>
        public static int ClearLandmarkCells(HeightMap grid, City10Region r)
        {
            int n = 0;
            foreach (var lm in r.landmarks)
            {
                int s = City10Region.LandmarkCells(lm.kind), m = Mathf.Max(0, lm.margin);
                for (int y = lm.cell.y - m; y < lm.cell.y + s + m; y++)
                    for (int x = lm.cell.x - m; x < lm.cell.x + s + m; x++)
                    {
                        if (x < 0 || y < 0 || x >= grid.Nx || y >= grid.Ny) continue;
                        if (grid[x, y] != 0) n++;
                        grid[x, y] = 0;
                    }
            }
            return n;
        }

        static string LandmarkId(City10Region.LandmarkKind k) { return "Elevator"; }

        public static string LandmarkName(City10Region.Landmark lm) { return $"LM_{LandmarkId(lm.kind)}_{lm.cell.x}_{lm.cell.y}"; }

        public static string LandmarkDir(City10Region r, City10Region.Landmark lm)
        {
            string map = r.heightMap != null ? r.heightMap.name : "random";
            return $"{BakedDir}/{map}_s{r.seed}/Landmarks/{LandmarkName(lm)}";
        }

        public static Transform FindLandmarkRoot(City10Region r, City10Region.Landmark lm) { return r.transform.Find(LandmarkName(lm)); }

        public static void ClearLandmark(City10Region r, City10Region.Landmark lm)
        {
            var old = FindLandmarkRoot(r, lm);
            if (old != null) UnityEngine.Object.DestroyImmediate(old.gameObject);
            string dir = LandmarkDir(r, lm);
            if (AssetDatabase.IsValidFolder(dir)) AssetDatabase.DeleteAsset(dir);
        }

        /// <summary>地標整座一起貼地形（不能每一段各貼各的）：取佔地範圍內每 10 m 的地形高度。</summary>
        public static bool SnapLandmark(Transform root, City10Region.Landmark lm, City10Region.SnapMode mode, bool undo, float lift = 0f)
        {
            if (mode == City10Region.SnapMode.不貼地形) return false;
            float size = City10Region.LandmarkCells(lm.kind) * 10f;
            var o = root.position;
            float hi = float.MinValue, lo = float.MaxValue, sum = 0;
            int cnt = 0;
            for (float x = 0; x <= size + 0.01f; x += 10f)
                for (float z = 0; z <= size + 0.01f; z += 10f)
                {
                    var p = new Vector3(o.x + x, 0, o.z + z);
                    var t = TerrainAt(p);
                    if (t == null) continue;
                    float h = City10GrassTool.BaseHeight(t, p.x, p.z);
                    hi = Mathf.Max(hi, h); lo = Mathf.Min(lo, h); sum += h; cnt++;
                }
            if (cnt == 0) return false;
            float y = mode == City10Region.SnapMode.最高點 ? hi : mode == City10Region.SnapMode.最低點 ? lo : sum / cnt;
            if (undo) Undo.RecordObject(root, "貼齊地形");
            root.position = new Vector3(o.x, y + lift, o.z);
            return true;
        }

        /// <summary>生成一座地標：整座一份擺放清單，依高度切成幾段各自合併成網格（太高的一個網格不好剔除），碰撞體另外一個子物件。</summary>
        public static void GenerateLandmark(City10Region r, City10Region.Landmark lm)
        {
            if (r.kitJson == null) throw new Exception("還沒指定 DEM_Kit.json");
            var sw = Stopwatch.StartNew();
            var kit = LoadKit(r.kitJson);
            string name = LandmarkName(lm);
            var b = DrawLandmark.DrawElevator(kit, 0, 0, name);
            b.Finish();
            b.CloseDoors();                                                 // 地標不能進去：門一律關起來（Jin 2026-11-16）

            ClearLandmark(r, lm);
            string dir = LandmarkDir(r, lm);
            EnsureFolder(dir);
            var root = new GameObject(name);
            root.transform.SetParent(r.transform, false);
            root.transform.localPosition = new Vector3(lm.cell.x * 10f, r.groundY, lm.cell.y * 10f);
            var st = new MergeStats();
            var matCache = new Dictionary<string, Material>();
            Material Mat(string s) { if (!matCache.TryGetValue(s, out var m)) matCache[s] = m = GetMaterial(kit, s, r.biome); return m; }
            var parts = new (string name, double z0, double z1)[]
            {
                ("Base", double.MinValue, 300), ("Legs", 300, DrawLandmark.ZJ), ("Upper", DrawLandmark.ZJ, 1000), ("Tether", 1000, double.MaxValue),
            };
            int nCol = 0;
            try
            {
                AssetDatabase.StartAssetEditing();
                foreach (var (pn, z0, z1) in parts)
                {
                    var pb = new KitBuilder($"{name}_{pn}", 0, 0, kit);
                    pb.Pieces.AddRange(b.Pieces.Where(p => p.Lz >= z0 && p.Lz < z1));
                    if (pb.Pieces.Count == 0) continue;
                    var mesh = Merge(kit, pb, 0, 0, out var mats, st);
                    AssetDatabase.CreateAsset(mesh, $"{dir}/{pn}.asset");
                    var go = new GameObject(pn);
                    go.transform.SetParent(root.transform, false);
                    go.AddComponent<MeshFilter>().sharedMesh = mesh;
                    go.AddComponent<MeshRenderer>().sharedMaterials = mats.Select(Mat).ToArray();
                    GameObjectUtility.SetStaticEditorFlags(go, Flags);
                }
                if (r.colliders)
                {
                    var boxes = new List<(V3 mn, V3 mx)>();
                    var hulls = new List<(List<V3> lo, List<V3> hi)>();
                    DrawLandmark.ElevatorColliders(boxes, hulls);
                    var c = new Col();
                    foreach (var (mn, mx) in boxes) c.Box(mn.X, mn.Y, mn.Z, mx.X, mx.Y, mx.Z);
                    for (int i = 0; i < hulls.Count; i++) c.Loft(hulls[i].lo, hulls[i].hi, $"{name}_Col{i}");
                    var go = new GameObject("Colliders");
                    go.transform.SetParent(root.transform, false);
                    foreach (var (cc, s) in c.Boxes)
                    {
                        var bc = go.AddComponent<BoxCollider>();
                        bc.center = cc; bc.size = s;
                        nCol++;
                    }
                    Mesh host = null;
                    foreach (var h in c.Hulls)
                    {
                        if (host == null) { AssetDatabase.CreateAsset(h, $"{dir}/Colliders.asset"); host = h; }
                        else AssetDatabase.AddObjectToAsset(h, host);
                        var mc = go.AddComponent<MeshCollider>();
                        mc.sharedMesh = h;
                        mc.convex = true;
                        nCol++;
                    }
                    GameObjectUtility.SetStaticEditorFlags(go, Flags);
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }
            AssetDatabase.SaveAssets();
            bool snapped = SnapLandmark(root.transform, lm, r.snapToTerrain, false, r.snapLift);
            PrefabUtility.SaveAsPrefabAssetAndConnect(root, $"{dir}/{name}.prefab", InteractionMode.AutomatedAction);
            long bytes = 0;
            foreach (var f in Directory.GetFiles(dir)) if (!f.EndsWith(".meta")) bytes += new FileInfo(f).Length;
            Debug.Log($"[City10] 地標 {name}：積木 {st.Pieces:N0} 件 → 頂點 {st.Verts:N0}、三角面 {st.Tris:N0}；碰撞體 {nCol}；" +
                      $"資產 {bytes / 1048576.0:0.0} MB；" + (snapped ? $"貼齊地形 Y = {root.transform.position.y:0.#}；" : "") +
                      $"{sw.Elapsed.TotalSeconds:0.0} 秒 → {dir}");
        }
    }
}
