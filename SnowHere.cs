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
using Rengine;
using Rengine.Snow;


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
// Fizik Rengine : Snow motorunda; burada sadece gorunus bilgileri var.
class BallLook { public float[] tA, tR, tS; }
class SnowmanLook { public float hatAng, hatVel, armAng, armVel, lastVx, hatSnow; }
class DebrisInfo { public int kind; public float ang, angVel, size, w, life; public bool resting; public Rengine.Body body; }
class WinInfo
{
    public IntPtr hwnd; public Rectangle rect; public HeightField ledge;
    public bool noSnow, seen;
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
    float[] h;   // yerdeki kar: Rengine zemininin sutunlari (ayni dizi)

    // Rengine : Snow
    World world;
    WeatherSystem weatherSys;
    Snowpack pack;
    HeightField ground;
    WaterFlow wflow;
    Precipitation precip;
    SnowballSystem balls;
    SnowmanBuilder snowmen;
    IcicleSystem icicleSys;

    readonly List<DebrisInfo> debris = new List<DebrisInfo>();
    readonly List<Vehicle> vehicles = new List<Vehicle>();
    readonly List<Msg> msgs = new List<Msg>();
    readonly Dictionary<IntPtr, WinInfo> wins = new Dictionary<IntPtr, WinInfo>();
    List<WinInfo> zOrder = new List<WinInfo>();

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
        // baslangicta yerde kar yok (eskiden ince bir tabaka hep beyaz cizgi gibi kaliyordu)
        maxH = H * 0.2f;
        maxCap = 42 * s;
        G = 0.55f * s;
        shatterV = 13f * s;
        SetupEngine();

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
            testRain = 60; testWind = 60; testHail = 60; nextSled = 3;
        }

        int kareArg = Array.IndexOf(cmd, "--kare");
        if (kareArg >= 0)
        {
            // tani: birkac saniye sonra kendi karesini PNG'ye kaydet ve cik (masaustu yakalanmaz)
            string outPng = kareArg + 1 < cmd.Length ? cmd[kareArg + 1] : "kare.png";
            int waitMs = 14000;
            int secArg;
            if (kareArg + 2 < cmd.Length && int.TryParse(cmd[kareArg + 2], out secArg)) waitMs = Math.Max(1, secArg) * 1000;
            System.Windows.Forms.Timer shot = new System.Windows.Forms.Timer { Interval = waitMs };
            shot.Tick += (o, e) =>
            {
                shot.Stop();
                using (Bitmap bm = new Bitmap(W, H))
                {
                    using (Graphics g = Graphics.FromImage(bm))
                    {
                        g.Clear(KEY);
                        OnPaint(new PaintEventArgs(g, new Rectangle(0, 0, W, H)));
                    }
                    // seffaf (anahtar renkli) pikselleri laciverte boya; pembe kalan her sey ekranda leke olur
                    var bd = bm.LockBits(new Rectangle(0, 0, W, H), System.Drawing.Imaging.ImageLockMode.ReadWrite, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                    int[] px = new int[W * H];
                    System.Runtime.InteropServices.Marshal.Copy(bd.Scan0, px, 0, px.Length);
                    int key = KEY.ToArgb(), bg = Color.FromArgb(40, 52, 72).ToArgb(), pink = 0;
                    for (int i = 0; i < px.Length; i++)
                    {
                        if (px[i] == key) { px[i] = bg; continue; }
                        Color c = Color.FromArgb(px[i]);
                        if (c.R > 150 && c.B > 150 && c.G < c.R - 60) pink++;
                    }
                    System.Runtime.InteropServices.Marshal.Copy(px, 0, bd.Scan0, px.Length);
                    bm.UnlockBits(bd);
                    System.IO.File.WriteAllText(outPng + ".pink.txt", "pembe_piksel=" + pink);
                    bm.Save(outPng, System.Drawing.Imaging.ImageFormat.Png);
                }
                System.IO.File.WriteAllText(outPng + ".txt", "balls=" + balls.Balls.Count + " snowmen=" + snowmen.Snowmen.Count +
                    " particles=" + precip.Count + " water=" + wflow.TotalArea + " groundAvg=" + AvgH() + " ledges=" + zOrder.Count + " ms=" + frameMsAvg + " drift=" + precip.CountOf(PrecipitationKind.Drift) + " moved=" + drift.LastMoved + " hail=" + precip.CountOf(PrecipitationKind.Hail) +
                    " flyers=" + flyers.Objects.Count + " sleds=" + sleds.Count + " windKmh=" + weatherSys.Current.WindKmh + " windX=" + weatherSys.Wind.Velocity.X + " thr=" + drift.ThresholdSpeed + " testWind=" + testWind + " eff=" + EffWindX() + " auto=" + autoMode + " manWind=" + manWind + " blizzard=" + blizzard);
                if (tray != null) tray.Visible = false;
                Environment.Exit(0);
            };
            shot.Start();
            traceFile = outPng + ".trace.txt";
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
        menu.Items.Add("Pencerelerdeki karı dök", null, (o, e) => { foreach (WinInfo w in zOrder) { DumpSnow(w, 0, 0); ResetLedge(w); } });
        menu.Items.Add("Kar küreme aracı gönder", null, (o, e) => SpawnVehicle(0));
        menu.Items.Add("Kar motoru gönder", null, (o, e) => SpawnVehicle(1));
        menu.Items.Add("Kızakçı kardan adam gönder", null, (o, e) => SpawnSled());
        AddExtraMenu(menu);
        ToolStripMenuItem toggle = new ToolStripMenuItem("Kar yağışı açık");
        toggle.Checked = true;
        toggle.Click += (o, e) => { snowing = !snowing; toggle.Checked = snowing; settingsDirty = true; RefreshSettingsForm(); };
        menu.Items.Add(toggle);
        AddWeatherMenu(menu, toggle);
        menu.Items.Add("Her şeyi temizle", null, (o, e) =>
        {
            for (int i = 0; i < N; i++) h[i] = 0;
            balls.Clear();
            foreach (DebrisInfo d in debris) world.RemoveBody(d.body);
            debris.Clear();
            precip.Clear();
            wflow.Clear();
            icicleSys.Clear();
            ClearExtras();
            foreach (WinInfo w in zOrder) ResetLedge(w);
        });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Çıkış", null, (o, e) => { tray.Visible = false; Application.Exit(); });

        tray = new NotifyIcon();
        tray.Icon = Icon.FromHandle(bmp.GetHicon());
        tray.Text = "SnowHere! " + AppVersion + " - sağ tık: menü";
        tray.ContextMenuStrip = menu;
        tray.Visible = true;
        tray.DoubleClick += (o, e) => StartBlizzard(15);
        tray.ShowBalloonTip(7000, "SnowHere! " + AppVersion + " ❄",
            "Yerdeki kardan tut ve sürükle: kartopu büyür. Fırlatabilirsin!\n3 büyük topu üst üste koy: kardan adam + fırtına.\nSağ tık basılı tutup sürükle: kar küre.\nPencereyi oynatınca üstündeki kar düşer.",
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
    string traceFile;   // --kare tani modu
    float AvgH() { float a = 0; for (int i = 0; i < N; i++) a += h[i]; return a / N; }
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

    // =====================================================================
    //  RENGINE : SNOW KURULUMU
    //  SnowHere'in butun fizigi (kar, yagis, ruzgar, kartopu, kardan adam,
    //  su, buz sarkiti) Rengine : Snow motorunda calisir. Birimler: piksel ve saniye.
    // =====================================================================
    const float DT = 1f / 30f;

    void SetupEngine()
    {
        world = new World(new Vec2(0, 495f * s));      // 0.55 px/kare^2, 30 fps
        world.FixedDt = DT;
        world.Iterations = 4;
        world.Random = new RandomX((ulong)DateTime.Now.Ticks);
        world.Bounds = new RRect(0, -3000 * s, W, H);
        world.ImpactThreshold = 60 * s;
        world.RestitutionThreshold = 40 * s;
        world.MaxSeparationSpeed = 400 * s;
        world.Impact += OnWorldImpact;

        weatherSys = world.AddModule(new WeatherSystem(WeatherState.Clear(-2)));
        weatherSys.WindUnitsPerKmh = 2.4f * s;
        weatherSys.Wind.ParticleCoupling = 2.5f;
        weatherSys.Wind.Coupling = 0;                   // toplar ruzgardan etkilenmez
        weatherSys.Lightning += strength => MakeBolt();

        pack = world.AddModule(new Snowpack());
        pack.ReposeSlope = 2.2f * s / CW;
        pack.LedgeReposeSlope = 2.6f * s / CW;
        pack.SlideRate = 0.6f;
        pack.MeltPerDegree = 0.045f * s;
        pack.MaxMeltDegrees = 4f;
        pack.LedgeMeltFactor = 1.5f;
        pack.WaterPerSnow = 0.1f;
        pack.LedgeEdgeBase = 1.5f * s;
        pack.LedgeEdgeSlope = 1.9f * s;
        pack.SpillChunkArea = 90 * s * s;
        pack.ThinLayerHeight = 3 * s;                   // kar yagmiyorsa ince tabaka kaybolur
        pack.ThinLayerDecay = 0.12f * s;
        ground = pack.CreateGround(0, groundY, N * CW, CW, maxH);
        h = ground.Columns;
        N = h.Length;
        pack.SnowReleased += OnSnowReleased;

        wflow = world.AddModule(new WaterFlow(ground));
        wflow.DrainWidth = 16 * s;
        wflow.DrainFlowSpeed = 108 * s;
        wflow.Evaporation = 0.05f * s;
        wflow.DrainRate = 4000 * s;

        precip = world.AddModule(new Precipitation(new RRect(0, 0, W, H), 12000));
        precip.Scale = s;
        precip.FlakesPerSecond = 50f;
        precip.DropsPerSecond = 110f;
        precip.FlakeArea = 7f / s;                      // * Scale^2 = 7s px^2 (ortalama tane)
        precip.DropArea = 1.2f;
        precip.RainMeltHeight = 0.25f;
        precip.BackgroundDepth = 0.41f;                 // uzak taneler (katman 0) yere konmaz
        precip.SpawnMargin = 250 * s;
        precip.OnSpawn = InitParticle;

        balls = world.AddModule(new SnowballSystem());
        balls.Density = 0.001f / (s * s);
        balls.ShatterSpeed = shatterV * 30;
        balls.BallShatterFactor = 1.15f;
        balls.MinShatterRadius = 6 * s;
        balls.ChunkSpeed = 110 * s;
        balls.MinChunkRadius = 1.5f * s;
        balls.MaxChunkRadius = 9 * s;
        balls.RollingResistance = 0.25f;
        balls.GrowWhenRolling = false;                  // top sadece surukleyince buyur
        balls.MaxRadius = 85 * s;
        balls.HoldSink = 4 * s;
        balls.MaxTakePerStep = 8 * s;
        balls.MaxThrowSpeed = 45 * s * 30;
        balls.Created += OnBallCreated;

        snowmen = world.AddModule(new SnowmanBuilder());
        snowmen.MinRadius = 22 * s;
        snowmen.StickSpeed = 6 * s * 30;
        snowmen.MaxOffCenter = 0.55f;
        snowmen.Stiffness = 0.7f;
        snowmen.BreakFactor = 0.7f;
        snowmen.BreakExtra = 5 * s;
        snowmen.Built += OnSnowmanBuilt;
        snowmen.StackTooSmall += (a, b, c) => Say("Daha büyük kartopları lazım!", c.Position.X, c.Position.Y - c.Radius - 30 * s);

        icicleSys = world.AddModule(new IcicleSystem());
        icicleSys.IgnoreTemperature = true;
        icicleSys.GrowMaxC = 0.5f;
        icicleSys.GrowthPerSecond = 1.2f * s;
        icicleSys.MeltPerSecond = 0.25f * s;
        icicleSys.Spacing = 22 * CW;
        icicleSys.MaxLength = 55 * s;
        icicleSys.MinLengthFraction = 10f / 55f;
        icicleSys.MinWidth = 4 * s;
        icicleSys.MaxWidth = 9 * s;
        icicleSys.MinSnowDepth = 6 * s;
        icicleSys.SeedChancePerSecond = 0.18f;
        icicleSys.Dropped += OnIcicleDropped;
        SetupExtras();
    }

    static int FlakeLayer(float depth) { return depth < 0.41f ? 0 : (depth < 0.91f ? 1 : 2); }

    static readonly int[] layer1Kinds = { 2, 3, 4, 2, 3, 5, 6, 8 };
    static readonly int[] layer2Kinds = { 6, 7, 9, 10, 11, 7 };

    // yeni tane / damla / parca: gorunus ve hiz (SnowHere'in kar katmanlari)
    void InitParticle(ref Particle p)
    {
        if (p.Kind == PrecipitationKind.Flake)
        {
            int layer = FlakeLayer(p.Depth);
            float vy, swayA, swayF, lw, rotSpd = RR(-1.5f, 1.5f);
            if (layer == 0) { p.UserInt = rnd.Next(2); vy = RR(0.5f, 0.9f); swayA = 0.25f; swayF = RR(0.6f, 1.2f); lw = 0.5f; }
            else if (layer == 1) { p.UserInt = layer1Kinds[rnd.Next(layer1Kinds.Length)]; vy = RR(1.1f, 1.9f); swayA = RR(0.3f, 0.8f); swayF = RR(0.8f, 1.8f); lw = 0.85f; }
            else { p.UserInt = layer2Kinds[rnd.Next(layer2Kinds.Length)]; vy = RR(1.8f, 2.8f); swayA = RR(0.6f, 1.4f); swayF = RR(0.6f, 1.3f); lw = 1.2f; rotSpd = RR(-3, 3); }
            if (blizzard > 0) vy *= 1.6f;
            p.C0 = vy * s * 30;          // px/s
            p.C1 = swayA * s * 30;
            p.C2 = swayF;
            p.FieldScale = lw;
            p.Size = 1;                  // carpisma icin nokta
            p.Rotation = R01() * 60;     // derece
            p.Spin = rotSpd * 30;
            p.Position.Y = -30 * s;
            p.Velocity = new Vec2(weatherSys.Wind.Velocity.X * lw, p.C0);
        }
        else if (p.Kind == PrecipitationKind.Hail)
        {
            p.Size *= 1.5f;              // ekranda iyi gorunsun
        }
        else if (p.Kind == PrecipitationKind.Drop)
        {
            p.C0 = RR(16, 22) * s * 30;
            p.C1 = RR(10, 18) * s;       // cizgi uzunlugu
            p.FieldScale = 1.4f;
            p.Size = 1;
            p.Position.Y = -20 * s;
            p.Velocity = new Vec2(weatherSys.Wind.Velocity.X * 1.4f, p.C0);
        }
    }

    // pencere ustunden / kenarindan dusen kar
    void OnSnowReleased(HeightField field, Vec2 pos, float area)
    {
        Vec2 v;
        if (pos.X < field.Left) v = new Vec2(-RR(0.3f, 1.2f) * s * 30, 0);
        else if (pos.X > field.Right) v = new Vec2(RR(0.3f, 1.2f) * s * 30, 0);
        else v = new Vec2(field.Velocity.X * RR(0.6f, 1.2f) + RR(-0.6f, 0.6f) * s * 30, field.Velocity.Y * RR(0.5f, 1.1f) + RR(-1, 0.5f) * s * 30);
        // buyuk parcalari bol
        int parts = Math.Max(1, Math.Min(6, (int)(area / (60 * s * s))));
        for (int k = 0; k < parts; k++)
            precip.SpawnChunk(new Vec2(pos.X + RR(-2, 2), pos.Y - k * 3 * s), v + new Vec2(RR(-8, 8) * s, 0), area / parts, field);
    }

    // eski API: hiz piksel/kare
    void AddChunk(float x, float y, float vx, float vy, float r)
    {
        precip.SpawnChunk(new Vec2(x, y), new Vec2(vx * 30, vy * 30), (float)Math.PI * r * r);
    }

    void OnBallCreated(Snowball sb)
    {
        BallLook L = new BallLook();
        L.tA = new float[10]; L.tR = new float[10]; L.tS = new float[10];
        for (int k = 0; k < 10; k++) { L.tA[k] = R01() * 6.283f; L.tR[k] = RR(0.15f, 0.78f); L.tS[k] = RR(0.07f, 0.16f); }
        sb.UserData = L;
    }

    Snowball NewBall(float x, float y, float r) { return balls.Create(new Vec2(x, y), r); }

    void SpawnSnowman(float x)
    {
        float gy = Ground(x);
        Snowball a = NewBall(x, gy - 42 * s, 42 * s);
        Snowball m = NewBall(x, a.Position.Y - 60 * s, 31 * s);
        Snowball hd = NewBall(x, m.Position.Y - 45 * s, 23 * s);
        snowmen.Build(a, m, hd);
    }

    void OnSnowmanBuilt(Snowman sm)
    {
        sm.UserData = new SnowmanLook();
        sm.Collapsed += PopAccessories;
        if (snowmanStorm) StartBlizzard(16);
        Say("Kardan adam! Kar fırtınası başladı!", sm.Bottom.Position.X, sm.Head.Position.Y - sm.Head.Radius * 2.6f);
    }

    // ---------------- dusen parcalar (sapka, kollar, havuc, komur, buz) ----------------
    void SpawnDebris(int kind, float x, float y, float vx, float vy, float ang, float angVel, float size, float wdt, float life)
    {
        DebrisInfo d = new DebrisInfo { kind = kind, ang = ang, angVel = angVel, size = size, w = wdt, life = life };
        Rengine.Body b = new Rengine.Body(new Vec2(x, y), Math.Max(1.5f * s, HalfExt(d)), 0.05f);
        b.Layer = 2; b.Mask = 0;              // birbirleriyle ve toplarla carpismaz, sadece zemine konar
        b.RollWhenGrounded = false;
        b.Restitution = 0.3f;
        b.Friction = 0.9f;
        b.LinearDamping = 0.15f;
        b.Velocity = new Vec2(vx * 30, vy * 30);
        b.Tag = d;
        world.AddBody(b);
        d.body = b;
        debris.Add(d);
    }

    float HalfExt(DebrisInfo d)
    {
        switch (d.kind)
        {
            case 0: return d.size * 0.62f;
            case 1: return 3 * s;
            case 2: return d.size * 0.14f;
            case 4: return d.w * 0.5f;
            default: return d.size * 0.5f;
        }
    }

    void OnIcicleDropped(Rengine.Snow.Icicle ic)
    {
        if (ic.Length < 4 * s) return;
        Vec2 v = ic.Ledge.Velocity;
        SpawnDebris(4, ic.X, ic.RootY + ic.Length / 2, v.X / 30 * 0.8f, v.Y / 30 * 0.5f, 0, RR(-0.05f, 0.05f), ic.Length, ic.Width, 20);
    }

    void OnWorldImpact(ImpactInfo info)
    {
        OnSledImpact(info);
        DebrisInfo d = info.Body.Tag as DebrisInfo;
        if (d == null || d.life <= 0) return;
        if ((d.kind == 4 && info.Speed > 6 * s * 30) || (d.kind == 5 && info.Speed > 4 * s * 30 && d.life > 2))
        {
            // buz kirilir
            int nshard = d.kind == 4 ? 5 + (int)(d.size / (8 * s)) : 0;
            float y = info.Point.Y - 3 * s;
            for (int k = 0; k < nshard; k++)
                SpawnDebris(5, info.Body.Position.X + RR(-4, 4) * s, y, RR(-4, 4) * s, -RR(2, 6) * s, R01() * 360, RR(-25, 25), RR(2, 5) * s, 0, RR(1.5f, 3f));
            d.life = 0;
        }
    }

    void UpdateDebris()
    {
        for (int i = debris.Count - 1; i >= 0; i--)
        {
            DebrisInfo d = debris[i];
            d.life -= DT;
            Rengine.Body b = d.body;
            if (d.life <= 0 || b.Position.Y > H + 100 || b.World == null)
            {
                world.RemoveBody(b);
                debris.RemoveAt(i);
                continue;
            }
            bool still = b.Grounded && b.Velocity.LengthSquared < (36 * s) * (36 * s);
            if (still)
            {
                if (!d.resting)
                {
                    d.resting = true;
                    if (d.kind == 0) d.ang = 0;             // sapka dik dursun
                    if (d.kind == 1 || d.kind == 2 || d.kind == 4) d.ang = (d.ang % 180 + 180) % 180 < 90 ? 0 : 180;
                }
                d.angVel = 0;
                b.Velocity = Vec2.Zero;
            }
            else
            {
                d.resting = false;
                d.ang += d.angVel;
                if (b.Grounded) d.angVel *= 0.5f;
            }
        }
    }

    // =====================================================================
    //  PENCERELER
    // =====================================================================
    static readonly string[] skipClasses = { "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Windows.UI.Core.CoreWindow" };

    // pencerenin ust kenari Rengine'de bir "pervaz" (kar tutan, tek yonlu yuzey)
    void ResetLedge(WinInfo w)
    {
        if (w.ledge != null) pack.RemoveField(w.ledge, false);
        int n = Math.Max(1, w.rect.Width / CW);
        w.ledge = pack.CreateLedge(w.rect.Left, w.rect.Top, n * CW, CW, maxCap);
        w.ledge.Hidden = new bool[w.ledge.Count];
        w.ledge.Enabled = capsOn && !w.noSnow;
    }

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
                ResetLedge(w);
                wins[hw] = w;
            }
            else if (w.rect != rc)
            {
                if (IsWindNudge(w.rect, rc)) { w.rect = rc; w.ledge.Left = rc.Left; }   // ruzgarin ittigi pencere: kar ustunde kalsin
                else
                {
                    DumpSnow(w, rc.X - w.rect.X, rc.Y - w.rect.Y);
                    w.rect = rc;
                    ResetLedge(w);
                }
            }
            w.noSnow = Native.IsZoomed(hw) || rc.Top < 12 || rc.Top > groundY - 30 || rc.Right <= 0 || rc.Left >= W;
            w.ledge.Enabled = capsOn && !w.noSnow;
            w.seen = true;
            order.Add(w);
        }
        List<IntPtr> gone = new List<IntPtr>();
        foreach (KeyValuePair<IntPtr, WinInfo> kv in wins)
        {
            if (!kv.Value.seen)
            {
                DumpSnow(kv.Value, 0, 0);
                pack.RemoveField(kv.Value.ledge, false);
                gone.Add(kv.Key);
            }
            kv.Value.seen = false;
        }
        foreach (IntPtr g in gone) wins.Remove(g);

        // gorunurluk: bir sutunun ustu daha ustteki bir pencereyle ortulu mu? (ortulu sutunlar Rengine'de "delik")
        for (int k = 0; k < order.Count; k++)
        {
            WinInfo w = order[k];
            int y = w.rect.Top - 2;
            float[] cap = w.ledge.Columns;
            bool[] hid = w.ledge.Hidden;
            for (int i = 0; i < cap.Length; i++)
            {
                int x = w.rect.Left + i * CW + CW / 2;
                bool v = !w.noSnow && x >= 0 && x < W;
                for (int j = 0; j < k && v; j++)
                    if (order[j].rect.Contains(x, y) || order[j].rect.Contains(x, y - (int)cap[i])) v = false;
                hid[i] = !v;
            }
        }
        zOrder = order;
    }

    // pencere oynatildi/kapandi: ustundeki kar ve sarkitlar dusmeye baslar
    void DumpSnow(WinInfo w, int dx, int dy)
    {
        if (w.ledge == null) return;
        float kvx = Math.Max(-14 * s, Math.Min(14 * s, dx * 0.35f));
        float kvy = dy < 0 ? Math.Max(-12 * s, dy * 0.3f) : 0;
        w.ledge.Velocity = new Vec2(kvx * 30, kvy * 30);
        pack.Dump(w.ledge);          // kar parcalari + sarkitlar (Dumping olayi) duser
        w.ledge.Velocity = Vec2.Zero;
    }

    // =====================================================================
    //  SIMULASYON (her kare: uygulama mantigi + Rengine adimi)
    // =====================================================================
    void Step()
    {
        float dt = DT;
        t += dt; tick++;
        if (blizzard > 0) blizzard -= dt;
        bool storm = blizzard > 0;

        ExtraTick();
        if (tick % (gameMode ? 10 : 2) == 0) { try { PollWindows(); } catch { } }

        float gust = (float)(Math.Sin(t * 0.13) * 0.6 + Math.Sin(t * 0.71 + 2) * 0.25 + Math.Sin(t * 1.9) * 0.1);
        float wind = WeatherWind(gust * s) + (storm ? 3.8f * s * (float)Math.Sin(t * 0.37 + 1) : 0);
        WeatherTick();
        ApplyEngineWeather(storm, wind);
        ground.BaseY = groundY;

        UpdateVehicles();
        if (balls.Held != null)
        {
            Point mp = PointToClient(Cursor.Position);
            balls.DragTo(new Vec2(mp.X, mp.Y), dt);
        }

        UpdateExtrasPre(dt);
        world.Step(dt);
        UpdateExtrasPost(dt);

        UpdateSnowmen();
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

    // uygulamanin hava durumu (Auto / elle / firtina) -> Rengine hava sistemi
    void ApplyEngineWeather(bool storm, float windPxPerTick)
    {
        float snowI;
        if (storm) snowI = 5f;
        else if (autoMode) snowI = wxSnow > 0 ? Math.Max(0.15f, wxSnow) * snowAmount : 0;
        else snowI = snowing ? snowAmount : 0;

        WeatherState ws = new WeatherState();
        ws.Snow = snowI;
        ws.Rain = EffRain();
        ws.Hail = EffHail();
        ws.Thunder = wxThunder;
        ws.TemperatureC = float.IsNaN(wxTemp) ? -2f : wxTemp;
        float wx = windPxPerTick * 30;
        ws.WindKmh = Math.Abs(wx) / weatherSys.WindUnitsPerKmh;
        ws.WindFromDeg = wx >= 0 ? 270 : 90;
        ws.WmoCode = -1;
        ws.Description = wxDesc;
        weatherSys.Set(ws, true);
        precip.IntensityScale = quality;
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
            foreach (Snowball sb in balls.Balls)
            {
                if (sb.Held) continue;
                Rengine.Body b = sb.Body;
                float r = b.Radius;
                if (b.Position.Y + r < baseY - (v.kind == 0 ? 70 : 60) * s) continue;
                float rel = (b.Position.X - front) * v.dir;
                if (rel < r && rel > -r - 40 * s && (b.Position.X - v.x) * v.dir > 0)
                {
                    b.Position = new Vec2(front + v.dir * r, b.Position.Y);
                    if (v.kind == 0) b.Velocity = new Vec2(v.dir * v.speed * 1.7f * 30, -3.5f * s * 30);
                    else b.Velocity = new Vec2(v.dir * 11 * s * 30, -9 * s * 30);
                }
            }
            foreach (DebrisInfo d in debris)
            {
                Rengine.Body b = d.body;
                float rel = (b.Position.X - front) * v.dir;
                if (rel < 6 * s && rel > -30 * s && b.Position.Y > baseY - 60 * s)
                {
                    b.Position = new Vec2(front + v.dir * 6 * s, b.Position.Y);
                    b.Velocity = new Vec2(v.dir * (v.speed + 3 * s) * 30, -4 * s * 30);
                    d.angVel = RR(-0.3f, 0.3f); d.resting = false;
                }
            }

            if (v.kind == 1 && R01() < 0.8 && v.x > 0 && v.x < W && h[Col(v.x)] > 3 * s)
                for (int k = 0; k < 3; k++)
                    AddChunk(v.x - v.dir * 40 * s, Ground(v.x) - 6 * s, -v.dir * RR(2, 6) * s, -RR(2, 6) * s, RR(1, 2.5f) * s);

            if ((v.dir > 0 && v.x > W + 300 * s) || (v.dir < 0 && v.x < -300 * s)) vehicles.RemoveAt(i);
        }
    }

    // kardan adamin sallanan sapkasi ve kollari (sadece gorunus)
    void UpdateSnowmen()
    {
        foreach (Snowman sm in snowmen.Snowmen)
        {
            SnowmanLook b = sm.UserData as SnowmanLook;
            if (b == null) continue;
            float hvx = sm.Head.Body.Velocity.X / 30f, bvx = sm.Middle.Body.Velocity.X / 30f;
            float ha = hvx - b.lastVx; b.lastVx = hvx;
            b.hatVel += -0.12f * b.hatAng - ha * 2.2f; b.hatVel *= 0.9f; b.hatAng += b.hatVel;
            b.armVel += -0.1f * b.armAng - bvx * 0.35f; b.armVel *= 0.88f; b.armAng += b.armVel;
            b.hatAng = Math.Max(-35, Math.Min(35, b.hatAng));
            b.armAng = Math.Max(-40, Math.Min(40, b.armAng));
            if (b.hatSnow < 0.22f) b.hatSnow += 0.0004f * (blizzard > 0 ? 4 : 1);
        }
    }

    static PointF Rot(float cx, float cy, float deg, float lx, float ly)
    {
        double a = deg * Math.PI / 180;
        float c = (float)Math.Cos(a), sn = (float)Math.Sin(a);
        return new PointF(cx + lx * c - ly * sn, cy + lx * sn + ly * c);
    }

    // kardan adam dagildi: sapka, kollar, havuc ve komurler etrafa sacilir
    void PopAccessories(Snowman sm)
    {
        SnowmanLook L = sm.UserData as SnowmanLook;
        float hatAng = L != null ? L.hatAng : 0;
        Snowball mid = sm.Middle, head = sm.Head;
        float r = head.Radius, R = mid.Radius;
        float tb = TiltDeg(sm.Bottom, mid), th = TiltDeg(mid, head);
        float hx = head.Position.X, hy = head.Position.Y, mx = mid.Position.X, my = mid.Position.Y;
        float hvx = head.Body.Velocity.X / 30, hvy = head.Body.Velocity.Y / 30;

        PointF hp = Rot(hx, hy, th, 0, -1.35f * r);
        SpawnDebris(0, hp.X, hp.Y, hvx + RR(-3, 3) * s, hvy - RR(4, 8) * s, th + hatAng, RR(-12, 12), r, 0, 40);
        for (int side = -1; side <= 1; side += 2)
        {
            PointF ap = Rot(mx, my, tb, side * 1.25f * R, -0.6f * R);
            SpawnDebris(1, ap.X, ap.Y, side * RR(2, 5) * s, -RR(3, 7) * s, side * -30, RR(-15, 15), R * 1.2f, 0, 40);
        }
        PointF np = Rot(hx, hy, th, 0.4f * r, 0.05f * r);
        SpawnDebris(2, np.X, np.Y, RR(-3, 3) * s, -RR(3, 6) * s, th, RR(-20, 20), r * 0.85f, 0, 40);
        for (int k = 0; k < 7; k++)
        {
            PointF cp = Rot(hx, hy, th, RR(-0.4f, 0.4f) * r, RR(-0.2f, 0.4f) * r);
            SpawnDebris(3, cp.X, cp.Y, RR(-4, 4) * s, -RR(2, 6) * s, 0, 0, Math.Max(3, r * 0.13f), 0, 40);
        }
        for (int k = -1; k <= 1; k++)
        {
            PointF cp = Rot(mx, my, tb, 0, k * 0.38f * R);
            SpawnDebris(3, cp.X, cp.Y, RR(-4, 4) * s, -RR(2, 6) * s, 0, 0, Math.Max(4, R * 0.16f), 0, 40);
        }
        Say("Pat!", hx, hy - r * 2);
    }

    static float TiltDeg(Snowball lower, Snowball upper)
    {
        return (float)(Math.Atan2(upper.Position.X - lower.Position.X, lower.Position.Y - upper.Position.Y) * 180 / Math.PI);
    }

    // =====================================================================
    //  FARE
    // =====================================================================
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (traceFile != null) return;   // tani modunda fareye tepki verme
        Snowball hit = balls.BallAt(new Vec2(e.X, e.Y));
        if (hit != null)
        {
            if (e.Button == MouseButtons.Right) { balls.Shatter(hit); return; }
            if (e.Button == MouseButtons.Left) { balls.Grab(hit); return; }
        }
        if (e.Button == MouseButtons.Right) { TryStartShovel(e); return; }
        if (e.Button != MouseButtons.Left) return;

        // pencere ustundeki kar
        foreach (WinInfo w in zOrder)
        {
            if (w.noSnow || !capsOn) continue;
            HeightField f = w.ledge;
            int i = (e.X - w.rect.Left) / CW;
            if (e.X < w.rect.Left || i < 0 || i >= f.Count || f.IsHidden(i)) continue;
            float cap = f.Columns[i];
            if (cap > 4 * s && e.Y >= w.rect.Top - cap - 6 * s && e.Y <= w.rect.Top + 3)
            {
                f.TakeArea(e.X, 8 * s, 2.5f * s * 16 * s);
                StartHeld(e.X, w.rect.Top - f.Columns[i] - 7 * s);
                return;
            }
        }
        int c = Col(e.X);
        if (h[c] > 5 * s && e.Y >= groundY - h[c] - 6 * s && e.Y <= groundY + 4)
        {
            ground.TakeArea(e.X, 8 * s, 2.5f * s * 16 * s);
            StartHeld(e.X, Ground(e.X) - 7 * s);
        }
    }

    void StartHeld(float x, float y)
    {
        Snowball b = NewBall(x, y, 7 * s);
        balls.Grab(b);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Right) shoveling = false;
        if (balls.Held == null || e.Button != MouseButtons.Left) return;
        balls.Release(true);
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
        DrawSleds(g);
        DrawDebris(g, true);
        DrawBodies(g);
        DrawDebris(g, false);
        DrawFlyers(g);
        DrawDriftPuffs(g);
        Particle[] ps = precip.Items;
        int pc = precip.Count;
        for (int i = 0; i < pc; i++)
        {
            if (ps[i].Kind != PrecipitationKind.Chunk) continue;
            int ri = Math.Max(1, Math.Min(11, (int)Math.Round(ps[i].Size / 2)));
            Bitmap bm = chunkSprites[ri, (ps[i].UserInt % 3 + 3) % 3];
            g.DrawImageUnscaled(bm, (int)(ps[i].Position.X - bm.Width / 2), (int)(ps[i].Position.Y - bm.Height / 2));
        }
        DrawFlakes(g, 1);
        DrawFlakes(g, 2);
        DrawWeather(g);
        DrawHail(g);
        DrawShovel(g);
        DrawMessages(g);
    }

    void DrawFlakes(Graphics g, int layer)
    {
        Particle[] ps = precip.Items;
        int pc = precip.Count;
        for (int i = 0; i < pc; i++)
        {
            if (ps[i].Kind != PrecipitationKind.Flake || FlakeLayer(ps[i].Depth) != layer) continue;
            int kind = ps[i].UserInt;
            if (kind < 0 || kind >= flakeSprites.Length) kind = 0;
            Bitmap[] frames = flakeSprites[kind];
            int fi = ((int)(ps[i].Rotation / 5f) % 12 + 12) % 12;
            Bitmap bm = frames[fi];
            g.DrawImageUnscaled(bm, (int)(ps[i].Position.X - bm.Width / 2), (int)(ps[i].Position.Y - bm.Height / 2));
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
            if (w.noSnow || w.ledge == null) continue;
            float[] cap = w.ledge.Columns;
            bool[] hid = w.ledge.Hidden;
            int n = cap.Length;
            int i = 0;
            while (i < n)
            {
                if (hid[i] || cap[i] < 0.5f * s) { i++; continue; }
                int st = i;
                while (i < n && !hid[i] && cap[i] >= 0.5f * s) i++;
                int en = i - 1;
                int cnt = en - st + 1;
                PointF[] top = new PointF[cnt + 1];
                float minY = w.rect.Top;
                for (int k = 0; k < cnt; k++)
                {
                    int hj = (int)(((uint)(st + k) * 2654435761u) >> 29) % 3 - 1;   // kucuk puruzler
                    float cy = cap[st + k] > 3 * s ? hj * s : 0;
                    top[k] = new PointF(w.rect.Left + (st + k) * CW, w.rect.Top - cap[st + k] + cy);
                    if (top[k].Y < minY) minY = top[k].Y;
                }
                top[cnt] = new PointF(w.rect.Left + (en + 1) * CW, w.rect.Top - cap[en]);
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
                    if (hsh != 0 || cap[k] < 3 * s) continue;
                    float v = (float)Math.Sin(t * (2 + k % 3) + k);
                    if (v > 0.88f) Sparkle(g, w.rect.Left + k * CW, w.rect.Top - cap[k] + 3 * s, 2, k % 2 == 0);
                }
            }
            // buz sarkitlari
            foreach (Rengine.Snow.Icicle ic in icicleSys.Icicles)
            {
                if (ic.Ledge != w.ledge) continue;
                int ci = (int)(ic.OffsetX / CW);
                if (ci < 0 || ci >= n || hid[ci] || ic.Length < 2 * s) continue;
                DrawIcicle(g, ic.X, w.rect.Top, ic.Width, ic.Length);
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
        IList<Snowball> all = balls.Balls;
        // golgeler
        foreach (Snowball sb in all)
        {
            Rengine.Body b = sb.Body;
            if (!b.Grounded || sb.Held || sb.BallBelow != null) continue;
            HeightField hf = b.GroundSurface as HeightField;
            if (hf == null) continue;
            float r = b.Radius;
            float supY = hf.SurfaceY(b.Position.X);
            g.FillEllipse(bShadow, b.Position.X - r * 0.85f, supY - r * 0.1f, r * 1.7f, r * 0.24f);
        }
        // once kardan adamlarin kollari (govdenin arkasinda)
        foreach (Snowman sm in snowmen.Snowmen) DrawArms(g, sm);
        foreach (Snowball sb in all) DrawBall(g, sb);
        foreach (Snowman sm in snowmen.Snowmen) DrawSnowmanFace(g, sm);
    }

    void DrawBall(Graphics g, Snowball sb)
    {
        Rengine.Body b = sb.Body;
        float r = b.Radius, x = b.Position.X, y = b.Position.Y;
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
        BallLook L = sb.UserData as BallLook;
        if (L != null)
            for (int k = 0; k < 10; k++)
            {
                double a = L.tA[k] + b.Rotation;
                float cx = x + (float)Math.Cos(a) * L.tR[k] * r, cy = y + (float)Math.Sin(a) * L.tR[k] * r;
                float sz = Math.Max(2, L.tS[k] * r);
                g.FillEllipse(k % 3 == 0 ? bTex2 : bTex, cx - sz / 2, cy - sz / 2, sz, sz * 0.8f);
            }
        g.DrawEllipse(pEdge, x - r, y - r, 2 * r, 2 * r);
    }

    static SnowmanLook LookOf(Snowman sm)
    {
        SnowmanLook L = sm.UserData as SnowmanLook;
        if (L == null) { L = new SnowmanLook(); sm.UserData = L; }
        return L;
    }

    void DrawArms(Graphics g, Snowman sm)
    {
        SnowmanLook look = LookOf(sm);
        Snowball body = sm.Middle;
        float R = body.Radius;
        GraphicsState st = g.Save();
        g.TranslateTransform(body.Position.X, body.Position.Y);
        g.RotateTransform(TiltDeg(sm.Bottom, body));
        for (int side = -1; side <= 1; side += 2)
        {
            float ang = (32 + look.armAng * side) * (float)Math.PI / 180;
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

    void DrawSnowmanFace(Graphics g, Snowman sm)
    {
        SnowmanLook look = LookOf(sm);
        Snowball lower = sm.Bottom, mid = sm.Middle, head = sm.Head;
        // dugmeler
        GraphicsState st = g.Save();
        g.TranslateTransform(mid.Position.X, mid.Position.Y);
        g.RotateTransform(TiltDeg(lower, mid));
        float R = mid.Radius;
        for (int k = -1; k <= 1; k++)
        {
            float d = Math.Max(4, R * 0.16f);
            g.FillEllipse(bCoal, -d / 2, k * R * 0.38f - d / 2, d, d);
            g.FillRectangle(Brushes.Gray, -d * 0.2f, k * R * 0.38f - d * 0.25f, 1, 1);
        }
        g.Restore(st);

        float r = head.Radius;
        st = g.Save();
        g.TranslateTransform(head.Position.X, head.Position.Y);
        g.RotateTransform(TiltDeg(mid, head));
        // atki
        g.FillRectangle(bRed, -r * 0.88f, r * 0.62f, r * 1.76f, r * 0.3f);
        using (Pen stripe = new Pen(Color.White, Math.Max(2, r * 0.07f)))
            for (int k = -2; k <= 2; k++) g.DrawLine(stripe, k * r * 0.33f, r * 0.63f, k * r * 0.33f, r * 0.9f);
        GraphicsState st2 = g.Save();
        g.TranslateTransform(r * 0.4f, r * 0.75f);
        g.RotateTransform(-look.hatAng * 0.8f);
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
        g.RotateTransform(look.hatAng);
        DrawHat(g, r, -0.0f, look.hatSnow);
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
        foreach (DebrisInfo d in debris)
        {
            if ((d.kind == 1) != behind) continue;
            GraphicsState st = g.Save();
            g.TranslateTransform(d.body.Position.X, d.body.Position.Y);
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

    float boltTime;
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
                manHail = B("dolu", false); flyersOn = B("ucan_nesneler", true); driftOn = B("savrulma", true);
                sledsOn = B("kizak", true); shovelOn = B("kurek", true);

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
            sb.AppendLine("dolu=" + (manHail ? "1" : "0"));
            sb.AppendLine("ucan_nesneler=" + (flyersOn ? "1" : "0"));
            sb.AppendLine("savrulma=" + (driftOn ? "1" : "0"));
            sb.AppendLine("kizak=" + (sledsOn ? "1" : "0"));
            sb.AppendLine("kurek=" + (shovelOn ? "1" : "0"));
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
            wxSnow = 1; wxRain = 0; wxWindX = 0; wxTemp = float.NaN; wxThunder = false; wxHail = 0;
            ApplyManualWeather();
            SetTrayText("SnowHere! " + AppVersion + " - sağ tık: menü");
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
    // yagmur, erime, buz sarkitlari ve simsek zamanlamasi Rengine : Snow'da; burada sadece veri alma
    void WeatherTick()
    {
        if (autoMode && !fetching && DateTime.Now >= nextFetch) FetchWeather();
        if (boltTime > 0) boltTime -= 1f / 30f;
    }

    // Rengine hava sistemi simsek cakinca cagrilir
    void MakeBolt()
    {
        boltTime = 0.25f;
        List<PointF> p = new List<PointF>();
        float x = RR(W * 0.1f, W * 0.9f), y = 0;
        float bottom = RR(H * 0.35f, H * 0.65f);
        while (y < bottom) { p.Add(new PointF(x, y)); x += RR(-40, 40) * s; y += RR(25, 60) * s; }
        p.Add(new PointF(x, y));
        bolt = p.ToArray();
    }

    float WeatherWind(float baseWind)
    {
        return ((autoMode || testWind > 0 || manWind != 0) ? baseWind * 0.4f : baseWind) + EffWindX();
    }

    void DrawWeather(Graphics g)
    {
        Particle[] ps = precip.Items;
        int pc = precip.Count;
        Pen p = null;
        for (int i = 0; i < pc; i++)
        {
            if (ps[i].Kind != PrecipitationKind.Drop) continue;
            if (p == null) p = new Pen(Color.FromArgb(150, 175, 210), Math.Max(1, 1.4f * s));
            float x = ps[i].Position.X, y = ps[i].Position.Y, len = ps[i].C1;
            float vy = Math.Max(1f, ps[i].Velocity.Y);
            g.DrawLine(p, x, y, x - ps[i].Velocity.X * (len / vy), y - len);
        }
        if (p != null) p.Dispose();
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

        float snow = 0, rain = 0, hail = 0; bool thunder = false; string d;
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
            case 96: rain = 1.8f; thunder = true; hail = 0.8f; d = "dolulu fırtına"; break;
            case 99: rain = 1.8f; thunder = true; hail = 1.6f; d = "şiddetli dolulu fırtına"; break;
            default: d = "kod " + code; break;
        }
        if (snow > 0 && windKmh > 35) { snow *= 1.5f; d += " (tipi)"; }

        // ruzgar: dirDeg ruzgarin GELDIGI yon (kuzeyden saat yonu). Ekranda doguya = saga.
        float toward = (float)((dirDeg + 180) * Math.PI / 180);
        wxWindKmh = windKmh;
        wxWindX = Math.Max(-6 * s, Math.Min(6 * s, (float)Math.Sin(toward) * windKmh * 0.08f * s));
        wxSnow = snow; wxRain = rain; wxThunder = thunder; wxTemp = temp; wxHail = hail;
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
    float rainLinger;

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
        menu.Items.Add("Dolu yağdır (30 sn)", null, (o, e) => { testHail = 30; Say("Dolu başladı!", W / 2f, 60 * s); });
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
        if (precip.Count > 0 || vehicles.Count > 0 || msgs.Count > 0 || balls.Held != null || boltTime > 0 ||
            groundY != groundTarget || wflow.TotalArea > 0.5f) return false;
        foreach (Snowball sb in balls.Balls) if (sb.Body.Velocity.LengthSquared > 1f) return false;
        foreach (DebrisInfo d in debris) if (!d.resting) return false;
        if (!ExtrasIdle()) return false;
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
    // Suyun akisi Rengine : Snow WaterFlow'da; burada sadece giderin yeri secilir ve cizilir.
    void UpdateWater()
    {
        float dt = 1f / 30f;
        if (EffRain() > 0)
        {
            rainLinger = 20;
            if (!wflow.DrainX.HasValue) wflow.DrainX = RR(W * 0.12f, W * 0.88f);   // rastgele bir yerde su gideri
        }
        else if (rainLinger > 0) rainLinger -= dt;
        else if (wflow.DrainX.HasValue && wflow.TotalArea < 1f) { wflow.Clear(); wflow.DrainX = null; }
    }

    void DrawRainWater(Graphics g)
    {
        if (wflow.DrainX.HasValue)
        {
            float drainX = wflow.DrainX.Value;
            float gw = 40 * s, gh = 8 * s, gx = drainX - gw / 2, gy = Ground(drainX) - gh * 0.6f;
            using (SolidBrush frame = new SolidBrush(Color.FromArgb(70, 75, 85))) g.FillRectangle(frame, gx - 2 * s, gy - 2 * s, gw + 4 * s, gh + 4 * s);
            using (SolidBrush hole = new SolidBrush(Color.FromArgb(22, 25, 32))) g.FillRectangle(hole, gx, gy, gw, gh);
            using (Pen bar = new Pen(Color.FromArgb(125, 130, 140), Math.Max(1, 2 * s)))
                for (int k = 1; k < 7; k++) g.DrawLine(bar, gx + k * gw / 7, gy, gx + k * gw / 7, gy + gh);
        }
        float[] dep = wflow.Depths;
        float minD = 0.15f * s;
        SolidBrush wb = null, hl = null;
        for (int i = 0; i < dep.Length; i++)
        {
            if (dep[i] < minD) continue;
            if (wb == null) { wb = new SolidBrush(Color.FromArgb(80, 135, 205)); hl = new SolidBrush(Color.FromArgb(175, 212, 250)); }
            float x = i * CW;
            float th = Math.Max(1.5f * s, Math.Min(5 * s, dep[i] * 2.5f));
            float y = groundY - h[i];
            g.FillRectangle(wb, x, y - th, CW, th);
            // akan suyun parlak lekeleri
            if ((int)(i + t * 12 * (wflow.DrainX.HasValue && wflow.DrainX.Value < x ? 1 : -1)) % 5 == 0)
                g.FillRectangle(hl, x, y - th, CW, 1);
        }
        if (wb != null) { wb.Dispose(); hl.Dispose(); }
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
            if (w.ledge != null) w.ledge.Left = w.rect.Left;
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
        if (ground != null)
        {
            ground.MaxHeight = maxH;
            for (int i = 0; i < N; i++) if (h[i] > maxH) h[i] = maxH;
        }
        if (pack != null)
        {
            if (!capsOn) foreach (WinInfo w in zOrder) { if (!w.noSnow) DumpSnow(w, 0, 0); ResetLedge(w); }
            foreach (WinInfo w in zOrder) if (w.ledge != null) w.ledge.Enabled = capsOn && !w.noSnow;
        }
        if (icicleSys != null)
        {
            icicleSys.Enabled = iciclesOn;
            if (!iciclesOn) icicleSys.Clear();
        }
        ApplyExtraSettings();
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
        manHail = false; flyersOn = true; driftOn = true; sledsOn = true; shovelOn = true;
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
        f.Text = "SnowHere! " + AppVersion + " Ayarları";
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
        AddCheck(g1, "Dolu yağsın", manHail, v => manHail = v, true);

        // --- Kar ve pencereler ---
        TableLayoutPanel g2 = NewGroup(root, "Kar ve pencereler");
        AddSlider(g2, "En fazla kar yüksekliği", 5, 40, (int)pilePct, v => "ekranın %" + v, v => pilePct = v, false);
        AddCheck(g2, "Pencerelerin üstünde kar biriksin", capsOn, v => capsOn = v, false);
        AddCheck(g2, "Buz sarkıtları oluşsun", iciclesOn, v => iciclesOn = v, false);
        AddCheck(g2, "Rüzgâr pencereleri yavaşça itsin", windPush, v => windPush = v, false);
        AddCheck(g2, "Sert rüzgârda kar savrulsun", driftOn, v => driftOn = v, false);

        // --- Eglence ---
        TableLayoutPanel g3 = NewGroup(root, "Eğlence");
        AddCombo(g3, "Kar araçları", new[] { "Kapalı", "Az", "Normal", "Çok" }, vehFreq, v => vehFreq = v);
        AddCheck(g3, "Kardan adam yapınca kar fırtınası başlasın", snowmanStorm, v => snowmanStorm = v, false);
        AddCheck(g3, "Kızakla kayan kardan adamlar gelsin", sledsOn, v => sledsOn = v, false);
        AddCheck(g3, "Rüzgârda yaprak, poşet ve kâğıt uçsun", flyersOn, v => flyersOn = v, false);
        AddCheck(g3, "Sağ tık basılı tutup sürükle: kar küre", shovelOn, v => shovelOn = v, false);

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
        root.Controls.Add(new Label { AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(4, 6, 0, 0),
            Text = "SnowHere! " + AppVersion + "  ·  " + RengineInfo.Credit + " (" + RengineInfo.FullName + ", " + SnowInfo.Name + " " + SnowInfo.Version + ")" });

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

// =====================================================================
//  26.1.1 YENILIKLERI: ruzgarda ucan nesneler, kar savrulmasi, dolu,
//  fareyle kar kureme, kizakla kayan kardan adam. Fizik: Rengine : Snow.
// =====================================================================

class FlyerLook { public Color color, color2; public float size; public int variant; }
class Sled
{
    public Rengine.Body body; public int dir; public float speed, age, stuck, angle, crashTime;
    public bool crashed;
}

partial class SnowForm
{
    public const string AppVersion = "26.1.1";

    SnowDrift drift;
    WindBlownSystem flyers;
    readonly List<Sled> sleds = new List<Sled>();
    float flyerDebt, nextSled = 40;
    float wxHail, testHail;
    bool manHail, flyersOn = true, driftOn = true, sledsOn = true, shovelOn = true;
    bool shoveling;
    PointF lastShovel;
    SolidBrush[] driftBrushes;

    float EffHail() { return Math.Max(autoMode ? wxHail : (manHail ? 1f : 0), testHail > 0 ? 1.2f : 0); }

    void SetupExtras()
    {
        drift = world.AddModule(new SnowDrift());
        drift.ThresholdSpeed = 28 * weatherSys.WindUnitsPerKmh;     // ~28 km/sa'ten itibaren kar savrulur
        drift.ErosionPerSecond = 1.6f * s;
        drift.ShelterHeight = 3 * s;
        drift.PuffSize = 4f * s;
        drift.PuffsPerArea = 0.5f / (s * s);
        drift.MaxPuffsPerSecond = 350;
        drift.BlowOffChunkArea = 35 * s * s;

        flyers = world.AddModule(new WindBlownSystem());
        flyers.Wind = weatherSys.Wind;
        flyers.TakeOffSpeed = 16 * weatherSys.WindUnitsPerKmh;
        flyers.GravityScale = 0.3f;
        flyers.MaxObjects = 45;
        flyers.KillBounds = new RRect(-350 * s, -900 * s, W + 350 * s, H + 100 * s);

        precip.HailPerSecond = 22f;
        precip.HailMass = 0.012f;
        precip.HailMeltSeconds = 6f;
        precip.HailBounces = 2;

        driftBrushes = new SolidBrush[8];
        // opak renkler: pencere seffaflik anahtarina (pembe) karismasin
        for (int i = 0; i < 8; i++) driftBrushes[i] = new SolidBrush(Color.FromArgb(222 + i * 4, 233 + i * 3, 248 + i));
        ApplyExtraSettings();
    }

    void ApplyExtraSettings()
    {
        if (drift != null) drift.Enabled = driftOn;
        if (flyers != null && !flyersOn) flyers.Clear();
        if (!sledsOn) ClearSleds();
    }

    void ClearExtras()
    {
        if (flyers != null) flyers.Clear();
        ClearSleds();
        shoveling = false;
    }

    bool ExtrasIdle()
    {
        if (sleds.Count > 0 || shoveling) return false;
        foreach (WindBlownObject o in flyers.Objects) if (!o.Resting) return false;
        return true;
    }

    // ---------------- her kare: Rengine adimindan once ----------------
    void UpdateExtrasPre(float dt)
    {
        if (testHail > 0) testHail -= dt;
        UpdateFlyerSpawn(dt);
        UpdateSledsPre(dt);
        UpdateShovel();
    }

    // ---------------- her kare: Rengine adimindan sonra ----------------
    void UpdateExtrasPost(float dt)
    {
        UpdateSledsPost(dt);
    }

    // =========== ruzgarda ucan nesneler: yaprak, poset, kagit ===========
    static readonly Color[] leafColors = {
        Color.FromArgb(196, 92, 28), Color.FromArgb(222, 158, 40), Color.FromArgb(160, 58, 30),
        Color.FromArgb(132, 96, 44), Color.FromArgb(205, 120, 35), Color.FromArgb(150, 130, 50) };
    static readonly Color[] bagColors = {
        Color.FromArgb(236, 245, 250), Color.FromArgb(120, 170, 235), Color.FromArgb(235, 90, 90),
        Color.FromArgb(250, 250, 250), Color.FromArgb(90, 190, 120) };

    void UpdateFlyerSpawn(float dt)
    {
        if (!flyersOn || gameMode) return;
        float kmh = weatherSys.Current.WindKmh;
        float wx = weatherSys.Wind.Velocity.X;
        if (kmh < 18 || Math.Abs(wx) < 1) return;
        flyerDebt += (kmh - 18) * 0.035f * (W / 1920f) * dt;
        while (flyerDebt >= 1)
        {
            flyerDebt -= 1;
            int dir = wx > 0 ? 1 : -1;
            float x = dir > 0 ? -25 * s : W + 25 * s;
            float y = RR(H * 0.12f, groundY - 60 * s);
            double k = rnd.NextDouble();
            int kind = k < 0.6 ? 0 : (k < 0.8 ? 1 : 2);
            float r = kind == 0 ? RR(7, 10) * s : (kind == 1 ? RR(14, 19) * s : RR(11, 15) * s);
            WindBlownObject o = flyers.Spawn(new Vec2(x, y), new Vec2(wx * 0.8f, RR(-20, 20) * s), r, kind);
            o.Life = 150;
            FlyerLook L = new FlyerLook { size = r, variant = rnd.Next(3) };
            if (kind == 0)
            {
                o.Drag = 2.2f; o.Lift = 0.42f; o.Flutter = 0.75f;
                L.color = leafColors[rnd.Next(leafColors.Length)];
                L.color2 = Color.FromArgb(Math.Max(0, L.color.R - 50), Math.Max(0, L.color.G - 45), Math.Max(0, L.color.B - 20));
            }
            else if (kind == 1)
            {
                o.Drag = 3.6f; o.Lift = 0.95f; o.Flutter = 0.5f;
                L.color = bagColors[rnd.Next(bagColors.Length)];
                L.color2 = Color.FromArgb(Math.Max(0, L.color.R - 60), Math.Max(0, L.color.G - 60), Math.Max(0, L.color.B - 60));
            }
            else
            {
                o.Drag = 2.8f; o.Lift = 0.6f; o.Flutter = 0.65f;
                L.color = Color.FromArgb(248, 246, 238);
                L.color2 = Color.FromArgb(150, 150, 160);
            }
            o.UserData = L;
        }
    }

    void DrawFlyers(Graphics g)
    {
        foreach (WindBlownObject o in flyers.Objects)
        {
            FlyerLook L = o.UserData as FlyerLook;
            if (L == null) continue;
            float r = L.size;
            GraphicsState st = g.Save();
            g.TranslateTransform(o.Position.X, o.Position.Y);
            g.RotateTransform(o.Angle);
            if (o.Kind == 0)
            {
                // yaprak: havada donerken yassilasir
                float flip = o.Resting ? 1f : Math.Max(0.25f, Math.Abs((float)Math.Cos(o.Phase * 0.8f)));
                g.ScaleTransform(1, flip);
                PointF[] leaf = {
                    new PointF(-r * 1.3f, 0), new PointF(-r * 0.6f, -r * 0.75f), new PointF(r * 0.4f, -r * 0.7f),
                    new PointF(r * 1.25f, 0), new PointF(r * 0.4f, r * 0.7f), new PointF(-r * 0.6f, r * 0.75f) };
                using (SolidBrush b = new SolidBrush(L.color)) g.FillPolygon(b, leaf);
                using (Pen p = new Pen(L.color2, 1))
                {
                    g.DrawPolygon(p, leaf);
                    g.DrawLine(p, -r * 1.3f, 0, r * 1.1f, 0);
                    g.DrawLine(p, -r * 0.2f, 0, r * 0.25f, -r * 0.45f);
                    g.DrawLine(p, -r * 0.2f, 0, r * 0.25f, r * 0.45f);
                    g.DrawLine(p, -r * 1.3f, 0, -r * 1.75f, r * 0.15f);   // sap
                }
            }
            else if (o.Kind == 1)
            {
                // poset: havada sisip soner
                float puff = o.Resting ? 0.55f : 0.8f + 0.25f * (float)Math.Sin(o.Phase * 2.2f);
                float bw = r * 1.5f, bh = r * 1.6f * puff;
                using (SolidBrush b = new SolidBrush(L.color))
                {
                    g.FillEllipse(b, -bw / 2, -bh / 2 + r * 0.2f, bw, bh);
                    g.FillRectangle(b, -bw * 0.42f, -bh / 2 + r * 0.1f, bw * 0.84f, bh * 0.5f);
                }
                using (Pen p = new Pen(L.color2, 1))
                {
                    g.DrawEllipse(p, -bw / 2, -bh / 2 + r * 0.2f, bw, bh);
                    // kulplar
                    g.DrawArc(p, -bw * 0.45f, -bh / 2 - r * 0.45f, bw * 0.32f, r * 0.75f, 180, 180);
                    g.DrawArc(p, bw * 0.13f, -bh / 2 - r * 0.45f, bw * 0.32f, r * 0.75f, 180, 180);
                    // kirisiklar
                    g.DrawLine(p, -bw * 0.15f, -bh * 0.1f, -bw * 0.05f, bh * 0.3f);
                    g.DrawLine(p, bw * 0.18f, -bh * 0.05f, bw * 0.1f, bh * 0.25f);
                }
            }
            else
            {
                // kagit: donerken kenarindan gorunur
                float flip = o.Resting ? 1f : Math.Max(0.15f, Math.Abs((float)Math.Cos(o.Phase * 0.6f)));
                g.ScaleTransform(flip, 1);
                float pw = r * 1.5f, ph = r * 1.9f;
                using (SolidBrush b = new SolidBrush(L.color)) g.FillRectangle(b, -pw / 2, -ph / 2, pw, ph);
                using (Pen p = new Pen(Color.FromArgb(185, 185, 195), 1)) g.DrawRectangle(p, -pw / 2, -ph / 2, pw, ph);
                using (Pen p = new Pen(L.color2, 1))
                    for (int k = 0; k < 4; k++)
                    {
                        float yy = -ph * 0.32f + k * ph * 0.2f;
                        g.DrawLine(p, -pw * 0.32f, yy, pw * (k == 3 ? 0.05f : 0.32f), yy);
                    }
            }
            g.Restore(st);
        }
    }

    // =========== dolu ve savrulan kar cizimi ===========
    void DrawHail(Graphics g)
    {
        Particle[] ps = precip.Items;
        int pc = precip.Count;
        SolidBrush ice = null; Pen edge = null;
        for (int i = 0; i < pc; i++)
        {
            if (ps[i].Kind != PrecipitationKind.Hail) continue;
            if (ice == null) { ice = new SolidBrush(Color.FromArgb(232, 240, 250)); edge = new Pen(Color.FromArgb(140, 170, 205), 1); }
            float d = ps[i].Size;
            if (ps[i].UserInt >= 100 && ps[i].Life > 0) d *= Math.Max(0.35f, Math.Min(1f, (ps[i].Life - ps[i].Age) / 2f)); // erirken kuculur
            float x = ps[i].Position.X - d / 2, y = ps[i].Position.Y - d / 2;
            g.FillEllipse(ice, x, y, d, d);
            g.DrawEllipse(edge, x, y, d, d);
            g.FillRectangle(Brushes.White, x + d * 0.25f, y + d * 0.2f, 1, 1);
        }
        if (ice != null) { ice.Dispose(); edge.Dispose(); }
    }

    void DrawDriftPuffs(Graphics g)
    {
        Particle[] ps = precip.Items;
        int pc = precip.Count;
        for (int i = 0; i < pc; i++)
        {
            if (ps[i].Kind != PrecipitationKind.Drift) continue;
            float life = ps[i].Life > 0 ? ps[i].Life : 1;
            float a = Math.Max(0f, 1f - ps[i].Age / life);
            float fadeIn = Math.Min(1f, ps[i].Age * 5f);
            int bi = Math.Max(0, Math.Min(7, (int)(a * 8)));
            // tozu ruzgar yonunde uzat; solarken kuculur
            float d = ps[i].Size * (0.35f + 0.65f * a) * (0.4f + 0.6f * fadeIn);
            if (d < 0.8f) continue;
            float stretch = 1.2f + Math.Min(1.8f, Math.Abs(ps[i].Velocity.X) / (90 * s));
            g.FillEllipse(driftBrushes[bi], ps[i].Position.X - d * stretch, ps[i].Position.Y - d * 0.5f, d * 2 * stretch, d);
        }
    }

    // =========== fareyle kar kureme (sag tik basili tut + surukle) ===========
    bool TryStartShovel(MouseEventArgs e)
    {
        if (!shovelOn) return false;
        if (pack.FieldAt(new Vec2(e.X, e.Y), 10 * s) == null) return false;
        shoveling = true;
        lastShovel = new PointF(e.X, e.Y);
        return true;
    }

    void UpdateShovel()
    {
        if (!shoveling) return;
        if ((Control.MouseButtons & MouseButtons.Right) == 0) { shoveling = false; return; }
        Point mp = PointToClient(Cursor.Position);
        float dx = mp.X - lastShovel.X;
        if (Math.Abs(dx) < 1) return;
        // hizli surukleme: adim adim kure (kar yolda kalmasin)
        int steps = Math.Max(1, (int)(Math.Abs(dx) / (6 * s)));
        float moved = 0;
        for (int k = 1; k <= steps; k++)
        {
            float x0 = lastShovel.X + dx * (k - 1) / steps, x1 = lastShovel.X + dx * k / steps;
            float y = lastShovel.Y + (mp.Y - lastShovel.Y) * k / steps;
            moved += pack.Shovel(new Vec2(x0, y), new Vec2(x1, y), 10 * s);
        }
        if (moved > 20 * s * s)
        {
            // kurekten savrulan kar tozu
            int n = Math.Min(6, 1 + (int)(moved / (150 * s * s)));
            int dir = dx > 0 ? 1 : -1;
            for (int k = 0; k < n; k++)
                precip.SpawnDrift(new Vec2(mp.X + dir * RR(6, 20) * s, mp.Y - RR(2, 10) * s),
                    new Vec2(dir * RR(40, 140) * s, -RR(30, 120) * s), RR(2, 4) * s, RR(0.4f, 0.9f));
        }
        lastShovel = mp;
    }

    void DrawShovel(Graphics g)
    {
        if (!shoveling) return;
        Point mp = PointToClient(Cursor.Position);
        int dir = mp.X >= lastShovel.X ? 1 : -1;
        GraphicsState st = g.Save();
        g.TranslateTransform(mp.X, mp.Y);
        g.ScaleTransform(dir * s, s);
        using (Pen handle = new Pen(Color.FromArgb(120, 78, 40), 4))
        {
            g.DrawLine(handle, -6, -4, -40, -46);
            g.DrawLine(handle, -46, -46, -34, -46);
        }
        PointF[] blade = { new PointF(-4, -14), new PointF(10, -16), new PointF(12, 2), new PointF(-2, 4) };
        using (SolidBrush b = new SolidBrush(Color.FromArgb(205, 40, 45))) g.FillPolygon(b, blade);
        using (Pen p = new Pen(Color.FromArgb(120, 20, 25), 1.5f)) g.DrawPolygon(p, blade);
        g.Restore(st);
    }

    // =========== kizakla kayan kardan adam ===========
    void SpawnSled()
    {
        int dir = rnd.Next(2) == 0 ? 1 : -1;
        float r = 11 * s;
        float x, y;
        // once karli bir pencere ustunden kaymayi dene ("yamactan")
        List<WinInfo> cands = new List<WinInfo>();
        foreach (WinInfo w in zOrder)
            if (!w.noSnow && w.ledge != null && w.ledge.Enabled && w.rect.Width > 220 * s && w.ledge.TotalArea / w.ledge.Width > 4 * s) cands.Add(w);
        if (cands.Count > 0 && rnd.Next(3) > 0)
        {
            WinInfo w = cands[rnd.Next(cands.Count)];
            x = dir > 0 ? w.rect.Left + 24 * s : w.rect.Right - 24 * s;
            int col = w.ledge.ColumnAt(x);
            if (w.ledge.IsHidden(col)) { x = dir > 0 ? r + 3 : W - r - 3; y = Ground(x) - r - 2; }
            else y = w.rect.Top - w.ledge.HeightAt(x) - r - 2;
        }
        else
        {
            x = dir > 0 ? r + 3 : W - r - 3;
            y = Ground(x) - r - 2;
        }
        Rengine.Body b = new Rengine.Body(new Vec2(x, y), r, 2.5f);
        b.RollWhenGrounded = false;
        b.Friction = 0.03f;
        b.Restitution = 0.05f;
        b.LinearDamping = 0.02f;
        Sled sl = new Sled { body = b, dir = dir, speed = RR(150, 230) * s };
        b.Tag = sl;
        b.Name = "Sled";
        world.AddBody(b);
        sleds.Add(sl);
    }

    void ClearSleds()
    {
        foreach (Sled sl in sleds) if (sl.body.World != null) world.RemoveBody(sl.body);
        sleds.Clear();
    }

    void UpdateSledsPre(float dt)
    {
        nextSled -= dt;
        if (nextSled <= 0)
        {
            nextSled = demo ? RR(12, 20) : RR(50, 110);
            if (sledsOn && !gameMode && sleds.Count < 2 && (AvgH() > 4 * s || demo)) SpawnSled();
        }
        foreach (Sled sl in sleds)
        {
            Rengine.Body b = sl.body;
            if (sl.crashed) continue;
            if (b.Grounded)
            {
                float vx = b.Velocity.X;
                float target = sl.dir * sl.speed;
                b.Velocity = new Vec2(vx + (target - vx) * Math.Min(1f, dt * 2.5f), b.Velocity.Y);
                // karda kizak izi
                if (b.GroundSurface == ground)
                {
                    int c = Col(b.Position.X);
                    if (h[c] > 2 * s) h[c] -= 0.08f * s;
                }
            }
        }
    }

    void UpdateSledsPost(float dt)
    {
        for (int i = sleds.Count - 1; i >= 0; i--)
        {
            Sled sl = sleds[i];
            Rengine.Body b = sl.body;
            sl.age += dt;
            float r = b.Radius;
            bool gone = b.World == null || b.Position.Y > H + 50;
            if (!sl.crashed)
            {
                if ((sl.dir > 0 && b.Position.X >= W - r - 2 && sl.age > 1) || (sl.dir < 0 && b.Position.X <= r + 2 && sl.age > 1)) gone = true;
                // bir yere takildi mi? (buyuk kar yigini, duvar)
                if (b.Grounded && Math.Abs(b.Velocity.X) < 15 * s) sl.stuck += dt; else sl.stuck = 0;
                if (sl.stuck > 1.2f) CrashSled(sl, null);
                // egime gore egil
                HeightField hf = b.GroundSurface as HeightField;
                float target = hf != null ? (float)(Math.Atan(-hf.SlopeAt(b.Position.X)) * 180 / Math.PI) : (b.Velocity.Y < 0 ? -10 * sl.dir : 8 * sl.dir);
                sl.angle += (target - sl.angle) * 0.2f;
            }
            else
            {
                sl.crashTime += dt;
                sl.angle += ((sl.dir > 0 ? 160 : -160) - sl.angle) * 0.15f;   // ters dondu
                if (sl.crashTime > 14) gone = true;
            }
            if (gone)
            {
                if (b.World != null) world.RemoveBody(b);
                sleds.RemoveAt(i);
            }
        }
    }

    // kizak bir kartopuna carpti mi?
    void OnSledImpact(ImpactInfo info)
    {
        Sled sl = info.Body.Tag as Sled;
        Rengine.Body other = info.Other;
        if (sl == null && other != null) { sl = other.Tag as Sled; other = info.Body; }
        if (sl == null || sl.crashed || other == null) return;
        if (SnowballSystem.Of(other) == null) return;
        if (info.Speed < 50 * s) return;
        CrashSled(sl, other);
    }

    void CrashSled(Sled sl, Rengine.Body hit)
    {
        if (sl.crashed) return;
        sl.crashed = true;
        Rengine.Body b = sl.body;
        float r = b.Radius;
        float vx = b.Velocity.X;
        b.Velocity = new Vec2(vx * 0.3f, b.Velocity.Y);
        b.Friction = 0.8f;
        // kizakci kardan adam ucar: iki kucuk kartopu + sapka + havuc
        float fx = b.Position.X, fy = b.Position.Y - r * 1.6f;
        float throwV = Math.Max(Math.Abs(vx), 120 * s) * sl.dir;
        Snowball body1 = NewBall(fx, fy, 9 * s);
        body1.Body.Velocity = new Vec2(throwV * 0.8f, -RR(150, 240) * s);
        Snowball head1 = NewBall(fx + sl.dir * 6 * s, fy - 14 * s, 6.5f * s);
        head1.Body.Velocity = new Vec2(throwV * 1.05f, -RR(220, 320) * s);
        SpawnDebris(0, fx, fy - 22 * s, throwV / 30 * 1.1f, -RR(6, 10) * s, sl.dir * 20, RR(-15, 15), 7 * s, 0, 30);
        SpawnDebris(2, fx + sl.dir * 8 * s, fy - 14 * s, throwV / 30, -RR(4, 8) * s, 0, RR(-20, 20), 6 * s, 0, 30);
        Say("Hoppaa!", fx, fy - 40 * s);
    }

    void DrawSleds(Graphics g)
    {
        foreach (Sled sl in sleds)
        {
            Rengine.Body b = sl.body;
            float r = b.Radius;
            GraphicsState st = g.Save();
            g.TranslateTransform(b.Position.X, b.Position.Y + r);       // kizagin tabani
            g.RotateTransform(sl.angle);
            g.ScaleTransform(sl.dir, 1);
            float L = r * 3.2f;
            // kizak: kizaklar + tahta
            using (Pen runner = new Pen(Color.FromArgb(150, 30, 35), Math.Max(2, 2.2f * s)))
            {
                g.DrawLine(runner, -L / 2, -1, L / 2 - r * 0.3f, -1);
                g.DrawArc(runner, L / 2 - r * 0.7f, -r * 0.8f, r * 0.8f, r * 0.8f, 270, 180);
                g.DrawLine(runner, -L * 0.3f, -1, -L * 0.3f, -r * 0.45f);
                g.DrawLine(runner, L * 0.25f, -1, L * 0.25f, -r * 0.45f);
            }
            using (SolidBrush wood = new SolidBrush(Color.FromArgb(160, 105, 55)))
                g.FillRectangle(wood, -L / 2, -r * 0.7f, L * 0.9f, r * 0.3f);
            using (Pen plank = new Pen(Color.FromArgb(110, 70, 35), 1))
                for (int k = 1; k < 4; k++) g.DrawLine(plank, -L / 2 + k * L * 0.22f, -r * 0.7f, -L / 2 + k * L * 0.22f, -r * 0.4f);
            if (!sl.crashed)
            {
                // kucuk kardan adam oturuyor
                float r1 = r * 0.95f, r2 = r * 0.68f;
                float by = -r * 0.7f - r1 * 0.85f, hy = by - r1 - r2 * 0.7f;
                g.FillEllipse(bSnow, -r1 - r * 0.1f, by - r1, r1 * 2, r1 * 2);
                g.DrawEllipse(pEdge2, -r1 - r * 0.1f, by - r1, r1 * 2, r1 * 2);
                using (Pen rope = new Pen(Color.FromArgb(110, 70, 35), Math.Max(1.5f, 2 * s)))
                {
                    g.DrawLine(rope, r1 * 0.5f, by - r1 * 0.3f, L / 2 - r * 0.25f, -r * 0.5f);   // kol + ip
                    g.DrawLine(rope, -r1 * 0.9f, by - r1 * 0.4f, -r1 * 1.6f, by - r1 * 1.1f); // sallanan kol
                }
                g.FillEllipse(bSnow, -r2, hy - r2, r2 * 2, r2 * 2);
                g.DrawEllipse(pEdge2, -r2, hy - r2, r2 * 2, r2 * 2);
                g.FillRectangle(bRed, -r2 * 0.9f, hy + r2 * 0.55f, r2 * 1.8f, r2 * 0.35f);
                g.FillRectangle(bRed, -r2 * 0.9f, hy + r2 * 0.6f, r2 * 0.3f, r2 * 0.9f);    // ruzgarda atki ucu
                float er = Math.Max(2, r2 * 0.22f);
                g.FillEllipse(bCoal, r2 * 0.15f, hy - r2 * 0.3f, er, er);
                g.FillEllipse(bCoal, r2 * 0.55f, hy - r2 * 0.3f, er, er);
                g.FillPolygon(bOrange, new PointF[] { new PointF(r2 * 0.5f, hy), new PointF(r2 * 0.5f, hy + r2 * 0.25f), new PointF(r2 * 1.5f, hy + r2 * 0.1f) });
                g.FillRectangle(bHat, -r2 * 0.9f, hy - r2 * 0.95f, r2 * 1.8f, r2 * 0.22f);
                g.FillRectangle(bHat, -r2 * 0.6f, hy - r2 * 1.75f, r2 * 1.2f, r2 * 0.85f);
            }
            g.Restore(st);
        }
    }
}
