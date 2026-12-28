// `MacDock.exe --grid-keys-test <folder> <display number> <log file>`: opens the grid over the window in front, presses real keys, and
// logs who has the keyboard after each. A key is only pressed while the grid or Quick Look has it.
#if SELFTEST
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace MacDock
{
    sealed partial class FolderGrid
    {
        internal static int TestKeys(string folder, int display, string file)
        {
            Application.EnableVisualStyles();
            Rectangle wa = Screen.AllScreens[display - 1].WorkingArea;
            var log = new List<string>();
            IntPtr first = Win32.GetForegroundWindow();
            var f = new FolderGrid(folder, new Point(wa.Left + wa.Width / 2, wa.Bottom - 100), p => true, () => { });
            Func<string> front = () => { IntPtr h = Win32.GetForegroundWindow(); Form q = QuickLook.Shown; return h == first ? "the first window" : q != null && h == q.Handle ? "Quick Look" : !f.IsDisposed && h == f.Handle ? "the grid" : "something else"; };
            Action<string> say = w => log.Add(w + ": keyboard=" + front() + " chosen=" + (f.IsDisposed || f.hover < 0 ? "none" : f.page.Items[f.hover].Name) + " look=" + (QuickLook.Shown == null ? "none" : QuickLook.Shown.Text)
                + " menu mode=" + InMenu() + " topmost=" + (!f.IsDisposed && (NativeMethods.GetWindowLong(f.Handle, -20) & 8) != 0));
            Action<Keys> press = k =>
            {
                string w = front(); if (w != "the grid" && w != "Quick Look") { log.Add(k + " not pressed: keyboard=" + w); return; }
                NativeMethods.keybd_event((byte)k, 0, k == Keys.Space || k == Keys.Escape || k == Keys.Enter ? 0u : 1u, UIntPtr.Zero); NativeMethods.keybd_event((byte)k, 0, k == Keys.Space || k == Keys.Escape || k == Keys.Enter ? 2u : 3u, UIntPtr.Zero);
            };
            var steps = new Queue<KeyValuePair<int, Action>>();
            Action<int, Action> at = (ms, a) => steps.Enqueue(new KeyValuePair<int, Action>(ms, a));
            at(700, () => { say("opened by hovering"); f.Pinned = true; });
            at(700, () => { say("clicked"); press(Keys.Right); press(Keys.Right); press(Keys.Down); });
            at(500, () => { say("right, right, down"); press(Keys.Space); });
            at(1800, () =>
            {
                say("space"); Form q = QuickLook.Shown; bool above = false;
                if (q != null) for (IntPtr h = q.Handle; h != IntPtr.Zero; h = GetWindow(h, 2)) if (h == f.Handle) { above = true; break; }
                log.Add("Quick Look above the grid: " + above); press(Keys.Space);
            });
            at(1500, () => { say("space again"); press(Keys.Left); });
            at(400, () => { say("left"); press(Keys.Space); });
            at(1500, () => { say("quick look"); press(Keys.Escape); });
            at(1500, () => { say("escape in quick look"); press(Keys.Space); });
            at(1500, () => { Form q = QuickLook.Shown; if (q != null) q.WindowState = FormWindowState.Minimized; });
            at(900, () => { say("quick look minimized"); f.TakeFocus(); });
            at(300, () => press(Keys.Escape));
            at(700, () => { say("escape"); log.Add("closed: " + f.IsDisposed); File.WriteAllLines(file, log); Application.ExitThread(); });
            var t = new System.Windows.Forms.Timer { Interval = steps.Peek().Key };
            t.Tick += (s, e) =>
            {
                t.Stop();
                try { steps.Dequeue().Value(); } catch (Exception ex) { log.Add("FAILED " + ex); }
                if (steps.Count > 0) { t.Interval = steps.Peek().Key; t.Start(); }
            };
            f.Reveal(); t.Start();
            Application.Run();
            return 0;
        }
        // A synthetic Alt that lands on our own window puts it in menu mode, where it no longer gets its keys.
        static bool InMenu() { var g = new GuiInfo(); g.Size = System.Runtime.InteropServices.Marshal.SizeOf(typeof(GuiInfo)); return GetGUIThreadInfo(0, ref g) && (g.Flags & 4) != 0; }
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] struct GuiInfo { public int Size, Flags; public IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret; public int L, T, R, B; }
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint thread, ref GuiInfo info);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
    }
}
#endif
