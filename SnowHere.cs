// SnowHere! - masaustunde kar, pencere ustlerinde kar, ragdoll kardan adam,
// gercek hava durumu (Auto mod), VPN algilama, yagmur/su gideri, ruzgar.
//
// Copyright (C) 2026 EFE STUDIOS
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
//
// This program is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License
// along with this program.  If not, see <https://www.gnu.org/licenses/>.
//
// Derleme (Windows'ta hazir gelen .NET Framework derleyicisiyle):
//   build.bat
using System.Collections.Generic;
using System.Device.Location;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Net;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using System;


static class Native
{
    public delegate bool EnumProc(IntPtr h, IntPtr l);
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern int GetWindowTextLength(IntPtr h);
    [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int idx);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder sb, int max);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int attr, out RECT r, int size);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int v, int size);
}

static class Program
{
    [STAThread]
    static void Main()
    {
        try { Native.SetProcessDPIAware(); } catch { }
        Application.EnableVisualStyles();
        Application.Run(new SnowForm());
    }
}

// ---------------- Veri siniflari ----------------
class Flake { public float x, y, vy, phase, swayA, swayF, rot, rotSpd; public int kind, layer; }
class Chunk { public float x, y, vx, vy, r; public int variant; }
class Joint { public Body a, b; }  // a: alttaki, b: ustteki
class Body
{
    public float x, y, px, py, r, rot, supY, throwVx, throwVy;
    public bool held, grounded, snowman, hinted;
    public Joint below, above;
    public float hatAng, hatVel, armAng, armVel, lastVx, hatSnow;
    public float[] tA, tR, tS;
    public float Mass { get { return r * r; } }
}
class Debris { public int kind; public float x, y, vx, vy, ang, angVel, size, w, life; public bool resting; }
class Icicle { public float off, len, maxLen, w; }
class WinInfo
{
    public IntPtr hwnd; public Rectangle rect; public float[] cap; public bool[] vis;
    public bool noSnow, seen; public float spillL, spillR;
    public List<Icicle> icicles = new List<Icicle>();
    public void Reset()
    {
        int n = Math.Max(1, rect.Width / SnowForm.CW);
        cap = new float[n]; vis = new bool[n]; icicles.Clear(); spillL = spillR = 0;
    }
}
class Vehicle { public int kind, dir; public float x, speed, lastFront, pushed; }
class Msg { public string text; public float x, y, life; }

partial class SnowForm : Form
{
    public const int CW = 4;
    static readonly Color KEY = Color.FromArgb(255, 0, 255);
    static readonly Color SNOW = Color.FromArgb(250, 252, 255);
    static readonly Color EDGE = Color.FromArgb(150, 178, 215);
    static readonly Color SHADE = Color.FromArgb(214, 226, 243);

    readonly Random rnd = new Random();
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
    NotifyIcon tray;

    int W, H, N;
    float groundY, s, maxH, maxCap, G, shatterV;
    float[] h;

    readonly List<Flake> flakes = new List<Flake>();
    readonly List<Chunk> chunks = new List<Chunk>();
    readonly List<Body> bodies = new List<Body>();
    readonly List<Joint> joints = new List<Joint>();
    readonly List<Debris> debris = new List<Debris>();
    readonly List<Vehicle> vehicles = new List<Vehicle>();
    readonly List<Msg> msgs = new List<Msg>();
    readonly Dictionary<IntPtr, WinInfo> wins = new Dictionary<IntPtr, WinInfo>();
    List<WinInfo> zOrder = new List<WinInfo>();

    Body held;
    float t, blizzard, nextVehicle = 25;
    int tick;
    bool snowing = true, demo;

    // sprite'lar
    Bitmap[][] flakeSprites;   // [tur][donme karesi]
    float[] flakeDeposit;
    Bitmap[,] chunkSprites;    // [yaricap, varyant]

    // zemin dokusu
    int[] texX; float[] texF; int[] spX; float[] spP, spF;

    Font msgFont;
    SolidBrush bSnow, bShade, bEdge, bTex, bTex2, bShadow, bCoal, bOrange, bRed, bHat, bBrown;
    Pen pEdge, pEdge2, pSparkA, pSparkB, pBrown, pIceEdge;

    public SnowForm()
    {
        Rectangle b = Screen.PrimaryScreen.Bounds;
        Rectangle wa = Screen.PrimaryScreen.WorkingArea;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = b;
        TopMost = true;
        ShowInTaskbar = false;
        BackColor = KEY;
        TransparencyKey = KEY;
        Text = "SnowHere!";
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);

        W = b.Width; H = b.Height;
        groundY = wa.Bottom - b.Top;
        groundWork = groundTarget = groundY;
        try { System.Diagnostics.Process.GetCurrentProcess().PriorityClass = System.Diagnostics.ProcessPriorityClass.BelowNormal; } catch { }
        s = H / 1080f;
        N = W / CW + 2;
        h = new float[N];
        // baslangicta yerde kar yok (eskiden ince bir tabaka hep beyaz cizgi gibi kaliyordu)
        maxH = H * 0.2f;
        maxCap = 42 * s;
        G = 0.55f * s;
        shatterV = 13f * s;

        msgFont = new Font("Segoe UI", 15 * s, FontStyle.Bold);
        bSnow = new SolidBrush(SNOW); bShade = new SolidBrush(SHADE); bEdge = new SolidBrush(EDGE);
        bTex = new SolidBrush(Color.FromArgb(222, 232, 246)); bTex2 = new SolidBrush(Color.White);
        bShadow = new SolidBrush(Color.FromArgb(200, 214, 236));
        bCoal = new SolidBrush(Color.FromArgb(28, 28, 32)); bOrange = new SolidBrush(Color.FromArgb(245, 130, 20));
        bRed = new SolidBrush(Color.FromArgb(205, 30, 45)); bHat = new SolidBrush(Color.FromArgb(25, 25, 30));
        bBrown = new SolidBrush(Color.FromArgb(110, 70, 35));
        pEdge = new Pen(EDGE, Math.Max(1.5f, 2 * s)); pEdge2 = new Pen(Color.FromArgb(185, 202, 228), 1);
        pSparkA = new Pen(Color.FromArgb(255, 240, 170), 1); pSparkB = new Pen(Color.FromArgb(170, 225, 255), 1);
        pBrown = new Pen(Color.FromArgb(110, 70, 35), Math.Max(3, 4 * s));
        pIceEdge = new Pen(Color.FromArgb(120, 165, 210), 1);

        BuildSprites();
        BuildTexture();
        SetupTray();
        LoadSettings();

        string[] cmd = Environment.GetCommandLineArgs();
        int kt = Array.IndexOf(cmd, "--konum-test");
        if (kt >= 0)
        {
            // tani: konum/VPN sonucunu dosyaya yaz ve cik
            string outp = kt + 1 < cmd.Length ? cmd[kt + 1] : "konum_test.txt";
            string res;
            try
            {
                LoadSettings();
                ResolveLocation();
                string nl = Environment.NewLine;
                res = "yer=" + place + nl + "kaynak=" + locSource + nl + "vpn=" + vpnDetected + nl + "neden=" + vpnWhy +
                      nl + "saatdilimi=" + TimeZoneInfo.Local.Id + nl + "vpn_bagdastirici=" + (FindVpnAdapter() ?? "-");
            }
            catch (Exception ex) { res = "hata=" + ex.Message; }
            System.IO.File.WriteAllText(outp, res);
            if (tray != null) tray.Visible = false;
            Environment.Exit(0);
        }
        demo = Array.IndexOf(cmd, "--demo") >= 0;
        if (Array.IndexOf(cmd, "--ayarlar") >= 0) Shown += (o, e) => ShowSettings();
        if (demo)
        {
            for (int i = 0; i < N; i++) h[i] = 30 * s;
            SpawnSnowman(W * 0.3f);
            SpawnSnowman(W * 0.7f);
            testRain = 60; testWind = 60;
        }

