// Desktop Keyboard Clicker - a live wallpaper: a floor full of keycaps; hover the mouse over keys to click them.
// Build: build.bat (uses the C# 5 compiler that ships with Windows / .NET Framework 4.x)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

class Key
{
    public string Label; public Color Col; public RectangleF R;
    public float Press, Glow; public bool Down; public Color Flash;
}

class ClickerForm : Form
{
    static readonly float[] SizeRows = { 20, 16, 12, 8, 5 }; // keys per screen height, matches Settings.Sizes
    static readonly float[] ShapeRadius = { 0.03f, 0.16f, 0.3f, 1f }; // corner radius / key size, matches Settings.Shapes
    public static readonly string SoundsDir = Path.Combine(Path.GetDirectoryName(typeof(ClickerForm).Assembly.Location), "sounds");
    const string Letters = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";

    readonly Settings cfg = new Settings();
    SettingsForm settingsWindow;

    // ---- runtime ----
    readonly Random rnd = new Random();
    readonly Stopwatch sw = Stopwatch.StartNew();
    readonly System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer { Interval = 15 };
    float lastTick, hue;
    readonly Audio audio = new Audio();
    List<IntPtr> clips = new List<IntPtr>(); List<int> clipBytes = new List<int>();

    Key[] keys = new Key[0];
    int cols, rows, hover = -1;
    float u, gx, gy; // key size and grid origin
    Point lastMouse = new Point(int.MinValue, 0);
    bool lastOver;

    readonly bool windowed;
    int W, H;
    Bitmap bgOnly, bgKeys;
    Color floor;
    FontFamily fam;
    NotifyIcon tray;
    Rectangle dirtyRect;

    public ClickerForm(bool windowed)
    {
        this.windowed = windowed;
        cfg.Load();
        LoadSound();

        Text = "Keyboard Clicker";
        DoubleBuffered = true;
        if (windowed) { ClientSize = new Size(1280, 720); StartPosition = FormStartPosition.CenterScreen; }
        else { FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; Bounds = Screen.PrimaryScreen.Bounds; }

        tick.Tick += (s, e) => Tick();
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (s, e) => { if (!windowed) Place(); };

        var menu = new ContextMenuStrip();
        var open = new ToolStripMenuItem("Settings...", null, (s, e) => OpenSettings());
        open.Font = new Font(open.Font, FontStyle.Bold);
        menu.Items.Add(open);
        menu.Items.Add("Exit", null, (s, e) => Close());
        tray = new NotifyIcon { Icon = MakeIcon(), Text = "Keyboard Clicker", ContextMenuStrip = menu, Visible = true };
        tray.DoubleClick += (s, e) => OpenSettings();
    }

    void OpenSettings()
    {
        if (settingsWindow == null || settingsWindow.IsDisposed)
            settingsWindow = new SettingsForm(cfg, tray.Icon, soundChanged =>
            {
                cfg.Save();
                if (soundChanged) { LoadSound(); PlayClick(); } // preview the new sound/volume
                else { DoLayout(); Invalidate(); }
            });
        settingsWindow.Show();
        settingsWindow.Activate();
    }

