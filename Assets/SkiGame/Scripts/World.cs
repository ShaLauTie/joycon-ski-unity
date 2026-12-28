using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 無限延伸的雪山:蜿蜒的雪道、兩側起伏的山坡、松樹、岩石、小屋、旗門、遠山、天空與霧。
/// 全部用程式產生,不需要任何美術素材。
/// </summary>
public class World
{
    public const float LANE = 2.8f;          // 道與道的間距
    public const float TRACK = 6f;           // 雪道半寬
    const float CHUNK = 40f, STEP = 2f, HALF_W = 76f;
    const float AHEAD = 460f, BEHIND = 50f;

    // 材質編號
    const int M_PINE = 0, M_SNOW = 1, M_WOOD = 2, M_ROCK = 3, M_RED = 4, M_BLUE = 5, M_DARK = 6, M_PINE2 = 7, M_COUNT = 8;

    public static readonly Color FogColor = new Color(0.80f, 0.88f, 0.96f);

    readonly Transform root;
    readonly Dictionary<int, GameObject> chunks = new Dictionary<int, GameObject>();
    readonly Material snowMat, trackMat, roadMat, carDark;
    readonly Material[] carPaint;
    class Car { public Transform tf; public float dir, v, off, zLane; }
    class Road { public int chunk; public float cx; public List<Car> cars = new List<Car>(); }
    readonly List<Road> roads = new List<Road>();
    readonly Material[] propMats;
    Transform mountains;