        timer.Interval = 33;
        timer.Tick += (o, e) => FrameTick();
        timer.Start();
    }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= 0x80;        // WS_EX_TOOLWINDOW
            cp.ExStyle |= 0x08000000;  // WS_EX_NOACTIVATE
            return cp;
        }
    }
    protected override bool ShowWithoutActivation { get { return true; } }

    // =====================================================================
    //  SPRITE'LAR
    // =====================================================================
    static Bitmap NewBmp(int w, int hh)
    {
        Bitmap bmp = new Bitmap(w, hh, PixelFormat.Format32bppPArgb);
        return bmp;
    }

    void ArmLines(Graphics g, float c, float L, float rotDeg, int branches, Pen p)
    {
        for (int k = 0; k < 6; k++)
        {
            double a = (rotDeg + k * 60) * Math.PI / 180;
            float dx = (float)Math.Cos(a), dy = (float)Math.Sin(a);
            g.DrawLine(p, c, c, c + L * dx, c + L * dy);
            for (int bi = 1; bi <= branches; bi++)
            {
                float f = 0.3f + 0.55f * bi / (branches + 1);
                float bl = L * (0.42f - 0.09f * bi);
                float sx = c + f * L * dx, sy = c + f * L * dy;
                for (int side = -1; side <= 1; side += 2)
                {
                    double a2 = a + side * Math.PI / 3;
                    g.DrawLine(p, sx, sy, sx + bl * (float)Math.Cos(a2), sy + bl * (float)Math.Sin(a2));
                }
            }
        }
    }

    Bitmap MakeFlake(int type, int sz, float rotDeg)
    {
        int S = sz + 4;
        Bitmap bmp = NewBmp(S, S);
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.None;
            g.Clear(Color.Transparent);
            float c = S / 2f, L = sz / 2f;
            switch (type)
            {
                case 0: // uzak nokta
                    using (SolidBrush br = new SolidBrush(Color.FromArgb(222, 230, 244)))
                        g.FillRectangle(br, c - sz / 2f, c - sz / 2f, sz, sz);
                    break;
                case 1: // yuvarlak yumusak
                    g.FillEllipse(bSnow, c - L, c - L, sz, sz);
                    using (Pen p = new Pen(Color.FromArgb(175, 198, 228))) g.DrawEllipse(p, c - L, c - L, sz, sz);
                    if (sz >= 6) g.FillRectangle(Brushes.White, c - L * 0.4f, c - L * 0.4f, 1, 1);
                    break;
                case 2: // yildiz kristal
                case 4: // egrelti (dendrit)
                    using (Pen po = new Pen(Color.FromArgb(140, 172, 214), 3))
                        ArmLines(g, c, L, rotDeg, type == 2 ? 1 : 3, po);
                    using (Pen pw = new Pen(Color.White, 1))
                        ArmLines(g, c, L, rotDeg, type == 2 ? 1 : 3, pw);
                    g.FillRectangle(Brushes.White, c - 1, c - 1, 2, 2);
                    break;
                case 3: // altigen plaka
                    {
                        PointF[] hex = new PointF[6], inner = new PointF[6];
                        for (int k = 0; k < 6; k++)
                        {
                            double a = (rotDeg + k * 60) * Math.PI / 180;
                            hex[k] = new PointF(c + L * 0.82f * (float)Math.Cos(a), c + L * 0.82f * (float)Math.Sin(a));
                            inner[k] = new PointF(c + L * 0.38f * (float)Math.Cos(a), c + L * 0.38f * (float)Math.Sin(a));
                        }
                        using (Pen po = new Pen(Color.FromArgb(140, 172, 214), 3))
                            for (int k = 0; k < 6; k++)
                            {
                                double a = (rotDeg + k * 60) * Math.PI / 180;
                                g.DrawLine(po, hex[k].X, hex[k].Y, c + L * (float)Math.Cos(a), c + L * (float)Math.Sin(a));
                            }
                        g.FillPolygon(Brushes.White, hex);
                        using (Pen pb = new Pen(Color.FromArgb(140, 172, 214), 1))
                        {
                            g.DrawPolygon(pb, hex);
                            g.DrawPolygon(pb, inner);
                            for (int k = 0; k < 6; k++) g.DrawLine(pb, inner[k], hex[k]);
                        }
                        using (Pen pw = new Pen(Color.White, 1))
                            for (int k = 0; k < 6; k++)
                            {
                                double a = (rotDeg + k * 60) * Math.PI / 180;
                                g.DrawLine(pw, hex[k].X, hex[k].Y, c + L * (float)Math.Cos(a), c + L * (float)Math.Sin(a));
                            }
                    }
                    break;
            }
        }
        return bmp;
    }

    // tur listesi: (tip, boyut, yigin katkisi)
    void BuildSprites()
    {
        int[,] defs = {
            {0, 2, 0}, {0, 3, 0},                 // 0,1 uzak
            {1, 4, 12}, {1, 5, 15}, {1, 7, 20},   // 2,3,4 yuvarlak
            {2, 9, 16}, {2, 13, 20}, {2, 17, 26}, // 5,6,7 yildiz
            {3, 9, 18}, {3, 13, 24},              // 8,9 plaka
            {4, 19, 30}, {4, 25, 35}              // 10,11 dendrit
        };
        int nk = defs.GetLength(0);
        flakeSprites = new Bitmap[nk][];
        flakeDeposit = new float[nk];
        for (int k = 0; k < nk; k++)
        {
            int type = defs[k, 0], sz = Math.Max(2, (int)Math.Round(defs[k, 1] * s));
            flakeDeposit[k] = defs[k, 2] / 10f * s;
            bool rot = type >= 2;
            flakeSprites[k] = new Bitmap[12];
            for (int f = 0; f < 12; f++)
                flakeSprites[k][f] = (rot || f == 0) ? MakeFlake(type, sz, f * 5f) : flakeSprites[k][0];
        }

        chunkSprites = new Bitmap[12, 3];
        Random cr = new Random(7);
        for (int r = 1; r < 12; r++)
            for (int v = 0; v < 3; v++)
            {
                int S = r * 2 + 6;
                Bitmap bmp = NewBmp(S, S);
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.None;
                    g.Clear(Color.Transparent);
                    float c = S / 2f;
                    float[] ox = new float[3], oy = new float[3], rr = new float[3];
                    ox[0] = 0; oy[0] = 0; rr[0] = r;
                    for (int k = 1; k < 3; k++)
                    {
                        double a = cr.NextDouble() * Math.PI * 2;
                        ox[k] = (float)Math.Cos(a) * r * 0.55f; oy[k] = (float)Math.Sin(a) * r * 0.55f;
                        rr[k] = r * (0.45f + (float)cr.NextDouble() * 0.25f);
                    }
                    using (SolidBrush eb = new SolidBrush(Color.FromArgb(165, 190, 222)))
                        for (int k = 0; k < 3; k++) g.FillEllipse(eb, c + ox[k] - rr[k] - 1, c + oy[k] - rr[k] - 1, rr[k] * 2 + 2, rr[k] * 2 + 2);
                    for (int k = 0; k < 3; k++) g.FillEllipse(bSnow, c + ox[k] - rr[k], c + oy[k] - rr[k], rr[k] * 2, rr[k] * 2);
                    if (r >= 3)
                        g.FillEllipse(bShade, c - r * 0.5f, c + r * 0.15f, r * 1.0f, r * 0.6f);
                }
                chunkSprites[r, v] = bmp;
            }
    }

    void BuildTexture()
    {
        int nt = W / 5;
        texX = new int[nt]; texF = new float[nt];
        for (int i = 0; i < nt; i++) { texX[i] = rnd.Next(W); texF[i] = 0.15f + (float)rnd.NextDouble() * 0.8f; }
        int ns = W / 25;
        spX = new int[ns]; spP = new float[ns]; spF = new float[ns];
        for (int i = 0; i < ns; i++) { spX[i] = rnd.Next(W); spP[i] = (float)rnd.NextDouble() * 6.28f; spF[i] = 1.5f + (float)rnd.NextDouble() * 3f; }
    }

    // =====================================================================
    //  TEPSI MENUSU
    // =====================================================================
    void SetupTray()
    {
        Bitmap bmp = new Bitmap(32, 32);
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using (Pen p = new Pen(Color.FromArgb(120, 190, 255), 3)) ArmLines(g, 16, 14, -90, 1, p);
            g.FillEllipse(Brushes.White, 12, 12, 8, 8);
        }
        ContextMenuStrip menu = new ContextMenuStrip();
        menu.Items.Add("Kar fırtınası başlat", null, (o, e) => StartBlizzard(15));
        menu.Items.Add("Kardan adam koy", null, (o, e) => SpawnSnowman(80 * s + (float)rnd.NextDouble() * (W - 160 * s)));
        menu.Items.Add("Pencerelerdeki karı dök", null, (o, e) => { foreach (WinInfo w in zOrder) { DumpSnow(w, 0, 0); w.Reset(); } });
        menu.Items.Add("Kar küreme aracı gönder", null, (o, e) => SpawnVehicle(0));
        menu.Items.Add("Kar motoru gönder", null, (o, e) => SpawnVehicle(1));
        AddExtraMenu(menu);
        ToolStripMenuItem toggle = new ToolStripMenuItem("Kar yağışı açık");
        toggle.Checked = true;
        toggle.Click += (o, e) => { snowing = !snowing; toggle.Checked = snowing; settingsDirty = true; RefreshSettingsForm(); };
        menu.Items.Add(toggle);
        AddWeatherMenu(menu, toggle);
        menu.Items.Add("Her şeyi temizle", null, (o, e) =>
        {
            for (int i = 0; i < N; i++) h[i] = 0;
            bodies.Clear(); joints.Clear(); debris.Clear(); chunks.Clear(); held = null;
            foreach (WinInfo w in zOrder) w.Reset();
        });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Çıkış", null, (o, e) => { tray.Visible = false; Application.Exit(); });

        tray = new NotifyIcon();
        tray.Icon = Icon.FromHandle(bmp.GetHicon());
        tray.Text = "SnowHere! - sağ tık: menü";
        tray.ContextMenuStrip = menu;
        tray.Visible = true;
        tray.DoubleClick += (o, e) => StartBlizzard(15);
        tray.ShowBalloonTip(7000, "SnowHere! ❄",
            "Yerdeki kardan tut ve sürükle: kartopu büyür. Fırlatabilirsin!\n3 büyük topu üst üste koy: kardan adam + fırtına.\nYüksekten bırakılan top dağılır. Pencereyi oynatınca üstündeki kar düşer.",
            ToolTipIcon.Info);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        if (tray != null) tray.Visible = false;
        base.OnFormClosed(e);
    }

    // =====================================================================
    //  YARDIMCILAR
    // =====================================================================
    float R01() { return (float)rnd.NextDouble(); }
    float RR(float a, float b) { return a + (b - a) * (float)rnd.NextDouble(); }
    int Col(float x) { int c = (int)(x / CW); return c < 0 ? 0 : (c >= N ? N - 1 : c); }
    float Ground(float x) { return groundY - h[Col(x)]; }

    void Say(string text, float x, float y)
    {
        // ayni yerdeki mesajlar ust uste binmesin: alt alta diz
        foreach (Msg m in msgs) if (Math.Abs(m.y - y) < 28 * s && Math.Abs(m.x - x) < 300 * s) y = m.y + 30 * s;
        msgs.Add(new Msg { text = text, x = x, y = y, life = 3.5f });
    }
    void StartBlizzard(float secs) { blizzard = Math.Max(blizzard, secs); }

    void SpawnVehicle(int kind)
    {
        Vehicle v = new Vehicle();
        v.kind = kind;
        v.dir = rnd.Next(2) == 0 ? 1 : -1;
        v.x = v.dir > 0 ? -220 * s : W + 220 * s;
        v.speed = (kind == 0 ? 3.2f : 7.5f) * s;
        v.lastFront = v.x;
        vehicles.Add(v);
    }

    Body NewBall(float x, float y, float r)
    {
        Body b = new Body { x = x, y = y, px = x, py = y, r = r };
        b.tA = new float[10]; b.tR = new float[10]; b.tS = new float[10];
        for (int k = 0; k < 10; k++) { b.tA[k] = R01() * 6.283f; b.tR[k] = RR(0.15f, 0.78f); b.tS[k] = RR(0.07f, 0.16f); }
        bodies.Add(b);
        return b;
    }

    void SpawnSnowman(float x)
    {
        float gy = Ground(x);
        Body a = NewBall(x, gy - 42 * s, 42 * s);
        Body m = NewBall(x, a.y - 60 * s, 31 * s);
        Body hd = NewBall(x, m.y - 45 * s, 23 * s);
        Join(a, m); Join(m, hd);
    }

    void Join(Body lower, Body upper)
    {
        Joint j = new Joint { a = lower, b = upper };
        lower.above = j; upper.below = j;
        joints.Add(j);
    }

    Body ChainBase(Body b) { while (b.below != null) b = b.below.a; return b; }
    int CountDown(Body b) { int n = 1; while (b.below != null) { b = b.below.a; n++; } return n; }
    int CountUp(Body b) { int n = 1; while (b.above != null) { b = b.above.b; n++; } return n; }

    List<Body> Chain(Body baseB)
    {
        List<Body> l = new List<Body>();
        Body b = baseB;
        l.Add(b);
        while (b.above != null) { b = b.above.b; l.Add(b); }
        return l;
    }

    // --- destek yuzeyi (zemin veya pencere ustu) ---
    // prevBottom'dan bottom'a inen bir nokta icin, gectigi en ust yuzeyi bulur.
    bool FindSupport(float x, float prevBottom, float bottom, float tol, out float surf, out WinInfo win)
    {
        surf = float.MaxValue; win = null;
        bool found = false;
        foreach (WinInfo w in zOrder)
        {
            if (w.noSnow || !capsOn) continue;
            if (x < w.rect.Left || x >= w.rect.Left + w.cap.Length * CW) continue;
            int i = (int)((x - w.rect.Left) / CW);
            if (i < 0 || i >= w.cap.Length || !w.vis[i]) continue;
            float sy = w.rect.Top - w.cap[i];
            if (prevBottom <= sy + tol && bottom >= sy && sy < surf) { surf = sy; win = w; found = true; }
        }
        float gs = Ground(x);
        if (bottom >= gs && gs < surf) { surf = gs; win = null; found = true; }
        return found;
    }

    void Deposit(WinInfo w, float x, float area)
    {
        if (w == null)
        {
            int c0 = Col(x);
            int spread = Math.Max(1, (int)(Math.Sqrt(area) / CW / 2));
            float per = area / CW / (2 * spread + 1);
            for (int i = -spread; i <= spread; i++)
            {
                int c = c0 + i;
                if (c >= 0 && c < N) h[c] = Math.Min(maxH, h[c] + per);
            }
        }
        else
        {
            int c0 = (int)((x - w.rect.Left) / CW);
            int spread = Math.Max(1, (int)(Math.Sqrt(area) / CW / 2));
            float per = area / CW / (2 * spread + 1);
            for (int i = -spread; i <= spread; i++)
            {
                int c = c0 + i;
                if (c >= 0 && c < w.cap.Length) w.cap[c] = Math.Min(maxCap, w.cap[c] + per);
            }
        }
    }

    // destek yuzeyinden kar al (yuvarlanan top icin)
    float TakeSnow(WinInfo w, float x0, float x1, float amount)
    {
        float total = 0;
        if (w == null)
        {
            for (int c = Col(x0); c <= Col(x1); c++) { float tk = Math.Min(h[c], amount); h[c] -= tk; total += tk * CW; }
        }
        else
        {
            int a = (int)((x0 - w.rect.Left) / CW), b = (int)((x1 - w.rect.Left) / CW);
            for (int c = Math.Max(0, a); c <= Math.Min(w.cap.Length - 1, b); c++)
            { float tk = Math.Min(w.cap[c], amount); w.cap[c] -= tk; total += tk * CW; }
        }
        return total;
    }

    void AddChunk(float x, float y, float vx, float vy, float r)
    {
        if (chunks.Count > 4000) return;
        chunks.Add(new Chunk { x = x, y = y, vx = vx, vy = vy, r = Math.Max(1, Math.Min(11, r)), variant = rnd.Next(3) });
    }

    // =====================================================================
    //  PENCERELER
    // =====================================================================
    static readonly string[] skipClasses = { "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Windows.UI.Core.CoreWindow" };

    void PollWindows()
    {
        List<IntPtr> list = new List<IntPtr>();
        Native.EnumWindows((hw, l) => { list.Add(hw); return true; }, IntPtr.Zero);
        List<WinInfo> order = new List<WinInfo>();
        StringBuilder sb = new StringBuilder(128);
        IntPtr me = Handle;
        foreach (IntPtr hw in list)
        {
            if (hw == me) continue;
            if (!Native.IsWindowVisible(hw) || Native.IsIconic(hw)) continue;
            int cloaked;
            if (Native.DwmGetWindowAttribute(hw, 14, out cloaked, 4) == 0 && cloaked != 0) continue;
            int ex = Native.GetWindowLong(hw, -20);
            if ((ex & 0x80) != 0 || (ex & 0x20) != 0) continue;
            if (Native.GetWindowTextLength(hw) == 0) continue;
            sb.Length = 0;
            Native.GetClassName(hw, sb, 128);
            string cls = sb.ToString();
            if (Array.IndexOf(skipClasses, cls) >= 0) continue;
            Native.RECT r;
            if (Native.DwmGetWindowAttribute(hw, 9, out r, 16) != 0) Native.GetWindowRect(hw, out r);
            Rectangle rc = Rectangle.FromLTRB(r.L, r.T, r.R, r.B);
            if (rc.Width < 100 || rc.Height < 50) continue;

            WinInfo w;
            if (!wins.TryGetValue(hw, out w))
            {
                w = new WinInfo { hwnd = hw, rect = rc };
                w.Reset();
                wins[hw] = w;
            }
            else if (w.rect != rc)
            {
                if (IsWindNudge(w.rect, rc)) w.rect = rc;   // ruzgarin ittigi pencere: kar ustunde kalsin
                else
                {
                    DumpSnow(w, rc.X - w.rect.X, rc.Y - w.rect.Y);
                    w.rect = rc;
                    w.Reset();
                }
            }
            w.noSnow = Native.IsZoomed(hw) || rc.Top < 12 || rc.Top > groundY - 30 || rc.Right <= 0 || rc.Left >= W;
            w.seen = true;
            order.Add(w);
        }
        List<IntPtr> gone = new List<IntPtr>();
        foreach (KeyValuePair<IntPtr, WinInfo> kv in wins)
        {
            if (!kv.Value.seen) { DumpSnow(kv.Value, 0, 0); gone.Add(kv.Key); }
            kv.Value.seen = false;
        }
        foreach (IntPtr g in gone) wins.Remove(g);

        // gorunurluk: bir sutunun ustu daha ustteki bir pencereyle ortulu mu?
        for (int k = 0; k < order.Count; k++)
        {
            WinInfo w = order[k];
            int y = w.rect.Top - 2;
            for (int i = 0; i < w.cap.Length; i++)
            {
                int x = w.rect.Left + i * CW + CW / 2;
                bool v = !w.noSnow && x >= 0 && x < W;
                for (int j = 0; j < k && v; j++)
                    if (order[j].rect.Contains(x, y) || order[j].rect.Contains(x, y - (int)w.cap[i])) v = false;
                w.vis[i] = v;
            }
        }
        zOrder = order;
    }

    // pencere oynatildi/kapandi: ustundeki kar ve sarkitlar dusmeye baslar
    void DumpSnow(WinInfo w, int dx, int dy)
    {
        float kvx = Math.Max(-14 * s, Math.Min(14 * s, dx * 0.35f));
        float kvy = dy < 0 ? Math.Max(-12 * s, dy * 0.3f) : 0;
        for (int i = 0; i < w.cap.Length; i++)
        {
            float c = w.cap[i];
            if (c < 0.6f * s) continue;
            float x = w.rect.Left + i * CW + CW / 2f;
            float area = c * CW;
            // buyuk sutunlari 2 parcaya bol
            int parts = c > 14 * s ? 2 : 1;
            for (int p = 0; p < parts; p++)
            {
                float r = (float)Math.Sqrt(area / parts / Math.PI) * 1.15f;
                AddChunk(x + RR(-2, 2), w.rect.Top - c * (p + 0.5f) / parts, kvx * RR(0.6f, 1.2f) + RR(-0.6f, 0.6f) * s, kvy * RR(0.5f, 1.1f) + RR(-1, 0.5f) * s, r);
            }
        }
        foreach (Icicle ic in w.icicles)
        {
            if (ic.len < 4 * s) continue;
            debris.Add(new Debris
            {
                kind = 4, x = w.rect.Left + ic.off, y = w.rect.Top + ic.len / 2, vx = kvx * 0.8f, vy = kvy * 0.5f,
                ang = 0, angVel = RR(-0.05f, 0.05f), size = ic.len, w = ic.w, life = 20
            });
        }
    }

    // =====================================================================
    //  SIMULASYON
    // =====================================================================
    void Step()
    {
        float dt = 1f / 30f;
        t += dt; tick++;
        if (blizzard > 0) blizzard -= dt;
        bool storm = blizzard > 0;

        ExtraTick();
        if (tick % (gameMode ? 10 : 2) == 0) { try { PollWindows(); } catch { } }

        float gust = (float)(Math.Sin(t * 0.13) * 0.6 + Math.Sin(t * 0.71 + 2) * 0.25 + Math.Sin(t * 1.9) * 0.1);
        float wind = WeatherWind(gust * s) + (storm ? 3.8f * s * (float)Math.Sin(t * 0.37 + 1) : 0);
        WeatherTick();

        SpawnFlakes(storm);
        UpdateFlakes(wind);
        UpdateGroundAndCaps();
        UpdateVehicles();
        UpdateBodies();
        UpdateChunks();
        UpdateDebris();

        for (int i = msgs.Count - 1; i >= 0; i--)
        {
            msgs[i].life -= dt;
            msgs[i].y -= 0.4f * s;
            if (msgs[i].life <= 0) msgs.RemoveAt(i);
        }

        nextVehicle -= dt;
        if (nextVehicle <= 0)
        {
            if (vehFreq > 0)
            {
                float avg = 0; for (int i = 0; i < N; i++) avg += h[i]; avg /= N;
                SpawnVehicle((avg > 25 * s || rnd.Next(3) == 0) ? 0 : 1);
            }
            nextVehicle = vehFreq == 1 ? 70 + R01() * 60 : vehFreq == 3 ? 12 + R01() * 18 : 35 + R01() * 40;
        }
    }

    void SpawnFlakes(bool storm)
    {
        float k;
        if (autoMode)
        {
            if (wxSnow <= 0 && !storm) return;
            k = (W / 1920f) * (storm ? 5f : Math.Max(0.15f, wxSnow) * snowAmount);
        }
        else
        {
            if (!snowing && !storm) return;
            k = (W / 1920f) * (storm ? 5f : snowAmount);
        }
        k *= quality;
        SpawnLayer(0, 1.3f * k);
        SpawnLayer(1, 1.6f * k);
        SpawnLayer(2, 0.28f * k);
    }

    void SpawnLayer(int layer, float rate)
    {
        int count = (int)rate + (R01() < rate - (int)rate ? 1 : 0);
        for (int i = 0; i < count && flakes.Count < 3500 * quality; i++)
        {
            Flake f = new Flake();
            f.layer = layer;
            f.x = R01() * (W + 500 * s) - 250 * s;
            f.y = -30 * s;
            f.phase = R01() * 6.28f;
            f.rot = R01() * 60;
            f.rotSpd = RR(-1.5f, 1.5f);
            if (layer == 0) { f.kind = rnd.Next(2); f.vy = RR(0.5f, 0.9f) * s; f.swayA = 0.25f * s; f.swayF = RR(0.6f, 1.2f); }
            else if (layer == 1)
            {
                int[] ks = { 2, 3, 4, 2, 3, 5, 6, 8 };
                f.kind = ks[rnd.Next(ks.Length)];
                f.vy = RR(1.1f, 1.9f) * s; f.swayA = RR(0.3f, 0.8f) * s; f.swayF = RR(0.8f, 1.8f);
            }
            else
            {
                int[] ks = { 6, 7, 9, 10, 11, 7 };
                f.kind = ks[rnd.Next(ks.Length)];
                f.vy = RR(1.8f, 2.8f) * s; f.swayA = RR(0.6f, 1.4f) * s; f.swayF = RR(0.6f, 1.3f);
                f.rotSpd = RR(-3, 3);
            }
            if (blizzard > 0) f.vy *= 1.6f;
            flakes.Add(f);
        }
    }

    void UpdateFlakes(float wind)
    {
        for (int i = flakes.Count - 1; i >= 0; i--)
        {
            Flake f = flakes[i];
            float py = f.y;
            float lw = f.layer == 0 ? 0.5f : (f.layer == 1 ? 0.85f : 1.2f);
            f.x += wind * lw + (float)Math.Sin(t * f.swayF + f.phase) * f.swayA;
            f.y += f.vy * (1 + 0.15f * (float)Math.Sin(t * 2.3 + f.phase));
            f.rot += f.rotSpd;
            if (f.x < -300 * s || f.x > W + 300 * s || f.y > H) { flakes.RemoveAt(i); continue; }
            if (f.layer == 0) { if (f.y > groundY - h[Col(f.x)] * 0.5f) flakes.RemoveAt(i); continue; }
            if (f.x < 0 || f.x >= W) continue;

            float surf; WinInfo w;
            if (FindSupport(f.x, py, f.y, 0, out surf, out w))
            {
                float dep = flakeDeposit[f.kind];
                if (w == null) { int c = Col(f.x); if (h[c] < maxH) h[c] += dep; }
                else
                {
                    int c = (int)((f.x - w.rect.Left) / CW);
                    if (c >= 0 && c < w.cap.Length && w.cap[c] < maxCap) w.cap[c] += dep;
                }
                flakes.RemoveAt(i);
            }
        }
    }

    void UpdateGroundAndCaps()
    {
        // kar yagmiyorsa cok ince tabakalar yavasca kaybolur (cizgi gibi kalmasin)
        bool falling = blizzard > 0 || (autoMode ? wxSnow > 0 : snowing);
        if (!falling)
            for (int i = 0; i < N; i++) if (h[i] > 0 && h[i] < 3 * s) h[i] = Math.Max(0, h[i] - 0.004f * s);
        float repose = 2.2f * s;
        for (int pass = 0; pass < 2; pass++)
            for (int i = 0; i < N - 1; i++)
            {
                float d = h[i] - h[i + 1];
                if (d > repose) { float m = (d - repose) * 0.3f; h[i] -= m; h[i + 1] += m; }
                else if (d < -repose) { float m = (-d - repose) * 0.3f; h[i] += m; h[i + 1] -= m; }
            }

        float crepose = 2.6f * s;
        foreach (WinInfo w in zOrder)
        {
            if (w.noSnow) continue;
            float[] c = w.cap;
            int n = c.Length;
            for (int i = 0; i < n - 1; i++)
            {
                float d = c[i] - c[i + 1];
                if (d > crepose) { float m = (d - crepose) * 0.3f; c[i] -= m; c[i + 1] += m; }
                else if (d < -crepose) { float m = (-d - crepose) * 0.3f; c[i] += m; c[i + 1] -= m; }
            }
            // kenarlara dogru yuvarlak bitis; fazlasi kenardan kayip duser
            for (int i = 0; i < n; i++)
            {
                int e = Math.Min(i, n - 1 - i);
                float lim = 1.5f * s + 1.9f * s * e;
                if (c[i] > lim)
                {
                    float ex = (c[i] - lim) * CW;
                    c[i] = lim;
                    if (i < n / 2) w.spillL += ex; else w.spillR += ex;
                }
            }
            float thr = 90 * s * s;
            if (w.spillL > thr) { if (w.vis[0]) AddChunk(w.rect.Left - 3 * s, w.rect.Top - 3 * s, RR(-1.2f, -0.3f) * s, 0, (float)Math.Sqrt(w.spillL / Math.PI)); w.spillL = 0; }
            if (w.spillR > thr) { if (w.vis[n - 1]) AddChunk(w.rect.Left + n * CW + 3 * s, w.rect.Top - 3 * s, RR(0.3f, 1.2f) * s, 0, (float)Math.Sqrt(w.spillR / Math.PI)); w.spillR = 0; }

            // buz sarkitlari
            float avg = 0; for (int i = 0; i < n; i++) avg += c[i]; avg /= n;
            if (iciclesOn && avg > 6 * s && w.icicles.Count < n / 22 && R01() < 0.006f)
            {
                int i = 2 + rnd.Next(Math.Max(1, n - 4));
                if (i < n && w.vis[i] && c[i] > 4 * s)
                    w.icicles.Add(new Icicle { off = i * CW + CW / 2f, len = 1 * s, maxLen = RR(10, 55) * s, w = RR(4, 9) * s });
            }
            if (avg > 3 * s)
                foreach (Icicle ic in w.icicles) if (ic.len < ic.maxLen) ic.len += 0.04f * s;
        }
    }

    void UpdateVehicles()
    {
        for (int i = vehicles.Count - 1; i >= 0; i--)
        {
            Vehicle v = vehicles[i];
            v.x += v.speed * v.dir;
            float front = v.x + v.dir * (v.kind == 0 ? 92 : 58) * s;
            float a = Math.Min(v.lastFront, front), bnd = Math.Max(v.lastFront, front);
            for (float xx = a; xx <= bnd; xx += CW)
            {
                if (xx < 0 || xx >= W) continue;
                int c = Col(xx);
                if (v.kind == 0) { if (h[c] > 2 * s) { v.pushed += (h[c] - 2 * s) * CW; h[c] = 2 * s; } }
                else h[c] *= 0.8f;
            }
            v.lastFront = front;
            float baseY = Ground(Math.Max(0, Math.Min(W - 1, v.x)));

            // araclar kartopu ve parcalari iter / firlatir
            foreach (Body b in bodies)
            {
                if (b.held) continue;
                if (b.y + b.r < baseY - (v.kind == 0 ? 70 : 60) * s) continue;
                float rel = (b.x - front) * v.dir;
                if (rel < b.r && rel > -b.r - 40 * s && (b.x - v.x) * v.dir > 0)
                {
                    if (v.kind == 0)
                    {
                        b.x = front + v.dir * b.r;
                        b.px = b.x - v.dir * v.speed * 1.7f;
                        b.py = b.y + 3.5f * s;
                    }
                    else
                    {
                        b.x = front + v.dir * b.r;
                        b.px = b.x - v.dir * 11 * s;
                        b.py = b.y + 9 * s;
                    }
                }
            }
            foreach (Debris d in debris)
            {
                float rel = (d.x - front) * v.dir;
                if (rel < 6 * s && rel > -30 * s && d.y > baseY - 60 * s)
                {
                    d.x = front + v.dir * 6 * s; d.vx = v.dir * (v.speed + 3 * s); d.vy = -4 * s; d.angVel = RR(-0.3f, 0.3f); d.resting = false;
                }
            }

            if (v.kind == 1 && R01() < 0.8 && v.x > 0 && v.x < W && h[Col(v.x)] > 3 * s)
                for (int k = 0; k < 3; k++)
                    AddChunk(v.x - v.dir * 40 * s, Ground(v.x) - 6 * s, -v.dir * RR(2, 6) * s, -RR(2, 6) * s, RR(1, 2.5f) * s);

            if ((v.dir > 0 && v.x > W + 300 * s) || (v.dir < 0 && v.x < -300 * s)) vehicles.RemoveAt(i);
        }
    }

    // ---------------- RAGDOLL / FIZIK ----------------
    readonly List<Body> toShatter = new List<Body>();
    readonly List<Joint> toBreak = new List<Joint>();

    void UpdateBodies()
    {
        toShatter.Clear(); toBreak.Clear();
        Point mp = PointToClient(Cursor.Position);

        // 1) Verlet entegrasyonu / tutulan top
        foreach (Body b in bodies)
        {
            float vx = b.x - b.px, vy = b.y - b.py;
            b.px = b.x; b.py = b.y;
            if (b.held)
            {
                float nx = Math.Max(b.r, Math.Min(W - b.r, mp.X));
                float ny = mp.Y;
                float sink = Math.Min(b.r * 0.12f, 4 * s);
                float surf; WinInfo w;
                if (FindSupport(nx, b.y + b.r - sink, ny + b.r - sink, 8 * s, out surf, out w))
                {
                    if (ny > surf - b.r + sink) ny = surf - b.r + sink;
                    float dx = nx - b.x;
                    if (Math.Abs(dx) > 0.5f)
                    {
                        // yuvarlanarak buyu
                        b.rot += dx / b.r;
                        float take = Math.Min(Math.Abs(dx) * 0.18f, 8 * s);
                        float got = TakeSnow(w, nx - b.r * 0.6f, nx + b.r * 0.6f, take);
                        b.r = Math.Min(85 * s, (float)Math.Sqrt(b.r * b.r + got * 1.1f / Math.PI));
                        if (FindSupport(nx, ny + b.r - sink - 2 * s, ny + b.r + 10 * s, 12 * s, out surf, out w))
                            ny = Math.Min(ny, surf - b.r + sink);
                    }
                }
                b.x = nx; b.y = ny;
                b.throwVx = b.throwVx * 0.5f + (b.x - b.px) * 0.5f;
                b.throwVy = b.throwVy * 0.5f + (b.y - b.py) * 0.5f;
                continue;
            }
            vx *= 0.996f; vy *= 0.996f;
            b.x += vx; b.y += vy + G;
        }

        // 2) zemin / pencere ustu / duvarlar
        foreach (Body b in bodies) if (!b.held) Support(b, true);

        // 3) top-top carpismasi, kisitlar (3 tekrar)
        for (int it = 0; it < 3; it++)
        {
            for (int i = 0; i < bodies.Count; i++)
                for (int j = i + 1; j < bodies.Count; j++)
                    Collide(bodies[i], bodies[j], it == 0);
            foreach (Joint jt in joints) SolveJoint(jt);
            foreach (Body b in bodies) if (!b.held) Support(b, false);
        }
        // eklem sonumleme
        foreach (Joint jt in joints)
        {
            float wa, wb; Weights(jt.a, jt.b, out wa, out wb);
            float rvx = (jt.b.x - jt.b.px) - (jt.a.x - jt.a.px);
            float rvy = (jt.b.y - jt.b.py) - (jt.a.y - jt.a.py);
            jt.b.px += rvx * 0.12f * wb; jt.b.py += rvy * 0.12f * wb;
            jt.a.px -= rvx * 0.12f * wa; jt.a.py -= rvy * 0.12f * wa;
        }

        foreach (Joint jt in toBreak) BreakJoint(jt);
        foreach (Body b in toShatter) if (bodies.Contains(b)) Shatter(b);

        // 4) kardan adam olustu mu? + ikincil hareket (sapka, kollar)
        foreach (Body b in bodies)
        {
            if (b.below != null) continue;
            int n = CountUp(b);
            if (n == 3)
            {
                List<Body> ch = Chain(b);
                bool big = ch[0].r >= 22 * s && ch[1].r >= 22 * s && ch[2].r >= 22 * s;
                if (big && !b.snowman)
                {
                    b.snowman = true; b.hatSnow = 0;
                    if (snowmanStorm) StartBlizzard(16);
                    Say("Kardan adam! Kar fırtınası başladı!", b.x, ch[2].y - ch[2].r * 2.6f);
                }
                else if (!big && !b.hinted)
                {
                    b.hinted = true;
                    Say("Daha büyük kartopları lazım!", b.x, ch[2].y - ch[2].r - 30 * s);
                }
                if (b.snowman)
                {
                    float hvx = ch[2].x - ch[2].px, bvx = ch[1].x - ch[1].px;
                    float ha = hvx - b.lastVx; b.lastVx = hvx;
                    b.hatVel += -0.12f * b.hatAng - ha * 2.2f; b.hatVel *= 0.9f; b.hatAng += b.hatVel;
                    b.armVel += -0.1f * b.armAng - bvx * 0.35f; b.armVel *= 0.88f; b.armAng += b.armVel;
                    b.hatAng = Math.Max(-35, Math.Min(35, b.hatAng));
                    b.armAng = Math.Max(-40, Math.Min(40, b.armAng));
                    if (b.hatSnow < 0.22f) b.hatSnow += 0.0004f * (blizzard > 0 ? 4 : 1);
                }
            }
            else { b.hinted = false; }
        }
    }

    void Weights(Body a, Body b, out float wa, out float wb)
    {
        if (a.held && b.held) { wa = wb = 0; return; }
        if (a.held) { wa = 0; wb = 1; return; }
        if (b.held) { wa = 1; wb = 0; return; }
        float ma = a.Mass, mb = b.Mass;
        wa = mb / (ma + mb); wb = ma / (ma + mb);
    }

    void Support(Body b, bool impact)
    {
        // duvarlar
        if (b.x < b.r) { float vx = b.x - b.px; b.x = b.r; b.px = b.x + vx * 0.4f; }
        if (b.x > W - b.r) { float vx = b.x - b.px; b.x = W - b.r; b.px = b.x + vx * 0.4f; }

        float sink = Math.Min(b.r * 0.12f, 4 * s);
        float surf; WinInfo w;
        bool hit = FindSupport(b.x, b.py + b.r - sink, b.y + b.r - sink, 7 * s, out surf, out w);
        if (!hit) { if (impact) b.grounded = false; return; }
        float vy = b.y - b.py;
        b.y = surf - b.r + sink;
        b.supY = surf;
        if (impact)
        {
            if (vy > shatterV && b.below == null) { toShatter.Add(b); return; }
            float vx = b.x - b.px;
            b.py = b.y + Math.Max(0, vy) * 0.12f;     // kucuk sekme
            float fr = b.above != null ? 0.75f : 0.93f;
            vx *= fr;
            if (w == null && b.above == null)
            {
                // egimden asagi yuvarlan
                float hl = Ground(b.x - b.r * 0.5f), hr = Ground(b.x + b.r * 0.5f);
                vx += (hr - hl) * 0.015f;
            }
            b.px = b.x - vx;
            b.rot += vx / b.r;
            b.grounded = true;
        }
    }

    void Collide(Body a, Body b, bool first)
    {
        if ((a.above != null && a.above.b == b) || (b.above != null && b.above.b == a)) return;
        float dx = b.x - a.x, dy = b.y - a.y;
        float min = a.r + b.r;
        float d2 = dx * dx + dy * dy;
        if (d2 >= min * min || d2 < 0.0001f) return;
        float d = (float)Math.Sqrt(d2);
        float nx = dx / d, ny = dy / d;
        float ov = min - d;
        float wa, wb; Weights(a, b, out wa, out wb);

        float rvx = (b.x - b.px) - (a.x - a.px), rvy = (b.y - b.py) - (a.y - a.py);
        float vn = rvx * nx + rvy * ny;

        // asiri ic ice gecme patlama gibi hiza donusmesin: duzeltmeyi sinirla,
        // ve cogunu konum gecmisine de uygula (hiz olarak birikmesin)
        ov = Math.Min(ov, 4 * s);
        a.x -= nx * ov * wa; a.y -= ny * ov * wa;
        b.x += nx * ov * wb; b.y += ny * ov * wb;
        a.px -= nx * ov * wa * 0.6f; a.py -= ny * ov * wa * 0.6f;
        b.px += nx * ov * wb * 0.6f; b.py += ny * ov * wb * 0.6f;

        if (!first) return;
        if (vn < -shatterV * 1.15f)
        {
            float sa = Math.Abs(a.x - a.px) + Math.Abs(a.y - a.py), sb = Math.Abs(b.x - b.px) + Math.Abs(b.y - b.py);
            Body victim = sa > sb ? a : b;
            if (!victim.held) toShatter.Add(victim);
            return;
        }
        // ust uste oturdu mu -> eklem kur
        Body upper = a.y < b.y ? a : b, lower = upper == a ? b : a;
        if (upper.held || lower.held) return;
        if (Math.Abs(nx) < 0.55f && Math.Abs(vn) < 6 * s && lower.above == null && upper.below == null
            && CountDown(lower) + CountUp(upper) <= 3)
            Join(lower, upper);
    }

    void SolveJoint(Joint jt)
    {
        Body a = jt.a, b = jt.b;
        float off = (a.r + b.r) * 0.78f;
        float dx = a.x - b.x, dy = (a.y - off) - b.y;
        float dist = (float)Math.Sqrt(dx * dx + dy * dy);
        if (dist > b.r * 0.7f + 5 * s) { if (!toBreak.Contains(jt)) toBreak.Add(jt); return; }
        float wa, wb; Weights(a, b, out wa, out wb);
        const float k = 0.35f;
        b.x += dx * k * wb; b.y += dy * k * wb;
        a.x -= dx * k * wa; a.y -= dy * k * wa;
    }

    void BreakJoint(Joint jt)
    {
        if (!joints.Contains(jt)) return;
        Body baseB = ChainBase(jt.a);
        if (baseB.snowman) PopAccessories(baseB);
        joints.Remove(jt);
        jt.a.above = null; jt.b.below = null;
        // ustteki kopan parcaya hafif bir itki
        jt.b.px -= RR(-1.5f, 1.5f) * s;
    }

    static PointF Rot(float cx, float cy, float deg, float lx, float ly)
    {
        double a = deg * Math.PI / 180;
        float c = (float)Math.Cos(a), sn = (float)Math.Sin(a);
        return new PointF(cx + lx * c - ly * sn, cy + lx * sn + ly * c);
    }

    void PopAccessories(Body baseB)
    {
        baseB.snowman = false;
        List<Body> ch = Chain(baseB);
        if (ch.Count < 3) return;
        Body mid = ch[1], head = ch[2];
        float r = head.r, R = mid.r;
        float tb = TiltDeg(ch[0], mid), th = TiltDeg(mid, head);
        float hvx = head.x - head.px, hvy = head.y - head.py;

        PointF hp = Rot(head.x, head.y, th, 0, -1.35f * r);
        debris.Add(new Debris { kind = 0, x = hp.X, y = hp.Y, vx = hvx + RR(-3, 3) * s, vy = hvy - RR(4, 8) * s, ang = th + baseB.hatAng, angVel = RR(-12, 12), size = r, life = 40 });
        for (int side = -1; side <= 1; side += 2)
        {
            PointF ap = Rot(mid.x, mid.y, tb, side * 1.25f * R, -0.6f * R);
            debris.Add(new Debris { kind = 1, x = ap.X, y = ap.Y, vx = side * RR(2, 5) * s, vy = -RR(3, 7) * s, ang = side * -30, angVel = RR(-15, 15), size = R * 1.2f, life = 40 });
        }
        PointF np = Rot(head.x, head.y, th, 0.4f * r, 0.05f * r);
        debris.Add(new Debris { kind = 2, x = np.X, y = np.Y, vx = RR(-3, 3) * s, vy = -RR(3, 6) * s, ang = th, angVel = RR(-20, 20), size = r * 0.85f, life = 40 });
        for (int k = 0; k < 7; k++)
        {
            PointF cp = Rot(head.x, head.y, th, RR(-0.4f, 0.4f) * r, RR(-0.2f, 0.4f) * r);
            debris.Add(new Debris { kind = 3, x = cp.X, y = cp.Y, vx = RR(-4, 4) * s, vy = -RR(2, 6) * s, size = Math.Max(3, r * 0.13f), life = 40 });
        }
        for (int k = -1; k <= 1; k++)
        {
            PointF cp = Rot(mid.x, mid.y, tb, 0, k * 0.38f * R);
            debris.Add(new Debris { kind = 3, x = cp.X, y = cp.Y, vx = RR(-4, 4) * s, vy = -RR(2, 6) * s, size = Math.Max(4, R * 0.16f), life = 40 });
        }
        Say("Pat!", head.x, head.y - head.r * 2);
    }

    void Shatter(Body b)
    {
        if (b.below != null) BreakJoint(b.below);
        if (b.above != null) BreakJoint(b.above);
        if (held == b) held = null;
        bodies.Remove(b);

        float vx = b.x - b.px;
        float area = (float)Math.PI * b.r * b.r;
        // kismen yere yapis, gerisi parcalara ayrilsin
        float surf; WinInfo w;
        if (FindSupport(b.x, b.y, b.y + b.r + 20 * s, 30 * s, out surf, out w)) Deposit(w, b.x, area * 0.3f);
        float rest = area * 0.7f;
        while (rest > 0 && chunks.Count < 4000)
        {
            float cr = RR(1.5f, Math.Max(2f, Math.Min(9, b.r / 3.2f / s))) * s;
            rest -= (float)Math.PI * cr * cr;
            double a = R01() * Math.PI * 2;
            float dist = R01() * b.r * 0.85f;
            float ox = (float)Math.Cos(a) * dist, oy = (float)Math.Sin(a) * dist;
            float sp = RR(1.5f, 6f) * s * (1 + b.r / (60 * s));
            AddChunk(b.x + ox, Math.Min(b.y + oy, b.y + b.r * 0.3f), (float)Math.Cos(a) * sp + vx * 0.4f, -Math.Abs((float)Math.Sin(a)) * sp * 1.1f - 1.5f * s, cr);
        }
    }

    void UpdateChunks()
    {
        for (int i = chunks.Count - 1; i >= 0; i--)
        {
            Chunk c = chunks[i];
            float py = c.y;
            c.vx *= 0.99f;
            c.vy += G * 0.95f;
            c.x += c.vx; c.y += c.vy;
            if (c.x < -50 || c.x > W + 50 || c.y > H + 50) { chunks.RemoveAt(i); continue; }
            if (c.x < 0 || c.x >= W) continue;
            float surf; WinInfo w;
            if (c.vy > 0 && FindSupport(c.x, py + c.r * 0.4f, c.y + c.r * 0.4f, 0, out surf, out w))
            {
                Deposit(w, c.x, (float)Math.PI * c.r * c.r * 0.9f);
                chunks.RemoveAt(i);
            }
        }
    }

    void UpdateDebris()
    {
        for (int i = debris.Count - 1; i >= 0; i--)
        {
            Debris d = debris[i];
            d.life -= 1f / 30f;
            if (d.life <= 0 || d.y > H + 100) { debris.RemoveAt(i); continue; }
            if (d.resting)
            {
                // altindaki destek gitti mi?
                float s2; WinInfo w2;
                if (!FindSupport(d.x, d.y, d.y + HalfExt(d) + 4 * s, 6 * s, out s2, out w2)) d.resting = false;
                else continue;
            }
            float py = d.y;
            d.vy += G; d.vx *= 0.995f;
            d.x += d.vx; d.y += d.vy; d.ang += d.angVel;
            if (d.x < 0) { d.x = 0; d.vx = -d.vx * 0.4f; }
            if (d.x > W - 1) { d.x = W - 1; d.vx = -d.vx * 0.4f; }
            float he = HalfExt(d);
            float surf; WinInfo w;
            if (d.vy > 0 && FindSupport(d.x, py + he, d.y + he, 4 * s, out surf, out w))
            {
                float imp = d.vy;
                if ((d.kind == 4 && imp > 6 * s) || (d.kind == 5 && imp > 4 * s && d.life > 2))
                {
                    // buz kirilir
                    int nshard = d.kind == 4 ? 5 + (int)(d.size / (8 * s)) : 0;
                    for (int k = 0; k < nshard; k++)
                        debris.Add(new Debris { kind = 5, x = d.x + RR(-4, 4) * s, y = surf - 3 * s, vx = RR(-4, 4) * s, vy = -RR(2, 6) * s, ang = R01() * 360, angVel = RR(-25, 25), size = RR(2, 5) * s, life = RR(1.5f, 3f) });
                    debris.RemoveAt(i);
                    continue;
                }
                d.y = surf - he + 2 * s;
                d.vy = -imp * 0.3f;
                d.vx *= 0.6f;
                d.angVel *= 0.5f;
                if (Math.Abs(d.vy) < 1.2f * s && Math.Abs(d.vx) < 0.4f * s)
                {
                    d.vy = 0; d.vx = 0; d.angVel = 0; d.resting = true;
                    if (d.kind == 0) d.ang = 0;             // sapka dik dursun
                    if (d.kind == 1 || d.kind == 2 || d.kind == 4) d.ang = (d.ang % 180 + 180) % 180 < 90 ? 0 : 180;
                }
            }
        }
    }

    float HalfExt(Debris d)
    {
        switch (d.kind)
        {
            case 0: return d.size * 0.62f;
            case 1: return 3 * s;
            case 2: return d.size * 0.14f;
            case 4: return d.resting ? d.w * 0.5f : d.size * 0.5f;
            default: return d.size * 0.5f;
        }
    }

    static float TiltDeg(Body lower, Body upper)
    {
        return (float)(Math.Atan2(upper.x - lower.x, lower.y - upper.y) * 180 / Math.PI);
    }

    // =====================================================================
    //  FARE
    // =====================================================================
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        for (int i = bodies.Count - 1; i >= 0; i--)
        {
            Body b = bodies[i];
            float dx = e.X - b.x, dy = e.Y - b.y;
            if (dx * dx + dy * dy > b.r * b.r) continue;
            if (e.Button == MouseButtons.Right)
            {
                b.px = b.x; b.py = b.y - 2 * s;
                Shatter(b);
                return;
            }
            if (e.Button == MouseButtons.Left)
            {
                held = b; b.held = true; b.throwVx = b.throwVy = 0;
                return;
            }
        }
        if (e.Button != MouseButtons.Left) return;

        // pencere ustundeki kar
        foreach (WinInfo w in zOrder)
        {
            if (w.noSnow || !capsOn) continue;
            int i = (e.X - w.rect.Left) / CW;
            if (e.X < w.rect.Left || i < 0 || i >= w.cap.Length || !w.vis[i]) continue;
            if (w.cap[i] > 4 * s && e.Y >= w.rect.Top - w.cap[i] - 6 * s && e.Y <= w.rect.Top + 3)
            {
                TakeSnow(w, e.X - 8 * s, e.X + 8 * s, 2.5f * s);
                StartHeld(e.X, w.rect.Top - w.cap[i] - 7 * s);
                return;
            }
        }
        int c = Col(e.X);
        if (h[c] > 5 * s && e.Y >= groundY - h[c] - 6 * s && e.Y <= groundY + 4)
        {
            TakeSnow(null, e.X - 8 * s, e.X + 8 * s, 2.5f * s);
            StartHeld(e.X, Ground(e.X) - 7 * s);
        }
    }

    void StartHeld(float x, float y)
    {
        Body b = NewBall(x, y, 7 * s);
        b.held = true;
        held = b;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (held == null || e.Button != MouseButtons.Left) return;
        Body b = held;
        held = null;
        b.held = false;
        float max = 45 * s;
        float vx = Math.Max(-max, Math.Min(max, b.throwVx)), vy = Math.Max(-max, Math.Min(max, b.throwVy));
        b.px = b.x - vx; b.py = b.y - vy;
    }

    // =====================================================================
    //  CIZIM
    // =====================================================================
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.None;
        g.TextRenderingHint = TextRenderingHint.SingleBitPerPixelGridFit;
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;

        DrawFlakes(g, 0);
        DrawGroundPile(g);
        DrawCaps(g);
        DrawRainWater(g);
        foreach (Vehicle v in vehicles) DrawVehicle(g, v);
        DrawDebris(g, true);
        DrawBodies(g);
        DrawDebris(g, false);
        foreach (Chunk c in chunks)
        {
            int ri = Math.Max(1, Math.Min(11, (int)Math.Round(c.r)));
            Bitmap bm = chunkSprites[ri, c.variant];
            g.DrawImageUnscaled(bm, (int)(c.x - bm.Width / 2), (int)(c.y - bm.Height / 2));
        }
        DrawFlakes(g, 1);
        DrawFlakes(g, 2);
        DrawWeather(g);
        DrawMessages(g);
    }

    void DrawFlakes(Graphics g, int layer)
    {
        foreach (Flake f in flakes)
        {
            if (f.layer != layer) continue;
            Bitmap[] frames = flakeSprites[f.kind];
            int fi = ((int)(f.rot / 5f) % 12 + 12) % 12;
            Bitmap bm = frames[fi];
            g.DrawImageUnscaled(bm, (int)(f.x - bm.Width / 2), (int)(f.y - bm.Height / 2));
        }
    }

    void DrawSnowShape(Graphics g, PointF[] poly, PointF[] top, float topY, float botY)
    {
        if (botY - topY < 2) botY = topY + 2;
        using (LinearGradientBrush lg = new LinearGradientBrush(new PointF(0, topY - 1), new PointF(0, botY + 1), Color.FromArgb(252, 253, 255), Color.FromArgb(206, 221, 242)))
        {
            ColorBlend cb = new ColorBlend(3);
            cb.Colors = new Color[] { Color.FromArgb(253, 254, 255), Color.FromArgb(240, 245, 252), Color.FromArgb(203, 219, 241) };
            cb.Positions = new float[] { 0f, 0.55f, 1f };
            lg.InterpolationColors = cb;
            g.FillPolygon(lg, poly);
        }
        if (top.Length > 1)
        {
            g.DrawLines(pEdge, top);
            // ust kenarin hemen altinda parlak serit
            PointF[] hi = new PointF[top.Length];
            for (int i = 0; i < top.Length; i++) hi[i] = new PointF(top[i].X, top[i].Y + 2.5f * s);
            using (Pen p = new Pen(Color.White, Math.Max(1, 2 * s))) g.DrawLines(p, hi);
        }
    }

    void DrawGroundPile(Graphics g)
    {
        // kar olmayan yerlerde hicbir sey cizme (eskiden altta beyaz cizgi kaliyordu)
        float minH = 1.5f * s;
        int i0 = 0;
        while (i0 < N)
        {
            if (h[i0] < minH) { i0++; continue; }
            int st = i0;
            while (i0 < N && h[i0] >= minH) i0++;
            int cnt = i0 - st;
            PointF[] top = new PointF[cnt + 1];
            for (int k = 0; k < cnt; k++) top[k] = new PointF((st + k) * CW, groundY - h[st + k]);
            top[cnt] = new PointF(Math.Min(W, (st + cnt) * CW), groundY - h[st + cnt - 1] * 0.5f);
            PointF[] poly = new PointF[cnt + 3];
            poly[0] = new PointF(st * CW, groundY + 2);
            Array.Copy(top, 0, poly, 1, cnt + 1);
            poly[cnt + 2] = new PointF(top[cnt].X, groundY + 2);
            DrawSnowShape(g, poly, top, groundY - maxH * 0.6f, groundY);
        }

        // doku: kar icindeki kumelenmeler
        for (int i = 0; i < texX.Length; i++)
        {
            float hh = h[Col(texX[i])];
            if (hh < 7 * s) continue;
            float y = groundY - hh * texF[i];
            g.FillRectangle(i % 3 == 0 ? bTex2 : bTex, texX[i], y, i % 4 == 0 ? 3 : 2, 2);
        }
        // pirilti
        for (int i = 0; i < spX.Length; i++)
        {
            float v = (float)Math.Sin(t * spF[i] + spP[i]);
            if (v < 0.9f) continue;
            float hh = h[Col(spX[i])];
            if (hh < 3 * s) continue;
            float y = groundY - hh + 3 * s + (i % 5) * s;
            Sparkle(g, spX[i], y, v > 0.97f ? 3 : 2, i % 2 == 0);
        }
    }

    void Sparkle(Graphics g, float x, float y, int len, bool gold)
    {
        Pen p = gold ? pSparkA : pSparkB;
        g.DrawLine(p, x - len, y, x + len, y);
        g.DrawLine(p, x, y - len, x, y + len);
        g.FillRectangle(Brushes.White, x, y, 1, 1);
    }

    void DrawCaps(Graphics g)
    {
        if (!capsOn) return;
        foreach (WinInfo w in zOrder)
        {
            if (w.noSnow) continue;
            int n = w.cap.Length;
            int i = 0;
            while (i < n)
            {
                if (!w.vis[i] || w.cap[i] < 0.5f * s) { i++; continue; }
                int st = i;
                while (i < n && w.vis[i] && w.cap[i] >= 0.5f * s) i++;
                int en = i - 1;
                int cnt = en - st + 1;
                PointF[] top = new PointF[cnt + 1];
                float minY = w.rect.Top;
                for (int k = 0; k < cnt; k++)
                {
                    int hj = (int)(((uint)(st + k) * 2654435761u) >> 29) % 3 - 1;   // kucuk puruzler
                    float cy = w.cap[st + k] > 3 * s ? hj * s : 0;
                    top[k] = new PointF(w.rect.Left + (st + k) * CW, w.rect.Top - w.cap[st + k] + cy);
                    if (top[k].Y < minY) minY = top[k].Y;
                }
                top[cnt] = new PointF(w.rect.Left + (en + 1) * CW, w.rect.Top - w.cap[en]);
                PointF[] poly = new PointF[cnt + 3];
                poly[0] = new PointF(top[0].X, w.rect.Top + 1);
                Array.Copy(top, 0, poly, 1, cnt + 1);
                poly[cnt + 2] = new PointF(top[cnt].X, w.rect.Top + 1);
                DrawSnowShape(g, poly, top, w.rect.Top - maxCap * 0.8f, w.rect.Top);
                // pencere kenarina oturan golge cizgisi
                g.DrawLine(pEdge2, top[0].X, w.rect.Top + 1, top[cnt].X, w.rect.Top + 1);
                // pirilti
                for (int k = st; k <= en; k += 7)
                {
                    int hsh = (k * 7919 + (int)(w.hwnd.ToInt64() & 0xffff)) % 13;
                    if (hsh != 0 || w.cap[k] < 3 * s) continue;
                    float v = (float)Math.Sin(t * (2 + k % 3) + k);
                    if (v > 0.88f) Sparkle(g, w.rect.Left + k * CW, w.rect.Top - w.cap[k] + 3 * s, 2, k % 2 == 0);
                }
            }
            // buz sarkitlari
            foreach (Icicle ic in w.icicles)
            {
                int ci = (int)(ic.off / CW);
                if (ci < 0 || ci >= n || !w.vis[ci] || ic.len < 2 * s) continue;
                DrawIcicle(g, w.rect.Left + ic.off, w.rect.Top, ic.w, ic.len);
            }
        }
    }

    void DrawIcicle(Graphics g, float x, float y, float wdt, float len)
    {
        PointF[] tri = { new PointF(x - wdt / 2, y), new PointF(x + wdt / 2, y), new PointF(x + wdt * 0.1f, y + len * 0.7f), new PointF(x, y + len) };
        using (SolidBrush ice = new SolidBrush(Color.FromArgb(205, 234, 252))) g.FillPolygon(ice, tri);
        g.DrawPolygon(pIceEdge, tri);
        using (Pen hl = new Pen(Color.White, 1)) g.DrawLine(hl, x - wdt * 0.2f, y + 1, x - wdt * 0.02f, y + len * 0.75f);
    }

    void DrawBodies(Graphics g)
    {
        // golgeler
        foreach (Body b in bodies)
        {
            if (!b.grounded || b.held || b.below != null) continue;
            g.FillEllipse(bShadow, b.x - b.r * 0.85f, b.supY - b.r * 0.1f, b.r * 1.7f, b.r * 0.24f);
        }
        // once kardan adamlarin kollari (govdenin arkasinda)
        foreach (Body b in bodies)
        {
            if (!b.snowman || b.below != null) continue;
            List<Body> ch = Chain(b);
            if (ch.Count == 3) DrawArms(g, b, ch[0], ch[1]);
        }
        foreach (Body b in bodies) DrawBall(g, b);
        foreach (Body b in bodies)
        {
            if (!b.snowman || b.below != null) continue;
            List<Body> ch = Chain(b);
            if (ch.Count == 3) DrawSnowmanFace(g, b, ch[0], ch[1], ch[2]);
        }
    }

    void DrawBall(Graphics g, Body b)
    {
        float r = b.r, x = b.x, y = b.y;
        using (GraphicsPath gp = new GraphicsPath())
        {
            gp.AddEllipse(x - r, y - r, 2 * r, 2 * r);
            using (PathGradientBrush pb = new PathGradientBrush(gp))
            {
                pb.CenterColor = Color.White;
                pb.SurroundColors = new Color[] { Color.FromArgb(200, 216, 239) };
                pb.CenterPoint = new PointF(x - r * 0.35f, y - r * 0.4f);
                pb.FocusScales = new PointF(0.35f, 0.35f);
                g.FillPath(pb, gp);
            }
        }
        // kar kumelenmesi dokusu (top yuvarlandikca doner)
        for (int k = 0; k < 10; k++)
        {
            double a = b.tA[k] + b.rot;
            float cx = x + (float)Math.Cos(a) * b.tR[k] * r, cy = y + (float)Math.Sin(a) * b.tR[k] * r;
            float sz = Math.Max(2, b.tS[k] * r);
            g.FillEllipse(k % 3 == 0 ? bTex2 : bTex, cx - sz / 2, cy - sz / 2, sz, sz * 0.8f);
        }
        g.DrawEllipse(pEdge, x - r, y - r, 2 * r, 2 * r);
    }

    void DrawArms(Graphics g, Body baseB, Body lower, Body body)
    {
        float R = body.r;
        GraphicsState st = g.Save();
        g.TranslateTransform(body.x, body.y);
        g.RotateTransform(TiltDeg(lower, body));
        for (int side = -1; side <= 1; side += 2)
        {
            float ang = (32 + baseB.armAng * side) * (float)Math.PI / 180;
            float sx = side * 0.65f * R, sy = -0.25f * R;
            float L = 1.3f * R;
            float ex = sx + side * L * (float)Math.Cos(ang), ey = sy - L * (float)Math.Sin(ang);
            g.DrawLine(pBrown, sx, sy, ex, ey);
            float mx = sx + (ex - sx) * 0.7f, my = sy + (ey - sy) * 0.7f;
            g.DrawLine(pBrown, mx, my, mx + side * 0.15f * R, my - 0.3f * R);
            g.DrawLine(pBrown, ex, ey, ex + side * 0.2f * R, ey - 0.12f * R);
            g.DrawLine(pBrown, ex, ey, ex + side * 0.05f * R, ey - 0.25f * R);
        }
        g.Restore(st);
    }

    void DrawSnowmanFace(Graphics g, Body baseB, Body lower, Body mid, Body head)
    {
        // dugmeler
        GraphicsState st = g.Save();
        g.TranslateTransform(mid.x, mid.y);
        g.RotateTransform(TiltDeg(lower, mid));
        float R = mid.r;
        for (int k = -1; k <= 1; k++)
        {
            float d = Math.Max(4, R * 0.16f);
            g.FillEllipse(bCoal, -d / 2, k * R * 0.38f - d / 2, d, d);
            g.FillRectangle(Brushes.Gray, -d * 0.2f, k * R * 0.38f - d * 0.25f, 1, 1);
        }
        g.Restore(st);

        float r = head.r;
        st = g.Save();
        g.TranslateTransform(head.x, head.y);
        g.RotateTransform(TiltDeg(mid, head));
        // atki
        g.FillRectangle(bRed, -r * 0.88f, r * 0.62f, r * 1.76f, r * 0.3f);
        using (Pen stripe = new Pen(Color.White, Math.Max(2, r * 0.07f)))
            for (int k = -2; k <= 2; k++) g.DrawLine(stripe, k * r * 0.33f, r * 0.63f, k * r * 0.33f, r * 0.9f);
        GraphicsState st2 = g.Save();
        g.TranslateTransform(r * 0.4f, r * 0.75f);
        g.RotateTransform(-baseB.hatAng * 0.8f);
        g.FillRectangle(bRed, 0, 0, r * 0.3f, r * 0.95f);
        using (Pen fr = new Pen(Color.FromArgb(205, 30, 45), 1))
            for (int k = 0; k < 4; k++) g.DrawLine(fr, k * r * 0.09f, r * 0.95f, k * r * 0.09f, r * 1.08f);
        g.Restore(st2);
        // gozler
        float er = Math.Max(3, r * 0.14f);
        g.FillEllipse(bCoal, -r * 0.35f - er / 2, -r * 0.22f - er / 2, er, er);
        g.FillEllipse(bCoal, r * 0.28f - er / 2, -r * 0.22f - er / 2, er, er);
        g.FillRectangle(Brushes.White, -r * 0.37f, -r * 0.26f, 1, 1);
        g.FillRectangle(Brushes.White, r * 0.26f, -r * 0.26f, 1, 1);
        // havuc
        g.FillPolygon(bOrange, new PointF[] { new PointF(-r * 0.03f, -r * 0.07f), new PointF(-r * 0.03f, r * 0.17f), new PointF(r * 0.85f, r * 0.08f) });
        using (Pen cl = new Pen(Color.FromArgb(200, 95, 10), 1))
        {
            g.DrawLine(cl, r * 0.2f, -r * 0.02f, r * 0.2f, r * 0.1f);
            g.DrawLine(cl, r * 0.42f, r * 0.02f, r * 0.42f, r * 0.11f);
        }
        // gulumseme
        float mr = Math.Max(2.5f, r * 0.08f);
        for (int k = -2; k <= 2; k++)
        {
            float mx = k * r * 0.15f, my = r * 0.38f - (2 - Math.Abs(k)) * r * 0.05f;
            g.FillEllipse(bCoal, mx - mr / 2, my - mr / 2, mr, mr);
        }
        // sapka (sallanir)
        g.TranslateTransform(0, -r * 0.85f);
        g.RotateTransform(baseB.hatAng);
        DrawHat(g, r, -0.0f, baseB.hatSnow);
        g.Restore(st);
    }

    // sapka: brim'in alt-orta noktasi (0, yOff) referans
    void DrawHat(Graphics g, float r, float yOff, float snow)
    {
        g.FillRectangle(bHat, -r * 0.95f, yOff - r * 0.07f, r * 1.9f, r * 0.2f);
        g.FillRectangle(bHat, -r * 0.6f, yOff - r * 1.0f, r * 1.2f, r * 0.95f);
        g.FillRectangle(bRed, -r * 0.6f, yOff - r * 0.27f, r * 1.2f, r * 0.18f);
        using (SolidBrush hl = new SolidBrush(Color.FromArgb(70, 70, 82)))
            g.FillRectangle(hl, -r * 0.48f, yOff - r * 0.95f, Math.Max(2, r * 0.08f), r * 0.6f);
        if (snow > 0.02f)
        {
            float sh = snow * r;
            g.FillEllipse(bSnow, -r * 0.66f, yOff - r * 1.0f - sh * 0.8f, r * 1.32f, sh * 1.6f);
            g.DrawArc(pEdge2, -r * 0.66f, yOff - r * 1.0f - sh * 0.8f, r * 1.32f, sh * 1.6f, 180, 180);
            g.FillRectangle(bSnow, -r * 0.95f, yOff - r * 0.07f - 2, r * 0.3f, 2);
            g.FillRectangle(bSnow, r * 0.62f, yOff - r * 0.07f - 2, r * 0.3f, 2);
        }
    }

    void DrawDebris(Graphics g, bool behind)
    {
        foreach (Debris d in debris)
        {
            if ((d.kind == 1) != behind) continue;
            GraphicsState st = g.Save();
            g.TranslateTransform(d.x, d.y);
            g.RotateTransform(d.ang);
            switch (d.kind)
            {
                case 0: DrawHat(g, d.size, d.size * 0.55f, 0); break;
                case 1:
                    {
                        float L = d.size;
                        g.DrawLine(pBrown, -L / 2, 0, L / 2, 0);
                        g.DrawLine(pBrown, L * 0.2f, 0, L * 0.32f, -L * 0.22f);
                        g.DrawLine(pBrown, L / 2, 0, L * 0.62f, -L * 0.1f);
                        g.DrawLine(pBrown, -L * 0.1f, 0, -L * 0.02f, L * 0.15f);
                    }
                    break;
                case 2:
                    g.FillPolygon(bOrange, new PointF[] { new PointF(-d.size * 0.45f, -d.size * 0.13f), new PointF(-d.size * 0.45f, d.size * 0.13f), new PointF(d.size * 0.5f, 0) });
                    break;
                case 3:
                    g.FillEllipse(bCoal, -d.size / 2, -d.size / 2, d.size, d.size);
                    break;
                case 4:
                    {
                        float L = d.size, wd = d.w;
                        PointF[] tri = { new PointF(-wd / 2, -L / 2), new PointF(wd / 2, -L / 2), new PointF(wd * 0.1f, L * 0.2f), new PointF(0, L / 2) };
                        using (SolidBrush ice = new SolidBrush(Color.FromArgb(205, 234, 252))) g.FillPolygon(ice, tri);
                        g.DrawPolygon(pIceEdge, tri);
                    }
                    break;
                case 5:
                    {
                        float z = d.size;
                        PointF[] tri = { new PointF(-z, -z * 0.4f), new PointF(z, -z * 0.2f), new PointF(0, z) };
                        using (SolidBrush ice = new SolidBrush(Color.FromArgb(215, 240, 255))) g.FillPolygon(ice, tri);
                        g.DrawPolygon(pIceEdge, tri);
                    }
                    break;
            }
            g.Restore(st);
        }
    }

    void DrawMessages(Graphics g)
    {
        foreach (Msg m in msgs)
        {
            SizeF sz = g.MeasureString(m.text, msgFont);
            float x = Math.Max(5, Math.Min(W - sz.Width - 5, m.x - sz.Width / 2));
            float y = Math.Max(5, m.y);
            using (SolidBrush sh = new SolidBrush(Color.FromArgb(20, 40, 90)))
                for (int ox = -2; ox <= 2; ox += 2)
                    for (int oy = -2; oy <= 2; oy += 2)
                        g.DrawString(m.text, msgFont, sh, x + ox, y + oy);
            g.DrawString(m.text, msgFont, Brushes.White, x, y);
        }
    }

    // ---------------- ARACLAR ----------------
    void DrawVehicle(Graphics g, Vehicle v)
    {
        float baseY = Ground(Math.Max(0, Math.Min(W - 1, v.x)));
        GraphicsState state = g.Save();
        g.TranslateTransform(v.x, baseY + 3 * s);
        g.ScaleTransform(v.dir * s, s);
        if (v.kind == 0) DrawPlow(g, v); else DrawSnowmobile(g);
        g.Restore(state);
    }

    void DrawPlow(Graphics g, Vehicle v)
    {
        using (SolidBrush ob = new SolidBrush(Color.FromArgb(240, 140, 20)))
        using (SolidBrush db = new SolidBrush(Color.FromArgb(190, 100, 10)))
        using (SolidBrush glass = new SolidBrush(Color.FromArgb(160, 205, 240)))
        using (SolidBrush steel = new SolidBrush(Color.FromArgb(120, 130, 145)))
        using (SolidBrush tire = new SolidBrush(Color.FromArgb(35, 35, 40)))
        using (SolidBrush hub = new SolidBrush(Color.FromArgb(170, 170, 175)))
        using (Pen outline = new Pen(Color.FromArgb(60, 40, 20), 2))
        {
            g.FillRectangle(db, -85, -68, 62, 30); g.DrawRectangle(outline, -85, -68, 62, 30);
            g.FillRectangle(bSnow, -85, -74, 62, 6);               // kasanin ustunde kar
            g.FillRectangle(ob, -88, -42, 150, 22); g.DrawRectangle(outline, -88, -42, 150, 22);
            using (SolidBrush stripe = new SolidBrush(Color.FromArgb(250, 250, 250))) g.FillRectangle(stripe, -88, -30, 150, 4);
            g.FillRectangle(ob, -18, -86, 62, 46); g.DrawRectangle(outline, -18, -86, 62, 46);
            g.FillRectangle(glass, -10, -80, 46, 24);
            using (Pen gl = new Pen(Color.White, 2)) g.DrawLine(gl, -4, -60, 10, -78);
            bool on = ((int)(t * 4)) % 2 == 0;
            using (SolidBrush lamp = new SolidBrush(on ? Color.FromArgb(255, 220, 30) : Color.FromArgb(200, 90, 10)))
                g.FillRectangle(lamp, 6, -96, 14, 10);
            g.FillRectangle(steel, 60, -34, 12, 8);
            PointF[] blade = { new PointF(68, -52), new PointF(84, -60), new PointF(94, -3), new PointF(70, -4) };
            g.FillPolygon(steel, blade); g.DrawPolygon(outline, blade);
            foreach (float wx in new float[] { -58, 32 })
            {
                g.FillEllipse(tire, wx - 16, -32, 32, 32);
                g.FillEllipse(hub, wx - 6, -22, 12, 12);
            }
        }
        float mr = Math.Min(48, 4 + (float)Math.Sqrt(v.pushed / (s * s)) * 0.35f);
        if (mr > 5)
        {
            g.FillEllipse(bSnow, 90 - mr * 0.3f, -mr * 1.3f, mr * 1.6f, mr * 1.4f);
            using (Pen p = new Pen(EDGE, 2)) g.DrawArc(p, 90 - mr * 0.3f, -mr * 1.3f, mr * 1.6f, mr * 1.4f, 180, 180);
        }
    }

    void DrawSnowmobile(Graphics g)
    {
        using (Pen ski = new Pen(Color.FromArgb(50, 50, 60), 4))
        {
            g.DrawLine(ski, -50, -2, 48, -2);
            g.DrawLine(ski, 48, -2, 60, -12);
            g.DrawLine(ski, 30, -2, 30, -16);
        }
        using (SolidBrush track = new SolidBrush(Color.FromArgb(45, 45, 50))) g.FillRectangle(track, -48, -18, 52, 14);
        using (SolidBrush body = new SolidBrush(Color.FromArgb(210, 30, 40)))
            g.FillPolygon(body, new PointF[] { new PointF(-52, -18), new PointF(48, -18), new PointF(56, -30), new PointF(22, -42), new PointF(-44, -36) });
        using (SolidBrush glass = new SolidBrush(Color.FromArgb(160, 205, 240)))
            g.FillPolygon(glass, new PointF[] { new PointF(16, -42), new PointF(28, -62), new PointF(34, -40) });
        using (SolidBrush suit = new SolidBrush(Color.FromArgb(40, 70, 160)))
        {
            g.FillRectangle(suit, -24, -72, 22, 36);
            g.FillRectangle(suit, -10, -46, 26, 10);
        }
        using (Pen arm = new Pen(Color.FromArgb(40, 70, 160), 7)) g.DrawLine(arm, -6, -64, 20, -48);
        using (SolidBrush helmet = new SolidBrush(Color.FromArgb(240, 240, 245))) g.FillEllipse(helmet, -24, -94, 22, 22);
        using (SolidBrush visor = new SolidBrush(Color.FromArgb(30, 30, 40))) g.FillRectangle(visor, -10, -88, 9, 8);
    }
}