    // ================= desktop attach (WorkerW trick) =================
    IntPtr desktopParent, insertAfter;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            if (!windowed) cp.ExStyle |= 0x08000000 | 0x80; // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
            return cp;
        }
    }
    protected override bool ShowWithoutActivation { get { return !windowed; } }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if (!windowed) Attach();
        lastTick = Now;
        tick.Start();
    }

    protected override void OnShown(EventArgs e) { base.OnShown(e); if (!windowed) Place(); }

    void Attach()
    {
        IntPtr progman = FindWindow("Progman", null);
        IntPtr res;
        SendMessageTimeout(progman, 0x052C, IntPtr.Zero, IntPtr.Zero, 0, 1000, out res); // ask Explorer to spawn the wallpaper WorkerW

        IntPtr defView = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
        IntPtr childWorker = FindWindowEx(progman, IntPtr.Zero, "WorkerW", null);
        if (defView != IntPtr.Zero && childWorker != IntPtr.Zero)
        {
            // Windows 11 24H2+: WorkerW lives inside Progman; sit between the icons and the WorkerW.
            desktopParent = progman; insertAfter = defView;
            // 24H2 needs a layered child here (Lively does the same). On Win10 a layered child breaks rendering, so only here.
            SetWindowLong(Handle, -20, GetWindowLong(Handle, -20) | 0x80000); // WS_EX_LAYERED
            SetLayeredWindowAttributes(Handle, 0, 255, 2);
        }
        else
        {
            IntPtr worker = IntPtr.Zero;
            EnumWindows((top, p) =>
            {
                if (FindWindowEx(top, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
                    worker = FindWindowEx(IntPtr.Zero, top, "WorkerW", null);
                return true;
            }, IntPtr.Zero);
            desktopParent = worker != IntPtr.Zero ? worker : progman;
        }
        SetWindowLong(Handle, -16, (GetWindowLong(Handle, -16) & ~unchecked((int)0x80000000)) | 0x40000000 | 0x04000000); // WS_POPUP -> WS_CHILD | WS_CLIPSIBLINGS
        SetParent(Handle, desktopParent);
        Place();
    }

    void Place()
    {
        if (desktopParent == IntPtr.Zero) return;
        Rectangle b = Screen.PrimaryScreen.Bounds;
        var rc = new RECT { L = b.Left, T = b.Top, R = b.Right, B = b.Bottom };
        MapWindowPoints(IntPtr.Zero, desktopParent, ref rc, 2);
        SetWindowPos(Handle, insertAfter, rc.L, rc.T, rc.R - rc.L, rc.B - rc.T, 0x10 | 0x40); // NOACTIVATE | SHOWWINDOW
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        audio.Dispose();
        tray.Visible = false; tray.Dispose();
        if (!windowed)
        {
            // Re-apply the current wallpaper so Explorer repaints over our last frame.
            var sb = new StringBuilder(260);
            SystemParametersInfo(0x73 /*GET*/, 260, sb, 0);
            SystemParametersInfo(0x14 /*SET*/, 0, sb, 0);
        }
        base.OnFormClosed(e);
    }

    // ================= sound =================
    void LoadSound()
    {
        audio.StopAll(); // voices may still point at the old clips
        foreach (IntPtr p in clips) Marshal.FreeHGlobal(p);
        clips = new List<IntPtr>(); clipBytes = new List<int>();
        var samples = new List<short[]>();
        if (cfg.Sound == "Synth") samples.AddRange(SynthClicks());
        else if (cfg.Sound != "Off")
        {
            string dir = Path.Combine(SoundsDir, cfg.Sound);
            if (Directory.Exists(dir))
                foreach (string f in Directory.GetFiles(dir, "*.wav"))
                {
                    short[] s = Audio.ReadWav(f);
                    if (s != null && s.Length > 0) samples.Add(s);
                }
            if (samples.Count == 0) samples.AddRange(SynthClicks()); // pack missing: don't go silent
        }
        foreach (short[] s in samples)
        {
            var scaled = new short[s.Length];
            for (int i = 0; i < s.Length; i++) scaled[i] = (short)(s[i] * cfg.Volume / 100);
            IntPtr p = Marshal.AllocHGlobal(scaled.Length * 2);
            Marshal.Copy(scaled, 0, p, scaled.Length);
            clips.Add(p); clipBytes.Add(scaled.Length * 2);
        }
    }

    void PlayClick()
    {
        if (clips.Count == 0) return;
        int i = rnd.Next(clips.Count);
        audio.Play(clips[i], clipBytes[i]);
    }

    // Synthesized keycap "thock": noise click + tick + low body, a few pitch variants.
    static List<short[]> SynthClicks()
    {
        var r = new Random(7);
        var list = new List<short[]>();
        int n = Audio.Rate * 50 / 1000;
        for (int v = 0; v < 4; v++)
        {
            var o = new short[n];
            double tk = 2200 + v * 300, body = 150 + v * 20;
            for (int i = 0; i < n; i++)
            {
                double t = (double)i / Audio.Rate;
                double s = (r.NextDouble() * 2 - 1) * Math.Exp(-t * 220) * 0.45
                         + Math.Sin(2 * Math.PI * tk * t) * Math.Exp(-t * 120) * 0.2
                         + Math.Sin(2 * Math.PI * body * t) * Math.Exp(-t * 70) * 0.4;
                o[i] = (short)(Math.Max(-1, Math.Min(1, s)) * 22000);
            }
            list.Add(o);
        }
        return list;
    }

    // ================= mouse =================
    float Now { get { return (float)sw.Elapsed.TotalSeconds; } }

    // Only play when the cursor is actually over the visible wallpaper (desktop) or our own window.
    bool OverDesktop(Point screen)
    {
        IntPtr root = GetAncestor(WindowFromPoint(screen), 2 /*GA_ROOT*/);
        if (root == Handle) return true;
        var sb = new StringBuilder(32);
        GetClassName(root, sb, 32);
        string c = sb.ToString();
        return c == "Progman" || c == "WorkerW";
    }

    int CellAt(float x, float y)
    {
        int c = (int)Math.Floor((x - gx) / u), r = (int)Math.Floor((y - gy) / u);
        return c < 0 || r < 0 || c >= cols || r >= rows ? -1 : r * cols + c;
    }

    void PollMouse()
    {
        Point scr = Cursor.Position;
        if (scr == lastMouse) return;
        Point from = lastMouse;
        bool wasOver = lastOver;
        lastMouse = scr;
        lastOver = OverDesktop(scr);
        Point p = PointToClient(scr);
        if (!lastOver || keys.Length == 0) { SetHover(-1); return; }

        Point a = wasOver ? PointToClient(from) : p; // don't sweep across the area hidden under other windows
        // Walk the segment so fast swipes click every key they cross.
        float dx = p.X - a.X, dy = p.Y - a.Y;
        int steps = Math.Min(400, (int)(Math.Sqrt(dx * dx + dy * dy) / (u * 0.25f)) + 1);
        bool pressed = false;
        for (int i = 1; i <= steps; i++)
        {
            int cell = CellAt(a.X + dx * i / steps, a.Y + dy * i / steps);
            if (cell != hover) { SetHover(cell); if (cell >= 0) { PressKey(keys[cell]); pressed = true; } }
        }
        if (pressed) PlayClick();
    }

    void SetHover(int cell)
    {
        if (hover >= 0) { keys[hover].Down = false; Dirty(keys[hover]); }
        hover = cell;
        if (cell >= 0 && cfg.Hold) keys[cell].Down = true;
    }

    void PressKey(Key k)
    {
        k.Press = 1;
        if (cfg.Press == "Rainbow glow") { hue += 37; k.Flash = Hsv(hue, 0.6f, 1f); k.Glow = 1; }
        else if (cfg.Press == "White flash") { k.Flash = Color.White; k.Glow = 1; }
        Dirty(k);
    }

    // ================= animation =================
    void Dirty(Key k)
    {
        var ri = Rectangle.Round(RectangleF.Inflate(k.R, u * 0.25f, u * 0.25f));
        dirtyRect = dirtyRect.IsEmpty ? ri : Rectangle.Union(dirtyRect, ri);
    }

    void Tick()
    {
        float now = Now, dt = Math.Min(0.05f, now - lastTick);
        lastTick = now;
        PollMouse();
        foreach (var k in keys)
        {
            if ((k.Press <= 0 || k.Down) && k.Glow <= 0) continue;
            if (!k.Down) k.Press = Math.Max(0, k.Press - dt * 7);
            k.Glow = Math.Max(0, k.Glow - dt * 1.6f);
            Dirty(k);
        }
        if (!dirtyRect.IsEmpty) { Invalidate(dirtyRect); dirtyRect = Rectangle.Empty; }
    }

    // ================= rendering =================
    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        DoLayout();
        Invalidate();
    }

    Color KeyColor(Random lr, int c, int r)
    {
        switch (cfg.Theme)
        {
            case "Classic": return Color.FromArgb(236, 236, 242);
            case "Midnight": return Color.FromArgb(50, 54, 70);
            case "Candy": return Hsv(new[] { 330, 285, 190, 45 }[lr.Next(4)], 0.38f, 1f);
            case "Ocean": return Hsv(175 + lr.Next(45), 0.5f, 0.95f);
            default: return Hsv(c * 9 + r * 14, 0.5f, 1f); // Rainbow: soft diagonal bands
        }
    }

    void DoLayout()
    {
        W = ClientSize.Width; H = ClientSize.Height;
        if (W < 100 || H < 100) return;
        u = H / SizeRows[Math.Max(0, Array.IndexOf(Settings.Sizes, cfg.Size))];
        string t = cfg.Theme;
        floor = t == "Classic" ? Color.FromArgb(60, 62, 72) : t == "Midnight" ? Color.FromArgb(10, 10, 16)
              : t == "Candy" ? Color.FromArgb(70, 40, 80) : t == "Ocean" ? Color.FromArgb(12, 32, 60) : Color.FromArgb(32, 30, 50);
        try { fam = new FontFamily(cfg.Font); } catch (ArgumentException) { fam = FontFamily.GenericSansSerif; } // font not installed
        cols = (int)Math.Ceiling(W / u); rows = (int)Math.Ceiling(H / u);
        gx = (W - cols * u) / 2; gy = (H - rows * u) / 2;
        var lr = new Random(1234); // fixed seed: same labels every launch
        keys = new Key[cols * rows];
        hover = -1;
        float pad = u * 0.05f;
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
                keys[r * cols + c] = new Key
                {
                    Label = Letters[lr.Next(Letters.Length)].ToString(),
                    Col = KeyColor(lr, c, r),
                    R = new RectangleF(gx + c * u + pad, gy + r * u + pad, u - 2 * pad, u - 2 * pad),
                };

        if (bgOnly != null) { bgOnly.Dispose(); bgKeys.Dispose(); }
        bgOnly = new Bitmap(W, H, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(bgOnly))
        using (var b = new SolidBrush(floor))
            g.FillRectangle(b, 0, 0, W, H);
        bgKeys = new Bitmap(bgOnly);
        using (var g = Graphics.FromImage(bgKeys))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            foreach (var k in keys) DrawKey(g, k, false);
        }
    }

    void DrawKey(Graphics g, Key k, bool glow)
    {
        float d = u * 0.13f, rad = u * ShapeRadius[Math.Max(0, Array.IndexOf(Settings.Shapes, cfg.Shape))];
        Color c = k.Glow > 0 ? Lerp(k.Col, k.Flash, Math.Min(1, k.Glow * 1.3f)) : k.Col;
        RectangleF R = k.R;
        float sink = k.Press;
        if (cfg.Press == "Bounce") { float s = 0.08f * k.Press * R.Width; R = RectangleF.Inflate(R, -s, -s); sink = 0; } // shrink instead of sinking
        if (glow && k.Glow > 0)
            using (var p = Round(RectangleF.Inflate(R, u * 0.14f * k.Glow, u * 0.14f * k.Glow), rad * 1.5f))
            using (var b = new SolidBrush(Color.FromArgb((int)(150 * k.Glow), k.Flash))) g.FillPath(b, p);
        var side = new RectangleF(R.X, R.Y + d, R.Width, R.Height - d);
        var top = new RectangleF(R.X, R.Y + sink * d * 0.85f, R.Width, R.Height - d);
        using (var p = Round(side, rad)) using (var b = new SolidBrush(Mul(c, 0.55f))) g.FillPath(b, p);
        using (var p = Round(top, rad))
        {
            using (var b = new LinearGradientBrush(RectangleF.Inflate(top, 0, 1), Lerp(c, Color.White, 0.35f), c, 90f)) g.FillPath(b, p);
            using (var pen = new Pen(Mul(c, 0.7f), Math.Max(1, u * 0.025f))) g.DrawPath(pen, p);
        }
        using (var p = Round(RectangleF.Inflate(top, -u * 0.1f, -u * 0.1f), rad * 0.7f))
        using (var b = new SolidBrush(Color.FromArgb(45, 255, 255, 255))) g.FillPath(b, p);
        if (cfg.Text == "Hidden") return;
        Color fill = cfg.Text == "Black" ? Color.FromArgb(30, 30, 40) : cfg.Text == "Key color" ? Mul(c, 0.45f) : Color.White;
        float stroke = cfg.Text == "White outline" ? u * 0.045f : 0;
        Outlined(g, k.Label, u * 0.36f * R.Width / k.R.Width, top.X + top.Width / 2, top.Y + top.Height / 2, fill, stroke);
    }

    protected override void OnPaintBackground(PaintEventArgs e) { }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (bgKeys == null) return;
        var g = e.Graphics;
        Rectangle clip = e.ClipRectangle;
        g.CompositingMode = CompositingMode.SourceCopy;
        g.DrawImage(bgKeys, clip, clip, GraphicsUnit.Pixel);
        // clear the cells of animated keys back to the floor, then redraw them live
        var live = new List<Key>();
        foreach (var k in keys)
            if ((k.Press > 0 || k.Glow > 0) && clip.IntersectsWith(Rectangle.Round(RectangleF.Inflate(k.R, u * 0.25f, u * 0.25f)))) live.Add(k);
        foreach (var k in live)
        {
            var r = Rectangle.Round(RectangleF.Inflate(k.R, 2, 2));
            g.DrawImage(bgOnly, r, r, GraphicsUnit.Pixel);
        }
        g.CompositingMode = CompositingMode.SourceOver;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        foreach (var k in live) DrawKey(g, k, true);
    }

    // ================= drawing helpers =================
    void Outlined(Graphics g, string s, float size, float x, float y, Color fill, float stroke)
    {
        using (var path = new GraphicsPath())
        using (var sf = new StringFormat())
        {
            sf.Alignment = StringAlignment.Center; sf.LineAlignment = StringAlignment.Center;
            path.AddString(s, fam, 0, size, new PointF(x, y), sf);
            if (stroke > 0)
                using (var pen = new Pen(Color.FromArgb(28, 22, 48), stroke * 2) { LineJoin = LineJoin.Round }) g.DrawPath(pen, path);
            using (var br = new SolidBrush(fill)) g.FillPath(br, path);
        }
    }

    static GraphicsPath Round(RectangleF r, float rad)
    {
        var p = new GraphicsPath();
        float d = Math.Max(0.1f, Math.Min(rad * 2, Math.Min(r.Width, r.Height)));
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    static Color Lerp(Color a, Color b, float t)
    {
        return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
    }
    static Color Mul(Color c, float f) { return Color.FromArgb((int)(c.R * f), (int)(c.G * f), (int)(c.B * f)); }

    static Color Hsv(float h, float s, float v)
    {
        h = ((h % 360) + 360) % 360 / 60f;
        int i = (int)h; float f = h - i, p = v * (1 - s), q = v * (1 - s * f), t = v * (1 - s * (1 - f)), r, g, b;
        switch (i)
        {
            case 0: r = v; g = t; b = p; break;
            case 1: r = q; g = v; b = p; break;
            case 2: r = p; g = v; b = t; break;
            case 3: r = p; g = q; b = v; break;
            case 4: r = t; g = p; b = v; break;
            default: r = v; g = p; b = q; break;
        }
        return Color.FromArgb((int)(r * 255), (int)(g * 255), (int)(b * 255));
    }

    static Icon MakeIcon()
    {
        using (var bmp = new Bitmap(32, 32))
        {
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var p = Round(new RectangleF(2, 6, 28, 24), 6)) g.FillPath(new SolidBrush(Color.FromArgb(150, 30, 30)), p);
                using (var p = Round(new RectangleF(2, 2, 28, 24), 6)) g.FillPath(new SolidBrush(Color.FromArgb(255, 84, 84)), p);
            }
            return Icon.FromHandle(bmp.GetHicon());
        }
    }

    // ================= Win32 =================
    delegate bool EnumProc(IntPtr h, IntPtr l);
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string name);
    [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr SetParent(IntPtr child, IntPtr parent);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int idx);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int idx, int v);
    [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);
    [DllImport("user32.dll")] static extern int MapWindowPoints(IntPtr from, IntPtr to, ref RECT rc, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool SystemParametersInfo(uint action, uint param, StringBuilder v, uint winIni);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point p);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);

    [STAThread]
    static void Main(string[] args)
    {
        bool created;
        using (new Mutex(true, "DesktopKeyboardClicker_SingleInstance", out created))
        {
            if (!created) return;
            Application.EnableVisualStyles();
            Application.Run(new ClickerForm(args.Length > 0 && args[0] == "--window"));
        }
    }
}

