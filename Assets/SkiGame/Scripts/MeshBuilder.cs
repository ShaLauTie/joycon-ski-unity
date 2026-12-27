using System.Collections.Generic;
using UnityEngine;

/// <summary>用程式組出低多邊形模型(樹、岩石、小屋、旗門),每種材質一個 submesh。</summary>
public class MeshBuilder
{
    readonly List<Vector3> v = new List<Vector3>();
    readonly List<Vector3> n = new List<Vector3>();
    readonly List<int>[] tris;

    public MeshBuilder(int materials)
    {
        tris = new List<int>[materials];
        for (int i = 0; i < materials; i++) tris[i] = new List<int>();
    }

    public bool Empty { get { return v.Count == 0; } }

    /// <summary>加一個三角形;hint 是「朝外」的大概方向,用來決定正反面。</summary>
    public void Tri(int m, Vector3 a, Vector3 b, Vector3 c, Vector3 hint)
    {
        Vector3 nn = Vector3.Cross(b - a, c - a);
        if (Vector3.Dot(nn, hint) < 0) { var t = b; b = c; c = t; nn = -nn; }
        nn.Normalize();
        int i = v.Count;
        v.Add(a); v.Add(b); v.Add(c);
        n.Add(nn); n.Add(nn); n.Add(nn);
        tris[m].Add(i); tris[m].Add(i + 1); tris[m].Add(i + 2);
    }

    /// <summary>放一個外部模型。matBase = 調色盤第 0 色對應的材質編號,sc = 放大倍率,yaw = 繞垂直軸的角度(弧度)。</summary>
    public bool Model(Models.Model m, int matBase, Vector3 p, float sc, float yaw)
    {
        if (m == null) return false;
        float cs = Mathf.Cos(yaw) * sc, sn = Mathf.Sin(yaw) * sc;
        for (int t = 0; t < m.idx.Length; t++)
        {
            // 模型是右手座標,Unity 是左手座標:z 反向,三角形頂點順序對調
            Vector3 a = Place(m.pos[t * 3], p, cs, sn, sc), b = Place(m.pos[t * 3 + 2], p, cs, sn, sc), c = Place(m.pos[t * 3 + 1], p, cs, sn, sc);
            Vector3 nn = Vector3.Cross(b - a, c - a).normalized;
            int i = v.Count;
            v.Add(a); v.Add(b); v.Add(c);
            n.Add(nn); n.Add(nn); n.Add(nn);
            var list = tris[matBase + m.idx[t]];
            list.Add(i); list.Add(i + 1); list.Add(i + 2);
        }
        return true;
    }
    public static Vector3 Place(Vector3 q, Vector3 p, float cs, float sn, float sc)
    {
        return new Vector3(p.x + q.x * cs + q.z * sn, p.y + q.y * sc, p.z + q.x * sn - q.z * cs);
    }

    public void Quad(int m, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 hint)
    {
        Tri(m, a, b, c, hint); Tri(m, a, c, d, hint);
    }

    public void Cone(int m, Vector3 baseC, float r, float h, int sides, Vector3 apexShift, float phase)
    {
        Vector3 apex = baseC + Vector3.up * h + apexShift;
        for (int i = 0; i < sides; i++)
        {
            float a0 = phase + i * Mathf.PI * 2 / sides, a1 = phase + (i + 1) * Mathf.PI * 2 / sides;
            Vector3 p0 = baseC + new Vector3(Mathf.Cos(a0), 0, Mathf.Sin(a0)) * r;
            Vector3 p1 = baseC + new Vector3(Mathf.Cos(a1), 0, Mathf.Sin(a1)) * r;
            Vector3 mid = (p0 + p1) * 0.5f - baseC;
            Tri(m, p0, p1, apex, mid + Vector3.up * r * 0.5f);
        }
    }

    public void Box(int m, Vector3 c, Vector3 size, float yawDeg)
    {
        Quaternion q = Quaternion.Euler(0, yawDeg, 0);
        Vector3 h = size * 0.5f;
        var p = new Vector3[8];
        for (int i = 0; i < 8; i++)
            p[i] = c + q * new Vector3((i & 1) == 0 ? -h.x : h.x, (i & 2) == 0 ? -h.y : h.y, (i & 4) == 0 ? -h.z : h.z);
        Quad(m, p[0], p[1], p[3], p[2], q * Vector3.back);
        Quad(m, p[4], p[5], p[7], p[6], q * Vector3.forward);
        Quad(m, p[0], p[2], p[6], p[4], q * Vector3.left);
        Quad(m, p[1], p[3], p[7], p[5], q * Vector3.right);
        Quad(m, p[2], p[3], p[7], p[6], Vector3.up);
        Quad(m, p[0], p[1], p[5], p[4], Vector3.down);
    }

    /// <summary>不規則的岩石或雪堆。</summary>
    public void Blob(int m, Vector3 c, Vector3 radius, System.Random rng, float jitter)
    {
        const int LON = 7, LAT = 4;
        var pts = new Vector3[LON, LAT + 1];
        for (int i = 0; i < LON; i++)
            for (int j = 0; j <= LAT; j++)
            {
                float th = i * Mathf.PI * 2 / LON, ph = j * Mathf.PI / LAT;
                float k = (j == 0 || j == LAT) ? 1f : 1f + ((float)rng.NextDouble() - 0.5f) * jitter;
                var d = new Vector3(Mathf.Sin(ph) * Mathf.Cos(th), Mathf.Cos(ph), Mathf.Sin(ph) * Mathf.Sin(th));
                pts[i, j] = c + Vector3.Scale(d, radius) * k;
            }
        for (int i = 0; i < LON; i++)
            for (int j = 0; j < LAT; j++)
            {
                int i2 = (i + 1) % LON;
                Vector3 a = pts[i, j], b = pts[i2, j], d2 = pts[i, j + 1], e = pts[i2, j + 1];
                Vector3 hint = (a + b + d2 + e) * 0.25f - c;
                if (j > 0) Tri(m, a, b, e, hint);
                if (j < LAT - 1) Tri(m, a, e, d2, hint);
            }
    }

    public Mesh Build()
    {
        var mesh = new Mesh();
        mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.SetVertices(v);
        mesh.SetNormals(n);
        mesh.subMeshCount = tris.Length;
        for (int i = 0; i < tris.Length; i++) mesh.SetTriangles(tris[i], i);
        mesh.RecalculateBounds();
        return mesh;
    }
}
