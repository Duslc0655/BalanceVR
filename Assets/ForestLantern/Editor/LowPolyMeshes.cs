using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace ForestLantern.EditorTools
{
    /// <summary>
    /// 低多邊形、平面著色的程序網格（存成 .asset，場景才存得住）。
    /// 統一的平面著色讓整個場景像繪本，比較治癒，也對 Quest 的效能友善。
    /// </summary>
    public static class LowPolyMeshes
    {
        public const string Dir = "Assets/ForestLantern/Generated/Meshes";
        static readonly Dictionary<string, Mesh> cache = new Dictionary<string, Mesh>();

        public static void ClearCache() => cache.Clear();

        /// <summary>截頭錐（rTop = 0 就是圓錐）：底在 y = 0，頂在 y = height。</summary>
        public static Mesh Frustum(int seg, float rBottom, float rTop, float height)
        {
            string key = $"Frustum_{seg}_{rBottom:F3}_{rTop:F3}_{height:F3}";
            if (cache.TryGetValue(key, out var m)) return m;
            var tris = new List<Vector3>();
            for (int i = 0; i < seg; i++)
            {
                float a0 = i * Mathf.PI * 2f / seg, a1 = (i + 1) * Mathf.PI * 2f / seg;
                Vector3 b0 = new Vector3(Mathf.Cos(a0) * rBottom, 0f, Mathf.Sin(a0) * rBottom);
                Vector3 b1 = new Vector3(Mathf.Cos(a1) * rBottom, 0f, Mathf.Sin(a1) * rBottom);
                Vector3 t0 = new Vector3(Mathf.Cos(a0) * rTop, height, Mathf.Sin(a0) * rTop);
                Vector3 t1 = new Vector3(Mathf.Cos(a1) * rTop, height, Mathf.Sin(a1) * rTop);
                // 側面（逆時針看外面 → Unity 順時針為正面）
                tris.Add(b0); tris.Add(t0); tris.Add(b1);
                if (rTop > 0f) { tris.Add(b1); tris.Add(t0); tris.Add(t1); }
                // 底
                tris.Add(Vector3.zero); tris.Add(b0); tris.Add(b1);
                // 頂
                if (rTop > 0f) { tris.Add(new Vector3(0f, height, 0f)); tris.Add(t1); tris.Add(t0); }
            }
            return Save(key, tris);
        }

        /// <summary>低面數球（經緯分割），半徑 0.5，跟 Unity 內建 Sphere 同大小。</summary>
        public static Mesh Blob(int lon = 8, int lat = 5)
        {
            string key = $"Blob_{lon}_{lat}";
            if (cache.TryGetValue(key, out var m)) return m;
            var tris = new List<Vector3>();
            for (int y = 0; y < lat; y++)
            {
                float v0 = Mathf.PI * y / lat, v1 = Mathf.PI * (y + 1) / lat;
                for (int x = 0; x < lon; x++)
                {
                    float u0 = Mathf.PI * 2f * x / lon, u1 = Mathf.PI * 2f * (x + 1) / lon;
                    Vector3 p00 = S(u0, v0), p10 = S(u1, v0), p01 = S(u0, v1), p11 = S(u1, v1);
                    if (y > 0) { tris.Add(p00); tris.Add(p10); tris.Add(p01); }
                    if (y < lat - 1) { tris.Add(p10); tris.Add(p11); tris.Add(p01); }
                }
            }
            return Save(key, tris);

            Vector3 S(float u, float v) => new Vector3(Mathf.Sin(v) * Mathf.Cos(u), Mathf.Cos(v), Mathf.Sin(v) * Mathf.Sin(u)) * 0.5f;
        }

        /// <summary>兩端上翹的橫樑（鳥居的笠木）。沿 X 軸，中心在原點。</summary>
        public static Mesh BentBeam(float length, float height, float depth, float lift, int seg = 12)
        {
            string key = $"Beam_{length:F2}_{height:F2}_{depth:F2}_{lift:F2}";
            if (cache.TryGetValue(key, out var m)) return m;
            var tris = new List<Vector3>();
            float hd = depth * 0.5f;
            Vector3 P(int i, float dy, float dz)
            {
                float t = (float)i / seg * 2f - 1f;    // -1 ~ 1
                float x = t * length * 0.5f;
                float y = lift * t * t * t * t + dy;   // 只有兩端翹起
                return new Vector3(x, y, dz);
            }
            for (int i = 0; i < seg; i++)
            {
                // 上、下、前、後
                Quad(tris, P(i, height, -hd), P(i, height, hd), P(i + 1, height, hd), P(i + 1, height, -hd));
                Quad(tris, P(i, 0f, hd), P(i, 0f, -hd), P(i + 1, 0f, -hd), P(i + 1, 0f, hd));
                Quad(tris, P(i, 0f, -hd), P(i, height, -hd), P(i + 1, height, -hd), P(i + 1, 0f, -hd));
                Quad(tris, P(i + 1, 0f, hd), P(i + 1, height, hd), P(i, height, hd), P(i, 0f, hd));
            }
            Quad(tris, P(0, 0f, hd), P(0, height, hd), P(0, height, -hd), P(0, 0f, -hd));
            Quad(tris, P(seg, 0f, -hd), P(seg, height, -hd), P(seg, height, hd), P(seg, 0f, hd));
            return Save(key, tris);
        }

        /// <summary>五瓣小花（評分用），XY 平面，面向 -Z。</summary>
        public static Mesh Flower()
        {
            const string key = "Flower";
            if (cache.TryGetValue(key, out var m)) return m;
            var tris = new List<Vector3>();
            for (int p = 0; p < 5; p++)
            {
                float a = p * Mathf.PI * 2f / 5f + Mathf.PI * 0.5f;
                Vector3 dir = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
                Vector3 side = new Vector3(-dir.y, dir.x, 0f);
                Vector3 c = Vector3.zero, tip = dir * 0.5f, l = dir * 0.28f + side * 0.17f, r = dir * 0.28f - side * 0.17f;
                Vector3 nl = dir * 0.45f + side * 0.1f, nr = dir * 0.45f - side * 0.1f;
                tris.Add(c); tris.Add(l); tris.Add(r);
                tris.Add(l); tris.Add(nl); tris.Add(r);
                tris.Add(nl); tris.Add(tip); tris.Add(r);
                tris.Add(tip); tris.Add(nr); tris.Add(r);
                tris.Add(nl); tris.Add(nr); tris.Add(r);   // 補洞（雙面都畫）
            }
            int n = tris.Count;
            for (int i = 0; i < n; i += 3) { tris.Add(tris[i]); tris.Add(tris[i + 2]); tris.Add(tris[i + 1]); }
            return Save(key, tris);
        }

        static Vector3Int Key(Vector3 p) => new Vector3Int(Mathf.RoundToInt(p.x * 10000f), Mathf.RoundToInt(p.y * 10000f), Mathf.RoundToInt(p.z * 10000f));

        /// <summary>邊長 1 的方塊，中心在原點（取代 Unity 內建 Cube，才有描邊用的平滑法線）。</summary>
        public static Mesh Box()
        {
            const string key = "Box";
            if (cache.TryGetValue(key, out var m)) return m;
            var t = new List<Vector3>();
            Vector3 P(float x, float y, float z) => new Vector3(x, y, z) * 0.5f;
            Quad(t, P(-1, 1, -1), P(-1, 1, 1), P(1, 1, 1), P(1, 1, -1));     // 上
            Quad(t, P(-1, -1, 1), P(-1, -1, -1), P(1, -1, -1), P(1, -1, 1)); // 下
            Quad(t, P(-1, -1, -1), P(-1, 1, -1), P(1, 1, -1), P(1, -1, -1)); // 前 -Z
            Quad(t, P(1, -1, 1), P(1, 1, 1), P(-1, 1, 1), P(-1, -1, 1));     // 後 +Z
            Quad(t, P(-1, -1, 1), P(-1, 1, 1), P(-1, 1, -1), P(-1, -1, -1)); // 左
            Quad(t, P(1, -1, -1), P(1, 1, -1), P(1, 1, 1), P(1, -1, 1));     // 右
            return Save(key, t);
        }

        /// <summary>
        /// 沿著一條路徑擠出的帶狀方塊（參道碎石、石緣）。left/right 是兩側的底邊點（y 取 0），
        /// 往上長 thickness 高，含兩側立面和頭尾封口。
        /// </summary>
        public static Mesh Ribbon(string key, IList<Vector3> left, IList<Vector3> right, float bottom, float thickness)
        {
            var t = new List<Vector3>();
            Vector3 up = Vector3.up * thickness;
            Vector3 B(Vector3 v) => new Vector3(v.x, bottom, v.z);
            int n = Mathf.Min(left.Count, right.Count);
            for (int i = 0; i + 1 < n; i++)
            {
                Vector3 l0 = B(left[i]), l1 = B(left[i + 1]), r0 = B(right[i]), r1 = B(right[i + 1]);
                Quad(t, l0 + up, l1 + up, r1 + up, r0 + up);   // 上
                Quad(t, l1, l1 + up, l0 + up, l0);             // 左側
                Quad(t, r0, r0 + up, r1 + up, r1);             // 右側
            }
            if (n > 1)
            {
                Vector3 l = B(left[0]), r = B(right[0]);
                Quad(t, l, l + up, r + up, r);
                l = B(left[n - 1]); r = B(right[n - 1]);
                Quad(t, r, r + up, l + up, l);
            }
            cache.Remove(key);
            return Save(key, t);
        }

        static void Quad(List<Vector3> t, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            t.Add(a); t.Add(b); t.Add(c);
            t.Add(a); t.Add(c); t.Add(d);
        }

        static Mesh Save(string key, List<Vector3> tris)
        {
            var mesh = new Mesh { name = key };
            var idx = new int[tris.Count];
            for (int i = 0; i < idx.Length; i++) idx[i] = i;
            mesh.SetVertices(tris);
            mesh.SetTriangles(idx, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            // 平滑法線存在 tangent.xyz：平面著色的硬邊在描邊時才不會裂開
            var normals = mesh.normals;
            var smooth = new Dictionary<Vector3Int, Vector3>();
            for (int i = 0; i < tris.Count; i++)
            {
                var k = Key(tris[i]);
                smooth.TryGetValue(k, out var acc);
                smooth[k] = acc + normals[i];
            }
            var tangents = new Vector4[tris.Count];
            for (int i = 0; i < tris.Count; i++)
            {
                var sn = smooth[Key(tris[i])].normalized;
                tangents[i] = new Vector4(sn.x, sn.y, sn.z, 1f);
            }
            mesh.tangents = tangents;

            Directory.CreateDirectory(Dir);
            string path = Dir + "/" + key + ".asset";
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing != null)
            {
                EditorUtility.CopySerialized(mesh, existing);
                mesh = existing;
            }
            else AssetDatabase.CreateAsset(mesh, path);
            cache[key] = mesh;
            return mesh;
        }
    }
}