// A few winmm waveOut "voices" so rapid clicks overlap instead of cutting each other off (SoundPlayer can't).
class Audio : IDisposable
{
    public const int Rate = 44100;
    const int Voices = 8;
    readonly IntPtr[] dev = new IntPtr[Voices], hdr = new IntPtr[Voices];
    readonly int hdrSize = Marshal.SizeOf(typeof(WAVEHDR));
    int next;

    public Audio()
    {
        var fmt = new WAVEFORMATEX { wFormatTag = 1, nChannels = 1, nSamplesPerSec = Rate, nAvgBytesPerSec = Rate * 2, nBlockAlign = 2, wBitsPerSample = 16 };
        for (int i = 0; i < Voices; i++)
        {
            if (waveOutOpen(out dev[i], -1 /*WAVE_MAPPER*/, ref fmt, IntPtr.Zero, IntPtr.Zero, 0) != 0) dev[i] = IntPtr.Zero; // no audio device: stay silent
            hdr[i] = Marshal.AllocHGlobal(hdrSize);
            Marshal.StructureToPtr(new WAVEHDR(), hdr[i], false);
        }
    }

    public void Play(IntPtr data, int bytes)
    {
        int i = next; next = (next + 1) % Voices;
        if (dev[i] == IntPtr.Zero) return;
        Stop(i);
        Marshal.StructureToPtr(new WAVEHDR { lpData = data, dwBufferLength = (uint)bytes }, hdr[i], false);
        waveOutPrepareHeader(dev[i], hdr[i], hdrSize);
        waveOutWrite(dev[i], hdr[i], hdrSize);
    }