// =====================================================================

// KarHava - Auto mod: kullanicinin konumundaki gercek hava durumunu ekrana yansitir.
// Konum: once Windows konum servisi, olmazsa IP'den yaklasik konum.
// Hava: Open-Meteo (ucretsiz, anahtar gerektirmez).

class Drop { public float x, y, vy, len; }

partial class SnowForm
{
    // ---- durum ----
    bool autoMode, fetching, haveLoc;
    double lat, lon;
    string place = "";
    DateTime nextFetch = DateTime.MinValue;

    // hava etkileri (manuel modda: kar 1, digerleri 0)
    float wxSnow = 1, wxRain, wxWindX, wxTemp = float.NaN;
    bool wxThunder;
    string wxDesc = "";

    readonly List<Drop> drops = new List<Drop>();
    float boltTime, nextBolt = 10;
    PointF[] bolt;

    ToolStripMenuItem autoItem, infoItem, manualSnowItem;

    static string SettingsPath
    {
        get
        {
            string root = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string d = Path.Combine(root, "SnowHere");
            Directory.CreateDirectory(d);
            string f = Path.Combine(d, "ayarlar.txt");
            // eski surumun (KarMasaustu) ayarlarini bir kereligine tasi
            string old = Path.Combine(Path.Combine(root, "KarMasaustu"), "ayarlar.txt");
            try { if (!File.Exists(f) && File.Exists(old)) File.Copy(old, f); } catch { }
            return f;
        }
    }

