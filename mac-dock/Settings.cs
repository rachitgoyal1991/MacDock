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
    sealed partial class SettingsForm : Form, IMessageFilter
    {
        // Layout in design pixels (125%) times SetUi.K, so the window keeps its proportions on any display scale.
        const int Grip = 0;
        static int W { get { return SetUi.S(960); } }
        static int H { get { return SetUi.S(680); } }
        static int SideW { get { return SetUi.S(300); } }
        static int TopH { get { return SetUi.S(60); } }
        static new int Margin { get { return SetUi.S(30); } }
        static int PillY { get { return SetUi.S(17); } }
        static int PillH { get { return SetUi.S(28); } }
        static int SideTop { get { return PillY + PillH + SetUi.S(10); } } // search bar shares the back/forward pill's row

        static SettingsForm instance;

        // The first open used to pay for compiling the window's code and loading its fonts and icons. Do that once, shortly after
        // the dock starts: build a window, paint it into a bitmap and drop it. It is never shown.
        public static void PrewarmSoon(int ms)
        {
            var t = new System.Windows.Forms.Timer { Interval = ms };
            t.Tick += (s, e) => { if (!Warmup.Calm) { t.Interval = Warmup.RetryMs; return; } t.Dispose(); Prewarm(); Warmup.Done(); };
            t.Start();
        }

        static void Prewarm()
        {
            if (instance != null && !instance.IsDisposed) return;
            WarmInBackground(); // compile the page code and load the wallpaper previews meanwhile
            try
            {
                var sw = Stopwatch.StartNew();
                using (var f = new SettingsForm())
                {
                    try { using (var b = new Bitmap(f.Width, f.Height)) f.DrawToBitmap(b, new Rectangle(0, 0, b.Width, b.Height)); }
                    finally { Application.RemoveMessageFilter(f); f.captureTimer.Dispose(); }
                }
                Program.Slow("Settings prewarm", sw);
            }
            catch (Exception ex) { Program.Log(ex); }
        }

        public static void ShowSettings(string page = null)
        {
            try { ShowSettingsCore(page); }
            catch (Exception ex)
            {
                Program.Log("ShowSettings failed: " + ex);
                try { if (instance != null && !instance.IsDisposed) instance.Dispose(); } catch (Exception ignoredEx) { DockLog.Swallowed(ignoredEx); }
                instance = null;
                try { MacBox.Show("MacDock Settings could not open: " + ex.Message + "\r\nDetails are in dock.log. The dock keeps running.", "MacDock", MessageBoxButtons.OK, MessageBoxIcon.Warning); } catch (Exception ignoredEx) { DockLog.Swallowed(ignoredEx); }
            }
        }

        public static void CloseForTest() { try { if (instance != null && !instance.IsDisposed) instance.Close(); } catch (Exception ex) { Program.Log(ex); } }

        static void ShowSettingsCore(string page)
        {
            Program.Log("SET new"); Program.Mark = "SET new"; if (instance == null || instance.IsDisposed) instance = new SettingsForm(); Program.Log("SET ctor done");
            if (page != null) instance.GoTo(page, true);
            if (instance.Visible) { instance.Unminimize(); instance.Activate(); return; }
            // Build everything off-screen at opacity 0, let it paint fully, then fade in.
            instance.Opacity = 0;
            instance.fade = 0;
            instance.StartPosition = FormStartPosition.Manual;
            Rectangle av = instance.Avail(Screen.FromPoint(Cursor.Position));
            instance.Bounds = new Rectangle(av.Left + (av.Width - instance.Width) / 2, av.Top, instance.Width, av.Height + instance.FrameBorder());
            Program.Log("SET bounds"); instance.CreateControl(); Program.Log("SET created");
            instance.PerformLayout(); Program.Log("SET layout");
            instance.Show(); Program.Log("SET shown");
            instance.WindowState = FormWindowState.Normal;
            instance.Activate();
            instance.Update();
            var f = instance;
            Point home = f.Location;
            var sw = Stopwatch.StartNew();
            var t = new FrameTimer(f);
            t.Tick += (s, e) =>
            {
                if (f.IsDisposed || f.WindowState != FormWindowState.Normal) { t.Dispose(); if (!f.IsDisposed) f.SetFade(1); return; }
                double k = Math.Min(1.0, sw.ElapsedMilliseconds / 180.0), ease = 1 - Math.Pow(1 - k, 3);
                f.SetFade(ease);
                f.Location = new Point(home.X, home.Y + (int)Math.Round(10 * (1 - ease)));
                if (k >= 1.0) t.Dispose();
            };
            f.Location = new Point(home.X, home.Y + 10);
            t.Start();
        }

        bool fadingOut, fadedOut;

        // Fade out (~160ms) before really closing; timer is disposed afterwards.
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!fadedOut && Visible && WindowState == FormWindowState.Normal && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                if (fadingOut) return;
                fadingOut = true;
                double start = fade;
                var sw = Stopwatch.StartNew();
                var t = new FrameTimer(this);
                t.Tick += (s, ev) =>
                {
                    double k = Math.Min(1.0, sw.ElapsedMilliseconds / 160.0);
                    if (IsDisposed) { t.Dispose(); return; }
                    SetFade(start * (1 - k));
                    if (k >= 1.0) { t.Dispose(); fadedOut = true; Close(); }
                };
                t.Start();
                return;
            }
            base.OnFormClosing(e);
        }

        readonly SetSide side = new SetSide();
        readonly Panel viewport = new SmoothPanel();
        Panel body = new SmoothPanel(), shownBody; // body: page being built or shown; shownBody: the one on screen
        readonly TextBox search = new TextBox();
        readonly Panel searchHost = new Panel();
        Label searchHint;
        readonly List<Control> flow = new List<Control>();
        readonly List<string> history = new List<string>();
        int historyAt = -1;
        int scroll;
        string current = "general";
        bool searchPlaceholder = true;

        [DllImport("user32.dll")] static extern bool ReleaseCapture();
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);

        static readonly string[][] SystemPages =
        {
            // key, title, glyph, then label|uri pairs
            new[] { "sys-network", "Network & Bluetooth", "", "Wi-Fi|ms-settings:network-wifi", "Ethernet|ms-settings:network-ethernet", "VPN|ms-settings:network-vpn", "Bluetooth & devices|ms-settings:bluetooth", "Printers & scanners|ms-settings:printers", "Mouse|ms-settings:mousetouchpad", "Touchpad|ms-settings:devices-touchpad", "Typing|ms-settings:typing" },
            new[] { "sys-devices", "Devices", "", "Bluetooth & devices|ms-settings:bluetooth", "AutoPlay|ms-settings:autoplay" },
            new[] { "sys-notif", "Notifications & Focus", "", "Notifications|ms-settings:notifications", "Focus|ms-settings:quiethours" },
            new[] { "sys-display", "Display & Sound", "", "Display|ms-settings:display", "Night light|ms-settings:nightlight", "Sound|ms-settings:sound", "Multitasking|ms-settings:multitasking" },
            new[] { "sys-personal", "Personalization", "", "Background|ms-settings:personalization-background", "Colors|ms-settings:colors", "Themes|ms-settings:themes", "Lock screen|ms-settings:lockscreen", "Taskbar|ms-settings:taskbar" },
            new[] { "sys-access", "Accessibility", "", "Accessibility|ms-settings:easeofaccess" },
            new[] { "sys-privacy", "Privacy & Security", "", "Privacy & security|ms-settings:privacy", "Windows Security|windowsdefender:", "Location|ms-settings:privacy-location", "Camera|ms-settings:privacy-webcam", "Microphone|ms-settings:privacy-microphone" },
            new[] { "sys-power", "Power & Battery", "", "Battery|ms-settings:batterysaver", "Power & sleep|ms-settings:powersleep", "Storage|ms-settings:storagesense" },
            new[] { "sys-system", "Storage & System", "", "Storage|ms-settings:storagesense", "Multitasking|ms-settings:multitasking", "About|ms-settings:about" },
            new[] { "sys-input", "Keyboard, Mouse & Touchpad", "", "Typing|ms-settings:typing", "Mouse|ms-settings:mousetouchpad", "Touchpad|ms-settings:devices-touchpad" },
            new[] { "sys-apps", "Apps", "", "Installed apps|ms-settings:appsfeatures", "Default apps|ms-settings:defaultapps", "Startup apps|ms-settings:startupapps" },
            new[] { "sys-accounts", "Accounts", "", "Your info|ms-settings:yourinfo", "Sign-in options|ms-settings:signinoptions", "Email & accounts|ms-settings:emailandaccounts" },
            new[] { "sys-time", "Time & Language", "", "Date & time|ms-settings:dateandtime", "Language & region|ms-settings:regionlanguage" },
            new[] { "sys-update", "Windows Update", "", "Windows Update|ms-settings:windowsupdate", "Recovery|ms-settings:recovery" }
        };

        public SettingsForm()
        {
            SetUi.ForMonitor(Screen.FromPoint(Cursor.Position).Bounds);
            Program.Mark = "SET apply-theme"; SetUi.Apply(SetUi.WantDark()); Program.Mark = "SET form-props";
            Text = "MacDock Settings";
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = true; MinimizeBox = true;
            try { Icon = DockForm.LogoIcon(); ShowIcon = true; } catch (Exception ignoredEx) { DockLog.Swallowed(ignoredEx); }
            StartPosition = FormStartPosition.CenterScreen;
            ShowInTaskbar = true;
            TopMost = false; // behave like a normal window: goes behind other apps when they are clicked
            KeyPreview = true;
            DoubleBuffered = true;
            BackColor = SetUi.Content;
            Rectangle work = Screen.FromPoint(Cursor.Position).WorkingArea;
            int h = Math.Min(H, work.Height - SetUi.S(40));
            ClientSize = new Size(Math.Min(W, work.Width - SetUi.S(40)), h);
            MinimumSize = new Size(Math.Min(SetUi.S(720), work.Width), Math.Min(SetUi.S(480), work.Height));

            // Sidebar
            side.SetBounds(Grip, SideTop, SideW - Grip, h - SideTop - Grip);
            side.Picked += key => GoTo(key, true);
            Action repaintAvatar = () => OnUi(() => { foreach (var it in side.All) if (it.Kind == 2) { it.Name = ProfileName.Current(); it.Glyph = Avatars.Initial(); } side.Invalidate(); if (current == "profile") body.Invalidate(true); });
            Avatars.Changed += repaintAvatar; Disposed += (ds, de) => Avatars.Changed -= repaintAvatar;
            Program.Mark = "SET sidebar-items"; AddSidebarItems(); Program.Mark = "SET sidebar-added";
            Controls.Add(side);

            // Same width as the sidebar selection; magnifier on the icon column, text on the row-label column.
            searchHost.SetBounds(SetUi.S(10), PillY, SideW - SetUi.S(20), PillH);
            searchHost.BackColor = SetUi.Side;
            searchHost.Paint += (s, e) =>
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (var path = SetUi.Round(new RectangleF(0.5f, 0.5f, searchHost.Width - 1, searchHost.Height - 1), (searchHost.Height - 1) / 2f))
                {
                    using (var b = new SolidBrush(SetUi.SearchFill)) e.Graphics.FillPath(b, path);
                    using (var p = new Pen(SetUi.SearchLine)) e.Graphics.DrawPath(p, path);
                }
                float k = SetUi.K;
                using (var p = new Pen(SetUi.Dim, 1.6f * k))
                {
                    p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                    e.Graphics.DrawEllipse(p, 12.5f * k, 8 * k, 9 * k, 9 * k); e.Graphics.DrawLine(p, 20.5f * k, 16 * k, 24 * k, 19.5f * k); // magnifier
                    if (Query.Length > 0) // clear: a filled circle with the x cut out
                    {
                        float x = searchHost.Width - 16 * k, y = searchHost.Height / 2f;
                        using (var b = new SolidBrush(SetUi.Dim)) e.Graphics.FillEllipse(b, x - 7.5f * k, y - 7.5f * k, 15 * k, 15 * k);
                        using (var cut = new Pen(SetUi.SearchFill, 1.5f * k))
                        {
                            float c = 2.8f * k;
                            cut.StartCap = LineCap.Round; cut.EndCap = LineCap.Round;
                            e.Graphics.DrawLine(cut, x - c, y - c, x + c, y + c);
                            e.Graphics.DrawLine(cut, x + c, y - c, x - c, y + c);
                        }
                    }
                }
            };
            searchHost.MouseDown += (s, e) =>
            {
                if (Query.Length > 0 && e.X >= searchHost.Width - SetUi.S(32)) { search.Text = ""; search.Select(0, 0); } // Select moves the caret back
                search.Focus();
            };
            search.BorderStyle = BorderStyle.None;
            search.BackColor = SetUi.SearchFill;
            search.ForeColor = SetUi.Dim;
            Program.Mark = "SET search-font"; search.Font = Typography.Body(); Program.Mark = "SET search-done";
            search.Text = "Search";
            search.SetBounds(SetUi.S(36), 0, searchHost.Width - SetUi.S(66), search.Height);
            search.Top = (searchHost.Height - search.Height) / 2 + 1;
            search.GotFocus += (s, e) => { if (searchPlaceholder) { search.Text = ""; search.ForeColor = SetUi.Text; searchPlaceholder = false; } };
            search.LostFocus += (s, e) => { if (search.Text.Length == 0) FlushSearch(); if (search.Text.Length == 0) { searchPlaceholder = true; search.Text = "Search"; search.ForeColor = SetUi.Dim; } };
            // Results rebuild once typing pauses for a moment (a timer message waits behind queued keystrokes), not per key.
            searchTimer.Tick += (s, e) => FlushSearch();
            search.TextChanged += (s, e) => { if (!searchPlaceholder && !resettingSearch) { searchHost.Invalidate(); searchTimer.Stop(); searchTimer.Start(); } };
            Disposed += (s, e) => searchTimer.Dispose();
            searchHost.Controls.Add(search);
            SearchCaret.Attach(search);
            // The placeholder stays while the focused field is empty, as in System Settings.
            searchHint = new Label { Text = "Search", AutoSize = false, Font = search.Font, ForeColor = SetUi.Dim, BackColor = SetUi.SearchFill, UseMnemonic = false, Visible = false, Cursor = Cursors.IBeam };
            searchHint.MouseDown += (s, e) => search.Focus();
            searchHint.SetBounds(-2, -1, search.Width + 2, search.Height + 1); // a Label insets its text more than the field does
            search.Controls.Add(searchHint);
            EventHandler hint = (s, e) => searchHint.Visible = search.Focused && search.TextLength == 0;
            search.GotFocus += hint; search.LostFocus += hint; search.TextChanged += hint;
            Controls.Add(searchHost);

            // Content
            viewport.SetBounds(SideW + 1, TopH, W - SideW - 1 - Grip, h - TopH - Grip); // leaves the divider column uncovered
            viewport.BackColor = SetUi.Content;
            contentBar = new OverlayScrollbar(() => body.Height, () => viewport.Height, () => scroll, ScrollFromBar);
            viewport.Controls.Add(contentBar);
            viewport.Resize += (s, e) => { contentBar.SetBounds(viewport.Width - 13, 0, 13, viewport.Height); Relayout(); };
            Controls.Add(viewport);

            history.Add("general");
            historyAt = 0;
            side.Selected = "general";
            Program.Mark = "SET build-general"; Program.Log("SET ctor-build"); BuildPage("general"); Program.Log("SET ctor-built");

            captureTimer.Tick += (s, e) => CancelCapture();
            Application.AddMessageFilter(this);
            FormClosed += (s, e) => { CancelCapture(); Application.RemoveMessageFilter(this); };
        }

        void AddSidebarItems()
        {
            Action<string, string, string, Color> page = (key, name, glyph, color) =>
                side.All.Add(new SetSide.Item { Kind = 0, Key = key, Name = name, Glyph = glyph, Color = color });

            side.All.Add(new SetSide.Item { Kind = 2, Name = ProfileName.Current(), Key = "Launcher settings", Glyph = Avatars.Initial() });
            Action<string> section = name => side.All.Add(new SetSide.Item { Kind = 3, Name = name });
            section("MacDock");
            page("general", "General", "", Color.FromArgb(142, 142, 147));
            section("Desktop & Dock");
            page("dock", "Dock", "", Color.FromArgb(90, 90, 96));
            page("windows", "Windows & Previews", "\uE737", Color.FromArgb(10, 132, 255));
            page("widgets", "Widgets", "\uE8A1", Color.FromArgb(48, 209, 88));
            section("Wallpaper & Screensaver");
            page("wallpaper", "Wallpaper", "\uEB9F", Color.FromArgb(255, 95, 150));
            page("screensaver", "Screensaver", "\uE7F4", Color.FromArgb(94, 92, 230));
            section("Menu Bar & Island");
            page("menubar", "Menu Bar", "", Color.FromArgb(120, 120, 128));
            page("island", "Dynamic Island", "\uEA8F", Color.FromArgb(90, 90, 96));
            section("Tools");
            page("capture", "Screenshots & Recording", "\uE722", Color.FromArgb(10, 132, 255));
            page("dictation", "Dictation", "\uE720", Color.FromArgb(10, 132, 255));
            page("shortcuts", "Shortcuts & Gestures", "\uE765", Color.FromArgb(99, 99, 106));
            section("MacDock App");
            page("advanced", "Advanced", "\uE90F", Color.FromArgb(142, 142, 147));
            page("about", "About MacDock", "\uE946", Color.FromArgb(10, 132, 255));
            side.All.Add(new SetSide.Item { Kind = 1 });
            side.All.Add(new SetSide.Item { Kind = 3, Name = "System" });
            page("windows-settings", "Windows Settings", "\uE713", Color.FromArgb(142, 142, 147));
            side.Filter(null);
        }

        // ----- navigation -----

        public void GoTo(string key, bool record)
        {
            searchTimer.Stop(); // a still-pending search must not replace the page being opened
            if (key != "search") ResetSearch();
            if (record)
            {
                while (history.Count > historyAt + 1) history.RemoveAt(history.Count - 1);
                if (history[historyAt] != key) { history.Add(key); historyAt = history.Count - 1; }
            }
            side.Selected = ParentOf(key);
            side.Reveal(side.Selected);
            side.Invalidate();
            Bitmap from = null;
            bool fade = IsHandleCreated && Visible && viewport.Width > 0 && viewport.Height > 0 && key != current;
            var switching = Stopwatch.StartNew();
            if (fade)
            {
                from = ViewportImage();
                fade = from != null;
            }
            long tFrom = switching.ElapsedMilliseconds;
            HideFade();
            // The old page stays on screen as a cover while the new one is built and drawn beneath it, then fades away.
            if (fade) { fade = Cover(from); if (fade) SendMessage(viewport.Handle, 0x000B, IntPtr.Zero, IntPtr.Zero); } // WM_SETREDRAW off: build without flicker
            if (record || !pageScroll.TryGetValue(key, out returnTo)) returnTo = 0;
            // Back / forward and sub-pages push like System Settings; choosing another category only cross-fades.
            int enter = navDir != 0 ? navDir : ParentOf(current) != ParentOf(key) ? 0 : Depth(key) > Depth(current) ? 1 : Depth(key) < Depth(current) ? -1 : 0;
            navDir = 0;
            string titleBefore = fade ? ShownTitle() : null;
            BuildPage(key);
            long tBuilt = switching.ElapsedMilliseconds;
            if (fade)
            {
                SendMessage(viewport.Handle, 0x000B, (IntPtr)1, IntPtr.Zero);
                PaintNow(); // the new page paints now, under the cover
                Invalidate(new Rectangle(SideW, 0, Width - SideW, TopH)); Update(); // the title changes in the same instant
                HideFade(); // swap at once, as System Settings does: any cross-fade showed both pages' text on top of each other
            }
            else { if (from != null) from.Dispose(); viewport.Invalidate(true); }
            long tPainted = switching.ElapsedMilliseconds;
                        if (fade) Program.Log("SET switch " + key + " ready in " + switching.ElapsedMilliseconds + " ms (old page picture " + tFrom + ", build " + (tBuilt - tFrom) + ", paint " + (tPainted - tBuilt) + ")");
            Invalidate(new Rectangle(SideW, 0, Width - SideW, TopH));
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern bool RedrawWindow(IntPtr h, IntPtr rect, IntPtr region, uint flags);
        // Paints the page and every control on it before returning: Update() paints only the viewport, leaving blank rows that fill in late.
        void PaintNow() { if (viewport.IsHandleCreated) RedrawWindow(viewport.Handle, IntPtr.Zero, IntPtr.Zero, 0x185); } // invalidate, erase, all children, now
        // Cross-fade between pages: the old page, as a picture in a layered window over the viewport, fades (and, for back / forward
        // and sub-pages, moves a little) while the live new page shows through.
        SetCover fadeCover;
        Bitmap coverPicture;
        FrameTimer fadeTimer;

        int fadeDir, navDir; Stopwatch fadeClock; string titleWas; float titleOld, titleNew;
        const double FadeMs = 100, PushMs = 200; // short, as in System Settings
        const float PushOld = 24; // how far the leaving page travels

        string ShownTitle() { return current == "search" ? "Search results" : TitleOf(current); }

        bool Cover(Bitmap from)
        {
            try
            {
                coverPicture = from;
                fadeCover = new SetCover(from, viewport.RectangleToScreen(viewport.ClientRectangle));
                fadeCover.Show(this); // owned: it stays with this window
                return true;
            }
            catch (Exception ex) { Program.Log(ex); HideFade(); if (from != null) from.Dispose(); return false; }
        }

        // enter: 1 into a sub-page (the old one leaves to the left), -1 back out of it (to the right), 0 another category.
        void StartFade(int enter, string title)
        {
            if (fadeTimer == null)
            {
                fadeTimer = new FrameTimer(this); // one step per monitor refresh
                fadeTimer.Tick += FadeStep;
                Disposed += (s, e) => fadeTimer.Dispose();
            }
            fadeDir = Motion.Reduced ? 0 : enter;
            titleWas = title; titleOld = 1; titleNew = 0;
            fadeClock = null; // starts with the first frame
            fadeTimer.Start();
        }

        void FadeStep(object s, EventArgs e)
        {
            if (fadeCover == null) { fadeTimer.Stop(); return; }
            // Time-based, so it lasts the same on every refresh rate.
            if (fadeClock == null) fadeClock = Stopwatch.StartNew();
            double t = Math.Min(1.0, fadeClock.Elapsed.TotalMilliseconds / (fadeDir != 0 ? PushMs : FadeMs)), k = 1 - (1 - t) * (1 - t) * (1 - t);
            bool done = t >= 1;
            float leaving = (float)Math.Max(0, 1 - t / 0.45), arriving = (float)Math.Max(0, (t - 0.2) / 0.8);
            arriving = 1 - (1 - arriving) * (1 - arriving);
            titleOld = leaving; titleNew = arriving;
            // The old page is mostly gone early in a push, so text never doubles up; a plain category change just fades it.
            double seen = fadeDir != 0 ? leaving : 1 - k;
            fadeCover.Show((int)Math.Round(-fadeDir * PushOld * k), (byte)Math.Round(255 * Math.Max(0, Math.Min(1, seen))));
            Invalidate(TitleRect());
            Update();
            if (benching) { if (pushTick != null && t > 0) bPush.Add(pushTick.Elapsed.TotalMilliseconds); pushTick = done ? null : Stopwatch.StartNew(); }
            if (done) HideFade();
        }

        void HideFade()
        {
            if (fadeCover == null) return;
            var cover = fadeCover; fadeCover = null;
            titleWas = null;
            Invalidate(TitleRect());
            if (fadeTimer != null) fadeTimer.Stop();
            cover.Close(); cover.Dispose();
            if (coverPicture != null) { coverPicture.Dispose(); coverPicture = null; }
        }

        // Pages reached from a row on another page. The sidebar keeps the parent selected; Back returns to it.
        // Pages that used to sit in the sidebar and now open from a row on a broader page (about 14 sidebar entries instead of 36).
        static readonly string[][] SubPages = MoreSubPages(new[]
        {
            // key, parent, title, row symbol
            new[] { "appearance", "general", "Appearance" }, new[] { "icons", "general", "Icons" },
            new[] { "launchpad", "dock", "Launchpad" }, new[] { "corners", "dock", "Hot Corners" }, new[] { "controlcenter", "menubar", "Control Center", "\uE9E9" },
            new[] { "island-nowplaying", "island", "Now Playing" }, new[] { "island-siri", "island", "Siri" }, new[] { "phone", "island", "Phone Notifications" },
            new[] { "island-widgets", "island", "Widgets", "\uE8A9" },
            new[] { "island-alerts", "island", "Alerts", "\uE7E7" }, new[] { "island-popups", "island", "Pop-ups", "\uE8BD" },
            new[] { "island-gestures", "island", "Gestures", "\uE7C9" },
            new[] { "island-internet", "island", "Internet", "\uE774" }, new[] { "island-advanced", "island", "Advanced", "\uE72E" },
            new[] { "menubar-clock", "menubar", "Clock and Account" }, new[] { "menubar-controls", "menubar", "Controls" }, new[] { "menubar-status", "menubar", "System Status" }, new[] { "menubar-tools", "menubar", "Tools" }, new[] { "menubar-apps", "menubar", "Apps" },
            new[] { "menubar-readouts", "menubar", "System Readouts" }, new[] { "menubar-order", "menubar", "Item Order" },
            new[] { "dictation-engine", "dictation", "Speech Engine", "\uE720" }, new[] { "dictation-advanced", "dictation", "Advanced", "\uE713" },
            new[] { "tray", "menubar", "Tray Icons" }, new[] { "touchpad", "shortcuts", "Touchpad Gestures", "\uE962" },
            new[] { "windows-apps", "windows", "MacDock Apps" }, new[] { "windows-quicklook", "windows", "Quick Look" }, new[] { "windows-stage", "windows", "Stage Manager" },
            new[] { "windows-minimize", "windows", "Minimizing" }, new[] { "windows-previews", "windows", "Window Previews" },
            new[] { "widgets-gallery", "widgets", "Choose Widgets" }, new[] { "widgets-data", "widgets", "Region and Internet Data" },
            new[] { "capture-recording", "capture", "Screen Recording" },
            new[] { "screensaver-standby", "screensaver", "StandBy" }, new[] { "screensaver-media", "screensaver", "Photos and Video" },
            new[] { "sys-display-sound", "sys-display", "Sound Devices" },
            new[] { "sys-network-wifi", "sys-network", "Wi-Fi Networks" }, new[] { "sys-network-bluetooth", "sys-network", "Bluetooth Devices" }, new[] { "sys-network-advanced", "sys-network", "Hotspot, VPN and IP" },
            new[] { "sys-notif-apps", "sys-notif", "App Notifications" }, new[] { "sys-privacy-permissions", "sys-privacy", "App Permissions" },
            new[] { "sys-apps-startup", "sys-apps", "Start with Windows" }, new[] { "sys-apps-installed", "sys-apps", "Installed Apps" },
            new[] { "wallpaper-online", "wallpaper", "Online Gallery" }, new[] { "wallpaper-aerial", "wallpaper", "Aerial Videos" },
            new[] { "wallpaper-credits", "wallpaper", "Credits" }, new[] { "wallpaper-auto", "wallpaper", "Auto Change" }, new[] { "wallpaper-location", "wallpaper", "Download Location" }
        });

        // The shortcut pages into Windows Settings all live under one "Windows Settings" page.
        static readonly string[] WindowsPages = SystemPages.Select(p => p[0]).Concat(new[] { "sys-files", "sys-about" }).ToArray();

        static string[][] MoreSubPages(string[][] own)
        {
            var all = new List<string[]>(own);
            foreach (string[] p in SystemPages) all.Add(new[] { p[0], "windows-settings", p[1] });
            all.Add(new[] { "sys-files", "windows-settings", "File Explorer" });
            all.Add(new[] { "sys-about", "windows-settings", "About This PC" });
            return all.ToArray();
        }

        // The page one level up (Back, breadcrumbs).
        static string Up(string key)
        {
            foreach (string[] p in SubPages) if (p[0] == key) return p[1];
            return key;
        }

        // The sidebar page a page belongs to (its top-level ancestor).
        static string ParentOf(string key)
        {
            for (int guard = 0; guard < 8; guard++) { string up = Up(key); if (up == key) return key; key = up; }
            return key;
        }

        static int Depth(string key)
        {
            int d = 0;
            for (string up = Up(key); up != key && d < 8; key = up, up = Up(key)) d++;
            return d;
        }

        // A card of rows that each open a sub-page, with that page's sidebar symbol.
        void SubPageCard(params string[] keys)
        {
            SetCard c = NewCard();
            foreach (string each in keys)
            {
                string key = each;
                SetRow row = Link(c, TitleOf(key), null, () => BeginInvoke((Action)(() => GoTo(key, true))));
                row.Icon = key;
                foreach (string[] p in SubPages) if (p[0] == key && p.Length > 3) row.Glyph = p[3];
            }
        }

        string TitleOf(string key)
        {
            if (key == "profile") return "Profile";
            foreach (string[] p in SubPages) if (p[0] == key) return p[2];
            foreach (var i in side.All) if (i.Kind == 0 && i.Key == key) return i.Name;
            return "";
        }

        // ----- window chrome -----

        Rectangle TitleRect() { return new Rectangle(SideW + SetUi.S(90), 0, Math.Max(0, ClientSize.Width - SideW - SetUi.S(104)), TopH); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var b = new SolidBrush(SetUi.Side)) g.FillRectangle(b, 0, 0, SideW, Height);
            using (var p = new Pen(SetUi.EdgeLine)) g.DrawLine(p, SideW, 0, SideW, Height);

            // back / forward pill
            float k = SetUi.K;
            var pill = new RectangleF(SideW + 14 * k, 17 * k, 58 * k, 28 * k);
            using (var path = SetUi.Round(pill, 13 * k))
            {
                using (var b = new SolidBrush(SetUi.PillFill)) g.FillPath(b, path);
                using (var p = new Pen(SetUi.PillLine)) g.DrawPath(p, path);
            }
            Color backC = historyAt > 0 ? SetUi.Text : SetUi.NavDim;
            Color fwdC = historyAt < history.Count - 1 ? SetUi.Text : SetUi.NavDim;
            using (var p = new Pen(backC, 1.8f * k)) { p.StartCap = LineCap.Round; p.EndCap = LineCap.Round; g.DrawLines(p, new[] { new PointF(SideW + 31f * k, 24.5f * k), new PointF(SideW + 26f * k, 31f * k), new PointF(SideW + 31f * k, 37.5f * k) }); }
            using (var p = new Pen(fwdC, 1.8f * k)) { p.StartCap = LineCap.Round; p.EndCap = LineCap.Round; using (var sp = new Pen(SetUi.PillLine)) g.DrawLine(sp, SideW + 43 * k, 23 * k, SideW + 43 * k, 39 * k); g.DrawLines(p, new[] { new PointF(SideW + 55f * k, 24.5f * k), new PointF(SideW + 60f * k, 31f * k), new PointF(SideW + 55f * k, 37.5f * k) }); }

            string title = ShownTitle(); Color ink = SetUi.Text;
            if (titleWas != null && titleWas != title) // cross-fade through the background
            {
                float a = Math.Max(titleOld, titleNew);
                if (titleOld > titleNew) title = titleWas;
                Color back = SetUi.Content;
                ink = Color.FromArgb((int)(back.R + (ink.R - back.R) * a), (int)(back.G + (ink.G - back.G) * a), (int)(back.B + (ink.B - back.B) * a));
            }
            SetText.DrawText(g, title, Typography.Text(13f, Weight.Semibold), TitleRect(), ink, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            if (e.X >= SideW + SetUi.S(14) && e.X < SideW + SetUi.S(72) && e.Y >= SetUi.S(17) && e.Y < SetUi.S(45))
            {
                if (e.X < SideW + SetUi.S(43) && historyAt > 0) { historyAt--; navDir = -1; GoTo(history[historyAt], false); }
                else if (e.X >= SideW + SetUi.S(43) && historyAt < history.Count - 1) { historyAt++; navDir = 1; GoTo(history[historyAt], false); }
                return;
            }
            if (e.Y < TopH)
            {
                ReleaseCapture();
                SendMessage(Handle, 0xA1, 2, 0);
            }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (SetPopup.Current != null && SetPopup.Current.Key(keyData)) return true;
            if (SetPopup.Current == null && !AvatarCrop.IsOpen && ScrollKey(keyData)) return true;
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnMove(EventArgs e) { base.OnMove(e); SetPopup.Dismiss(); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape)
            {
                e.SuppressKeyPress = true;
                if (Query.Length > 0) search.Text = ""; else Close();
            }
            else if (e.KeyCode == Keys.Enter && search.Focused)
            {
                e.SuppressKeyPress = true;
                FlushSearch();
                if (Query.Length > 0 && firstHit != null) OpenHit(firstHit);
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyBackdrop();
        }


        void ApplyBackdrop()
        {
            if (!IsHandleCreated) return;
            // The window itself stays opaque charcoal, like System Settings.
            int dark = SetUi.WantDark() ? 1 : 0; // DWMWA_USE_IMMERSIVE_DARK_MODE: caption follows the theme
            try
            {
                Native.DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
                int cap = SetUi.Content.R | (SetUi.Content.G << 8) | (SetUi.Content.B << 16); // COLORREF: caption + border blend with the page
                int txt = SetUi.Text.R | (SetUi.Text.G << 8) | (SetUi.Text.B << 16);
                Native.DwmSetWindowAttribute(Handle, 35, ref cap, sizeof(int)); // DWMWA_CAPTION_COLOR
                Native.DwmSetWindowAttribute(Handle, 34, ref cap, sizeof(int)); // DWMWA_BORDER_COLOR
                Native.DwmSetWindowAttribute(Handle, 36, ref txt, sizeof(int)); // DWMWA_TEXT_COLOR
            }
            catch (Exception ignoredEx) { DockLog.Swallowed(ignoredEx); }
        }

        // Switches the whole window between the dark (acrylic) and light (opaque) palettes and rebuilds the page.
        public void ApplyTheme(bool dark)
        {
            SetUi.Apply(dark);
            BackColor = SetUi.Content;
            searchHost.BackColor = SetUi.Side;
            search.BackColor = SetUi.SearchFill;
            searchHint.BackColor = SetUi.SearchFill; searchHint.ForeColor = SetUi.Dim;
            search.ForeColor = searchPlaceholder ? SetUi.Dim : SetUi.Text;
            side.BackColor = SetUi.Side;
            viewport.BackColor = SetUi.Content;
            body.BackColor = SetUi.Content;
            ApplyBackdrop();
            BuildPage(current);
            searchHost.Invalidate();
            side.Invalidate();
            Invalidate(true);
        }

        public static void ReapplyTheme()
        {
            if (instance != null && !instance.IsDisposed && instance.IsHandleCreated)
                instance.BeginInvoke((Action)(() => instance.ApplyTheme(SetUi.WantDark()))); // after the clicked row's handler returns
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Size c = ClientSize; // not Width/Height: those include the title bar and borders
            if (side == null || viewport == null || c.Width < 100) return;
            side.SetBounds(Grip, SideTop, SideW - Grip, c.Height - SideTop - Grip);
            viewport.SetBounds(SideW + 1, TopH, c.Width - SideW - 1 - Grip, c.Height - TopH - Grip);
            Invalidate();
            ApplyGlass();
        }

        [StructLayout(LayoutKind.Sequential)] struct WINPOS { public IntPtr hwnd, after; public int x, y, cx, cy; public uint flags; }
        [StructLayout(LayoutKind.Sequential)] struct MINMAX { public Point ptReserved; public Size ptMaxSize; public Point ptMaxPosition; public Size ptMinTrackSize; public Size ptMaxTrackSize; }

        // The screen's work area: the dock's reserved strip is already outside it. The dock window itself is taller than
        // that strip (transparent room for magnification), so clipping to its top left a gap under Settings.
        Rectangle Avail(Screen scr) { return scr.WorkingArea; }

        internal static IntPtr Window; // the open Settings window, for the minimize effect
        protected override void OnHandleDestroyed(EventArgs e) { if (Window == Handle) Window = IntPtr.Zero; base.OnHandleDestroyed(e); }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0001) Window = m.HWnd; // WM_CREATE
            if (m.Msg == 0x0112) // WM_SYSCOMMAND: maximize (button, title bar double click) and restore down move smoothly
            {
                int what = (int)(m.WParam.ToInt64() & 0xFFF0);
                bool grow = what == 0xF030 && WindowState == FormWindowState.Normal, shrink = what == 0xF120 && WindowState == FormWindowState.Maximized;
                if ((grow || shrink) && Genie.Zoom(Handle, () => { zooming = true; ApplyGlass(); WindowState = grow ? FormWindowState.Maximized : FormWindowState.Normal; Refresh(); })) return;
                // Our own window: minimize and restore go through the effect here, however they were asked for (the effect
                // otherwise needs the pointer to be seen resting on the minimize button first).
                IntPtr own = Handle;
                if (what == 0xF020 && WindowState != FormWindowState.Minimized && Genie.TryMinimize(own, () => NativeMethods.ShowWindowAsync(own, 6))) return;
                if (what == 0xF120 && WindowState == FormWindowState.Minimized && Genie.TryRestore(own, () => NativeMethods.ShowWindowAsync(own, 9))) return;
            }
            if (m.Msg == 0x0046 && WindowState == FormWindowState.Normal) // WM_WINDOWPOSCHANGING: stay above the dock
            {
                var wp = (WINPOS)Marshal.PtrToStructure(m.LParam, typeof(WINPOS));
                bool noSize = (wp.flags & 0x0001) != 0, noMove = (wp.flags & 0x0002) != 0;
                if (!(noSize && noMove) && (noMove || wp.x > -30000)) // -32000: being minimised
                {
                    int x = noMove ? Left : wp.x, y = noMove ? Top : wp.y, cx = noSize ? Width : wp.cx, cy = noSize ? Height : wp.cy;
                    int x0 = x, y0 = y, cx0 = cx, cy0 = cy, b = FrameBorder();
                    Rectangle av = Avail(Screen.FromRectangle(new Rectangle(x, y, cx, cy))); // the monitor it is going to
                    // The side and bottom resize borders are invisible, so they may hang outside the area.
                    if (cx > av.Width + 2 * b) cx = av.Width + 2 * b;
                    if (cy > av.Height + b) cy = av.Height + b;
                    if (y + cy > av.Bottom + b) y = av.Bottom + b - cy;
                    if (y < av.Top) y = av.Top;
                    if (x != x0 || y != y0 || cx != cx0 || cy != cy0)
                    {
                        if (x != x0 || y != y0) { wp.x = x; wp.y = y; wp.flags &= ~0x0002u; }
                        if (cx != cx0 || cy != cy0) { wp.cx = cx; wp.cy = cy; wp.flags &= ~0x0001u; }
                        Marshal.StructureToPtr(wp, m.LParam, false);
                    }
                }
            }
            if (m.Msg == 0x0024) // WM_GETMINMAXINFO: maximizing fills the area between the menu bar and the dock
            {
                base.WndProc(ref m);
                Screen scr = Screen.FromControl(this);
                Rectangle av = Avail(scr), mon = scr.Bounds, prim = Screen.PrimaryScreen.Bounds;
                int b = FrameBorder(); // a maximised window hangs its borders outside the visible area
                var size = new Size(av.Width + 2 * b, av.Height + b); // the top stays below the menu bar
                var mm = (MINMAX)Marshal.PtrToStructure(m.LParam, typeof(MINMAX));
                mm.ptMaxPosition = new Point(av.Left - mon.Left - b, av.Top - mon.Top);
                // Windows stretches a size at least as large as the primary monitor by the monitors' difference.
                mm.ptMaxSize = new Size(size.Width >= prim.Width ? size.Width - (mon.Width - prim.Width) : size.Width,
                                        size.Height >= prim.Height ? size.Height - (mon.Height - prim.Height) : size.Height);
                mm.ptMaxTrackSize = size;
                Marshal.StructureToPtr(mm, m.LParam, false);
                return;
            }
            base.WndProc(ref m);
        }

        // Mouse wheel scrolls the page wherever the pointer is over the window.
        public bool PreFilterMessage(ref Message m)
        {
            if (m.Msg != 0x020A || !Visible || AvatarCrop.IsOpen) return false;
            // This filter sees every window's wheel: Launchpad, the island or widgets over Settings scroll themselves.
            Control under = Control.FromChildHandle(m.HWnd);
            Form owner = under == null ? null : under.FindForm();
            if (owner != this && (owner == null || owner != SetPopup.Current)) return false;
            if (SetPopup.Current != null) { SetPopup.Dismiss(); return true; }
            if (!Bounds.Contains(Cursor.Position)) return false;
            int delta = (short)((m.WParam.ToInt64() >> 16) & 0xFFFF);
            if (side.RectangleToScreen(side.ClientRectangle).Contains(Cursor.Position)) { side.Scroll(delta); return true; }
            Wheel(delta);
            return true;
        }

        // ----- scroll benchmark (MacDock.exe --scroll-bench <out.txt>) -----
        public static bool NoSnap;
        static readonly List<double> bGap = new List<double>(), bCost = new List<double>(), bPaint = new List<double>();
        static bool benching;
        static readonly List<double> bPush = new List<double>(); static Stopwatch pushTick;

        internal static void SnapPaintCost(double ms) { if (benching) bPaint.Add(ms); }

        static string Stats(string name, List<double> v, double refMs)
        {
            if (v.Count == 0) return name + ": n=0";
            var s = new List<double>(v); s.Sort();
            double mean = 0; foreach (double x in s) mean += x; mean /= s.Count;
            int late = 0; foreach (double x in s) if (x > refMs * 1.5) late++;
            return string.Format("{0}: n={1} mean={2:0.00} p50={3:0.00} p95={4:0.00} p99={5:0.00} max={6:0.00} late(>1.5xrefresh)={7:0.0}%",
                name, s.Count, mean, s[s.Count / 2], s[(int)(s.Count * 0.95)], s[Math.Min(s.Count - 1, (int)(s.Count * 0.99))], s[s.Count - 1], 100.0 * late / s.Count);
        }

        public static int ScrollBench(string outPath)
        {
            var lines = new List<string>();
            Application.EnableVisualStyles();
            ShowSettings();
            var f = instance;
            Action<int> pump = ms => { var sw = Stopwatch.StartNew(); while (sw.ElapsedMilliseconds < ms) { Application.DoEvents(); System.Threading.Thread.Sleep(1); } };
            pump(600);
            var dm = new VsyncDriver(f, () => { });
            double refMs = dm.Dt * 1000.0; dm.Dispose();
            lines.Add("refresh interval ms: " + refMs.ToString("0.00") + " (" + (1000.0 / refMs).ToString("0") + " Hz); window " + f.Width + "x" + f.Height);
            benching = true;
            foreach (bool nosnap in new[] { false })
                foreach (string page in new[] { "wallpaper", "wallpaper-credits", "widgets", "island" })
                {
                    NoSnap = nosnap;
                    try { if (page == "wallpaper-credits") f.openCredits = "Stills: Featured"; f.GoTo(page, false); } catch (Exception ex) { lines.Add("page " + page + " not built outside the dock: " + ex.Message); continue; } pump(1500);
                    bGap.Clear(); bCost.Clear(); bPaint.Clear();
                    if (f.body.Height > f.viewport.Height) { f.DropPageBitmap(); var one = Stopwatch.StartNew(); f.PageSnapshot(); double full = one.Elapsed.TotalMilliseconds; foreach (Control k in f.body.Controls) if (k is SetWallGrid) { k.Invalidate(); break; } one.Restart(); f.PageSnapshot(); lines.Add("snapshot " + page + ": whole page " + full.ToString("0") + " ms, after one part changed " + one.Elapsed.TotalMilliseconds.ToString("0.0") + " ms"); }
                    // a fast flick: 5 wheel notches per 16 ms frame-ish for ~1.2 s, then down/up
                    for (int pass = 0; pass < 2; pass++)
                    {
                        int sign = pass == 0 ? -120 : 120;
                        for (int i = 0; i < 40; i++) { f.Wheel(sign); pump(30); }
                        pump(900);
                    }
                    lines.Add("");
                    lines.Add("== page=" + page + " body=" + f.body.Height + "px view=" + f.viewport.Height + "px snapshot=" + (!nosnap));
                    lines.Add(Stats("  frame gap ms ", bGap, refMs));
                    lines.Add(Stats("  step cost ms ", bCost, refMs));
                    lines.Add(Stats("  snap paint ms", bPaint, refMs));
                }
            // push transitions: into a sub-page, back and forward again; frames of the last one are saved beside the report
            NoSnap = false; bPush.Clear(); pushTick = null; bPaint.Clear();
            var ready = new List<double>();
            f.GoTo("island", true); pump(600); f.GoTo("island-advanced", true); pump(600);
            for (int i = 0; i < 10; i++)
            {
                bool back = i % 2 == 0;
                f.historyAt += back ? -1 : 1; f.navDir = back ? -1 : 1;
                var sw = Stopwatch.StartNew(); f.GoTo(f.history[f.historyAt], false); ready.Add(sw.Elapsed.TotalMilliseconds);
                if (i == -1)
                {
                    var shot = Stopwatch.StartNew();
                    for (int n = 0; n < 9; n++)
                    {
                        using (var b = new Bitmap(f.Width, f.Height)) { using (var g = Graphics.FromImage(b)) g.CopyFromScreen(f.Location, Point.Empty, b.Size); b.Save(outPath + ".push" + n + ".png"); }
                        pump(15);
                    }
                }
                pump(600);
            }
            lines.Add(""); lines.Add("== back / forward transitions (target " + PushMs + " ms)");
            lines.Add(Stats("  prepare ms   ", ready, 1000)); lines.Add(Stats("  frame gap ms ", bPush, refMs)); lines.Add(Stats("  paint ms     ", bPaint, refMs));
            benching = false;
            f.Height = 560; pump(400);
            SetSide.BenchOn = true; SetSide.BGap.Clear(); SetSide.BPaint.Clear();
            for (int pass = 0; pass < 2; pass++) { for (int i = 0; i < 40; i++) { f.side.Scroll(pass == 0 ? -120 : 120); pump(30); } pump(900); }
            SetSide.BenchOn = false;
            lines.Add(""); lines.Add("== sidebar content=" + f.side.BenchTotal + "px view=" + f.side.Height + "px");
            lines.Add(Stats("  frame gap ms ", SetSide.BGap, refMs)); lines.Add(Stats("  paint ms     ", SetSide.BPaint, refMs));
            File.WriteAllLines(outPath, lines.ToArray());
            f.Close();
            return 0;
        }

        internal void Wheel(int delta)
        {
            if (body.Height <= viewport.Height) return;
            contentBar.Poke();
            Glide(); // first: starting from rest picks up the offset on screen
            lock (pageMotion) Kin.Wheel(delta);
        }

        OverlayScrollbar contentBar;

        // Dragging the thumb follows the pointer; a page click or a flick glides.
        void ScrollFromBar(float to, bool glide)
        {
            if (glide) { Glide(); lock (pageMotion) Kin.Glide(to); return; }
            StopPage();
            int n = (int)Math.Round(Math.Max(0, Math.Min(Math.Max(0, body.Height - viewport.Height), to)));
            EnsureSnapTimer();
            if (n != scroll && snap == null) BeginSnap();
            scroll = n; Kin.Jump(n);
            ApplyScroll();
            snapTimer.Stop(); snapTimer.Start(); // the real controls come back once the thumb rests
        }

        void EnsureSnapTimer()
        {
            if (snapTimer != null) return;
            snapTimer = new System.Windows.Forms.Timer { Interval = 260 };
            snapTimer.Tick += (s, e) => { if (contentBar.Dragging) return; if (vsync == null || !vsync.Active) EndSnap(); else snapTimer.Stop(); };
        }

        // The page scrolls on the vsync thread (like the sidebar): it steps the physics and copies the page picture to
        // the window, so work on the UI thread can't make it miss refreshes. Controls and the scrollbar follow after.
        readonly object pageMotion = new object();
        IntPtr snapWindow; int pageMax, pageView, viewWidth, followPending;

        void Glide()
        {
            if (vsync == null) vsync = new VsyncDriver(this, PageFrame) { OffThread = true };
            EnsureSnapTimer();
            snapTimer.Stop();
            lock (pageMotion) { pageMax = body.Height - viewport.Height; pageView = viewport.Height; viewWidth = viewport.Width; }
            // The page snapshot is costly to take, so one taken for the previous notch is reused instead of re-taken per notch.
            if (!vsync.Active)
            {
                Kin.Jump(scroll);
                if (snap == null) BeginSnap();
                vsyncClock.Reset(); vsync.Wake();
            }
        }

        void PageFrame()
        {
            var v = vsync;
            try
            {
                bool shown = false;
                lock (pageMotion)
                {
                    if (v == null || !v.Active) return;
                    var cw = Stopwatch.StartNew();
                    double raw = vsyncClock.Next();
                    if (benching) bGap.Add(raw * 1000.0);
                    double dt = v.Frame(raw);
                    // Launchpad's physics: speed builds and decays continuously, so notches blend into one glide.
                    bool more = Kin.Step(dt);
                    int n = (int)Math.Round(Kin.Value);
                    var s = snap;
                    shown = s != null && (n == scroll || s.Present(snapWindow, viewWidth, pageView, n));
                    scroll = n;
                    if (!more) v.Sleep();
                    if (benching) bCost.Add(cw.Elapsed.TotalMilliseconds);
                }
                if (System.Threading.Interlocked.Exchange(ref followPending, 1) == 0)
                    BeginInvoke((Action)(() =>
                    {
                        followPending = 0;
                        if (IsDisposed) return;
                        if (snap == null) ApplyScroll(); // no picture of this page: move the real controls
                        contentBar.Poke();
                        EnsureSnapTimer();
                        if (!v.Active && snap != null) snapTimer.Start(); // real controls come back shortly, unless the wheel turns again
                    }));
            }
            catch (Exception ex) { if (v != null) v.Sleep(); Program.Log(ex); }
        }

        SetGpuView snap, snapView; System.Windows.Forms.Timer snapTimer; // snap = snapView while it covers the page

        void BeginSnap()
        {
            EndSnap();
            try
            {
                SetRow.Unlight(); // the scrolling picture of the page carries no hover
                Bitmap bmp = PageSnapshot();
                if (bmp == null) return;
                if (snapView == null)
                {
                    snapView = new SetGpuView { Visible = false };
                    snapView.MouseDown += (s, e) => { StopPage(); ApplyScroll(); Kin.Jump(scroll); EndSnap(); }; // a click stops the glide and frees the controls
                    viewport.Controls.Add(snapView);
                }
                snap = snapView;
                snap.Under = bmp; snap.Off = scroll; snap.Bounds = viewport.ClientRectangle;
                snap.Visible = true;
                snapWindow = snap.Handle;
                snap.Ready();
                snap.BringToFront();
                contentBar.BringToFront();
                snap.Invalidate();
                snap.Update();
            }
            catch (Exception ex) { Program.Log(ex); EndSnap(); }
        }

        void EndSnap()
        {
            if (snapTimer != null) snapTimer.Stop();
            if (snap == null) return;
            SetGpuView s;
            lock (pageMotion) { s = snap; snap = null; }
            body.Top = -Math.Max(0, Math.Min(Math.Max(0, body.Height - viewport.Height), scroll));
            body.Update();
            s.Visible = false;
        }

        void StopPage() { lock (pageMotion) { if (vsync != null) vsync.Sleep(); } }

        bool Scrolling { get { return snap != null || (vsync != null && vsync.Active); } }

        KineticScroll kin;
        KineticScroll Kin { get { return kin ?? (kin = new KineticScroll(() => pageMax, () => pageView)); } }
        VsyncDriver vsync; readonly FrameClock vsyncClock = new FrameClock();

        // ----- page body -----

        // A page is assembled in a panel that isn't on screen yet, then attached in one go: adding controls one by one to a
        // visible window cost several milliseconds each (create, lay out, repaint per control).
        static Panel NewBody() { var p = new SmoothPanel(); p.BackColor = SetUi.Content; return p; }

        // Where each page was left: a rebuild of the page on screen keeps its offset, Back / Forward / leaving search return to it.
        string filledKey; int returnTo;
        readonly Dictionary<string, int> pageScroll = new Dictionary<string, int>();

        void ClearBody()
        {
            filledKey = null;
            HotkeyHook.Capture = null; // never leave key recording on across pages
            StopPage();
            scroll = 0;
            Kin.Jump(0);
            EndSnap();
            flow.Clear();
            DropPageBitmap();
            if (body != shownBody) body.Dispose(); // never attached (search index pass)
            body = NewBody();
        }

        // Puts the freshly built page on screen and drops the previous one.
        void AttachBody()
        {
            if (body == shownBody) return;
            Panel old = shownBody;
            shownBody = body;
            viewport.Controls.Add(body);
            body.BringToFront();
            contentBar.BringToFront();
            if (old != null) { if (GpuSurface.Usable && Visible) Retire(old); else { viewport.Controls.Remove(old); old.Dispose(); } }
            contentBar.Reset();
            Watch(body);
            PageChanged();
        }

        void Relayout()
        {
            EndSnap();
            int w = viewport.Width - 2 * Margin; // the cards fill the right pane, also when the window is maximized
            int x = Margin;
            int y = SetUi.S(6);
            for (int i = 0; i < flow.Count; i++)
            {
                Control c = flow[i];
                string kind = c.Tag as string;
                if (kind == "head") y += (i == 0 ? 0 : SetUi.S(26));
                int h = c.Height;
                if (kind == "grid") h = ((IFlowGrid)c).HeightFor(w);
                if (kind == "card" && c is SetCard) h = ((SetCard)c).HeightFor(w); // other "card" controls keep their own height
                if (kind == "note")
                    h =SetText.MeasureText(c.Text, c.Font, new Size(w - SetUi.S(8), 0), TextFormatFlags.NoPadding).Height + SetUi.S(6);
                if (kind == "head") h = Math.Max(h, SetText.MeasureText("Ag", c.Font, new Size(10000, 0), TextFormatFlags.NoPadding).Height + SetUi.S(6)); // a heading never clips
                c.SetBounds(x, y, w, h);
                y += h + (kind == "head" ? SetUi.S(12) : SetUi.S(16));
            }
            body.Height = y + SetUi.S(16);
            body.Width = viewport.Width;
            ApplyScroll();
            contentBar.Sync();
        }

        // Keyboard focus moved to a control that is scrolled out of sight: bring it into view.
        internal void Reveal(Control c)
        {
            int y = 0;
            for (Control at = c; at != null && at != body; at = at.Parent) { y += at.Top; if (at.Parent == null) return; }
            if (y >= scroll && y + c.Height <= scroll + viewport.Height) return;
            scroll = Math.Max(0, y - viewport.Height / 3);
            ApplyScroll();
            Kin.Jump(scroll);
        }

        void ApplyScroll()
        {
            int max = Math.Max(0, body.Height - viewport.Height);
            // While moving, the offset may run past an end (the rubber band); at rest it is inside the page.
            if (vsync == null || !vsync.Active) scroll = Math.Max(0, Math.Min(max, scroll));
            if (snap != null) { if (snap.Off != scroll) { snap.Off = scroll; snap.Scrolled(); /* paint right after the vsync wake so it lands in the next DWM frame */ } return; }
            int top = -Math.Max(0, Math.Min(max, scroll));
            if (body.Top != top) body.Top = top;
        }

        void Head(string text)
        {
            var l = new CrispLabel();
            l.Text = Loc.T(text); l.Tag = "head"; l.AutoSize = false; l.Height = SetUi.S(26); l.UseMnemonic = false;
            l.Font = Typography.Text(10.5f, Weight.Semibold); l.ForeColor = SetUi.Text; l.BackColor = SetUi.Content;
            Add(l);
        }

        Label Note(string text)
        {
            var l = new CrispLabel();
            l.Text = Loc.T(text); l.Tag = "note"; l.AutoSize = false; l.UseMnemonic = false;
            l.Font = Typography.Caption(); l.ForeColor = SetUi.Dim; l.BackColor = SetUi.Content;
            Add(l);
            return l;
        }

        // ----- live system controls (Display & Sound, Network & Bluetooth) -----

        Label statusNote;

        void SetStatus(string text)
        {
            if (statusNote == null || statusNote.IsDisposed) return;
            statusNote.ForeColor = string.IsNullOrEmpty(text) ? SetUi.Dim : Color.FromArgb(255, 159, 10);
            statusNote.Text = text ?? "";
            Relayout();
        }

        void OnUi(Action a)
        {
            try { if (IsHandleCreated && !IsDisposed) BeginInvoke(a); } catch (Exception ignoredEx) { DockLog.Swallowed(ignoredEx); }
        }

        // Toggle that really changes something: state == null means unavailable (shown disabled). apply runs off the UI
        // thread; if it returns false the switch snaps back and failMsg is shown.
        SetRow ToggleAsync(SetCard card, string label, bool? state, Func<bool, bool> apply, string failMsg, Action afterOk)
        {
            var row = new SetRow(label);
            var t = new SetToggle();
            t.On = state == true;
            t.Enabled = state.HasValue;
            t.Changed += (s, e) =>
            {
                bool want = t.On;
                t.Enabled = false;
                System.Threading.Tasks.Task.Run(() =>
                {
                    bool ok = false;
                    try { ok = apply(want); } catch (Exception ignoredEx) { DockLog.Swallowed(ignoredEx); }
                    OnUi(() =>
                    {
                        if (t.IsDisposed) return;
                        t.Enabled = true;
                        if (!ok) { t.On = !want; SetStatus(failMsg); }
                        else { SetStatus(""); if (afterOk != null) afterOk(); }
                    });
                });
            };
            row.SetWidget(t);
            return card.Add(row);
        }

        SetRow SliderRow(SetCard card, string label, double value, bool enabled, Action<double> changed)
        {
            var row = new SetRow(label);
            var s = new SetSlider();
            s.Value = value;
            s.Enabled = enabled;
            s.Changed += changed;
            row.SetWidget(s);
            return card.Add(row);
        }

        // Menu bar padding: whole pixels around the default (0), applied to the bar while dragging.
        void PadRow(SetCard card, string label, string key, int lo, int hi)
        {
            int cur; int.TryParse(SetCfg.Get(key), out cur); cur = Math.Max(lo, Math.Min(hi, cur));
            Func<int, string> text = v => label + "  " + (v == 0 ? "Default" : (v > 0 ? "+" : "") + v + " px");
            SetRow row = null;
            row = SliderRow(card, text(cur), (cur - lo) / (double)(hi - lo), true, f =>
            {
                int v = lo + (int)Math.Round(f * (hi - lo));
                if (v == cur) return;
                cur = v;
                SetCfg.Set(key, v.ToString(), false);
                row.Label = text(v); row.Invalidate();
                TopBar.PadNow();
            });
        }

        // Click to step through a few presets; the value is stored in dock.txt.
        void CycleRow(SetCard card, string label, string key, int[] opts, int def, string unit)
        {
            int cur;
            if (!int.TryParse(SetCfg.Get(key), out cur)) cur = def;
            Link(card, label, cur + unit, () =>
            {
                int i = Array.IndexOf(opts, cur);
                SetCfg.Set(key, opts[(i + 1) % opts.Length].ToString(), false);
                BuildPage(current);
            });
        }

        bool sysReady, sysBusy; int sBr = -1; bool? sNight, sWifi, sBt; float sVol = -1; bool sMuted;

        bool watchingDisplays;

        // One slider per connected display; the page rebuilds itself when a monitor comes or goes.
        void DisplaySliders(SetCard c, int br)
        {
            if (!watchingDisplays)
            {
                watchingDisplays = true;
                Action rebuild = () => { try { if (IsHandleCreated) BeginInvoke((Action)(() => { if (current == "sys-display") Reload(); })); } catch (Exception ignoredEx) { DockLog.Swallowed(ignoredEx); } };
                Displays.Changed += rebuild;
                Disposed += (s, e) => Displays.Changed -= rebuild;
            }
            List<DisplayInfo> screens = Displays.Shown();
            if (screens.Count == 0) SliderRow(c, "Brightness", br < 0 ? 0.5 : br / 100.0, br >= 0, v => Brightness.SetLatest((int)Math.Round(v * 100)));
            foreach (DisplayInfo d in screens)
            {
                string id = d.Id;
                int pct = d.Internal && br >= 0 ? br : d.Percent;
                string label = (!Displays.PerDisplay && d.Supported) || (screens.Count == 1 && d.Internal) ? "Brightness" : Typography.Safe(d.Name) + (d.Supported ? "" : " (no DDC/CI)");
                SliderRow(c, label, pct < 0 ? 0.5 : pct / 100.0, d.Supported, v => Displays.Set(id, (int)Math.Round(v * 100)));
            }
        }

        void DisplayControls()
        {
            Head("Display");
            SetCard c = NewCard();
            int br = sBr;
            DisplaySliders(c, br);
            bool? night = sNight;
            if (night.HasValue) ToggleAsync(c, "Night light", night, on => NightLight.Set(on), "Windows refused the Night light change.", null);
            else Open(c, "Night light", "ms-settings:nightlight");
            SetRow perRow = null, linkRow = null;
            Toggle(c, "External monitor brightness", Displays.Enabled, v => { SetCfg.SetBool(Displays.EnabledKey, v); perRow.Greyed = linkRow.Greyed = !v; Displays.Refresh(); });
            perRow = Toggle(c, "Show a slider per display", Displays.PerDisplay, v => { SetCfg.SetBool(Displays.PerDisplayKey, v); BeginInvoke((Action)(() => { if (current == "sys-display") BuildPage(current); })); });
            linkRow = Toggle(c, "Link all displays", Displays.Linked, v => SetCfg.SetBool(Displays.LinkKey, v));
            perRow.Greyed = linkRow.Greyed = !Displays.Enabled;
            Toggle(c, "Brightness pop-up", IslandCfg.BrightOn, v => SetCfg.SetBool("island-brightness", v));
            Toggle(c, "Scroll to adjust brightness and volume", WheelLevels.On, v => SetCfg.SetBool("wheel-levels", v));
            Toggle(c, "Reverse scroll direction on sliders", SetCfg.GetBool("wheel-levels-reverse", false), v => SetCfg.SetBool("wheel-levels-reverse", v));
            if (br < 0 && !Displays.List().Exists(d => d.Supported)) Note("No adjustable display found; check DDC/CI on the monitor.");

            Head("Sound");
            c = NewCard();
            float vol = sVol;
            bool hasAudio = vol >= 0;
            SetToggle muteT = null;
            SliderRow(c, "Output volume", hasAudio ? vol : 0, hasAudio, v =>
            {
                Audio.Volume = (float)v;
                if (muteT != null && muteT.On) { Audio.Muted = false; muteT.On = false; }
            });
            SetRow muteRow = Toggle(c, "Mute", hasAudio && sMuted, v => Audio.Muted = v);
            muteT = (SetToggle)muteRow.Widget;
            muteT.Enabled = hasAudio;
            if (!hasAudio) Note("No audio output device found.");
        }

        void NetworkControls()
        {
            Head("Wireless");
            SetCard c = NewCard();
            bool? wifi = sWifi, bt = sBt;
            Action refresh = () => { if (current == "sys-network") BuildPage("sys-network"); };
            const string refused = " Windows refused the change. It may need administrator rights, or a policy or hardware switch is blocking it.";
            ToggleAsync(c, "Wi-Fi", wifi, on => DeviceFeed.SetRadio("WiFi", on), "Couldn't change Wi-Fi." + refused, refresh);
            ToggleAsync(c, "Bluetooth", bt, on => DeviceFeed.SetRadio("Bluetooth", on), "Couldn't change Bluetooth." + refused, refresh);
            bool? air = wifi.HasValue || bt.HasValue ? (bool?)(wifi != true && bt != true) : null;
            ToggleAsync(c, "Airplane mode", air, on =>
            {
                bool ok = true;
                if (wifi.HasValue) ok &= DeviceFeed.SetRadio("WiFi", !on);
                if (bt.HasValue) ok &= DeviceFeed.SetRadio("Bluetooth", !on);
                return ok;
            }, "Couldn't change Airplane mode." + refused, refresh);
            string missing = (wifi == null ? "No Wi-Fi radio found on this PC. " : "") + (bt == null ? "No Bluetooth radio found on this PC." : "");
            statusNote = Note(missing.Trim());
            if (missing.Length == 0) Note("Turns Wi-Fi and Bluetooth off together.");
        }

        // Picker row; apply runs off the UI thread and returns false if Windows refused (the picker then reverts).
        SetRow PickerRow(SetCard card, string label, string[] options, int index, Func<int, bool> apply, string failMsg)
        {
            var row = new SetRow(label);
            var pk = new SetPicker();
            pk.Options = options;
            pk.Index = index;
            pk.Enabled = index >= 0;
            int prev = index;
            pk.Changed += n =>
            {
                int old = prev;
                prev = n;
                pk.Enabled = false;
                System.Threading.Tasks.Task.Run(() =>
                {
                    bool ok = false;
                    try { ok = apply(n); } catch (Exception ignoredEx) { DockLog.Swallowed(ignoredEx); }
                    OnUi(() =>
                    {
                        if (pk.IsDisposed) return;
                        pk.Enabled = true;
                        if (!ok) { prev = old; pk.Index = old; SetStatus(failMsg); }
                        else SetStatus("");
                    });
                });
            };
            row.SetWidget(pk);
            return card.Add(row);
        }

        static readonly int[] TimeoutMinutes = { 0, 1, 2, 3, 5, 10, 15, 20, 25, 30, 45, 60, 120, 180, 240, 300 };

        static string TimeoutText(int m)
        {
            if (m == 0) return "Never";
            if (m < 60) return m == 1 ? "1 minute" : m + " minutes";
            return m % 60 == 0 ? (m / 60 == 1 ? "1 hour" : m / 60 + " hours") : (m / 60) + " h " + (m % 60) + " min";
        }

        // Option list for a timeout picker; a value set elsewhere (say 7 minutes) is slotted in so it shows as selected.
        static string[] TimeoutOptions(int current, out List<int> values)
        {
            values = new List<int>(TimeoutMinutes);
            if (current >= 0 && !values.Contains(current)) { values.Add(current); values.Sort(); }
            return values.Select(TimeoutText).ToArray();
        }

        void TimeoutRow(SetCard card, string label, int current, Func<int, bool> set)
        {
            List<int> values;
            string[] opts = TimeoutOptions(current, out values);
            PickerRow(card, label, opts, current < 0 ? -1 : values.IndexOf(current), i => set(values[i]), "Windows refused the change to \"" + label + "\".");
        }

        void PowerControls()
        {
            SystemInfo.UpdateFast();
            const string refused = " Windows refused the change, which may need administrator rights or be blocked by policy.";
            Head("Battery");
            SetCard c = NewCard();
            bool battery = SystemInfo.HasBattery;
            Action refresh = () => { if (current == "sys-power") BuildPage("sys-power"); };
            if (!battery) Info(c, "Battery", "None detected (desktop PC)");
            else
            {
                string state = SystemInfo.Charging ? "Charging" : (SystemInfo.OnAc ? "Plugged in" : "On battery");
                Info(c, "Battery level", SystemInfo.BatteryPercent + "%  -  " + state);
                if (!SystemInfo.OnAc && SystemInfo.BatterySecondsLeft > 0)
                    Info(c, "Time remaining", (SystemInfo.BatterySecondsLeft / 3600) + " h " + (SystemInfo.BatterySecondsLeft % 3600 / 60) + " min");
                Info(c, "Battery Saver now", SetSys.BatterySaverOn() ? "On" : "Off");
                int lvl = SetSys.BatterySaverLevel();
                ToggleAsync(c, "Turn on Battery Saver automatically", lvl < 0 ? (bool?)null : lvl > 0, on => SetSys.SetBatterySaverLevel(on ? 20 : 0), "Couldn't change Battery Saver." + refused, refresh);
                int[] levels = { 0, 10, 20, 30, 40, 50 };
                int li = Array.IndexOf(levels, lvl);
                string[] lo = levels.Select(l => l == 0 ? "Never" : l + "%").ToArray();
                if (lvl >= 0 && li < 0) { lo = lo.Concat(new[] { lvl + "%" }).ToArray(); li = lo.Length - 1; }
                PickerRow(c, "Turn on Battery Saver at", lo, lvl < 0 ? -1 : li, i => SetSys.SetBatterySaverLevel(i < levels.Length ? levels[i] : lvl), "Couldn't change the Battery Saver level." + refused);
                if (lvl < 0) Note("Read-only: this PC hides the Battery Saver level.");
            }

            Head("Power mode");
            c = NewCard();
            int mode = SetSys.PowerMode();
            PickerRow(c, "Power mode", SetSys.OverlayNames, mode, i => SetSys.SetPowerMode(i), "Couldn't change the power mode." + refused);

            Head("Screen and sleep");
            c = NewCard();
            TimeoutRow(c, battery ? "Turn screen off - on battery" : "Turn screen off", SetSys.ScreenOffMinutes(false), m => SetSys.SetScreenOff(false, m));
            TimeoutRow(c, "Turn screen off - plugged in", SetSys.ScreenOffMinutes(true), m => SetSys.SetScreenOff(true, m));
            TimeoutRow(c, battery ? "Sleep - on battery" : "Sleep", SetSys.SleepMinutes(false), m => SetSys.SetSleep(false, m));
            TimeoutRow(c, "Sleep - plugged in", SetSys.SleepMinutes(true), m => SetSys.SetSleep(true, m));
            statusNote = Note("");
        }

        SetCard NewCard() { var c = new SetCard(); c.Tag = "card"; Add(c); return c; }

        void Add(Control c) { flow.Add(c); body.Controls.Add(c); }

        SetRow Toggle(SetCard card, string label, bool value, Action<bool> changed)
        {
            var row = new SetRow(label);
            var t = new SetToggle();
            t.On = value;
            t.Changed += (s, e) => changed(t.On);
            row.SetWidget(t);
            return card.Add(row);
        }

        SetRow Link(SetCard card, string label, string value, Action click)
        {
            var row = new SetRow(label);
            row.Value = value; row.Chevron = true; row.Click = click; row.Cursor = Cursors.Hand;
            return card.Add(row);
        }

        SetRow Info(SetCard card, string label, string value)
        {
            var row = new SetRow(label);
            row.Value = value;
            return card.Add(row);
        }

        SetRow Field(SetCard card, string label, string value, string hint, bool secret, Action<string> commit)
        {
            var row = new SetRow(label);
            var tb = new TextBox();
            tb.BorderStyle = BorderStyle.None;
            tb.BackColor = SetUi.Card; tb.ForeColor = SetUi.Text;
            tb.Font = Typography.Body();
            tb.TextAlign = HorizontalAlignment.Right;
            tb.Width = SetUi.S(260);
            tb.UseSystemPasswordChar = secret;
            tb.Text = value ?? "";
            string last = tb.Text;
            Action save = () => { string v = tb.Text.Trim(); if (v != last) { last = v; commit(v); } };
            tb.GotFocus += (s, e) => NameEditor.ThinCaret(tb);
            tb.Leave += (s, e) => save();
            tb.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; save(); card.Focus(); } };
            row.NoHover = true;
            row.SetWidget(tb);
            if (!string.IsNullOrEmpty(hint)) row.Value = null;
            return card.Add(row);
        }

        void Open(SetCard card, string label, string uri)
        {
            Link(card, label, null, () => SetUi.OpenTarget(uri));
        }

        void RestartRow(SetCard card)
        {
            Link(card, "Restart MacDock now", null, SetUi.RestartApp);
        }

        // A row that records a key combo: click it, press the shortcut (Esc cancels). Saved as "@<cfgKey> = Win+Tab".
        Action cancelCapture;
        readonly System.Windows.Forms.Timer captureTimer = new System.Windows.Forms.Timer();

        void CancelCapture()
        {
            captureTimer.Stop();
            if (HotkeyHook.Capture != null) HotkeyHook.Capture = null;
            if (cancelCapture != null) { var a = cancelCapture; cancelCapture = null; a(); }
        }

        protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); CancelCapture(); SetPopup.Dismiss(); }

        internal static readonly string[][] HotkeySlots =
        {
            new[] { "hotkey-spotlight", HotkeyHook.DefaultSpotlight, "Search (Spotlight)" },
            new[] { "hotkey-launchpad", HotkeyHook.DefaultLaunchpad, "Launchpad" },
            new[] { "hotkey-island-note", IslandForm.DefaultNoteKey, "Quick note" },
            new[] { "hotkey-island-calc", IslandForm.DefaultCalcKey, "Calculator" },
            new[] { "hotkey-island-siri", IslandForm.DefaultSiriKey, "Siri" },
            new[] { "hotkey-mission", HotkeyHook.DefaultMission, "Mission Control" },
            new[] { "hotkey-shot-full", "None", "Capture full screen" },
            new[] { "hotkey-shot-region", "None", "Capture selection" },
            new[] { "hotkey-shot-window", "None", "Capture window" },
            new[] { "hotkey-record", "None", "Start/stop recording" },
            new[] { "hotkey-record-window", "None", "Record window" },
            new[] { EmojiKeys.CfgKey, EmojiKeys.Default, "Emoji & Symbols" },
            new[] { "hotkey-dictation", Dictation.ToggleKey, "Start/stop dictation" },
            new[] { "hotkey-dictation-hold", "None", "Hold to talk" }
        };

        // Combinations Windows itself uses; a capture shortcut on one is kept, with a warning.
        static readonly string[] WindowsKeys = { "Win+Shift+S", "Win+Alt+R", "Win+Alt+PrintScreen", "Win+PrintScreen", "Alt+PrintScreen", "Alt+F4", "Alt+Tab", "Alt+Escape", "Alt+Space", "Ctrl+Escape", "Ctrl+Shift+Escape", "Win+L", "Win+D", "Win+E", "Win+R", "Win+G", "Win+V" };

        void CaptureWarning(string cfgKey, string text, int mods, int vk)
        {
            if (!CaptureKeys.Slots.Any(s => s[0] == cfgKey)) return;
            bool windows = WindowsKeys.Any(w => { int m, k; return HotkeyHook.TryParse(w, out m, out k) && m == mods && k == vk; });
            bool taken = CaptureKeys.Taken(cfgKey);
            if (!windows && !taken) return;
            string why = taken ? text + " is already taken by Windows or another app, so it won't work here. Pick a different combination."
                               : text + " is a Windows shortcut. MacDock may override it or never receive it.";
            BeginInvoke((Action)(() => MacBox.Show(this, why, "MacDock")));
        }

        const string RecDefaultKey = "Ctrl+Alt+Shift+R"; // the older on/off recording shortcut (rec-hotkey)

        // inline: no "Reset" row; the value is cleared with the row's x or a right-click.
        void HotkeyRow(SetCard card, string label, string cfgKey, string def, bool inline = false)
        {
            bool record = cfgKey == "hotkey-record";
            Func<string> show = () =>
            {
                string own = SetCfg.Get(cfgKey);
                if (!record || !RecCfg.Hotkey) return own ?? def;
                return own == null ? RecDefaultKey : own + ", " + RecDefaultKey;
            };
            var row = Link(card, label, show(), null);
            if (inline)
            {
                row.Chevron = false;
                if (show() != def) row.Clear = () =>
                {
                    CancelCapture();
                    SetCfg.Set(cfgKey, null, true);
                    if (record && RecCfg.Hotkey) RecCfg.Hotkey = false;
                    CaptureKeys.Apply();
                    BuildPage(current);
                };
            }
            row.Click = () =>
            {
                CancelCapture();
                row.Value = "Press shortcut... (Esc cancels)";
                row.Invalidate();
                cancelCapture = () => { row.Value = show(); row.Invalidate(); };
                captureTimer.Interval = 8000;
                captureTimer.Start();
                HotkeyHook.Capture = (mods, vk) =>
                {
                    HotkeyHook.Capture = null;
                    captureTimer.Stop();
                    cancelCapture = null;
                    if (vk == 0x1B && mods == 0) { row.Value = show(); row.Invalidate(); return; }
                    string text = HotkeyHook.Format(mods, vk);
                    int m, k;
                    if (!HotkeyHook.TryParse(text, out m, out k, inline)) { row.Value = show(); row.Invalidate(); MacBox.Show("Use at least one modifier key (Win, Ctrl, Alt or Shift) with the shortcut.", "MacDock"); return; }
                    // Refuse a combo another shortcut already uses.
                    int dm, dk;
                    foreach (string fixedKey in new[] { "Ctrl+Alt+Shift+D", RecCfg.Hotkey && !record ? RecDefaultKey : "" })
                        if (HotkeyHook.TryParse(fixedKey, out dm, out dk) && dm == m && dk == k)
                        {
                            row.Value = show(); row.Invalidate();
                            MacBox.Show(text + " is already used by " + (dk == 'D' ? "Dock keyboard focus" : "the recording shortcut") + ". Pick a different combination.", "MacDock");
                            return;
                        }
                    foreach (string[] other in HotkeySlots)
                    {
                        if (other[0] == cfgKey) continue;
                        int om, ok;
                        if (HotkeyHook.TryParse(SetCfg.Get(other[0]) ?? other[1], out om, out ok, true) && om == m && ok == k)
                        {
                            row.Value = show(); row.Invalidate();
                            MacBox.Show(text + " is already used by " + other[2] + ". Pick a different combination.", "MacDock");
                            return;
                        }
                    }
                    // One place for recording: Ctrl+Alt+Shift+R is the old switch, any other key replaces it.
                    bool old = record && text == RecDefaultKey;
                    SetCfg.Set(cfgKey, old ? null : text, true);
                    if (record && RecCfg.Hotkey != old) RecCfg.Hotkey = old;
                    HotkeyHook.Reload();
                    CaptureKeys.Apply();
                    EmojiKeys.Apply();
                    row.Value = text;
                    row.Invalidate();
                    if (inline) BeginInvoke((Action)(() => BuildPage(current)));
                    CaptureWarning(cfgKey, text, m, k);
                };
            };
            if (!inline) Link(card, "Reset " + label + " shortcut", def, () => { CancelCapture(); SetCfg.Set(cfgKey, null, true); HotkeyHook.Reload(); CaptureKeys.Apply(); EmojiKeys.Apply(); BuildPage(current); });
        }

        // ----- backup & restore -----

        static void WriteBackup(string zipPath)
        {
            if (File.Exists(zipPath)) File.Delete(zipPath);
            using (ZipArchive z = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                if (File.Exists(AppPaths.Config)) z.CreateEntryFromFile(AppPaths.Config, "dock.txt");
                if (File.Exists(AppPaths.IconMap)) z.CreateEntryFromFile(AppPaths.IconMap, "iconmap.txt");
                if (Directory.Exists(AppPaths.IconsDir))
                    foreach (string f in Directory.GetFiles(AppPaths.IconsDir, "*", SearchOption.AllDirectories))
                        z.CreateEntryFromFile(f, "icons/" + f.Substring(AppPaths.IconsDir.Length).TrimStart('\\', '/').Replace('\\', '/'));
            }
        }

        void DoBackup()
        {
            using (var d = new MacSaveDialog())
            {
                d.Title = "Back up MacDock settings";
                d.Filter = "Zip archive (*.zip)|*.zip";
                d.FileName = "MacDock-backup-" + DateTime.Now.ToString("yyyyMMdd") + ".zip";
                if (d.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    WriteBackup(d.FileName);
                    MacBox.Show("Backup saved to\n" + d.FileName, "MacDock", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex) { MacBox.Show("Backup failed:\n" + ex.Message, "MacDock", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            }
        }

        static string SafeDestination(string name)
        {
            name = name.Replace('\\', '/');
            if (name == "dock.txt") return AppPaths.Config;
            if (name == "iconmap.txt") return AppPaths.IconMap;
            if (!name.StartsWith("icons/", StringComparison.OrdinalIgnoreCase) || name.EndsWith("/")) return null;
            string full = Path.GetFullPath(Path.Combine(AppPaths.IconsDir, name.Substring(6)));
            string root = Path.GetFullPath(AppPaths.IconsDir).TrimEnd('\\') + "\\";
            return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? full : null; // never write outside the icons folder
        }

        void InstallIconPack(string source)
        {
            string err;
            int n = IconPack.InstallPack(source, out err);
            if (n < 0) { MacBox.Show(err, "MacDock", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            IconChoice.Changed();
            BuildPage("icons");
            MacBox.Show("Installed " + n + " icon(s). They show for apps whose name matches a file name.", "MacDock", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        void DoRestore()
        {
            using (var d = new MacOpenDialog())
            {
                d.Title = "Restore MacDock settings";
                d.Filter = "Zip archive (*.zip)|*.zip";
                if (d.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    var plan = new List<KeyValuePair<ZipArchiveEntry, string>>();
                    using (ZipArchive z = ZipFile.OpenRead(d.FileName))
                    {
                        foreach (ZipArchiveEntry en in z.Entries)
                        {
                            string dest = SafeDestination(en.FullName);
                            if (dest != null) plan.Add(new KeyValuePair<ZipArchiveEntry, string>(en, dest));
                        }
                        if (plan.Count == 0) { MacBox.Show("That zip has no MacDock settings (dock.txt, iconmap.txt or icons/).", "MacDock", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }

                        string safety = Path.Combine(AppPaths.DataDir, "backups", "before-restore-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".zip");
                        Directory.CreateDirectory(Path.GetDirectoryName(safety));
                        WriteBackup(safety);

                        foreach (var item in plan)
                        {
                            Directory.CreateDirectory(Path.GetDirectoryName(item.Value));
                            SettingsStore.Replace(item.Value, () => item.Key.ExtractToFile(item.Value, true));
                        }
                        HotkeyHook.Reload();
                        if (MacBox.Show("Restored " + plan.Count + " file(s). Your previous files were saved to\n" + safety + "\n\nRestart MacDock now to apply everything?", "MacDock", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                            SetUi.RestartApp();
                        else ApplyTheme(SetUi.WantDark());
                    }
                }
                catch (Exception ex) { MacBox.Show("Restore failed:\n" + ex.Message, "MacDock", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            }
        }

        static Action Confirm(string question, Action action)
        {
            return () => { if (MacBox.Show(question, "MacDock", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes) action(); };
        }

        const string Personalize = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        const string Advanced = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

        void BuildPage(string key)
        {
            bool same = key == filledKey; // a setting changed on the page being shown: it must not move
            int keep = same ? scroll : returnTo;
            if (filledKey != null && !same) pageScroll[filledKey] = scroll;
            bool waits = (key == "sys-display" || key == "sys-network") && !sysReady;
            if (!(same && waits)) ClearBody(); // while fresh values are fetched the filled page stays up
            current = key;
            if (waits)
            {
                // WMI / WinRT radio queries can take seconds: fetch off the UI thread, then rebuild this page with the answers.
                if (!sysBusy)
                {
                    sysBusy = true;
                    System.Threading.Tasks.Task.Run(() =>
                    {
                        try
                        {
                            if (key == "sys-display") { sBr = Brightness.GetInternal(); Displays.WaitList(4000); sNight = NightLight.IsOn(); sVol = Audio.Volume; sMuted = sVol >= 0 && Audio.Muted; }
                            else { sWifi = DeviceFeed.RadioOn("WiFi"); sBt = DeviceFeed.RadioOn("Bluetooth"); }
                        }
                        catch (Exception ex) { Program.Log(ex); }
                        sysReady = true; sysBusy = false;
                        try { BeginInvoke((Action)(() => { if (current == key) BuildPage(key); })); } catch (Exception ignoredEx) { DockLog.Swallowed(ignoredEx); }
                    });
                }
                if (flow.Count == 0) { Note("Loading…"); Relayout(); } // never an empty page while waiting
                AttachBody();
                return;
            }
            if (key == "search") { returnTo = 0; BuildSearch(); AttachBody(); return; }
            bool quiet = same && Visible && IsHandleCreated; // swap in place without a flash
            if (quiet) SendMessage(viewport.Handle, 0x000B, IntPtr.Zero, IntPtr.Zero);
            try
            {
                FillPage(key);
                scroll = keep; returnTo = 0;
                Relayout(); // clamps the offset to the new page height
                Kin.Jump(scroll);
                AttachBody();
                filledKey = key;
            }
            finally { if (quiet) { SendMessage(viewport.Handle, 0x000B, (IntPtr)1, IntPtr.Zero); PaintNow(); } }
            FocusPendingHit();
        }

    }
}
