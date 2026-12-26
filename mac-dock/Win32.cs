// Shared Win32 helpers for the top bar, island and Spotlight.

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace MacDock
{
    static class Win32
    {

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        public struct APPBARDATA
        {
            public int cbSize;
            public IntPtr hWnd;
            public uint uCallbackMessage;
            public uint uEdge;
            public RECT rc;
            public IntPtr lParam;
        }

        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr h);
        [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder sb, int max);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern uint RegisterWindowMessage(string name);
        [DllImport("shell32.dll")] public static extern UIntPtr SHAppBarMessage(uint msg, ref APPBARDATA data);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr GetModuleHandle(string name);
        public delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr module, uint thread);
        [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] public static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
    }

    static class WinUtil
    {
        public const byte VK_CONTROL = 0x11, VK_SHIFT = 0x10, VK_MENU = 0x12, VK_LWIN = 0x5B;
        public const uint WM_CLOSE = 0x10;

        // Brings a window to the foreground, restoring it first if minimized.
        [DllImport("user32.dll")] static extern bool AttachThreadInput(uint a, uint b, bool attach);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] static extern bool BringWindowToTop(IntPtr h);

        // Restores the window if minimized, forces it above other windows (even a topmost one) without leaving it
        // topmost, and works around the foreground lock.
        // Other apps' windows are focused on a throwaway thread, so a busy app (or a page-faulting call) never stalls the
        // dock's UI thread, and one stuck request never delays the next. Several windows are raised in the order given.
        public static void Focus(params IntPtr[] windows) { Focus(windows, VK_MENU); }

        // The same without the synthetic Alt tap, which would end the user's own hold on Alt.
        public static void FocusQuiet(IntPtr h) { Focus(new[] { h }, 0xE8); }

        static readonly object oneByOne = new object();
        static int lastQuiet; static IntPtr lastQuietTo; // the newest quiet switch (UI thread writes)
        static bool Current(int turn, IntPtr h) { return turn == 0 || turn == System.Threading.Volatile.Read(ref lastQuiet) || h == lastQuietTo; }
        static int Turn(IntPtr h) { lastQuietTo = h; return System.Threading.Interlocked.Increment(ref lastQuiet); }

        // An older switch whose window has only now finished flying out of the dock: it opens, but the newest one keeps the focus.
        static void Late(IntPtr h)
        {
            NativeMethods.ShowWindowAsync(h, 9);
            System.Threading.Thread.Sleep(150);
            IntPtr to = lastQuietTo;
            if (Win32.GetForegroundWindow() == h && h != to && NativeMethods.IsWindow(to) && !NativeMethods.IsIconic(to)) FocusNow(to, false, 0xE8);
        }

        static void Focus(IntPtr[] windows, byte tap)
        {
            int turn = tap == VK_MENU ? 0 : Turn(windows[0]);
            if (windows.Length == 1 && IsOurs(windows[0])) // our own window: on the calling (UI) thread
            {
                IntPtr own = windows[0];
                // Minimized, it flies back out of its tile like any window; the restore itself still runs on the UI thread.
                if (NativeMethods.IsIconic(own) && Genie.TryRestore(own, () => { var d = DockForm.Instance; if (d != null) d.BeginInvoke(new Action(() => { if (Current(turn, own)) FocusNow(own, false, tap); else System.Threading.Tasks.Task.Run(() => Late(own)); })); })) return;
                FocusNow(own, true, tap);
                return;
            }
            // A minimized window flies out of its dock icon first; Genie calls back to restore it (UI thread only, else false).
            // No lift above topmost windows then: it would put the unpainted window over the effect's last picture.
            if (windows.Length == 1 && NativeMethods.IsIconic(windows[0]) && Genie.TryRestore(windows[0], () => Raise(windows, false, tap, turn))) return;
            Raise(windows, true, tap, turn);
        }

        // Like Focus, but never above topmost windows: for a window arriving under a picture that is still flying.
        public static void FocusUnder(IntPtr h) { Raise(new[] { h }, false); }

        // While the user holds Alt down: no synthetic Alt tap, which would end the hold.
        public static void FocusHeld(IntPtr h)
        {
            int turn = Turn(h);
            if (IsOurs(h)) FocusNow(h, false, 0xE8); else Raise(new[] { h }, false, 0xE8, turn);
        }

        // "turn": quick switches follow each other within milliseconds, each on its own thread. They run one at a time and only
        // the newest counts, or the older one could finish last and win.
        static void Raise(IntPtr[] windows, bool lift, byte tap = VK_MENU, int turn = 0)
        {
            var t = new System.Threading.Thread(() =>
            {
                try { MSG m; PeekMessage(out m, IntPtr.Zero, 0, 0, 0); if (turn == 0) foreach (IntPtr h in windows) FocusNow(h, lift, tap); else lock (oneByOne) { if (Current(turn, windows[0])) foreach (IntPtr h in windows) FocusNow(h, lift, tap); else if (!lift && NativeMethods.IsIconic(windows[0])) Late(windows[0]); } } // PeekMessage: AttachThreadInput needs a message queue
                catch (Exception ex) { Program.Log(ex); }
            }) { IsBackground = true, Priority = System.Threading.ThreadPriority.AboveNormal };
            t.Start();
        }
        [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; }
        [DllImport("user32.dll")] static extern bool PeekMessage(out MSG m, IntPtr h, uint min, uint max, uint remove);
        static bool IsOurs(IntPtr h) { uint pid; Native.GetWindowThreadProcessId(h, out pid); return pid == (uint)System.Diagnostics.Process.GetCurrentProcess().Id; }

        static void FocusNow(IntPtr h, bool lift, byte tap = VK_MENU)
        {
            if (!NativeMethods.IsWindow(h)) return;
            // A frozen app must never freeze the dock: restore it asynchronously and never tie our input queue to its thread.
            if (NativeMethods.IsIconic(h)) NativeMethods.ShowWindowAsync(h, 9);
            if (NativeMethods.IsHungAppWindow(h)) { NativeMethods.SetForegroundWindow(h); return; }
            // A synthetic key press (Alt) lets a background process take the foreground.
            NativeMethods.keybd_event(tap, 0, 0, UIntPtr.Zero);
            NativeMethods.keybd_event(tap, 0, 2, UIntPtr.Zero);

            uint pid;
            uint me = GetCurrentThreadId();
            uint tgtThread = Native.GetWindowThreadProcessId(h, out pid), fgThread = 0;
            IntPtr fg = Win32.GetForegroundWindow();
            if (fg != IntPtr.Zero) fgThread = Native.GetWindowThreadProcessId(fg, out pid);
            if ((NativeMethods.GetWindowLong(h, -20) & 8) != 0) lift = false; // kept on top by the user: the lift would end that
            bool a1 = false, a2 = false;
            try
            {
                if (fgThread != 0 && fgThread != me && !IsOurs(fg) && Answers(fg)) a1 = AttachThreadInput(me, fgThread, true);
                if (tgtThread != 0 && tgtThread != me && tgtThread != fgThread && Answers(h)) a2 = AttachThreadInput(me, tgtThread, true);
                const uint NOSIZE = 1, NOMOVE = 2, SHOW = 0x40, ASYNC = 0x4000; // ASYNC: never wait on the target app's thread
                Native.SetWindowPos(h, IntPtr.Zero, 0, 0, 0, 0, NOMOVE | NOSIZE | ASYNC); // to the top (what BringWindowToTop did)
                if (lift) Native.SetWindowPos(h, new IntPtr(-1), 0, 0, 0, 0, NOMOVE | NOSIZE | SHOW | ASYNC); // above any topmost window...
                if (lift) Native.SetWindowPos(h, new IntPtr(-2), 0, 0, 0, 0, NOMOVE | NOSIZE | SHOW | ASYNC); // ...then back to a normal window
                NativeMethods.SetForegroundWindow(h);
            }
            finally
            {
                if (a2) AttachThreadInput(me, tgtThread, false);
                if (a1) AttachThreadInput(me, fgThread, false);
            }
        }

        [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr h, uint m, IntPtr w, IntPtr l, uint flags, uint ms, out IntPtr result);
        // A busy (not yet "hung") thread would stall us once attached: it must answer WM_NULL within 100 ms.
        static bool Answers(IntPtr h) { IntPtr r; return SendMessageTimeout(h, 0, IntPtr.Zero, IntPtr.Zero, 0x0002, 100, out r) != IntPtr.Zero; }

        public static string TitleOf(IntPtr h)
        {
            var sb = new StringBuilder(256);
            Win32.GetWindowText(h, sb, sb.Capacity);
            return sb.ToString();
        }

        // Presses the keys in order and releases them in reverse, e.g. Combo(VK_CONTROL, 'C').
        public static void Combo(params byte[] keys)
        {
            foreach (byte k in keys) NativeMethods.keybd_event(k, 0, 0, UIntPtr.Zero);
            for (int i = keys.Length - 1; i >= 0; i--) NativeMethods.keybd_event(keys[i], 0, 2, UIntPtr.Zero);
        }
    }

    static class Layered
    {
        // Hands an ARGB bitmap to Windows as the content of a layered window.
        // Fully transparent pixels let clicks fall through to whatever is underneath.
        public static void Present(IntPtr hwnd, Bitmap bmp, int x, int y)
        {
            IntPtr screenDc = NativeMethods.GetDC(IntPtr.Zero);
            IntPtr memDc = NativeMethods.CreateCompatibleDC(screenDc);
            IntPtr hBitmap = bmp.GetHbitmap(Color.FromArgb(0));
            IntPtr oldBitmap = NativeMethods.SelectObject(memDc, hBitmap);
            try
            {
                var size = new NativeMethods.SIZE { cx = bmp.Width, cy = bmp.Height };
                var src = new NativeMethods.POINT();
                var dst = new NativeMethods.POINT { X = x, Y = y };
                var blend = new NativeMethods.BLENDFUNCTION { BlendOp = 0, SourceConstantAlpha = 255, AlphaFormat = 1 };
                NativeMethods.UpdateLayeredWindow(hwnd, screenDc, ref dst, ref size, memDc, ref src, 0, ref blend, 2);
            }
            finally
            {
                NativeMethods.SelectObject(memDc, oldBitmap);
                NativeMethods.DeleteObject(hBitmap);
                NativeMethods.DeleteDC(memDc);
                NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        public static GraphicsPath RoundedRect(RectangleF r, float radius)
        {
            var path = new GraphicsPath();
            radius = Math.Max(0.5f, Math.Min(radius, Math.Min(r.Width, r.Height) / 2f));
            float d = radius * 2;
            path.AddArc(r.Left, r.Top, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    // Detects a fullscreen app (video, game, F11 in a browser) so the dock and bar can step aside.
    static class Fullscreen
    {

        // True while a fullscreen app owns the primary display (where the dock, top bar and island sit).
        static volatile bool active, appInFront;
        public static bool Active { get { return active; } }

        // The same for the display the dock is on, which can be another one.
        static volatile bool overDock; static int dockStreak;
        public static bool OverDock { get { return overDock; } }
        // What was measured belongs to the old display; the new one was checked before the move.
        public static void DockMoved() { dockStreak = 0; overDock = false; }

        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point p);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint flags);
        // The window at this point fills its display and has no title bar or sizing frame: a film or a game, in front or not.
        public static bool CoveredAt(Point at)
        {
            IntPtr h = GetAncestor(WindowFromPoint(at), 2); // GA_ROOT
            uint pid;
            if (h == IntPtr.Zero || (GetWindowLong(h, -16) & 0x00C00000) == 0x00C00000 || (GetWindowLong(h, -16) & 0x00040000) != 0) return false;
            NativeMethods.GetWindowThreadProcessId(h, out pid);
            var cls = new StringBuilder(64);
            NativeMethods.GetClassName(h, cls, cls.Capacity);
            string c = cls.ToString();
            if (pid == self || c == "Progman" || c == "WorkerW") return false;
            Win32.RECT r;
            Native.GetWindowRect(h, out r);
            Rectangle b = System.Windows.Forms.Screen.FromPoint(at).Bounds;
            return r.Left <= b.Left && r.Top <= b.Top && r.Right >= b.Right && r.Bottom >= b.Bottom;
        }

        // A normal app window is in front (not the desktop, the shell or an empty foreground): drives the dock's auto-hide.
        public static bool AppInFront { get { return appInFront; } }

        [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] static extern int GetWindowLong(IntPtr h, int index);
        [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);

        // A Direct3D exclusive-fullscreen app (a game): nothing of ours may be drawn over it.
        public static bool Exclusive()
        {
            try { int st; return SHQueryUserNotificationState(out st) == 0 && st == 3; }
            catch { return false; }
        }

        static readonly uint self = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
        static int lastTick = Environment.TickCount - 1000;
        static int streak; // consecutive samples that disagree with Active (debounce: a transition never flickers)

        // Asks Explorer (a cross-process call: usually ~5 ms, sometimes seconds). The answer is kept for 250 ms for the same
        // window in front; another window asks again, so a switch never inherits the last window's state.
        static bool qunsLast; static int qunsAt = Environment.TickCount - 10000; static IntPtr qunsFor;
        static bool Quns(IntPtr fg)
        {
            int now = Environment.TickCount;
            if (fg == qunsFor && unchecked(now - qunsAt) < 250) return qunsLast;
            qunsAt = now; qunsFor = fg;
            try { int st; return qunsLast = SHQueryUserNotificationState(out st) == 0 && (st == 2 || st == 3 || st == 4); } // busy, D3D fullscreen, presentation
            catch { return qunsLast = false; }
        }

        // Fullscreen = the foreground window covers its whole (primary) monitor. A normally maximized window (caption + frame,
        // zoomed) isn't, unless Windows itself reports a fullscreen state. Throttled, so every timer may call it.
        // The sample runs on a worker, one at a time: on the UI thread it cost ~5 ms a call (up to 3 s when Explorer was
        // slow to answer), 8 times a second. Callers read Active and AppInFront from the last sample (a change already
        // needed two samples in a row), so a caller sees it on its next tick after the worker's sample.
        static int sampling;
        public static void Update()
        {
            int now = Environment.TickCount;
            if (unchecked(now - lastTick) < 120) return;
            if (System.Threading.Interlocked.Exchange(ref sampling, 1) == 1) return;
            lastTick = now;
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                try { Perf.Bg("fullscreen", Sample); }
                catch (Exception ex) { Program.Log(ex); }
                finally { sampling = 0; }
            });
        }

        static void Sample()
        {
            bool fs = false, fsDock = false;
            IntPtr fg = Win32.GetForegroundWindow();
            if (fg == IntPtr.Zero) appInFront = false;
            else
            {
                uint pid;
                NativeMethods.GetWindowThreadProcessId(fg, out pid);
                if (pid == self) return; // our own menus or search: keep the current state

                var cls = new StringBuilder(64);
                NativeMethods.GetClassName(fg, cls, cls.Capacity);
                string c = cls.ToString();
                if (c == "Progman" || c == "WorkerW" || c == "Shell_TrayWnd" || c == "Shell_SecondaryTrayWnd") appInFront = false;
                else if (!NativeMethods.IsWindowVisible(fg) || NativeMethods.IsIconic(fg)) appInFront = false;
                else
                {
                    appInFront = true;
                    // Task View / Alt-Tab cover the screen but aren't apps.
                    if (c != "MultitaskingViewFrame" && c != "XamlExplorerHostIslandWindow" && c != "TaskSwitcherWnd" && c != "ForegroundStaging")
                    {
                        Win32.RECT r;
                        Native.GetWindowRect(fg, out r);
                        System.Windows.Forms.Screen scr = System.Windows.Forms.Screen.FromHandle(fg);
                        Rectangle bounds = scr.Bounds;
                        bool covers = r.Left <= bounds.Left && r.Top <= bounds.Top && r.Right >= bounds.Right && r.Bottom >= bounds.Bottom;
                        bool onDock = scr.DeviceName == DockForm.DockScreen.DeviceName;
                        if (covers && (scr.Primary || onDock))
                        {
                            bool framed = (GetWindowLong(fg, -16) & 0x00C00000) != 0; // WS_CAPTION
                            bool full = !(framed && IsZoomed(fg)) || Quns(fg);
                            fs = full && scr.Primary; fsDock = full && onDock;
                        }
                    }
                }
            }

            if (fsDock == overDock) dockStreak = 0;
            else if (++dockStreak >= 2) { dockStreak = 0; overDock = fsDock; }

            if (fs == active) { streak = 0; return; }
            if (++streak >= 2)
            {
                streak = 0; active = fs;
                var ui = DockForm.Instance; // the popups belong to the UI thread
                if (fs && ui != null && ui.IsHandleCreated && !ui.IsDisposed)
                    try { ui.BeginInvoke(new Action(HideStrays)); } catch (InvalidOperationException) { }
            }
        }

        // Our topmost popups (menus, panels, previews) would otherwise float over the fullscreen app.
        static void HideStrays()
        {
            try
            {
                foreach (System.Windows.Forms.Form f in new System.Collections.ArrayList(System.Windows.Forms.Application.OpenForms))
                {
                    string n = f.GetType().Name;
                    if (f.Visible && (n == "GlassPanel" || n == "MenuPopup" || n == "WindowPreview" || n == "DownloadsFan" || n == "FolderGrid")) f.Hide();
                }
            }
            catch (Exception ignoredEx) { DockLog.Swallowed(ignoredEx); }
        }
    }

    // Follows the Windows light/dark app theme for the menu popups.
    static class Theme
    {
        public static bool Light;

        public static void Refresh() { Light = Read(); }

        // The Windows setting, without adopting it: a change goes through ThemeFade.Switch.
        public static bool Read()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    object v = key == null ? null : key.GetValue("AppsUseLightTheme");
                    return v is int && (int)v == 1;
                }
            }
            catch { return false; }
        }
    }
}
