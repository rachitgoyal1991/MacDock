// Workspaces: the apps and folders that are open, saved under a name with the place of every window. Opening one starts what is
// missing, moves each window back to its place and brings them to the front. Windows that are not part of it stay where they are.
// A workspace is a tile in the Dock ("workspace:<id>" in dock.txt) and an entry in the Dock's Workspaces menu; workspaces.json
// in the data folder holds them. Not saved: administrators' windows (Windows lets nobody move them), other virtual desktops,
// what is open inside an app (its documents and tabs come back only as far as the app itself brings them back).

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace MacDock
{
    sealed class SavedWindow
    {
        public string Target { get; set; }  // the exe, or a web app's / MacDock app's Start menu id
        public string AppId { get; set; }   // a packaged app's id: its exe can't be started directly
        public string Folder { get; set; }  // File Explorer: the folder it shows
        public string Title { get; set; }   // only when the app has several windows, to tell them apart
        public string State { get; set; }   // "max", "min" or null
        public bool Zoomed { get; set; }    // minimized, and maximized when it comes back
        public bool Fixed { get; set; }     // its size can't be changed
        public int X { get; set; }          // from the display's corner, in pixels
        public int Y { get; set; }
        public int W { get; set; }
        public int H { get; set; }
        public string Monitor { get; set; } // the monitor's own identity; null when Windows doesn't tell
        public string Screen { get; set; }
        public int ScreenW { get; set; }
        public int ScreenH { get; set; }
    }

    sealed class Workspace
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public long Saved { get; set; }
        public List<SavedWindow> Windows { get; set; } // front first
    }

    static partial class Workspaces
    {
        public const string Scheme = "workspace:";
        static string FilePath { get { return AppPaths.Setting("workspaces.json"); } }

        // ---------- the list (replaced, never changed: the dock's scanner reads it on its own thread) ----------

        static volatile List<Workspace> all;
        static volatile bool unreadable; // then nothing is written over the file

        internal static List<Workspace> All
        {
            get
            {
                if (all != null) return all;
                var list = new List<Workspace>();
                try
                {
                    if (File.Exists(FilePath)) list = Parse(File.ReadAllText(FilePath, Encoding.UTF8));
                }
                catch (Exception ex) { unreadable = true; Program.Log(ex); }
                return all = list;
            }
        }

        internal static List<Workspace> Parse(string json)
        {
            var list = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 }.Deserialize<List<Workspace>>(json) ?? new List<Workspace>();
            list.RemoveAll(w => w == null || string.IsNullOrEmpty(w.Id));
            foreach (Workspace w in list) { w.Windows = (w.Windows ?? new List<SavedWindow>()).Where(x => x != null && !string.IsNullOrEmpty(x.Target)).ToList(); if (string.IsNullOrWhiteSpace(w.Name)) w.Name = "Workspace"; }
            return list;
        }

        static bool Store(List<Workspace> list)
        {
            if (unreadable) { Say("The saved workspaces can’t be read, so nothing was changed. The file is " + FilePath + "."); return false; }
            try { SettingsStore.WriteText(FilePath, new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 }.Serialize(list)); }
            catch (Exception ex) { Program.Log(ex); Say("The workspace couldn’t be saved."); return false; }
            all = list;
            return true;
        }

        public static Workspace Find(string target)
        {
            return target != null && target.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase) ? All.Find(w => string.Equals(w.Id, target.Substring(Scheme.Length), StringComparison.OrdinalIgnoreCase)) : null;
        }

        static void Say(string text) { UpdateToast.Notify("Workspaces", text, 6); }

        // ---------- what is open ----------

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetApplicationUserModelId(IntPtr process, ref int length, StringBuilder id);
        [StructLayout(LayoutKind.Sequential)] struct Placement { public int Length, Flags, Show; public Point Min, Max; public Win32.RECT Normal; }
        [DllImport("user32.dll")] static extern bool GetWindowPlacement(IntPtr h, ref Placement p);
        [DllImport("user32.dll")] static extern bool SetWindowPlacement(IntPtr h, ref Placement p);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
        [StructLayout(LayoutKind.Sequential)] struct LastInput { public int Size; public int Time; }
        [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInput i);

        internal sealed class Live { public IntPtr Handle; public string Target, Title, Folder; }

        static string ClassOf(IntPtr h) { var s = new StringBuilder(80); NativeMethods.GetClassName(h, s, s.Capacity); return s.ToString(); }
        static bool IsExplorer(string target) { return target.EndsWith("\\explorer.exe", StringComparison.OrdinalIgnoreCase); }

        // Every app window that can be saved or placed, front first. Not on the UI thread.
        static List<Live> Running(bool folders) { bool asked; return Running(folders, out asked); }
        static List<Live> Running(bool folders, out bool asked) // asked: false when File Explorer didn't answer
        {
            var order = new Dictionary<IntPtr, int>();
            NativeMethods.EnumWindows((h, l) => { order[h] = order.Count; return true; }, IntPtr.Zero);
            string self = Application.ExecutablePath;
            var list = new List<Live>();
            foreach (var app in DockForm.EnumerateRunningWindows())
            {
                if (app.Key.StartsWith("elevated:") || app.Key == DockForm.UacTarget || app.Key == DockForm.ActivityTarget || string.Equals(app.Key, self, StringComparison.OrdinalIgnoreCase)) continue;
                foreach (IntPtr h in app.Value)
                {
                    if (IsExplorer(app.Key) && ClassOf(h) != "CabinetWClass") continue; // a copy window, a properties sheet
                    list.Add(new Live { Handle = h, Target = app.Key, Title = TitleOf(h) });
                }
            }
            asked = true;
            if (folders && list.Exists(w => IsExplorer(w.Target)))
            {
                // File Explorer answers for itself, and a window that hangs (a lost network drive) would never do so.
                var found = new Dictionary<IntPtr, string>();
                var t = new Thread(() => ReadFolders(list, found)) { IsBackground = true, Name = "Workspace folders" };
                t.SetApartmentState(ApartmentState.STA); t.Start();
                asked = t.Join(3000);
                if (asked) foreach (Live w in list) { string at; if (found.TryGetValue(w.Handle, out at)) w.Folder = at; }
            }
            return list.OrderBy(w => { int i; return order.TryGetValue(w.Handle, out i) ? i : int.MaxValue; }).ToList();
        }

        // The folder each File Explorer window shows; with several tabs, the one its title names.
        static void ReadFolders(List<Live> list, Dictionary<IntPtr, string> found)
        {
            try
            {
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
                foreach (dynamic w in shell.Windows())
                {
                    try
                    {
                        IntPtr h = new IntPtr(Convert.ToInt64(w.HWND));
                        Live at = list.Find(x => x.Handle == h);
                        if (at == null) continue;
                        string path = w.Document.Folder.Self.Path, name = w.LocationName;
                        if (!found.ContainsKey(h) || (!string.IsNullOrEmpty(name) && at.Title.StartsWith(name, StringComparison.CurrentCultureIgnoreCase))) found[h] = path;
                    }
                    catch (Exception ex) { DockLog.Swallowed(ex); } // a window that is closing, or not a folder
                }
            }
            catch (Exception ex) { DockLog.Swallowed(ex); }
        }

        static bool Sizable(IntPtr h) { return (NativeMethods.GetWindowLong(h, -16) & 0x40000) != 0; } // WS_THICKFRAME
        static string TitleOf(IntPtr h) { var t = new StringBuilder(260); Win32.GetWindowText(h, t, t.Capacity); return t.ToString(); }
        static bool OfAdmin(IntPtr h) { uint pid; NativeMethods.GetWindowThreadProcessId(h, out pid); return StageManager.Elevated(pid); }

        static string PackagedId(Live w)
        {
            if (w.Target.IndexOf("\\WindowsApps\\", StringComparison.OrdinalIgnoreCase) < 0 && w.Target.IndexOf("\\SystemApps\\", StringComparison.OrdinalIgnoreCase) < 0 && ClassOf(w.Handle) != "ApplicationFrameWindow") return null;
            if (ClassOf(w.Handle) == "ApplicationFrameWindow") return Pwa.AumidOfWindow(w.Handle);
            uint pid; NativeMethods.GetWindowThreadProcessId(w.Handle, out pid);
            IntPtr p = NativeMethods.OpenProcess(0x1000, false, pid);
            if (p == IntPtr.Zero) return null;
            try { int n = 300; var id = new StringBuilder(n); return GetApplicationUserModelId(p, ref n, id) == 0 ? id.ToString() : null; }
            finally { NativeMethods.CloseHandle(p); }
        }

        // skipped: windows of an administrator's app, which can't be moved.
        internal static List<SavedWindow> Capture(out int skipped, Predicate<string> only = null)
        {
            var saved = new List<SavedWindow>(); skipped = 0;
            bool asked;
            List<Live> live = Running(true, out asked);
            if (!asked) throw new TimeoutException("File Explorer doesn't answer");
            foreach (Live w in live)
            {
                if (only != null && !only(w.Target)) continue;
                if (OfAdmin(w.Handle)) { skipped++; continue; }
                var p = new Placement { Length = Marshal.SizeOf(typeof(Placement)) };
                Win32.RECT r;
                if (!GetWindowPlacement(w.Handle, ref p) || !Native.GetWindowRect(w.Handle, out r)) continue;
                bool min = Native.IsIconic(w.Handle), max = Native.IsZoomed(w.Handle);
                Rectangle at = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
                Screen on = Screen.FromHandle(w.Handle);
                if (min || max)
                {
                    // Where it goes when it is restored. Windows gives that from the corner of the working area.
                    at = Rectangle.FromLTRB(p.Normal.Left, p.Normal.Top, p.Normal.Right, p.Normal.Bottom);
                    if (min) on = Screen.FromRectangle(at);
                    at.Offset(on.WorkingArea.X - on.Bounds.X, on.WorkingArea.Y - on.Bounds.Y);
                }
                if (at.Width < 40 || at.Height < 30) continue;
                saved.Add(new SavedWindow
                {
                    Target = w.Target, AppId = PackagedId(w), Folder = w.Folder,
                    Title = live.Count(x => x.Target == w.Target) > 1 ? w.Title : null,
                    State = min ? "min" : max ? "max" : null, Zoomed = min && (p.Flags & 2) != 0, Fixed = !Sizable(w.Handle),
                    X = at.X - on.Bounds.X, Y = at.Y - on.Bounds.Y, W = at.Width, H = at.Height,
                    Monitor = DeskWidgets.MonitorId(on), Screen = on.DeviceName, ScreenW = on.Bounds.Width, ScreenH = on.Bounds.Height
                });
            }
            return saved;
        }

        // ---------- which window is which ----------

        // Discord, Postman and others live in "app-1.2.3", which is another folder after every update.
        static readonly System.Text.RegularExpressions.Regex VersionFolder = new System.Text.RegularExpressions.Regex(@"\\app-(\d+(?:\.\d+)*)[^\\]*\\", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        internal static string AppKey(string target) { return VersionFolder.Replace(DockForm.NormPath(target), "\\app-*\\").ToLowerInvariant(); }
        static bool SameApp(string a, string b) { return AppKey(a) == AppKey(b); }

        // The exe as it is installed now: the newest "app-…" folder that has it.
        internal static string Current(string exe)
        {
            var m = VersionFolder.Match(exe);
            if (!m.Success) return exe;
            string rest = exe.Substring(m.Index + m.Length), best = exe; Version newest = null;
            try
            {
                foreach (string d in Directory.GetDirectories(exe.Substring(0, m.Index), "app-*"))
                {
                    var n = VersionFolder.Match(d + "\\"); Version v; string at = Path.Combine(d, rest);
                    if (n.Success && Version.TryParse(n.Groups[1].Value.Contains(".") ? n.Groups[1].Value : n.Groups[1].Value + ".0", out v) && (newest == null || v > newest) && File.Exists(at)) { newest = v; best = at; }
                }
            }
            catch (Exception ex) { DockLog.Swallowed(ex); }
            return best;
        }

        // Gives every saved window without one an open window of the same app: the same title first, then any. A folder only
        // ever gets a window that shows it.
        internal static void Match(IList<SavedWindow> saved, IntPtr[] have, List<Live> live, Predicate<int> skip = null)
        {
            var taken = new HashSet<IntPtr>(have);
            for (int pass = 0; pass < 2; pass++)
                for (int i = 0; i < saved.Count; i++)
                {
                    if (have[i] != IntPtr.Zero || (skip != null && skip(i))) continue;
                    SavedWindow s = saved[i];
                    Live hit = live.Find(w => !taken.Contains(w.Handle) && SameApp(w.Target, s.Target)
                        && (s.Folder == null ? w.Folder == null : string.Equals(w.Folder, s.Folder, StringComparison.OrdinalIgnoreCase))
                        && (pass == 1 || (s.Title != null && w.Title == s.Title)));
                    if (hit != null) { have[i] = hit.Handle; taken.Add(hit.Handle); }
                }
        }

        // ---------- where it goes ----------

        // On the same display it goes exactly where it was. On another size of display (the monitor is away, or its resolution
        // changed) it keeps its proportions and stays inside the working area.
        internal static Rectangle PlaceOn(SavedWindow s, Rectangle screen, Rectangle work)
        {
            if (screen.Width == s.ScreenW && screen.Height == s.ScreenH) return new Rectangle(screen.X + s.X, screen.Y + s.Y, s.W, s.H);
            double kx = screen.Width / (double)Math.Max(1, s.ScreenW), ky = screen.Height / (double)Math.Max(1, s.ScreenH);
            int w = Math.Min(work.Width, (int)Math.Round(s.W * kx)), h = Math.Min(work.Height, (int)Math.Round(s.H * ky));
            int x = screen.X + (int)Math.Round(s.X * kx), y = screen.Y + (int)Math.Round(s.Y * ky);
            return new Rectangle(Math.Max(work.Left, Math.Min(work.Right - w, x)), Math.Max(work.Top, Math.Min(work.Bottom - h, y)), w, h);
        }

        static Screen ScreenFor(SavedWindow s)
        {
            Screen[] now = Screen.AllScreens;
            if (s.Monitor != null && now.Any(x => DeskWidgets.MonitorId(x) != null)) return now.FirstOrDefault(x => DeskWidgets.MonitorId(x) == s.Monitor) ?? Screen.PrimaryScreen;
            return now.FirstOrDefault(x => x.DeviceName == s.Screen && x.Bounds.Width == s.ScreenW && x.Bounds.Height == s.ScreenH) ?? Screen.PrimaryScreen;
        }

        static bool InPlace(SavedWindow s, IntPtr h, Rectangle at, Screen on)
        {
            if (Native.IsIconic(h)) return s.State == "min";
            if (s.State == "min") return false;
            if (Native.IsZoomed(h)) return s.State == "max" && Screen.FromHandle(h).DeviceName == on.DeviceName;
            Win32.RECT r;
            if (s.State == "max" || !Native.GetWindowRect(h, out r)) return false;
            bool sized = !Sizable(h) || (Math.Abs(r.Right - r.Left - at.Width) < 8 && Math.Abs(r.Bottom - r.Top - at.Height) < 8);
            return sized && Math.Abs(r.Left - at.X) < 8 && Math.Abs(r.Top - at.Y) < 8;
        }

        // Never waits for the app: everything is only asked for.
        static void Place(SavedWindow s, IntPtr h)
        {
            Screen on = ScreenFor(s);
            Rectangle at = PlaceOn(s, on.Bounds, on.WorkingArea);
            if (InPlace(s, h, at, on) || NativeMethods.IsHungAppWindow(h)) return;
            if (s.State == "min" && s.Zoomed)
            {
                var p = new Placement { Length = Marshal.SizeOf(typeof(Placement)), Flags = 4 | 2, Show = 7, Min = new Point(-1, -1), Max = new Point(-1, -1) }; // ASYNC | RESTORETOMAXIMIZED
                Rectangle n = at; n.Offset(on.Bounds.X - on.WorkingArea.X, on.Bounds.Y - on.WorkingArea.Y); // it counts from the corner of the working area
                p.Normal = new Win32.RECT { Left = n.Left, Top = n.Top, Right = n.Right, Bottom = n.Bottom };
                SetWindowPlacement(h, ref p);
                return;
            }
            if (Native.IsIconic(h) || Native.IsZoomed(h)) NativeMethods.ShowWindowAsync(h, 4); // restored, not brought to the front
            uint fixedSize = Sizable(h) ? 0 : 1u;
            Native.SetWindowPos(h, IntPtr.Zero, at.X, at.Y, at.Width, at.Height, 0x4 | 0x10 | 0x4000 | fixedSize); // NOZORDER | NOACTIVATE | ASYNC
            if (s.State == "max") NativeMethods.ShowWindowAsync(h, 3);
            else if (s.State == "min") NativeMethods.ShowWindowAsync(h, 7);
        }

        // ---------- opening ----------

        static int run;                  // the newest one counts: the next click ends the one still opening
        static string opening; static int openingAt;
        // Started, but no window yet: by app or folder, with when. The next run waits for those instead of starting them again.
        static readonly Dictionary<string, int> loading = new Dictionary<string, int>();

        const int Longest = 45000, NextStart = 1500, Settles = 2600, NoMore = 10000; // ms

        public static void Open(Workspace w) { Open(w, null); }

        internal static void Open(Workspace w, Action<string> done)
        {
            if (StageManager.On) { Say("Turn off Stage Manager first: it arranges the windows itself."); return; }
            if (DesktopSlide.Out) DesktopSlide.Toggle(); // Show Desktop: its windows come back first
            if (opening == w.Id && unchecked(Environment.TickCount - openingAt) < 1500) return; // a double click
            opening = w.Id; openingAt = Environment.TickCount;
            int mine = Interlocked.Increment(ref run);
            var t = new Thread(() =>
            {
                string missing = "";
                try { missing = Run(w, mine); } catch (Exception ex) { Program.Log(ex); }
                if (mine == run) { opening = null; lock (loading) loading.Clear(); if (missing.Length > 0) Say("Couldn’t open " + missing + "."); }
                if (done != null) done(missing);
            }) { IsBackground = true, Name = "Workspace" };
            t.SetApartmentState(ApartmentState.STA); // File Explorer's windows are asked through the shell
            t.Start();
        }

        static bool Start(SavedWindow s)
        {
            if (s.Folder != null)
            {
                if (s.Folder.StartsWith("::")) { Pwa.Start("shell:" + s.Folder); return true; }
                if (!Directory.Exists(s.Folder)) return false;
                Pwa.Start(s.Folder); return true;
            }
            if (s.Target.StartsWith(Pwa.AppsFolder, StringComparison.OrdinalIgnoreCase))
            {
                string id = Pwa.IdOfTarget(s.Target);
                if (id != null && id.StartsWith("macdock:")) MacWindow.Open(id); else Pwa.Start(s.Target);
                return true;
            }
            if (!string.IsNullOrEmpty(s.AppId)) { Pwa.Start(Pwa.TargetFor(s.AppId)); return true; }
            string exe = Current(s.Target);
            if (!File.Exists(exe)) return false;
            Pwa.Start(exe); return true;
        }

        // Has the user pressed something since the last time this was asked? Moving the pointer doesn't count.
        sealed class Hands
        {
            int last = InputAt(); Point at = Control.MousePosition;
            static int InputAt() { var i = new LastInput { Size = 8 }; return GetLastInputInfo(ref i) ? i.Time : 0; }
            public Hands() { Click(); }
            static bool Click() { bool l = GetAsyncKeyState(1) != 0, r = GetAsyncKeyState(2) != 0; return l || r; } // down now, or pressed in between
            public bool Pressed()
            {
                int now = InputAt(); Point p = Control.MousePosition;
                bool click = Click(), key = now != last && p == at;
                last = now; at = p;
                return click || key;
            }
        }

        sealed class Slot
        {
            public IntPtr H; public int Since;
            public bool Kept;  // it was open already
            public bool Done;  // no longer put right
        }
        sealed class Group { public List<int> Slots; public string Key; public int Started, StartedAt, OpenThen; public bool Failed, Seen; }

        // Returns the names of what couldn't be opened.
        static string Run(Workspace w, int mine)
        {
            List<SavedWindow> want = w.Windows;
            int n = want.Count, start = Environment.TickCount;
            Func<int> now = () => unchecked(Environment.TickCount - start);
            for (int i = 0; i < 20 && DesktopSlide.Busy; i++) Thread.Sleep(80);
            var slots = Enumerable.Range(0, n).Select(i => new Slot()).ToArray();
            // A window of a fixed size where there was none like that: a splash screen or a sign-in. The real one comes after it.
            Predicate<int> passing = i => slots[i].H != IntPtr.Zero && !slots[i].Kept && !want[i].Fixed && !Sizable(slots[i].H);
            Predicate<int> there = i => slots[i].H != IntPtr.Zero && !passing(i);
            Func<IntPtr[]> have = () => slots.Select(x => x.H).ToArray();
            bool folders = want.Any(s => IsExplorer(s.Target));
            // Started one window at a time per app, or per folder: an app may bring back several windows by itself.
            var groups = Enumerable.Range(0, n).GroupBy(i => (want[i].Folder ?? "").ToLowerInvariant() + "|" + AppKey(want[i].Target)).Select(g => new Group { Slots = g.ToList(), Key = g.Key }).ToList();
            var groupOf = new Group[n]; foreach (Group g in groups) foreach (int i in g.Slots) groupOf[i] = g;
            var hands = new Hands(); bool working = false, first = true;
            IntPtr front = IntPtr.Zero;
            while (mine == run)
            {
                for (int i = 0; i < n; i++) if (slots[i].H != IntPtr.Zero && !slots[i].Kept && (!NativeMethods.IsWindow(slots[i].H) || (passing(i) && !NativeMethods.IsWindowVisible(slots[i].H)))) slots[i].H = IntPtr.Zero; // it was a splash screen, or the user closed it: no other is started for it
                if (Enumerable.Range(0, n).Any(i => !there(i)))
                {
                    bool asked; IntPtr[] to = have();
                    List<Live> live = Running(folders, out asked);
                    if (!asked)
                    {
                        // File Explorer hangs: its windows are left alone, the other apps don't wait for it.
                        folders = false;
                        foreach (Group g in groups) if (IsExplorer(want[g.Slots[0]].Target)) g.Failed = true;
                    }
                    for (int i = 0; i < n; i++)
                        if (passing(i)) { Live real = live.Find(x => SameApp(x.Target, want[i].Target) && x.Folder == null && Sizable(x.Handle) && !to.Contains(x.Handle)); if (real != null) to[i] = real.Handle; } // it came while the splash is still there
                    Match(want, to, live, i => groupOf[i].Failed);
                    for (int i = 0; i < n; i++)
                    {
                        Slot s = slots[i];
                        if (s.H == to[i]) continue;
                        s.H = to[i]; s.Since = now(); s.Kept = first && (want[i].Fixed || Sizable(s.H)); s.Done = OfAdmin(s.H); groupOf[i].Seen = true;
                        if (passing(i)) { if (groupOf[i].Started == 0) { groupOf[i].Started = 1; groupOf[i].StartedAt = now(); } continue; } // it is on its way already
                        lock (loading) loading.Remove(groupOf[i].Key);
                        if (!s.Done) Place(want[i], s.H);
                    }
                    foreach (Group g in groups)
                    {
                        if (mine != run) break;
                        if (g.Failed || g.Slots.TrueForAll(i => slots[i].H != IntPtr.Zero)) continue;
                        int open = g.Slots.Count(i => there(i)), latest = g.Slots.Max(i => slots[i].H == IntPtr.Zero ? 0 : slots[i].Since);
                        if (g.Started == 0)
                        {
                            int since; bool under; lock (loading) under = loading.TryGetValue(g.Key, out since);
                            if (under && unchecked(Environment.TickCount - since) < 20000) { g.Started = 1; g.StartedAt = now(); g.OpenThen = open; continue; }
                        }
                        else if (open <= g.OpenThen || now() - latest <= NextStart || g.Started >= g.Slots.Count)
                        {
                            // Many apps only ever have one window: no more are coming.
                            if (open > 0 && now() - Math.Max(g.StartedAt, latest) > NoMore) g.Failed = true;
                            continue;
                        }
                        g.Started++; g.StartedAt = now(); g.OpenThen = open;
                        lock (loading) loading[g.Key] = Environment.TickCount;
                        if (!Start(want[g.Slots.First(i => slots[i].H == IntPtr.Zero)])) g.Failed = true;
                    }
                }
                if (first) { Front(want, have()); first = false; hands = new Hands(); Thread.Sleep(150); hands.Pressed(); front = Win32.GetForegroundWindow(); } // not our own key tap
                IntPtr fore = Win32.GetForegroundWindow();
                if (hands.Pressed())
                {
                    working = true;
                    foreach (Slot s in slots) if (s.H != IntPtr.Zero && (s.H == fore || s.H == front) && !passing(Array.IndexOf(slots, s))) s.Done = true; // the user has it in hand
                }
                front = fore;
                // An app that brings its windows back by itself often names them late: then they turn out to be each other's.
                for (int i = 0; i < n; i++)
                {
                    if (want[i].Title == null || slots[i].H == IntPtr.Zero || slots[i].Kept || slots[i].Done || passing(i)) continue;
                    string title = TitleOf(slots[i].H);
                    if (title == want[i].Title) continue;
                    int j = groupOf[i].Slots.FindIndex(k => k != i && want[k].Title == title && !slots[k].Kept && !slots[k].Done && (slots[k].H == IntPtr.Zero || TitleOf(slots[k].H) != title));
                    if (j < 0) continue;
                    j = groupOf[i].Slots[j];
                    Slot other = slots[j]; slots[j] = slots[i]; slots[i] = other;
                    slots[j].Since = now(); if (other.H != IntPtr.Zero) other.Since = now();
                }
                // Some apps put their window where they like a moment after it appears.
                for (int i = 0; i < n; i++)
                {
                    Slot s = slots[i];
                    if (s.H == IntPtr.Zero || s.Done) continue;
                    if (passing(i)) { s.Since = now(); continue; }
                    int age = now() - s.Since;
                    if (age > 250 && NativeMethods.IsWindow(s.H)) Place(want[i], s.H);
                    if (age > (s.Kept ? 250 : Settles)) s.Done = true;
                }
                if (now() > Longest || groups.TrueForAll(g => g.Slots.TrueForAll(i => slots[i].H == IntPtr.Zero ? g.Failed : slots[i].Done))) break;
                Thread.Sleep(300);
            }
            if (mine != run) return "";
            // In their old order again, unless the user has begun to work meanwhile.
            if (!working && slots.Any(s => s.H != IntPtr.Zero && !s.Kept)) Front(want, have());
            return string.Join(", ", groups.Where(g => !g.Seen).Select(g => NameOf(want[g.Slots[0]])).Distinct().ToArray());
        }

        // The front window gets the focus and the others line up behind it, in their old order.
        static void Front(List<SavedWindow> want, IntPtr[] have)
        {
            var up = new List<IntPtr>();
            for (int i = 0; i < want.Count; i++)
                if (have[i] != IntPtr.Zero && want[i].State != "min" && NativeMethods.IsWindow(have[i]) && !NativeMethods.IsHungAppWindow(have[i]) && !up.Contains(have[i])) up.Add(have[i]);
            if (up.Exists(h => !Topmost(h))) up.RemoveAll(Topmost); // those are above the others anyway
            if (up.Count == 0) return;
            IntPtr top = up[0];
            uint pid; NativeMethods.GetWindowThreadProcessId(top, out pid);
            DockForm dock = DockForm.Instance;
            if (dock != null && pid == (uint)System.Diagnostics.Process.GetCurrentProcess().Id) dock.BeginInvoke((Action)(() => WinUtil.FocusHeld(top))); // MacDock's own, on its own thread
            else WinUtil.FocusUnder(top); // Focus would lift it above topmost windows for a moment, and a window put behind it then stays on top for good
            for (int i = 0; i < 30 && Win32.GetForegroundWindow() != top; i++) Thread.Sleep(30);
            for (int i = up.Count - 1; i > 0; i--)
                if (!Topmost(up[i]) && !Topmost(top)) Native.SetWindowPos(up[i], top, 0, 0, 0, 0, 0x1 | 0x2 | 0x10); // NOSIZE | NOMOVE | NOACTIVATE; waits, or the order would be left to chance
        }
        static bool Topmost(IntPtr h) { return (NativeMethods.GetWindowLong(h, -20) & 0x8) != 0; }

        internal static string NameOf(SavedWindow s)
        {
            if (s.Folder != null) { string f = Path.GetFileName(s.Folder.TrimEnd('\\')); return s.Folder.StartsWith("::") ? "File Explorer" : f.Length > 0 ? f : s.Folder; }
            return DockForm.DefaultLabel(Kind.App, string.IsNullOrEmpty(s.AppId) ? s.Target : Pwa.TargetFor(s.AppId));
        }

        // ---------- the commands (UI thread) ----------

        static bool busy;

        // What is open now goes to "then", on the UI thread.
        static void Take(Action<List<SavedWindow>, int> then)
        {
            if (busy) return;
            if (StageManager.On) { Say("Turn off Stage Manager first: it keeps the other windows minimized."); return; }
            if (DesktopSlide.Out) DesktopSlide.Toggle();
            busy = true;
            var t = new Thread(() =>
            {
                List<SavedWindow> got = null; int skipped = 0;
                try { for (int i = 0; i < 20 && DesktopSlide.Busy; i++) Thread.Sleep(80); got = Capture(out skipped); } catch (Exception ex) { Program.Log(ex); }
                DockForm.Instance.BeginInvoke((Action)(() =>
                {
                    busy = false;
                    if (got == null) Say("The open windows couldn’t be read.");
                    else if (got.Count == 0) Say("No windows are open that can be saved.");
                    else then(got, skipped);
                }));
            }) { IsBackground = true, Name = "Workspace" };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        internal static string Summary(List<SavedWindow> windows, int skipped)
        {
            var names = windows.Select(NameOf).Distinct().ToList();
            string s = (windows.Count == 1 ? "1 window: " : windows.Count + " windows: ") + string.Join(", ", names.Take(6).ToArray()) + (names.Count > 6 ? " and " + (names.Count - 6) + " more" : "") + ".";
            return skipped == 0 ? s : s + " Left out: " + (skipped == 1 ? "1 window" : skipped + " windows") + " running as administrator.";
        }

        public static void SaveNew()
        {
            Take((windows, skipped) =>
            {
                string name = MacSheet.Show(null, "Save Workspace", Summary(windows, skipped), "Save", FreeName("Workspace"));
                if (string.IsNullOrWhiteSpace(name)) return;
                var w = new Workspace { Id = Guid.NewGuid().ToString("N").Substring(0, 12), Name = FreeName(name.Trim()), Saved = DateTime.UtcNow.Ticks, Windows = windows };
                if (Store(All.Concat(new[] { w }).ToList())) DockForm.Instance.PinWorkspace(w);
            });
        }

        // "Work", "Work 2", ...
        internal static string FreeName(string name, string id = null)
        {
            string n = name;
            for (int i = 2; All.Exists(w => w.Id != id && string.Equals(w.Name, n, StringComparison.CurrentCultureIgnoreCase)); i++) n = name + " " + i;
            return n;
        }

        static void Change(Workspace old, string name, List<SavedWindow> windows)
        {
            var w = new Workspace { Id = old.Id, Name = name ?? old.Name, Saved = DateTime.UtcNow.Ticks, Windows = windows ?? old.Windows };
            if (Store(All.Select(x => x.Id == old.Id ? w : x).ToList())) DockForm.Instance.WorkspacesChanged();
        }

        static void Update(Workspace w)
        {
            Take((windows, skipped) =>
            {
                Workspace cur = All.Find(x => x.Id == w.Id);
                if (cur != null && MacSheet.Show(null, "Replace what “" + cur.Name + "” opens?", Summary(windows, skipped), "Replace") != null) Change(cur, null, windows);
            });
        }

        static void Rename(Workspace w)
        {
            string name = RenameBox.Show(w.Name, "Rename Workspace");
            Workspace cur = All.Find(x => x.Id == w.Id);
            if (cur != null && !string.IsNullOrWhiteSpace(name)) Change(cur, FreeName(name.Trim(), cur.Id), null);
        }

        static void Delete(Workspace w)
        {
            if (MacSheet.Show(null, "Delete “" + w.Name + "”?", "The apps and folders themselves are not touched.", "Delete", null, true) == null) return;
            if (Store(All.Where(x => x.Id != w.Id).ToList())) DockForm.Instance.RemovePinsWhere(t => string.Equals(t, Scheme + w.Id, StringComparison.OrdinalIgnoreCase));
        }

        static Action Later(Action a) { return () => DockForm.Instance.BeginInvoke(a); } // once the menu has gone

        public static void AddItemMenu(List<MenuEntry> list, Workspace w)
        {
            list.Add(MenuEntry.Item("Open", null, () => Open(w)));
            list.Add(MenuEntry.Item("Update to Open Windows...", null, Later(() => Update(w))));
            list.Add(MenuEntry.Item("Rename...", null, Later(() => Rename(w))));
            list.Add(MenuEntry.Item("Delete Workspace...", null, Later(() => Delete(w))));
            list.Add(MenuEntry.Sep());
        }

        public static MenuEntry Menu()
        {
            var list = new List<MenuEntry>();
            foreach (Workspace w in All) { Workspace it = w; list.Add(MenuEntry.Item(w.Name.Length > 32 ? w.Name.Substring(0, 31) + "…" : w.Name, null, () => Open(it))); }
            if (list.Count > 0) list.Add(MenuEntry.Sep());
            list.Add(MenuEntry.Item("Save Open Windows...", null, Later(SaveNew)));
            var off = All.Where(w => !DockForm.Instance.IsPinned(Scheme + w.Id)).ToList();
            if (off.Count > 0) list.Add(MenuEntry.Item("Show All in Dock", null, Later(() => { foreach (Workspace w in off) DockForm.Instance.PinWorkspace(w); })));
            return MenuEntry.Menu("Workspaces", "workspace", list);
        }

        // ---------- the tile: a small desktop with the windows where they will be ----------

        // icons: by window, null where there is none yet.
        internal static Bitmap Tile(Workspace w, IList<Bitmap> icons, int size)
        {
            var tile = new Bitmap(size, size, PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(tile))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias; g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                float u = size / 96f;
                var body = new RectangleF(1.5f * u, 1.5f * u, size - 3 * u, size - 3 * u);
                using (GraphicsPath p = Layered.RoundedRect(body, size * 0.225f))
                using (var fill = new LinearGradientBrush(body, Color.FromArgb(92, 124, 250), Color.FromArgb(42, 52, 138), 90f))
                using (var rim = new Pen(Color.FromArgb(110, 255, 255, 255), 1.5f * u)) { g.FillPath(fill, p); g.DrawPath(rim, p); }
                // The apps' first windows on the display that has the most of them; at this size more than four can't be told apart.
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var shown = Enumerable.Range(0, w.Windows.Count).Where(i => w.Windows[i].State != "min").GroupBy(i => w.Windows[i].Monitor ?? w.Windows[i].Screen).OrderByDescending(m => m.Count()).SelectMany(m => m.Take(12)).Where(i => seen.Add(w.Windows[i].Folder ?? w.Windows[i].Target)).Take(4).ToList();
                if (shown.Count == 0) shown = Enumerable.Range(0, Math.Min(4, w.Windows.Count)).ToList();
                RectangleF[] cells = Cells(shown.Count, new RectangleF(13 * u, 13 * u, 70 * u, 70 * u), 5 * u);
                for (int k = 0; k < shown.Count; k++)
                {
                    RectangleF c = cells[k];
                    using (GraphicsPath p = Layered.RoundedRect(c, 7 * u)) using (var b = new SolidBrush(Color.FromArgb(58, 255, 255, 255))) g.FillPath(b, p);
                    Bitmap icon = icons[shown[k]];
                    float s = Math.Min(c.Width, c.Height) * (shown.Count == 1 ? 0.72f : 0.86f);
                    if (icon != null) g.DrawImage(icon, c.X + (c.Width - s) / 2, c.Y + (c.Height - s) / 2, s, s);
                }
            }
            return tile;
        }

        static RectangleF[] Cells(int n, RectangleF a, float gap)
        {
            float hw = (a.Width - gap) / 2, hh = (a.Height - gap) / 2, r = a.X + hw + gap, b = a.Y + hh + gap;
            if (n <= 1) return new[] { a };
            if (n == 2) return new[] { new RectangleF(a.X, a.Y + 14 * a.Width / 70, hw, a.Height - 28 * a.Width / 70), new RectangleF(r, a.Y + 14 * a.Width / 70, hw, a.Height - 28 * a.Width / 70) };
            if (n == 3) return new[] { new RectangleF(a.X, a.Y, hw, a.Height), new RectangleF(r, a.Y, hw, hh), new RectangleF(r, b, hw, hh) };
            return new[] { new RectangleF(a.X, a.Y, hw, hh), new RectangleF(r, a.Y, hw, hh), new RectangleF(a.X, b, hw, hh), new RectangleF(r, b, hw, hh) };
        }
    }

    sealed partial class DockForm
    {
        internal void PinWorkspace(Workspace w) { AddPin(Workspaces.Scheme + w.Id, Workspaces.Scheme + w.Id, 2); }
        internal void WorkspacesChanged() { LoadConfig(); RebuildItems(); }

        void BuildWorkspace(Item it)
        {
            Workspace w = Workspaces.Find(it.Target);
            if (w == null) { it.Icon = Tile(Logo()); return; }
            var icons = w.Windows.Select(s =>
            {
                string t = s.Folder != null || string.IsNullOrEmpty(s.AppId) ? s.Target : Pwa.TargetFor(s.AppId);
                return GetIcon(new Item { Kind = Kind.App, Target = t, Label = DefaultLabel(Kind.App, t) });
            }).ToList();
            string sig = IconSource + ":" + w.Saved + ":" + string.Join(",", icons.Select(b => b == null ? "0" : b.GetHashCode().ToString()).ToArray());
            KeyValuePair<string, Bitmap> hit;
            if (!folderTiles.TryGetValue(it.Target, out hit) || hit.Key != sig)
                folderTiles[it.Target] = hit = new KeyValuePair<string, Bitmap>(sig, Workspaces.Tile(w, icons, IconSource));
            it.Icon = hit.Value;
        }
    }
}