    void LoadSettings()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                Dictionary<string, string> d = new Dictionary<string, string>();
                foreach (string line in File.ReadAllLines(SettingsPath))
                {
                    int eq = line.IndexOf('=');
                    if (eq > 0) d[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
                }
                Func<string, float, float> F = (k, def) =>
                {
                    float v; string sv;
                    return d.TryGetValue(k, out sv) && float.TryParse(sv, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : def;
                };
                Func<string, bool, bool> B = (k, def) => { string sv; return d.TryGetValue(k, out sv) ? sv == "1" : def; };

                snowAmount = F("kar", 1); snowing = B("kar_yagsin", true);
                manRain = F("yagmur", 0); manWind = F("ruzgar_kmh", 0); manTemp = F("sicaklik", -2); manThunder = B("simsek", false);
                pilePct = F("kar_yuksekligi", 20); capsOn = B("pencere_kar", true); iciclesOn = B("sarkit", true);
                windPush = B("ruzgar", true); vehFreq = (int)F("araclar", 2); snowmanStorm = B("kardan_adam_firtina", true);
                perfMode = (int)F("performans", 0);

                string city; double la, lo;
                if (d.TryGetValue("city", out city) && city != "" &&
                    double.TryParse(d.ContainsKey("lat") ? d["lat"] : "", NumberStyles.Float, CultureInfo.InvariantCulture, out la) &&
                    double.TryParse(d.ContainsKey("lon") ? d["lon"] : "", NumberStyles.Float, CultureInfo.InvariantCulture, out lo))
                { haveManual = true; manCity = city; manLat = la; manLon = lo; }

                if (B("auto", false)) SetAuto(true, false);
            }
        }
        catch { }
        ApplySettingsEffects();
    }

    void SaveSettings()
    {
        try
        {
            CultureInfo ci = CultureInfo.InvariantCulture;
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("auto=" + (autoMode ? "1" : "0"));
            sb.AppendLine("kar=" + snowAmount.ToString(ci));
            sb.AppendLine("kar_yagsin=" + (snowing ? "1" : "0"));
            sb.AppendLine("yagmur=" + manRain.ToString(ci));
            sb.AppendLine("ruzgar_kmh=" + manWind.ToString(ci));
            sb.AppendLine("sicaklik=" + manTemp.ToString(ci));
            sb.AppendLine("simsek=" + (manThunder ? "1" : "0"));
            sb.AppendLine("kar_yuksekligi=" + pilePct.ToString(ci));
            sb.AppendLine("pencere_kar=" + (capsOn ? "1" : "0"));
            sb.AppendLine("sarkit=" + (iciclesOn ? "1" : "0"));
            sb.AppendLine("ruzgar=" + (windPush ? "1" : "0"));
            sb.AppendLine("araclar=" + vehFreq);
            sb.AppendLine("kardan_adam_firtina=" + (snowmanStorm ? "1" : "0"));
            sb.AppendLine("performans=" + perfMode);
            if (haveManual)
            {
                sb.AppendLine("city=" + manCity);
                sb.AppendLine("lat=" + manLat.ToString(ci));
                sb.AppendLine("lon=" + manLon.ToString(ci));
            }
            File.WriteAllText(SettingsPath, sb.ToString());
        }
        catch { }
    }

    // tepsi menusune Auto mod ogelerini ekler (en uste)
    void AddWeatherMenu(ContextMenuStrip menu, ToolStripMenuItem snowToggle)
    {
        manualSnowItem = snowToggle;
        autoItem = new ToolStripMenuItem("Auto mod (gerçek hava durumu)");
        autoItem.Click += (o, e) => SetAuto(!autoMode, true);
        infoItem = new ToolStripMenuItem("Hava: kapalı");
        infoItem.Enabled = false;
        infoItem.Visible = false;
        menu.Items.Insert(0, autoItem);
        menu.Items.Insert(1, infoItem);
        AddLocationMenu(menu, 2);
        menu.Items.Insert(5, new ToolStripSeparator());
        ToolStripMenuItem settingsItem = new ToolStripMenuItem("Ayarlar...");
        settingsItem.Font = new Font(settingsItem.Font, FontStyle.Bold);
        settingsItem.Click += (o, e) => ShowSettings();
        menu.Items.Insert(0, settingsItem);
        menu.Items.Insert(1, new ToolStripSeparator());
    }

    void SetAuto(bool on, bool save)
    {
        autoMode = on;
        if (autoItem != null) autoItem.Checked = on;
        if (infoItem != null) { infoItem.Visible = on; infoItem.Text = "Hava: alınıyor..."; }
        if (manualSnowItem != null) manualSnowItem.Enabled = !on;
        if (on)
        {
            nextFetch = DateTime.MinValue;   // hemen al
            wxSnow = 0; wxDesc = "";
            Say("Auto mod: hava durumu alınıyor...", W / 2f, 60 * s);
        }
        else
        {
            wxSnow = 1; wxRain = 0; wxWindX = 0; wxTemp = float.NaN; wxThunder = false;
            ApplyManualWeather();
            drops.Clear();
            SetTrayText("SnowHere! - sağ tık: menü");
            Say("Auto mod kapalı", W / 2f, 60 * s);
        }
        UpdateLocMenu();
        RefreshSettingsForm();
        if (save) SaveSettings();
    }

    void SetTrayText(string txt)
    {
        if (tray == null) return;
        tray.Text = txt.Length > 63 ? txt.Substring(0, 63) : txt;
    }

    // ---- her karede ----
    void WeatherTick()
    {
        if (autoMode && !fetching && DateTime.Now >= nextFetch) FetchWeather();

        // yagmur
        float rainNow = EffRain();
        if (rainNow > 0)
        {
            float rate = rainNow * 7f * (W / 1920f) * quality;
            int cnt = (int)rate + (R01() < rate - (int)rate ? 1 : 0);
            for (int i = 0; i < cnt && drops.Count < 2500; i++)
                drops.Add(new Drop { x = RR(-200, W + 200) * 1f, y = -20 * s, vy = RR(16, 22) * s, len = RR(10, 18) * s });
        }
        for (int i = drops.Count - 1; i >= 0; i--)
        {
            Drop d = drops[i];
            float py = d.y;
            d.x += EffWindX() * 1.4f;
            d.y += d.vy;
            if (d.y > H || d.x < -250 || d.x > W + 250) { drops.RemoveAt(i); continue; }
            if (d.x < 0 || d.x >= W) continue;
            float surf; WinInfo w;
            if (FindSupport(d.x, py, d.y, 0, out surf, out w))
            {
                // yagmur kari eritir
                if (w == null) { int c = Col(d.x); h[c] = Math.Max(0, h[c] - 0.25f * s); }
                else
                {
                    int c = (int)((d.x - w.rect.Left) / CW);
                    if (c >= 0 && c < w.cap.Length) w.cap[c] = Math.Max(0, w.cap[c] - 0.35f * s);
                }
                OnDropLanded(d.x, surf, w);
                drops.RemoveAt(i);
            }
        }

        // sicaklik 0'in ustundeyse kar yavasca erir, sarkitlar damlar
        if (!float.IsNaN(wxTemp) && wxTemp > 0.5f)
        {
            float melt = Math.Min(4f, wxTemp) * 0.0015f * s;
            for (int i = 0; i < N; i++) if (h[i] > 0) h[i] = Math.Max(0, h[i] - melt);
            foreach (WinInfo w in zOrder)
            {
                for (int i = 0; i < w.cap.Length; i++) if (w.cap[i] > 0) w.cap[i] = Math.Max(0, w.cap[i] - melt * 1.5f);
                for (int k = w.icicles.Count - 1; k >= 0; k--)
                {
                    w.icicles[k].len -= melt * 2;
                    if (w.icicles[k].len <= 0) w.icicles.RemoveAt(k);
                }
            }
        }

        // simsek
        if (boltTime > 0) boltTime -= 1f / 30f;
        if (wxThunder)
        {
            nextBolt -= 1f / 30f;
            if (nextBolt <= 0)
            {
                nextBolt = RR(6, 18);
                boltTime = 0.25f;
                List<PointF> p = new List<PointF>();
                float x = RR(W * 0.1f, W * 0.9f), y = 0;
                float bottom = RR(H * 0.35f, H * 0.65f);
                while (y < bottom) { p.Add(new PointF(x, y)); x += RR(-40, 40) * s; y += RR(25, 60) * s; }
                p.Add(new PointF(x, y));
                bolt = p.ToArray();
            }
        }
    }

    float WeatherWind(float baseWind)
    {
        return ((autoMode || testWind > 0 || manWind != 0) ? baseWind * 0.4f : baseWind) + EffWindX();
    }

    void DrawWeather(Graphics g)
    {
        if (drops.Count > 0)
        {
            using (Pen p = new Pen(Color.FromArgb(150, 175, 210), Math.Max(1, 1.4f * s)))
                foreach (Drop d in drops)
                    g.DrawLine(p, d.x, d.y, d.x - EffWindX() * 1.4f * (d.len / d.vy), d.y - d.len);
        }
        if (boltTime > 0 && bolt != null)
        {
            using (Pen glow = new Pen(Color.FromArgb(200, 210, 255), 6 * s)) g.DrawLines(glow, bolt);
            using (Pen core = new Pen(Color.White, 2 * s)) g.DrawLines(core, bolt);
        }
    }

    // ---- ag islemleri (arka planda) ----
    static string Download(string url)
    {
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        using (WebClient wc = new WebClient())
        {
            wc.Encoding = Encoding.UTF8;
            wc.Headers[HttpRequestHeader.UserAgent] = "SnowHere/1.0";
            return wc.DownloadString(url);
        }
    }

    static double Num(string json, string key)
    {
        Match m = Regex.Match(json, "\"" + Regex.Escape(key) + "\"\\s*:\\s*(-?[0-9]+(?:\\.[0-9]+)?)");
        if (!m.Success) throw new Exception(key + " yok");
        return double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
    }

    static string Str(string json, string key)
    {
        Match m = Regex.Match(json, "\"" + Regex.Escape(key) + "\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
        return m.Success ? Regex.Unescape(m.Groups[1].Value) : "";
    }

    void FetchWeather()
    {
        fetching = true;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                if (!haveLoc || (DateTime.Now - locTime).TotalMinutes > 60)
                    ResolveLocation();   // VPN algilama + en guvenilir konum kaynagi
                string url = string.Format(CultureInfo.InvariantCulture,
                    "https://api.open-meteo.com/v1/forecast?latitude={0:0.###}&longitude={1:0.###}" +
                    "&current=temperature_2m,weather_code,wind_speed_10m,wind_direction_10m&timezone=auto", lat, lon);
                string json = Download(url);
                int ci = json.IndexOf("\"current\":{", StringComparison.Ordinal);
                if (ci < 0) throw new Exception("Hava verisi okunamadı");
                string cur = json.Substring(ci);
                int code = (int)Num(cur, "weather_code");
                float temp = (float)Num(cur, "temperature_2m");
                float wind = (float)Num(cur, "wind_speed_10m");
                float dir = (float)Num(cur, "wind_direction_10m");
                BeginInvoke((MethodInvoker)(() => ApplyWeather(code, temp, wind, dir)));
            }
            catch (Exception ex)
            {
                string msg = ex.Message;
                BeginInvoke((MethodInvoker)(() =>
                {
                    fetching = false;
                    nextFetch = DateTime.Now.AddMinutes(2);
                    if (!autoMode) return;
                    infoItem.Text = "Hava alınamadı (2 dk sonra tekrar)";
                    SetTrayText("SnowHere! - hava durumu alınamadı");
                    Say("Hava durumu alınamadı: " + msg, W / 2f, 60 * s);
                }));
            }
        });
    }

    void ApplyWeather(int code, float temp, float windKmh, float dirDeg)
    {
        fetching = false;
        nextFetch = DateTime.Now.AddMinutes(10);
        if (!autoMode) return;

        float snow = 0, rain = 0; bool thunder = false; string d;
        switch (code)
        {
            case 0: d = "açık"; break;
            case 1: case 2: d = "parçalı bulutlu"; break;
            case 3: d = "kapalı"; break;
            case 45: case 48: d = "sisli"; break;
            case 51: rain = 0.3f; d = "hafif çisenti"; break;
            case 53: rain = 0.5f; d = "çisenti"; break;
            case 55: rain = 0.8f; d = "yoğun çisenti"; break;
            case 56: case 57: rain = 0.5f; snow = 0.3f; d = "dondurucu çisenti"; break;
            case 61: rain = 0.6f; d = "hafif yağmur"; break;
            case 63: rain = 1.2f; d = "yağmur"; break;
            case 65: rain = 2.2f; d = "şiddetli yağmur"; break;
            case 66: case 67: rain = 1.2f; snow = 0.4f; d = "dondurucu yağmur"; break;
            case 71: snow = 0.6f; d = "hafif kar"; break;
            case 73: snow = 1.3f; d = "kar"; break;
            case 75: snow = 2.6f; d = "yoğun kar"; break;
            case 77: snow = 0.4f; d = "kar taneleri"; break;
            case 80: rain = 0.8f; d = "hafif sağanak"; break;
            case 81: rain = 1.5f; d = "sağanak"; break;
            case 82: rain = 2.5f; d = "şiddetli sağanak"; break;
            case 85: snow = 1.2f; d = "kar sağanağı"; break;
            case 86: snow = 2.4f; d = "yoğun kar sağanağı"; break;
            case 95: rain = 1.6f; thunder = true; d = "gök gürültülü fırtına"; break;
            case 96: case 99: rain = 1.8f; thunder = true; d = "dolulu fırtına"; break;
            default: d = "kod " + code; break;
        }
        if (snow > 0 && windKmh > 35) { snow *= 1.5f; d += " (tipi)"; }

        // ruzgar: dirDeg ruzgarin GELDIGI yon (kuzeyden saat yonu). Ekranda doguya = saga.
        float toward = (float)((dirDeg + 180) * Math.PI / 180);
        wxWindKmh = windKmh;
        wxWindX = Math.Max(-6 * s, Math.Min(6 * s, (float)Math.Sin(toward) * windKmh * 0.08f * s));
        wxSnow = snow; wxRain = rain; wxThunder = thunder; wxTemp = temp;
        bool changed = d != wxDesc;
        wxDesc = d;

        string tStr = temp.ToString("0", CultureInfo.InvariantCulture) + "°C";
        string line = (place != "" ? place + ": " : "") + tStr + ", " + d;
        infoItem.Text = "Hava: " + line + ", rüzgâr " + windKmh.ToString("0", CultureInfo.InvariantCulture) + " km/sa";
        SetTrayText("SnowHere! (Auto) - " + line);
        if (changed) Say(line, W / 2f, 60 * s);
        AfterWeatherLocationInfo();
        RefreshSettingsForm();
    }
}

