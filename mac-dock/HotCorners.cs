// Hot corners, like macOS: throwing the pointer into a corner of the screen starts what was chosen for it in
// Settings > Dock > Hot Corners. All four are off until chosen.
//
// A corner counts only where the pointer really stops: where two displays meet it slides on to the next one, so the corner
// there is skipped. The pointer is polled, and only while at least one corner is in use; there is no mouse hook.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace MacDock
{
    static class HotCorners
    {
        // Top left, top right, bottom left, bottom right.
        public static readonly string[] Keys = { "corner-top-left", "corner-top-right", "corner-bottom-left", "corner-bottom-right" };
        public static readonly string[] Places = { "Top left", "Top right", "Bottom left", "Bottom right" };
        // What dock.txt says -> what Settings shows.
        public static readonly string[] Values = { "none", "mission", "windows", "desktop", "notifications", "apps", "note", "screensaver", "display-off", "lock" };
        public static readonly string[] Names = { "Off", "Mission Control", "Application Windows", "Desktop", "Notification Center", "Apps", "Quick Note", "Start Screen Saver", "Put Display to Sleep", "Lock Screen" };

        const int Rest = 60;    // ms in the corner before it acts: a pointer that only bounces off it does nothing
        const int Leave = 24;   // px the pointer must move away before the same corner works again

        static readonly string[] chosen = { "none", "none", "none", "none" };
        static Timer timer;
        static int at = -1, since;
        static bool used; static Point usedAt;

        public static string Chosen(int corner)
        {
            string v = (SetCfg.Get(Keys[corner]) ?? "none").Trim().ToLowerInvariant();
            return Values.Contains(v) ? v : "none";
        }

        // At start, after a change in Settings and when dock.txt was edited (UI thread).
        public static void Reload()
        {
            for (int i = 0; i < 4; i++) chosen[i] = Chosen(i);
            bool any = chosen.Any(c => c != "none");
            if (timer == null)
            {
                if (!any) return;
                timer = new Timer { Interval = 30 };
                timer.Tick += (s, e) => { try { Check(); } catch (Exception ex) { DockLog.Swallowed(ex); } };
            }
            if (any && !timer.Enabled) { used = true; usedAt = Cursor.Position; } // a pointer that is there already starts nothing
            timer.Enabled = any;
        }

        // The corner this point is in (0 to 3), or -1. "screens": the bounds of every display.
        internal static int CornerAt(Point p, IList<Rectangle> screens)
        {
            foreach (Rectangle s in screens)
            {
                if (!s.Contains(p)) continue;
                bool left = p.X <= s.Left + 1, right = p.X >= s.Right - 2, top = p.Y <= s.Top + 1, bottom = p.Y >= s.Bottom - 2;
                if (!(left || right) || !(top || bottom)) return -1;
                var beside = new Point(left ? s.Left - 1 : s.Right, p.Y);
                var beyond = new Point(p.X, top ? s.Top - 1 : s.Bottom);
                if (screens.Any(o => o.Contains(beside) || o.Contains(beyond))) return -1; // the pointer goes on there
                return (top ? 0 : 2) + (left ? 0 : 1);
            }
            return -1;
        }

        // This point is a corner with something to do: the dock is not called to that display by it.
        internal static bool Holds(Point p)
        {
            if (timer == null || !timer.Enabled) return false;
            int c = CornerAt(p, Bounds());
            return c >= 0 && chosen[c] != "none";
        }

        static List<Rectangle> Bounds() { return Screen.AllScreens.Select(s => s.Bounds).ToList(); }

        static void Check()
        {
            NativeMethods.POINT n;
            if (!NativeMethods.GetCursorPos(out n)) { at = -1; return; } // the lock screen or a UAC prompt
            var p = new Point(n.X, n.Y);
            if (used)
            {
                if (Math.Abs(p.X - usedAt.X) < Leave && Math.Abs(p.Y - usedAt.Y) < Leave) return;
                used = false;
            }
            int c = CornerAt(p, Bounds());
            if (c < 0 || chosen[c] == "none") { at = -1; return; }
            if (c != at) { at = c; since = Environment.TickCount; return; }
            if (unchecked(Environment.TickCount - since) < Rest) return;
            // Dragging something there, choosing an area for a screenshot, a film or a game: not meant for the corner.
            if (Control.MouseButtons != MouseButtons.None || ScreenCapture.Selecting || Fullscreen.CoveredAt(p)) { at = -1; return; }
            used = true; usedAt = p; at = -1;
            string what = chosen[c];
            DockForm dock = DockForm.Instance;
            // Asking for a game in exclusive full screen can take Explorer seconds: never on this thread.
            System.Threading.Tasks.Task.Run(() =>
            {
                if (Fullscreen.Exclusive()) return;
                try { dock.BeginInvoke((Action)(() => { try { Run(what); } catch (Exception ex) { Program.Log(ex); } })); }
                catch (Exception ex) { DockLog.Swallowed(ex); } // closing down
            });
        }

        static void Run(string what)
        {
            Program.Log("CORNER " + what);
            DockForm dock = DockForm.Instance;
            switch (what)
            {
                case "mission": Overview(IntPtr.Zero); break;
                case "windows": Overview(Win32.GetForegroundWindow()); break;
                case "desktop":
                    AfterOverviews(() => { if (SetCfg.GetBool("reveal-slide", true)) DesktopSlide.Toggle(); else GestureActions.RevealDesktop(); });
                    break;
                case "notifications": GestureActions.ToggleNotifications(); break;
                case "apps":
                    if (GestureOverview.IsOpen) AfterOverviews(() => MissionControl.Toggle(true)); else MissionControl.Toggle(true);
                    break;
                case "note": AfterOverviews(IslandForm.OpenQuickNote); break;
                case "screensaver": Saver.StartNow(); break;
                case "display-off":
                    // A moment later, so the last of the pointer's movement does not wake it again.
                    var t = new Timer { Interval = 700 };
                    t.Tick += (s, e) => { t.Dispose(); if (dock != null && dock.IsHandleCreated) Win32.PostMessage(dock.Handle, 0x112, (IntPtr)0xF170, (IntPtr)2); }; // WM_SYSCOMMAND, SC_MONITORPOWER, off
                    t.Start();
                    break;
                case "lock": Saver.Lock(); break;
            }
        }

        // Mission Control and Launchpad hand the focus back to the app behind them when they are gone. That would end a
        // desktop reveal, or close what was just opened, so the action waits for it.
        static void AfterOverviews(Action then)
        {
            if (!GestureOverview.Live && MissionControl.Gone) { then(); return; }
            GestureOverview.Dismiss(); MissionControl.Dismiss();
            int began = Environment.TickCount, still = began;
            IntPtr front = Win32.GetForegroundWindow();
            var t = new Timer { Interval = 30 };
            t.Tick += (s, e) =>
            {
                int now = Environment.TickCount;
                IntPtr h = Win32.GetForegroundWindow();
                if (GestureOverview.Live || !MissionControl.Gone || h != front || h == IntPtr.Zero) { front = h; still = now; }
                if (unchecked(now - still) < 300 && unchecked(now - began) < 2500) return; // the focus moves on a thread of its own, late if the app is busy
                t.Dispose();
                try { then(); } catch (Exception ex) { Program.Log(ex); }
            };
            t.Start();
        }

        // Into the same corner again closes it, like the first time opened it.
        static void Overview(IntPtr oneApp)
        {
            if (GestureOverview.IsOpen) { GestureOverview.Dismiss(); return; }
            if (MissionControl.IsOpen) { MissionControl.Dismiss(); return; }
            if (GestureOverview.Begin(oneApp)) GestureOverview.Settle(true);
        }
    }
}
