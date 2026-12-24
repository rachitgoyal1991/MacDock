// Click the wallpaper beside the dock and the open windows slide down off the screen, leaving the top of each in view
// beside the dock (the owner wants them to go down; macOS sends them to the sides). Any click on the wallpaper or on those tops, or switching to one of
// the windows (its dock icon, Alt+Tab), slides them back where they were. Nothing is minimized or hidden: the
// windows are only moved. What is seen sliding are live pictures of them, all placed in the same frame: each app moving its own window
// made them stutter and trail. The windows themselves wait below the screen meanwhile. The windows come back when MacDock exits.
// Setting "reveal-slide" = false goes back to Windows' own Show Desktop (Win+D).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace MacDock
{
    static class DesktopSlide
    {
        delegate bool EnumProc(IntPtr h, IntPtr l);
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc p, IntPtr l);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
        [DllImport("user32.dll", EntryPoint = "GetWindowLong")] static extern int GetStyleEx(IntPtr h, int index);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, uint flags);
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] struct WINDOWPLACEMENT { public int length, flags, showCmd; public POINT ptMinPosition, ptMaxPosition; public RECT rcNormalPosition; }
        [DllImport("user32.dll")] static extern bool GetWindowPlacement(IntPtr h, ref WINDOWPLACEMENT p);
        [DllImport("user32.dll")] static extern bool SetWindowPlacement(IntPtr h, ref WINDOWPLACEMENT p);
        [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
        [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public int flags; }
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
        [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr m, ref MONITORINFO i);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int value, int size);

        const int GWL_EXSTYLE = -20, WS_EX_TOOLWINDOW = 0x80, WS_EX_APPWINDOW = 0x40000, WS_EX_NOACTIVATE = 0x08000000, DWMWA_CLOAKED = 14;
        const uint SWP_NOSIZE = 1, SWP_NOZORDER = 4, SWP_NOACTIVATE = 0x10, SWP_ASYNCWINDOWPOS = 0x4000;
        const int Edge = 22, Lower = 38;     // logical pixels: the least of each window that stays in view, and how far below the dock's top edge it rests
        const double SlideOut = 0.45, SlideBack = 0.38; // seconds
        delegate void WinEventProc(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time);
        [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc p, uint pid, uint tid, uint flags);
        [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint flags);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out RECT value, int size);

        sealed class Slid { public IntPtr H; public Point Home, Away, Park, SeenHome, SeenAway, Cur, From; public Size Seen; // Seen*, Cur, From: the visible frame, without the invisible border
            public bool Zoomed; public WINDOWPLACEMENT Placed; public RECT Rect; }

        static readonly List<Slid> windows = new List<Slid>();
        static VsyncDriver driver;           // steps with the display, so the slide is even
        static readonly List<FrameSide> frame = new List<FrameSide>();
        static Picture picture;              // what is seen while they move
        static double shade, shadeFrom;      // 0 (no frame) to 1
        static IntPtr hook; static WinEventProc onFront; // held: Windows keeps only the pointer
        static volatile HashSet<IntPtr> held = new HashSet<IntPtr>();
        static readonly FrameClock clock = new FrameClock();
        static readonly object moving = new object(); // the steps run on the driver's thread: a busy dock must not hold up a frame
        static int run;                      // counts the slides, so that the end of one that was turned round is ignored
        static double along;                 // seconds into the slide, counted in display frames so that every step is even
        static bool toAway;                  // the windows are heading for (or at) the edge
        static double span = SlideOut;

        public static bool Out { get { return windows.Count > 0 && toAway; } }
        // The window is away or on its way (any thread): nobody else may move, resize or clamp it.
        public static bool Holds(IntPtr h) { return held.Contains(h); }

        // The click: slide everything away, or (while it is away or on its way) back.
        public static void Toggle()
        {
            try
            {
                if (windows.Count > 0) { Retarget(!toAway); return; }
                Screen screen = Screen.FromPoint(Cursor.Position);
                Rectangle area = screen.Bounds;
                uint me = (uint)Process.GetCurrentProcess().Id;
                var found = new List<Slid>();
                EnumWindows((h, l) =>
                {
                    Slid s = Describe(h, area, me);
                    if (s != null) found.Add(s);
                    return true;
                }, IntPtr.Zero);
                if (found.Count == 0) return;
                held = new HashSet<IntPtr>(found.ConvertAll(s => s.H));
                windows.AddRange(found);
                shade = 0;
                Frame(screen);
                Watch(true);
                Retarget(true);
            }
            catch (Exception ex) { DockLog.Swallowed(ex); }
        }

        // Brings everything back at once (MacDock is quitting): no window may stay off screen.
        public static void RestoreNow()
        {
            try
            {
                SendHome(); // only the windows: this is not the UI thread, the frame goes with the process
            }
            catch (Exception ex) { DockLog.Swallowed(ex); }
        }

        static Slid Describe(IntPtr h, Rectangle area, uint me)
        {
            if (!IsWindowVisible(h) || IsIconic(h) || GetWindow(h, 4) != IntPtr.Zero) return null; // 4: GW_OWNER, owned pop-ups follow their owner
            int ex = GetStyleEx(h, GWL_EXSTYLE);
            if ((ex & WS_EX_NOACTIVATE) != 0 || ((ex & WS_EX_TOOLWINDOW) != 0 && (ex & WS_EX_APPWINDOW) == 0)) return null;
            int cloaked; if (DwmGetWindowAttribute(h, DWMWA_CLOAKED, out cloaked, 4) == 0 && cloaked != 0) return null;
            uint pid; GetWindowThreadProcessId(h, out pid);
            if (pid == me) return null;
            var name = new StringBuilder(64); GetClassName(h, name, 64);
            string c = name.ToString();
            if (c == "Progman" || c == "WorkerW" || c == "Shell_TrayWnd" || c == "Shell_SecondaryTrayWnd" || c == "SysListView32" || c == "SHELLDLL_DefView") return null;
            RECT r; if (!GetWindowRect(h, out r)) return null;
            int w = r.Right - r.Left, hh = r.Bottom - r.Top;
            if (w < 120 || hh < 60) return null;
            var centre = new Point(r.Left + w / 2, r.Top + hh / 2);
            if (!area.Contains(centre)) return null;
            int middle = area.Left + area.Width / 2;
            bool left = Math.Abs(centre.X - middle) < area.Width / 50 ? !lastLeft : centre.X < middle; // centred ones take turns
            lastLeft = left;
            var home = new Point(r.Left, r.Top);
            // Never onto a neighbouring monitor: the window would show there, change its scale, and come back maximized on it.
            bool wallLeft = !Neighbour(new Rectangle(area.Left - w, r.Top, w, hh), area), wallRight = !Neighbour(new Rectangle(area.Right, r.Top, w, hh), area);
            if (left && !wallLeft && wallRight) left = false; else if (!left && !wallRight && wallLeft) left = true;
            int peek = Peek(area);
            RECT v; // what is seen of the window: its rectangle also has an invisible resize border
            if (DwmGetWindowAttribute(h, 9, out v, 16) != 0) v = r;
            bool below = Neighbour(new Rectangle(v.Left, area.Bottom, v.Right - v.Left, hh), area); // a monitor underneath what is seen of it: to the sides instead
            var away = !below || !(wallLeft || wallRight) ? new Point(r.Left, area.Bottom - peek) : (left ? wallLeft : wallRight) ? new Point(left ? area.Left + peek - w + (r.Right - v.Right) : area.Right - peek - (v.Left - r.Left), r.Top) : home;
            var slid = new Slid { H = h, Home = home, Away = away, Rect = r };
            slid.SeenHome = slid.Cur = slid.From = new Point(v.Left, v.Top);
            slid.Seen = new Size(v.Right - v.Left, v.Bottom - v.Top);
            bool down = away.X == r.Left && away != home;
            slid.SeenAway = down ? new Point(v.Left, away.Y) : new Point(v.Left + away.X - r.Left, v.Top); // no longer maximized, its top border is visible
            slid.Park = down ? new Point(r.Left, area.Bottom - 1) : away; // one row stays on this monitor, so it keeps its scale
            slid.Zoomed = IsZoomed(h);
            slid.Placed = new WINDOWPLACEMENT { length = Marshal.SizeOf(typeof(WINDOWPLACEMENT)) };
            if (!GetWindowPlacement(h, ref slid.Placed)) return null;
            return slid;
        }
        static bool lastLeft;

        // From the bottom of the screen: a little less than the dock's strip.
        static int Peek(Rectangle area)
        {
            int dock = area.Bottom - Screen.FromRectangle(area).WorkingArea.Bottom;
            float scale = Math.Max(1f, Dpi.Of(area));
            return (int)Math.Round(Math.Max(Edge * scale, Math.Min(area.Height / 6, dock) - Lower * scale));
        }

        static bool Neighbour(Rectangle path, Rectangle own)
        {
            foreach (Screen s in Screen.AllScreens) if (s.Bounds != own && s.Bounds.IntersectsWith(path)) return true;
            return false;
        }

        // A maximized window is pinned in place by Windows: make it a normal window of the same size and place first (no activation),
        // and put the maximized state back (with its old restore size) when it is home.
        static void Unmaximize(Slid s)
        {
            if (!s.Zoomed) return;
            WINDOWPLACEMENT p = s.Placed;
            p.showCmd = 4; // SW_SHOWNOACTIVATE
            // rcNormalPosition is in work-area coordinates (the strips the menu bar and dock reserve are left out)
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
            int dx = 0, dy = 0;
            if (GetMonitorInfo(MonitorFromWindow(s.H, 2), ref mi)) { dx = mi.rcWork.Left - mi.rcMonitor.Left; dy = mi.rcWork.Top - mi.rcMonitor.Top; }
            p.rcNormalPosition = new RECT { Left = s.Rect.Left - dx, Top = s.Rect.Top - dy, Right = s.Rect.Right - dx, Bottom = s.Rect.Bottom - dy };
            SetWindowPlacement(s.H, ref p);
        }

        static void Remaximize(Slid s)
        {
            if (!s.Zoomed) return;
            // maximize in place first (the window already fills the screen: nothing jumps), then put the old restore size back
            ShowWindow(s.H, 3); // SW_MAXIMIZE
            WINDOWPLACEMENT p = s.Placed;
            SetWindowPlacement(s.H, ref p);
        }

        static void Retarget(bool away)
        {
            driver.Sleep();
            lock (moving)
            {
                run++;
                toAway = away;
                span = Motion.Reduced ? 0.001 : away ? SlideOut : SlideBack;
                foreach (Slid s in windows) s.From = s.Cur;
                shadeFrom = shade;
            }
            if (picture == null) try { picture = new Picture(windows); } catch (Exception ex) { DockLog.Swallowed(ex); } // now covers the windows exactly
            else picture.Stay();
            foreach (Slid s in windows)
            {
                if (!IsWindow(s.H) || IsIconic(s.H)) continue;
                if (IsZoomed(s.H)) Unmaximize(s);
                Move(s, s.Park, true);
            }
            lock (moving) { clock.Reset(); along = 0; }
            driver.Wake();
        }

        // One frame, on the driver's thread.
        static void Step()
        {
            try
            {
                lock (moving)
                {
                    if (!driver.Active) return;
                    along += driver.Frame(clock.Next());
                    double t = Math.Min(1, along / span);
                    double k = 0.5 * (1 - Math.Pow(1 - t, 3)) + 0.5 * t * t * (3 - 2 * t); // sets off gently, lands softly
                    PopAnim.Touch(); // slow housekeeping waits
                    shade = shadeFrom + ((toAway ? 1 : 0) - shadeFrom) * k;
                    foreach (Slid s in windows)
                    {
                        Point to = toAway ? s.SeenAway : s.SeenHome;
                        s.Cur = new Point((int)Math.Round(s.From.X + (to.X - s.From.X) * k), (int)Math.Round(s.From.Y + (to.Y - s.From.Y) * k));
                    }
                    if (picture != null) picture.Place();
                    foreach (FrameSide f in frame) f.Shade(shade);
                    if (t < 1) return;
                    driver.Sleep();
                    int mine = run;
                    frame[0].BeginInvoke(new Action(() => { if (mine == run) Arrived(); }));
                }
            }
            catch (Exception ex) { DockLog.Swallowed(ex); }
        }

        static void Arrived()
        {
            try
            {
                if (!toAway) { Finish(); return; }
                foreach (Slid s in windows) if (IsWindow(s.H) && !IsIconic(s.H)) Move(s, s.Away, true);
                if (picture != null) picture.LeaveWhen(windows, true);
            }
            catch (Exception ex) { DockLog.Swallowed(ex); }
        }

        // Back home: every window gets its place and state back and is forgotten.
        static void Finish()
        {
            Watch(false);
            var back = new List<Slid>(windows);
            SendHome();
            if (picture != null) { picture.LeaveWhen(back, false); picture = null; }
            if (driver != null) { driver.Dispose(); driver = null; }
            foreach (FrameSide f in frame) f.Dispose();
            frame.Clear();
        }

        static void SendHome()
        {
            foreach (Slid s in windows.ToArray())
            {
                if (!IsWindow(s.H)) continue;
                try
                {
                    if (IsIconic(s.H)) // minimized meanwhile: it stays so, and opens where it was
                    {
                        WINDOWPLACEMENT p = s.Placed;
                        p.showCmd = 7; p.flags = s.Zoomed ? 2 : 0; // SW_SHOWMINNOACTIVE, WPF_RESTORETOMAXIMIZED
                        SetWindowPlacement(s.H, ref p);
                    }
                    else { Move(s, s.Home, false); Remaximize(s); }
                }
                catch (Exception ex) { DockLog.Swallowed(ex); }
            }
            windows.Clear();
            held = new HashSet<IntPtr>();
        }

        // Switching to a window that is away brings them all back.
        static void Watch(bool on)
        {
            if (hook != IntPtr.Zero) { UnhookWinEvent(hook); hook = IntPtr.Zero; }
            if (!on) return;
            onFront = (k, ev, h, obj, child, thread, time) =>
            {
                if (Out && h == Win32.GetForegroundWindow() && Holds(GetAncestor(h, 3))) Retarget(false); // 3: GA_ROOTOWNER
            };
            hook = SetWinEventHook(3, 3, IntPtr.Zero, onFront, 0, 0, 2); // EVENT_SYSTEM_FOREGROUND; out of context, not our own
        }

        // ---- the pictures ----

        // Live pictures of the windows, over them and under the dock and menu bar. Never takes focus or clicks.
        sealed class Picture : Form
        {
            [StructLayout(LayoutKind.Sequential)] struct Props { public int Flags; public RECT Dest, Source; public byte Opacity; public int Visible, ClientOnly; }
            [DllImport("dwmapi.dll")] static extern int DwmRegisterThumbnail(IntPtr dest, IntPtr src, out IntPtr thumb);
            [DllImport("dwmapi.dll")] static extern int DwmUnregisterThumbnail(IntPtr thumb);
            [DllImport("dwmapi.dll")] static extern int DwmQueryThumbnailSourceSize(IntPtr thumb, out Size size);
            [DllImport("dwmapi.dll")] static extern int DwmUpdateThumbnailProperties(IntPtr thumb, ref Props props);
            [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);

            readonly Rectangle at;
            readonly List<KeyValuePair<Slid, IntPtr>> thumbs = new List<KeyValuePair<Slid, IntPtr>>();
            readonly Timer leave = new Timer { Interval = 15 };
            List<Slid> awaited; bool awaitedAway; int since, still;

            public Picture(List<Slid> windows)
            {
                at = Screen.FromPoint(new Point(windows[0].SeenHome.X + windows[0].Seen.Width / 2, windows[0].SeenHome.Y + windows[0].Seen.Height / 2)).Bounds;
                FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual; AutoScaleMode = AutoScaleMode.None; Bounds = at;
                leave.Tick += (s, e) => Leave();
                int off = 1;
                Native.DwmSetWindowAttribute(Handle, 3, ref off, 4); // no opening animation
                SetLayeredWindowAttributes(Handle, 0, 255, 2);
                for (int i = windows.Count - 1; i >= 0; i--) // front first in the list; the last registered is drawn on top
                {
                    IntPtr thumb;
                    if (IsWindow(windows[i].H) && !IsIconic(windows[i].H) && DwmRegisterThumbnail(Handle, windows[i].H, out thumb) == 0) thumbs.Add(new KeyValuePair<Slid, IntPtr>(windows[i], thumb));
                }
                Place();
                IntPtr under = Lowest(Handle);
                Native.SetWindowPos(Handle, under != IntPtr.Zero ? under : new IntPtr(-1), 0, 0, 0, 0, 0x0010 | 0x0002 | 0x0001 | 0x0040);
                Native.DwmFlush(); Native.DwmFlush(); // on screen before the windows leave
            }

            public void Place()
            {
                foreach (var t in thumbs)
                {
                    Size size; Slid s = t.Key;
                    if (DwmQueryThumbnailSourceSize(t.Value, out size) != 0 || Math.Abs(size.Width - s.Seen.Width) > 24 || Math.Abs(size.Height - s.Seen.Height) > 24) size = s.Seen;
                    int x = s.Cur.X - at.Left, y = s.Cur.Y - at.Top;
                    var p = new Props { Flags = 1 | 4 | 8, Dest = new RECT { Left = x, Top = y, Right = x + size.Width, Bottom = y + size.Height }, Opacity = 255, Visible = 1 };
                    DwmUpdateThumbnailProperties(t.Value, ref p);
                }
            }

            public void Stay() { leave.Stop(); }

            // Goes once every window has taken its place underneath (a busy one gets a third of a second).
            public void LeaveWhen(List<Slid> windows, bool away)
            {
                awaited = new List<Slid>(windows); awaitedAway = away; since = Environment.TickCount; still = 0;
                leave.Start();
            }

            void Leave()
            {
                bool there = true;
                foreach (Slid s in awaited)
                {
                    RECT r; Point to = awaitedAway ? s.Away : s.Home;
                    if (IsWindow(s.H) && !IsIconic(s.H) && GetWindowRect(s.H, out r) && (Math.Abs(r.Left - to.X) > 2 || Math.Abs(r.Top - to.Y) > 2)) there = false;
                }
                still = there ? still + 1 : 0;
                if (still < 4 && unchecked(Environment.TickCount - since) < 350) return; // a few frames to draw itself there
                if (picture == this) picture = null;
                Dispose();
            }

            protected override bool ShowWithoutActivation { get { return true; } }
            // layered, click-through, no surface of its own: only the pictures are seen
            protected override CreateParams CreateParams { get { CreateParams p = base.CreateParams; p.ExStyle |= 0x80000 | 0x00200000 | 0x20 | 0x8 | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE; return p; } }
            protected override void OnPaintBackground(PaintEventArgs e) { }
            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    leave.Dispose();
                    if (IsHandleCreated) ShowWindow(Handle, 0); // out of sight in one step, then the pictures are let go
                    foreach (var t in thumbs) DwmUnregisterThumbnail(t.Value);
                    thumbs.Clear();
                }
                base.Dispose(disposing);
            }
        }

        // The lowest of MacDock's own always-on-top windows (dock, menu bar, island): the pictures go below them.
        static IntPtr Lowest(IntPtr except)
        {
            uint me = (uint)Process.GetCurrentProcess().Id;
            IntPtr lowest = IntPtr.Zero;
            EnumWindows((w, l) =>
            {
                uint pid; GetWindowThreadProcessId(w, out pid);
                if (pid == me && w != except && IsWindowVisible(w) && (GetStyleEx(w, GWL_EXSTYLE) & 8) != 0 && !(Control.FromHandle(w) is Picture)) lowest = w;
                return true;
            }, IntPtr.Zero);
            return lowest;
        }

        // ---- the strip the windows' tops are seen in ----

        // Under the dock: a click there brings the windows back instead of pressing one of their buttons.
        static void Frame(Screen screen)
        {
            Rectangle b = screen.Bounds;
            int t = Peek(b);
            frame.Add(new FrameSide(new Rectangle(b.Left, b.Bottom - t, b.Width, t)));
            driver = new VsyncDriver(frame[0], Step) { OffThread = true };
        }

        sealed class FrameSide : Form
        {
            readonly Rectangle at; Surface surface; int shown = -1;
            public FrameSide(Rectangle at)
            {
                this.at = at;
                FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual; Bounds = at;
                surface = new Surface(at.Width, at.Height);
                using (Graphics g = surface.Begin())
                using (var dim = new SolidBrush(Color.FromArgb(30, 0, 0, 0))) g.FillRectangle(dim, 0, 0, at.Width, at.Height);
                Shade(0);
                IntPtr under = Lowest(Handle);
                Show();
                if (under != IntPtr.Zero) Native.SetWindowPos(Handle, under, 0, 0, 0, 0, 0x13);
            }
            public void Shade(double k)
            {
                int a = (int)Math.Round(255 * Math.Max(0, Math.Min(1, k)));
                if (a == shown || surface == null) return;
                shown = a;
                surface.Present(Handle, at.X, at.Y, (byte)a);
            }
            protected override bool ShowWithoutActivation { get { return true; } }
            protected override CreateParams CreateParams { get { CreateParams p = base.CreateParams; p.ExStyle |= 0x80000 | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE; return p; } }
            protected override void OnMouseUp(MouseEventArgs e) { if (Out) Retarget(false); }
            protected override void Dispose(bool disposing) { if (disposing && surface != null) { surface.Dispose(); surface = null; } base.Dispose(disposing); }
        }

        static void Move(Slid s, Point p, bool async)
        {
            SetWindowPos(s.H, IntPtr.Zero, p.X, p.Y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | (async ? SWP_ASYNCWINDOWPOS : 0));
        }
    }
}