// =====================================================================

// KarKonum - konum bulma ve VPN algilama.
// Oncelik: 1) elle secilen sehir  2) Windows konum servisi (Wi-Fi/GPS, VPN'den etkilenmez)
//          3) IP konumu (VPN yoksa)  4) VPN varsa: bilgisayarin saat dilimi.
// Not: VPN tuneli bilerek atlatilmaz; kullanicinin gizlemek istedigi IP disari sizdirilmaz.

partial class SnowForm
{
    string locSource = "";
    DateTime locTime;
    volatile bool vpnDetected;
    string vpnWhy = "";
    bool haveManual, vpnHintShown;
    double manLat, manLon;
    string manCity = "";
    ToolStripMenuItem locItem, manualLocItem, autoLocItem;

    // ---------------- VPN algilama ----------------
    static readonly string[] vpnAdapterWords = {
        "vpn", "tap-windows", "tap-win32", "tap adapter", "wintun", "wireguard", "openvpn", "nordlynx",
        "protonvpn", "proton vpn", "mullvad", "surfshark", "expressvpn", "windscribe", "cyberghost",
        "hotspot shield", "anyconnect", "fortinet", "forticlient", "pangp", "globalprotect", "cloudflare warp",
        "softether", "pulse secure", "sonicwall", "check point", "ivpn", "pia ", "private internet access",
        "hide.me", "vyprvpn", "tunnelbear", "urban vpn", "planet vpn", "hola", "psiphon", "outline", "amnezia"
    };
    static readonly string[] notVpnWords = { "teredo", "isatap", "6to4", "loopback", "pseudo", "hyper-v", "vmware", "virtualbox", "tailscale", "zerotier", "hamachi", "bluetooth" };

