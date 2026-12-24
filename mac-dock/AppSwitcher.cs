// Alt+Tab as Command-Tab on a Mac: one row of large icons, one per open app, the app used last first. Letting go of Alt opens
// the chosen one with all its windows. A quick tap goes straight to the previous app and shows nothing.
//
// While Alt is held: Tab / Right next, Shift+Tab / Left / ` previous, Home / End, the pointer picks too, Up / Down shows the
// app's windows, Q quits it (its windows are asked to close), H hides it (minimizes) and shows it again, Esc cancels.
// Alt+` without the switcher goes round the windows of the app in front, like Command-`.
//
// Windows owns Alt+Tab, so the keys come from MacDock's keyboard hook (HotkeyHook) and never reach Windows. The hook only
// notes what to do; the work is posted and runs after it returned. Ctrl+Alt+Tab still opens Windows' own switcher.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MacDock
{
    static class AppSwitcher
    {
        const int Tab = 0x09, Enter = 0x0D, Esc = 0x1B, End = 0x23, Home = 0x24, Left = 0x25, Up = 0x26, Right = 0x27, Down = 0x28, H = 0x48, Q = 0x51, Tick = 0xC0, TickPlace = 0x29; // the key above Tab
        const int ShowAfter = 110; // ms Alt must stay down before the row appears

        public static bool On { get { return SetCfg.GetBool("app-switcher", true); } }

        public static bool RoundOn { get { return SetCfg.GetBool("window-round", true); } } // Alt+`

        internal sealed class App
        {
            public string Key, Label;
            public Bitmap Icon;
            public int Badge;
            public List<IntPtr> Windows; // front first
        }

        // ---------- keys (called inside the hook, on the UI thread: must return at once) ----------

        static bool active;                                                  // the keys are ours until Alt goes up
        static readonly Dictionary<int, int> eaten = new Dictionary<int, int>(); // keys whose press was kept from Windows -> when; their release is kept too

        // True: Windows and the other apps must not see this key.
        internal static bool Key(int vk, int scan, bool down, Action<Action> later)
        {
            if (vk == 0xE8) return false; // our own "unassigned key", see Hush
            bool alt = vk == 0x12 || vk == 0xA4 || vk == 0xA5;
            if (alt && !down) { active = false; later(Release); return false; }
            if (!down) return eaten.Remove(vk);
            bool shift = HotkeyHook.IsDown(0x10), held = HotkeyHook.IsDown(0x12);
            if (active && !held) { active = false; later(Release); } // its release was missed (a UAC prompt, the lock screen)
            // Still held since an earlier press. An old entry is one whose release went to a window that hides its keys from us.
            int at; bool repeat = eaten.TryGetValue(vk, out at) && unchecked(Environment.TickCount - at) < 1000;
            if (!active)
            {
                bool tick = vk == Tick && (scan == TickPlace || scan == 0); // on other layouts this code is a letter key elsewhere
                bool plain = held && !HotkeyHook.IsDown(0x11) && !HotkeyHook.IsDown(0x5B) && !HotkeyHook.IsDown(0x5C);
                if (plain && (vk == Tab && On || tick && RoundOn) && !HotkeyHook.IsUsers(HotkeyHook.ModAlt | (shift ? HotkeyHook.ModShift : 0), vk)) // the user's own shortcut wins
                {
                    eaten[vk] = Environment.TickCount;
                    Hush();
                    if (tick) { later(() => Round(shift ? -1 : 1)); return true; }
                    active = true;
                    later(() => Start(shift));
                    return true;
                }
                if (repeat) { eaten[vk] = Environment.TickCount; return true; } // Alt went up first: the held key must not type into the app
                eaten.Remove(vk);
                return false;
            }
            if (alt || vk == 0x10 || vk == 0x11 || (vk >= 0xA0 && vk <= 0xA3) || vk == 0x5B || vk == 0x5C) return false; // modifiers pass
            eaten[vk] = Environment.TickCount;
            Hush();
            later(() => Press(vk, shift, repeat));
            return true;
        }

        // The app in front saw Alt go down and will see it go up. Nothing in between would open its menu bar; an unassigned key does not.
        static void Hush()
        {
            NativeMethods.keybd_event(0xE8, 0, 0, UIntPtr.Zero);
            NativeMethods.keybd_event(0xE8, 0, 2, UIntPtr.Zero);
        }

        // ---------- one use of the switcher (UI thread) ----------

        static int session;            // counts up; a worker's late answer to an older one is dropped
        static bool open, ready, let;  // in use; the apps are known; Alt was let go before they were
        static List<App> apps;
        static int index;
        static readonly List<KeyValuePair<int, bool>> early = new List<KeyValuePair<int, bool>>(); // keys pressed before the apps were known
        static AppSwitcherPanel panel;
        static Task<Bitmap> behind; static Rectangle behindAt;
        static Timer watch; static Stopwatch since;
        static App hid;                      // just hidden with H: letting go of Alt leaves it hidden
        static IntPtr going; static int goingAt; // where the last switch leads, while Windows still has the old window in front

        // A second Alt+Tab while a first, already let go, still waits for its list: it runs when that one is done.
        static readonly Queue<Action> after = new Queue<Action>();
        static bool draining;
        static bool Wait(Action a)
        {
            if (draining || !(after.Count > 0 || (open && let && !ready))) return false;
            after.Enqueue(a);
            return true;
        }
        static void Drain()
        {
            if (draining) return;
            draining = true;
            try { while (after.Count > 0 && !(open && let && !ready)) after.Dequeue()(); }
            finally { draining = false; }
        }

        static void Start(bool shift)
        {
            if (Wait(() => Start(shift))) return;
            Begin();
            Press(Tab, shift, false);
        }

        // The window in front, or the one a switch is just bringing there.
        static IntPtr InFront()
        {
            IntPtr now = DockForm.OwnerRoot(Win32.GetForegroundWindow());
            return going != IntPtr.Zero && going != now && unchecked(Environment.TickCount - goingAt) < 1000 && NativeMethods.IsWindow(going) ? going : now;
        }
        internal static void Arrived(IntPtr h) { if (h == going) going = IntPtr.Zero; }

        static void Begin()
        {
            Finish();
            DockForm dock = DockForm.Instance;
            if (dock == null || dock.IsDisposed) return;
            open = true; ready = let = false; index = 0; apps = null; early.Clear(); hid = null;
            int mine = ++session;
            since = Stopwatch.StartNew();
            // Read off the UI thread: a frozen app must not hold up the keys.
            Task.Run(() => DockForm.EnumerateRunningWindows()).ContinueWith(t =>
            {
                if (t.IsFaulted) Program.Log(t.Exception);
                try { dock.BeginInvoke((Action)(() => { if (mine == session && open) Known(t.IsFaulted ? null : t.Result); })); } catch (InvalidOperationException) { }
            });
            if (watch == null) { watch = new Timer { Interval = 30 }; watch.Tick += (s, e) => Watch(); }
            watch.Start();
        }

        static void Known(Dictionary<string, List<IntPtr>> running)
        {
            IntPtr now = InFront();
            apps = running == null ? new List<App>() : DockForm.Instance.SwitcherApps(running, now);
            if (apps.Count == 0) { Finish(); Drain(); return; }
            bool front = apps[0].Windows.Contains(now);
            ready = true;
            index = front ? 0 : -1; // from the bare desktop the first Tab goes to the app used last
            var keys = early.ToList(); early.Clear();
            bool gone = let; // Alt is up already
            bool was = draining; draining = true; // these are this session's own keys: not behind the ones that wait
            try { foreach (var k in keys) Press(k.Key, k.Value, false); }
            finally { draining = was; }
            if (gone && open) { if (ready) Commit(); else let = true; } // not ready: Esc and Tab again, the new one ends when its list is here
            Drain();
            if (open && ready) Prepare(); // not one that just started and has no list yet
        }

        // Next place in a row of n. A fresh press goes round; a key held down stops at the end, as on a Mac.
        internal static int Next(int at, int n, int step, bool repeat)
        {
            if (n <= 0) return 0;
            if (at < 0) return step > 0 ? 0 : n - 1;
            int to = at + step;
            if (repeat) return Math.Max(0, Math.Min(n - 1, to));
            return (to % n + n) % n;
        }

        static void Press(int vk, bool shift, bool repeat)
        {
            if (Wait(() => Press(vk, shift, repeat))) return;
            if (!open) { if (vk == Tab && !repeat) Start(shift); return; } // after Esc, with Alt still down: again from the start
            if (!ready) { if (!repeat) early.Add(new KeyValuePair<int, bool>(vk, shift)); return; }
            int was = index;
            if (vk == Tab) index = Next(index, apps.Count, shift ? -1 : 1, repeat);
            else if (vk == Right) index = Next(index, apps.Count, 1, repeat);
            else if (vk == Left || vk == Tick) index = Next(index, apps.Count, -1, repeat);
            else if (vk == Home) index = 0;
            else if (vk == End) index = apps.Count - 1;
            else if (repeat) return;
            else if (vk == Esc) { Finish(); return; }
            else if (vk == Enter) { Commit(); return; }
            else if (vk == Up || vk == Down) { Expose(); return; }
            else if (vk == Q) { Quit(); return; }
            else if (vk == H) { HideOrShow(); return; }
            else return;
            if (index != was) hid = null;
            if (panel != null) panel.Redraw();
        }

        static void Release()
        {
            if (Wait(Release)) return;
            ring = null;
            if (!open) return;
            if (!ready) { let = true; return; }
            if (hid != null && hid == Chosen) Finish(); else Commit();
        }

        internal static void Pick(int i) { if (open && ready && i >= 0 && i < apps.Count && i != index) { index = i; hid = null; if (panel != null) panel.Redraw(); } }
        internal static void Click(int i) { if (open && ready && i >= 0 && i < apps.Count) { index = i; Commit(); } }

        static App Chosen { get { return ready && index >= 0 && index < apps.Count ? apps[index] : null; } }

        static void Commit()
        {
            App a = Chosen;
            Finish();
            if (a == null) return;
            var live = a.Windows.Where(NativeMethods.IsWindow).ToList();
            if (live.Count == 0) return;
            var up = live.Where(h => !NativeMethods.IsIconic(h)).ToList();
            IntPtr main = up.Count > 0 ? up[0] : live[0];
            Program.Log("SWITCH to " + a.Label + " after " + since.ElapsedMilliseconds + " ms");
            MissionControl.DismissForLaunch();
            going = main; goingAt = Environment.TickCount;
            WinUtil.FocusQuiet(main);
            if (up.Count > 1) Task.Run(() => Together(up));
        }

        // The app's other windows come along, right behind the one in front.
        static void Together(List<IntPtr> windows)
        {
            for (int i = 0; i < 40 && DockForm.OwnerRoot(Win32.GetForegroundWindow()) != windows[0]; i++) System.Threading.Thread.Sleep(15);
            if (DockForm.OwnerRoot(Win32.GetForegroundWindow()) != windows[0]) return;
            windows = windows.Where((h, i) => i == 0 || (NativeMethods.GetWindowLong(h, -20) & 8) == 0).ToList(); // one kept on top of all others stays there
            for (int i = 1; i < windows.Count; i++)
                Native.SetWindowPos(windows[i], windows[i - 1], 0, 0, 0, 0, 0x1 | 0x2 | 0x10 | 0x200 | 0x4000); // no size, move, focus or owner change; do not wait
        }

        static void Expose()
        {
            App a = Chosen;
            Finish();
            IntPtr w = a == null ? IntPtr.Zero : a.Windows.FirstOrDefault(h => NativeMethods.IsWindow(h) && !NativeMethods.IsIconic(h));
            if (w != IntPtr.Zero && GestureOverview.Begin(w)) GestureOverview.Settle(true);
        }

        // Only asks the windows to close, like their red button: an app with unsaved work can still ask, and MacDock never quits.
        static void Quit()
        {
            App a = Chosen;
            if (a == null) return;
            foreach (IntPtr h in a.Windows) Win32.PostMessage(h, WinUtil.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
        }

        static void HideOrShow()
        {
            App a = Chosen;
            if (a == null) return;
            bool up = hid != a && a.Windows.Any(h => !NativeMethods.IsIconic(h));
            foreach (IntPtr h in a.Windows)
                if (NativeMethods.IsIconic(h) != up) NativeMethods.ShowWindowAsync(h, up ? 6 : 9); // minimize; restore (maximized ones too)
            hid = up ? a : null;
        }

        static void Watch()
        {
            if (!open) { watch.Stop(); return; }
            if (active && !HotkeyHook.IsDown(0x12)) { active = false; Release(); return; } // the hook missed the release
            if (!ready) { if (since.ElapsedMilliseconds > 3000) { Program.Log("SWITCHER gave up: no list of windows"); Finish(); Drain(); } return; }
            // An app that quit (or went to the tray) leaves the row.
            App at = Chosen;
            if (apps.RemoveAll(a => !a.Windows.Any(h => NativeMethods.IsWindow(h) && NativeMethods.IsWindowVisible(h))) > 0)
            {
                if (apps.Count == 0) { Finish(); return; }
                int still = apps.IndexOf(at);
                index = still >= 0 ? still : Math.Min(Math.Max(0, index), apps.Count - 1);
                if (panel != null) { panel.Fit(); panel.Redraw(); }
            }
            if (panel == null && since.ElapsedMilliseconds >= ShowAfter && (behind == null || behind.IsCompleted)) Show();
        }

        // The glass needs a picture of the screen behind it: taken while the row is not yet due.
        static void Prepare()
        {
            behind = null;
            if (LiveBlur.On) return;
            Rectangle at = behindAt = AppSwitcherPanel.Place(apps.Count);
            behind = Task.Run(() => GlassPanel.CaptureBlur(at, false, GlassPanel.LiquidBlur));
        }

        static void Show()
        {
            Bitmap b = null;
            if (behind != null) { if (behind.IsFaulted) Program.Log(behind.Exception); else b = behind.Result; behind = null; }
            panel = new AppSwitcherPanel(() => apps, () => index, b, behindAt);
            panel.Show();
            panel.Redraw();
            Program.Log("SWITCHER shown after " + since.ElapsedMilliseconds + " ms, " + apps.Count + " apps");
        }

        static void Finish()
        {
            open = ready = let = false;
            session++;
            if (watch != null) watch.Stop();
            if (behind != null) { behind.ContinueWith(t => { if (t.Status == TaskStatus.RanToCompletion && t.Result != null) t.Result.Dispose(); }); behind = null; }
            if (panel != null) { AppSwitcherPanel p = panel; panel = null; p.Close(); p.Dispose(); }
        }

        // ---------- Alt+`: the windows of the app in front ----------

        static List<IntPtr> ring; static int ringAt; // while Alt is held

        static void Round(int step)
        {
            if (ring == null)
            {
                IntPtr now = InFront();
                foreach (var app in DockForm.EnumerateRunningWindows())
                    if (app.Value.Contains(now)) ring = app.Value.Where(h => !NativeMethods.IsIconic(h)).ToList();
                if (ring == null) return;
                ringAt = Math.Max(0, ring.IndexOf(now));
            }
            ring.RemoveAll(h => !NativeMethods.IsWindow(h));
            if (ring.Count < 2) return;
            ringAt = Next(Math.Min(ringAt, ring.Count - 1), ring.Count, step, false);
            WinUtil.FocusHeld(ring[ringAt]);
        }
    }

    sealed partial class DockForm
    {
        // Window -> when it was last in front (a running number), from Windows' shell messages.
        static readonly Dictionary<IntPtr, int> usedAt = new Dictionary<IntPtr, int>();
        static int uses;

        // The window as EnumerateRunningWindows lists it: a dialog's owner, but not an owner that is hidden, and not past a
        // window with a taskbar button of its own.
        internal static IntPtr OwnerRoot(IntPtr h)
        {
            if (h == IntPtr.Zero) return h;
            h = GetAncestor(h, 2); // GA_ROOT
            for (int i = 0; i < 16 && (NativeMethods.GetWindowLong(h, GWL_EXSTYLE) & WS_EX_APPWINDOW) == 0; i++)
            {
                IntPtr o = NativeMethods.GetWindow(h, 4); // GW_OWNER
                if (o == IntPtr.Zero || !NativeMethods.IsWindowVisible(o)) break;
                h = o;
            }
            return h;
        }

        static void NoteUsed(IntPtr h)
        {
            h = OwnerRoot(h);
            if (h == IntPtr.Zero) return;
            AppSwitcher.Arrived(h);
            usedAt[h] = ++uses;
            if (usedAt.Count > 400) foreach (IntPtr gone in usedAt.Keys.Where(k => !NativeMethods.IsWindow(k)).ToList()) usedAt.Remove(gone);
        }

        // One entry per open app, the one used last first.
        internal List<AppSwitcher.App> SwitcherApps(Dictionary<string, List<IntPtr>> running, IntPtr front)
        {
            if (front != IntPtr.Zero) usedAt[front] = ++uses;
            var place = new Dictionary<IntPtr, int>(); // windows not used since MacDock started: by how they are stacked
            for (IntPtr h = NativeMethods.GetWindow(Handle, 0); h != IntPtr.Zero && place.Count < 5000; h = NativeMethods.GetWindow(h, 2)) if (!place.ContainsKey(h)) place[h] = place.Count; else break;
            Func<IntPtr, long> rank = h =>
            {
                int n;
                if (usedAt.TryGetValue(h, out n)) return n + 100000L;
                return (NativeMethods.IsIconic(h) ? -100000L : 0) - (place.TryGetValue(h, out n) ? n : 9999);
            };
            var list = new List<AppSwitcher.App>();
            foreach (var kv in running)
            {
                if (kv.Value.Count == 0) continue;
                Item it = items.FirstOrDefault(x => x.Kind == Kind.App && x.Icon != null && string.Equals(x.Target, kv.Key, StringComparison.OrdinalIgnoreCase))
                    // a web app's shortcut shares windows with its browser: the browser goes first
                    ?? items.OrderBy(x => Pwa.IdOfTarget(x.Target) != null).FirstOrDefault(x => (x.Kind == Kind.App || IsSettingsGear(x)) && x.Icon != null && x.Handles.Any(kv.Value.Contains))
                    ?? NewItem(Kind.App, kv.Key, null, null, 1, running); // just opened, or inside an app folder
                list.Add(new AppSwitcher.App { Key = kv.Key, Label = it.Label, Icon = it.Icon, Badge = it.Badge, Windows = kv.Value.OrderByDescending(rank).ToList() });
            }
            return list.OrderByDescending(a => rank(a.Windows[0])).ToList();
        }
    }

    // The row of icons on the Dock's display. It never takes the focus.
    sealed class AppSwitcherPanel : Form
    {
        const float Icon = 96, Gap = 10, Pad = 22, Name = 30, Smallest = 16; // at 100% scaling

        readonly Func<List<AppSwitcher.App>> apps;
        readonly Func<int> index;
        readonly Bitmap behind; readonly Rectangle behindAt;
        Surface surface;
        Point mouse;
        static Font font;

        public AppSwitcherPanel(Func<List<AppSwitcher.App>> apps, Func<int> index, Bitmap behind, Rectangle behindAt)
        {
            this.apps = apps; this.index = index; this.behind = behind; this.behindAt = behindAt;
            Text = "MacDock App Switcher";
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.Manual; TopMost = true;
            mouse = Cursor.Position; // a pointer that only happens to be there picks nothing
            Bounds = Place(apps().Count);
        }

        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get { CreateParams cp = base.CreateParams; cp.ExStyle |= 0x80000 | 0x80 | 0x08000000 | 0x8; return cp; } // layered, tool window, no focus, topmost
        }

        // Size of an icon, in pixels: smaller when the row would not fit the display.
        static float IconSize(int n, Rectangle area, float s)
        {
            float room = area.Width * 0.94f - 2 * Pad * s - n * Gap * s;
            return Math.Max(Smallest * s, Math.Min(Icon * s, room / Math.Max(1, n)));
        }

        public static Rectangle Place(int n)
        {
            Rectangle area = DockForm.DockScreen.Bounds;
            float s = Dpi.Of(area), icon = IconSize(n, area, s);
            int w = (int)Math.Ceiling(Math.Min(area.Width, n * (icon + Gap * s) + 2 * Pad * s)), h = (int)Math.Ceiling(icon + Gap * s + (Pad + Name + 8) * s);
            return new Rectangle(area.Left + (area.Width - w) / 2, area.Top + (area.Height - h) / 2, w, h);
        }

        public void Fit()
        {
            Bounds = Place(apps().Count);
            if (surface != null) { surface.Dispose(); surface = null; }
        }

        RectangleF Cell(int i)
        {
            Rectangle area = DockForm.DockScreen.Bounds;
            float s = Dpi.Of(area), c = IconSize(apps().Count, area, s) + Gap * s;
            return new RectangleF(Pad * s + i * c, Pad * s, c, c);
        }

        public void Redraw()
        {
            if (IsDisposed || !IsHandleCreated) return;
            List<AppSwitcher.App> list = apps();
            int at = index();
            float s = Dpi.Of(DockForm.DockScreen), radius = 38 * s;
            if (surface == null) { surface = new Surface(Width, Height); surface.Bitmap.SetResolution(96, 96); }
            using (Graphics g = surface.Begin())
            {
                g.SmoothingMode = SmoothingMode.AntiAlias; g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                Typography.Prepare(g);
                var all = new Rectangle(0, 0, Width, Height);
                bool light = Theme.Light;
                if (behind != null)
                {
                    var o = new Point(behindAt.X - Left, behindAt.Y - Top);
                    light = Theme.Light && LiquidGlass.Luma(behind, new Rectangle(-o.X, -o.Y, Width, Height)) > 200;
                    LiquidGlass.Draw(g, all, radius, s, light, false, behind, o, false);
                }
                else
                {
                    int a = LiveBlur.Here ? (light ? 150 : 120) : 245;
                    var edge = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
                    using (GraphicsPath p = Layered.RoundedRect(edge, radius))
                    using (var b = new SolidBrush(light ? Color.FromArgb(a, 246, 246, 249) : Color.FromArgb(a, 30, 31, 37))) g.FillPath(b, p);
                    if (GlassRim.On) GlassRim.Draw(g, edge, radius, 1f, false, null, GlassRim.Soft);
                }

                for (int i = 0; i < list.Count; i++)
                {
                    RectangleF c = Cell(i);
                    if (i == at)
                        using (GraphicsPath p = Layered.RoundedRect(RectangleF.Inflate(c, -1 * s, -1 * s), c.Width * 0.24f))
                        using (var b = new SolidBrush(light ? Color.FromArgb(38, 0, 0, 0) : Color.FromArgb(58, 255, 255, 255))) g.FillPath(b, p);
                    RectangleF icon = RectangleF.Inflate(c, -Gap * s / 2 - c.Width * 0.03f, -Gap * s / 2 - c.Width * 0.03f);
                    if (list[i].Icon != null) g.DrawImage(list[i].Icon, icon);
                    DockForm.DrawBadge(g, list[i].Badge, RectangleF.Inflate(icon, -icon.Width * 0.04f, -icon.Height * 0.04f));
                }
                if (at >= 0 && at < list.Count) DrawName(g, list[at].Label, Cell(at), s, light);
            }
            if (behind == null) LiveBlur.Set(this, new GlassShape(new RectangleF(0.5f, 0.5f, Width - 2f, Height - 2f), radius));
            surface.Present(Handle, Left, Top);
        }

        // The chosen app's name under its icon; it may be wider than the icon but stays inside the glass.
        void DrawName(Graphics g, string name, RectangleF cell, float s, bool light)
        {
            if (string.IsNullOrEmpty(name)) return;
            if (font == null) font = Typography.Text(10.5f, Weight.Medium);
            string text = Typography.Safe(name);
            Font f = Typography.FontFor(font, text);
            GraphicsState st = g.Save();
            g.ScaleTransform(s, s);
            float room = Width / s - 32, w = Math.Min(room, g.MeasureString(text, f, PointF.Empty, StringFormat.GenericTypographic).Width + 4);
            float x = Math.Max(16, Math.Min(Width / s - 16 - w, (cell.Left + cell.Width / 2) / s - w / 2));
            using (var fmt = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter })
            using (var b = new SolidBrush(light ? Color.FromArgb(28, 28, 30) : Color.White))
            {
                fmt.FormatFlags |= StringFormatFlags.NoWrap;
                g.DrawStringAA(text, f, b, new RectangleF(x, cell.Bottom / s + 3, w, Name - 4), fmt);
            }
            g.Restore(st);
        }

        int Hit(Point p) { for (int i = 0; i < apps().Count; i++) if (Cell(i).Contains(p)) return i; return -1; }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (Cursor.Position == mouse) return;
            mouse = Cursor.Position;
            AppSwitcher.Pick(Hit(e.Location));
        }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) AppSwitcher.Click(Hit(e.Location)); }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x21) { m.Result = (IntPtr)3; return; } // WM_MOUSEACTIVATE: keep the focus where it is
            base.WndProc(ref m);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { if (surface != null) surface.Dispose(); surface = null; if (behind != null) { LiquidGlass.Forget(behind); behind.Dispose(); } }
            base.Dispose(disposing);
        }
    }
}
