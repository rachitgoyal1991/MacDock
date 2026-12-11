// Click the bare wallpaper beside the dock and the desktop is revealed, like macOS ("Click wallpaper to reveal desktop"); click again to bring the
// windows back. The dock reserves a strip along the bottom of the screen (windows stop above it); a nearly invisible window lies over that strip at
// the very bottom of the z-order, so it only receives a click where nothing else is: the dock's own pixels and every window sit above it.
// Right and middle clicks are replayed to the desktop underneath (its context menu). Setting "click-wallpaper-reveals" = false turns it off.

using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MacDock
{
    sealed class DockSides : Form
    {
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] static extern void mouse_event(uint flags, int dx, int dy, uint data, UIntPtr extra);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point p);
        [DllImport("user32.dll")] static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);
        static readonly IntPtr HWND_BOTTOM = new IntPtr(1), HWND_TOPMOST = new IntPtr(-1);
        const uint SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40;

        static DockSides instance;
        Rectangle strip;
        int ticks;
        readonly Timer lowering = new Timer { Interval = 300 };

        // The dock calls this whenever its reservation changes: an empty rectangle means there is no strip (the dock is hidden or auto-hides).
        public static void Place(Rectangle strip)
        {
            try
            {
                if (strip.Width < 10 || strip.Height < 8 || !SetCfg.GetBool("click-wallpaper-reveals", true)) { if (instance != null && !instance.IsDisposed) instance.Hide(); return; }
                if (instance == null || instance.IsDisposed) instance = new DockSides();
                instance.strip = strip;
                if (!instance.IsHandleCreated) instance.CreateControl();
                SetWindowPos(instance.Handle, HWND_BOTTOM, strip.Left, strip.Top, strip.Width, strip.Height, SWP_NOACTIVATE | SWP_SHOWWINDOW);
            }
            catch (Exception ex) { DockLog.Swallowed(ex); }
        }

        DockSides()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.Black;
            Opacity = 1.0 / 255; // alpha 1 of 255: invisible, but a window the mouse can hit (alpha 0 would be click-through)
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x80 | 0x08000000; // tool window (not in Alt+Tab), no-activate
                return cp;
            }
        }

        protected override void WndProc(ref Message m)
        {
            // Right / middle press: HTTRANSPARENT only reaches windows of this thread, so step aside and replay the click for the desktop.
            if (m.Msg == 0x204 || m.Msg == 0x207) return; // the press is swallowed; the release replays a whole click
            if ((m.Msg == 0x205 || m.Msg == 0x208) && IsHandleCreated)
            {
                bool right = m.Msg == 0x205;
                SetWindowPos(Handle, HWND_BOTTOM, 0, 0, 0, 0, 0x1 | 0x2 | 0x10 | 0x80); // hide
                mouse_event(right ? 0x8u : 0x20u, 0, 0, 0, UIntPtr.Zero); mouse_event(right ? 0x10u : 0x40u, 0, 0, 0, UIntPtr.Zero);
                var back = new Timer { Interval = 600 };
                back.Tick += (s2, e2) => { back.Stop(); back.Dispose(); if (strip.Width > 0) SetWindowPos(Handle, HWND_BOTTOM, strip.Left, strip.Top, strip.Width, strip.Height, SWP_NOACTIVATE | SWP_SHOWWINDOW); };
                back.Start();
                return;
            }
            if (m.Msg == 0x21) { m.Result = (IntPtr)3; return; } // WM_MOUSEACTIVATE: MA_NOACTIVATE, the focused window keeps the focus
            base.WndProc(ref m);
        }

        // Windows brings the desktop above every normal window while it is shown, so the strip would no longer get the second click (the one
        // that puts the windows back). Until a program's window is in front again, it lies above the desktop instead.
        void Raise(bool on)
        {
            SetWindowPos(Handle, on ? HWND_TOPMOST : HWND_BOTTOM, strip.Left, strip.Top, strip.Width, strip.Height, SWP_NOACTIVATE | SWP_SHOWWINDOW);
            if (on) { ticks = 0; lowering.Tick -= LowerWhenDone; lowering.Tick += LowerWhenDone; lowering.Start(); } else lowering.Stop();
        }

        void LowerWhenDone(object s, EventArgs e) { if (++ticks > 2 && AppInFront()) Raise(false); } // not in the first moments: Win+D is still settling

        // True while a window of a program covers the middle of the screen: the desktop is no longer revealed.
        bool AppInFront()
        {
            try
            {
                Rectangle b = Screen.FromRectangle(strip).Bounds;
                IntPtr h = WindowFromPoint(new Point(b.Left + b.Width / 2, b.Top + b.Height / 2));
                if (h == IntPtr.Zero) return false;
                var name = new System.Text.StringBuilder(64); GetClassName(h, name, 64);
                string c = name.ToString();
                return !(c == "SysListView32" || c == "SHELLDLL_DefView" || c == "WorkerW" || c == "Progman");
            }
            catch { return true; }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            GestureActions.RevealDesktop();
            Raise(true);
        }
    }
}