    static readonly string[] hostingWords = {
        "m247", "datacamp", "digitalocean", "amazon", "aws", "google cloud", "microsoft azure", "ovh", "hetzner",
        "leaseweb", "choopa", "vultr", "linode", "akamai", "cloudflare", "hosting", "datacenter", "data center",
        "proton", "mullvad", "nord", "packethub", "tefincom", "clouvider", "zenlayer", "xtom", "cdn77", "datapacket",
        "hydra", "worldstream", "contabo", "server", "vpn"
    };

    // 1) aktif bir VPN ag bagdastiricisi var mi?
    static string FindVpnAdapter()
    {
        try
        {
            foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                string d = (ni.Description + " " + ni.Name).ToLowerInvariant();
                bool skip = false;
                foreach (string w in notVpnWords) if (d.Contains(w)) { skip = true; break; }
                if (skip) continue;
                bool hasV4 = false;
                foreach (UnicastIPAddressInformation ua in ni.GetIPProperties().UnicastAddresses)
                    if (ua.Address.AddressFamily == AddressFamily.InterNetwork && !ua.Address.ToString().StartsWith("169.254.")) hasV4 = true;
                if (!hasV4) continue;
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Ppp) return ni.Description;
                foreach (string w in vpnAdapterWords) if (d.Contains(w)) return ni.Description;
            }
        }
        catch { }
        return null;
    }

    // ---------------- saat dilimi -> yaklasik konum ----------------
    static readonly Dictionary<string, object[]> tzCities = new Dictionary<string, object[]>
    {
        { "Turkey Standard Time", new object[] { "Türkiye (İstanbul)", 41.01, 28.98 } },
        { "GTB Standard Time", new object[] { "Bükreş/Atina", 44.43, 26.10 } },
        { "E. Europe Standard Time", new object[] { "Kişinev", 47.01, 28.86 } },
        { "FLE Standard Time", new object[] { "Kiev", 50.45, 30.52 } },
        { "Russian Standard Time", new object[] { "Moskova", 55.76, 37.62 } },
        { "Belarus Standard Time", new object[] { "Minsk", 53.90, 27.56 } },
        { "W. Europe Standard Time", new object[] { "Berlin", 52.52, 13.40 } },
        { "Romance Standard Time", new object[] { "Paris", 48.86, 2.35 } },
        { "Central Europe Standard Time", new object[] { "Budapeşte", 47.50, 19.04 } },
        { "Central European Standard Time", new object[] { "Varşova", 52.23, 21.01 } },
        { "GMT Standard Time", new object[] { "Londra", 51.51, -0.13 } },
        { "Greenwich Standard Time", new object[] { "Reykjavik", 64.15, -21.94 } },
        { "Azerbaijan Standard Time", new object[] { "Bakü", 40.41, 49.87 } },
        { "Georgian Standard Time", new object[] { "Tiflis", 41.72, 44.79 } },
        { "Caucasus Standard Time", new object[] { "Erivan", 40.18, 44.51 } },
        { "Arabic Standard Time", new object[] { "Bağdat", 33.31, 44.36 } },
        { "Arab Standard Time", new object[] { "Riyad", 24.71, 46.68 } },
        { "Arabian Standard Time", new object[] { "Dubai", 25.20, 55.27 } },
        { "Iran Standard Time", new object[] { "Tahran", 35.69, 51.39 } },
        { "Israel Standard Time", new object[] { "Kudüs", 31.77, 35.21 } },
        { "Egypt Standard Time", new object[] { "Kahire", 30.04, 31.24 } },
        { "Syria Standard Time", new object[] { "Şam", 33.51, 36.29 } },
        { "Jordan Standard Time", new object[] { "Amman", 31.95, 35.93 } },
        { "Middle East Standard Time", new object[] { "Beyrut", 33.89, 35.50 } },
        { "West Asia Standard Time", new object[] { "Taşkent", 41.30, 69.24 } },
        { "Central Asia Standard Time", new object[] { "Almatı", 43.24, 76.89 } },
        { "Ekaterinburg Standard Time", new object[] { "Yekaterinburg", 56.84, 60.61 } },
        { "Pakistan Standard Time", new object[] { "Karaçi", 24.86, 67.01 } },
        { "India Standard Time", new object[] { "Yeni Delhi", 28.61, 77.21 } },
        { "China Standard Time", new object[] { "Pekin", 39.90, 116.40 } },
        { "Tokyo Standard Time", new object[] { "Tokyo", 35.68, 139.69 } },
        { "Korea Standard Time", new object[] { "Seul", 37.57, 126.98 } },
        { "Singapore Standard Time", new object[] { "Singapur", 1.35, 103.82 } },
        { "AUS Eastern Standard Time", new object[] { "Sidney", -33.87, 151.21 } },
        { "Eastern Standard Time", new object[] { "New York", 40.71, -74.01 } },
        { "Central Standard Time", new object[] { "Chicago", 41.88, -87.63 } },
        { "Mountain Standard Time", new object[] { "Denver", 39.74, -104.99 } },
        { "Pacific Standard Time", new object[] { "Los Angeles", 34.05, -118.24 } },
        { "Central Standard Time (Mexico)", new object[] { "Meksiko", 19.43, -99.13 } },
        { "SA Pacific Standard Time", new object[] { "Bogota", 4.71, -74.07 } },
        { "Pacific SA Standard Time", new object[] { "Santiago", -33.45, -70.67 } },
        { "E. South America Standard Time", new object[] { "São Paulo", -23.55, -46.63 } },
        { "Argentina Standard Time", new object[] { "Buenos Aires", -34.60, -58.38 } },
        { "South Africa Standard Time", new object[] { "Johannesburg", -26.20, 28.05 } },
        { "W. Central Africa Standard Time", new object[] { "Lagos", 6.52, 3.38 } },
        { "E. Africa Standard Time", new object[] { "Nairobi", -1.29, 36.82 } },
        { "Morocco Standard Time", new object[] { "Kazablanka", 33.57, -7.59 } },
    };

    // ---------------- konum cozumleme (arka plan is parcacigi) ----------------
    void ResolveLocation()
    {
        // 1) elle secilmis sehir
        if (haveManual)
        {
            lat = manLat; lon = manLon; place = manCity; locSource = "elle seçildi";
            vpnDetected = FindVpnAdapter() != null;
            haveLoc = true; locTime = DateTime.Now;
            return;
        }

        // VPN algilama (bagdastirici)
        string adapter = FindVpnAdapter();
        bool vpn = adapter != null;
        string why = vpn ? "VPN bağdaştırıcısı: " + adapter : "";

        // 2) Windows konum servisi: VPN'den bagimsiz gercek konum
        double gLat = 0, gLon = 0; bool gps = false;
        try
        {
            using (GeoCoordinateWatcher gw = new GeoCoordinateWatcher(GeoPositionAccuracy.Default))
            {
                if (gw.TryStart(true, TimeSpan.FromSeconds(10)))
                {
                    GeoCoordinate c = gw.Position.Location;
                    if (!c.IsUnknown) { gLat = c.Latitude; gLon = c.Longitude; gps = true; }
                }
            }
        }
        catch { }

        // 3) IP konumu + IP tarafindan VPN kontrolu
        bool ipOk = false; double iLat = 0, iLon = 0; string iCity = "";
        try
        {
            string j = Download("https://ipwho.is/?fields=success,latitude,longitude,city,timezone,connection");
            if (j.Contains("\"success\":true"))
            {
                iLat = Num(j, "latitude"); iLon = Num(j, "longitude"); iCity = Str(j, "city");
                ipOk = true;
                // IP'nin saat dilimi bilgisayarinkiyle tutmuyor mu?
                try
                {
                    double ipOff = Num(j, "offset");
                    double myOff = TimeZoneInfo.Local.GetUtcOffset(DateTime.Now).TotalSeconds;
                    if (Math.Abs(ipOff - myOff) >= 3600)
                    { vpn = true; if (why == "") why = "IP saat dilimi bilgisayarınkiyle uyuşmuyor"; }
                }
                catch { }
                // IP bir veri merkezine / VPN firmasina mi ait?
                string org = (Str(j, "org") + " " + Str(j, "isp")).ToLowerInvariant();
                foreach (string w in hostingWords)
                    if (org.Contains(w)) { vpn = true; if (why == "") why = "IP bir sunucu/VPN ağına ait (" + (Str(j, "isp") != "" ? Str(j, "isp") : Str(j, "org")) + ")"; break; }
            }
        }
        catch { }
        if (!ipOk)
        {
            try
            {
                string j = Download("http://ip-api.com/json/?fields=status,lat,lon,city,offset,proxy,hosting");
                if (j.Contains("\"success\""))
                {
                    iLat = Num(j, "lat"); iLon = Num(j, "lon"); iCity = Str(j, "city"); ipOk = true;
                    if (j.Contains("\"proxy\":true") || j.Contains("\"hosting\":true")) { vpn = true; if (why == "") why = "IP proxy/VPN olarak işaretli"; }
                    try
                    {
                        double myOff = TimeZoneInfo.Local.GetUtcOffset(DateTime.Now).TotalSeconds;
                        if (Math.Abs(Num(j, "offset") - myOff) >= 3600) { vpn = true; if (why == "") why = "IP saat dilimi bilgisayarınkiyle uyuşmuyor"; }
                    }
                    catch { }
                }
            }
            catch { }
        }

        vpnDetected = vpn; vpnWhy = why;

        if (gps)
        {
            lat = gLat; lon = gLon;
            place = (!vpn && iCity != "") ? iCity : ReverseCity(gLat, gLon);
            locSource = "Windows konum servisi";
        }
        else if (ipOk && !vpn)
        {
            lat = iLat; lon = iLon; place = iCity; locSource = "internet (IP)";
        }
        else
        {
            object[] tz;
            if (tzCities.TryGetValue(TimeZoneInfo.Local.Id, out tz))
            {
                place = (string)tz[0]; lat = (double)tz[1]; lon = (double)tz[2];
                locSource = "saat dilimi (VPN algılandı)";
            }
            else if (ipOk)
            {
                lat = iLat; lon = iLon; place = iCity; locSource = "IP (VPN olabilir!)";
            }
            else throw new Exception("Konum bulunamadı");
        }
        haveLoc = true; locTime = DateTime.Now;
    }

    // koordinattan sehir adi (VPN'den bagimsiz)
    static string ReverseCity(double la, double lo)
    {
        try
        {
            string j = Download(string.Format(CultureInfo.InvariantCulture,
                "https://api.bigdatacloud.net/data/reverse-geocode-client?latitude={0:0.###}&longitude={1:0.###}&localityLanguage=tr", la, lo));
            string c = Str(j, "city");
            if (c == "") c = Str(j, "locality");
            if (c != "") return c;
        }
        catch { }
        return "Konumun";
    }

    // ---------------- menu ----------------
    void AddLocationMenu(ContextMenuStrip menu, int index)
    {
        locItem = new ToolStripMenuItem("Konum: -") { Enabled = false, Visible = false };
        manualLocItem = new ToolStripMenuItem("Konumu elle ayarla...") { Visible = false };
        manualLocItem.Click += (o, e) => AskCity();
        autoLocItem = new ToolStripMenuItem("Otomatik konuma dön") { Visible = false };
        autoLocItem.Click += (o, e) =>
        {
            haveManual = false; manCity = ""; haveLoc = false; nextFetch = DateTime.MinValue;
            SaveSettings(); UpdateLocMenu();
            Say("Konum otomatik bulunacak", W / 2f, 60 * s);
        };
        menu.Items.Insert(index, locItem);
        menu.Items.Insert(index + 1, manualLocItem);
        menu.Items.Insert(index + 2, autoLocItem);
    }

    void UpdateLocMenu()
    {
        if (locItem == null) return;
        locItem.Visible = autoMode;
        manualLocItem.Visible = autoMode;
        autoLocItem.Visible = autoMode && haveManual;
        string v = vpnDetected ? " — VPN açık" : "";
        locItem.Text = haveLoc ? "Konum: " + place + " (" + locSource + ")" + v : "Konum: aranıyor...";
    }

    void AfterWeatherLocationInfo()
    {
        UpdateLocMenu();
        if (vpnDetected && !haveManual && locSource.StartsWith("saat") && !vpnHintShown)
        {
            vpnHintShown = true;
            Say("VPN algılandı! Konum saat diliminden tahmin edildi.", W / 2f, 100 * s);
            tray.ShowBalloonTip(9000, "VPN algılandı",
                vpnWhy + "\nVPN'in gösterdiği konum yerine bilgisayarının saat dilimi kullanıldı (" + place + ").\n" +
                "Tam doğru şehir için: sağ tık → \"Konumu elle ayarla...\" ya da Windows konum servisini aç.",
                ToolTipIcon.Warning);
        }
    }

    // ---------------- elle sehir secimi ----------------
    void AskCity()
    {
        using (Form f = new Form())
        {
            f.Text = "Konumu elle ayarla";
            f.FormBorderStyle = FormBorderStyle.FixedDialog;
            f.MaximizeBox = f.MinimizeBox = false;
            f.StartPosition = FormStartPosition.CenterScreen;
            f.TopMost = true;
            f.ClientSize = new Size(360, 120);
            f.Font = new Font("Segoe UI", 10);
            Label l = new Label { Text = "Şehir (ör. Ankara, Erzurum, Berlin):", Left = 12, Top = 12, Width = 336 };
            TextBox tb = new TextBox { Left = 12, Top = 40, Width = 336, Text = manCity };
            Button ok = new Button { Text = "Tamam", Left = 176, Top = 78, Width = 80, DialogResult = DialogResult.OK };
            Button cancel = new Button { Text = "İptal", Left = 268, Top = 78, Width = 80, DialogResult = DialogResult.Cancel };
            f.Controls.AddRange(new Control[] { l, tb, ok, cancel });
            f.AcceptButton = ok; f.CancelButton = cancel;
            f.Shown += (o, e) => { f.Activate(); tb.Focus(); };
            if (f.ShowDialog() != DialogResult.OK || tb.Text.Trim() == "") return;
            string q = tb.Text.Trim();
            Say("\"" + q + "\" aranıyor...", W / 2f, 60 * s);
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    string j = Download("https://geocoding-api.open-meteo.com/v1/search?count=1&language=tr&format=json&name=" + Uri.EscapeDataString(q));
                    int ri = j.IndexOf("\"results\"", StringComparison.Ordinal);
                    if (ri < 0) throw new Exception();
                    string r = j.Substring(ri);
                    double la = Num(r, "latitude"), lo = Num(r, "longitude");
                    string name = Str(r, "name"), country = Str(r, "country");
                    BeginInvoke((MethodInvoker)(() =>
                    {
                        haveManual = true; manLat = la; manLon = lo;
                        manCity = name + (country != "" ? ", " + country : "");
                        haveLoc = false; nextFetch = DateTime.MinValue;
                        SaveSettings(); UpdateLocMenu();
                        Say("Konum ayarlandı: " + manCity, W / 2f, 60 * s);
                    }));
                }
                catch
                {
                    BeginInvoke((MethodInvoker)(() => Say("Şehir bulunamadı: " + q, W / 2f, 60 * s)));
                }
            });
        }
    }
}

