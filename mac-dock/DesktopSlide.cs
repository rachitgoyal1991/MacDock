// Click the wallpaper beside the dock and the open windows slide off to the left and right edges of the screen, leaving a thin
// strip of each at the edge, as on macOS; click again and they slide back where they were. Nothing is minimized or hidden: the
// windows are only moved (asynchronously, so a stuck app cannot hold the dock up). The windows come back when MacDock exits.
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
        const int Peek = 56;                 // pixels of each window left on screen at the edge
        const double SlideOut = 0.42, SlideBack = 0.34; // seconds

        sealed class Slid { public IntPtr H; public Point Home, Away, Cur, From; public bool Zoomed; public WINDOWPLACEMENT Placed; public RECT Rect; }

        static readonly List<Slid> windows = new List<Slid>();
        static Timer timer;
        static readonly Stopwatch clock = new Stopwatch();
        static bool toAway;                  // the windows are heading for (or at) the edge
        static double span = SlideOut;

        public static bool Out { get { return windows.Count > 0 && toAway; } }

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
                foreach (Slid s in found) Unmaximize(s);
                windows.AddRange(found);
                Retarget(true);
            }
            catch (Exception ex) { DockLog.Swallowed(ex); }
        }

        // Brings everything back at once (MacDock is quitting): no window may stay off screen.
        public static void RestoreNow()
        {
            try
            {
                foreach (Slid s in windows) if (IsWindow(s.H)) { Move(s, s.Home, false); Remaximize(s); }
                windows.Clear();
                if (timer != null) timer.Stop();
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
            bool left = centre.X < area.Left + area.Width / 2;
            var home = new Point(r.Left, r.Top);
            var away = new Point(left ? area.Left - w + Peek : area.Right - Peek, r.Top);
            var slid = new Slid { H = h, Home = home, Away = away, Cur = home, From = home, Rect = r };
            if (IsZoomed(h)) { slid.Zoomed = true; slid.Placed = new WINDOWPLACEMENT { length = Marshal.SizeOf(typeof(WINDOWPLACEMENT)) }; if (!GetWindowPlacement(h, ref slid.Placed)) return null; }
            return slid;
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
            toAway = away;
            span = away ? SlideOut : SlideBack;
            foreach (Slid s in windows) s.From = s.Cur;
            clock.Restart();
            if (timer == null) { timer = new Timer { Interval = 8 }; timer.Tick += Step; }
            timer.Start();
        }

        static void Step(object sender, EventArgs e)
        {
            try
            {
                double t = Math.Min(1, clock.Elapsed.TotalSeconds / span);
                double k = 1 - Math.Pow(1 - t, 3); // ease out
                foreach (Slid s in windows)
                {
                    Point to = toAway ? s.Away : s.Home;
                    s.Cur = new Point((int)Math.Round(s.From.X + (to.X - s.From.X) * k), (int)Math.Round(s.From.Y + (to.Y - s.From.Y) * k));
                    if (IsWindow(s.H)) Move(s, s.Cur, true);
                }
                if (t >= 1)
                {
                    timer.Stop();
                    if (!toAway) { foreach (Slid s in windows) if (IsWindow(s.H)) { Move(s, s.Home, false); Remaximize(s); } windows.Clear(); } // back home: forget them
                }
            }
            catch (Exception ex) { DockLog.Swallowed(ex); timer.Stop(); }
        }

        static void Move(Slid s, Point p, bool async)
        {
            SetWindowPos(s.H, IntPtr.Zero, p.X, p.Y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | (async ? SWP_ASYNCWINDOWPOS : 0));
        }
    }
}