    void Stop(int i) { if (dev[i] != IntPtr.Zero) { waveOutReset(dev[i]); waveOutUnprepareHeader(dev[i], hdr[i], hdrSize); } }
    public void StopAll() { for (int i = 0; i < Voices; i++) Stop(i); }

    public void Dispose()
    {
        for (int i = 0; i < Voices; i++)
        {
            Stop(i);
            if (dev[i] != IntPtr.Zero) waveOutClose(dev[i]);
            Marshal.FreeHGlobal(hdr[i]);
        }
    }

    // 16-bit PCM WAV -> mono 44.1 kHz samples. Returns null for anything else.
    public static short[] ReadWav(string path)
    {
        byte[] b;
        try { b = File.ReadAllBytes(path); } catch (IOException) { return null; }
        if (b.Length < 12 || Encoding.ASCII.GetString(b, 0, 4) != "RIFF" || Encoding.ASCII.GetString(b, 8, 4) != "WAVE") return null;
        int ch = 0, rate = 0, bits = 0, pos = 12;
        while (pos + 8 <= b.Length)
        {
            string id = Encoding.ASCII.GetString(b, pos, 4);
            int len = BitConverter.ToInt32(b, pos + 4), d = pos + 8;
            if (len < 0) return null;
            if (id == "fmt " && d + 16 <= b.Length)
            {
                if (BitConverter.ToInt16(b, d) != 1) return null; // PCM only
                ch = BitConverter.ToInt16(b, d + 2); rate = BitConverter.ToInt32(b, d + 4); bits = BitConverter.ToInt16(b, d + 14);
            }
            else if (id == "data")
            {
                if (ch <= 0 || rate <= 0 || bits != 16) return null;
                int frames = Math.Min(len, b.Length - d) / (2 * ch);
                var mono = new float[frames];
                for (int f = 0; f < frames; f++)
                {
                    float sum = 0;
                    for (int c = 0; c < ch; c++) sum += BitConverter.ToInt16(b, d + (f * ch + c) * 2);
                    mono[f] = sum / ch;
                }
                var o = new short[(int)((long)frames * Rate / rate)];
                for (int i = 0; i < o.Length; i++)
                {
                    double src = (double)i * rate / Rate;
                    int j = (int)src; float t = (float)(src - j);
                    o[i] = (short)(j + 1 < frames ? mono[j] * (1 - t) + mono[j + 1] * t : mono[j]);
                }
                return o;
            }
            pos = d + len + (len & 1);
        }
        return null;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct WAVEFORMATEX { public ushort wFormatTag, nChannels; public uint nSamplesPerSec, nAvgBytesPerSec; public ushort nBlockAlign, wBitsPerSample, cbSize; }
    [StructLayout(LayoutKind.Sequential)]
    struct WAVEHDR { public IntPtr lpData; public uint dwBufferLength, dwBytesRecorded; public IntPtr dwUser; public uint dwFlags, dwLoops; public IntPtr lpNext, reserved; }

    [DllImport("winmm.dll")] static extern int waveOutOpen(out IntPtr h, int dev, ref WAVEFORMATEX fmt, IntPtr cb, IntPtr inst, int flags);
    [DllImport("winmm.dll")] static extern int waveOutPrepareHeader(IntPtr h, IntPtr hdr, int size);
    [DllImport("winmm.dll")] static extern int waveOutUnprepareHeader(IntPtr h, IntPtr hdr, int size);
    [DllImport("winmm.dll")] static extern int waveOutWrite(IntPtr h, IntPtr hdr, int size);
    [DllImport("winmm.dll")] static extern int waveOutReset(IntPtr h);
    [DllImport("winmm.dll")] static extern int waveOutClose(IntPtr h);
}

// Persisted user settings: %APPDATA%\DesktopKeyboardClicker\settings.txt, one key=value per line.
class Settings
{
    public static readonly string[] Themes = { "Rainbow", "Classic", "Midnight", "Candy", "Ocean" };
    public static readonly string[] Sizes = { "Tiny", "Small", "Medium", "Large", "Huge" };
    public static readonly string[] Shapes = { "Square", "Rounded", "Soft", "Circle" };
    public static readonly string[] Presses = { "Rainbow glow", "White flash", "Sink only", "Bounce" };
    public static readonly string[] Texts = { "White outline", "Black", "Key color", "Hidden" };
    public static readonly string[] Fonts = { "Segoe UI Black", "Arial Black", "Impact", "Comic Sans MS", "Consolas", "Georgia", "Courier New", "Segoe Print" };

