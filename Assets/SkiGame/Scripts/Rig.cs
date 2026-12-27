using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 人物骨架。關節位置每個畫格用反向運動學算出來,四肢是接在關節之間的圓柱,所以膝蓋、手肘會自然彎曲。
/// 內部計算用「左手在 +x」的座標,放到 Unity 物件上時把 x 反過來(Mx)。
/// </summary>
public class Rig
{
    class Limb { public Transform t; public float r; }
    class Leg { public int sd; public Limb thigh, shin; public Transform knee; }
    class Arm { public int sd; public Limb up, fore; public Transform elbow, glove, cuff; }
    class Pole { public Limb shaft, grip; public Transform basket; }

    const float TH = 0.40f, SH = 0.40f, UA = 0.27f, FA = 0.26f;
    readonly bool board;
    readonly Transform root, torso, head, pelvis;
    readonly Transform[] tails = new Transform[2];
    readonly List<Leg> legs = new List<Leg>();
    readonly List<Arm> arms = new List<Arm>();
    readonly Pole[] poles = new Pole[2];
    readonly float footX, ankleY;

    static Vector3 Mx(Vector3 w) { return new Vector3(-w.x, w.y, w.z); }
    static Vector3 V(float x, float y, float z) { return new Vector3(x, y, z); }
    /// <summary>依序繞 x、y、z 軸旋轉(弧度);y、z 因為 x 鏡射而反號。</summary>
    static Quaternion Q(float x, float y, float z)
    {
        return Quaternion.AngleAxis(x * Mathf.Rad2Deg, Vector3.right) * Quaternion.AngleAxis(-y * Mathf.Rad2Deg, Vector3.up) * Quaternion.AngleAxis(-z * Mathf.Rad2Deg, Vector3.forward);
    }

    Transform Prim(PrimitiveType type, Material mat, Transform parent)
    {
        var go = GameObject.CreatePrimitive(type);
        var col = go.GetComponent<Collider>(); if (col != null) Object.Destroy(col);
        go.transform.SetParent(parent, false);
        go.GetComponent<Renderer>().sharedMaterial = mat;
        return go.transform;
    }
    Transform Box(Material mat, float sx, float sy, float sz, float x, float y, float z, Transform parent)
    {
        var t = Prim(PrimitiveType.Cube, mat, parent); t.localScale = V(sx, sy, sz); t.localPosition = Mx(V(x, y, z)); return t;
    }
    Transform Ball(Material mat, float r, Transform parent)
    {
        var t = Prim(PrimitiveType.Sphere, mat, parent); t.localScale = Vector3.one * r * 2f; return t;
    }
    Transform Disc(Material mat, float radius, float halfHeight, Transform parent)
    {
        var t = Prim(PrimitiveType.Cylinder, mat, parent); t.localScale = V(radius * 2f, halfHeight, radius * 2f); return t;
    }
    Limb MakeLimb(Material mat, float r) { return new Limb { t = Prim(PrimitiveType.Cylinder, mat, root), r = r }; }
    static void SetLimb(Limb l, Vector3 a, Vector3 b)
    {
        Vector3 ua = Mx(a), d = Mx(b) - ua; float len = Mathf.Max(d.magnitude, 1e-3f);
        l.t.localPosition = ua + d * 0.5f;
        l.t.localScale = V(l.r * 2f, len * 0.5f, l.r * 2f);
        l.t.localRotation = Quaternion.FromToRotation(Vector3.up, d / len);
    }

    /// <summary>兩節肢體的反向運動學:回傳中間關節(膝蓋 / 手肘)的位置。</summary>
    static Vector3 IK(Vector3 a, Vector3 b, float l1, float l2, Vector3 bend)
    {
        Vector3 d = b - a; float len = d.magnitude, max = (l1 + l2) * 0.999f;
        if (len > max) { d *= max / len; len = max; }
        if (len < 1e-4f) return a;
        Vector3 dir = d / len;
        float along = (l1 * l1 - l2 * l2 + len * len) / (2 * len), h = Mathf.Sqrt(Mathf.Max(0, l1 * l1 - along * along));
        Vector3 perp = (bend - dir * Vector3.Dot(bend, dir)).normalized;
        return a + dir * along + perp * h;
    }