    // ---------------- 地形公式 ----------------
    /// <summary>雪道中心線的 x。</summary>
    public static float Cx(float z)
    {
        float k = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(40, 160, z));
        return k * (12f * Mathf.Sin(z * 0.009f) + 5f * Mathf.Sin(z * 0.021f + 1.3f));
    }

    /// <summary>雪道中心線的高度:整體往下,帶一點起伏。</summary>
    public static float Base(float z)
    {
        float u = SteepU(z);
        return -0.16f * z - STEEP_DROP * (Mathf.Floor(z / STEEP_EVERY) + u * u * (3 - 2 * u)) + 2.5f * Mathf.Sin(z * 0.017f) + 1.2f * Mathf.Sin(z * 0.041f + 2f);
    }

    // 每 240 公尺有一段 70 公尺的陡坡,多下降 13 公尺
    const float STEEP_EVERY = 240f, STEEP_AT = 150f, STEEP_LEN = 70f, STEEP_DROP = 13f;
    static float SteepU(float z) { return Mathf.Clamp01((Mathf.Repeat(z, STEEP_EVERY) - STEEP_AT) / STEEP_LEN); }
    /// <summary>0 = 平常,1 = 陡坡最陡處。</summary>
    public static float Steepness(float z) { float u = SteepU(z); return 4 * u * (1 - u); }

    // 每 480 公尺有一條橫越雪道的賽車道;附近的山坡會被挖平成一條路塹
    public const float ROAD_EVERY = 480f, ROAD_AT = 300f, ROAD_HALF = 4.5f;
    /// <summary>離 z 最近的賽車道中心。</summary>
    public static float RoadNear(float z) { return Mathf.Round((z - ROAD_AT) / ROAD_EVERY) * ROAD_EVERY + ROAD_AT; }

    public static float H(float x, float z)
    {
        float u = x - Cx(z), au = Mathf.Abs(u);
        float h = Base(z);
        float bank = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(TRACK - 0.5f, 42f, au));
        float side = u > 0 ? 17.3f : 91.7f;
        float ridge = 0.55f + 0.9f * Mathf.PerlinNoise(z * 0.012f + side, side);
        h += 16f * bank * bank * ridge;
        if (au > 42f) h += (au - 42f) * 0.28f * ridge;
        float px = x + 2000f, pz = z + 500f;
        h += (Mathf.PerlinNoise(px * 0.045f, pz * 0.045f) - 0.5f) * 9f * bank;
        h += (Mathf.PerlinNoise(px * 0.15f, pz * 0.15f) - 0.5f) * 1.8f * bank;
        float edge = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(TRACK, TRACK + 3f, au));
        h += (Mathf.PerlinNoise(px * 0.5f, pz * 0.5f) - 0.5f) * 0.35f * edge;
        float rd = Mathf.Abs(z - RoadNear(z));
        if (rd < 18f) h = Mathf.Lerp(Base(z), h, Mathf.SmoothStep(0, 1, Mathf.InverseLerp(10.5f, 18f, rd)));
        return h;
    }

    public static Vector3 Normal(float x, float z)
    {
        const float e = 0.6f;
        float dx = H(x + e, z) - H(x - e, z), dz = H(x, z + e) - H(x, z - e);
        return new Vector3(-dx, 2 * e, -dz).normalized;
    }

    // ---------------- 建立 ----------------
    public World(Transform parent)
    {
        root = new GameObject("World").transform;
        root.SetParent(parent, false);

        snowMat = Mats.Lit(Color.white, 0.38f, 0f, Mats.SnowTexture());
        trackMat = Mats.Lit(Color.white, 0.25f, 0f, Mats.TrackTexture());
        roadMat = Mats.Lit(Color.white, 0.3f, 0f, Mats.RoadTexture());
        carDark = Mats.Lit(new Color(0.08f, 0.08f, 0.10f), 0.3f);
        var paint = new[] { new Color(0.88f, 0.10f, 0.10f), new Color(0.10f, 0.43f, 0.88f), new Color(0.96f, 0.77f, 0.09f), new Color(0.09f, 0.69f, 0.35f), new Color(0.95f, 0.42f, 0.10f), Color.white };
        carPaint = new Material[paint.Length];
        for (int i = 0; i < paint.Length; i++) carPaint[i] = Mats.Lit(paint[i], 0.8f);
        propMats = new Material[M_COUNT + (Models.Loaded ? Models.Palette.Length : 0)];
        for (int i = 0; i < Models.Palette.Length; i++) propMats[M_COUNT + i] = Mats.Lit(Models.Palette[i], 0.15f);
        propMats[M_PINE] = Mats.Lit(new Color(0.13f, 0.36f, 0.22f), 0.1f);
        propMats[M_PINE2] = Mats.Lit(new Color(0.09f, 0.27f, 0.20f), 0.1f);
        propMats[M_SNOW] = Mats.Lit(new Color(0.96f, 0.98f, 1f), 0.35f);
        propMats[M_WOOD] = Mats.Lit(new Color(0.36f, 0.24f, 0.15f), 0.05f);
        propMats[M_ROCK] = Mats.Lit(new Color(0.42f, 0.44f, 0.48f), 0.15f);
        propMats[M_RED] = Mats.Lit(new Color(0.88f, 0.16f, 0.14f), 0.3f);
        propMats[M_BLUE] = Mats.Lit(new Color(0.14f, 0.38f, 0.88f), 0.3f);
        propMats[M_DARK] = Mats.Lit(new Color(0.12f, 0.12f, 0.14f), 0.2f);

        SetupSky();
        BuildMountains();
        BuildClouds();
    }

    void SetupSky()
    {
        var sunGo = new GameObject("Sun");
        sunGo.transform.SetParent(root, false);
        sunGo.transform.rotation = Quaternion.Euler(32f, -48f, 0f);
        var sun = sunGo.AddComponent<Light>();
        sun.type = LightType.Directional;
        sun.color = new Color(1f, 0.95f, 0.86f);
        sun.intensity = 1.25f;
        sun.shadows = LightShadows.Soft;
        sun.shadowStrength = 0.6f;
        RenderSettings.sun = sun;
        QualitySettings.shadowDistance = 130f;
        // URP 的陰影距離在管線設定檔裡
        var rp = GraphicsSettings.currentRenderPipeline;
        if (rp != null)
        {
            var prop = rp.GetType().GetProperty("shadowDistance");
            if (prop != null && prop.CanWrite) { try { prop.SetValue(rp, 130f, null); } catch (System.Exception) { } }
        }

        var skyShader = Shader.Find("Skybox/Procedural");
        if (skyShader != null)
        {
            var sky = new Material(skyShader);
            sky.SetFloat("_SunSize", 0.05f);
            sky.SetFloat("_AtmosphereThickness", 0.85f);
            sky.SetColor("_SkyTint", new Color(0.45f, 0.62f, 0.9f));
            sky.SetColor("_GroundColor", FogColor);
            sky.SetFloat("_Exposure", 1.25f);
            RenderSettings.skybox = sky;
        }
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.Linear;
        RenderSettings.fogColor = FogColor;
        RenderSettings.fogStartDistance = 110f;
        RenderSettings.fogEndDistance = 430f;
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(0.62f, 0.74f, 0.95f);
        RenderSettings.ambientEquatorColor = new Color(0.66f, 0.72f, 0.82f);
        RenderSettings.ambientGroundColor = new Color(0.72f, 0.76f, 0.84f);
    }

    /// <summary>兩層遠山,跟著玩家移動,做出層次感。</summary>
    /// <summary>天上的雲,跟遠山一起跟著玩家走。</summary>
    void BuildClouds()
    {
        if (!Models.Loaded) return;
        var rng = new System.Random(4242);
        var vs = new List<Vector3>(); var cs = new List<Color>(); var ts = new List<int>();
        Color lit = Color.white, shade = new Color(0.74f, 0.81f, 0.93f);
        for (int i = 0; i < 22; i++)
        {
            float a = (float)rng.NextDouble() * 6.28f, d = 300f + (float)rng.NextDouble() * 220f;
            var m = Models.Get("Cloud_" + (1 + rng.Next(3)));
            Vector3 p = new Vector3(Mathf.Cos(a) * d, d * (0.2f + (float)rng.NextDouble() * 0.16f), Mathf.Sin(a) * d);
            float sc = 13f + (float)rng.NextDouble() * 13f, yaw = (float)rng.NextDouble() * 6.28f, co = Mathf.Cos(yaw) * sc, si = Mathf.Sin(yaw) * sc;
            if (m == null) continue;
            for (int t = 0; t < m.idx.Length; t++)
            {
                Vector3 v0 = MeshBuilder.Place(m.pos[t * 3], p, co, si, sc), v1 = MeshBuilder.Place(m.pos[t * 3 + 2], p, co, si, sc), v2 = MeshBuilder.Place(m.pos[t * 3 + 1], p, co, si, sc);
                Color col = Color.Lerp(shade, lit, Mathf.Clamp01(Vector3.Cross(v1 - v0, v2 - v0).normalized.y * 0.6f + 0.6f));
                int k = vs.Count;
                vs.Add(v0); vs.Add(v1); vs.Add(v2); cs.Add(col); cs.Add(col); cs.Add(col); ts.Add(k); ts.Add(k + 1); ts.Add(k + 2);
            }
        }
        var mesh = new Mesh(); mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.SetVertices(vs); mesh.SetColors(cs); mesh.SetTriangles(ts, 0); mesh.RecalculateBounds();
        AddMesh(mountains.gameObject, "Clouds", mesh, new[] { Mats.Unlit(Color.white) }, false);
    }

    void BuildMountains()
    {
        mountains = new GameObject("Mountains").transform;
        mountains.SetParent(root, false);
        var mat = Mats.Unlit(Color.white);
        for (int layer = 0; layer < 2; layer++)
        {
            float R = layer == 0 ? 900f : 640f;
            float baseH = layer == 0 ? 190f : 95f, amp = layer == 0 ? 230f : 150f;
            float haze = layer == 0 ? 0.62f : 0.34f;
            const int N = 240;
            var vs = new List<Vector3>(); var cs = new List<Color>(); var ts = new List<int>();
            var hp = new float[N + 1];
            for (int i = 0; i <= N; i++)
            {
                float t = (i % N) * 0.11f + layer * 37f;
                float p = Mathf.PerlinNoise(t, 3.3f + layer) * 0.65f + Mathf.PerlinNoise(t * 3.1f, 9.1f) * 0.25f + Mathf.PerlinNoise(t * 9f, 1.7f) * 0.10f;
                hp[i] = baseH + amp * Mathf.Pow(p, 1.6f) * 1.7f;
            }
            Color rockLit = new Color(0.46f, 0.52f, 0.66f), rockSh = new Color(0.30f, 0.36f, 0.52f);
            Color snowLit = new Color(1f, 1f, 1f), snowSh = new Color(0.74f, 0.82f, 0.95f);
            for (int i = 0; i <= N; i++)
            {
                float a = i * Mathf.PI * 2 / N;
                Vector3 dir = new Vector3(Mathf.Sin(a), 0, Mathf.Cos(a));
                float slope = hp[(i + 1) % N] - hp[(i + N - 1) % N];
                float lit = Mathf.Clamp01(0.5f + slope * 0.04f);          // 一面受光、一面背光
                float top = hp[i];
                float snowLine = baseH * 0.75f + (Mathf.PerlinNoise(i * 0.9f, 5f) - 0.5f) * 30f;
                snowLine = Mathf.Min(snowLine, top - 12f);
                Color rock = Color.Lerp(Color.Lerp(rockSh, rockLit, lit), FogColor, haze);
                Color snow = Color.Lerp(Color.Lerp(snowSh, snowLit, lit), FogColor, haze * 0.7f);
                vs.Add(dir * R + Vector3.up * -420f); cs.Add(FogColor);
                vs.Add(dir * R + Vector3.up * -40f); cs.Add(Color.Lerp(rock, FogColor, 0.75f));
                vs.Add(dir * R + Vector3.up * snowLine); cs.Add(rock);
                vs.Add(dir * R + Vector3.up * (snowLine + 10f)); cs.Add(snow);
                vs.Add(dir * R + Vector3.up * top); cs.Add(snow);
            }
            for (int i = 0; i < N; i++)
                for (int j = 0; j < 4; j++)
                {
                    int a0 = i * 5 + j, b0 = a0 + 5;
                    ts.Add(a0); ts.Add(a0 + 1); ts.Add(b0 + 1);
                    ts.Add(a0); ts.Add(b0 + 1); ts.Add(b0);
                }
            var mesh = new Mesh();
            mesh.SetVertices(vs); mesh.SetColors(cs); mesh.SetTriangles(ts, 0);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 5000f);
            var go = new GameObject("Range" + layer);
            go.transform.SetParent(mountains, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            var m = new Material(mat); m.renderQueue = 2600 + layer;
            mr.sharedMaterial = m;
            mr.shadowCastingMode = ShadowCastingMode.Off; mr.receiveShadows = false;
        }
    }

    // ---------------- 每一格更新 ----------------
    public void Update(Vector3 player, bool buildAll)
    {
        mountains.position = new Vector3(player.x, player.y, player.z);
        foreach (var rd in roads)                              // 賽車在賽車道上來回跑
            foreach (var car in rd.cars)
                car.tf.position = new Vector3(rd.cx + car.dir * (Mathf.Repeat(Time.time * car.v + car.off, 150f) - 75f), Base(car.zLane) + 0.09f, car.zLane);
        int first = Mathf.FloorToInt((player.z - BEHIND) / CHUNK), last = Mathf.FloorToInt((player.z + AHEAD) / CHUNK);
        for (int c = first; c <= last; c++)
        {
            if (chunks.ContainsKey(c)) continue;
            chunks[c] = BuildChunk(c);
            if (!buildAll) break;          // 平常一個畫格只蓋一塊,避免卡頓
        }
        List<int> old = null;
        foreach (var kv in chunks)
            if (kv.Key < first) { if (old == null) old = new List<int>(); old.Add(kv.Key); }
        if (old != null)
            foreach (int k in old)
            {
                var go = chunks[k];
                foreach (var mf in go.GetComponentsInChildren<MeshFilter>()) Object.Destroy(mf.sharedMesh);
                Object.Destroy(go);
                chunks.Remove(k);
                roads.RemoveAll(r => r.chunk == k);
            }
    }

    GameObject BuildChunk(int c)
    {
        var go = new GameObject("Chunk" + c);
        go.transform.SetParent(root, false);
        float z0 = c * CHUNK;
        int rows = Mathf.RoundToInt(CHUNK / STEP) + 1, cols = Mathf.RoundToInt(HALF_W * 2 / STEP) + 1;

        // 雪地
        var vs = new Vector3[rows * cols]; var ns = new Vector3[rows * cols]; var uv = new Vector2[rows * cols];
        var ts = new int[(rows - 1) * (cols - 1) * 6];
        for (int j = 0; j < rows; j++)
        {
            float z = z0 + j * STEP, cx = Cx(z);
            for (int i = 0; i < cols; i++)
            {
                float u = -HALF_W + i * STEP, x = cx + u;
                float y = H(x, z);
                ns[j * cols + i] = Normal(x, z);
                if (Mathf.Abs(u) < TRACK - 1f) y -= 0.4f;      // 雪道下方挖低,讓雪道面蓋在上面
                vs[j * cols + i] = new Vector3(x, y, z);
                uv[j * cols + i] = new Vector2(x * 0.09f, z * 0.09f);
            }
        }
        int t = 0;
        for (int j = 0; j < rows - 1; j++)
            for (int i = 0; i < cols - 1; i++)
            {
                int a = j * cols + i, b = a + cols;
                ts[t++] = a; ts[t++] = b; ts[t++] = b + 1;
                ts[t++] = a; ts[t++] = b + 1; ts[t++] = a + 1;
            }
        AddMesh(go, "Snow", MakeMesh(vs, ns, uv, ts), new[] { snowMat }, false);

        // 壓雪過的雪道面(含分道線)
        int tc = Mathf.RoundToInt(TRACK * 2 / STEP) + 1;
        vs = new Vector3[rows * tc]; ns = new Vector3[rows * tc]; uv = new Vector2[rows * tc];
        ts = new int[(rows - 1) * (tc - 1) * 6];
        for (int j = 0; j < rows; j++)
        {
            float z = z0 + j * STEP, cx = Cx(z);
            for (int i = 0; i < tc; i++)
            {
                float u = -TRACK + i * STEP, x = cx + u;
                vs[j * tc + i] = new Vector3(x, H(x, z) + 0.02f, z);
                ns[j * tc + i] = Normal(x, z);
                uv[j * tc + i] = new Vector2(i / (float)(tc - 1), z / 8f);
            }
        }
        t = 0;
        for (int j = 0; j < rows - 1; j++)
            for (int i = 0; i < tc - 1; i++)
            {
                int a = j * tc + i, b = a + tc;
                ts[t++] = a; ts[t++] = b; ts[t++] = b + 1;
                ts[t++] = a; ts[t++] = b + 1; ts[t++] = a + 1;
            }
        AddMesh(go, "Track", MakeMesh(vs, ns, uv, ts), new[] { trackMat }, false);

        // 樹、岩石、旗子等
        var mb = new MeshBuilder(propMats.Length);
        var rng = new System.Random(c * 7919 + 13);
        float R = RoadNear(z0 + CHUNK * 0.5f);
        if (R >= z0 && R < z0 + CHUNK) BuildRoad(c, R, go, mb);
        float cabinZ = -1, cabinX = 0;
        System.Func<float> rnd = () => (float)rng.NextDouble();
        if (Models.Loaded && c > 1 && c % 3 == 1 && Mathf.Abs(z0 + 20f - R) > 24f)          // 村莊:一棟房子加幾樣雜物
        {
            int side = rng.Next(2) == 0 ? -1 : 1, bi = rng.Next(BUILDINGS.Length);
            var bm = Models.Get(BUILDINGS[bi]);
            cabinZ = z0 + 20f; cabinX = Cx(cabinZ) + side * (16f + rnd() * 6f);
            if (rnd() < 0.25f) Cabin(mb, cabinX, cabinZ, rng);                              // 四次有一次是原本的小木屋
            else mb.Model(bm, M_COUNT, new Vector3(cabinX, H(cabinX, cabinZ) - 0.5f, cabinZ), BUILDING_H[bi] / bm.h, (side > 0 ? -1 : 1) * Mathf.PI / 2 + (rnd() - 0.5f) * 0.7f);
            for (int k = 0; k < 3; k++)
            {
                int vi = rng.Next(VPROPS.Length); var vm = Models.Get(VPROPS[vi]);
                float x = cabinX - side * (6.5f + rnd() * 2.5f), z = cabinZ + (k - 1) * 3.6f + (rnd() - 0.5f);
                mb.Model(vm, M_COUNT, new Vector3(x, H(x, z) - 0.05f, z), VPROP_H[vi] / vm.h, rnd() * 6.28f);
            }
        }
        if (Models.Loaded && c > 1 && c % 3 == 2 && Mathf.Abs(z0 + 30f - R) > 24f)          // 營地:帳篷和營火
        {
            int side = rng.Next(2) == 0 ? -1 : 1; float z = z0 + 30f, x = Cx(z) + side * (11f + rnd() * 4f), fx = x - side * 3.2f;
            var tent = Models.Get("Tent"); var fire = Models.Get("Bonfire_Fire");
            mb.Model(tent, M_COUNT, new Vector3(x, H(x, z) - 0.1f, z), 2.3f / tent.h, rnd() * 6.28f);
            mb.Model(fire, M_COUNT, new Vector3(fx, H(fx, z + 1.5f), z + 1.5f), 1.0f / fire.h, rnd() * 6.28f);
        }
        if (Models.Loaded)
            for (int k = 0; k < 2; k++)                               // 動物
            {
                float z = z0 + rnd() * CHUNK, au = 7.8f + rnd() * 20f, x = Cx(z) + (rng.Next(2) == 0 ? -au : au), yaw = rnd() * 6.28f;
                int ai = rng.Next(ANIMALS.Length); var am = Models.Get(ANIMALS[ai]);
                if (rnd() < 0.35f || Mathf.Abs(z - R) < 18f || (cabinZ > 0 && Mathf.Abs(z - cabinZ) < 8f && Mathf.Abs(x - cabinX) < 8f)) continue;
                mb.Model(am, M_COUNT, new Vector3(x, H(x, z) - 0.03f, z), ANIMAL_H[ai] / am.h, yaw);
            }
        if (!Models.Loaded && c > 2 && c % 9 == 5 && Mathf.Abs(z0 + 20f - R) > 22f)
        {
            cabinZ = z0 + 20f;
            cabinX = Cx(cabinZ) + (rng.Next(2) == 0 ? -1 : 1) * (15f + (float)rng.NextDouble() * 6f);
            Cabin(mb, cabinX, cabinZ, rng);
        }
        for (int k = 0; k < 52; k++)
        {
            float z = z0 + (float)rng.NextDouble() * CHUNK;
            float r = (float)rng.NextDouble();
            float au = 8.5f + r * r * 62f + (float)rng.NextDouble() * 3f;
            float x = Cx(z) + (rng.Next(2) == 0 ? -au : au);
            if (cabinZ > 0 && Mathf.Abs(z - cabinZ) < 9f && Mathf.Abs(x - cabinX) < 9f) continue;
            if (Mathf.Abs(z - R) < 18f) continue;                     // 賽車道上不種樹
            // 用雜訊讓樹成群,留出空地
            if (Mathf.PerlinNoise(x * 0.06f + 300f, z * 0.06f) < 0.36f && au > 14f) continue;
            float th = 3.2f + (float)rng.NextDouble() * 4.6f;
            string tn = TREES[rng.Next(TREES.Length)]; var tm = Models.Get(tn);
            if (tm != null && rng.NextDouble() > 0.28) mb.Model(tm, M_COUNT, new Vector3(x, H(x, z) - 0.2f, z), th * (tn[0] == 'P' ? 1.15f : 0.85f) / tm.h, (float)rng.NextDouble() * 6.28f);
            else Pine(mb, new Vector3(x, H(x, z), z), th, rng);
        }
        for (int k = 0; k < 5; k++)
        {
            float z = z0 + (float)rng.NextDouble() * CHUNK;
            float au = 9f + (float)rng.NextDouble() * 45f;
            float x = Cx(z) + (rng.Next(2) == 0 ? -au : au);
            float s = 0.7f + (float)rng.NextDouble() * 1.6f;
            if (Mathf.Abs(z - R) < 18f) continue;
            Vector3 p = new Vector3(x, H(x, z), z);
            if (rng.NextDouble() > 0.35 && mb.Model(Models.Get("Rock_Snow_" + (1 + rng.Next(7))), M_COUNT, p - Vector3.up * s * 0.15f, s * 1.5f, (float)rng.NextDouble() * 6.28f)) continue;
            mb.Blob(M_ROCK, p + Vector3.up * s * 0.25f, new Vector3(s * 1.2f, s * 0.8f, s), rng, 0.45f);
            mb.Blob(M_SNOW, p + Vector3.up * s * 0.78f, new Vector3(s * 0.95f, s * 0.36f, s * 0.8f), rng, 0.25f);
        }
        if (Models.Loaded)
            for (int k = 0; k < 7; k++)                               // 雪道邊的灌木、樹樁、倒木、小石頭
            {
                float z = z0 + (float)rng.NextDouble() * CHUNK, au = 7.6f + (float)rng.NextDouble() * 16f;
                float x = Cx(z) + (rng.Next(2) == 0 ? -au : au);
                string nm = SMALL[rng.Next(SMALL.Length)];
                float sc = 1.1f + (float)rng.NextDouble() * 0.9f, yaw = (float)rng.NextDouble() * 6.28f;
                if (Mathf.Abs(z - R) < 18f) continue;
                mb.Model(Models.Get(nm), M_COUNT, new Vector3(x, H(x, z) - 0.08f, z), sc, yaw);
            }
        // 雪道兩旁的旗子,每 20 公尺一對
        for (float z = z0; z < z0 + CHUNK - 0.1f; z += 20f)
        {
            if (Mathf.Abs(z - R) < 8f) continue;
            int col = (Mathf.RoundToInt(z / 20f) % 2 == 0) ? M_RED : M_BLUE;
            for (int s = -1; s <= 1; s += 2)
            {
                float x = Cx(z) + s * (TRACK + 0.7f);
                Vector3 p = new Vector3(x, H(x, z), z);
                mb.Box(M_DARK, p + Vector3.up * 0.8f, new Vector3(0.06f, 1.7f, 0.06f), 0);
                Vector3 a = p + Vector3.up * 1.6f, b = p + Vector3.up * 1.1f, d = p + new Vector3(-s * 0.7f, 1.35f, 0);
                mb.Tri(col, a, b, d, Vector3.back); mb.Tri(col, a, b, d, Vector3.forward);
            }
        }
        // 每 320 公尺一個橫幅拱門
        if (c > 0 && c % 8 == 0)
        {
            float z = z0 + 10f, cx = Cx(z);
            float yb = H(cx, z);
            for (int s = -1; s <= 1; s += 2)
            {
                float x = cx + s * (TRACK + 1.4f);
                mb.Box(M_DARK, new Vector3(x, H(x, z) + 2.8f, z), new Vector3(0.3f, 6.2f, 0.3f), 0);
            }
            mb.Box((c / 8) % 2 == 0 ? M_RED : M_BLUE, new Vector3(cx, yb + 5.4f, z), new Vector3((TRACK + 1.4f) * 2f, 1.1f, 0.12f), 0);
            mb.Box(M_SNOW, new Vector3(cx, yb + 6.02f, z), new Vector3((TRACK + 1.5f) * 2f, 0.16f, 0.4f), 0);
        }
        if (!mb.Empty) AddMesh(go, "Props", mb.Build(), propMats, true);
        return go;
    }

    static readonly string[] TREES = { "PineTree_Snow_1", "PineTree_Snow_2", "PineTree_Snow_3", "PineTree_Snow_4", "PineTree_Snow_5", "PineTree_Snow_2", "PineTree_Snow_3", "PineTree_Snow_4", "CommonTree_Snow_1", "CommonTree_Snow_3", "BirchTree_Dead_Snow_1", "BirchTree_Dead_Snow_3" };
    static readonly string[] BUILDINGS = { "House_1", "House_2", "House_3", "Inn", "Mill", "Bell_Tower", "Stable" };
    static readonly float[] BUILDING_H = { 7.5f, 7.5f, 5.5f, 8.5f, 11f, 12f, 6f };                 // 高度(公尺)
    static readonly string[] VPROPS = { "Well", "Cart", "Barrel", "Hay", "Bench_1", "Crate", "Bonfire_Lit" };
    static readonly float[] VPROP_H = { 2.6f, 1.9f, 1.1f, 1.2f, 0.8f, 0.9f, 0.9f };
    static readonly string[] ANIMALS = { "Deer", "Stag", "Fox", "Wolf", "Husky", "ShibaInu", "Deer" };
    static readonly float[] ANIMAL_H = { 1.9f, 2.4f, 0.85f, 1.05f, 0.9f, 0.75f, 1.9f };
    static readonly string[] SMALL = { "Bush_Snow_1", "Bush_Snow_2", "TreeStump_Snow", "WoodLog_Snow", "Rock_Snow_3", "Rock_Snow_5" };
    // 電動車:初代跑車、轎車、休旅車、皮卡
    static readonly string[] CARS = { "ev_roadster", "ev_roadster_red", "ev_sedan_s", "ev_sedan_s_black", "ev_sedan_3", "ev_sedan_3_silver", "ev_suv_x", "ev_suv_y", "ev_truck" };

    /// <summary>橫越雪道的賽車道:路面、賽車、兩端的隧道口、跳台前的黑白格旗拱門。</summary>
    void BuildRoad(int c, float R, GameObject go, MeshBuilder mb)
    {
        float cx = Cx(R);
        const int N = 27;                                      // x 從 -78 到 78,每 6 公尺一段
        var vs = new Vector3[N * 2]; var ns = new Vector3[N * 2]; var uv = new Vector2[N * 2]; var ts = new int[(N - 1) * 6];
        for (int i = 0; i < N; i++)
        {
            float x = -78f + i * 6f;
            vs[i * 2] = new Vector3(cx + x, Base(R - ROAD_HALF) + 0.07f, R - ROAD_HALF); vs[i * 2 + 1] = new Vector3(cx + x, Base(R + ROAD_HALF) + 0.07f, R + ROAD_HALF);
            ns[i * 2] = ns[i * 2 + 1] = Vector3.up;
            uv[i * 2] = new Vector2(x / 8f, 0); uv[i * 2 + 1] = new Vector2(x / 8f, 1);
            if (i < N - 1)
            {
                int t = i * 6, a = i * 2;
                ts[t] = a; ts[t + 1] = a + 1; ts[t + 2] = a + 3; ts[t + 3] = a; ts[t + 4] = a + 3; ts[t + 5] = a + 2;
            }
        }
        AddMesh(go, "Road", MakeMesh(vs, ns, uv, ts), new[] { roadMat }, false);

        var road = new Road { chunk = c, cx = cx };
        var rng = new System.Random((int)R + 5);
        for (int k = 0; k < 5; k++)
        {
            float dir = k % 2 == 1 ? -1 : 1;
            var car = new GameObject("Car");
            car.transform.SetParent(go.transform, false);
            if (dir < 0) car.transform.localRotation = Quaternion.Euler(0, 180f, 0);
            int paint = rng.Next(carPaint.Length); var cm = Models.Get(CARS[(Mathf.FloorToInt(R / ROAD_EVERY) * 5 + k * 2 + rng.Next(2)) % CARS.Length]);   // 每條路的車款都不太一樣
            if (cm != null) { var cb = new MeshBuilder(propMats.Length); cb.Model(cm, M_COUNT, Vector3.zero, 1f, 0); AddMesh(car, "Body", cb.Build(), propMats, true); }
            else AddMesh(car, "Body", CarMesh(), new[] { carPaint[paint], carDark }, true);
            road.cars.Add(new Car { tf = car.transform, dir = dir, v = 20f + (float)rng.NextDouble() * 12f, off = (float)rng.NextDouble() * 150f, zLane = R - dir * 2.1f });
        }
        roads.Add(road);

        for (int sd = -1; sd <= 1; sd += 2) mb.Box(M_DARK, new Vector3(cx + sd * 76f, Base(R) + 3f, R), new Vector3(9f, 8f, 14f), 0);
        if (Models.Loaded)                                     // 賽道設施:看台、帳篷、旗塔、燈柱、護欄
            for (int sd = -1; sd <= 1; sd += 2)
            {
                // 看台在下坡側,正面朝著滑下來的人
                mb.Model(Models.Get("grandStandCovered"), M_COUNT, new Vector3(cx + sd * 15f, Base(R + 10f) - 0.2f, R + 10f), 8f, 0);
                mb.Model(Models.Get("grandStand"), M_COUNT, new Vector3(cx + sd * 24.5f, Base(R + 10f) - 0.2f, R + 10f), 8f, 0);
                mb.Model(Models.Get("tent"), M_COUNT, new Vector3(cx + sd * 13f, Base(R - 9.5f) - 0.1f, R - 9.5f), 5f, 0);
                mb.Model(Models.Get("tentClosed"), M_COUNT, new Vector3(cx + sd * 19.5f, Base(R - 9.5f) - 0.1f, R - 9.5f), 5f, 0);
                for (int e = -1; e <= 1; e += 2)
                {
                    float ds = e * 6f;
                    mb.Model(Models.Get(e < 0 ? "bannerTowerRed" : "bannerTowerGreen"), M_COUNT, new Vector3(cx + sd * 7.6f, Base(R + ds), R + ds), 5f, 0);
                    foreach (float dx in new[] { 31f, 46f })
                        mb.Model(Models.Get("lightPostLarge"), M_COUNT, new Vector3(cx + sd * dx, Base(R + ds), R + ds), 9f, e < 0 ? Mathf.PI : 0);
                    for (int i = 0; i < 22; i++)
                        mb.Model(Models.Get(i % 2 == 1 ? "barrierWhite" : "barrierRed"), M_COUNT, new Vector3(cx + sd * (9.2f + i * 1.5f), Base(R + e * 5.3f), R + e * 5.3f), 6f, 0);
                }
            }
        float az = R - 17f, acx = Cx(az), ay = Base(az);
        for (int sd = -1; sd <= 1; sd += 2) mb.Box(M_DARK, new Vector3(acx + sd * 7.6f, ay + 3.2f, az), new Vector3(0.35f, 6.4f, 0.35f), 0);
        for (int i = 0; i < 12; i++)
            for (int j = 0; j < 2; j++)
                mb.Box((i + j) % 2 == 1 ? M_DARK : M_SNOW, new Vector3(acx - 6.9f + i * 1.254f, ay + 5.4f + j * 0.62f, az), new Vector3(1.254f, 0.62f, 0.12f), 0);
    }

    /// <summary>方程式賽車,車頭朝 +x。材質 0 = 車身顏色,1 = 黑色(輪胎、座艙、尾翼支架)。</summary>
    static Mesh CarMesh()
    {
        var mb = new MeshBuilder(2);
        mb.Box(0, new Vector3(0, 0.42f, 0), new Vector3(2.7f, 0.34f, 1.0f), 0);
        mb.Box(0, new Vector3(1.9f, 0.36f, 0), new Vector3(1.4f, 0.2f, 0.42f), 0);
        mb.Box(0, new Vector3(2.5f, 0.30f, 0), new Vector3(0.12f, 0.08f, 1.5f), 0);
        mb.Box(1, new Vector3(-0.1f, 0.72f, 0), new Vector3(0.8f, 0.3f, 0.6f), 0);
        mb.Box(0, new Vector3(-0.75f, 0.78f, 0), new Vector3(0.5f, 0.42f, 0.5f), 0);
        mb.Box(1, new Vector3(-1.45f, 0.8f, 0.45f), new Vector3(0.08f, 0.5f, 0.08f), 0);
        mb.Box(1, new Vector3(-1.45f, 0.8f, -0.45f), new Vector3(0.08f, 0.5f, 0.08f), 0);
        mb.Box(0, new Vector3(-1.5f, 1.05f, 0), new Vector3(0.5f, 0.06f, 1.4f), 0);
        foreach (float wx in new[] { 1.25f, -1.1f })
            for (int sd = -1; sd <= 1; sd += 2)
                mb.Box(1, new Vector3(wx, 0.34f, sd * 0.69f), new Vector3(0.66f, 0.66f, 0.3f), 0);
        return mb.Build();
    }

    void Pine(MeshBuilder mb, Vector3 p, float h, System.Random rng)
    {
        p.y -= 0.15f;
        float phase = (float)rng.NextDouble() * 6.28f;
        Vector3 lean = new Vector3((float)rng.NextDouble() - 0.5f, 0, (float)rng.NextDouble() - 0.5f) * h * 0.05f;
        int green = rng.Next(3) == 0 ? M_PINE2 : M_PINE;
        mb.Box(M_WOOD, p + Vector3.up * h * 0.12f, new Vector3(h * 0.06f, h * 0.26f, h * 0.06f), phase * 57f);
        for (int k = 0; k < 3; k++)
        {
            float by = h * (0.16f + 0.24f * k), r = h * 0.25f * (1f - 0.26f * k), th = h * (0.44f - 0.03f * k);
            Vector3 b = p + Vector3.up * by + lean * k;
            mb.Cone(green, b, r, th, 7, lean, phase + k * 0.5f);
            // 積雪:比樹枝稍微外面一點的小圓錐
            mb.Cone(M_SNOW, b + Vector3.up * th * 0.40f, r * 0.66f, th * 0.60f + h * 0.02f, 7, lean, phase + k * 0.5f + 0.2f);
        }
    }

    void Cabin(MeshBuilder mb, float x, float z, System.Random rng)
    {
        float y = H(x, z) - 0.3f;
        float yaw = (float)rng.NextDouble() * 60f - 30f;
        Quaternion q = Quaternion.Euler(0, yaw, 0);
        Vector3 c = new Vector3(x, y, z);
        float w = 5f, d = 4f, wall = 2.6f, roof = 1.8f;
        mb.Box(M_WOOD, c + Vector3.up * wall * 0.5f, new Vector3(w, wall, d), yaw);
        mb.Box(M_DARK, c + q * new Vector3(0, 1.0f, -d * 0.5f - 0.03f), new Vector3(0.9f, 2.0f, 0.08f), yaw);
        mb.Box(M_BLUE, c + q * new Vector3(1.5f, 1.5f, -d * 0.5f - 0.03f), new Vector3(0.8f, 0.7f, 0.08f), yaw);
        mb.Box(M_ROCK, c + q * new Vector3(-1.5f, wall + roof * 0.8f, 0.6f), new Vector3(0.6f, 1.6f, 0.6f), yaw);
        // 積雪的斜屋頂
        float ow = w * 0.5f + 0.5f, od = d * 0.5f + 0.5f;
        Vector3 e0 = c + q * new Vector3(-ow, wall - 0.1f, -od), e1 = c + q * new Vector3(ow, wall - 0.1f, -od);
        Vector3 e2 = c + q * new Vector3(ow, wall - 0.1f, od), e3 = c + q * new Vector3(-ow, wall - 0.1f, od);
        Vector3 r0 = c + q * new Vector3(-ow, wall + roof, 0), r1 = c + q * new Vector3(ow, wall + roof, 0);
        mb.Quad(M_SNOW, e0, e1, r1, r0, q * new Vector3(0, 1, -1));
        mb.Quad(M_SNOW, e3, e2, r1, r0, q * new Vector3(0, 1, 1));
        Vector3 w0 = c + q * new Vector3(-w * 0.5f, wall, -d * 0.5f), w1 = c + q * new Vector3(-w * 0.5f, wall, d * 0.5f);
        Vector3 w2 = c + q * new Vector3(w * 0.5f, wall, -d * 0.5f), w3 = c + q * new Vector3(w * 0.5f, wall, d * 0.5f);
        mb.Tri(M_WOOD, w0, w1, c + q * new Vector3(-w * 0.5f, wall + roof * 0.86f, 0), q * Vector3.left);
        mb.Tri(M_WOOD, w2, w3, c + q * new Vector3(w * 0.5f, wall + roof * 0.86f, 0), q * Vector3.right);
    }

    static Mesh MakeMesh(Vector3[] v, Vector3[] n, Vector2[] uv, int[] t)
    {
        var m = new Mesh();
        m.vertices = v; m.normals = n; m.uv = uv; m.triangles = t;
        m.RecalculateBounds();
        return m;
    }

    static void AddMesh(GameObject parent, string name, Mesh mesh, Material[] mats, bool castShadow)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent.transform, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterials = mats;
        mr.shadowCastingMode = castShadow ? ShadowCastingMode.On : ShadowCastingMode.Off;
        mr.receiveShadows = true;
    }
}