    public string Sound = "Cherry MX Blue", Theme = "Rainbow", Size = "Medium", Shape = "Rounded",
                  Press = "Rainbow glow", Text = "White outline", Font = "Segoe UI Black";
    public int Volume = 75;
    public bool Hold = true;

    static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DesktopKeyboardClicker");
    static readonly string FilePath = Path.Combine(Dir, "settings.txt");

    public void Load()
    {
        string[] lines;
        try { lines = File.ReadAllLines(FilePath); } catch (IOException) { return; }
        foreach (string line in lines)
        {
            int eq = line.IndexOf('=');
            if (eq < 0) continue;
            string k = line.Substring(0, eq).Trim(), v = line.Substring(eq + 1).Trim();
            int n;
            if (k == "sound") Sound = v;
            else if (k == "volume" && int.TryParse(v, out n)) Volume = Math.Max(0, Math.Min(100, n));
            else if (k == "theme") Theme = Pick(Themes, v, Theme);
            else if (k == "size") Size = Pick(Sizes, v, Size);
            else if (k == "shape") Shape = Pick(Shapes, v, Shape);
            else if (k == "press") Press = Pick(Presses, v, Press);
            else if (k == "text") Text = Pick(Texts, v, Text);
            else if (k == "font") Font = v;
            else if (k == "hold") Hold = v != "false";
        }
    }

