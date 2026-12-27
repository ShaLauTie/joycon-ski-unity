using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 外部模型(Resources/ski_models.bytes):Quaternius 的雪地樹木岩石、Kenney 的賽車與賽道設施,皆為 CC0。
/// 檔案格式:三角形座標 + 每個三角形的調色盤編號。讀不到時 Loaded 為 false,遊戲會退回程式畫的簡單模型。
/// </summary>
public static class Models
{
    public class Model { public float h, r; public byte[] idx; public Vector3[] pos; }

    public static Color[] Palette = new Color[0];
    static Dictionary<string, Model> all;

    public static bool Loaded { get { Load(); return all.Count > 0; } }
    public static Model Get(string name) { Load(); Model m; return all.TryGetValue(name, out m) ? m : null; }

    static void Load()
    {
        if (all != null) return;
        all = new Dictionary<string, Model>();
        var ta = Resources.Load<TextAsset>("ski_models");
        if (ta == null) return;
        try
        {
            byte[] b = ta.bytes; int o = 0;
            if (b.Length < 8 || b[0] != 'S' || b[1] != 'K' || b[2] != 'M' || b[3] != '1') return;
            int pc = b[4]; o = 5;
            var pal = new Color[pc];
            for (int i = 0; i < pc; i++, o += 3) pal[i] = new Color(b[o] / 255f, b[o + 1] / 255f, b[o + 2] / 255f);
            int count = System.BitConverter.ToUInt16(b, o); o += 2;
            var tmp = new Dictionary<string, Model>();
            for (int i = 0; i < count; i++)
            {
                int nl = b[o++];
                string name = System.Text.Encoding.ASCII.GetString(b, o, nl); o += nl;
                var m = new Model { h = System.BitConverter.ToSingle(b, o), r = System.BitConverter.ToSingle(b, o + 4) };
                int n = (int)System.BitConverter.ToUInt32(b, o + 8); o += 12;
                m.idx = new byte[n]; System.Buffer.BlockCopy(b, o, m.idx, 0, n); o += n;
                var f = new float[n * 9]; System.Buffer.BlockCopy(b, o, f, 0, n * 36); o += n * 36;
                m.pos = new Vector3[n * 3];
                for (int k = 0; k < n * 3; k++) m.pos[k] = new Vector3(f[k * 3], f[k * 3 + 1], f[k * 3 + 2]);
                tmp[name] = m;
            }
            Palette = pal; all = tmp;
        }
        catch (System.Exception e) { Debug.LogWarning("[滑雪] 模型檔讀取失敗,改用簡單模型:" + e.Message); }
    }
}
