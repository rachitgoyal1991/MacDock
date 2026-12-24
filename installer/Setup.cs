// MacDock single-file installer: one exe, per-user (no admin), payload embedded as a zip resource.
// UI: macOS Installer look (step sidebar, centered app icon, Go Back / Continue, Inter font, light/dark, subtle motion).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("MacDock Setup")]
[assembly: AssemblyDescription("Installer for MacDock (open source, per-user, no admin)")]
[assembly: AssemblyCompany("GadgetCue")]
[assembly: AssemblyProduct("MacDock")]
[assembly: AssemblyCopyright("Copyright (c) GadgetCue and MacDock contributors")]
[assembly: AssemblyVersion("3.5.3.0")]
[assembly: AssemblyFileVersion("3.5.3.0")]

// ---------- theme, fonts, drawing helpers ----------
static class T
{
    public static bool Dark; public static float Scale = 1f;
    public static Color Side, Content, Text, Sub, Line, Accent, AccentDown, Btn, BtnHover, BtnLine, Green, Red;
    public static Bitmap Logo;
    static FontFamily reg, semi; static PrivateFontCollection pfc;
    static Dictionary<string, Font> cache = new Dictionary<string, Font>();
    static Color C(int rgb) { return Color.FromArgb(255, (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255); }
    public static byte[] Read(string name)
    {
        using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip"))
        using (var z = new ZipArchive(s))
        {
            var e = z.GetEntry(name); if (e == null) return null;
            using (var es = e.Open()) using (var ms = new MemoryStream()) { es.CopyTo(ms); return ms.ToArray(); }
        }
    }
    static void AddFont(string name)
    {
        byte[] b = Read(name); if (b == null) return;
        IntPtr p = Marshal.AllocCoTaskMem(b.Length); Marshal.Copy(b, 0, p, b.Length); pfc.AddMemoryFont(p, b.Length);
    }
    public static void Init(bool dark)
    {
        Dark = dark;
        if (dark) { Side = C(0x262628); Content = C(0x1E1E20); Text = C(0xF2F2F4); Sub = C(0x9C9CA2); Line = C(0x3A3A3E); Accent = C(0x0A84FF); AccentDown = C(0x0A6FD6); Btn = C(0x48484C); BtnHover = C(0x56565B); BtnLine = C(0x48484C); }
        else { Side = C(0xE9E9ED); Content = C(0xFFFFFF); Text = C(0x1D1D1F); Sub = C(0x86868B); Line = C(0xDCDCE0); Accent = C(0x007AFF); AccentDown = C(0x0062CC); Btn = C(0xFFFFFF); BtnHover = C(0xF2F2F5); BtnLine = C(0xD0D0D5); }
        Green = C(0x30D158); Red = C(0xFF453A);
        try
        {
            pfc = new PrivateFontCollection(); AddFont("bin/fonts/Inter-Regular.ttf"); AddFont("bin/fonts/Inter-SemiBold.ttf");
            foreach (FontFamily f in pfc.Families)
            {
                if (f.Name.IndexOf("Semi", StringComparison.OrdinalIgnoreCase) >= 0) semi = f; else if (reg == null) reg = f;
            }
        }
        catch { }
        if (reg == null) reg = SystemFonts.MessageBoxFont.FontFamily;
        if (semi == null) semi = reg;
        try { byte[] ico = Read("bin/macdock.ico"); if (ico != null) Logo = LargestImage(ico); } catch { }
        if (Logo == null) Logo = Icon.ExtractAssociatedIcon(Application.ExecutablePath).ToBitmap(); // the embedded logo
    }
    // Largest image of an .ico. Its PNG entries are decoded directly: Icon.ToBitmap() fails on them.
    static Bitmap LargestImage(byte[] ico)
    {
        int best = -1, size = 0, n = BitConverter.ToUInt16(ico, 4);
        for (int i = 0; i < n; i++)
        {
            int o = 6 + i * 16, w = ico[o] == 0 ? 256 : ico[o];
            if (w > size) { size = w; best = o; }
        }
        int len = BitConverter.ToInt32(ico, best + 8), off = BitConverter.ToInt32(ico, best + 12);
        if (ico[off] == 0x89 && ico[off + 1] == 'P') return new Bitmap(new MemoryStream(ico, off, len)); // stream lives as long as the bitmap
        return new Icon(new MemoryStream(ico), size, size).ToBitmap();
    }
    public static Font F(float px, bool bold)
    {
        string k = px + (bold ? "b" : "r"); Font f;
        if (cache.TryGetValue(k, out f)) return f;
        FontFamily fam = bold ? semi : reg; FontStyle st = FontStyle.Regular;
        if (bold && semi == reg && reg.IsStyleAvailable(FontStyle.Bold)) st = FontStyle.Bold;
        f = new Font(fam, px, st, GraphicsUnit.Pixel); cache[k] = f; return f;
    }
    public static GraphicsPath RR(RectangleF r, float rad)
    {
        var p = new GraphicsPath(); float d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure(); return p;
    }
    public static void Fill(Graphics g, RectangleF r, float rad, Color c) { using (var p = RR(r, rad)) using (var b = new SolidBrush(c)) g.FillPath(b, p); }
    public static void Stroke(Graphics g, RectangleF r, float rad, Color c, float w) { using (var p = RR(r, rad)) using (var pen = new Pen(c, w)) g.DrawPath(pen, p); }
    static StringFormat Fmt(StringAlignment h, StringAlignment v, bool wrap)
    {
        var sf = new StringFormat(StringFormat.GenericTypographic); sf.Alignment = h; sf.LineAlignment = v; sf.Trimming = StringTrimming.None;
        if (!wrap) sf.FormatFlags |= StringFormatFlags.NoWrap; return sf;
    }
    public static void Txt(Graphics g, string s, Font f, Color c, RectangleF r, StringAlignment h, StringAlignment v)
    {
        using (var b = new SolidBrush(c)) using (var sf = Fmt(h, v, false)) g.DrawString(s, f, b, r, sf);
    }
    // Wrapped paragraph; returns the y below it.
    public static float Para(Graphics g, string s, Font f, Color c, float x, float y, float w, float gap)
    {
        using (var b = new SolidBrush(c)) using (var sf = Fmt(StringAlignment.Near, StringAlignment.Near, true))
        {
            float h = g.MeasureString(s, f, new SizeF(w, 5000), sf).Height;
            g.DrawString(s, f, b, new RectangleF(x, y, w, h + 4), sf); return y + h + gap;
        }
    }
    public static float Measure(Graphics g, string s, Font f, float w)
    {
        using (var sf = Fmt(StringAlignment.Near, StringAlignment.Near, true)) return g.MeasureString(s, f, new SizeF(w, 100000), sf).Height;
    }
    public static Color Mix(Color a, Color b, float t) { return Color.FromArgb(255, (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t)); }
    public static float Ease(float t) { t = Math.Max(0, Math.Min(1, t)); return 1 - (float)Math.Pow(1 - t, 3); }
    public static void Quality(Graphics g) { g.SmoothingMode = SmoothingMode.AntiAlias; g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality; g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit; }
    // App icon with a soft shadow, like the big icon of the macOS Installer.
    public static void DrawLogo(Graphics g, float x, float y, float s)
    {
        for (int i = 6; i >= 1; i--)
            using (var b = new SolidBrush(Color.FromArgb(Dark ? 14 : 9, 0, 0, 0)))
                g.FillEllipse(b, x + s * 0.1f - i, y + s * 0.88f - i * 0.4f, s * 0.8f + i * 2, s * 0.12f + i * 0.8f);
        g.DrawImage(Logo, new RectangleF(x, y, s, s));
    }
    public static void DwmDark(IntPtr h) { int v = Dark ? 1 : 0; try { DwmSetWindowAttribute(h, 20, ref v, 4); DwmSetWindowAttribute(h, 19, ref v, 4); } catch { } }
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int s);
    public static bool SystemDark()
    {
        try { using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize")) { object o = k == null ? null : k.GetValue("AppsUseLightTheme"); return o is int && (int)o == 0; } } catch { return false; }
    }
}

// ---------- macOS-style alert (modal) ----------
class MacAlert : Form
{
    string title, msg; string[] btns; int def, cancel, hot = -1, pressed = -1, result = -1; float sc; float lw = 440, lh; RectangleF[] rects; System.Windows.Forms.Timer tm = new System.Windows.Forms.Timer();
    public static int Ask(IWin32Window owner, string title, string msg, string[] buttons, int defIdx, int cancelIdx)
    {
        using (var a = new MacAlert(title, msg, buttons, defIdx, cancelIdx)) { a.ShowDialog(owner); return a.result; }
    }
    MacAlert(string t, string m, string[] b, int d, int c)
    {
        title = t; msg = m; btns = b; def = d; cancel = c; sc = T.Scale;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false; StartPosition = FormStartPosition.CenterParent;
        Text = "MacDock Setup"; AutoScaleMode = AutoScaleMode.None; KeyPreview = true; Opacity = 0;
        using (var bm = new Bitmap(1, 1)) using (Graphics g = Graphics.FromImage(bm)) lh = Math.Max(150, 56 + T.Measure(g, m, T.F(13, false), lw - 124) + 24 + 30 + 22 + 4);
        ClientSize = new Size((int)(lw * sc), (int)(lh * sc));
        BackColor = T.Content; try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
        tm.Interval = 15; tm.Tick += delegate { if (Opacity < 1) Opacity = Math.Min(1, Opacity + 0.2); else tm.Stop(); }; tm.Start();
    }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); T.DwmDark(Handle); }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; T.Quality(g); g.Clear(T.Content); g.ScaleTransform(sc, sc);
        T.DrawLogo(g, 24, 22, 64);
        T.Txt(g, title, T.F(13, true), T.Text, new RectangleF(104, 24, lw - 128, 20), StringAlignment.Near, StringAlignment.Near);
        T.Para(g, msg, T.F(12, false), T.Text, 104, 46, lw - 128, 0);
        rects = new RectangleF[btns.Length]; float x = lw - 20;
        for (int i = btns.Length - 1; i >= 0; i--)
        {
            float w = Math.Max(76, g.MeasureString(btns[i], T.F(13, false)).Width + 28); x -= w; rects[i] = new RectangleF(x, lh - 48, w, 28); x -= 10;
            bool prim = i == def;
            Color fill = prim ? T.Mix(T.Accent, T.AccentDown, i == pressed ? 1 : 0) : T.Mix(T.Btn, T.BtnHover, i == hot ? 1 : 0);
            T.Fill(g, rects[i], 7, fill); if (!prim) T.Stroke(g, rects[i], 7, T.BtnLine, 1);
            T.Txt(g, btns[i], T.F(13, false), prim ? Color.White : T.Text, rects[i], StringAlignment.Center, StringAlignment.Center);
        }
    }
    int Hit(MouseEventArgs e) { if (rects == null) return -1; for (int i = 0; i < rects.Length; i++) if (rects[i].Contains(e.X / sc, e.Y / sc)) return i; return -1; }
    protected override void OnMouseMove(MouseEventArgs e) { int h = Hit(e); if (h != hot) { hot = h; Cursor = h >= 0 ? Cursors.Hand : Cursors.Default; Invalidate(); } }
    protected override void OnMouseDown(MouseEventArgs e) { pressed = Hit(e); Invalidate(); }
    protected override void OnMouseUp(MouseEventArgs e) { int h = Hit(e); if (h >= 0 && h == pressed) { result = h; Close(); } pressed = -1; Invalidate(); }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Enter) { result = def; Close(); } else if (e.KeyCode == Keys.Escape) { result = cancel; Close(); }
    }
}

