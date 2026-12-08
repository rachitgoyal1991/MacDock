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
                found = h; return false;
            }, IntPtr.Zero);
            return found;
        }

        // Watches for the flyout for ~1.5 s after the chevron is clicked and keeps it under the chevron: Windows may
        // re-place it once while it animates in or when its contents load.
        void MoveOverflowUnderChevron()
        {
            RectangleF r;
            if (!iconRects.TryGetValue("tray", out r)) return;
            int anchorX = Left + (int)Math.Round((r.Left + r.Width / 2) * K), top = Top + BarHeight + (int)Math.Round(4 * K);
            Rectangle area = Screen.FromPoint(new Point(anchorX, top)).WorkingArea;
            if (overflowTimer != null) overflowTimer.Dispose();
            var started = DateTime.UtcNow;
            overflowTimer = new Timer { Interval = 15 };
            overflowTimer.Tick += (s, e) =>
            {
                if ((DateTime.UtcNow - started).TotalMilliseconds > 1500 || !trayOpen) { overflowTimer.Dispose(); overflowTimer = null; return; }
                IntPtr h = OverflowWindow();
                OvRect wr;
                if (h == IntPtr.Zero || !GetWindowRect(h, out wr)) return;
                int w = wr.Right - wr.Left;
                int x = Math.Max(area.Left + 4, Math.Min(anchorX - w / 2, area.Right - w - 4));
                if (wr.Left == x && wr.Top == top) return;
                SetWindowPos(h, IntPtr.Zero, x, top, 0, 0, 0x0001 | 0x0004 | 0x0010); // NOSIZE | NOZORDER | NOACTIVATE
            };
            overflowTimer.Start();
        }
    }
}
