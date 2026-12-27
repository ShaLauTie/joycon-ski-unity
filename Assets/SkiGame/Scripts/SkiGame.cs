using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Joy-Con 滑雪:三條雪道,傾斜換道,吃金幣、躲炸彈。
/// 不需要自己擺場景:按下 Play 就會自動建立所有東西。
/// </summary>
public class SkiGame : MonoBehaviour
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        // 關掉場景裡原有的攝影機、燈光,改用遊戲自己的
        foreach (var c in Resources.FindObjectsOfTypeAll<Camera>()) if (c.gameObject.scene.IsValid()) c.gameObject.SetActive(false);
        foreach (var l in Resources.FindObjectsOfTypeAll<Light>()) if (l.gameObject.scene.IsValid()) l.gameObject.SetActive(false);
        foreach (var a in Resources.FindObjectsOfTypeAll<AudioListener>()) if (a.gameObject.scene.IsValid()) a.enabled = false;
        new GameObject("SkiGame").AddComponent<SkiGame>();
    }

    enum Phase { Boot, CalibNeutral, CalibRight, Countdown, Playing, GameOver }
    const float START_SPEED = 16f, MAX_SPEED = 34f, CRUISE = 11f;
    const string KEY_SENS = "ski_sens", KEY_BEST = "ski_best", KEY_MODE = "ski_mode", KEY_STANCE = "ski_stance";
    bool board, goofy;                 // 單板模式、右腳在前
    string CalibKey { get { return board ? "ski_calib_board_v1" : "ski_calib_v1"; } }
    Transform boardBody, rider; TrailRenderer[] trails = new TrailRenderer[2];

    enum Kind { Coin, Bomb, Gem, Heart, Magnet, Shield, Ramp }
    class Item { public GameObject go; public Kind kind; public float x, z, h, spin; public bool used, wide; public Transform spark; }
    const float AIR_DUR = 1.15f, AIR_H = 2.8f, GATE = 320f;

    World world;
    JoyCon joy;
    Camera cam;
    Transform player, body;
    Renderer[] playerRenderers;
    ParticleSystem snowFx, sprayFx, coinFx, boomFx;
    AudioSource audioSrc; AudioClip coinClip, boomClip, jumpClip, powerClip, gateClip;
    GameObject coinProto, bombProto, gemProto, heartProto, magnetProto, shieldProto, bubble;
    Material[] rampMats;
    Rig skiRig, boardRig;
    AudioSource coinSrc, carveSrc, windSrc, musicSrc; AudioClip beepClip, goClip, overClip, landClip, startClip; bool muted; int lastBeep; bool zeroOnly; int wantRecal;   // wantRecal: 1 完整校正、2 只重抓回正
    float airH = AIR_H, lastRoad = -1f, warnedRoad = -1f; bool crossing; Material[] rampMatsWide; AudioClip warnClip, carClip;
    int combo, stage, jumps; float boostT, comboT, magnetT, air, airT = -1f, distAcc, nextGate, leanCur; bool shield;
    int Mult { get { return 1 + Mathf.Min(4, combo / 5); } }
    readonly List<Item> items = new List<Item>();

    Phase phase = Phase.Boot;
    float phaseT;
    string notice = ""; float noticeT;
    bool averaging;
    Vector3 calG0, calBias;

    float pz = 0, laneX = 0, laneVel = 0, speed = CRUISE;
    int lane = 1;
    int score, coins, lives = 3, best;
    float invuln, shake, playT;
    float nextRowZ; int coinLane = 1, coinRun, rowIndex;
    float sens = 5f;          // 換道門檻(度)
    float tilt;               // 目前傾斜角(度),往右為正
    bool usingJoy;

    Font font; GUIStyle big, mid, small, btn;

    // ======================== 啟動 ========================
    void Awake()
    {
        Application.targetFrameRate = 120;
        sens = PlayerPrefs.GetFloat(KEY_SENS, 5f);
        best = PlayerPrefs.GetInt(KEY_BEST, 0);

        world = new World(transform);
        BuildCamera();
        BuildPlayer();
        BuildEffects();
        BuildProtos();
        BuildAudio();
        world.Update(new Vector3(0, World.Base(0), 0), true);

        joy = new JoyCon();
        board = PlayerPrefs.GetInt(KEY_MODE, 0) == 1; goofy = PlayerPrefs.GetInt(KEY_STANCE, 0) == 1;
        ApplyMode();
        joy.Start();
        PlaceAll(0f);
    }

    /// <summary>雙板 / 單板。單板的校正另外存,因為傾斜方向不同(前後 vs 左右)。</summary>
    void ApplyMode()
    {
        body.gameObject.SetActive(!board); boardBody.gameObject.SetActive(board);
        rider.localRotation = Quaternion.Euler(0, goofy ? -90 : 90, 0);
        rider.localScale = new Vector3(goofy ? -1 : 1, 1, 1);
        var c = new JoyCon.Calib();
        var saved = PlayerPrefs.GetString(CalibKey, "");
        if (saved.Length > 0) { try { c = JsonUtility.FromJson<JoyCon.Calib>(saved); } catch (System.Exception) { c = new JoyCon.Calib(); } }
        joy.Calibration = c;
        for (int i = 0; i < 2; i++)
        {
            float off = board ? 0.05f : 0.27f;
            trails[i].transform.localPosition = new Vector3((i == 0 ? -1 : 1) * off, 0.04f, -0.7f);
            trails[i].startWidth = trails[i].endWidth = board ? 0.18f : 0.13f;
            trails[i].Clear();
        }
    }

    void SetMode(bool toBoard)
    {
        if (toBoard == board) return;
        board = toBoard; PlayerPrefs.SetInt(KEY_MODE, board ? 1 : 0); PlayerPrefs.Save();
        ApplyMode(); ClearItems(); Go(Phase.Boot); phaseT = 3f;
    }

    void SetStance(bool toGoofy)
    {
        goofy = toGoofy; PlayerPrefs.SetInt(KEY_STANCE, goofy ? 1 : 0); PlayerPrefs.Save();
        ApplyMode();
    }

    void OnDestroy() { if (joy != null) joy.Stop(); }
    void OnApplicationQuit() { if (joy != null) joy.Stop(); }

    void BuildCamera()
    {
        var go = new GameObject("Camera");
        go.transform.SetParent(transform, false);
        go.tag = "MainCamera";
        cam = go.AddComponent<Camera>();
        cam.fieldOfView = 62; cam.nearClipPlane = 0.2f; cam.farClipPlane = 1600f;
        cam.clearFlags = CameraClearFlags.Skybox;
        cam.allowHDR = true;
        go.AddComponent<AudioListener>();
    }

    GameObject Part(PrimitiveType type, Transform parent, Vector3 pos, Vector3 scale, Vector3 euler, Material mat)
    {
        var go = GameObject.CreatePrimitive(type);
        var col = go.GetComponent<Collider>(); if (col != null) Destroy(col);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos; go.transform.localScale = scale; go.transform.localEulerAngles = euler;
        go.GetComponent<Renderer>().sharedMaterial = mat;
        return go;
    }

    void BuildPlayer()
    {
        player = new GameObject("Skier").transform;
        player.SetParent(transform, false);
        body = new GameObject("Body").transform;
        body.SetParent(player, false);
        body.localScale = Vector3.one * 1.6f;
        boardBody = new GameObject("BoardBody").transform;
        boardBody.SetParent(player, false);
        boardBody.localScale = Vector3.one * 1.6f;
        rider = new GameObject("Rider").transform;
        rider.SetParent(boardBody, false);
        skiRig = new Rig(body, false);
        boardRig = new Rig(rider, true);
        playerRenderers = player.GetComponentsInChildren<Renderer>(true);

        // 雪板在雪上留下的痕跡
        var trailMat = Mats.Unlit(Color.white);
        for (int s = -1; s <= 1; s += 2)
        {
            var t = new GameObject("Trail");
            t.transform.SetParent(player, false);
            t.transform.localPosition = new Vector3(s * 0.17f, 0.04f, -0.7f);
            t.transform.localRotation = Quaternion.LookRotation(Vector3.up, Vector3.forward);
            var tr = t.AddComponent<TrailRenderer>();
            tr.alignment = LineAlignment.TransformZ;
            tr.time = 1.6f; tr.startWidth = 0.13f; tr.endWidth = 0.13f; tr.minVertexDistance = 0.4f;
            tr.sharedMaterial = trailMat;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(new Color(0.62f, 0.72f, 0.88f), 0), new GradientColorKey(new Color(0.62f, 0.72f, 0.88f), 1) },
                      new[] { new GradientAlphaKey(0.75f, 0), new GradientAlphaKey(0f, 1) });
            tr.colorGradient = g;
            tr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            trails[s < 0 ? 0 : 1] = tr;
        }
    }

    ParticleSystem MakeFx(string name, Transform parent, Material mat, bool loop)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.loop = loop; main.playOnAwake = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        var em = ps.emission; em.rateOverTime = 0;
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return ps;
    }

    static Gradient Fade(Color a, Color b)
    {
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(a, 0), new GradientColorKey(b, 1) },
                  new[] { new GradientAlphaKey(1, 0), new GradientAlphaKey(1, 0.5f), new GradientAlphaKey(0, 1) });
        return g;
    }

    void BuildEffects()
    {
        var dot = Mats.Unlit(Color.white, Mats.DotTexture());

        // 飄雪
        snowFx = MakeFx("Snowfall", transform, dot, true);
        {
            var main = snowFx.main;
            main.startLifetime = 5f; main.startSpeed = 0f; main.maxParticles = 4000;
            main.startSize = new ParticleSystem.MinMaxCurve(0.05f, 0.13f);
            main.startColor = new Color(1, 1, 1, 0.9f);
            var em = snowFx.emission; em.rateOverTime = 520;
            var sh = snowFx.shape; sh.shapeType = ParticleSystemShapeType.Box; sh.scale = new Vector3(70, 2, 120);
            var vel = snowFx.velocityOverLifetime; vel.enabled = true; vel.space = ParticleSystemSimulationSpace.World;
            vel.x = new ParticleSystem.MinMaxCurve(-1.6f, 0.4f);
            vel.y = new ParticleSystem.MinMaxCurve(-4.5f, -3f);
            vel.z = new ParticleSystem.MinMaxCurve(-0.5f, 0.5f);
            snowFx.Play();
        }
        // 雪板揚起的雪霧
        sprayFx = MakeFx("Spray", player, dot, true);
        {
            sprayFx.transform.localPosition = new Vector3(0, 0.1f, -0.6f);
            sprayFx.transform.localRotation = Quaternion.Euler(-150, 0, 0);
            var main = sprayFx.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.35f, 0.7f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(2f, 5f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.18f, 0.5f);
            main.startColor = new Color(1, 1, 1, 0.75f); main.maxParticles = 600; main.gravityModifier = 0.5f;
            var sh = sprayFx.shape; sh.shapeType = ParticleSystemShapeType.Cone; sh.angle = 24; sh.radius = 0.25f;
            var col = sprayFx.colorOverLifetime; col.enabled = true; col.color = Fade(Color.white, Color.white);
            var size = sprayFx.sizeOverLifetime; size.enabled = true; size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0, 0.6f, 1, 1.8f));
            sprayFx.Play();
        }
        // 吃到金幣的星星
        coinFx = MakeFx("CoinFx", transform, dot, false);
        {
            var main = coinFx.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.3f, 0.6f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(2f, 6f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.1f, 0.26f);
            main.startColor = new Color(1f, 0.86f, 0.25f); main.maxParticles = 300;
            var sh = coinFx.shape; sh.shapeType = ParticleSystemShapeType.Sphere; sh.radius = 0.3f;
            var col = coinFx.colorOverLifetime; col.enabled = true; col.color = Fade(new Color(1f, 0.95f, 0.6f), new Color(1f, 0.7f, 0.1f));
        }
        // 炸彈:火花與煙,不會整個畫面閃
        boomFx = MakeFx("BoomFx", transform, dot, false);
        {
            var main = boomFx.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.4f, 0.9f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(3f, 10f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.3f, 1.0f);
            main.maxParticles = 400; main.gravityModifier = 0.3f;
            var sh = boomFx.shape; sh.shapeType = ParticleSystemShapeType.Sphere; sh.radius = 0.4f;
            var col = boomFx.colorOverLifetime; col.enabled = true; col.color = Fade(new Color(1f, 0.75f, 0.2f), new Color(0.2f, 0.2f, 0.22f));
        }
    }

    void BuildProtos()
    {
        var hidden = new GameObject("Protos").transform;
        hidden.SetParent(transform, false);

        coinProto = new GameObject("Coin");
        coinProto.transform.SetParent(hidden, false);
        var gold = Mats.Lit(new Color(1f, 0.78f, 0.12f), 0.85f, 0.9f, null, new Color(0.55f, 0.36f, 0.02f));
        var goldRim = Mats.Lit(new Color(0.92f, 0.62f, 0.08f), 0.8f, 0.9f, null, new Color(0.4f, 0.24f, 0.0f));
        Part(PrimitiveType.Cylinder, coinProto.transform, Vector3.zero, new Vector3(0.78f, 0.05f, 0.78f), new Vector3(90, 0, 0), goldRim);
        Part(PrimitiveType.Cylinder, coinProto.transform, Vector3.zero, new Vector3(0.60f, 0.07f, 0.60f), new Vector3(90, 0, 0), gold);
        coinProto.SetActive(false);

        bombProto = new GameObject("Bomb");
        bombProto.transform.SetParent(hidden, false);
        var black = Mats.Lit(new Color(0.07f, 0.07f, 0.09f), 0.75f, 0.3f);
        var cap = Mats.Lit(new Color(0.45f, 0.45f, 0.48f), 0.6f, 0.8f);
        var rope = Mats.Lit(new Color(0.75f, 0.62f, 0.42f), 0.1f);
        var spark = Mats.Lit(new Color(1f, 0.4f, 0.1f), 0.5f, 0f, null, new Color(3f, 0.9f, 0.1f));
        Part(PrimitiveType.Sphere, bombProto.transform, new Vector3(0, 0.48f, 0), Vector3.one * 0.95f, Vector3.zero, black);
        Part(PrimitiveType.Cylinder, bombProto.transform, new Vector3(0, 0.97f, 0), new Vector3(0.26f, 0.07f, 0.26f), Vector3.zero, cap);
        Part(PrimitiveType.Cylinder, bombProto.transform, new Vector3(0.06f, 1.14f, 0), new Vector3(0.05f, 0.13f, 0.05f), new Vector3(0, 0, -25), rope);
        Part(PrimitiveType.Sphere, bombProto.transform, new Vector3(0.12f, 1.27f, 0), Vector3.one * 0.16f, Vector3.zero, spark).name = "Spark";
        bombProto.SetActive(false);

        // 寶石、愛心、磁鐵、護盾
        gemProto = new GameObject("Gem"); gemProto.transform.SetParent(hidden, false);
        Part(PrimitiveType.Cube, gemProto.transform, Vector3.zero, new Vector3(0.5f, 0.5f, 0.5f), new Vector3(35.26f, 45f, 0), Mats.Lit(new Color(0.2f, 0.88f, 1f), 0.9f, 0.2f, null, new Color(0.05f, 0.5f, 0.7f)));
        gemProto.SetActive(false);

        heartProto = new GameObject("Heart"); heartProto.transform.SetParent(hidden, false);
        var red = Mats.Lit(new Color(1f, 0.2f, 0.33f), 0.8f, 0f, null, new Color(0.5f, 0.03f, 0.1f));
        Part(PrimitiveType.Cube, heartProto.transform, new Vector3(0, -0.05f, 0), new Vector3(0.42f, 0.42f, 0.22f), new Vector3(0, 0, 45), red);
        Part(PrimitiveType.Sphere, heartProto.transform, new Vector3(-0.15f, 0.10f, 0), new Vector3(0.44f, 0.44f, 0.24f), Vector3.zero, red);
        Part(PrimitiveType.Sphere, heartProto.transform, new Vector3(0.15f, 0.10f, 0), new Vector3(0.44f, 0.44f, 0.24f), Vector3.zero, red);
        heartProto.SetActive(false);

        magnetProto = new GameObject("Magnet"); magnetProto.transform.SetParent(hidden, false);
        var magRed = Mats.Lit(new Color(0.9f, 0.13f, 0.13f), 0.7f, 0.2f, null, new Color(0.4f, 0.03f, 0.03f));
        var magTip = Mats.Lit(new Color(0.96f, 0.96f, 0.98f), 0.6f);
        Part(PrimitiveType.Cube, magnetProto.transform, new Vector3(0, -0.22f, 0), new Vector3(0.74f, 0.2f, 0.2f), Vector3.zero, magRed);
        for (int sd = -1; sd <= 1; sd += 2)
        {
            Part(PrimitiveType.Cube, magnetProto.transform, new Vector3(sd * 0.27f, 0.02f, 0), new Vector3(0.2f, 0.42f, 0.2f), Vector3.zero, magRed);
            Part(PrimitiveType.Cube, magnetProto.transform, new Vector3(sd * 0.27f, 0.31f, 0), new Vector3(0.2f, 0.16f, 0.2f), Vector3.zero, magTip);
        }
        magnetProto.SetActive(false);

        shieldProto = new GameObject("ShieldItem"); shieldProto.transform.SetParent(hidden, false);
        Part(PrimitiveType.Sphere, shieldProto.transform, Vector3.zero, Vector3.one * 0.8f, Vector3.zero, Mats.Lit(new Color(0.35f, 0.7f, 1f), 0.9f, 0.1f, null, new Color(0.08f, 0.25f, 0.6f)));
        Part(PrimitiveType.Cube, shieldProto.transform, Vector3.zero, new Vector3(0.9f, 0.12f, 0.12f), Vector3.zero, magTip);
        Part(PrimitiveType.Cube, shieldProto.transform, Vector3.zero, new Vector3(0.12f, 0.9f, 0.12f), Vector3.zero, magTip);
        shieldProto.SetActive(false);

        // 玩家身上的護盾泡泡
        bubble = Part(PrimitiveType.Sphere, player, new Vector3(0, 1.1f, 0), Vector3.one * 2.6f, Vector3.zero, Mats.Unlit(new Color(0.4f, 0.72f, 1f, 0.28f)));
        bubble.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        bubble.SetActive(false);

        rampMatsWide = new[] { Mats.Lit(new Color(0.9f, 0.1f, 0.1f), 0.4f), Mats.Lit(Color.white, 0.4f), Mats.Lit(new Color(0.16f, 0.22f, 0.36f), 0.3f) };
        rampMats = new[] { Mats.Lit(new Color(1f, 0.5f, 0.08f), 0.4f), Mats.Lit(Color.white, 0.4f), Mats.Lit(new Color(0.16f, 0.22f, 0.36f), 0.3f) };
    }

    void BuildAudio()
    {
        const int SR = 44100;
        audioSrc = gameObject.AddComponent<AudioSource>(); audioSrc.playOnAwake = false;
        coinSrc = gameObject.AddComponent<AudioSource>(); coinSrc.playOnAwake = false;
        muted = PlayerPrefs.GetInt("ski_mute", 0) == 1; AudioListener.volume = muted ? 0f : 1f;

        // 金幣:清脆的「叮叮」(兩個正弦波)
        var a = new float[SR * 4 / 10];
        for (int i = 0; i < a.Length; i++)
        {
            float t = i / (float)SR, f = t < 0.07f ? 988f : 1319f;
            a[i] = (Mathf.Sin(t * f * Mathf.PI * 2) * 0.3f + Mathf.Sin(t * f * 2 * Mathf.PI * 2) * 0.1f) * Mathf.Exp(-t * 9f);
        }
        coinClip = AudioClip.Create("coin", a.Length, 1, SR, false); coinClip.SetData(a, 0);
        var b = new float[SR * 7 / 10];
        var rng = new System.Random(3); float lp = 0;
        for (int i = 0; i < b.Length; i++)
        {
            float t = i / (float)SR;
            lp = Mathf.Lerp(lp, (float)rng.NextDouble() * 2 - 1, 0.12f);
            b[i] = (lp * 1.6f + Mathf.Sin(t * 70f * Mathf.PI * 2) * 0.6f) * Mathf.Exp(-t * 6f) * 0.6f;
        }
        boomClip = AudioClip.Create("boom", b.Length, 1, SR, false); boomClip.SetData(b, 0);
        jumpClip = Tone("jump", new[] { 392f, 523f, 784f }, 0.06f);
        warnClip = Tone("warn", new[] { 880f, 660f, 880f, 660f }, 0.12f);
        carClip = Tone("car", new[] { 240f, 200f, 150f, 110f, 90f }, 0.12f);
        powerClip = Tone("power", new[] { 523f, 784f, 1047f }, 0.07f);
        gateClip = Tone("gate", new[] { 523f, 659f, 784f, 1047f }, 0.09f);
        beepClip = Tone("beep", new[] { 587f }, 0.1f);
        goClip = Tone("go", new[] { 880f }, 0.1f);
        startClip = Tone("start", new[] { 523f, 784f, 1047f }, 0.08f);
        overClip = Tone("over", new[] { 523f, 415f, 330f, 262f }, 0.16f);

        // 落地的悶響、持續的刮雪聲與風聲:都由雜訊濾出來
        landClip = NoiseClip("land", 0.25f, 0.07f, 0f, true, 5);
        carveSrc = Loop(NoiseClip("carve", 2f, 0.45f, 0.25f, false, 7));
        windSrc = Loop(NoiseClip("wind", 2f, 0.05f, 0f, false, 11));
        musicSrc = Loop(MusicLoop());
    }

    AudioSource Loop(AudioClip clip)
    {
        var src = gameObject.AddComponent<AudioSource>();
        src.clip = clip; src.loop = true; src.volume = 0f; src.Play();
        return src;
    }

    /// <summary>濾過的雜訊。lowpass 越小越悶;highpass 大於 0 會去掉低頻(刮雪的沙沙聲)。</summary>
    static AudioClip NoiseClip(string name, float seconds, float lowpass, float highpass, bool decay, int seed)
    {
        const int SR = 44100;
        int n = (int)(SR * seconds); var d = new float[n];
        var rng = new System.Random(seed); float lp = 0, lp2 = 0, hp = 0, peak = 1e-4f;
        for (int i = 0; i < n; i++)
        {
            float x = (float)rng.NextDouble() * 2 - 1;
            lp += (x - lp) * lowpass; lp2 += (lp - lp2) * lowpass;
            float y = lp2;
            if (highpass > 0) { hp += (y - hp) * highpass; y -= hp; }
            if (decay) { float k = 1f - i / (float)n; y *= k * k; }
            d[i] = y; peak = Mathf.Max(peak, Mathf.Abs(y));
        }
        int fade = decay ? 0 : SR / 10;                  // 循環用的聲音:頭尾交叉淡化,接起來沒有喀聲
        for (int i = 0; i < fade; i++) { float k = i / (float)fade; d[i] = d[i] * k + d[n - fade + i] * (1 - k); }
        int len = n - fade; var o = new float[len];
        for (int i = 0; i < len; i++) o[i] = d[i] / peak * 0.8f;
        var c = AudioClip.Create(name, len, 1, SR, false); c.SetData(o, 0);
        return c;
    }

    /// <summary>背景音樂:C–G–Am–F 的輕快循環(低音、琶音、長音、鼓),預先算成一段可循環的聲音。</summary>
    static AudioClip MusicLoop()
    {
        const int SR = 44100; const float BPM = 116f;
        float stepT = 60f / BPM / 4f; int n = (int)(SR * stepT * 64); var d = new float[n];
        float[] roots = { 65.41f, 49.00f, 55.00f, 43.65f };
        float[][] tri = { new[] { 523.25f, 659.25f, 783.99f }, new[] { 493.88f, 587.33f, 783.99f }, new[] { 523.25f, 659.25f, 880.00f }, new[] { 523.25f, 698.46f, 880.00f } };
        int[] arp = { 0, 1, 2, 1, 0, 2, 1, 2 };
        var rng = new System.Random(21);
        // type: 0 三角波、1 方波、2 正弦波、3 大鼓、4 腳踏鈸
        System.Action<int, float, float, float, float> add = (type, f, t0, dur, vol) =>
        {
            int start = (int)(t0 * SR), count = (int)((dur + 0.05f) * SR); float ph = 0, prev = 0;
            for (int i = 0; i < count; i++)
            {
                float t = i / (float)SR, env = Mathf.Min(1f, t / 0.01f) * Mathf.Exp(-t * 5f / dur), w;
                float freq = type == 3 ? Mathf.Lerp(150f, 45f, Mathf.Clamp01(t / 0.12f)) : f;
                ph += freq / SR; float fr = ph - Mathf.Floor(ph);
                if (type == 0) w = Mathf.Abs(fr * 4f - 2f) - 1f;
                else if (type == 1) w = fr < 0.5f ? 1f : -1f;
                else if (type == 4) { float r = (float)rng.NextDouble() * 2 - 1; w = r - prev; prev = r; }
                else w = Mathf.Sin(ph * Mathf.PI * 2);
                d[(start + i) % n] += w * env * vol;       // 尾音繞回開頭,循環時不會斷
            }
        };
        for (int st = 0; st < 64; st++)
        {
            int ch = st / 16, s16 = st % 16; float t0 = st * stepT;
            if (s16 == 0 || s16 == 6 || s16 == 8 || s16 == 14) add(0, roots[ch] * 2, t0, 0.3f, 0.5f);
            if (s16 % 2 == 0) add(1, tri[ch][arp[s16 / 2]], t0, 0.16f, 0.07f);
            if (s16 == 0) add(2, tri[ch][0] / 2, t0, stepT * 15, 0.12f);
            if (s16 % 8 == 0) add(3, 0, t0, 0.16f, 0.5f);
            if (s16 % 4 == 2) add(4, 0, t0, 0.04f, 0.10f);
        }
        float peak = 1e-4f; for (int i = 0; i < n; i++) peak = Mathf.Max(peak, Mathf.Abs(d[i]));
        for (int i = 0; i < n; i++) d[i] = d[i] / peak * 0.9f;
        var c = AudioClip.Create("music", n, 1, SR, false); c.SetData(d, 0);
        return c;
    }

    void SetMuted(bool m) { muted = m; AudioListener.volume = m ? 0f : 1f; PlayerPrefs.SetInt("ski_mute", m ? 1 : 0); PlayerPrefs.Save(); }

    void UpdateAudio(float dt)
    {
        float k = Mathf.Clamp01(speed / MAX_SPEED), f = 1f - Mathf.Exp(-8f * dt); bool airborne = air > 0.2f;
        carveSrc.volume = Mathf.Lerp(carveSrc.volume, airborne ? 0f : 0.05f + 0.16f * k + Mathf.Min(0.25f, Mathf.Abs(laneVel) * 0.035f), f);
        carveSrc.pitch = 0.8f + 0.5f * k;
        windSrc.volume = Mathf.Lerp(windSrc.volume, 0.08f + 0.35f * k + (airborne ? 0.25f : 0f), f);
        musicSrc.volume = Mathf.Lerp(musicSrc.volume, phase == Phase.Playing ? 0.35f : 0.15f, 1f - Mathf.Exp(-2.5f * dt));
        // 倒數嗶聲
        if (phase == Phase.Countdown || phase == Phase.CalibNeutral || phase == Phase.CalibRight)
        {
            int n = Mathf.Clamp(Mathf.CeilToInt(5f - phaseT), 1, 5);
            if (n != lastBeep) { lastBeep = n; audioSrc.PlayOneShot(n == 1 ? goClip : beepClip, 0.6f); }
        }
        else lastBeep = 0;
    }

    static AudioClip Tone(string name, float[] freqs, float step)
    {
        const int SR = 44100;
        float len = freqs.Length * step + 0.3f;
        var d = new float[(int)(SR * len)];
        float ph = 0;
        for (int i = 0; i < d.Length; i++)
        {
            float t = i / (float)SR;
            float f = freqs[Mathf.Min(freqs.Length - 1, (int)(t / step))];
            ph += f / SR;
            d[i] = (Mathf.Abs(Mathf.Repeat(ph, 1f) * 4f - 2f) - 1f) * Mathf.Exp(-t * 5f) * 0.3f;      // 三角波
        }
        var c = AudioClip.Create(name, d.Length, 1, SR, false); c.SetData(d, 0);
        return c;
    }

    // ======================== 每個畫格 ========================
    void Update()
    {
        float dt = Mathf.Min(Time.deltaTime, 0.05f);
        phaseT += dt; if (noticeT > 0) noticeT -= dt;

        bool kl, kr, kRestart, kRecal;
        bool kMode, kStance, kMute;
        ReadKeys(out kl, out kr, out kRestart, out kRecal, out kMode, out kStance, out kMute);
        if (kMute) SetMuted(!muted);
        UpdateAudio(dt);
        if (kMode) SetMode(!board);
        if (kStance && board) SetStance(!goofy);

        var calib = joy.Calibration;
        usingJoy = joy.Streaming && calib.valid;
        tilt = usingJoy ? joy.Angle * (board && goofy ? -1f : 1f) : 0f;

        UpdatePhase(calib, kRestart, kRecal);

        // ---- 換道 ----
        bool control = phase == Phase.Playing || phase == Phase.Countdown;
        if (control)
        {
            if (kl || kr) lane = kl && !kr ? 0 : (kr && !kl ? 2 : 1);
            else if (usingJoy)
            {
                if (tilt > sens) lane = 2;
                else if (tilt < -sens) lane = 0;
                else if (Mathf.Abs(tilt) < sens * 0.6f) lane = 1;      // 留一點緩衝,避免在邊界來回跳
            }
            else lane = 1;
        }
        else lane = 1;

        // ---- 前進 ----
        float targetSpeed = CRUISE;
        float steep = World.Steepness(pz); if (boostT > 0) boostT -= dt;
        if (phase == Phase.Playing) { playT += dt; targetSpeed = Mathf.Min(MAX_SPEED, START_SPEED + playT * 0.22f) + steep * 8f + (boostT > 0 ? 6f : 0f); }   // 陡坡與跳台落地會加速
        else if (phase == Phase.GameOver) targetSpeed = 5f;
        else targetSpeed += steep * 4f;
        float rate = speed > targetSpeed ? (phase == Phase.Playing ? 5f : 14f) : 5f + steep * 10f + (boostT > 0 ? 14f : 0f);
        speed = Mathf.MoveTowards(speed, targetSpeed, rate * dt);
        pz += speed * dt;
        laneX = Mathf.SmoothDamp(laneX, (lane - 1) * World.LANE, ref laneVel, 0.11f, 60f, dt);

        if (phase == Phase.Playing)
        {
            while (nextRowZ < pz + 150f) SpawnRow();
            if (invuln > 0) invuln -= dt;
        }
        float curX = World.Cx(pz) + laneX;
        UpdateRun(dt, new Vector3(curX, World.H(curX, pz), pz));
        UpdateItems(dt);
        PlaceAll(dt);
        world.Update(player.position, false);
    }

    void UpdatePhase(JoyCon.Calib calib, bool kRestart, bool kRecal)
    {
        if (kRecal) wantRecal = 1;
        if (ZeroKey()) wantRecal = 2;
        if (wantRecal != 0)
        {
            // 重新校正。只重抓「回正」是給 Joy-Con 一開始放歪時用的,傾斜方向沿用上次的
            if (!joy.Streaming) Notice("Joy-Con 還沒連線,無法校正");
            else { zeroOnly = wantRecal == 2 && calib.valid; Go(Phase.CalibNeutral); ClearItems(); }
            wantRecal = 0;
        }
        // 遊戲途中才連上、而且還沒校正過:先校正
        if ((phase == Phase.Countdown || phase == Phase.Playing) && joy.Streaming && !calib.valid) { Go(Phase.CalibNeutral); ClearItems(); }
        // 校正途中斷線:回到等待
        if ((phase == Phase.CalibNeutral || phase == Phase.CalibRight) && !joy.Streaming) Go(Phase.Boot);

        switch (phase)
        {
            case Phase.Boot:
                if (joy.Streaming)
                {
                    if (calib.valid) { Notice("沿用上次的校正 ✅"); Go(Phase.Countdown); }
                    else Go(Phase.CalibNeutral);
                }
                else if (phaseT > 4f) { Go(Phase.Countdown); }
                break;

            case Phase.CalibNeutral:
                if (phaseT > 2f && !averaging) { joy.BeginAverage(); averaging = true; }
                if (phaseT >= 5f)
                {
                    Vector3 g, w; int n = joy.EndAverage(out g, out w);
                    if (n < 60 || g.magnitude < 0.5f) { Notice("沒收到感測器資料,再試一次"); Go(Phase.CalibNeutral); break; }
                    if (zeroOnly && calib.valid)
                    {
                        calib.g0 = g; calib.bias = w; joy.Calibration = calib;
                        PlayerPrefs.SetString(CalibKey, JsonUtility.ToJson(calib)); PlayerPrefs.Save();
                        zeroOnly = false; Notice("已把現在的姿勢設為回正 ✅"); Go(Phase.Countdown); break;
                    }
                    calG0 = g; calBias = w;
                    joy.BeginIntegral(calBias);
                    Go(Phase.CalibRight);
                }
                break;

            case Phase.CalibRight:
                if (phaseT > 3.5f && !averaging) { joy.BeginAverage(); averaging = true; }
                if (phaseT >= 5f)
                {
                    Vector3 g, w; joy.EndAverage(out g, out w);
                    JoyCon.Calib c; float deg;
                    if (JoyCon.MakeCalib(calG0, g, calBias, joy.Integral, out c, out deg))
                    {
                        joy.Calibration = c;
                        PlayerPrefs.SetString(CalibKey, JsonUtility.ToJson(c)); PlayerPrefs.Save();
                        Notice("校正完成 ✅(量到 " + Mathf.RoundToInt(deg) + "°),之後不用再校正");
                        Go(Phase.Countdown);
                    }
                    else
                    {
                        Notice("只量到 " + Mathf.RoundToInt(deg) + "°,請傾斜多一點再試一次");
                        joy.BeginIntegral(calBias);
                        Go(Phase.CalibRight);
                    }
                }
                break;

            case Phase.Countdown:
                if (phaseT >= 5f) StartRun();
                break;

            case Phase.Playing:
                if (kRestart) StartRun();
                break;

            case Phase.GameOver:
                if (phaseT >= 5f || kRestart) StartRun();
                break;
        }
    }

    void Go(Phase p) { phase = p; phaseT = 0; averaging = false; }
    void Notice(string s) { notice = s; noticeT = 4f; }

    void StartRun()
    {
        ClearItems();
        score = 0; coins = 0; lives = 3; playT = 0; invuln = 0;
        coinLane = 1; coinRun = 0; rowIndex = 0;
        nextRowZ = pz + 70f;
        airH = AIR_H; crossing = false; lastRoad = -1f; warnedRoad = -1f; boostT = 0; combo = 0; comboT = 0; magnetT = 0; shield = false; air = 0; airT = -1f; stage = 0; distAcc = 0; jumps = 0;
        nextGate = (Mathf.Floor((pz - 10f) / GATE) + 1) * GATE + 10f;
        audioSrc.PlayOneShot(startClip, 0.7f);
        Go(Phase.Playing);
    }

    void ClearItems()
    {
        foreach (var it in items) Remove(it);
        items.Clear();
    }

    void Remove(Item it)
    {
        if (it.kind == Kind.Ramp) { var mf = it.go.GetComponent<MeshFilter>(); if (mf != null) Destroy(mf.sharedMesh); }
        Destroy(it.go);
    }

    // ======================== 金幣、炸彈、道具、跳台 ========================
    Kind PickPower()
    {
        float r = Random.value;
        if (lives < 3 && r < 0.3f) return Kind.Heart;
        if (r < 0.55f) return Kind.Magnet;
        if (r < 0.8f && !shield) return Kind.Shield;
        return Kind.Gem;
    }

    void SpawnRow()
    {
        float z = nextRowZ;
        // 賽車道:前方放一整排跳台(三道都能跳),賽車道前後不放其他東西
        float R = World.ROAD_AT + World.ROAD_EVERY * Mathf.Ceil((z - 14f - World.ROAD_AT) / World.ROAD_EVERY);
        if (z > R - 26f)
        {
            if (lastRoad != R) { lastRoad = R; AddItem(Kind.Ramp, 1, R - 10.8f, 0, true); }
            nextRowZ = R + 16f; return;
        }
        if (coinRun <= 0)
        {
            coinLane = Mathf.Clamp(coinLane + Random.Range(-1, 2), 0, 2);
            coinRun = Random.Range(3, 7);
        }
        coinRun--;
        float diff = Mathf.InverseLerp(0, 90f, playT);
        if (rowIndex > 3 && rowIndex % 5 == 4) AddItem(Kind.Ramp, coinLane, z, 0);       // 跳台那一排不放炸彈
        else
        {
            AddItem(rowIndex > 2 && rowIndex % 7 == 3 ? PickPower() : Kind.Coin, coinLane, z, 0);
            if (rowIndex % 2 == 1 && Random.value < Mathf.Lerp(0.35f, 0.75f, diff))
            {
                int a = (coinLane + 1 + Random.Range(0, 2)) % 3;      // 炸彈一定不會放在金幣那一道
                AddItem(Kind.Bomb, a, z, 0);
                if (Random.value < Mathf.Lerp(0.1f, 0.45f, diff)) AddItem(Kind.Bomb, 3 - a - coinLane, z, 0);
            }
        }
        rowIndex++;
        nextRowZ += Mathf.Max(9f, speed * 0.5f);
    }

    void AddItem(Kind kind, int ln, float z, float h, bool wide = false)
    {
        var it = new Item { kind = kind, z = z, h = h, wide = wide };
        it.x = World.Cx(z) + (ln - 1) * World.LANE;
        if (kind == Kind.Ramp) it.go = BuildRamp(it.x, z, wide ? 4.3f : 1.25f);
        else
        {
            GameObject proto = kind == Kind.Bomb ? bombProto : kind == Kind.Gem ? gemProto : kind == Kind.Heart ? heartProto
                             : kind == Kind.Magnet ? magnetProto : kind == Kind.Shield ? shieldProto : coinProto;
            it.go = Instantiate(proto, transform);
            it.go.transform.position = new Vector3(it.x, World.H(it.x, z) + (kind == Kind.Bomb ? 0f : 0.95f) + h, z);
            it.go.SetActive(true);
            if (kind == Kind.Bomb) it.spark = it.go.transform.Find("Spark");
        }
        it.spin = Random.value * 360f;
        items.Add(it);
    }

    /// <summary>跳台:貼著地形的楔形,斜面是橘白相間的條紋。</summary>
    GameObject BuildRamp(float x, float z, float w)
    {
        const float len = 3.2f, hgt = 1.05f; const int N = 6;
        var mb = new MeshBuilder(3);
        System.Func<float, float, float, Vector3> P = (lx, lz, ly) => new Vector3(x + lx, World.H(x + lx, z + lz) + ly, z + lz);
        for (int i = 0; i < N; i++)
        {
            float t0 = i / (float)N, t1 = (i + 1) / (float)N, y0 = hgt * t0 * t0 + 0.03f, y1 = hgt * t1 * t1 + 0.03f;
            mb.Quad(i % 2, P(-w, len * t0, y0), P(w, len * t0, y0), P(w, len * t1, y1), P(-w, len * t1, y1), new Vector3(0, 1, -0.3f));
            for (int sd = -1; sd <= 1; sd += 2)
                mb.Quad(2, P(sd * w, len * t0, -0.3f), P(sd * w, len * t0, y0), P(sd * w, len * t1, y1), P(sd * w, len * t1, -0.3f), new Vector3(sd, 0, 0));
        }
        mb.Quad(2, P(-w, len, -0.3f), P(w, len, -0.3f), P(w, len, hgt + 0.03f), P(-w, len, hgt + 0.03f), Vector3.forward);
        var go = new GameObject("Ramp");
        go.transform.SetParent(transform, false);
        go.AddComponent<MeshFilter>().sharedMesh = mb.Build();
        go.AddComponent<MeshRenderer>().sharedMaterials = w > 2f ? rampMatsWide : rampMats;
        return go;
    }

    void Takeoff(int ln, bool road)
    {
        airT = 0; jumps++;
        audioSrc.PlayOneShot(jumpClip, 0.8f);
        airH = road ? 3.8f : AIR_H; crossing = road;
        if (road) { ln = lane; audioSrc.PlayOneShot(carClip, 0.7f); }                  // 賽車呼嘯而過
        foreach (float t in new[] { 0.25f, 0.42f, 0.58f, 0.75f })                      // 空中的金幣沿著跳躍弧線
            AddItem(Kind.Coin, ln, pz + speed * AIR_DUR * t, 4 * airH * t * (1 - t));
    }

    /// <summary>跳躍、連擊計時、里程分數、過關。</summary>
    void UpdateRun(float dt, Vector3 pos)
    {
        if (airT >= 0)
        {
            airT += dt; float t = airT / AIR_DUR;
            if (t >= 1)
            {
                int pts = (crossing ? 50 : 20) * Mult;
                airT = -1f; air = 0; boostT = 2.5f; audioSrc.PlayOneShot(landClip, 0.9f); score += pts; Notice(crossing ? "飛越賽車道!+" + pts : "漂亮落地 +" + pts); crossing = false;
                coinFx.transform.position = pos + Vector3.up * 0.3f; coinFx.Emit(20);
            }
            else air = 4 * airH * t * (1 - t);
        }
        if (phase != Phase.Playing) return;
        float nr = World.RoadNear(pz + 60f);
        if (warnedRoad != nr && nr - pz < 120f && nr - pz > 20f) { warnedRoad = nr; Notice("前方賽車道!整排都是跳台,衝過去飛越"); audioSrc.PlayOneShot(warnClip, 0.6f); }
        if (comboT > 0) { comboT -= dt; if (comboT <= 0) combo = 0; }
        if (magnetT > 0) magnetT -= dt;
        distAcc += speed * dt; while (distAcc >= 10f) { distAcc -= 10f; score += 1; }
        if (pz >= nextGate) { nextGate += GATE; stage++; score += 100; Notice("第 " + stage + " 關通過!+100"); audioSrc.PlayOneShot(gateClip, 0.8f); }
    }

    void UpdateItems(float dt)
    {
        float px = World.Cx(pz) + laneX;
        for (int i = items.Count - 1; i >= 0; i--)
        {
            var it = items[i];
            bool good = it.kind != Kind.Bomb && it.kind != Kind.Ramp;
            if (it.kind == Kind.Bomb)
            {
                float pulse = 0.8f + 0.5f * Mathf.Abs(Mathf.Sin(Time.time * 9f + it.spin));
                if (it.spark != null) it.spark.localScale = Vector3.one * 0.16f * pulse;
            }
            else if (good)
            {
                it.spin += 200f * dt;
                it.go.transform.rotation = Quaternion.Euler(0, it.spin, 0);
            }
            if (magnetT > 0 && (it.kind == Kind.Coin || it.kind == Kind.Gem) && it.z > pz - 1f && it.z - pz < 26f)   // 磁鐵:把前方的金幣吸過來
            {
                float k = 1f - Mathf.Exp(-7f * dt);
                it.x = Mathf.Lerp(it.x, px, k); it.h = Mathf.Lerp(it.h, air, k);
                it.go.transform.position = new Vector3(it.x, World.H(it.x, it.z) + 0.95f + it.h, it.z);
            }
            bool near = phase == Phase.Playing && Mathf.Abs(it.z - pz) < 1.0f && Mathf.Abs(it.x - px) < 1.1f;
            bool hit = false;
            if (it.kind == Kind.Ramp)
            {
                if (!it.used && airT < 0 && phase == Phase.Playing && pz > it.z + 0.8f && pz < it.z + 3.4f && Mathf.Abs(it.x - px) < (it.wide ? 4.8f : 1.25f))
                {
                    it.used = true;
                    Takeoff(Mathf.RoundToInt((it.x - World.Cx(it.z)) / World.LANE) + 1, it.wide);
                }
            }
            else if (good && near && Mathf.Abs(air - it.h) < 1.4f)
            {
                hit = true;
                coinFx.transform.position = it.go.transform.position; coinFx.Emit(it.kind == Kind.Coin ? 7 : 26);
                switch (it.kind)
                {
                    case Kind.Coin: coins++; combo++; comboT = 3f; score += 10 * Mult; coinSrc.pitch = Mathf.Pow(2f, Mathf.Min(combo, 8) / 12f); coinSrc.PlayOneShot(coinClip, 0.8f); break;   // 連擊越高音越高
                    case Kind.Gem: score += 50 * Mult; Notice("寶石 +" + 50 * Mult); audioSrc.PlayOneShot(powerClip, 0.8f); break;
                    case Kind.Heart: lives = Mathf.Min(3, lives + 1); Notice("生命 +1"); audioSrc.PlayOneShot(powerClip, 0.8f); break;
                    case Kind.Magnet: magnetT = 7f; Notice("磁鐵:自動吸金幣 7 秒"); audioSrc.PlayOneShot(powerClip, 0.8f); break;
                    case Kind.Shield: shield = true; Notice("護盾:可以擋一次炸彈"); audioSrc.PlayOneShot(powerClip, 0.8f); break;
                }
            }
            else if (it.kind == Kind.Bomb && near && air < 0.9f && invuln <= 0)
            {
                hit = true;
                boomFx.transform.position = it.go.transform.position + Vector3.up * 0.5f; boomFx.Emit(55);
                audioSrc.PlayOneShot(boomClip, 0.9f);
                if (shield) { shield = false; invuln = 1f; shake = 0.25f; Notice("護盾擋下炸彈"); }
                else
                {
                    lives--; invuln = 1.5f; shake = 0.5f; speed *= 0.55f; combo = 0;
                    if (lives <= 0)
                    {
                        if (score > best) { best = score; PlayerPrefs.SetInt(KEY_BEST, best); PlayerPrefs.Save(); }
                        audioSrc.PlayOneShot(overClip, 0.8f);
                        Go(Phase.GameOver);
                    }
                }
            }
            if (hit || it.z < pz - 8f) { Remove(it); items.RemoveAt(i); }
        }
    }

    // ======================== 擺放角色與鏡頭 ========================
    void PlaceAll(float dt)
    {
        float px = World.Cx(pz) + laneX;
        float py = World.H(px, pz);
        Vector3 pos = new Vector3(px, py, pz);
        float ax = World.Cx(pz + 1.5f) + laneX;
        Vector3 fwd = new Vector3(ax - px + laneVel * 0.04f, World.H(ax, pz + 1.5f) - py, 1.5f).normalized;
        player.position = pos + Vector3.up * air;
        player.rotation = Quaternion.LookRotation(fwd, Vector3.up);
        float lean = Mathf.Clamp(-laneVel * 2.6f, -32f, 32f);
        leanCur = Mathf.Lerp(leanCur, lean, 1f - Mathf.Exp(-14f * dt));
        float at = airT >= 0 ? airT / AIR_DUR : 0f;                                  // 空中:抬板頭,單板轉一圈
        float pitch = -20f * Mathf.Sin(Mathf.PI * at);
        body.localRotation = Quaternion.Euler(pitch, 0, leanCur);
        boardBody.localRotation = Quaternion.Euler(pitch, 360f * at * at * (3 - 2 * at), leanCur);
        (board ? boardRig : skiRig).Update(0.10f + Mathf.Abs(leanCur) / 32f * 0.10f + 0.012f * Mathf.Sin(Time.time * 5.3f), -leanCur / 32f, at, Time.time, Mathf.Clamp01(speed / MAX_SPEED));
        bubble.SetActive(shield);

        bool visible = !(invuln > 0 && Mathf.Repeat(Time.time * 10f, 1f) < 0.45f);
        foreach (var r in playerRenderers) r.enabled = visible;

        var em = sprayFx.emission;
        em.rateOverTime = air > 0.2f ? 0f : speed * 2.2f + Mathf.Abs(laneVel) * 14f;
        foreach (var tr in trails) tr.emitting = air < 0.2f;

        // 鏡頭:在後上方,沿著雪道看向前方
        float cz = pz - 7.6f, cx = World.Cx(cz) + laneX * 0.5f;
        Vector3 cpos = new Vector3(cx, World.H(World.Cx(cz), cz) + 3.7f + air * 0.45f, cz);
        float lz = pz + 24f;
        Vector3 look = new Vector3(World.Cx(lz) + laneX * 0.35f, World.Base(lz) + 2.6f, lz);
        if (shake > 0)
        {
            shake -= dt;
            cpos += new Vector3(Mathf.PerlinNoise(Time.time * 40f, 0) - 0.5f, Mathf.PerlinNoise(0, Time.time * 40f) - 0.5f, 0) * shake * 1.4f;
        }
        cam.transform.position = cpos;
        cam.transform.rotation = Quaternion.LookRotation(look - cpos, Vector3.up) * Quaternion.Euler(0, 0, -lean * 0.12f);
        cam.fieldOfView = Mathf.Lerp(cam.fieldOfView, 58f + speed * 0.42f, 1f - Mathf.Exp(-3f * dt));

        snowFx.transform.position = pos + new Vector3(0, 13f, 45f);
    }

    // ======================== 鍵盤(備用) ========================
    static bool ZeroKey()
    {
#if ENABLE_LEGACY_INPUT_MANAGER
        return Input.GetKeyDown(KeyCode.Z);
#elif ENABLE_INPUT_SYSTEM
        var k = UnityEngine.InputSystem.Keyboard.current;
        return k != null && k.zKey.wasPressedThisFrame;
#else
        return false;
#endif
    }

    static void ReadKeys(out bool left, out bool right, out bool restart, out bool recal, out bool mode, out bool stance, out bool mute)
    {
        left = right = restart = recal = mode = stance = mute = false;
#if ENABLE_LEGACY_INPUT_MANAGER
        left = Input.GetKey(KeyCode.LeftArrow) || Input.GetKey(KeyCode.A);
        right = Input.GetKey(KeyCode.RightArrow) || Input.GetKey(KeyCode.D);
        restart = Input.GetKeyDown(KeyCode.R);
        recal = Input.GetKeyDown(KeyCode.C);
        mode = Input.GetKeyDown(KeyCode.M);
        mute = Input.GetKeyDown(KeyCode.N);
        stance = Input.GetKeyDown(KeyCode.G);
#elif ENABLE_INPUT_SYSTEM
        var k = UnityEngine.InputSystem.Keyboard.current;
        if (k == null) return;
        left = k.leftArrowKey.isPressed || k.aKey.isPressed;
        right = k.rightArrowKey.isPressed || k.dKey.isPressed;
        restart = k.rKey.wasPressedThisFrame;
        recal = k.cKey.wasPressedThisFrame;
        mode = k.mKey.wasPressedThisFrame;
        mute = k.nKey.wasPressedThisFrame;
        stance = k.gKey.wasPressedThisFrame;
#endif
    }

    // ======================== 畫面文字 ========================
    void InitGui()
    {
        if (big != null) return;
        font = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft JhengHei UI", "Microsoft JhengHei", "PingFang TC", "Noto Sans CJK TC", "Arial" }, 32);
        big = new GUIStyle(GUI.skin.label) { font = font, fontSize = 64, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, wordWrap = true };
        mid = new GUIStyle(big) { fontSize = 30 };
        small = new GUIStyle(big) { fontSize = 20, fontStyle = FontStyle.Normal, alignment = TextAnchor.MiddleLeft };
    }

    void Text(Rect r, string s, GUIStyle st, Color c)
    {
        st.normal.textColor = new Color(0, 0.1f, 0.25f, 0.75f);
        GUI.Label(new Rect(r.x + 2, r.y + 2, r.width, r.height), s, st);
        st.normal.textColor = c;
        GUI.Label(r, s, st);
    }

    void OnGUI()
    {
        InitGui();
        float k = Screen.height / 720f, W = Screen.width / k;
        GUI.matrix = Matrix4x4.Scale(new Vector3(k, k, 1));
        Color white = Color.white, gold = new Color(1f, 0.86f, 0.3f);

        // 左上:分數
        small.alignment = TextAnchor.MiddleLeft;
        mid.alignment = TextAnchor.MiddleLeft;
        Text(new Rect(24, 14, 400, 40), "分數 " + score, mid, white);
        Text(new Rect(24, 52, 500, 30), "金幣 " + coins + "   最高 " + best + (stage > 0 ? "   第 " + (stage + 1) + " 關" : ""), small, gold);
        string pw = (Mult > 1 ? "連擊 x" + Mult + "   " : "") + (magnetT > 0 ? "磁鐵 " + Mathf.CeilToInt(magnetT) + "s   " : "") + (shield ? "護盾   " : "") + (boostT > 0 || World.Steepness(pz) > 0.3f ? "加速!" : "");
        if (pw.Length > 0) Text(new Rect(24, 82, 500, 30), pw, small, white);
        // 右上:生命
        mid.alignment = TextAnchor.MiddleRight;
        string hearts = ""; for (int i = 0; i < 3; i++) hearts += i < lives ? "♥ " : "♡ ";
        Text(new Rect(W - 324, 14, 300, 40), hearts, mid, new Color(1f, 0.35f, 0.4f));
        small.alignment = TextAnchor.MiddleRight;
        Text(new Rect(W - 324, 52, 300, 30), Mathf.RoundToInt(speed * 3.6f) + " km/h", small, white);

        // 左下:模式切換(滑鼠點,或鍵盤 M / G)
        if (btn == null) btn = new GUIStyle(GUI.skin.button) { font = font, fontSize = 18 };
        GUI.color = board ? new Color(1, 1, 1, 0.7f) : Color.white;
        if (GUI.Button(new Rect(24, 720 - 140, 120, 34), "雙板 Ski", btn)) SetMode(false);
        GUI.color = board ? Color.white : new Color(1, 1, 1, 0.7f);
        if (GUI.Button(new Rect(150, 720 - 140, 170, 34), "單板 Snowboard", btn)) SetMode(true);
        GUI.color = Color.white;
        if (board && GUI.Button(new Rect(326, 720 - 140, 220, 34), goofy ? "Goofy(右腳在前)" : "Regular(左腳在前)", btn)) SetStance(!goofy);
        if (GUI.Button(new Rect(board ? 552 : 326, 720 - 140, 120, 34), muted ? "聲音:關" : "聲音:開", btn)) SetMuted(!muted);
        if (GUI.Button(new Rect(24, 720 - 180, 190, 34), "回正歸零(5 秒)", btn)) wantRecal = 2;
        if (GUI.Button(new Rect(220, 720 - 180, 170, 34), "完整重新校正", btn)) wantRecal = 1;

        // 左下:Joy-Con 狀態與靈敏度
        small.alignment = TextAnchor.MiddleLeft;
        Text(new Rect(24, 720 - 96, 700, 28), JoyText(), small, white);
        Text(new Rect(24, 720 - 64, 330, 28), "換道角度 " + sens.ToString("0") + "°(越左越靈敏)", small, white);
        float ns = Mathf.Round(GUI.HorizontalSlider(new Rect(24, 720 - 32, 300, 20), sens, 2f, 20f));
        if (ns != sens) { sens = ns; PlayerPrefs.SetFloat(KEY_SENS, sens); PlayerPrefs.Save(); }

        // 下方中央:傾斜指示
        if (usingJoy)
        {
            float cx = W * 0.5f, y = 720 - 34, half = 170, range = Mathf.Max(sens * 3f, 15f);
            GUI.color = new Color(0, 0.1f, 0.25f, 0.45f); GUI.DrawTexture(new Rect(cx - half, y, half * 2, 10), Texture2D.whiteTexture);
            GUI.color = new Color(1, 1, 1, 0.9f);
            float th = sens / range * half;
            GUI.DrawTexture(new Rect(cx - th - 1, y - 4, 2, 18), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(cx + th - 1, y - 4, 2, 18), Texture2D.whiteTexture);
            GUI.color = gold;
            float mx = Mathf.Clamp(tilt / range, -1, 1) * half;
            GUI.DrawTexture(new Rect(cx + mx - 7, y - 6, 14, 22), Texture2D.whiteTexture);
            GUI.color = Color.white;
        }

        // 中央:提示
        big.alignment = TextAnchor.MiddleCenter; mid.alignment = TextAnchor.MiddleCenter;
        Rect top = new Rect(W * 0.5f - 500, 150, 1000, 60), main = new Rect(W * 0.5f - 500, 215, 1000, 110), sub = new Rect(W * 0.5f - 500, 330, 1000, 50);
        int left5 = Mathf.Clamp(Mathf.CeilToInt(5f - phaseT), 1, 5);
        switch (phase)
        {
            case Phase.Boot:
                Text(top, "正在尋找 Joy-Con…", mid, white);
                break;
            case Phase.CalibNeutral:
                Text(top, zeroOnly ? "回正歸零:保持你要的「回正」姿勢不動" : board ? "校正 1/2:站直不動" : "校正 1/2:保持「回正」不動", mid, white);
                Text(main, left5.ToString(), big, gold);
                break;
            case Phase.CalibRight:
                Text(top, board ? "校正 2/2:往「腳尖」方向前傾(toe side)後停住" : "校正 2/2:往「右」傾斜後停住", mid, white);
                Text(main, left5.ToString(), big, gold);
                Text(sub, "不用傾到最大,平常玩的角度就好", small2(), white);
                break;
            case Phase.Countdown:
                Text(top, !usingJoy ? "沒有 Joy-Con:用鍵盤 ← → 換道" : !board ? "傾斜 Joy-Con 換道" : !goofy ? "前傾 Toe side → 右道   後傾 Heel side → 左道" : "前傾 Toe side → 左道   後傾 Heel side → 右道", mid, white);
                Text(main, left5.ToString(), big, gold);
                break;
            case Phase.GameOver:
                Text(top, "遊戲結束", big, white);
                Text(main, "分數 " + score + "   最高 " + best, mid, gold);
                Text(sub, left5 + " 秒後重新開始", mid, white);
                break;
        }
        if (noticeT > 0) Text(new Rect(W * 0.5f - 500, 92, 1000, 44), notice, mid, new Color(0.7f, 1f, 0.75f));
    }

    GUIStyle small2() { small.alignment = TextAnchor.MiddleCenter; return small; }

    string JoyText()
    {
        switch (joy.state)
        {
            case JoyCon.State.NoDll: return "Joy-Con:找不到 hidapi.dll(可用鍵盤 ← →)";
            case JoyCon.State.Searching: return "Joy-Con:搜尋中…(請先在 Windows 藍牙配對,並關閉 Steam 和瀏覽器的遊戲分頁)";
            case JoyCon.State.Opened: return "Joy-Con:已找到,等待感測器資料…";
            default:
                string b = joy.battery >= 0 ? "  電量 " + Mathf.Clamp(joy.battery * 25, 0, 100) + "%" : "";
                return "Joy-Con (" + (joy.isRight ? "R" : "L") + ") 已連線" + b + "   覺得歪了就按「回正歸零」";
        }
    }
}