// ---------- the wizard ----------
class Wizard : Form
{
    const float W = 760, H = 520, SideW = 196, FootY = 456;
    static readonly string[] Steps = { "Introduction", "License", "Destination Select", "Installation Type", "Installation", "Summary" };
    const string License =
        "MacDock Software License Agreement\n\n" +
        "MacDock is free, open-source software published by GadgetCue and the MacDock contributors. By installing or using it you agree to the terms below.\n\n" +
        "1. Use. You may install and use MacDock on any number of your own computers, free of charge. MacDock installs for your user account only and does not need administrator rights.\n\n" +
        "2. Source code. The source code is published at github.com/gadgetcue/MacDock. You may study, modify and share it as that repository allows.\n\n" +
        "3. Third-party material. The Inter font is used under the SIL Open Font License 1.1. App icons belong to their respective authors. Wallpaper photographs are downloaded only when you ask for them and are credited in photos\\CREDITS.txt.\n\n" +
        "4. Your data. MacDock keeps your settings on your computer. It does not collect personal data, and network features are off unless you turn them on in Settings.\n\n" +
        "5. No warranty. MacDock is provided \"as is\", without warranty of any kind, express or implied, including merchantability, fitness for a particular purpose and non-infringement. In no event shall the authors be liable for any claim, damages or other liability arising from the software or its use.\n\n" +
        "6. Removal. You can remove MacDock at any time from Settings > Apps > Installed apps. Your pins and settings are kept so that a later install picks up where you left off.";
    public int Result = 1;
    readonly bool fake; readonly string dest; readonly float sc; int step, shownStep; float trans = 1f, curY; Bitmap pageBmp;
    float hC, hB, chkAnim, doneAnim, licScroll, licMax, thumbA, progShown; int hover; int pressedBtn;
    volatile float progTarget; volatile string status = "Preparing installation…"; volatile bool done, failed; volatile string failMsg;
    bool installing, autoStart, closingOk; long doneAt; int needMb;
    System.Windows.Forms.Timer tm = new System.Windows.Forms.Timer();
    RectangleF rCont = new RectangleF(W - 128, FootY + 12, 100, 30), rBack = new RectangleF(W - 128 - 94, FootY + 12, 84, 30), rLic = new RectangleF(SideW + 40, 84, W - SideW - 80, 330), rChk = new RectangleF(SideW + 40, 330, 300, 22);