    static string Pick(string[] options, string v, string fallback) { return Array.IndexOf(options, v) >= 0 ? v : fallback; }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllLines(FilePath, new[] {
                "sound=" + Sound, "volume=" + Volume, "theme=" + Theme, "size=" + Size, "shape=" + Shape,
                "press=" + Press, "hold=" + (Hold ? "true" : "false"), "text=" + Text, "font=" + Font });
        }
        catch (IOException) { } // settings are a convenience; never crash the wallpaper over them
        catch (UnauthorizedAccessException) { }
    }
}

// Settings window. Every change is applied to the wallpaper immediately; changed(true) means sound settings changed.
class SettingsForm : Form
{
    readonly TableLayoutPanel grid = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill };

    public SettingsForm(Settings s, Icon icon, Action<bool> changed)
    {
        Text = "Keyboard Clicker Settings";
        Icon = icon;
        Font = new Font("Segoe UI", 10f);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false; MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(12);

        var packs = new List<string> { "Off", "Synth" };
        if (Directory.Exists(ClickerForm.SoundsDir))
            foreach (string d in Directory.GetDirectories(ClickerForm.SoundsDir))
                if (Directory.GetFiles(d, "*.wav").Length > 0) packs.Add(Path.GetFileName(d));
        var fonts = new List<string>();
        foreach (string f in Settings.Fonts)
            try { new FontFamily(f).Dispose(); fonts.Add(f); } catch (ArgumentException) { } // list installed fonts only

        Combo("Sound", packs.ToArray(), s.Sound, v => { s.Sound = v; changed(true); });
        var vol = new TrackBar { Minimum = 0, Maximum = 100, TickFrequency = 10, LargeChange = 10, Value = s.Volume, Width = Font.Height * 14 };
        vol.MouseUp += (o, e) => { s.Volume = vol.Value; changed(true); }; // apply on release, not on every drag step
        vol.KeyUp += (o, e) => { s.Volume = vol.Value; changed(true); };
        Row("Volume", vol);
        Combo("Theme", Settings.Themes, s.Theme, v => { s.Theme = v; changed(false); });
        Combo("Key size", Settings.Sizes, s.Size, v => { s.Size = v; changed(false); });
        Combo("Key shape", Settings.Shapes, s.Shape, v => { s.Shape = v; changed(false); });
        Combo("Press effect", Settings.Presses, s.Press, v => { s.Press = v; changed(false); });
        var hold = new CheckBox { Text = "Keep key pressed while the mouse is on it", Checked = s.Hold, AutoSize = true };
        hold.CheckedChanged += (o, e) => { s.Hold = hold.Checked; changed(false); };
        Row("", hold);
        Combo("Font", fonts.ToArray(), s.Font, v => { s.Font = v; changed(false); });
        Combo("Text", Settings.Texts, s.Text, v => { s.Text = v; changed(false); });

        var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 10, 0, 0) };
        var folder = new Button { Text = "Open sounds folder", AutoSize = true };
        folder.Click += (o, e) => { Directory.CreateDirectory(ClickerForm.SoundsDir); Process.Start("explorer.exe", "\"" + ClickerForm.SoundsDir + "\""); };
        var close = new Button { Text = "Close", AutoSize = true };
        close.Click += (o, e) => Close();
        buttons.Controls.Add(folder); buttons.Controls.Add(close);
        grid.Controls.Add(buttons);
        grid.SetColumnSpan(buttons, 2);
        CancelButton = close;
        Controls.Add(grid);
    }

    void Combo(string label, string[] items, string current, Action<string> set)
    {
        var cb = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = Font.Height * 14 };
        cb.Items.AddRange(items);
        if (Array.IndexOf(items, current) < 0) cb.Items.Add(current); // e.g. a pack folder that was removed
        cb.SelectedItem = current;
        cb.SelectedIndexChanged += (o, e) => set((string)cb.SelectedItem);
        Row(label, cb);
    }

    void Row(string label, Control c)
    {
        grid.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 12, 6) });
        c.Anchor = AnchorStyles.Left;
        grid.Controls.Add(c);
    }
}
