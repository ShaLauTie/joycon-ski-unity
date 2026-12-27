using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using UnityEngine;

/// <summary>
/// 直接用 hidapi 讀 Switch 1 Joy-Con 的陀螺儀與加速度計(藍牙)。
/// 讀取在背景執行緒進行,傾斜角度 = 陀螺儀積分 + 加速度計慢速修正。
/// </summary>
public class JoyCon
{
    const string DLL = "hidapi";
    [DllImport(DLL, CallingConvention = CallingConvention.Cdecl)] static extern int hid_init();
    [DllImport(DLL, CallingConvention = CallingConvention.Cdecl)] static extern IntPtr hid_enumerate(ushort vid, ushort pid);
    [DllImport(DLL, CallingConvention = CallingConvention.Cdecl)] static extern void hid_free_enumeration(IntPtr devs);
    [DllImport(DLL, CallingConvention = CallingConvention.Cdecl)] static extern IntPtr hid_open_path(IntPtr path);
    [DllImport(DLL, CallingConvention = CallingConvention.Cdecl)] static extern int hid_write(IntPtr dev, byte[] data, UIntPtr len);
    [DllImport(DLL, CallingConvention = CallingConvention.Cdecl)] static extern int hid_read_timeout(IntPtr dev, byte[] data, UIntPtr len, int ms);
    [DllImport(DLL, CallingConvention = CallingConvention.Cdecl)] static extern void hid_close(IntPtr dev);

    [StructLayout(LayoutKind.Sequential)]
    struct DevInfo
    {
        public IntPtr path; public ushort vid; public ushort pid; public IntPtr serial; public ushort release;
        public IntPtr manufacturer; public IntPtr product; public ushort usagePage; public ushort usage;
        public int iface; public IntPtr next;
    }

    [Serializable]
    public struct Calib
    {
        public bool valid;
        public Vector3 g0;      // 回正時的重力方向(感測器座標)
        public Vector3 axis;    // 傾斜的轉軸
        public Vector3 bias;    // 陀螺儀零點
        public float gyroSign;  // 陀螺儀轉速換成傾斜角速度的正負號
    }

    public enum State { NoDll, Searching, Opened, Streaming }
    public volatile State state = State.Searching;
    public volatile bool isRight = true;
    public volatile int battery = -1;       // 0~4

    const float PREDICT = 0.08f;            // 用轉速往前預測 0.08 秒
    readonly object mu = new object();
    Calib calib;
    bool angleInit;
    float angle, rate;
    Vector3 sumAcc, sumGyro, integ; int sumN;
    Vector3 lastAcc;

    Thread thread; volatile bool stop;
    IntPtr dev = IntPtr.Zero;
    byte packet;

    public void Start()
    {
        thread = new Thread(Run) { IsBackground = true, Name = "JoyCon" };
        thread.Start();
    }

    public void Stop()
    {
        stop = true;
        if (thread != null) thread.Join(600);
        thread = null;
    }

    public bool Streaming { get { return state == State.Streaming; } }

    /// <summary>預測後的傾斜角度(度),往右為正。</summary>
    public float Angle { get { lock (mu) return angle + rate * PREDICT; } }
    public Vector3 Accel { get { lock (mu) return lastAcc; } }

    public Calib Calibration
    {
        get { lock (mu) return calib; }
        set { lock (mu) { calib = value; angleInit = false; } }
    }

    public void BeginAverage() { lock (mu) { sumAcc = sumGyro = Vector3.zero; sumN = 0; } }
    public int EndAverage(out Vector3 acc, out Vector3 gyro)
    {
        lock (mu)
        {
            acc = sumN > 0 ? sumAcc / sumN : Vector3.zero;
            gyro = sumN > 0 ? sumGyro / sumN : Vector3.zero;
            return sumN;
        }
    }
    /// <summary>開始累積陀螺儀轉過的角度(扣掉 bias)。</summary>
    public void BeginIntegral(Vector3 bias) { lock (mu) { integ = Vector3.zero; integBias = bias; } }
    public Vector3 Integral { get { lock (mu) return integ; } }
    Vector3 integBias;

    // ---------------- 背景執行緒 ----------------
    void Run()
    {
        try { hid_init(); }
        catch (Exception e)
        {
            state = State.NoDll;
            UnityEngine.Debug.LogWarning("hidapi 載入失敗:" + e.Message);
            return;
        }
        var buf = new byte[64];
        var sw = new Stopwatch();
        var sinceData = new Stopwatch();
        while (!stop)
        {
            if (dev == IntPtr.Zero)
            {
                state = State.Searching;
                if (!TryOpen()) { Sleep(1500); continue; }
                state = State.Opened;
                Configure();
                sinceData.Restart(); sw.Restart();
            }
            int n;
            try { n = hid_read_timeout(dev, buf, (UIntPtr)buf.Length, 100); }
            catch (Exception) { n = -1; }
            if (n < 0) { Close(); Sleep(800); continue; }
            if (n > 0 && buf[0] == 0x30 && n >= 49)
            {
                float dt = Mathf.Clamp((float)sw.Elapsed.TotalSeconds / 3f, 0.002f, 0.02f);
                sw.Restart(); sinceData.Restart();
                battery = buf[2] >> 5;
                for (int f = 0; f < 3; f++)
                {
                    int o = 13 + f * 12;
                    var acc = new Vector3(S16(buf, o), S16(buf, o + 2), S16(buf, o + 4)) * 0.000244f;
                    var gyr = new Vector3(S16(buf, o + 6), S16(buf, o + 8), S16(buf, o + 10)) * 0.070f;
                    Sample(acc, gyr, dt);
                }
                state = State.Streaming;
            }
            else if (sinceData.ElapsedMilliseconds > 1200)
            {
                // 沒有感測器資料:可能還在簡易模式,再送一次設定
                state = State.Opened;
                Configure();
                sinceData.Restart();
            }
        }
        Close();
    }