// =====================================================================
//  EKSTRA: performans, oyun modu, tam ekran zemini, su gideri, ruzgar
// =====================================================================

class Water { public float x, y, vx, life; public WinInfo win; }

partial class SnowForm
{
    // ---- performans ----
    float quality = 1f;          // 0.25..1: kar/yagmur miktari otomatik ayarlanir
    double frameMsAvg;
    bool gameMode;               // one tam ekran bir uygulama/oyun var
    float groundWork, groundTarget;

    // ---- test / manuel hava ----
    float testRain, testWind, testWindDir = 1;
    float wxWindKmh;

    // ---- su gideri ----
    readonly List<Water> water = new List<Water>();
    float drainX = -1, rainLinger;

    // ---- ruzgarin ittigi pencereler ----
    bool windPush = true;
    int windNudgeTick = -1000;
    readonly Dictionary<IntPtr, float> pushAcc = new Dictionary<IntPtr, float>();
    ToolStripMenuItem pushItem;

    float EffRain() { return Math.Max(autoMode ? wxRain : manRain, testRain > 0 ? 1.3f : 0); }
    float EffWindX() { return (autoMode ? wxWindX : manWind * 0.08f * s) + (testWind > 0 ? testWindDir * 45 * 0.08f * s : 0); }
    float EffWindKmh() { return Math.Max(autoMode ? wxWindKmh : Math.Abs(manWind), testWind > 0 ? 45 : 0); }

    void AddExtraMenu(ContextMenuStrip menu)
    {
        menu.Items.Add("Yağmur yağdır (60 sn)", null, (o, e) => { testRain = 60; Say("Yağmur başladı", W / 2f, 60 * s); });
        menu.Items.Add("Rüzgâr estir (30 sn)", null, (o, e) =>
        {
            testWind = 30; testWindDir = rnd.Next(2) == 0 ? -1 : 1;
            Say(testWindDir > 0 ? "Rüzgâr sağa esiyor →" : "← Rüzgâr sola esiyor", W / 2f, 60 * s);
        });
        pushItem = new ToolStripMenuItem("Rüzgâr pencereleri itsin");
        pushItem.Checked = windPush;
        pushItem.Click += (o, e) => { windPush = !windPush; pushItem.Checked = windPush; SaveSettings(); };
        menu.Items.Add(pushItem);
    }

    // ---- her zamanlayici adimi: simulasyon + (gerekirse) cizim ----
    void FrameTick()
    {
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        Step();

        bool render;
        if (IsIdle()) render = tick % 15 == 0;          // hareket yoksa neredeyse hic cizme
        else if (gameMode || perfMode == 1) render = tick % 3 != 2;   // oyun acikken / tasarrufta 20 fps
        else render = true;                              // normalde 30 fps
        if (render) { Invalidate(); Update(); }

        double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        if (render) frameMsAvg = frameMsAvg * 0.9 + ms * 0.1;
        // kare suresi butceyi asarsa kar miktarini azalt, rahatsa yavasca geri artir
        if (perfMode == 2) { quality = 1f; return; }   // yuksek kalite: hic kisma
        bool eco = gameMode || perfMode == 1;
        float budget = eco ? 5f : 11f, maxQ = eco ? 0.45f : 1f;
        if (frameMsAvg > budget) quality = Math.Max(0.2f, quality - 0.02f);
        else if (frameMsAvg < budget * 0.5f) quality = Math.Min(maxQ, quality + 0.004f);
        if (quality > maxQ) quality = maxQ;
    }

    bool IsIdle()
    {
        if (flakes.Count > 0 || chunks.Count > 0 || drops.Count > 0 || water.Count > 0 || vehicles.Count > 0 ||
            msgs.Count > 0 || held != null || boltTime > 0 || groundY != groundTarget) return false;
        foreach (Body b in bodies) if (Math.Abs(b.x - b.px) + Math.Abs(b.y - b.py) > 0.05f) return false;
        foreach (Debris d in debris) if (!d.resting) return false;
        return true;
    }