    /// <summary>旋轉曲面(外套、毛帽)。profile 由下往上;stripe 回傳 true 的那一圈用第二個材質。</summary>
    static Mesh Lathe(Vector2[] prof, int seg, System.Func<float, bool> stripe)
    {
        var vs = new List<Vector3>(); var t0 = new List<int>(); var t1 = new List<int>();
        for (int i = 0; i < prof.Length; i++)
            for (int j = 0; j <= seg; j++)
            {
                float a = j * Mathf.PI * 2 / seg;
                vs.Add(new Vector3(prof[i].x * Mathf.Cos(a), prof[i].y, prof[i].x * Mathf.Sin(a)));
            }
        for (int i = 0; i < prof.Length - 1; i++)
        {
            var list = stripe != null && stripe((prof[i].y + prof[i + 1].y) * 0.5f) ? t1 : t0;
            for (int j = 0; j < seg; j++)
            {
                int A = i * (seg + 1) + j, B = A + seg + 1, C = A + 1, D = B + 1;
                list.Add(A); list.Add(B); list.Add(C);
                list.Add(C); list.Add(B); list.Add(D);
            }
        }
        var m = new Mesh();
        m.SetVertices(vs); m.subMeshCount = 2; m.SetTriangles(t0, 0); m.SetTriangles(t1, 1);
        m.RecalculateNormals(); m.RecalculateBounds();
        return m;
    }
    Transform AddMesh(Mesh mesh, Material[] mats, Transform parent)
    {
        var go = new GameObject("Mesh"); go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterials = mats;
        return go.transform;
    }

