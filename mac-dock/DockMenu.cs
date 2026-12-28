// The part of a Dock icon's right-click menu that is about its app, folder or file: its windows, New Window,
// Show in Explorer, Hide, Close and Force Quit.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace MacDock
{
    // The decisions, without any window or process calls.
    static class DockMenu
    {
        // The window in front, when it (or the window that owns it, for a dialog) is one of these; else Zero.
        internal static IntPtr InFront(ICollection<IntPtr> handles, IntPtr front, IntPtr frontOwner)
        {
            if (front != IntPtr.Zero && handles.Contains(front)) return front;
            return frontOwner != IntPtr.Zero && handles.Contains(frontOwner) ? frontOwner : IntPtr.Zero;
        }

        // The highest of these windows on screen, or the first minimized one when none is showing. "order": front to back.
        internal static IntPtr Topmost(IEnumerable<IntPtr> order, ICollection<IntPtr> handles, Func<IntPtr, bool> minimized)
        {
            IntPtr first = IntPtr.Zero;
            foreach (IntPtr h in order)
            {
                if (!handles.Contains(h)) continue;
                if (!minimized(h)) return h;
                if (first == IntPtr.Zero) first = h;
            }
            return first;
        }

        internal static string CloseAllText(bool snapGroup, int windows)
        {
            return snapGroup && windows == 2 ? "Close Both Windows" : "Close All " + windows + " Windows";
        }

        internal static string WindowTitle(string title, string appName)
        {
            if (string.IsNullOrWhiteSpace(title)) return appName;
            title = title.Trim();
            return title.Length > 46 ? title.Substring(0, 45).TrimEnd() + "…" : title;
        }

        // Starting these again opens another window. Most other apps only come to the front, so they get no New Window.
        static readonly string[] opensAnother = { "explorer", "chrome", "msedge", "brave", "vivaldi", "opera", "firefox", "chromium", "winword", "excel", "powerpnt",
            "notepad", "wordpad", "mspaint", "code", "vscodium", "cursor", "devenv", "windowsterminal", "wt", "cmd", "powershell", "pwsh" };

        // "exe": the running program, null when unknown.
        internal static bool HasNewWindow(string target, string exe)
        {
            string id = Pwa.IdOfTarget(target);
            if (id != null && id.IndexOf("._crx_", StringComparison.OrdinalIgnoreCase) > 0) return true; // an installed web app
            if (!OnDisk(exe) || (IsStoreFile(exe) && id == null)) return false; // Windows may refuse to start a Store app by its file
            return Array.IndexOf(opensAnother, FileName(exe)) >= 0;
        }

        // The file to point out in Explorer: the pinned one, else the running program. Null when there is none to show.
        internal static string FileToShow(string target, string exe)
        {
            string file = target == null ? null : Environment.ExpandEnvironmentVariables(target).Replace('/', '\\');
            if (!OnDisk(file)) file = exe;
            return OnDisk(file) && !IsStoreFile(file) ? file : null; // Explorer can't open the Store apps' folder
        }

        // "running": the name the open windows are listed under (a program's path, a web app's id...); null when unknown.
        internal static bool CanForceQuit(string running)
        {
            if (running == null) return true;
            if (running == DockForm.UacTarget || running == DockForm.ActivityTarget || running.StartsWith(Pwa.AppsFolder + "macdock:", StringComparison.OrdinalIgnoreCase)) return false;
            return !OnDisk(running) || !DockForm.ForceCloseRefused(FileName(running));
        }

        // A web app runs inside its browser: ending that would close every other window of the browser too.
        internal static bool OnlyCloseWindows(string target, string running, int otherWindows)
        {
            // A Start-menu web shortcut isn't listed by itself, and its process may hold any of the browser's windows.
            if (running == null) return Pwa.IdOfTarget(target) != null;
            return otherWindows > 0 && Pwa.IsWebAppId(Pwa.IdOfTarget(running));
        }

        internal static string ForceQuitText(IList<string> alsoClosing)
        {
            string text = "It closes at once. Unsaved work in it is lost.";
            int n = alsoClosing.Count;
            if (n == 0) return text;
            if (n == 1) return text + " " + alsoClosing[0] + " also closes.";
            string last = n <= 3 ? alsoClosing[n - 1] : n - 2 + " others";
            return text + " " + string.Join(", ", alsoClosing.Take(n <= 3 ? n - 1 : 2).ToArray()) + " and " + last + " also close.";
        }

        internal static bool OnDisk(string path)
        {
            return path != null && path.Length > 3 && path.IndexOf('"') < 0 && ((path[1] == ':' && path[2] == '\\') || path.StartsWith(@"\\", StringComparison.Ordinal));
        }

        static bool IsStoreFile(string path) { return path.IndexOf(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase) >= 0; }

        static string FileName(string path)
        {
            string name = path.Substring(path.LastIndexOf('\\') + 1).ToLowerInvariant();
            return name.EndsWith(".exe", StringComparison.Ordinal) ? name.Substring(0, name.Length - 4) : name;
        }
    }

    sealed partial class DockForm
    {
        const int WindowsListed = 10;

        void AddOwnMenu(List<MenuEntry> list, Item it)
        {
            int before = list.Count;
            string name = ItemNames.Display(it.Target, it.Label);
            Item target = it;
            string running = null;
            List<IntPtr> live = it.Handles == null ? new List<IntPtr>() : it.Handles.Where(h => NativeMethods.IsWindow(h)).ToList();

            if (it.Kind == Kind.Folder)
            {
                string folder = Environment.ExpandEnvironmentVariables(it.Target);
                list.Add(MenuEntry.Item("Open in Explorer", null, () => Pwa.Start(folder)));
            }
            if (it.Kind == Kind.App)
            {
                running = MatchRunning(DockScan.RunningCopy(), it.Target);
                if (live.Count >= 2) list.Add(MenuEntry.Menu("Windows", null, WindowList(live, name)));
                if (live.Count > 0 && !IsSettingsGear(it) && DockMenu.HasNewWindow(it.Target, running)) list.Add(MenuEntry.Item("New Window", null, () => OpenNewWindow(target)));
            }
            if ((it.Kind == Kind.App && !IsSettingsGear(it)) || it.Kind == Kind.File)
            {
                string file = DockMenu.FileToShow(it.Target, running);
                if (file != null) list.Add(MenuEntry.Item("Show in Explorer", null, () => ShowInExplorer(file)));
            }
            if (it.Kind == Kind.App && live.Count > 0 && running != UacTarget)
            {
                bool showing = live.Any(h => !NativeMethods.IsIconic(h));
                list.Add(MenuEntry.Item(showing ? "Hide" : "Show", null, () => HideOrShow(live, showing)));
            }
            if (live.Count > 0)
            {
                if (list.Count > before) list.Add(MenuEntry.Sep());
                if (it.Kind == Kind.Minimized) list.Add(MenuEntry.Item("Close", null, () => CloseWindows(live)));
                else if (it.Kind != Kind.Split) list.Add(MenuEntry.Item("Close Window", null, () => CloseWindows(new[] { DockMenu.Topmost(FrontToBack(), live, h => NativeMethods.IsIconic(h)) })));
                if (live.Count >= 2) list.Add(MenuEntry.Item(DockMenu.CloseAllText(it.Kind == Kind.Split, live.Count), null, () => CloseWindows(live))); // WM_CLOSE to each window only; never touches MacDock
                if (it.Kind == Kind.App && DockMenu.CanForceQuit(running)) list.Add(MenuEntry.Item("Force Quit...", null, () => BeginInvoke((Action)(() => ForceQuit(target)))));
            }
            if (list.Count > before) list.Add(MenuEntry.Sep());
        }

        List<MenuEntry> WindowList(List<IntPtr> windows, string name)
        {
            var rows = new List<MenuEntry>();
            IntPtr front = InFront(windows);
            foreach (IntPtr h in windows.Take(WindowsListed))
            {
                IntPtr window = h;
                MenuEntry row = MenuEntry.Item(DockMenu.WindowTitle(WinUtil.TitleOf(h), name), null, () =>
                {
                    MissionControl.DismissForLaunch();
                    if (NativeMethods.IsWindow(window)) FocusWindow(window);
                });
                row.Checked = h == front;
                rows.Add(row);
            }
            rows.Add(MenuEntry.Sep());
            IntPtr shown = windows.FirstOrDefault(h => !NativeMethods.IsIconic(h)); // the overview leaves minimized windows out
            rows.Add(MenuEntry.Item("Show All Windows", null, shown == IntPtr.Zero ? null : (Action)(() =>
            {
                MissionControl.DismissForLaunch();
                if (GestureOverview.Begin(shown)) GestureOverview.Settle(true);
            })));
            return rows;
        }

        static IntPtr InFront(ICollection<IntPtr> windows)
        {
            IntPtr front = Win32.GetForegroundWindow();
            return DockMenu.InFront(windows, front, front == IntPtr.Zero ? IntPtr.Zero : GetAncestor(front, 3)); // GA_ROOTOWNER
        }

        static List<IntPtr> FrontToBack()
        {
            var order = new List<IntPtr>();
            NativeMethods.EnumWindows((h, l) => { order.Add(h); return true; }, IntPtr.Zero);
            return order;
        }

        static void HideOrShow(List<IntPtr> windows, bool hide)
        {
            IntPtr[] these = windows.Where(h => NativeMethods.IsWindow(h) && NativeMethods.IsIconic(h) != hide).ToArray();
            if (these.Length == 0) return;
            if (!hide) WinUtil.Focus(Enumerable.Reverse(these).ToArray()); // the front one last
            else if (these.Length == 1) Minimize(these[0]);
            else foreach (IntPtr h in these) NativeMethods.ShowWindowAsync(h, SW_MINIMIZE);
        }

        static void ShowInExplorer(string file)
        {
            ThreadPool.QueueUserWorkItem(_ => { try { using (Process.Start("explorer.exe", "/select,\"" + file + "\"")) { } } catch (Exception ex) { Program.Log(ex); } });
        }

        static void CloseWindows(IEnumerable<IntPtr> windows)
        {
            foreach (IntPtr h in windows)
            {
                if (h == IntPtr.Zero) continue; // the window is already gone
                try { Win32.PostMessage(h, WinUtil.WM_CLOSE, IntPtr.Zero, IntPtr.Zero); }
                catch (Exception ignoredEx) { DockLog.Swallowed(ignoredEx); }
            }
        }

        // Ends the app's own processes after asking. A web app that shares its browser's process only gets its windows closed.
        void ForceQuit(Item it)
        {
            string name = ItemNames.Display(it.Target, it.Label), running = MatchRunning(DockScan.RunningCopy(), it.Target);
            List<IntPtr> live = it.Handles.Where(h => NativeMethods.IsWindow(h)).ToList();
            if (live.Count == 0) return;
            HashSet<uint> pids = PidsOf(live, running);
            List<IntPtr> others = OtherWindows(live, pids, running);
            if (DockMenu.OnlyCloseWindows(it.Target, running, others.Count))
            {
                Program.Log("FORCECLOSE " + name + ": closing its windows only, the process is shared");
                if (live.Any(h => NativeMethods.IsHungAppWindow(h))) UpdateToast.Notify("“" + name + "” isn't responding", "It runs inside the browser. Force quit the browser to end it.", 6);
                CloseWindows(live);
                return;
            }

            const string yes = "Force Quit";
            using (Bitmap picture = PictureOf(it))
            using (var ask = new MacAlert("Force quit “" + name + "”?", DockMenu.ForceQuitText(NamesOf(others)), picture, new[] { yes, "Cancel" }, 1, 0)) // Cancel is the default
            {
                var owner = new NativeWindow(); // of its own: left to itself WinForms picks the active window, which may be closing
                owner.CreateHandle(new CreateParams());
                try { ask.ShowDialog(owner); } finally { owner.DestroyHandle(); }
                if (ask.Answer != yes) return;
            }

            live = live.Where(h => NativeMethods.IsWindow(h)).ToList();
            if (live.Count == 0) return; // it closed by itself meanwhile
            bool failed = pids.Count == 0;
            pids.IntersectWith(PidsOf(live, running)); // Windows reuses numbers: only processes that still own its windows
            Program.Log("FORCECLOSE " + name + " pids=" + string.Join(",", pids));
            foreach (uint pid in pids)
            {
                try
                {
                    using (var p = Process.GetProcessById((int)pid))
                    {
                        if (ForceCloseRefused(p.ProcessName)) { Program.Log("FORCECLOSE refused " + p.ProcessName + " pid=" + pid); failed = true; continue; }
                        p.Kill();
                    }
                }
                catch (ArgumentException) { }         // already gone
                catch (InvalidOperationException) { } // ended just now
                catch (Win32Exception ex) { Program.Log("FORCECLOSE pid=" + pid + ": " + ex.Message); failed = true; }
            }
            if (failed) UpdateToast.Notify("Couldn't force quit “" + name + "”", "Windows didn't allow it. It may be running as administrator.", 6);
        }

        static Bitmap PictureOf(Item it)
        {
            try { if (it.Icon != null) return new Bitmap(it.Icon); } catch (ArgumentException) { } // replaced while the menu was open
            return Logo();
        }

        // The processes that own these windows; never MacDock's own.
        static HashSet<uint> PidsOf(List<IntPtr> windows, string running)
        {
            var pids = new HashSet<uint>(windows.Select(h => AppPidOf(h)));
            pids.Remove(0);
            if (pids.Count == 0 && DockMenu.OnDisk(running)) // a suspended Store app: found by its program
            {
                try
                {
                    foreach (Process p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(running)))
                        using (p) if (string.Equals(ProcessPath((uint)p.Id), running, StringComparison.OrdinalIgnoreCase)) pids.Add((uint)p.Id);
                }
                catch (Exception ignoredEx) { DockLog.Swallowed(ignoredEx); }
            }
            using (Process me = Process.GetCurrentProcess()) pids.Remove((uint)me.Id); // force quit must never take the dock down with it
            return pids;
        }

        // Windows of other apps that live in these processes, on any desktop: a browser's web apps, or a web app's browser.
        static List<IntPtr> OtherWindows(List<IntPtr> own, HashSet<uint> pids, string running)
        {
            var found = new List<IntPtr>();
            string id = Pwa.IdOfTarget(running);
            bool web = Pwa.IsWebAppId(id);
            var cls = new StringBuilder(64);
            NativeMethods.EnumWindows((h, l) =>
            {
                uint pid; NativeMethods.GetWindowThreadProcessId(h, out pid);
                if (!pids.Contains(pid) || own.Contains(h) || !NativeMethods.IsWindowVisible(h) || NativeMethods.GetWindowTextLength(h) == 0) return true;
                if (NativeMethods.GetWindow(h, 4) != IntPtr.Zero || (NativeMethods.GetWindowLong(h, GWL_EXSTYLE) & WS_EX_TOOLWINDOW) != 0) return true; // GW_OWNER: a dialog
                cls.Clear(); NativeMethods.GetClassName(h, cls, cls.Capacity);
                string other = cls.ToString() == "Chrome_WidgetWin_1" ? Pwa.AumidOfWindow(h) : null;
                if (web ? !Pwa.SameApp(other, id) : Pwa.IsWebAppId(other)) found.Add(h);
                return true;
            }, IntPtr.Zero);
            return found;
        }

        // By their Dock names, else (on another desktop) by their titles.
        List<string> NamesOf(List<IntPtr> windows)
        {
            return windows.Select(h =>
            {
                Item app = items.FirstOrDefault(x => x.Kind == Kind.App && x.Handles.Contains(h));
                return app != null ? ItemNames.Display(app.Target, app.Label) : DockMenu.WindowTitle(WinUtil.TitleOf(h), "A web app");
            }).Distinct().ToList();
        }
    }
}