    void ExtraTick()
    {
        float dt = 1f / 30f;
        if (testRain > 0) testRain -= dt;
        if (testWind > 0) testWind -= dt;

        if (tick % 15 == 0) CheckFullscreen();
        // zemin yumusakca yeni yerine kaysin (tam ekranda kar ekranin en altina duser)
        if (groundY != groundTarget)
        {
            float st = 7 * s;
            groundY = groundY < groundTarget ? Math.Min(groundTarget, groundY + st) : Math.Max(groundTarget, groundY - st);
        }
        // tam ekran oyunlarin ustunde kalmak icin ara ara en uste gec
        if (tick % 60 == 0) Native.SetWindowPos(Handle, (IntPtr)(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);

        UpdateWater();
        WindWindows();
        if (settingsDirty && tick % 60 == 0) { settingsDirty = false; SaveSettings(); }
    }

    void CheckFullscreen()
    {
        try { groundWork = Screen.PrimaryScreen.WorkingArea.Bottom - Bounds.Top; } catch { }
        bool fs = false;
        IntPtr fg = Native.GetForegroundWindow();
        if (fg != IntPtr.Zero && fg != Handle)
        {
            StringBuilder sb = new StringBuilder(64);
            Native.GetClassName(fg, sb, 64);
            string cls = sb.ToString();
            if (cls != "Progman" && cls != "WorkerW" && cls != "Shell_TrayWnd")
            {
                Native.RECT r;
                if (Native.GetWindowRect(fg, out r)) fs = r.L <= 0 && r.T <= 0 && r.R >= W && r.B >= H;
            }
        }
        gameMode = fs;
        groundTarget = fs ? H : groundWork;
    }

    // ---------------- yagmur suyu ve su gideri ----------------
    void OnDropLanded(float x, float surf, WinInfo w)
    {
        if (water.Count > 1500 * quality || R01() > 0.45f) return;
        Water wa = new Water { x = x, y = surf, life = 40, win = w };
        if (w != null)
        {
            float mid = w.rect.Left + w.rect.Width / 2f;
            wa.vx = (x < mid ? -1 : 1) * RR(1.5f, 3f) * s;   // pencere ustunden en yakin kenara akar
        }
        water.Add(wa);
    }

    void UpdateWater()
    {
        float dt = 1f / 30f;
        if (EffRain() > 0)
        {
            rainLinger = 20;
            if (drainX < 0) drainX = RR(W * 0.12f, W * 0.88f);   // rastgele bir yerde su gideri
        }
        else if (rainLinger > 0) rainLinger -= dt;
        else if (water.Count == 0) drainX = -1;

        for (int i = water.Count - 1; i >= 0; i--)
        {
            Water wa = water[i];
            wa.life -= dt;
            if (wa.life <= 0) { water.RemoveAt(i); continue; }
            if (wa.win != null)
            {
                WinInfo w = wa.win;
                wa.x += wa.vx;
                int c = (int)((wa.x - w.rect.Left) / CW);
                if (!zOrder.Contains(w) || c < 0 || c >= w.cap.Length)
                {
                    // pencere kenarindan damlayarak duser
                    if (drops.Count < 3000) drops.Add(new Drop { x = wa.x, y = w.rect.Top + 2, vy = RR(8, 12) * s, len = RR(5, 8) * s });
                    water.RemoveAt(i);
                    continue;
                }
                wa.y = w.rect.Top - w.cap[c];
                continue;
            }
            if (drainX < 0) { water.RemoveAt(i); continue; }
            // yerde su giderine dogru akis (+ egim etkisi)
            float dir = Math.Sign(drainX - wa.x);
            float slope = (Ground(wa.x + 6 * s) - Ground(wa.x - 6 * s)) * 0.02f;
            wa.vx += (dir * 3.6f * s - wa.vx) * 0.08f + slope;
            wa.x += wa.vx;
            if (wa.x < 0 || wa.x >= W) { water.RemoveAt(i); continue; }
            wa.y = Ground(wa.x) - 1;
            int cc = Col(wa.x);
            h[cc] = Math.Max(0, h[cc] - 0.02f * s);              // akan su kari eritir
            if (Math.Abs(wa.x - drainX) < 8 * s)
            {
                for (int k = Col(drainX - 18 * s); k <= Col(drainX + 18 * s); k++) h[k] = Math.Max(0, h[k] - 0.25f * s);
                water.RemoveAt(i);
            }
        }
    }

    void DrawRainWater(Graphics g)
    {
        if (drainX >= 0)
        {
            float gw = 40 * s, gh = 8 * s, gx = drainX - gw / 2, gy = Ground(drainX) - gh * 0.6f;
            using (SolidBrush frame = new SolidBrush(Color.FromArgb(70, 75, 85))) g.FillRectangle(frame, gx - 2 * s, gy - 2 * s, gw + 4 * s, gh + 4 * s);
            using (SolidBrush hole = new SolidBrush(Color.FromArgb(22, 25, 32))) g.FillRectangle(hole, gx, gy, gw, gh);
            using (Pen bar = new Pen(Color.FromArgb(125, 130, 140), Math.Max(1, 2 * s)))
                for (int k = 1; k < 7; k++) g.DrawLine(bar, gx + k * gw / 7, gy, gx + k * gw / 7, gy + gh);
        }
        if (water.Count == 0) return;
        using (SolidBrush wb = new SolidBrush(Color.FromArgb(80, 135, 205)))
        using (SolidBrush hl = new SolidBrush(Color.FromArgb(175, 212, 250)))
            foreach (Water wa in water)
            {
                float len = Math.Max(3, Math.Min(9 * s, Math.Abs(wa.vx) * 2 + 3 * s));
                g.FillRectangle(wb, wa.x - len / 2, wa.y - 2.5f * s, len, 2.5f * s);
                g.FillRectangle(hl, wa.x - len / 4, wa.y - 2.5f * s, len / 2, 1);
            }
    }

    // ---------------- ruzgar pencereleri iter ----------------
    bool IsWindNudge(Rectangle old, Rectangle now)
    {
        return tick - windNudgeTick < 20 && old.Size == now.Size && old.Y == now.Y && Math.Abs(old.X - now.X) <= 4;
    }

    void WindWindows()
    {
        if (!windPush || gameMode || tick % 3 != 0) return;
        float kmh = EffWindKmh();
        if (kmh < 12) return;
        if (Control.MouseButtons != MouseButtons.None) return;   // kullanici pencere surukluyorsa karisma
        float dir = Math.Sign(EffWindX());
        if (dir == 0) return;
        float step = (kmh - 10) * 0.12f * s * 0.1f;               // 0.1 sn'deki kayma (40 km/sa ~ 3.6 px/sn)
        foreach (WinInfo w in zOrder)
        {
            if (w.noSnow) continue;
            float gust = 0.6f + 0.4f * (float)Math.Sin(t * 0.8 + (w.hwnd.ToInt64() % 97));
            float a;
            pushAcc.TryGetValue(w.hwnd, out a);
            a += dir * step * gust;
            int dx = (int)a;
            a -= dx;
            pushAcc[w.hwnd] = a;
            if (dx == 0) continue;
            if (w.rect.Left + dx < 0 || w.rect.Right + dx > W) { pushAcc[w.hwnd] = 0; continue; }   // kenarda dur
            Native.RECT r;
            if (!Native.GetWindowRect(w.hwnd, out r)) continue;
            // SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_ASYNCWINDOWPOS
            Native.SetWindowPos(w.hwnd, IntPtr.Zero, r.L + dx, r.T, 0, 0, 0x0001 | 0x0004 | 0x0010 | 0x4000);
            w.rect = new Rectangle(w.rect.X + dx, w.rect.Y, w.rect.Width, w.rect.Height);
            windNudgeTick = tick;
        }
    }
}

// =====================================================================
//  AYARLAR: her seyi elle ayarlama penceresi
// =====================================================================

partial class SnowForm
{
    // ---- ayarlar (varsayilanlar) ----
    float snowAmount = 1f;      // kar miktari carpani (0..3)
    float manRain;              // elle yagmur (0..3), Auto mod kapaliyken
    float manWind;              // elle ruzgar km/sa, eksi = sola
    float manTemp = -2;         // elle sicaklik; 0'in ustunde kar erir
    bool manThunder;            // elle simsek
    float pilePct = 20;         // en fazla kar yuksekligi (% ekran)
    bool capsOn = true, iciclesOn = true, snowmanStorm = true;
    int vehFreq = 2;            // 0 kapali, 1 az, 2 normal, 3 cok
    int perfMode;               // 0 otomatik, 1 tasarruf, 2 yuksek kalite
    bool settingsDirty, refreshing;

    Form settingsForm;
    CheckBox cbAuto, cbSnowing;
    Label lblWeather;
    readonly List<Control> manualOnly = new List<Control>();
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    void ApplyManualWeather()
    {
        if (autoMode) return;
        wxTemp = manTemp;
        wxThunder = manThunder;
    }

    void ApplySettingsEffects()
    {
        maxH = H * pilePct / 100f;
        for (int i = 0; i < N; i++) if (h[i] > maxH) h[i] = maxH;
        if (!capsOn) foreach (WinInfo w in zOrder) { if (!w.noSnow) DumpSnow(w, 0, 0); w.Reset(); }
        if (!iciclesOn) foreach (WinInfo w in zOrder) w.icicles.Clear();
        if (pushItem != null) pushItem.Checked = windPush;
        if (manualSnowItem != null) manualSnowItem.Checked = snowing;
        ApplyManualWeather();
    }

    void Changed()
    {
        if (refreshing) return;
        ApplySettingsEffects();
        settingsDirty = true;
    }

    static bool StartupEnabled()
    {
        try { using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue("SnowHere") != null; }
        catch { return false; }
    }

    static void SetStartup(bool on)
    {
        try
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, true))
            {
                if (k == null) return;
                k.DeleteValue("KarMasaustu", false);   // eski surumun kaydi
                if (on) k.SetValue("SnowHere", "\"" + Application.ExecutablePath + "\"");
                else k.DeleteValue("SnowHere", false);
            }
        }
        catch { }
    }

    void ResetDefaults()
    {
        snowAmount = 1; snowing = true; manRain = 0; manWind = 0; manTemp = -2; manThunder = false;
        pilePct = 20; capsOn = true; iciclesOn = true; windPush = true; vehFreq = 2; snowmanStorm = true; perfMode = 0;
        ApplySettingsEffects();
        SaveSettings();
    }

    // ---- arayuz yardimcilari ----
    TableLayoutPanel NewGroup(Control root, string title)
    {
        GroupBox gb = new GroupBox { Text = title, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(10, 6, 10, 8), Margin = new Padding(0, 0, 0, 10) };
        TableLayoutPanel tl = new TableLayoutPanel { ColumnCount = 3, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill };
        tl.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 165));
        tl.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 210));
        tl.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 95));
        gb.Controls.Add(tl);
        root.Controls.Add(gb);
        return tl;
    }

    TrackBar AddSlider(TableLayoutPanel tl, string label, int min, int max, int val, Func<int, string> fmt, Action<int> onChange, bool manual)
    {
        Label l = new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 8, 0, 0) };
        TrackBar tb = new TrackBar { Minimum = min, Maximum = max, TickStyle = TickStyle.None, AutoSize = false, Width = 205, Height = 32 };
        tb.Value = Math.Max(min, Math.Min(max, val));
        Label v = new Label { Text = fmt(tb.Value), AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 8, 0, 0) };
        tb.ValueChanged += (o, e) => { v.Text = fmt(tb.Value); onChange(tb.Value); Changed(); };
        tl.Controls.Add(l); tl.Controls.Add(tb); tl.Controls.Add(v);
        if (manual) { manualOnly.Add(l); manualOnly.Add(tb); manualOnly.Add(v); }
        return tb;
    }

    CheckBox AddCheck(TableLayoutPanel tl, string text, bool val, Action<bool> on, bool manual)
    {
        CheckBox cb = new CheckBox { Text = text, Checked = val, AutoSize = true, Margin = new Padding(0, 4, 0, 4) };
        cb.CheckedChanged += (o, e) => { on(cb.Checked); Changed(); };
        tl.Controls.Add(cb);
        tl.SetColumnSpan(cb, 3);
        if (manual) manualOnly.Add(cb);
        return cb;
    }

    ComboBox AddCombo(TableLayoutPanel tl, string label, string[] items, int idx, Action<int> on)
    {
        Label l = new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 0, 0) };
        ComboBox cb = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 205 };
        cb.Items.AddRange(items);
        cb.SelectedIndex = Math.Max(0, Math.Min(items.Length - 1, idx));
        cb.SelectedIndexChanged += (o, e) => { on(cb.SelectedIndex); Changed(); };
        tl.Controls.Add(l); tl.Controls.Add(cb); tl.Controls.Add(new Label());
        return cb;
    }

    static string WindText(int v)
    {
        if (v == 0) return "yok";
        return (v < 0 ? "← " : "") + Math.Abs(v) + " km/sa" + (v > 0 ? " →" : "");
    }

    // ---- pencere ----
    void ShowSettings()
    {
        if (settingsForm != null && !settingsForm.IsDisposed) { settingsForm.Activate(); return; }
        manualOnly.Clear();

        Form f = new Form();
        f.Text = "SnowHere! Ayarları";
        f.Font = new Font("Segoe UI", 9.5f);
        f.FormBorderStyle = FormBorderStyle.FixedSingle;
        f.MaximizeBox = false;
        f.StartPosition = FormStartPosition.CenterScreen;
        f.TopMost = true;
        f.AutoScroll = true;
        f.Icon = tray.Icon;

        FlowLayoutPanel root = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(14), Location = new Point(0, 0) };
        f.Controls.Add(root);

        // --- Hava ---
        TableLayoutPanel g1 = NewGroup(root, "Hava");
        cbAuto = AddCheck(g1, "Auto mod: konumundaki gerçek hava durumu", autoMode, v => { if (!refreshing && v != autoMode) SetAuto(v, true); }, false);
        lblWeather = new Label { AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(18, 0, 0, 4) };
        g1.Controls.Add(lblWeather); g1.SetColumnSpan(lblWeather, 2);
        Button bCity = new Button { Text = "Şehir seç...", AutoSize = true };
        bCity.Click += (o, e) => AskCity();
        g1.Controls.Add(bCity);
        AddSlider(g1, "Kar miktarı", 0, 300, (int)(snowAmount * 100), v => v + " %", v => snowAmount = v / 100f, false);
        cbSnowing = AddCheck(g1, "Kar yağsın", snowing, v => snowing = v, true);
        AddSlider(g1, "Yağmur", 0, 300, (int)(manRain * 100), v => v == 0 ? "yok" : v + " %", v => manRain = v / 100f, true);
        AddSlider(g1, "Rüzgâr (yön ve hız)", -60, 60, (int)manWind, WindText, v => manWind = v, true);
        AddSlider(g1, "Sıcaklık", -15, 20, (int)manTemp, v => v + " °C" + (v > 0 ? " (erir)" : ""), v => manTemp = v, true);
        AddCheck(g1, "Gök gürültüsü ve şimşek", manThunder, v => manThunder = v, true);

        // --- Kar ve pencereler ---
        TableLayoutPanel g2 = NewGroup(root, "Kar ve pencereler");
        AddSlider(g2, "En fazla kar yüksekliği", 5, 40, (int)pilePct, v => "ekranın %" + v, v => pilePct = v, false);
        AddCheck(g2, "Pencerelerin üstünde kar biriksin", capsOn, v => capsOn = v, false);
        AddCheck(g2, "Buz sarkıtları oluşsun", iciclesOn, v => iciclesOn = v, false);
        AddCheck(g2, "Rüzgâr pencereleri yavaşça itsin", windPush, v => windPush = v, false);

        // --- Eglence ---
        TableLayoutPanel g3 = NewGroup(root, "Eğlence");
        AddCombo(g3, "Kar araçları", new[] { "Kapalı", "Az", "Normal", "Çok" }, vehFreq, v => vehFreq = v);
        AddCheck(g3, "Kardan adam yapınca kar fırtınası başlasın", snowmanStorm, v => snowmanStorm = v, false);

        // --- Sistem ---
        TableLayoutPanel g4 = NewGroup(root, "Sistem");
        AddCombo(g4, "Performans", new[] { "Otomatik", "Tasarruf (oyun dostu)", "Yüksek kalite" }, perfMode, v => perfMode = v);
        AddCheck(g4, "Windows açılınca otomatik başlasın", StartupEnabled(), v => SetStartup(v), false);

        // --- Dugmeler ---
        FlowLayoutPanel btns = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight };
        Button bDef = new Button { Text = "Varsayılanlara dön", AutoSize = true };
        bDef.Click += (o, e) => { ResetDefaults(); f.Close(); ShowSettings(); };
        Button bClose = new Button { Text = "Kapat", AutoSize = true };
        bClose.Click += (o, e) => f.Close();
        btns.Controls.Add(bDef); btns.Controls.Add(bClose);
        root.Controls.Add(btns);

        Size pref = root.GetPreferredSize(Size.Empty);
        f.ClientSize = new Size(pref.Width + 20, Math.Min(H - 100, pref.Height + 4));
        f.FormClosed += (o, e) => { SaveSettings(); settingsDirty = false; settingsForm = null; };
        settingsForm = f;
        RefreshSettingsForm();
        f.Show();
        f.Activate();
    }

    // Auto mod tepsiden degisirse veya hava guncellenirse pencereyi esitle
    void RefreshSettingsForm()
    {
        if (settingsForm == null || settingsForm.IsDisposed) return;
        refreshing = true;
        try
        {
            if (cbAuto != null) cbAuto.Checked = autoMode;
            if (cbSnowing != null) cbSnowing.Checked = snowing;
            foreach (Control c in manualOnly) c.Enabled = !autoMode;
            if (lblWeather != null)
                lblWeather.Text = autoMode
                    ? (wxDesc != "" ? (place != "" ? place + ": " : "") + (float.IsNaN(wxTemp) ? "" : wxTemp.ToString("0", CultureInfo.InvariantCulture) + "°C, ") + wxDesc : "Hava durumu alınıyor...")
                    : "Elle ayar modu (aşağıdaki hava ayarları geçerli)";
        }
        finally { refreshing = false; }
    }
}