    public Rig(Transform parent, bool board)
    {
        this.board = board;
        Color jacketC = board ? new Color(0.07f, 0.65f, 0.48f) : new Color(0.89f, 0.19f, 0.12f);
        Color stripeC = board ? new Color(1f, 0.82f, 0.24f) : Color.white;
        var jacket = Mats.Lit(jacketC, 0.3f);
        var stripe = Mats.Lit(stripeC, 0.3f);
        var pants = Mats.Lit(board ? new Color(0.19f, 0.20f, 0.25f) : new Color(0.11f, 0.16f, 0.32f), 0.25f);
        var hat = Mats.Lit(board ? new Color(0.95f, 0.42f, 0.11f) : new Color(0.96f, 0.80f, 0.13f), 0.2f);
        var scarf = Mats.Lit(board ? new Color(0.55f, 0.36f, 0.96f) : new Color(0.08f, 0.72f, 0.65f), 0.2f);
        var pack = Mats.Lit(new Color(0.15f, 0.16f, 0.2f), 0.3f);
        var gear = Mats.Lit(board ? new Color(0.84f, 0.12f, 0.41f) : new Color(0.08f, 0.55f, 0.85f), 0.6f);
        var gear2 = Mats.Lit(board ? Color.white : new Color(1f, 0.82f, 0.24f), 0.5f);
        var skin = Mats.Lit(new Color(0.95f, 0.79f, 0.65f), 0.3f);
        var dark = Mats.Lit(new Color(0.09f, 0.09f, 0.11f), 0.45f);
        var white = Mats.Lit(new Color(0.96f, 0.96f, 0.98f), 0.3f);
        var metal = Mats.Lit(new Color(0.72f, 0.74f, 0.77f), 0.7f, 0.8f);
        var lens = Mats.Lit(new Color(1f, 0.54f, 0.12f), 0.95f, 0.3f, null, new Color(0.3f, 0.1f, 0f));

        root = new GameObject(board ? "BoardRig" : "SkiRig").transform; root.SetParent(parent, false);

        // 軀幹:蓬鬆的外套,胸口一條色帶
        torso = new GameObject("Torso").transform; torso.SetParent(root, false);
        var prof = new[] { new Vector2(0.13f, -0.05f), new Vector2(0.185f, 0f), new Vector2(0.195f, 0.10f), new Vector2(0.20f, 0.17f), new Vector2(0.208f, 0.25f),
                           new Vector2(0.20f, 0.38f), new Vector2(0.14f, 0.46f), new Vector2(0.075f, 0.51f), new Vector2(0.001f, 0.52f) };
        AddMesh(Lathe(prof, 22, y => y > 0.17f && y < 0.25f), new[] { jacket, stripe }, torso).localScale = V(1, 1, 0.8f);
        Box(pack, 0.24f, 0.28f, 0.11f, 0, 0.26f, -0.19f, torso); Box(stripe, 0.16f, 0.05f, 0.02f, 0, 0.30f, -0.25f, torso);     // 小背包
        for (int sd = -1; sd <= 1; sd += 2) Ball(jacket, 0.085f, torso).localPosition = V(sd * 0.2f, 0.42f, 0);
        Disc(scarf, 0.155f, 0.05f, torso).localPosition = V(0, 0.52f, 0);                                                      // 圍巾
        for (int i = 0; i < 2; i++)
        {
            tails[i] = new GameObject("ScarfTail").transform; tails[i].SetParent(torso, false);
            tails[i].localPosition = Mx(V(i == 1 ? 0.05f : -0.04f, 0.52f, -0.1f));
            Box(scarf, 0.075f, 0.02f, 0.34f - i * 0.07f, 0, 0, -0.17f + i * 0.035f, tails[i]);
        }
        // 頭:毛帽、絨球、護目鏡
        head = new GameObject("Head").transform; head.SetParent(torso, false); head.localPosition = V(0, 0.69f, 0.02f);
        Ball(skin, 0.165f, head);
        const int DN = 8; var dome = new Vector2[DN + 1];
        for (int i = 0; i <= DN; i++) { float th = Mathf.PI * 0.56f * (1f - i / (float)DN); dome[i] = new Vector2(Mathf.Max(0.001f, 0.178f * Mathf.Sin(th)), 0.178f * Mathf.Cos(th)); }
        AddMesh(Lathe(dome, 22, null), new[] { hat, hat }, head).localRotation = Q(-0.22f, 0, 0);
        var cuff = Disc(white, 0.186f, 0.032f, head); cuff.localPosition = V(0, 0.03f, -0.008f); cuff.localRotation = Q(-0.22f, 0, 0);
        Ball(white, 0.065f, head).localPosition = V(0, 0.2f, -0.06f);
        Disc(dark, 0.172f, 0.02f, head).localPosition = V(0, -0.005f, 0);
        var ln = Prim(PrimitiveType.Sphere, lens, head); ln.localScale = V(0.25f, 0.12f, 0.10f); ln.localPosition = V(0, -0.005f, 0.135f);
        var fr = Prim(PrimitiveType.Sphere, dark, head); fr.localScale = V(0.28f, 0.15f, 0.08f); fr.localPosition = V(0, -0.005f, 0.125f);

        pelvis = Prim(PrimitiveType.Sphere, pants, root); pelvis.localScale = V(0.38f, 0.26f, 0.31f);
        for (int sd = -1; sd <= 1; sd += 2)
        {
            legs.Add(new Leg { sd = sd, thigh = MakeLimb(pants, 0.092f), shin = MakeLimb(pants, 0.078f), knee = Ball(pants, 0.092f, root) });
            arms.Add(new Arm { sd = sd, up = MakeLimb(jacket, 0.07f), fore = MakeLimb(jacket, 0.062f), elbow = Ball(jacket, 0.07f, root), glove = Ball(dark, 0.075f, root), cuff = Ball(white, 0.066f, root) });
        }

        // 裝備
        footX = board ? 0.27f : 0.13f; ankleY = board ? 0.19f : 0.17f;
        for (int sd = -1; sd <= 1; sd += 2)
        {
            Box(dark, 0.125f, 0.15f, 0.29f, sd * footX, ankleY - 0.075f, 0.035f, root);            // 雪鞋
            Box(gear2, 0.13f, 0.035f, 0.30f, sd * footX, ankleY - 0.02f, 0.035f, root);            // 鞋扣
            Ball(dark, 0.085f, root).localPosition = Mx(V(sd * footX, ankleY, 0));
        }
        if (board)
        {
            Box(gear, 1.22f, 0.03f, 0.29f, 0, 0.035f, 0.02f, root);
            for (int sd = -1; sd <= 1; sd += 2)
            {
                var tip = Disc(gear, 0.145f, 0.015f, root); tip.localPosition = Mx(V(sd * 0.64f, 0.05f, 0.02f)); tip.localRotation = Q(0, 0, sd * 0.22f);   // 翹起的板頭板尾
                Box(gear2, 0.05f, 0.032f, 0.29f, sd * 0.47f, 0.036f, 0.02f, root); Box(gear2, 0.03f, 0.032f, 0.29f, sd * 0.40f, 0.036f, 0.02f, root);      // 板面條紋
                Box(dark, 0.17f, 0.03f, 0.31f, sd * footX, 0.06f, 0.03f, root);                                                                           // 固定器底座
                Box(dark, 0.15f, 0.2f, 0.025f, sd * footX, 0.2f, -0.125f, root).localRotation = Q(-0.18f, 0, 0);                                         // 高背板
            }
        }
        else
        {
            for (int sd = -1; sd <= 1; sd += 2)
            {
                Box(gear, 0.1f, 0.022f, 1.55f, sd * footX, 0.02f, 0.1f, root); Box(gear2, 0.035f, 0.024f, 1.3f, sd * footX, 0.021f, 0.1f, root);         // 雪板與中線
                for (int i = 0; i < 4; i++)
                    Box(gear, 0.1f - i * 0.012f, 0.022f, 0.09f, sd * footX, 0.024f + i * i * 0.012f, 0.9f + i * 0.075f, root).localRotation = Q(-0.18f * (i + 1), 0, 0);   // 上翹的板尖
                Box(metal, 0.11f, 0.04f, 0.34f, sd * footX, 0.05f, 0.03f, root);                                                                           // 固定器
                poles[sd < 0 ? 0 : 1] = new Pole { shaft = MakeLimb(metal, 0.012f), grip = MakeLimb(dark, 0.02f), basket = Disc(dark, 0.05f, 0.006f, root) };
            }
        }
        Update(0.1f, 0, 0, 0, 0);
    }