    void Sleep(int ms) { for (int i = 0; i < ms / 50 && !stop; i++) Thread.Sleep(50); }

    static short S16(byte[] b, int o) { return (short)(b[o] | (b[o + 1] << 8)); }

    bool TryOpen()
    {
        IntPtr list = IntPtr.Zero;
        try
        {
            list = hid_enumerate(0x057E, 0);
            IntPtr p = list; IntPtr pick = IntPtr.Zero; bool right = true;
            while (p != IntPtr.Zero)
            {
                var info = (DevInfo)Marshal.PtrToStructure(p, typeof(DevInfo));
                if (info.pid == 0x2007) { pick = info.path; right = true; break; }       // Joy-Con (R) 優先
                if (info.pid == 0x2006 && pick == IntPtr.Zero) { pick = info.path; right = false; }
                p = info.next;
            }
            if (pick == IntPtr.Zero) return false;
            dev = hid_open_path(pick);
            isRight = right;
            return dev != IntPtr.Zero;
        }
        catch (Exception e)
        {
            UnityEngine.Debug.LogWarning("Joy-Con 搜尋失敗:" + e.Message);
            return false;
        }
        finally { if (list != IntPtr.Zero) hid_free_enumeration(list); }
    }

    void Close()
    {
        if (dev != IntPtr.Zero) { try { hid_close(dev); } catch (Exception) { } }
        dev = IntPtr.Zero;
        lock (mu) angleInit = false;
        if (state != State.NoDll) state = State.Searching;
    }

    void Configure()
    {
        Sub(0x40, 0x01);   // 開啟六軸感測器
        Thread.Sleep(40);
        Sub(0x03, 0x30);   // 改成 60Hz 完整回報
        Thread.Sleep(40);
        Sub(0x30, 0x01);   // 玩家燈號 1
    }

    void Sub(byte cmd, byte arg)
    {
        var b = new byte[49];
        b[0] = 0x01; b[1] = (byte)(packet++ & 0x0F);
        b[2] = 0x00; b[3] = 0x01; b[4] = 0x40; b[5] = 0x40;
        b[6] = 0x00; b[7] = 0x01; b[8] = 0x40; b[9] = 0x40;
        b[10] = cmd; b[11] = arg;
        try { hid_write(dev, b, (UIntPtr)b.Length); } catch (Exception) { }
    }

    void Sample(Vector3 acc, Vector3 gyr, float dt)
    {
        lock (mu)
        {
            lastAcc = acc;
            sumAcc += acc; sumGyro += gyr; sumN++;
            integ += (gyr - integBias) * dt;
            if (!calib.valid) return;

            float am = acc.magnitude;
            bool accOk = am > 0.85f && am < 1.15f;
            float r = calib.gyroSign * Vector3.Dot(gyr - calib.bias, calib.axis);
            if (!angleInit)
            {
                if (!accOk) return;
                angle = AccAngle(acc); rate = 0; angleInit = true;
                return;
            }
            angle += r * dt;                                              // 陀螺儀為主
            if (accOk) angle += (AccAngle(acc) - angle) * Mathf.Min(1f, 2f * dt);   // 加速度計慢慢拉回
            rate = Mathf.Lerp(rate, r, 0.35f);
        }
    }

    float AccAngle(Vector3 g)
    {
        Vector3 a = calib.axis;
        Vector3 p0 = calib.g0 - a * Vector3.Dot(a, calib.g0);
        Vector3 p = g - a * Vector3.Dot(a, g);
        return Mathf.Atan2(Vector3.Dot(a, Vector3.Cross(p0, p)), Vector3.Dot(p0, p)) * Mathf.Rad2Deg;
    }

    /// <summary>由「回正」與「往右傾」兩個姿勢算出校正。integral 是兩個姿勢之間陀螺儀轉過的角度。</summary>
    public static bool MakeCalib(Vector3 g0, Vector3 g1, Vector3 bias, Vector3 integral, out Calib c, out float degrees)
    {
        c = new Calib();
        degrees = Vector3.Angle(g0, g1);
        if (g0.magnitude < 0.5f || g1.magnitude < 0.5f || degrees < 6f) return false;
        c.g0 = g0; c.bias = bias;
        c.axis = Vector3.Cross(g0, g1).normalized;
        float turned = Vector3.Dot(integral, c.axis);
        // 理論上重力在感測器座標裡的轉向與機身轉向相反,所以預設 -1;有量到明顯轉動就以實測為準
        c.gyroSign = Mathf.Abs(turned) > 5f ? Mathf.Sign(turned) : -1f;
        c.valid = true;
        return true;
    }
}