    public Wizard(string dest, bool fake, int startStep)
    {
        this.dest = dest; this.fake = fake; sc = T.Scale; step = shownStep = startStep; curY = startStep;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; StartPosition = FormStartPosition.CenterScreen; AutoScaleMode = AutoScaleMode.None;
        Text = "Install MacDock"; ClientSize = new Size((int)(W * sc), (int)(H * sc)); BackColor = T.Content; KeyPreview = true;
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
        try { using (var k = Registry.CurrentUser.OpenSubKey(@"Software\MacDock")) { object o = k == null ? null : k.GetValue("AutostartChoice"); autoStart = o is int && (int)o == 1; } } catch { }
        chkAnim = autoStart ? 1 : 0;
        try { using (var z = new ZipArchive(Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip"))) { long n = 0; foreach (var e in z.Entries) n += e.Length; needMb = (int)(n / 1048576) + 4; } } catch { needMb = 120; }
        if (startStep == 5) doneAnim = 0;
        tm.Interval = 15; tm.Tick += Tick; tm.Start();
        FormClosing += OnClosing;
    }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); T.DwmDark(Handle); }
    void OnClosing(object s, FormClosingEventArgs e)
    {
        if (closingOk || e.CloseReason != CloseReason.UserClosing) return;
        if (installing) { e.Cancel = true; return; }
        if (step < 5 && MacAlert.Ask(this, "Quit the installation?", "Are you sure you want to quit the installation of MacDock?", new[] { "Cancel", "Quit" }, 1, 0) != 1) e.Cancel = true;
    }

    // ----- state machine -----
    void GoTo(int s)
    {
        if (s == step) return;
        pageBmp = null; shownStep = s; step = s; trans = 0f; Invalidate();
    }
    bool BackVisible { get { return step >= 1 && step <= 3; } }
    string ContText { get { return step == 3 ? "Install" : step == 5 ? "Close" : "Continue"; } }
    bool ContEnabled { get { return step != 4; } }
    void DoContinue()
    {
        if (!ContEnabled) return;
        switch (step)
        {
            case 0: GoTo(1); break;
            case 1:
                int r = MacAlert.Ask(this, "Software License Agreement",
                    "To continue installing the software you must agree to the terms of the software license agreement.\n\nClick Agree to continue or click Disagree to cancel the installation and quit the Installer.",
                    new[] { "Disagree", "Read License", "Agree" }, 2, 1);
                if (r == 2) GoTo(2); else if (r == 0) Close(); break;
            case 2: GoTo(3); break;
            case 3: StartInstall(); break;
            case 5: closingOk = true; Close(); break;
        }
    }
    void StartInstall()
    {
        installing = true; progShown = 0; progTarget = 0; GoTo(4);
        bool auto = autoStart;
        var th = new Thread(delegate ()
        {
            string err;
            if (fake) { err = null; for (int i = 1; i <= 60; i++) { progTarget = i / 60f; status = i < 10 ? "Preparing installation…" : i < 50 ? "Writing files…" : "Running install scripts…"; Thread.Sleep(50); } }
            else err = Setup.Install(auto, false, delegate (float p, string s) { progTarget = p; status = s; });
            if (err != null) { failed = true; failMsg = err; Result = 2; } else Result = 0;
            progTarget = 1; done = true;
        });
        th.IsBackground = true; th.Start();
    }

    void Tick(object s, EventArgs e)
    {
        bool dirty = false;
        if (trans < 1f) { trans = Math.Min(1f, trans + 0.075f); dirty = true; }
        float ty = step; if (Math.Abs(curY - ty) > 0.002f) { curY += (ty - curY) * 0.22f; dirty = true; }
        float ht = hover == 1 ? 1 : 0, hb = hover == 2 ? 1 : 0;
        if (Math.Abs(hC - ht) > 0.01f) { hC += (ht - hC) * 0.35f; dirty = true; }
        if (Math.Abs(hB - hb) > 0.01f) { hB += (hb - hB) * 0.35f; dirty = true; }
        float ct = autoStart ? 1 : 0; if (Math.Abs(chkAnim - ct) > 0.01f) { chkAnim += (ct - chkAnim) * 0.4f; dirty = true; }
        if (thumbA > 0) { thumbA = Math.Max(0, thumbA - 0.012f); dirty = true; }
        if (step == 4) { progShown += (progTarget - progShown) * 0.1f; if (progTarget - progShown < 0.002f && progTarget >= 1f) progShown = 1; dirty = true; if (done && progShown >= 1f) { if (doneAt == 0) doneAt = Environment.TickCount; else if (Environment.TickCount - doneAt > 500) { installing = false; doneAt = 0; GoTo(5); } } }
        if (step == 5 && doneAnim < 1f) { doneAnim = Math.Min(1f, doneAnim + 0.045f); dirty = true; }
        if (dirty) Invalidate();
    }

    // ----- painting -----
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; T.Quality(g); g.ScaleTransform(sc, sc);
        using (var b = new SolidBrush(T.Content)) g.FillRectangle(b, 0, 0, W, H);
        using (var b = new SolidBrush(T.Side)) g.FillRectangle(b, 0, 0, SideW, H);
        using (var p = new Pen(T.Line)) g.DrawLine(p, SideW, 0, SideW, H);
        DrawSide(g);
        float t = T.Ease(trans);
        if (trans >= 1f) DrawPage(g, step);
        else
        {
            int pw = (int)((W - SideW) * sc) + 1, ph = (int)(FootY * sc);
            if (pageBmp == null)
            {
                pageBmp = new Bitmap(pw, ph, PixelFormat.Format32bppPArgb);
                using (Graphics g2 = Graphics.FromImage(pageBmp)) { T.Quality(g2); g2.Clear(T.Content); g2.ScaleTransform(sc, sc); g2.TranslateTransform(-SideW, 0); DrawPage(g2, step); }
            }
            var cm = new ColorMatrix(); cm.Matrix33 = t; using (var ia = new ImageAttributes())
            {
                ia.SetColorMatrix(cm); var st = g.Save(); g.ResetTransform();
                g.DrawImage(pageBmp, new Rectangle((int)(SideW * sc + (1 - t) * 16 * sc), 0, pw, ph), 0, 0, pw, ph, GraphicsUnit.Pixel, ia); g.Restore(st);
            }
        }
        // footer
        if (BackVisible) Button(g, rBack, "Go Back", false, hB, true);
        Button(g, rCont, ContText, true, hC, ContEnabled);
    }
    void DrawSide(Graphics g)
    {
        T.DrawLogo(g, (SideW - 80) / 2f, 30, 80);
        for (int i = 0; i < Steps.Length; i++)
        {
            float cy = 150 + i * 32, x = 30; bool cur = i == step, past = i < step;
            float near = Math.Max(0, 1 - Math.Abs(curY - i)); // glides with the step change
            Color dot = T.Mix(past ? T.Sub : T.Line, T.Text, near);
            float r = 4 + near * 1.2f;
            if (i > step && near < 0.5f) { using (var p = new Pen(T.Sub, 1.2f)) g.DrawEllipse(p, x - 3.5f, cy - 3.5f, 7, 7); }
            else using (var b = new SolidBrush(dot)) g.FillEllipse(b, x - r, cy - r, r * 2, r * 2);
            T.Txt(g, Steps[i], T.F(13, cur), cur ? T.Text : T.Sub, new RectangleF(x + 16, cy - 10, SideW - x - 20, 20), StringAlignment.Near, StringAlignment.Center);
        }
    }
    string Title()
    {
        switch (step)
        {
            case 0: return "Welcome to the MacDock Installer";
            case 1: return "Software License Agreement";
            case 2: return "Select a Destination";
            case 3: return "Standard Install on “" + DiskName() + "”";
            case 4: return failed ? "The installation failed." : "Installing MacDock";
            default: return failed ? "The installation failed." : "The installation was successful.";
        }
    }
    string DiskName() { string r = Path.GetPathRoot(dest); return "Local Disk (" + (string.IsNullOrEmpty(r) ? "C:" : r.Substring(0, 2)) + ")"; }
    void DrawPage(Graphics g, int s)
    {
        float x = SideW + 40, w = W - SideW - 80, y;
        Font body = T.F(13, false);
        T.Txt(g, Title(), T.F(22, true), T.Text, new RectangleF(x, 30, w, 32), StringAlignment.Near, StringAlignment.Center);
        switch (s)
        {
            case 0:
                y = T.Para(g, "You will be guided through the steps necessary to install MacDock, a macOS-style dock, menu bar and Dynamic Island for Windows 11.", body, T.Text, x, 90, w, 14);
                string[] pts = { "A dock with magnification, genie minimize, stacks and a Trash", "Menu bar, Control Center, Notification Center and Dynamic Island", "Launchpad, Mission Control, Spotlight and Stage Manager", "Quick Look, Notes, Calculator, Reminders and Calendar apps" };
                foreach (string p in pts)
                {
                    using (var b = new SolidBrush(T.Sub)) g.FillEllipse(b, x + 2, y + 7, 4.5f, 4.5f);
                    y = T.Para(g, p, body, T.Text, x + 18, y, w - 18, 6);
                }
                T.Para(g, "MacDock installs for your user account only. No administrator password is needed. Click Continue to begin.", body, T.Sub, x, y + 10, w, 0);
                break;
            case 1:
                DrawLicense(g); break;
            case 2:
                y = T.Para(g, "Select the disk where you would like to install the MacDock software.", body, T.Text, x, 90, w, 0);
                var tile = new RectangleF(x + w / 2 - 80, 140, 160, 128);
                T.Fill(g, tile, 10, Color.FromArgb(T.Dark ? 60 : 34, T.Accent)); T.Stroke(g, tile, 10, Color.FromArgb(150, T.Accent), 1.5f);
                var disk = new RectangleF(tile.X + 40, tile.Y + 16, 80, 54);
                using (var br = new LinearGradientBrush(disk, T.Dark ? Color.FromArgb(150, 150, 156) : Color.FromArgb(214, 214, 220), T.Dark ? Color.FromArgb(96, 96, 102) : Color.FromArgb(170, 170, 178), 90f))
                using (var pp = T.RR(disk, 9)) g.FillPath(br, pp);
                T.Fill(g, new RectangleF(disk.X + 8, disk.Bottom - 14, 38, 3), 1.5f, Color.FromArgb(120, 0, 0, 0)); using (var b = new SolidBrush(T.Green)) g.FillEllipse(b, disk.Right - 16, disk.Bottom - 15, 6, 6);
                T.Txt(g, DiskName(), T.F(13, true), T.Text, new RectangleF(tile.X, tile.Y + 78, tile.Width, 20), StringAlignment.Center, StringAlignment.Center);
                T.Txt(g, "Install for me only", T.F(12, false), T.Sub, new RectangleF(tile.X, tile.Y + 98, tile.Width, 18), StringAlignment.Center, StringAlignment.Center);
                y = T.Para(g, "Installing this software requires about " + needMb + " MB of space.", body, T.Text, x, 296, w, 10);
                y = T.Para(g, "You have chosen to install this software for your user account only. It will be installed in:", body, T.Text, x, y, w, 6);
                T.Para(g, dest, body, T.Sub, x, y, w, 0);
                break;
            case 3:
                y = T.Para(g, "This will take about " + needMb + " MB of space on your computer.", body, T.Text, x, 90, w, 10);
                y = T.Para(g, "Click Install to perform a standard installation of this software for your user account on the disk “" + DiskName() + "”.", body, T.Text, x, y, w, 18);
                T.Txt(g, "Install location", T.F(12, true), T.Sub, new RectangleF(x, y, w, 18), StringAlignment.Near, StringAlignment.Center);
                var fr = new RectangleF(x, y + 22, w, 30); T.Fill(g, fr, 7, T.Dark ? Color.FromArgb(44, 44, 48) : Color.FromArgb(243, 243, 246));
                T.Txt(g, "  " + dest, T.F(12, false), T.Text, fr, StringAlignment.Near, StringAlignment.Center);
                float oy = y + 70; T.Txt(g, "Options", T.F(12, true), T.Sub, new RectangleF(x, oy, w, 18), StringAlignment.Near, StringAlignment.Center);
                rChk = new RectangleF(x, oy + 26, 340, 22); DrawCheck(g, rChk, "Start MacDock when I sign in");
                T.Para(g, "You can change this later in MacDock Settings.", T.F(12, false), T.Sub, x + 26, oy + 50, w - 26, 0);
                break;
            case 4:
                float by = 170;
                T.Txt(g, failed ? "Installation failed" : status, body, T.Text, new RectangleF(x, by - 30, w - 60, 20), StringAlignment.Near, StringAlignment.Center);
                var track = new RectangleF(x, by, w, 8); T.Fill(g, track, 4, T.Dark ? Color.FromArgb(64, 64, 68) : Color.FromArgb(226, 226, 230));
                float fw = Math.Max(8, w * Math.Min(1f, progShown));
                var fill = new RectangleF(x, by, fw, 8);
                using (var pp = T.RR(fill, 4))
                {
                    using (var b = new SolidBrush(T.Accent)) g.FillPath(b, pp);
                    var oc = g.Clip; g.SetClip(pp, CombineMode.Intersect); float ph = (Environment.TickCount % 1400) / 1400f; float sx = x - 80 + (fw + 160) * ph;
                    using (var lg = new LinearGradientBrush(new RectangleF(sx, by, 80, 8), Color.FromArgb(0, 255, 255, 255), Color.FromArgb(90, 255, 255, 255), LinearGradientMode.Horizontal)) { lg.SetBlendTriangularShape(0.5f); g.FillRectangle(lg, sx, by, 80, 8); }
                    g.Clip = oc;
                }
                T.Txt(g, (int)(Math.Min(1f, progShown) * 100) + "%", T.F(12, false), T.Sub, new RectangleF(x + w - 60, by - 30, 60, 20), StringAlignment.Far, StringAlignment.Center);
                T.Para(g, "Please wait while MacDock is installed. Your settings and pins are not changed.", T.F(12, false), T.Sub, x, by + 30, w, 0);
                break;
            case 5:
                float cx = x + w / 2, cyy = 150, k = T.Ease(doneAnim); float rr = 42 * (0.6f + 0.4f * Math.Min(1.15f, k * 1.12f));
                using (var b = new SolidBrush(Color.FromArgb((int)(255 * k), failed ? T.Red : T.Green))) g.FillEllipse(b, cx - rr, cyy - rr, rr * 2, rr * 2);
                using (var pen = new Pen(Color.FromArgb((int)(255 * k), Color.White), 5f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                {
                    float q = Math.Max(0, Math.Min(1, (doneAnim - 0.25f) / 0.6f)); q = T.Ease(q);
                    if (failed) { g.DrawLine(pen, cx - 14, cyy - 14, cx + 14, cyy + 14); g.DrawLine(pen, cx + 14, cyy - 14, cx - 14, cyy + 14); }
                    else if (q > 0)
                    {
                        PointF a = new PointF(cx - 17, cyy + 1), m = new PointF(cx - 5, cyy + 13), z = new PointF(cx + 18, cyy - 12);
                        float l1 = 17f, l2 = 34f, d = q * (l1 + l2);
                        if (d <= l1) g.DrawLine(pen, a, new PointF(a.X + (m.X - a.X) * d / l1, a.Y + (m.Y - a.Y) * d / l1));
                        else { float u = (d - l1) / l2; g.DrawLine(pen, a, m); g.DrawLine(pen, m, new PointF(m.X + (z.X - m.X) * u, m.Y + (z.Y - m.Y) * u)); }
                    }
                }
                string msg = failed ? failMsg : "MacDock is installed and running.\n" + (autoStart ? "It starts when you sign in. You can change this in MacDock Settings." : "Open MacDock Settings to change how it starts.");
                using (var b = new SolidBrush(T.Text)) using (var sf = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center })
                    g.DrawString(msg, body, b, new RectangleF(x, 224, w, 120), sf);
                break;
        }
    }
    void DrawCheck(Graphics g, RectangleF r, string label)
    {
        var box = new RectangleF(r.X, r.Y + 2, 18, 18);
        T.Fill(g, box, 5, T.Mix(T.Dark ? Color.FromArgb(70, 70, 74) : Color.White, T.Accent, chkAnim));
        if (chkAnim < 0.95f) T.Stroke(g, box, 5, Color.FromArgb((int)(255 * (1 - chkAnim)), T.Dark ? Color.FromArgb(96, 96, 100) : Color.FromArgb(190, 190, 196)), 1f);
        if (chkAnim > 0.05f)
            using (var pen = new Pen(Color.FromArgb((int)(255 * Math.Min(1, chkAnim)), Color.White), 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            { g.DrawLine(pen, box.X + 4.5f, box.Y + 9.5f, box.X + 7.8f, box.Y + 13); g.DrawLine(pen, box.X + 7.8f, box.Y + 13, box.X + 13.5f, box.Y + 5.5f); }
        T.Txt(g, label, T.F(13, false), T.Text, new RectangleF(r.X + 28, r.Y, r.Width - 28, 22), StringAlignment.Near, StringAlignment.Center);
    }
    void DrawLicense(Graphics g)
    {
        T.Stroke(g, rLic, 7, T.Line, 1);
        Font f = T.F(12, false); float tw = rLic.Width - 34; float th = T.Measure(g, License, f, tw);
        licMax = Math.Max(0, th - (rLic.Height - 24)); licScroll = Math.Max(0, Math.Min(licMax, licScroll));
        var st = g.Save(); g.SetClip(new RectangleF(rLic.X + 1, rLic.Y + 1, rLic.Width - 2, rLic.Height - 2));
        T.Para(g, License, f, T.Text, rLic.X + 14, rLic.Y + 12 - licScroll, tw, 0); g.Restore(st);
        if (licMax > 0)
        {
            float trk = rLic.Height - 16, tH = Math.Max(30, trk * (rLic.Height - 24) / th), ty = rLic.Y + 8 + (trk - tH) * (licScroll / licMax);
            T.Fill(g, new RectangleF(rLic.Right - 9, ty, 5, tH), 2.5f, Color.FromArgb((int)(150 * Math.Min(1, thumbA * 2 + 0.25f)), T.Dark ? Color.White : Color.Black));
        }
    }
    void Button(Graphics g, RectangleF r, string text, bool primary, float hover, bool enabled)
    {
        Color fill; Color tc;
        if (primary) { fill = enabled ? T.Mix(T.Accent, T.AccentDown, hover * 0.6f + (pressedBtn == 1 ? 0.4f : 0)) : (T.Dark ? Color.FromArgb(58, 58, 62) : Color.FromArgb(226, 226, 230)); tc = enabled ? Color.White : T.Sub; }
        else { fill = T.Mix(T.Btn, T.BtnHover, hover); tc = T.Text; }
        T.Fill(g, r, 7, fill); if (!primary) T.Stroke(g, r, 7, T.BtnLine, 1);
        T.Txt(g, text, T.F(13, false), tc, r, StringAlignment.Center, StringAlignment.Center);
    }

    // ----- input -----
    int Hit(float x, float y)
    {
        if (ContEnabled && rCont.Contains(x, y)) return 1;
        if (BackVisible && rBack.Contains(x, y)) return 2;
        if (step == 3 && rChk.Contains(x, y)) return 3;
        return 0;
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        int h = Hit(e.X / sc, e.Y / sc); Cursor = h > 0 ? Cursors.Hand : Cursors.Default; if (h != hover) { hover = h; }
    }
    protected override void OnMouseLeave(EventArgs e) { hover = 0; }
    protected override void OnMouseDown(MouseEventArgs e) { pressedBtn = Hit(e.X / sc, e.Y / sc); Invalidate(); }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        int h = Hit(e.X / sc, e.Y / sc), p = pressedBtn; pressedBtn = 0; Invalidate();
        if (h == 0 || h != p) return;
        if (h == 1) DoContinue(); else if (h == 2) GoTo(step - 1); else if (h == 3) autoStart = !autoStart;
    }
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (step == 1) { licScroll = Math.Max(0, Math.Min(licMax, licScroll - e.Delta * 0.5f)); thumbA = 1; Invalidate(); }
    }
    protected override bool ProcessCmdKey(ref Message m, Keys k)
    {
        if (k == Keys.Enter) { DoContinue(); return true; }
        if (k == Keys.Space && step == 3) { autoStart = !autoStart; return true; }
        if (k == Keys.Escape) return true; // like the macOS Installer: Esc never quits
        return base.ProcessCmdKey(ref m, k);
    }
}

static class Setup
{
    [DllImport("user32.dll")] static extern bool SystemParametersInfo(uint action, uint param, IntPtr value, uint flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool MoveFileEx(string from, string to, int flags);
    static string logFile;
    // Every change is written to <install>\install.log, so a user or a scanner can see exactly what was done.
    static void Log(string line) { try { if (logFile != null) File.AppendAllText(logFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + line + Environment.NewLine); } catch { } }
    // Removes the guard task of older versions through the Task Scheduler API (no schtasks.exe).
    static void DeleteGuardTask()
    {
        try
        {
            Type t = Type.GetTypeFromProgID("Schedule.Service"); object svc = Activator.CreateInstance(t);
            t.InvokeMember("Connect", BindingFlags.InvokeMethod, null, svc, null);
            object root = t.InvokeMember("GetFolder", BindingFlags.InvokeMethod, null, svc, new object[] { "\\" });
            // MacDockLogon (the current logon-only task) goes too; the dock adds it back at launch if sign-in start is on.
            foreach (string name in new[] { "MacDockGuard", "MacDockLogon" })
                try { root.GetType().InvokeMember("DeleteTask", BindingFlags.InvokeMethod, null, root, new object[] { name, 0 }); } catch { }
        }
        catch { } // no such task
    }
    static void Extract(string dest, Action<float> progress)
    {
        using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip"))
        using (var z = new ZipArchive(s))
        {
            int n = z.Entries.Count, i = 0;
            foreach (var e in z.Entries)
            {
                i++; if (progress != null) progress(i / (float)n);
                if (e.FullName.EndsWith("/")) continue;
                string t = Path.GetFullPath(Path.Combine(dest, e.FullName));
                if (!t.StartsWith(dest + Path.DirectorySeparatorChar)) continue; // no path escape
                Directory.CreateDirectory(Path.GetDirectoryName(t));
                e.ExtractToFile(t, true);
            }
        }
    }
    // Anything of the person's that older versions kept in the install folder is copied out before it is deleted:
    // settings and downloaded wallpapers to %APPDATA%\MacDock (never over a newer file), captures to Videos and Pictures.
    static bool KeepUserData(string dest)
    {
        try
        {
            string data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MacDock");
            foreach (string dir in new[] { dest, Path.Combine(dest, "bin") })
            {
                foreach (string name in new[] { "dock.txt", "iconmap.txt", "docksize.txt", "fanstyle.txt", "foldercolors.txt", "itemnames.txt", "launchpad-categories.txt", "launchpad-folders.txt", "launchpad-order.txt", "launchpad-pins.txt", "launchpad-sort.txt" })
                {
                    string from = Path.Combine(dir, name), to = Path.Combine(data, name);
                    if (File.Exists(from) && !File.Exists(to)) { Directory.CreateDirectory(data); File.Copy(from, to); }
                }
                CopyTree(Path.Combine(dir, "online-wallpapers"), Path.Combine(data, "online-wallpapers"));
                // downloaded wallpapers and Aerial clips go to Pictures, never away with the install folder
                string walls = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "MacDock Wallpapers");
                CopyTree(Path.Combine(dir, "wallpapers"), walls);
                CopyTree(Path.Combine(dir, "aerial"), Path.Combine(walls, "aerial"));
                string earlier = Path.Combine(dir, "photos"); // where earlier versions put photographs
                if (Directory.Exists(earlier))
                    foreach (string f in Directory.GetFiles(earlier, "*.jpg"))
                    {
                        Directory.CreateDirectory(Path.Combine(walls, "photos"));
                        string t = Path.Combine(walls, "photos", Path.GetFileName(f));
                        if (!File.Exists(t)) File.Copy(f, t);
                    }
                CopyTree(Path.Combine(dir, "Recordings"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "MacDock Recordings"));
                CopyTree(Path.Combine(dir, "Screenshots"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "MacDock Screenshots"));
            }
            return true;
        }
        catch { return false; }
    }
    static void CopyTree(string from, string to)
    {
        if (!Directory.Exists(from)) return;
        Directory.CreateDirectory(to);
        foreach (string f in Directory.GetFiles(from))
        {
            string t = Path.Combine(to, Path.GetFileName(f));
            for (int n = 2; File.Exists(t) && new FileInfo(t).Length != new FileInfo(f).Length; n++)
                t = Path.Combine(to, Path.GetFileNameWithoutExtension(f) + " (" + n + ")" + Path.GetExtension(f));
            if (!File.Exists(t)) File.Copy(f, t);
        }
        foreach (string d in Directory.GetDirectories(from)) CopyTree(d, Path.Combine(to, Path.GetFileName(d)));
    }
    // Downloaded Siri models must survive uninstalling: any still inside the install folder (older versions kept them
    // there) are moved to %LOCALAPPDATA%\MacDockModels. False if one could not be moved.
    static bool KeepModels(string dest)
    {
        try
        {
            string old = Path.Combine(dest, "ai"), keep = dest + "Models";
            if (!Directory.Exists(old)) return true;
            Directory.CreateDirectory(keep);
            foreach (string from in Directory.GetFileSystemEntries(old))
            {
                string to = Path.Combine(keep, Path.GetFileName(from));
                if (File.Exists(to) || Directory.Exists(to)) continue; // already kept
                if (Directory.Exists(from)) Directory.Move(from, to); else File.Move(from, to);
            }
            return true;
        }
        catch { return false; }
    }