    /// <param name="crouch">蹲低的程度</param>
    /// <param name="lean">-1..1,往畫面右為正</param>
    /// <param name="air">跳躍進度 0..1</param>
    public void Update(float crouch, float lean, float air, float t, float speed)
    {
        float tuck = Mathf.Sin(Mathf.PI * air), c = Mathf.Clamp(crouch + tuck * 0.16f, 0, 0.36f);
        Vector3 pel;
        if (board)
        {
            pel = V(0, 0.80f - c, 0.03f + lean * 0.07f);
            torso.localRotation = Q(0.20f + c * 0.7f + lean * 0.12f, 0.55f, 0);
            head.localRotation = Q(-0.12f - c * 0.3f, 0.85f, 0);
        }
        else
        {
            pel = V(-lean * 0.07f, 0.83f - c, -0.07f - c * 0.45f);
            torso.localRotation = Q(0.42f + c * 1.1f, lean * 0.18f, lean * 0.22f);
            head.localRotation = Q(-0.36f - c * 0.9f, -lean * 0.25f, 0);
        }
        pelvis.localPosition = Mx(pel);
        torso.localPosition = Mx(pel + V(0, 0.05f, 0));
        for (int i = 0; i < 2; i++)      // 圍巾隨風擺動
            tails[i].localRotation = Q(0.25f + 0.22f * Mathf.Sin(t * 9f + i * 1.7f) * (0.4f + speed) - tuck * 0.5f, 0.2f * Mathf.Sin(t * 6.3f + i) - lean * 0.5f, 0);

        foreach (var l in legs)          // 腿:腳踝固定在板上,膝蓋往前彎
        {
            Vector3 hip = V(pel.x + l.sd * 0.105f, pel.y - 0.03f, pel.z), ankle = V(l.sd * footX, ankleY, 0);
            Vector3 knee = IK(hip, ankle, TH, SH, V(board ? l.sd * 0.45f : l.sd * 0.12f, 0, 1));
            SetLimb(l.thigh, hip, knee); SetLimb(l.shin, knee, ankle); l.knee.localPosition = Mx(knee);
        }
        foreach (var a in arms)
        {
            Vector3 sh = Mx(torso.localPosition + torso.localRotation * Mx(V(a.sd * 0.2f, 0.42f, 0)));
            Vector3 hand, bend;
            if (board)
            {
                // 前手(+x 側)指向前進方向,後手在後方平衡;空中後手去抓板
                float sway = Mathf.Sin(t * 2.2f) * 0.03f;
                hand = a.sd > 0 ? V(0.56f, pel.y + 0.26f + sway + lean * 0.1f, 0.16f)
                                : V(-0.50f + tuck * 0.28f, pel.y + 0.20f - sway - lean * 0.1f - tuck * 0.5f, 0.02f + tuck * 0.22f);
                bend = V(0, -1, -0.4f);
            }
            else
            {
                float plant = Mathf.Clamp01(-lean * a.sd);      // 轉彎時內側手往前點杖
                hand = V(a.sd * (0.30f + tuck * 0.12f), pel.y + 0.10f + tuck * 0.12f + plant * 0.05f, 0.26f + plant * 0.12f - c * 0.2f);
                bend = V(a.sd * 0.7f, -0.5f, -0.8f);
            }
            Vector3 el = IK(sh, hand, UA, FA, bend);
            SetLimb(a.up, sh, el); SetLimb(a.fore, el, hand);
            a.elbow.localPosition = Mx(el); a.glove.localPosition = Mx(hand); a.cuff.localPosition = Mx(Vector3.Lerp(hand, el, 0.28f));
            if (!board)
            {
                var p = poles[a.sd < 0 ? 0 : 1];
                Vector3 tip = V(hand.x + a.sd * 0.16f, Mathf.Max(0.1f, hand.y - 0.62f + tuck * 0.35f), hand.z - 0.82f - tuck * 0.1f);
                SetLimb(p.shaft, hand, tip); SetLimb(p.grip, Vector3.LerpUnclamped(hand, tip, -0.08f), Vector3.Lerp(hand, tip, 0.1f));
                p.basket.localPosition = Mx(Vector3.Lerp(hand, tip, 0.93f)); p.basket.localRotation = p.shaft.t.localRotation;
            }
        }
    }
}
