// The chevron in the menu bar opens Windows' own hidden-icons flyout (so its icons keep their right-click menus and
// drag-to-arrange). Windows places that flyout above the taskbar, at the bottom of the screen, where it looks like an
// unrelated drawer. When it appears, it is moved to hang under the chevron, as a macOS menu-bar extra would.

using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MacDock
{
    sealed partial class TopBar
    {
        [StructLayout(LayoutKind.Sequential)] struct OvRect { public int Left, Top, Right, Bottom; }
        delegate bool OvEnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumWindows(OvEnumProc p, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out OvRect r);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);

        // Windows 11 and Windows 10 class names of the hidden-icons flyout.
        static readonly string[] OverflowClasses = { "TopLevelWindowForOverflowXamlIsland", "NotifyIconOverflowWindow" };
        Timer overflowTimer;
        bool traySeen; // the flyout has come up since the click that opened it
        DateTime trayClosedAt = DateTime.MinValue;

        internal enum TrayAct { Open, Close, Closed, Wait }

        // What a click on the chevron does. "opening": asked for but not there yet, so a second click must not ask again.
        // Gone a moment ago: this click's own press closed it, and it stays closed.
        internal static TrayAct TrayClick(bool visible, bool opening, bool open, double sinceClosed)
        {
            return visible ? TrayAct.Close : opening ? TrayAct.Wait : open || sinceClosed < 400 ? TrayAct.Closed : TrayAct.Open;
        }

        // Whether the flyout has gone. It takes 220 ms or more to come up, and can blink while it is being placed.
        internal static bool TrayGone(bool seen, double sinceSeen, double sinceClick) { return seen ? sinceSeen > 200 : sinceClick > 1500; }

        // Explorer keeps a hidden window of the same class besides the one on screen, so FindWindow can return the wrong
        // one: look through the visible top-level windows instead.
        static IntPtr OverflowWindow()
        {
            IntPtr found = IntPtr.Zero;
            var cls = new System.Text.StringBuilder(64);
            EnumWindows((h, l) =>
            {
                if (!IsWindowVisible(h)) return true;
                cls.Length = 0; GetClassName(h, cls, cls.Capacity);
                if (Array.IndexOf(OverflowClasses, cls.ToString()) < 0) return true;
                int cloaked;
                if (NativeMethods.DwmGetWindowAttribute(h, 14, out cloaked, 4) == 0 && cloaked != 0) return true; // DWMWA_CLOAKED: not on screen
                found = h; return false;
            }, IntPtr.Zero);
            return found;
        }

        // Watches for the flyout for ~1.5 s after the chevron is clicked and keeps it under the chevron: Windows may
        // re-place it once while it animates in or when its contents load. Then only looks now and then whether it is still
        // open, so the chevron points down again when Windows closes it.
        void MoveOverflowUnderChevron()
        {
            RectangleF r;
            if (!iconRects.TryGetValue("tray", out r)) { trayOpen = false; return; }
            int anchorX = Left + (int)Math.Round((r.Left + r.Width / 2) * K), top = Top + BarHeight + (int)Math.Round(4 * K);
            Rectangle area = Screen.FromPoint(new Point(anchorX, top)).WorkingArea;
            if (overflowTimer != null) overflowTimer.Dispose();
            DateTime started = DateTime.UtcNow, seenAt = started;
            traySeen = false;
            overflowTimer = new Timer { Interval = 15 };
            overflowTimer.Tick += (s, e) =>
            {
                if (!trayOpen) { overflowTimer.Dispose(); overflowTimer = null; return; }
                DateTime now = DateTime.UtcNow;
                IntPtr h = OverflowWindow();
                if (h == IntPtr.Zero)
                {
                    if (!TrayGone(traySeen, (now - seenAt).TotalMilliseconds, (now - started).TotalMilliseconds)) return;
                    overflowTimer.Dispose(); overflowTimer = null;
                    trayOpen = false;
                    if (traySeen) trayClosedAt = now;
                    Redraw();
                    return;
                }
                traySeen = true; seenAt = now;
                if ((now - started).TotalMilliseconds > 1500) { overflowTimer.Interval = 300; return; }
                OvRect wr;
                if (!GetWindowRect(h, out wr)) return;
                int w = wr.Right - wr.Left;
                int x = Math.Max(area.Left + 4, Math.Min(anchorX - w / 2, area.Right - w - 4));
                if (wr.Left == x && wr.Top == top) return;
                SetWindowPos(h, IntPtr.Zero, x, top, 0, 0, 0x0001 | 0x0004 | 0x0010); // NOSIZE | NOZORDER | NOACTIVATE
            };
            overflowTimer.Start();
        }
    }
}
