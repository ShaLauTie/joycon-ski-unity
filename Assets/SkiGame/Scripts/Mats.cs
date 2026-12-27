using UnityEngine;
using UnityEngine.Rendering;

/// <summary>材質與貼圖。自動判斷專案是內建管線還是 URP。</summary>
public static class Mats
{
    static Shader litShader, unlitShader;

    static Shader LitShader
    {
        get
        {
            if (litShader != null) return litShader;
            if (GraphicsSettings.currentRenderPipeline != null) litShader = Shader.Find("Universal Render Pipeline/Lit");
            if (litShader == null) litShader = Shader.Find("Standard");
            if (litShader == null) litShader = Shader.Find("Universal Render Pipeline/Lit");
            if (litShader == null) litShader = Shader.Find("Sprites/Default");
            return litShader;
        }
    }

    public static Material Lit(Color c, float smooth = 0.2f, float metal = 0f, Texture tex = null, Color? emission = null)
    {
        var m = new Material(LitShader);
        m.SetColor("_BaseColor", c); m.SetColor("_Color", c);
        m.SetFloat("_Smoothness", smooth); m.SetFloat("_Glossiness", smooth);
        m.SetFloat("_Metallic", metal);
        if (tex != null)
        {
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
            if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", tex);
        }
        if (emission.HasValue)
        {
            m.EnableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", emission.Value);
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        }
        return m;
    }

    /// <summary>不受光、吃頂點色、可半透明(粒子、軌跡、遠山用)。</summary>
    public static Material Unlit(Color c, Texture tex = null)
    {
        if (unlitShader == null) unlitShader = Shader.Find("Sprites/Default");
        var m = new Material(unlitShader);
        m.SetColor("_Color", c);
        if (tex != null) m.mainTexture = tex;
        return m;
    }

    public static Texture2D SnowTexture()
    {
        const int N = 256;
        var t = new Texture2D(N, N, TextureFormat.RGB24, true);
        var px = new Color32[N * N];
        var rng = new System.Random(5);
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float fx = x * Mathf.PI * 2 / N, fy = y * Mathf.PI * 2 / N;
                float wave = 0.5f + 0.25f * Mathf.Sin(fx * 2 + Mathf.Sin(fy * 3)) + 0.25f * Mathf.Sin(fy * 3 + Mathf.Sin(fx * 2) * 1.5f);
                float speck = (float)rng.NextDouble();
                float v = 0.90f + 0.05f * wave + 0.05f * speck * speck;
                if (speck > 0.992f) v = 1f;                       // 雪的亮點
                px[y * N + x] = new Color(v * 0.965f, v * 0.985f, v, 1f);
            }
        t.SetPixels32(px); t.Apply(true);
        t.wrapMode = TextureWrapMode.Repeat; t.anisoLevel = 8;
        return t;
    }

    /// <summary>雪道面:壓雪車的條紋,加上兩條藍色虛線分道線。橫向 12 公尺,縱向每 8 公尺重複。</summary>
    /// <summary>賽車道:柏油、紅白路緣石、白色邊線、黃色中線。u 沿著車道方向重複。</summary>
    public static Texture2D RoadTexture()
    {
        const int W = 256, Hh = 128;
        var t = new Texture2D(W, Hh, TextureFormat.RGB24, true);
        var px = new Color[W * Hh];
        var rng = new System.Random(77);
        for (int y = 0; y < Hh; y++)
            for (int x = 0; x < W; x++)
            {
                float u = x / (float)W, v = y / (float)Hh, e = Mathf.Min(v, 1 - v), n = (float)rng.NextDouble() * 0.05f;
                Color c = new Color(0.17f + n, 0.17f + n, 0.19f + n);
                if (e < 0.075f) c = Mathf.FloorToInt(u * 4) % 2 == 1 ? new Color(0.92f, 0.92f, 0.92f) : new Color(0.85f, 0.12f, 0.10f);
                else if (e > 0.10f && e < 0.125f) c = new Color(0.95f, 0.95f, 0.95f);
                else if (Mathf.Abs(v - 0.5f) < 0.018f && u < 0.5f) c = new Color(0.98f, 0.80f, 0.15f);
                px[y * W + x] = c;
            }
        t.SetPixels(px); t.Apply(true);
        t.wrapModeU = TextureWrapMode.Repeat; t.wrapModeV = TextureWrapMode.Clamp; t.anisoLevel = 16;
        return t;
    }

    public static Texture2D TrackTexture()
    {
        const int W = 512, Hh = 256;
        var t = new Texture2D(W, Hh, TextureFormat.RGB24, true);
        var px = new Color[W * Hh];
        for (int y = 0; y < Hh; y++)
            for (int x = 0; x < W; x++)
            {
                float u = (x / (float)(W - 1)) * World.TRACK * 2 - World.TRACK;
                float au = Mathf.Abs(u), v = y / (float)Hh;
                float inside = 1f - Mathf.SmoothStep(4.3f, 5.6f, au);
                float stripe = Mathf.Sin(u * Mathf.PI * 2 / 0.28f);
                float b = 0.945f + 0.035f * stripe * inside;
                Color c = new Color(b * 0.965f, b * 0.985f, b);
                float dLane = Mathf.Abs(au - World.LANE * 0.5f);
                if (dLane < 0.09f && v < 0.5f) c = Color.Lerp(c, new Color(0.22f, 0.50f, 0.92f), 0.85f);
                float dEdge = Mathf.Abs(au - 4.5f);
                if (dEdge < 0.06f) c = Color.Lerp(c, new Color(0.85f, 0.25f, 0.22f), 0.6f);
                px[y * W + x] = c;
            }
        t.SetPixels(px); t.Apply(true);
        t.wrapModeU = TextureWrapMode.Clamp; t.wrapModeV = TextureWrapMode.Repeat; t.anisoLevel = 16;
        return t;
    }

    public static Texture2D DotTexture()
    {
        const int N = 32;
        var t = new Texture2D(N, N, TextureFormat.RGBA32, false);
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float d = Vector2.Distance(new Vector2(x, y), new Vector2(15.5f, 15.5f)) / 15.5f;
                float a = Mathf.Clamp01(1f - d); a = a * a * (3 - 2 * a);
                t.SetPixel(x, y, new Color(1, 1, 1, a));
            }
        t.Apply();
        return t;
    }
}
