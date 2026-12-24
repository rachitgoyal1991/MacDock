// Click the bare wallpaper beside the dock and the desktop is revealed, like macOS ("Click wallpaper to reveal desktop"); click the wallpaper
// anywhere to bring the windows back. The dock reserves a strip along the bottom of the screen (windows stop above it). There is no window over that strip: a window
// of ours would take right and middle clicks away from the desktop (its menu would not open). Instead a light timer notices a left click inside the
// strip while the desktop itself is under the pointer; the dock's own pixels and every window are different windows, so they never count.
// Setting "click-wallpaper-reveals" = false turns it off.

using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace MacDock
{
    static class DockSides
    {
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point p);
        [DllImport("user32.dll")] static extern int GetClassName(IntPtr h, StringBuilder s, int n);

        static Rectangle strip;
        static Timer poll;

        // The dock calls this whenever its reservation changes: an empty rectangle means there is no strip (the dock is hidden or auto-hides).
        public static void Place(Rectangle area)
        {
            try
            {
                strip = (area.Width < 10 || area.Height < 8 || !SetCfg.GetBool("click-wallpaper-reveals", true)) ? Rectangle.Empty : area;
                if (strip.IsEmpty) { if (poll != null) poll.Stop(); return; }
                if (poll == null) { poll = new Timer { Interval = 16 }; poll.Tick += Check; }
                if (!poll.Enabled) poll.Start();
            }
            catch (Exception ex) { DockLog.Swallowed(ex); }
        }

        static bool wasDown, startedOnDesktop; static Point pressedAt;

        // Every 16 ms: look at the left button (cheap). A click counts when it starts and ends on the bare desktop inside the strip.
        static void Check(object sender, EventArgs e)
        {
            try
            {
                bool down = (GetAsyncKeyState(0x01) & 0x8000) != 0;
                if (down == wasDown) return;
                wasDown = down;
                if (down) { startedOnDesktop = OnDesktop(); pressedAt = Cursor.Position; }
                else if (startedOnDesktop && OnDesktop())
                {
                    startedOnDesktop = false;
                    // While the desktop is revealed it is used: an icon that was clicked or a selection that was drawn is no wish to go back.
                    if (DesktopSlide.Out && !strip.Contains(Cursor.Position) && (Moved() || IconsChosen())) return;
                    if (SetCfg.GetBool("reveal-slide", true)) DesktopSlide.Toggle(); else GestureActions.RevealDesktop();
                }
            }
            catch (Exception ex) { DockLog.Swallowed(ex); }
        }

        static bool Moved() { Point p = Cursor.Position; return Math.Abs(p.X - pressedAt.X) + Math.Abs(p.Y - pressedAt.Y) > 8; }

        [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr w, IntPtr l, uint flags, uint ms, out IntPtr result);
        // A click on bare wallpaper leaves no desktop icon selected.
        static bool IconsChosen()
        {
            IntPtr count;
            return SendMessageTimeout(WindowFromPoint(Cursor.Position), 0x1032, IntPtr.Zero, IntPtr.Zero, 2, 200, out count) != IntPtr.Zero && count.ToInt64() > 0; // LVM_GETSELECTEDCOUNT
        }

        static bool OnDesktop()
        {
            Point at = Cursor.Position;
            if (!strip.Contains(at) && !DesktopSlide.Out) return false;
            IntPtr h = WindowFromPoint(at);
            if (h == IntPtr.Zero) return false;
            var name = new StringBuilder(64); GetClassName(h, name, 64);
            string c = name.ToString();
            return c == "SysListView32" || c == "SHELLDLL_DefView" || c == "WorkerW" || c == "Progman";
        }
    }
}