    static string Dest() { return Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA"), "MacDock"); }

    // The install itself. Returns null on success, else the error text. `rep` gets (0..1, status line).
    public static string Install(bool auto, bool silent, Action<float, string> rep)
    {
        string dest = Dest();
        if (rep == null) rep = delegate { };
        try
        {
            rep(0.02f, "Preparing installation…");
            foreach (var p in Process.GetProcessesByName("MacDock")) { try { p.Kill(); p.WaitForExit(3000); } catch { } }
            DeleteGuardTask(); // older versions' 5-minute task: replaced by the one sign-in entry below
            Directory.CreateDirectory(dest);
            logFile = Path.Combine(dest, "install.log"); Log("install " + Assembly.GetExecutingAssembly().GetName().Version + " to " + dest + " (per-user, no admin)");
            rep(0.06f, "Writing files…");
            Extract(dest, delegate (float f) { rep(0.06f + f * 0.84f, "Writing files…"); });
            Log("extracted payload to " + dest);
            rep(0.92f, "Running install scripts…");
            string exe = Path.Combine(dest, "bin", "MacDock.exe");
            File.Copy(Assembly.GetExecutingAssembly().Location, Path.Combine(dest, "Setup.exe"), true);
            Log("copied Setup.exe (the uninstaller)");
            // Start Menu shortcut
            Type sh = Type.GetTypeFromProgID("WScript.Shell"); object w = Activator.CreateInstance(sh);
            object lnk = sh.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, w, new object[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "MacDock.lnk") });
            Type lt = lnk.GetType();
            lt.InvokeMember("TargetPath", BindingFlags.SetProperty, null, lnk, new object[] { exe });
            lt.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, lnk, new object[] { Path.GetDirectoryName(exe) });
            lt.InvokeMember("Save", BindingFlags.InvokeMethod, null, lnk, null);
            Log("shortcut: Start Menu\\MacDock.lnk");
            // Settings > Apps > Installed apps entry (per-user)
            using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\MacDock"))
            {
                k.SetValue("DisplayName", "MacDock"); k.SetValue("DisplayVersion", "3.5.3"); k.SetValue("Publisher", "GadgetCue");
                k.SetValue("DisplayIcon", exe); k.SetValue("InstallLocation", dest);
                k.SetValue("UninstallString", "\"" + Path.Combine(dest, "Setup.exe") + "\" /uninstall");
                k.SetValue("NoModify", 1, RegistryValueKind.DWord); k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
            // Integrated GPU (power saving) for the dock, as Settings > System > Display > Graphics does.
            try { using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\DirectX\UserGpuPreferences")) { if (k.GetValue(exe) == null) k.SetValue(exe, "GpuPreference=1;"); } } catch { }
            // Start at login is opt-in. Silent installs keep an earlier choice and never enable it on their own.
            // The answer is stored for the app, which keeps its one sign-in entry (the Run value) only when it is 1.
            using (var k = Registry.CurrentUser.CreateSubKey(@"Software\MacDock"))
            {
                if (silent) { object prev = k.GetValue("AutostartChoice"); auto = prev is int && (int)prev == 1; }
                k.SetValue("AutostartChoice", auto ? 1 : 0, RegistryValueKind.DWord);
            }
            Log("start at sign-in: " + (auto ? "on" : "off"));
            rep(0.98f, "Starting MacDock…");
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) });
            Log("install complete");
            rep(1f, "The installation is complete.");
            return null;
        }
        catch (Exception ex) { return "The installation could not be completed: " + ex.Message; }
    }

    [STAThread]
    static int Main(string[] args)
    {
        string dest = Dest();
        bool silent = Array.IndexOf(args, "/S") >= 0;
        // "/extract <folder>": only unpacks the files there (no registry, task, shortcut or launch).
        if (args.Length == 2 && args[0] == "/extract") { Extract(Path.GetFullPath(args[1]), null); return 0; }
        Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
        using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) T.Scale = Math.Max(1f, g.DpiX / 96f);
        // "/preview [step 0-5] [dark|light]": shows the wizard only (the install is simulated, nothing is written).
        bool preview = Array.IndexOf(args, "/preview") >= 0;
        bool dark = Array.IndexOf(args, "dark") >= 0 || (Array.IndexOf(args, "light") < 0 && T.SystemDark());
        if (!silent || preview) T.Init(dark);
        if (preview)
        {
            int st = 0; foreach (string a in args) { int n; if (int.TryParse(a, out n) && n >= 0 && n <= 5) st = n; }
            Application.Run(new Wizard(dest, true, st)); return 0;
        }
        if (Array.IndexOf(args, "/uninstall") >= 0)
        {
            string self = Assembly.GetExecutingAssembly().Location;
            if (Array.IndexOf(args, "/final") < 0)
            {
                if (!silent && MacAlert.Ask(null, "Remove MacDock?", "Your pins and settings in %APPDATA%\\MacDock and downloaded Siri models in %LOCALAPPDATA%\\MacDockModels are kept.", new[] { "Cancel", "Remove" }, 1, 0) != 1) return 1;
                // Run the removal from a temp copy so the install folder (and this exe) can be deleted normally: no cmd/timeout self-delete trick.
                string tmp = Path.Combine(Path.GetTempPath(), "MacDock-Uninstall.exe");
                File.Copy(self, tmp, true);
                Process.Start(new ProcessStartInfo(tmp, "/uninstall /final" + (silent ? " /S" : "")) { UseShellExecute = false });
                return 0;
            }
            string ex = Path.Combine(dest, "bin", "MacDock.exe");
            try { if (File.Exists(ex)) Process.Start(ex, "/restore").WaitForExit(5000); } catch { } // brings the Windows taskbar back
            foreach (var p in Process.GetProcessesByName("MacDock")) { try { p.Kill(); p.WaitForExit(3000); } catch { } }
            SystemParametersInfo(0x57, 0, IntPtr.Zero, 0); // the killed dock could not put the user's own mouse pointers back
            if (!KeepModels(dest)) { MacAlert.Ask(null, "MacDock was not removed", "The downloaded Siri models could not be moved out of " + dest + ". Close programs using them and try again.", new[] { "OK" }, 0, 0); return 2; }
            if (!KeepUserData(dest)) { MacAlert.Ask(null, "MacDock was not removed", "Your files in " + dest + " could not be copied out. Close programs using them and try again.", new[] { "OK" }, 0, 0); return 2; }
            DeleteGuardTask();
            try { using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true)) k.DeleteValue("MacDock", false); } catch { }
            try { Registry.CurrentUser.DeleteSubKeyTree(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\MacDock", false); } catch { }
            try { using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\DirectX\UserGpuPreferences", true)) k.DeleteValue(ex, false); } catch { }
            try { File.Delete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "MacDock.lnk")); } catch { }
            for (int i = 0; i < 10 && Directory.Exists(dest); i++) { try { Directory.Delete(dest, true); } catch { Thread.Sleep(500); } }
            MoveFileEx(self, null, 4); // delete this temp copy at next restart
            return 0;
        }
        // A developer "live" install (flat layout, deployed by mac-dock\bi.ps1) must stay the only copy.
        if (File.Exists(Path.Combine(dest, "MacDock.exe")))
        {
            if (!silent) MacAlert.Ask(null, "MacDock is already installed", "A developer install already exists in " + dest + ". Update it with mac-dock\\bi.ps1 instead.", new[] { "OK" }, 0, 0);
            return 1;
        }
        if (silent) return Install(false, true, null) == null ? 0 : 2;
        var w = new Wizard(dest, false, 0);
        Application.Run(w);
        return w.Result;
    }
}
