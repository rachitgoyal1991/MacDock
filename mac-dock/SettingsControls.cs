// The settings window's building blocks: rows, cards, toggles, sliders, pickers, sidebar. Split out of Settings.cs.

// MacDock settings window: a dark, macOS "System Settings"-style page (sidebar + grouped rows).
//
// Launcher options are stored as "@key value" lines in dock.txt (the same file the dock reads), so changes made here
// are picked up by the running dock (the taskbar option applies at once) and by the next start (the rest).
// The last sidebar section holds Windows-level settings: links into the Settings app and a few registry toggles.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace MacDock
{
    // Label that paints its own text with ClearTypeGridFit on an opaque fill (sharp, hinted Inter).
    class CrispLabel : Label
    {
        public CrispLabel() { SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            using (var b = new SolidBrush(BackColor)) g.FillRectangle(b, ClientRectangle);
            SetText.DrawText(g, Text, Font, ClientRectangle, ForeColor, BackColor,
                TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | ((Tag as string) == "note" ? TextFormatFlags.EndEllipsis : TextFormatFlags.WordBreak));
        }
    }

    static class SetUi
    {
        static string iconFontName; static bool iconFontKnown;
        public static string IconFont
        {
            get
            {
                if (!iconFontKnown) { iconFontKnown = true; iconFontName = HasFont("Segoe Fluent Icons") ? "Segoe Fluent Icons" : (HasFont("Segoe MDL2 Assets") ? "Segoe MDL2 Assets" : null); }
                return iconFontName;
            }
        }

        // Dark theme: pure black is the acrylic window's see-through colour, so anything painted black shows the blurred
        // backdrop. Light theme paints opaque light surfaces instead. Apply() swaps the whole palette.
        public static Color Side, Content, Card, CardLine, Text, Dim;
        public static Color Track, Chevron, RowLine, SepLine, SearchFill, SearchLine, PillFill, PillLine, NavDim, HoverFill, EdgeLine;
        public static readonly Color Accent = Color.FromArgb(10, 132, 255);
        public static bool Dark = true;

        // Layout scale. Sizes in Settings are in the 125% design's pixels while fonts are in points, so above 125% Windows
        // scaling the text outgrew its rows, columns and window. K = monitor scale / 1.25 (never below 1), set when the
        // window opens; S() and F() turn design pixels into device pixels.
        public static float K = 1f;
        public static int S(float v) { return (int)Math.Round(v * K); }
        public static float F(float v) { return v * K; }
        public static void ForMonitor(Rectangle at) { K = Math.Max(1f, Dpi.Of(at) / 1.25f); }

        static SetUi() { Apply(true); }

        public static void Apply(bool dark)
        {
            Dark = dark; High = false;
            if (dark)
            {
                Side = Color.FromArgb(37, 37, 39); Content = Color.FromArgb(37, 37, 39);
                Card = Color.FromArgb(46, 46, 49); CardLine = Color.FromArgb(52, 52, 56);
                Text = Color.FromArgb(236, 236, 240); Dim = Color.FromArgb(150, 150, 160);
                Track = Color.FromArgb(92, 92, 98); Chevron = Color.FromArgb(125, 125, 135); RowLine = Color.FromArgb(62, 62, 66);
                SepLine = Color.FromArgb(60, 255, 255, 255);
                SearchFill = Color.FromArgb(70, 70, 73); SearchLine = Color.FromArgb(78, 78, 82);
                PillFill = Color.FromArgb(48, 48, 51); PillLine = Color.FromArgb(78, 78, 82);
                NavDim = Color.FromArgb(100, 100, 108); HoverFill = Color.FromArgb(22, 255, 255, 255); EdgeLine = Color.FromArgb(24, 255, 255, 255);
            }
            else
            {
                Side = Color.FromArgb(246, 246, 249); Content = Color.FromArgb(246, 246, 249);
                Card = Color.FromArgb(255, 255, 255); CardLine = Color.FromArgb(218, 218, 224);
                Text = Color.FromArgb(28, 28, 32); Dim = Color.FromArgb(112, 112, 122);
                Track = Color.FromArgb(200, 200, 206); Chevron = Color.FromArgb(160, 160, 170); RowLine = Color.FromArgb(228, 228, 233);
                SepLine = Color.FromArgb(40, 0, 0, 0);
                SearchFill = Color.FromArgb(247, 247, 250); SearchLine = Color.FromArgb(204, 204, 212);
                PillFill = Color.FromArgb(255, 255, 255); PillLine = Color.FromArgb(214, 214, 220);
                NavDim = Color.FromArgb(180, 180, 188); HoverFill = Color.FromArgb(18, 0, 0, 0); EdgeLine = Color.FromArgb(28, 0, 0, 0);
            }
            if (SystemInformation.HighContrast) HighContrast();
        }

        // Windows high contrast is on: use its colours, with solid lines, so every edge and label stays visible.
        public static bool High { get; private set; }
        static void HighContrast()
        {
            High = true;
            Color win = SystemColors.Window, ink = SystemColors.WindowText, grey = SystemColors.GrayText;
            Dark = win.GetBrightness() < 0.5f;
            Side = Content = Card = SearchFill = win;
            CardLine = RowLine = SepLine = SearchLine = EdgeLine = Chevron = Text = ink;
            Dim = NavDim = Track = grey;
            PillFill = SystemColors.ButtonFace; PillLine = SystemColors.ControlText;
            HoverFill = Color.FromArgb(70, SystemColors.Highlight);
        }

        // Keyboard focus: a 2 px ring in the accent (or the high-contrast highlight) colour.
        public static void FocusRing(Graphics g, RectangleF r, float radius)
        {
            var old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = Round(new RectangleF(r.X + 1, r.Y + 1, r.Width - 2, r.Height - 2), Math.Max(1f, radius - 1)))
            using (var pen = new Pen(High ? SystemColors.Highlight : Accent, 2f))
                g.DrawPath(pen, path);
            g.SmoothingMode = old;
        }

        // "dark", "light" or "system" (follow the Windows app theme), from "@theme" in dock.txt.
        public static string ThemeSetting()
        {
            string v = (SetCfg.Get("theme") ?? "dark").Trim().ToLowerInvariant();
            return v == "light" || v == "system" ? v : "dark";
        }

        public static bool WantDark()
        {
            string t = ThemeSetting();
            return t == "system" ? RegInt(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) == 0 : t == "dark";
        }

        // Light-theme variant of a sidebar icon tile: dull greys become a clearer mid grey so white glyphs stay readable.
        public static Color Tile(Color c)
        {
            if (Dark) return c;
            int hi = Math.Max(c.R, Math.Max(c.G, c.B)), lo = Math.Min(c.R, Math.Min(c.G, c.B));
            return hi - lo < 24 ? Color.FromArgb(132, 132, 142) : c;
        }

        public static GraphicsPath Round(RectangleF r, float radius)
        {
            float d = radius * 2;
            var p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }


        public static bool HasFont(string name)
        {
            return Typography.Installed(name); // fast GDI check: enumerating every installed font took seconds on this machine
        }

        public static void OpenTarget(string target)
        {
            try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
            catch (Exception ex) { MacBox.Show("Could not open " + target + "\n" + ex.Message, "MacDock"); }
        }

        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string ChoiceKey = @"Software\MacDock";
        // Autostart is opt-in: AutostartChoice is 1 only after the person chose it (installer or the Settings toggle).
        public static bool GetAutostart() { return RegInt(ChoiceKey, "AutostartChoice", -1) == 1; }
        public static void SetAutostart(bool on)
        {
            RegSet(ChoiceKey, "AutostartChoice", on ? 1 : 0);
            System.Threading.ThreadPool.QueueUserWorkItem(_ => ApplyAutostart());
        }

        static string AutoExe()
        {
            try
            {
                string i = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MacDock", "bin", "MacDock.exe");
                return Path.GetFullPath(File.Exists(i) ? i : Application.ExecutablePath);
            }
            catch (Exception ex) { Program.Log(ex); return Application.ExecutablePath; }
        }

        // Every launch (and after the Settings toggle): make Windows match the person's choice.
        public static void EnsureAutostart()
        {
            System.Threading.ThreadPool.QueueUserWorkItem(_ => ApplyAutostart());
        }

        static readonly object autoLock = new object();

        // The per-user Run value (listed in Task Manager > Startup apps) plus a logon-only task (MacDockLogon) that starts the
        // dock first, because Windows runs Run entries one after another. On: set both. Off: remove both. The later start just exits.
        // Never chosen: nothing is created. Crash restarts are the dock's own job (Program.Relaunch, RegisterApplicationRestart).
        static void ApplyAutostart()
        {
            lock (autoLock)
            {
                try
                {
                    int choice = RegInt(ChoiceKey, "AutostartChoice", -1);
                    if (choice == -1) return;
                    using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                    {
                        if (choice == 1) k.SetValue("MacDock", "\"" + AutoExe() + "\"");
                        else k.DeleteValue("MacDock", false);
                    }
                    LogonTask(choice == 1 && !StartupDisabled());
                }
                catch (Exception ex) { Program.Log(ex); }
            }
        }

        // Switched off in Task Manager > Startup apps (odd first byte): the task must not start the dock either.
        static bool StartupDisabled()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run"))
            {
                var v = k == null ? null : k.GetValue("MacDock") as byte[];
                return v != null && v.Length > 0 && (v[0] & 1) == 1;
            }
        }

        // One logon trigger, no repeat, no restart. Priority 2 = above normal from the first instruction (the default, 7, is below normal).
        static void LogonTask(bool on)
        {
            const string name = "MacDockLogon";
            const System.Reflection.BindingFlags call = System.Reflection.BindingFlags.InvokeMethod;
            try
            {
                Type t = Type.GetTypeFromProgID("Schedule.Service"); object svc = Activator.CreateInstance(t);
                t.InvokeMember("Connect", call, null, svc, null);
                object root = t.InvokeMember("GetFolder", call, null, svc, new object[] { "\\" });
                if (!on)
                {
                    try { root.GetType().InvokeMember("DeleteTask", call, null, root, new object[] { name, 0 }); }
                    catch (Exception) { } // not there
                    return;
                }
                string user = System.Security.SecurityElement.Escape(System.Security.Principal.WindowsIdentity.GetCurrent().Name);
                string xml = "<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">"
                    + "<Triggers><LogonTrigger><UserId>" + user + "</UserId></LogonTrigger></Triggers>"
                    + "<Principals><Principal id=\"Author\"><UserId>" + user + "</UserId><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal></Principals>"
                    + "<Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>"
                    + "<StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><ExecutionTimeLimit>PT0S</ExecutionTimeLimit><Priority>2</Priority></Settings>"
                    + "<Actions Context=\"Author\"><Exec><Command>" + System.Security.SecurityElement.Escape(AutoExe()) + "</Command><Arguments>--detached</Arguments></Exec></Actions></Task>";
                // 6 = create or update, 3 = interactive token
                root.GetType().InvokeMember("RegisterTask", call, null, root, new object[] { name, xml, 6, null, null, 3, null });
                Program.Log("logon task set");
            }
            catch (Exception ex) { Program.Log(ex); } // the Run value still starts the dock
        }

        public static int RegInt(string path, string name, int def)
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(path))
                {
                    if (k == null) return def;
                    object v = k.GetValue(name);
                    return v is int ? (int)v : def;
                }
            }
            catch { return def; }
        }
        public static void RegSet(string path, string name, int value)
        {
            try { using (var k = Registry.CurrentUser.CreateSubKey(path)) k.SetValue(name, value, RegistryValueKind.DWord); }
            catch (Exception ignoredEx) { DockLog.Swallowed(ignoredEx); }
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, UIntPtr wParam, string lParam, uint flags, uint timeout, out UIntPtr result);
        public static void BroadcastSettingChange(string what)
        {
            // off the UI thread: a slow or busy top-level window must never stall Settings
            var t = new System.Threading.Thread(() =>
            {
                try { UIntPtr r; SendMessageTimeout(new IntPtr(0xFFFF), 0x1A, UIntPtr.Zero, what, 2, 1000, out r); } catch (Exception ignoredEx) { DockLog.Swallowed(ignoredEx); }
            });
            t.IsBackground = true; t.Start();
        }

        // Shuts MacDock down for good: blocks self-relaunch, kills other MacDock.exe, exits.
        public static void ForceStop()
        {
            Program.QuitRequested = true;
            try
            {
                int me = Process.GetCurrentProcess().Id;
                foreach (var p in Process.GetProcessesByName("MacDock"))
                {
                    try { if (p.Id != me) p.Kill(); } catch (Exception ignoredEx) { DockLog.Swallowed(ignoredEx); }
                    p.Dispose();
                }
            }
            catch (Exception ex) { Program.Log(ex); }
            Application.Exit();
        }

        public static void RestartApp()
        {
            try
            {
                Process.Start(new ProcessStartInfo(Application.ExecutablePath, "--wait") { UseShellExecute = false });
                Program.Restarting = TaskbarControl.Handoff = true;
                Application.Exit();
            }
            catch (Exception ex) { MacBox.Show("Could not restart MacDock:\n" + ex.Message, "MacDock"); }
        }
    }

    // ---------- controls ----------

    // macOS-style switch: green when on, white knob, grey when off, knob slides.
    sealed class SetToggle : Control
    {
        bool on;
        float pos;            // 0 = off, 1 = on (animated)
        FrameTimer anim;
        public event EventHandler Changed;
        public static readonly Color Green = Color.FromArgb(52, 199, 89);

        public SetToggle()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor | ControlStyles.ResizeRedraw, true);
            BackColor = Color.Transparent;
            Size = new Size(SetUi.S(40), SetUi.S(24));
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.Selectable, true);
            TabStop = true;
            AccessibleRole = AccessibleRole.CheckButton;
        }

        // Screen readers: "<row label>, check box, checked". Keyboard: Tab to it, Space or Enter flips it.
        protected override AccessibleObject CreateAccessibilityInstance() { return new ToggleAccessible(this); }
        sealed class ToggleAccessible : ControlAccessibleObject
        {
            readonly SetToggle t;
            public ToggleAccessible(SetToggle t) : base(t) { this.t = t; }
            public override AccessibleRole Role { get { return AccessibleRole.CheckButton; } }
            public override AccessibleStates State { get { return base.State | (t.on ? AccessibleStates.Checked : AccessibleStates.None); } }
            public override string DefaultAction { get { return t.on ? "Turn off" : "Turn on"; } }
            public override void DoDefaultAction() { if (t.Enabled) t.Flip(); }
        }

        void Flip()
        {
            on = !on;
            Animate();
            if (Changed != null) Changed(this, EventArgs.Empty);
            AccessibilityNotifyClients(AccessibleEvents.StateChange, -1);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (Enabled && (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)) { e.Handled = true; e.SuppressKeyPress = true; Flip(); }
        }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); var f = FindForm() as SettingsForm; if (f != null) f.Reveal(Parent ?? this); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        public bool On
        {
            get { return on; }
            set { if (on == value) return; on = value; Animate(); }
        }

        void Animate()
        {
            if (!IsHandleCreated || !Visible) { pos = on ? 1f : 0f; Invalidate(); return; }
            if (anim != null) return; // already moving: it follows "on"
            var clock = new FrameClock(); clock.Reset();
            anim = new FrameTimer(this); // one step per monitor refresh
            anim.Tick += (s, e) =>
            {
                float target = on ? 1f : 0f;
                pos += (target - pos) * (float)(1 - Math.Exp(-28 * clock.Next()));
                if (Math.Abs(target - pos) < 0.02f) { pos = target; anim.Dispose(); anim = null; }
                Invalidate();
                Update();
            };
            anim.Start();
        }

        protected override void Dispose(bool disposing) { if (disposing && anim != null) { anim.Dispose(); anim = null; } base.Dispose(disposing); }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); pos = on ? 1f : 0f; }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            Flip();
        }

        static Color Mix(Color a, Color b, float t)
        {
            return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var track = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
            Color tc = Mix(SetUi.Track, Green, pos);
            using (var path = SetUi.Round(track, track.Height / 2))
            using (var b = new SolidBrush(Color.FromArgb(Enabled ? 255 : 110, tc)))
                g.FillPath(b, path);
            float k = Height - SetUi.F(5);
            float x = SetUi.F(2.5f) + (Width - k - SetUi.F(5)) * pos;
            using (var sh = new SolidBrush(Color.FromArgb(Enabled ? 40 : 15, 0, 0, 0)))
                g.FillEllipse(sh, x, SetUi.F(3), k, k);
            using (var b = new SolidBrush(Color.FromArgb(Enabled ? 255 : 170, 255, 255, 255)))
                g.FillEllipse(b, x, SetUi.F(2.5f), k, k);
            if (Focused && ShowFocusCues) SetUi.FocusRing(g, new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), (Height - 1) / 2f);
        }
    }

    sealed class SetRow : Control
    {
        public string Label, Value;
        public string Sub; // optional wrapped second line under the label; the row grows to fit it
        public int Symbol;  // RowSymbol drawn before the label (0: none)
        public int Indent;  // a row that belongs inside the group above it
        public string Icon, Glyph; // or a sidebar symbol: page key and icon-font glyph
        public bool Down;   // the chevron points down: what the row unfolds is showing
        int subW = -1, subH;
        public bool Chevron;
        public Control Widget;
        public Action Click;
        public Action Clear;   // a recorded value: the round x (or a right-click) removes it
        public bool Check;     // the chosen one of a list: a drawn tick at the right
        public Action Source;  // a small blue "Source" link before the value, with its own click
        public bool Out;       // the whole row is a link: blue label and an arrow
        Rectangle sourceAt;
        public bool Highlight; // set briefly when a search result jumps here
        public bool NoHover;   // text-field rows: the opaque TextBox would show as a dark box on a lit row
        int widgetW;

        // A dependent option whose master switch is off: label dimmed, control visible but inactive.
        public bool Greyed { set { greyed = value; if (Widget != null) Widget.Enabled = !value; Invalidate(); } }
        bool greyed;

        public SetRow(string label)
        {
            Label = Loc.T(label);
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor | ControlStyles.ResizeRedraw, true);
            BackColor = Color.Transparent;
            Height = SetCard.RowH;
        }

        static int S(float v) { return SetUi.S(v); }
        static float F(float v) { return SetUi.F(v); }

        int SubWidth(int w) { return Math.Max(S(60), w - S(14) - S(12) - (Widget != null ? widgetW + S(12) : 0) - (Chevron ? S(14) : 0) - (Symbol != 0 ? S(34) : 0)); }

        public int HeightFor(int w)
        {
            if (string.IsNullOrEmpty(Sub)) return SetCard.RowH;
            int tw = SubWidth(w);
            if (tw != subW) { subW = tw; subH = SetText.MeasureText(Sub, Typography.Caption(), new Size(tw, 0), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Height; }
            return Math.Max(S(56), S(9 + 20 + 2) + subH + S(10));
        }

        public void SetWidget(Control w)
        {
            if (string.IsNullOrEmpty(w.AccessibleName)) w.AccessibleName = Label; // the toggle or picker is announced by its row's label
            Widget = w;
            widgetW = w.Width;
            Controls.Add(w);
            w.MouseEnter += (s, e) => Point_();
            w.MouseLeave += (s, e) => Point_();
            PlaceWidget();
        }

        void PlaceWidget()
        {
            if (Widget == null) return;
            // Keep at least ~130px for the label so a wide widget never runs over it.
            int maxW = Math.Max(S(60), Width - S(14 + 130 + 12) - (Chevron ? S(14) : 0));
            Widget.Width = Math.Min(widgetW, maxW);
            Widget.Left = Width - S(12) - (Chevron ? S(14) : 0) - Widget.Width;
            Widget.Top = (Height - Widget.Height) / 2;
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); PlaceWidget(); }

        // Rows that do something (open a page, pick, link out) take keyboard focus; plain rows with a switch leave it to the switch.
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            SetStyle(ControlStyles.Selectable, Click != null);
            TabStop = Click != null;
        }
        protected override AccessibleObject CreateAccessibilityInstance() { return new RowAccessible(this); }
        sealed class RowAccessible : ControlAccessibleObject
        {
            readonly SetRow r;
            public RowAccessible(SetRow r) : base(r) { this.r = r; }
            public override string Name { get { return string.IsNullOrEmpty(r.Value) ? r.Label : r.Label + ", " + r.Value; } set { } }
            public override string Description { get { return r.Sub; } }
            public override AccessibleRole Role { get { return r.Click == null ? AccessibleRole.StaticText : r.Out ? AccessibleRole.Link : r.Check ? AccessibleRole.RadioButton : AccessibleRole.PushButton; } }
            public override AccessibleStates State { get { return base.State | (r.Check ? AccessibleStates.Checked : AccessibleStates.None) | (r.greyed ? AccessibleStates.Unavailable : AccessibleStates.None); } }
            public override string DefaultAction { get { return r.Click == null ? null : r.Out ? "Open link" : "Open"; } }
            public override void DoDefaultAction() { if (r.Click != null && !r.greyed) r.Click(); }
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (Click != null && !greyed && (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)) { e.Handled = true; e.SuppressKeyPress = true; Click(); }
        }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); var f = FindForm() as SettingsForm; if (f != null) f.Reveal(this); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            var m = e as MouseEventArgs;
            if (Clear != null && m != null && (m.Button == MouseButtons.Right || m.X >= Width - S(38))) { Clear(); return; }
            if (Source != null && m != null && sourceAt.Contains(m.Location)) { Source(); return; }
            if (Click != null) Click();
        }

        // An arrow pointing up and right, as macOS marks a link that leaves the app.
        static void OutArrow(Graphics g, float x, float y)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(Color.FromArgb(10, 132, 255), F(1.5f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                g.DrawLine(pen, x, y + F(7), x + F(7), y);
                g.DrawLines(pen, new[] { new PointF(x + F(2), y), new PointF(x + F(7), y), new PointF(x + F(7), y + F(5)) });
            }
        }

        // Hover: the menus' rounded fill with the widgets' soft light at the pointer. Only one row is ever lit:
        // scrolling can move a row away from under the pointer without a MouseLeave.
        int litX = -1;
        static Bitmap glow;
        static SetRow litRow;
        public static void Unlight()
        {
            SetRow r = litRow;
            litRow = null;
            if (r != null && !r.IsDisposed) { r.litX = -1; r.Invalidate(); }
        }
        void Point_()
        {
            Point p = PointToClient(Cursor.Position);
            bool on = !greyed && !NoHover && (Click != null || Widget != null || Source != null) && ClientRectangle.Contains(p);
            if (Source != null) Cursor = on && (Click != null || sourceAt.Contains(p)) ? Cursors.Hand : Cursors.Default;
            int x = on ? p.X : -1;
            if (x == litX) return;
            if (on && litRow != this) { Unlight(); litRow = this; }
            litX = x;
            Cursor = on && (Click != null || (Source != null && sourceAt.Contains(p))) ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); Point_(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Point_(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            const TextFormatFlags f = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
            if (Focused && ShowFocusCues) SetUi.FocusRing(g, new RectangleF(1, 0.5f, Width - 2, Height - 1), F(8));
            int right = Width - S(12);
            if (litX >= 0)
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var path = SetUi.Round(new RectangleF(F(4.5f), F(3.5f), Width - F(9), Height - F(7)), F(7)))
                using (var b = new SolidBrush(SetUi.HoverFill))
                {
                    g.FillPath(b, path);
                    if (PressFx.On)
                    {
                        if (glow == null) glow = PressFx.Glow(1);
                        var old = g.Save(); g.SetClip(path); g.DrawImage(glow, litX - glow.Width / 2, Height / 2 - glow.Height / 2); g.Restore(old);
                    }
                }
            }
            if (Highlight)
                using (var path = SetUi.Round(new RectangleF(F(4.5f), F(3.5f), Width - F(9), Height - F(7)), F(10)))
                using (var b = new SolidBrush(Color.FromArgb(90, 59, 130, 246))) g.FillPath(b, path);
            if (Chevron)
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var pen = new Pen(SetUi.Chevron, F(1.6f)))
                {
                    pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
                    float cx = right - F(5), cy = Height / 2f;
                    g.DrawLines(pen, Down ? new[] { new PointF(cx - F(2), cy - F(2)), new PointF(cx + F(2), cy + F(2)), new PointF(cx + F(6), cy - F(2)) } : new[] { new PointF(cx, cy - F(4)), new PointF(cx + F(4), cy), new PointF(cx, cy + F(4)) });
                }
                right -= S(14);
            }
            if (Check)
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                float y = Height / 2f;
                using (var pen = new Pen(Color.FromArgb(10, 132, 255), F(2.2f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                    g.DrawLines(pen, new[] { new PointF(right - F(14), y), new PointF(right - F(10), y + F(4.5f)), new PointF(right - F(2), y - F(5)) });
                right -= S(22);
            }
            if (Clear != null)
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                float cx = right - F(8), cy = Height / 2f;
                using (var b = new SolidBrush(SetUi.Chevron)) g.FillEllipse(b, cx - F(8), cy - F(8), F(16), F(16));
                using (var pen = new Pen(Color.White, F(1.6f)))
                {
                    pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
                    g.DrawLine(pen, cx - F(3), cy - F(3), cx + F(3), cy + F(3));
                    g.DrawLine(pen, cx - F(3), cy + F(3), cx + F(3), cy - F(3));
                }
                right -= S(24);
            }
            int labelRight = Width - S(12);
            if (!string.IsNullOrEmpty(Value))
            {
                Font vf = Typography.Body();
                int vw = SetText.MeasureText(g, Value, vf, new Size(int.MaxValue, Height), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width + 2;
                vw = Math.Min(vw, (int)(Width * 0.45f));
                int left = right - vw;
                SetText.DrawText(g, Value, vf, new Rectangle(left, 0, vw, Height), SetUi.Dim, f | TextFormatFlags.Right);
                labelRight = left - S(12);
            }
            else if (Widget != null) labelRight = Widget.Left - S(12);
            else labelRight = right;
            if (Source != null)
            {
                Font sf = Typography.Body();
                int sw = SetText.MeasureText(g, "Source", sf, new Size(int.MaxValue, Height), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width + 2;
                int end = string.IsNullOrEmpty(Value) ? labelRight : labelRight - S(6);
                sourceAt = new Rectangle(end - sw - S(14), 0, sw + S(14), Height);
                SetText.DrawText(g, "Source", sf, new Rectangle(sourceAt.X, 0, sw, Height), Color.FromArgb(10, 132, 255), f | TextFormatFlags.Right);
                OutArrow(g, sourceAt.X + sw + F(4), Height / 2f - F(3.5f));
                labelRight = sourceAt.X - S(12);
            }
            if (Out) { Chevron = false; OutArrow(g, Width - F(22), Height / 2f - F(3.5f)); }
            int ind = S(Indent);
            if (!string.IsNullOrEmpty(Sub))
            {
                int x = S(14) + ind, tw = SubWidth(Width) - ind;
                if (Symbol != 0) { RowSymbol.Draw(g, Symbol, new RectangleF(S(14) + ind, (Height - F(28)) / 2f, F(28), F(28))); x += S(38); tw -= S(4); }
                if (!string.IsNullOrEmpty(Value) || Source != null) tw = Math.Max(S(60), Math.Min(tw, labelRight - x));
                SetText.DrawText(g, Label, Typography.Text(10.5f, Weight.Medium), new Rectangle(x, S(6), tw, S(25)), SetUi.Text, f | TextFormatFlags.Left);
                SetText.DrawText(g, Sub, Typography.Caption(), new Rectangle(x, S(31), tw, Math.Max(0, Height - S(31))), SetUi.Dim, TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
                return;
            }
            int lead = S(14) + ind;
            if (Symbol != 0) { RowSymbol.Draw(g, Symbol, new RectangleF(S(14) + ind, (Height - F(24)) / 2f, F(24), F(24))); lead = S(50) + ind; }
            else if (Icon != null && SideIcons.Draw(g, Icon, new RectangleF(S(14), (Height - F(24)) / 2f, F(24), F(24)), Glyph ?? "", SetUi.IconFont)) lead = S(50);
            SetText.DrawText(g, Label, Typography.Body(), new Rectangle(lead, 0, Math.Max(0, labelRight - lead), Height), greyed ? SetUi.Dim : Out ? Color.FromArgb(10, 132, 255) : SetUi.Text, f | TextFormatFlags.Left);
        }
    }

    sealed class SetCard : Control
    {
        public static int RowH { get { return SetUi.S(46); } }
        readonly List<SetRow> rows = new List<SetRow>();

        public SetCard()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = SetUi.Content;
        }

        public IEnumerable<SetRow> Rows { get { return rows; } }

        public SetRow Add(SetRow r)
        {
            rows.Add(r);
            Controls.Add(r);
            Height = HeightFor(Width);
            LayoutRows();
            return r;
        }

        public int HeightFor(int w)
        {
            int h = 0;
            foreach (SetRow r in rows) h += r.HeightFor(w);
            return h;
        }

        void LayoutRows()
        {
            int y = 0;
            foreach (SetRow r in rows) { int h = r.HeightFor(Width); r.SetBounds(0, y, Width, h); y += h; }
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); LayoutRows(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(SetUi.Content);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
            using (var path = SetUi.Round(r, SetUi.F(12)))
            {
                using (var b = new SolidBrush(SetUi.Card)) g.FillPath(b, path);
                using (var p = new Pen(SetUi.CardLine)) g.DrawPath(p, path);
            }
            using (var p = new Pen(SetUi.RowLine))
                for (int i = 1; i < rows.Count; i++) g.DrawLine(p, SetUi.S(rows[i].Icon != null || rows[i].Symbol != 0 ? 50 : 14), rows[i].Top, Width - SetUi.S(14), rows[i].Top);
        }
    }

    // macOS-style slider: thin rounded track, accent fill, white knob. Changed fires for every move while dragging.
    sealed class SetSlider : Control
    {
        static int Pad { get { return SetUi.S(11); } }
        double val;
        bool drag;
        public event Action<double> Changed;

        public SetSlider()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor | ControlStyles.ResizeRedraw, true);
            BackColor = Color.Transparent;
            Size = new Size(SetUi.S(230), SetUi.S(28));
            Cursor = Cursors.Hand;
        }

        public double Value { get { return val; } set { val = Math.Max(0, Math.Min(1, value)); Invalidate(); } }

        void Pick(int x)
        {
            double v = (x - Pad) / (double)Math.Max(1, Width - 2 * Pad);
            val = Math.Max(0, Math.Min(1, v));
            Invalidate();
            Update(); // paint the knob before the handler's work
            if (Changed != null) Changed(val);
        }

        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) { drag = true; Capture = true; Pick(e.X); } }
        int lit = -1; // pointer x while hovering
        Bitmap glow;
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); lit = e.X; if (drag) Pick(e.X); else Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); lit = -1; Invalidate(); }
        protected override void Dispose(bool disposing) { if (disposing && glow != null) glow.Dispose(); base.Dispose(disposing); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); drag = false; Capture = false; Invalidate(); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Cursor = Enabled ? Cursors.Hand : Cursors.Default; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int a = Enabled ? 255 : 110;
            float k = Height / 28f, cy = Height / 2f, x = Pad + (float)val * (Width - 2 * Pad);
            var track = new RectangleF(Pad, cy - 3 * k, Width - 2 * Pad, 6 * k);
            if (lit >= 0 && Enabled && PressFx.On)
                using (var area = SetUi.Round(new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), (Height - 1) / 2f))
                using (var wash = new SolidBrush(Color.FromArgb(Theme.Light ? 14 : 22, Theme.Light ? Color.Black : Color.White)))
                {
                    g.FillPath(wash, area);
                    if (glow == null) glow = PressFx.Glow(k);
                    var old = g.Save(); g.SetClip(area); g.DrawImage(glow, lit - glow.Width / 2, (int)cy - glow.Height / 2); g.Restore(old);
                }
            Color fill = Color.FromArgb(a, Theme.Light ? Color.FromArgb(28, 28, 30) : Color.White);
            using (var p = SetUi.Round(track, 3 * k))
            using (var b = new SolidBrush(SetUi.Track)) g.FillPath(b, p);
            if (x > Pad)
                using (var p = SetUi.Round(new RectangleF(Pad, track.Y, x - Pad, track.Height), 3 * k))
                using (var b = new SolidBrush(fill)) g.FillPath(b, p);
            if (Enabled) SliderKnob.Draw(g, track, val, drag, k, fill, SetUi.Track, this, () => { if (!IsDisposed) Invalidate(); });
        }
    }

    // Mini dock illustration for Settings > Dock: icon size and magnification follow the sliders; the pointer drives the zoom.
    sealed class SetDockPreview : Control
    {
        const int Count = 7;
        static readonly Color[] Cols = { Color.FromArgb(70, 140, 235), Color.FromArgb(235, 100, 90), Color.FromArgb(90, 190, 120), Color.FromArgb(240, 180, 70), Color.FromArgb(160, 110, 220), Color.FromArgb(70, 190, 200), Color.FromArgb(150, 150, 160) };
        public int DockSize = 48;
        public double Magnify = 1.75;
        float mx = -1;

        public SetDockPreview()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = SetUi.Content;
            Height = SetUi.S(150);
        }

        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); mx = e.X; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); mx = -1; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(SetUi.Content);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
            using (var path = SetUi.Round(r, SetUi.F(14)))
            {
                using (var b = new LinearGradientBrush(r, Color.FromArgb(60, 80, 130), Color.FromArgb(30, 36, 60), 90f)) g.FillPath(b, path);
                using (var p = new Pen(SetUi.CardLine)) g.DrawPath(p, path);
            }
            float k = 0.6f * SetUi.K; // preview scale
            float s = DockSize * k, gap = SetUi.F(5), pad = SetUi.F(7);
            float total = Count * s + (Count - 1) * gap;
            float x0 = (Width - total) / 2f;
            float center = mx >= 0 ? mx : x0 + total / 2f;
            // zoom per icon: cosine falloff within ~2.2 icons of the pointer
            var sc = new float[Count]; var xs = new float[Count];
            float cx = x0 + s / 2f;
            float reach = 2.2f * (s + gap), sum = 0;
            for (int i = 0; i < Count; i++)
            {
                float d = Math.Abs(x0 + i * (s + gap) + s / 2f - center);
                float t = d >= reach ? 0 : (float)(0.5 + 0.5 * Math.Cos(Math.PI * d / reach));
                sc[i] = 1f + (float)(Magnify - 1) * t;
                sum += s * sc[i] + (i < Count - 1 ? gap : 0);
            }
            float x = (Width - sum) / 2f;
            float baseY = Height - SetUi.F(22) - pad;
            float dockH = s + pad * 2;
            using (var p = SetUi.Round(new RectangleF((Width - sum) / 2f - pad - SetUi.F(4), baseY - s - pad, sum + 2 * pad + SetUi.F(8), dockH), SetUi.F(16)))
            {
                using (var b = new SolidBrush(Color.FromArgb(90, 255, 255, 255))) g.FillPath(b, p);
                using (var pen = new Pen(Color.FromArgb(70, 255, 255, 255))) g.DrawPath(pen, p);
            }
            for (int i = 0; i < Count; i++)
            {
                float sz = s * sc[i];
                var rc = new RectangleF(x, baseY - sz, sz, sz);
                using (var p = SetUi.Round(rc, sz * 0.23f))
                using (var b = new LinearGradientBrush(rc, ControlPaint.Light(Cols[i], 0.25f), Cols[i], 90f)) g.FillPath(b, p);
                x += sz + gap;
            }
        }
    }

    // ---------- power and wallpaper plumbing ----------

    static class SetSys
    {
        [DllImport("powrprof.dll")] static extern uint PowerGetActualOverlayScheme(out Guid g);
        [DllImport("powrprof.dll")] static extern uint PowerSetActiveOverlayScheme(Guid g);
        [DllImport("powrprof.dll")] static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr scheme);
        [DllImport("powrprof.dll")] static extern uint PowerReadACValueIndex(IntPtr root, ref Guid scheme, ref Guid sub, ref Guid setting, out uint value);
        [DllImport("powrprof.dll")] static extern uint PowerReadDCValueIndex(IntPtr root, ref Guid scheme, ref Guid sub, ref Guid setting, out uint value);
        [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);

        [StructLayout(LayoutKind.Sequential)]
        struct PowerStatus { public byte Ac, Flag, Life, Saver; public int Left, Full; }
        [DllImport("kernel32.dll")] static extern bool GetSystemPowerStatus(out PowerStatus s);

        public static readonly Guid SubButtons = new Guid("4f971e89-eebd-4455-a8de-9e59040e7347");
        // The raw value of a power setting on the active plan, or -1.
        public static int Index(bool ac, Guid sub, string setting) { uint? v = ReadIndex(ac, sub, new Guid(setting)); return v.HasValue ? (int)v.Value : -1; }
        public static readonly Guid SubVideo = new Guid("7516b95f-f776-4464-8c53-06167f40cc99");
        static readonly Guid VideoIdle =new Guid("3c0bc021-c8a8-4e07-a973-6b14cbcb2b7e");
        static readonly Guid SubSleep = new Guid("238c9fa8-0aad-41ed-83f4-97be242c8f20"), StandbyIdle = new Guid("29f6c1db-86da-48c5-9fdb-f2b67b1f44da");
        static readonly Guid SubEnergy = new Guid("de830923-a562-41af-a086-e3a2c6bad2da"), BattThreshold = new Guid("e69653ca-cf7f-4f05-aa73-cb833fa90ad4");

        // Windows 11 "Power mode" is an overlay on the active plan.
        static readonly Guid[] Overlays =
        {
            new Guid("961cc777-2547-4f9d-8174-7d86181b8a7a"), // best power efficiency
            Guid.Empty,                                       // balanced
            new Guid("ded574b5-45a0-4f42-8737-46345c09c238")  // best performance
        };
        public static readonly string[] OverlayNames = { "Best power efficiency", "Balanced", "Best performance" };

        public static int PowerMode()
        {
            Guid g;
            if (PowerGetActualOverlayScheme(out g) != 0) return -1;
            for (int i = 0; i < Overlays.Length; i++) if (Overlays[i] == g) return i;
            return g == new Guid("3af9b8d9-7c97-431d-ad78-34a8bfea439f") ? 2 : 1; // max performance counts as performance
        }

        public static bool SetPowerMode(int i) { return i >= 0 && i < Overlays.Length && PowerSetActiveOverlayScheme(Overlays[i]) == 0; }

        static uint? ReadIndex(bool ac, Guid sub, Guid setting)
        {
            IntPtr sp;
            if (PowerGetActiveScheme(IntPtr.Zero, out sp) != 0 || sp == IntPtr.Zero) return null;
            try
            {
                Guid scheme = (Guid)Marshal.PtrToStructure(sp, typeof(Guid));
                uint v;
                uint r = ac ? PowerReadACValueIndex(IntPtr.Zero, ref scheme, ref sub, ref setting, out v) : PowerReadDCValueIndex(IntPtr.Zero, ref scheme, ref sub, ref setting, out v);
                return r == 0 ? (uint?)v : null;
            }
            catch { return null; }
            finally { LocalFree(sp); }
        }

        // Minutes (0 = never), or -1 if unreadable.
        public static int ScreenOffMinutes(bool ac) { uint? v = ReadIndex(ac, SubVideo, VideoIdle); return v.HasValue ? (int)(v.Value / 60) : -1; }
        public static int SleepMinutes(bool ac) { uint? v = ReadIndex(ac, SubSleep, StandbyIdle); return v.HasValue ? (int)(v.Value / 60) : -1; }
        public static bool SetScreenOff(bool ac, int min) { return Powercfg("/change monitor-timeout-" + (ac ? "ac " : "dc ") + min); }
        public static bool SetSleep(bool ac, int min) { return Powercfg("/change standby-timeout-" + (ac ? "ac " : "dc ") + min); }

        // Battery Saver's "turn on automatically at" level (percent, 0 = never), or -1 if this PC doesn't expose it.
        public static int BatterySaverLevel() { uint? v = ReadIndex(false, SubEnergy, BattThreshold); return v.HasValue ? (int)v.Value : -1; }

        public static bool SetBatterySaverLevel(int percent)
        {
            return Powercfg("/setdcvalueindex SCHEME_CURRENT SUB_ENERGYSAVER ESBATTTHRESHOLD " + percent) && Powercfg("/setactive SCHEME_CURRENT");
        }

        public static bool BatterySaverOn() { PowerStatus s; return GetSystemPowerStatus(out s) && (s.Saver & 1) != 0; }

        public static bool Powercfg(string args)
        {
            try
            {
                var psi = new ProcessStartInfo("powercfg.exe", args) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
                using (Process p = Process.Start(psi))
                {
                    p.StandardOutput.ReadToEnd(); p.StandardError.ReadToEnd();
                    return p.WaitForExit(10000) && p.ExitCode == 0;
                }
            }
            catch { return false; }
        }

        // ---- wallpaper ----
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool SystemParametersInfo(int action, int param, string value, int flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool SystemParametersInfo(int action, int param, StringBuilder value, int flags);

        public static string GetWallpaper()
        {
            var sb = new StringBuilder(520);
            return SystemParametersInfo(0x73, 520, sb, 0) ? sb.ToString() : "";
        }

        public static bool SetWallpaper(string path) { return SystemParametersInfo(0x14, 0, path, 3); } // persisted + broadcast

        public static readonly string[] StyleNames = { "Fill", "Fit", "Stretch", "Tile", "Center", "Span" };
        static readonly string[][] StyleValues = { new[] { "10", "0" }, new[] { "6", "0" }, new[] { "2", "0" }, new[] { "0", "1" }, new[] { "0", "0" }, new[] { "22", "0" } };

        public static int StyleIndex()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop"))
                {
                    string s = Convert.ToString(k.GetValue("WallpaperStyle", "10")), t = Convert.ToString(k.GetValue("TileWallpaper", "0"));
                    for (int i = 0; i < StyleValues.Length; i++) if (StyleValues[i][0] == s && StyleValues[i][1] == t) return i;
                }
            }
            catch (Exception ignoredEx) { DockLog.Swallowed(ignoredEx); }
            return 0;
        }

        public static void WriteStyle(int i)
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop", true))
            {
                k.SetValue("WallpaperStyle", StyleValues[i][0], RegistryValueKind.String);
                k.SetValue("TileWallpaper", StyleValues[i][1], RegistryValueKind.String);
            }
        }

        public static bool SetStyle(int i)
        {
            try
            {
                WriteStyle(i);
                string cur = GetWallpaper();
                return cur.Length == 0 || SetWallpaper(cur); // re-apply so the new style takes effect
            }
            catch { return false; }
        }
    }

    // The list behind a SetPicker, drawn like a macOS pop-up menu: rounded glass, soft shadow, a check on the current
    // choice, accent highlight. Never takes focus; the settings window forwards arrows, Return and Esc to it.
    sealed class SetPopup : Form
    {
        // M: transparent margin that holds the shadow. All in design pixels times the Settings scale.
        static int RowH { get { return SetUi.S(28); } }
        static int Pad { get { return SetUi.S(5); } }
        static int Radius { get { return SetUi.S(13); } }
        static int M { get { return SetUi.S(22); } }
        static int S(float v) { return SetUi.S(v); }
        static float F(float v) { return SetUi.F(v); }

        public static SetPopup Current;
        public readonly Control Owner_;
        readonly string[] options;
        readonly int selected;
        readonly Action<int> picked;
        readonly Rectangle menu; // screen rectangle of the glass itself
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 15 };
        readonly Stopwatch clock = Stopwatch.StartNew();
        Surface surface;
        Bitmap backdrop;
        int hover;
        Point lastMouse;
        bool wasDown, closing, shownFully;

        readonly Image[] icons; // optional, one per option (entries may be null)

        public static void Open(Control owner, Rectangle button, string[] options, int selected, Action<int> picked, Image[] icons = null)
        {
            if (Current != null) Current.Close();
            Current = new SetPopup(owner, button, options, selected, picked, icons);
            Current.Show(owner.FindForm()); // owned: always above the settings window
        }

        public static void Dismiss() { if (Current != null) Current.FadeOut(); }

        SetPopup(Control owner, Rectangle button, string[] options, int selected, Action<int> picked, Image[] icons)
        {
            this.icons = icons;
            Owner_ = owner;this.options = options; this.selected = selected; this.picked = picked;
            SetStyle(ControlStyles.Selectable, false);
            hover = selected;
            lastMouse = Cursor.Position;
            int textW = 0;
            foreach (string o in options) textW = Math.Max(textW, SetText.MeasureText(o, Typography.Secondary(), new Size(int.MaxValue, RowH), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width);
            int w = Math.Max(button.Width + S(8), textW + S(62) + (icons == null ? 0 : S(24))), h =options.Length * RowH + 2 * Pad;
            Rectangle area = Screen.FromRectangle(button).WorkingArea;
            // As on macOS, the current choice sits over the button; the list is then kept on screen.
            int x = Math.Max(area.Left + S(6), Math.Min(button.Right + S(4) - w, area.Right - w - S(6)));
            int y = button.Top + button.Height / 2 - (Pad + Math.Max(0, selected) * RowH + RowH / 2);
            y = Math.Max(area.Top + S(6), Math.Min(y, area.Bottom - h - S(6)));
            menu = new Rectangle(x, y, w, h);
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Bounds = Rectangle.Inflate(menu, M, M);
            timer.Tick += (s, e) => Poll();
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x80000 | 0x80 | 0x08000000 | 0x8; // layered, tool window, no-activate, topmost (the TopMost property would activate it and close the list)
                return cp;
            }
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        // A click must not give the list the focus: that deactivates Settings, which closes the list before the click is
        // finished, so nothing gets picked. (The form is also not selectable, or WinForms focuses it on mouse down.)
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x21) { m.Result = (IntPtr)3; return; } // WM_MOUSEACTIVATE: MA_NOACTIVATE
            base.WndProc(ref m);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (!LiveBlur.On) try
            {
                // Blurred snapshot of what is behind the list, taken before it becomes visible.
                using (var shot = new Bitmap(menu.Width, menu.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb))
                {
                    using (Graphics g = Graphics.FromImage(shot)) g.CopyFromScreen(menu.Location, Point.Empty, menu.Size);
                    backdrop = GlassPanel.BlurBitmap(shot, 16);
                }
            }
            catch { backdrop = null; }
            surface = new Surface(Width, Height);
            Redraw();
            timer.Start();
            StartFader();
        }

        int RowAt(Point screen)
        {
            if (!menu.Contains(screen)) return -1;
            int i = (screen.Y - menu.Top - Pad) / RowH;
            return screen.Y >= menu.Top + Pad && i < options.Length ? i : -1;
        }

        void Poll()
        {
            Point p = Cursor.Position;
            if (p != lastMouse)
            {
                lastMouse = p;
                int i = RowAt(p);
                if (i != hover) { hover = i; Redraw(); }
            }
            bool down = (Win32.GetAsyncKeyState(0x01) & 0x8000) != 0 || (Win32.GetAsyncKeyState(0x02) & 0x8000) != 0;
            if (down && !wasDown && !menu.Contains(p)) FadeOut();
            wasDown = down;
        }

        FrameTimer fader; // fade frames follow the monitor refresh rate; the 15 ms timer only watches the mouse

        void StartFader()
        {
            if (fader == null) { fader = new FrameTimer(this); fader.Tick += (s, e) => FadeFrame(); Disposed += (s, e) => fader.Dispose(); }
            fader.Start();
        }

        void FadeFrame()
        {
            if (IsDisposed || surface == null) return;
            double t = clock.Elapsed.TotalMilliseconds;
            if (closing) { if (t >= 90) { fader.Stop(); Close(); } else surface.Present(Handle, Left, Top, (byte)(255 * (1 - t / 90))); }
            else if (!shownFully) { shownFully = t >= 110; surface.Present(Handle, Left, Top, Opacity255()); } // always ends on a fully opaque frame, however late the tick
            else fader.Stop();
        }

        byte Opacity255() { double k = Math.Min(1, clock.Elapsed.TotalMilliseconds / 110); return (byte)(255 * (1 - Math.Pow(1 - k, 3))); }

        PressFx fx;
        PressFx Fx
        {
            get
            {
                if (fx == null)
                {
                    fx = new PressFx(this, p =>
                    {
                        int i = closing ? -1 : RowAt(PointToScreen(Point.Round(p)));
                        return i < 0 ? (RectangleF?)null : new RectangleF(M + Pad, M + Pad + i * RowH, menu.Width - 2 * Pad, RowH);
                    }, () => { if (!closing) Redraw(); }) { AlwaysHand = true, Radii = r => Radius - Pad };
                    Disposed += (s, e) => fx.Dispose();
                }
                return fx;
            }
        }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); Fx.Move(e.Location); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) Fx.Down(e.Location); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Fx.Leave(); }

        void FadeOut() { if (closing) return; closing = true; clock.Restart(); StartFader(); }

        void Pick(int i)
        {
            Close();
            if (i >= 0 && i < options.Length) picked(i);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            int i = RowAt(PointToScreen(e.Location));
            if (!closing && e.Button == MouseButtons.Left && i >= 0) Pick(i);
        }

        // Keyboard while the list is open. Returns true when the key was used.
        public bool Key(Keys k)
        {
            if (closing) return false;
            if (k == Keys.Escape) FadeOut();
            else if (k == Keys.Up || k == Keys.Down)
            {
                int n = options.Length;
                hover = hover < 0 ? (k == Keys.Down ? 0 : n - 1) : Math.Max(0, Math.Min(n - 1, hover + (k == Keys.Down ? 1 : -1)));
                Redraw();
            }
            else if (k == Keys.Enter || k == Keys.Space) { if (hover >= 0) Pick(hover); else FadeOut(); }
            else return false;
            return true;
        }

        void Redraw()
        {
            if (surface == null) return;
            bool dark = SetUi.Dark;
            var glass = new RectangleF(M + 0.5f, M + 0.5f, menu.Width - 1, menu.Height - 1);
            using (Graphics g = surface.Begin())
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Typography.Prepare(g);
                using (var path = SetUi.Round(glass, Radius))
                {
                    GraphicsState state = g.Save();
                    g.SetClip(path, CombineMode.Exclude);
                    for (int i = 16; i >= 1; i--)
                    {
                        float d = F(i);
                        RectangleF s = glass; s.Inflate(d, d); s.Offset(0, F(5));
                        using (var sp = SetUi.Round(s, Radius + d))
                        using (var b = new SolidBrush(Color.FromArgb(dark ? 7 : 3, 0, 0, 0))) g.FillPath(b, sp);
                    }
                    g.Restore(state);
                    if (backdrop != null)
                        using (var tex = new TextureBrush(backdrop, WrapMode.TileFlipXY))
                        {
                            tex.TranslateTransform(M, M);
                            g.FillPath(tex, path);
                        }
                    int ta = backdrop != null ? 218 : LiveBlur.On ? 190 : 255;
                    Color tint = dark ? Color.FromArgb(ta, 44, 44, 49) : Color.FromArgb(ta, 250, 250, 252);
                    using (var b = new SolidBrush(tint)) g.FillPath(b, path);
                    using (var p = new Pen(dark ? Color.FromArgb(52, 255, 255, 255) : Color.FromArgb(38, 0, 0, 0))) g.DrawPath(p, path);
                }
                using (var middle = new StringFormat { LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
                    for (int i = 0; i < options.Length; i++)
                    {
                        var row = new RectangleF(M + Pad, M + Pad + i * RowH, menu.Width - 2 * Pad, RowH);
                        bool hot = i == hover;
                        if (hot)
                            using (var hp = SetUi.Round(row, Radius - Pad))
                            using (var b = new SolidBrush(SetUi.Accent)) g.FillPath(b, hp);
                        Color fg = hot ? Color.White : SetUi.Text;
                        if (i == selected)
                            using (var p = new Pen(fg, F(1.8f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                            {
                                float cx = row.Left + F(13), cy = row.Top + row.Height / 2f;
                                g.DrawLines(p, new[] { new PointF(cx - F(4.5f), cy + F(0.5f)), new PointF(cx - F(1.5f), cy + F(3.5f)), new PointF(cx + F(4.5f), cy - F(4f)) });
                            }
                        if (icons != null && icons[i] != null) g.DrawImage(icons[i], row.Left + F(24), row.Top + (row.Height - F(18)) / 2, F(18), F(18));
                        float lead = F(icons == null ? 24 : 48);
                        using (var b = new SolidBrush(fg)) g.DrawStringAA(options[i], Typography.Secondary(), b, new RectangleF(row.Left + lead, row.Top, row.Width - lead - F(2), row.Height), middle);
                    }
            }
            LiveBlur.Set(this, new GlassShape(new RectangleF(M + 0.5f, M + 0.5f, menu.Width - 1, menu.Height - 1), Radius));
            if (fx != null) fx.Apply(surface, 1, new Rectangle(0, 0, Width, Height));
            surface.Present(Handle, Left, Top, shownFully || closing ? (byte)255 : Opacity255());
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            timer.Stop();
            if (Current == this) Current = null;
            if (Owner_ != null && !Owner_.IsDisposed) Owner_.Invalidate();
            base.OnFormClosed(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { timer.Dispose(); if (surface != null) surface.Dispose(); if (backdrop != null) backdrop.Dispose(); surface = null; backdrop = null; }
            base.Dispose(disposing);
        }
    }

    // macOS pop-up button: a capsule with the current choice and up/down chevrons; opens a SetPopup.
    sealed class SetPicker : Control
    {
        string[] options = new string[0];
        int index;
        bool hover, closedByPress;
        public event Action<int> Changed;

        public SetPicker()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor | ControlStyles.ResizeRedraw, true);
            BackColor = Color.Transparent;
            Size = new Size(SetUi.S(210), SetUi.S(30));
        }

        static int S(float v) { return SetUi.S(v); }
        static float F(float v) { return SetUi.F(v); }

        public string[] Options { get { return options; } set { options = value ?? new string[0]; Invalidate(); } }
        public int Index { get { return index; } set { index = value; Invalidate(); } }
        public Image[] Icons; // optional, one per option
        Image IconAt { get { return Icons != null && index >= 0 && index < Icons.Length ? Icons[index] : null; } }

        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; Invalidate(); }

        // A second press on the button closes its open list instead of reopening it.
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            closedByPress = SetPopup.Current != null && SetPopup.Current.Owner_ == this;
            if (closedByPress) SetPopup.Dismiss();
        }

        Rectangle Capsule()
        {
            string text = index >= 0 && index < options.Length ? options[index] : "";
            int tw = SetText.MeasureText(text, Typography.Secondary(), new Size(int.MaxValue, Height), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width;
            int w = Math.Min(Width, Math.Max(S(64), tw + S(46) + (IconAt == null ? 0 : S(24))));
            return new Rectangle(Width - w, (Height - S(28)) / 2, w, S(28));
        }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            if (closedByPress) { closedByPress = false; return; }
            if (!Enabled || options.Length == 0) return;
            SetPopup.Open(this, RectangleToScreen(Capsule()), options, index, n => { if (IsDisposed) return; index = n; Invalidate(); if (Changed != null) Changed(n); }, Icons);
            Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && SetPopup.Current != null && SetPopup.Current.Owner_ == this) SetPopup.Current.Close();
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            bool dark = SetUi.Dark, lit = Enabled && (hover || (SetPopup.Current != null && SetPopup.Current.Owner_ == this));
            Rectangle c = Capsule();
            var r = new RectangleF(c.X + 0.5f, c.Y + 0.5f, c.Width - 1, c.Height - 1);
            using (var path = SetUi.Round(r, r.Height / 2))
            {
                Color fill = dark ? Color.FromArgb(lit ? 40 : 22, 255, 255, 255) : (lit ? Color.FromArgb(238, 238, 242) : Color.White);
                using (var b = new SolidBrush(fill)) g.FillPath(b, path);
                using (var p = new Pen(dark ? Color.FromArgb(30, 255, 255, 255) : Color.FromArgb(32, 0, 0, 0))) g.DrawPath(p, path);
            }
            string text = index >= 0 && index < options.Length ? options[index] : "";
            Color fg = Enabled ? SetUi.Text : SetUi.Dim;
            int lead = IconAt == null ? 0 : S(24);
            if (lead > 0) g.DrawImage(IconAt, c.X + F(10), c.Y + (c.Height - F(18)) / 2, F(18), F(18));
            SetText.DrawText(g, text, Typography.Secondary(), new Rectangle(c.X + S(12) + lead, c.Y, c.Width - S(42) - lead, c.Height),fg, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            float cx = c.Right - F(14), cy = c.Y + c.Height / 2f;
            using (var b = new SolidBrush(dark ? Color.FromArgb(34, 255, 255, 255) : Color.FromArgb(18, 0, 0, 0))) g.FillEllipse(b, cx - F(10), cy - F(10), F(20), F(20));
            using (var pen = new Pen(fg, F(1.5f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                g.DrawLines(pen, new[] { new PointF(cx - F(3.2f), cy - F(2)), new PointF(cx, cy - F(5.2f)), new PointF(cx + F(3.2f), cy - F(2)) });
                g.DrawLines(pen, new[] { new PointF(cx - F(3.2f), cy + F(2)), new PointF(cx, cy + F(5.2f)), new PointF(cx + F(3.2f), cy + F(2)) });
            }
        }
    }

    interface IFlowGrid { int HeightFor(int width); }

    // Wallpaper thumbnails with a name under each; the picked one gets an accent ring.
    sealed class SetWallGrid : Control, IFlowGrid
    {
        public sealed class Cell { public string Title; public Bitmap Thumb; public int Badge = WallBadge.None; }
        static int TW { get { return SetUi.S(164); } }
        static int TH { get { return SetUi.S(103); } }
        static int Gap { get { return SetUi.S(14); } }
        static int LabelH { get { return SetUi.S(22); } }
        public readonly List<Cell> Cells = new List<Cell>();
        public int Selected = -1;
        public event Action<int> Picked;
        public event Action<int, Point> Asked; // right-click: the tile and where, in screen pixels
        int hover = -1;

        public SetWallGrid()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor | ControlStyles.ResizeRedraw, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
        }

        int PerRow(int width) { return Math.Max(1, (width + Gap) / (TW + Gap)); }

        public int HeightFor(int width)
        {
            int per = PerRow(width), rows = Math.Max(1, (Cells.Count + per - 1) / per);
            return rows * (TH + LabelH + Gap) - Gap + SetUi.S(8);
        }

        Rectangle Rect(int i)
        {
            int per = PerRow(Width);
            int m = SetUi.S(4);
            return new Rectangle(m + (i % per) * (TW + Gap), m + (i / per) * (TH + LabelH + Gap), TW, TH);
        }

        int IndexAt(Point p) { for (int i = 0; i < Cells.Count; i++) if (Rect(i).Contains(p)) return i; return -1; }

        // Each tile (picture, rounded corners, badge) is scaled once and then only copied: scaling fifty pictures on
        // every repaint made the page stutter. The copy is replaced when the badge changes.
        sealed class Art { public int Badge; public Bitmap Picture; }
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Bitmap, Art> arts = new System.Runtime.CompilerServices.ConditionalWeakTable<Bitmap, Art>();
        static Bitmap TileArt(Bitmap thumb, int badge)
        {
            Art art = arts.GetValue(thumb, k => new Art());
            if (art.Picture != null && art.Badge == badge && art.Picture.Width == TW && art.Picture.Height == TH) return art.Picture;
            var done = new Bitmap(TW, TH, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (var flat = new Bitmap(TW, TH, System.Drawing.Imaging.PixelFormat.Format32bppPArgb))
            {
                var all = new Rectangle(0, 0, TW, TH);
                using (var g = Graphics.FromImage(flat))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.DrawImage(thumb, all);
                    if (badge != WallBadge.None) WallBadge.Draw(g, all, badge);
                }
                using (var g = Graphics.FromImage(done))
                using (var brush = new TextureBrush(flat))
                using (var path = SetUi.Round(new RectangleF(0, 0, TW, TH), SetUi.F(9)))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.FillPath(brush, path);
                }
            }
            if (art.Picture != null) art.Picture.Dispose();
            art.Picture = done; art.Badge = badge;
            return done;
        }

        void InvalidateTile(int i) { if (i >= 0) { Rectangle r = Rect(i); r.Inflate(SetUi.S(5), SetUi.S(5)); Invalidate(r); } }
        void Hover(int i) { if (i == hover) return; InvalidateTile(hover); hover = i; InvalidateTile(hover); }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); Hover(IndexAt(e.Location)); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Hover(-1); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            int i = IndexAt(e.Location);
            if (i < 0) return;
            if (e.Button == MouseButtons.Left && Picked != null) Picked(i);
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            int i = IndexAt(e.Location);
            if (i >= 0 && e.Button == MouseButtons.Right && Asked != null) Asked(i, PointToScreen(e.Location));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            for (int i = 0; i < Cells.Count; i++)
            {
                Rectangle r = Rect(i);
                int m = SetUi.S(4);
                if (!e.ClipRectangle.IntersectsWith(new Rectangle(r.X - m, r.Y - m, r.Width + 2 * m, r.Height + LabelH + 2 * m))) continue;
                if (Cells[i].Thumb != null) g.DrawImageUnscaled(TileArt(Cells[i].Thumb, Cells[i].Badge), r.X, r.Y);
                if (i == Selected)
                    using (var p = new Pen(SetUi.Accent, SetUi.F(3f)))
                    using (var ring = SetUi.Round(new RectangleF(r.X - SetUi.F(2), r.Y - SetUi.F(2), r.Width + SetUi.F(4), r.Height + SetUi.F(4)), SetUi.F(11))) g.DrawPath(p, ring);
                else
                    using (var p = new Pen(i == hover ? SetUi.Dim : SetUi.CardLine, Math.Max(1f, SetUi.F(1f))))
                    using (var path = SetUi.Round(new RectangleF(r.X, r.Y, r.Width, r.Height), SetUi.F(9))) g.DrawPath(p, path);
                SetText.DrawText(g, Cells[i].Title, Typography.Caption(), new Rectangle(r.X, r.Bottom + SetUi.S(3), r.Width, LabelH - SetUi.S(3)), i == Selected ? SetUi.Text : SetUi.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            }
        }
    }

    sealed partial class SetSide : Control
    {
        public sealed class Item
        {
            public string Key, Name, Glyph;
            public Color Color;
            public int Kind; // 0 page, 1 separator, 2 profile, 3 section label
        }

        public readonly List<Item> All = new List<Item>();
        List<Item> shown = new List<Item>();
        public string Selected;
        int hover = -1, off;
        public event Action<string> Picked;
        string iconFont;
        struct InkFit { public float Size; public Point Off; }
        static readonly Dictionary<string, InkFit> inkFits = new Dictionary<string, InkFit>();

        // Icon glyphs differ in drawn size and sit off the font's line box. Scale each so its visible pixels span ~13px
        // of the 24px plate, and shift it so those pixels are centred.
        static InkFit FitGlyph(string glyph, string fontName)
        {
            InkFit fit;
            if (inkFits.TryGetValue(glyph, out fit)) return fit;
            fit = new InkFit { Size = 9f };
            try
            {
                float size = 9f;
                for (int pass = 0; pass < 2; pass++)
                {
                    using (var font = new Font(Typography.SystemFamily(fontName), size))
                    using (var bmp = new Bitmap(40, 40))
                    {
                        using (Graphics bg = Graphics.FromImage(bmp))
                        {
                            bg.Clear(Color.Black);
                            TextRenderer.DrawText(bg, glyph, font, new Rectangle(0, 0, 40, 40), Color.White, Color.Black, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                        }
                        int minX = 40, minY = 40, maxX = -1, maxY = -1;
                        for (int y = 0; y < 40; y++)
                            for (int x = 0; x < 40; x++)
                                if (bmp.GetPixel(x, y).R > 90)
                                {
                                    if (x < minX) minX = x; if (x > maxX) maxX = x;
                                    if (y < minY) minY = y; if (y > maxY) maxY = y;
                                }
                        if (maxX < 0) break;
                        int dim = Math.Max(maxX - minX + 1, maxY - minY + 1);
                        if (pass == 0) { size = Math.Max(7f, Math.Min(13f, size * 13f / dim)); continue; }
                        fit.Size = size;
                        fit.Off = new Point((int)Math.Round(20.0 - (minX + maxX + 1) / 2.0), (int)Math.Round(20.0 - (minY + maxY + 1) / 2.0));
                    }
                }
            }
            catch (Exception ignoredEx) { DockLog.Swallowed(ignoredEx); }
            inkFits[glyph] = fit;
            return fit;
        }

        public SetSide()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = SetUi.Side;
            iconFont = SetUi.IconFont;
            bar = new OverlayScrollbar(Total, () => Height, () => off, (to, glide) =>
            {
                int n = (int)Math.Round(Math.Max(0, Math.Min(Math.Max(0, Total() - Height), to)));
                if (glide) { GlideTo(n); return; }
                Halt(off);
                ShowOffset(n);
            });
            Controls.Add(bar);
        }

        readonly OverlayScrollbar bar;
        void ShowOffset(int n) { if (n != off) { off = n; scrollInval = true; Invalidate(); scrollInval = false; Update(); bar.Poke(); } }
        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (bar == null) return;
            bar.SetBounds(Width - SetUi.S(13), 0, SetUi.S(12), Height);
            int max = Math.Max(0, Total() - Height); // a taller window must not leave blank space under the last item
            if (Moving || off > max) { Halt(Math.Max(0, Math.Min(off, max))); Invalidate(); }
            bar.Sync();
        }

        // keys == null shows everything; otherwise only those pages, each under its section label.
        public void Filter(ICollection<string> keys)
        {
            if (keys != null && !filtered) unfilteredOff = off;
            int to = keys != null ? 0 : filtered ? unfilteredOff : off;
            filtered = keys != null;
            if (keys == null) shown = new List<Item>(All);
            else
            {
                shown = new List<Item>();
                Item label = null;
                foreach (Item i in All)
                {
                    if (i.Kind == 3) label = i;
                    else if (i.Kind == 0 && keys.Contains(i.Key))
                    {
                        if (label != null) { shown.Add(label); label = null; }
                        shown.Add(i);
                    }
                }
            }
            Halt(Math.Max(0, Math.Min(Math.Max(0, Total() - Height), to)));
            Invalidate();
            bar.Reset();
        }

        bool filtered; int unfilteredOff;

        // Moves the list only as far as needed to show a page's row.
        public void Reveal(string key)
        {
            int top = 0;
            foreach (Item i in shown)
            {
                int h = HeightOf(i);
                if (i.Key == key && Height > h)
                {
                    int n = top < off ? top : Math.Max(off, top + h - Height);
                    if (n == off) return;
                    Halt(n);
                    Invalidate(); bar.Poke();
                    return;
                }
                top += h;
            }
        }

        static int HeightOf(Item i)
        {
            switch (i.Kind) { case 0: return SetUi.S(34); case 1: return SetUi.S(22); case 2: return SetUi.S(64); default: return SetUi.S(32); }
        }

        static int S(float v) { return SetUi.S(v); }
        static float F(float v) { return SetUi.F(v); }

        int Total() { int t = 0; foreach (Item i in shown) t += HeightOf(i); return t + S(8); }
        public static bool BenchOn; public static readonly List<double> BGap = new List<double>(), BPaint = new List<double>();
        public int BenchTotal { get { return Total(); } }

        int IndexAt(int y)
        {
            y += off;
            int top = 0;
            for (int i = 0; i < shown.Count; i++)
            {
                int h = HeightOf(shown[i]);
                if (y >= top && y < top + h) return i;
                top += h;
            }
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (Moving) return; // a hover change redraws the whole list: not in the middle of a scroll
            int i = IndexAt(e.Y);
            bool hand = i >= 0 && (shown[i].Kind == 0 || shown[i].Kind == 2);
            if (i >= 0 && shown[i].Kind != 0) i = -1;
            Cursor = hand ? Cursors.Hand : Cursors.Default;
            if (i != hover) { hover = i; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (hover != -1) { hover = -1; Invalidate(); } }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (Moving) { Halt(Math.Max(0, Math.Min(Math.Max(0, Total() - Height), off))); bar.Sync(); } // a click stops the glide
            int i = IndexAt(e.Y);
            if (i >= 0 && shown[i].Kind == 2) { Selected = "profile"; Invalidate(); if (Picked != null) Picked(Selected); return; }
            if (i < 0 || shown[i].Kind != 0) return;
            Selected = shown[i].Key;
            Invalidate();
            if (Picked != null) Picked(Selected);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var psw = System.Diagnostics.Stopwatch.StartNew();
            int w = Math.Max(1, Width), h = Math.Max(1, Total());
            if (Moving)
            {
                lock (motion)
                {
                    if (cacheDirty) TakeFilm(); // something on the list changed while it moves
                    IntPtr dc = e.Graphics.GetHdc();
                    try { Blit(dc); } finally { e.Graphics.ReleaseHdc(dc); }
                }
                return;
            }
            EnsureCache(w, h);
            e.Graphics.Clear(SetUi.Side);
            e.Graphics.DrawImageUnscaled(cache, 0, -off);
            PaintSelection(e.Graphics);
            if (BenchOn) BPaint.Add(psw.Elapsed.TotalMilliseconds);
        }

        void EnsureCache(int w, int h)
        {
            if (cache != null && !cacheDirty && cache.Width == w && cache.Height == h) return;
            if (cache != null && (cache.Width != w || cache.Height != h)) { cache.Dispose(); cache = null; }
            if (cache == null) cache = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
            using (Graphics cg = Graphics.FromImage(cache)) PaintList(cg);
            cacheDirty = false;
        }

        // The whole list is drawn once into a bitmap and only re-drawn when something changes (hover, selection, filter,
        // theme); scrolling just blits it, so a frame costs well under one refresh interval.
        Bitmap cache; bool cacheDirty = true, scrollInval;
        protected override void OnInvalidated(InvalidateEventArgs e) { if (!scrollInval) cacheDirty = true; base.OnInvalidated(e); }
        protected override void Dispose(bool disposing) { if (disposing) { lock (motion) { if (vsync != null) { vsync.Dispose(); vsync = null; } FreeFilm(); } } if (disposing && cache != null) { cache.Dispose(); cache = null; } base.Dispose(disposing); }

        // The blue selection is painted over the cached list, so choosing a row doesn't redraw the list.
        // It appears on the new row at once, as in System Settings: no travel between rows.
        void PaintSelection(Graphics g)
        {
            int y = -off;
            foreach (Item i in shown)
            {
                int h = HeightOf(i);
                if (i.Kind == 0 && i.Key == Selected)
                {
                    // Pill and text are drawn on a real GDI surface: ClearType drawn straight into a bitmap blends
                    // against near-black and leaves a dark stroke around the white letters on blue.
                    using (var buffer = BufferedGraphicsManager.Current.Allocate(g, new Rectangle(0, y, Width, h)))
                    {
                        Graphics b2 = buffer.Graphics;
                        using (var back = new SolidBrush(SetUi.Side)) b2.FillRectangle(back, 0, y, Width, h);
                        b2.SmoothingMode = SmoothingMode.AntiAlias;
                        using (var path = SetUi.Round(new RectangleF(F(10), y + F(1), Width - F(20), h - F(2)), F(8)))
                        using (var b = new SolidBrush(Color.FromArgb(59, 130, 246))) b2.FillPath(b, path);
                        PaintRow(b2, i, y, h, true);
                        buffer.Render(g);
                    }
                    return;
                }
                y += h;
            }
        }

        void PaintList(Graphics g)
        {
            g.Clear(SetUi.Side);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            const TextFormatFlags f = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.Left;
            int y = 0;
            for (int idx = 0; idx < shown.Count; idx++)
            {
                Item it = shown[idx];
                int h = HeightOf(it);
                if (it.Kind == 1)
                {
                    using (var p = new Pen(SetUi.SepLine)) g.DrawLine(p, S(16), y + h / 2, Width - S(16), y + h / 2);
                }
                else if (it.Kind == 3)
                {
                    SetText.DrawText(g, it.Name, Typography.Label(), new Rectangle(S(18), y, Width - S(24), h - S(4)), SetUi.Dim, (f & ~TextFormatFlags.VerticalCenter) | TextFormatFlags.Bottom);
                }
                else if (it.Kind == 2)
                {
                    Avatars.Draw(g, new Rectangle(S(14), y + S(12), S(42), S(42)));
                    SetText.DrawText(g, it.Name, Typography.Heading(), new Rectangle(S(68), y + S(12), Width - S(74), S(24)), SetUi.Text, f);
                    SetText.DrawText(g, it.Key, Typography.Caption(), new Rectangle(S(68), y + S(35), Width - S(74), S(22)), SetUi.Dim, f);
                }
                else
                {
                    if (idx == hover && it.Key != Selected)
                        using (var path = SetUi.Round(new RectangleF(F(10), y + F(1), Width - F(20), h - F(2)), F(7)))
                        using (var b = new SolidBrush(SetUi.HoverFill))
                            g.FillPath(b, path);
                    PaintRow(g, it, y, h, false); // the selection pill is painted over this
                }
                y += h;
            }
        }

        void PaintRow(Graphics g, Item it, int y, int h, bool sel)
        {
            const TextFormatFlags f = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.Left;
            var icon = new RectangleF(F(17), y + (h - F(22)) / 2f, F(22), F(22));
            bool drawnIcon = SideIcons.Draw(g, it.Key, icon, it.Glyph, iconFont);
            if (!drawnIcon)
            using (var path = SetUi.Round(icon, F(6.5f)))
            using (var b = new SolidBrush(SetUi.Tile(it.Color))) g.FillPath(b, path);
            if (drawnIcon) { }
            else if (iconFont != null && it.Glyph.Length == 1 && it.Glyph[0] >= 0xE000)
            {
                InkFit fit = FitGlyph(it.Glyph, iconFont);
                using (var font = new Font(iconFont, fit.Size))
                {
                    Rectangle gr = Rectangle.Round(icon);
                    gr.Offset(fit.Off.X, fit.Off.Y);
                    SetText.DrawText(g, it.Glyph, font, gr, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                }
            }
            else
            {
                string letter = it.Name.Substring(0, 1);
                SetText.DrawText(g, letter, Typography.Text(8.5f, Weight.Semibold), Rectangle.Round(icon), Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
            SetText.DrawText(g, it.Name, Typography.Text(10.5f, Weight.Medium), new Rectangle(S(47), y, Width - S(57), h), sel ? Color.White : SetUi.Text, f);
        }
    }

    // ---------- the window ----------

    // Panel that composes its children off-screen and presents them once, so moving it while scrolling doesn't flicker.
    sealed class SmoothPanel : Panel
    {
        public SmoothPanel() { DoubleBuffered = true; SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true); }
    }

}
