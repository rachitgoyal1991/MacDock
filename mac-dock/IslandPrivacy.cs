// Which app is using the microphone, camera or screen capture, shown when the island is opened (hover or tap).
// Source: CapabilityAccessManager\ConsentStore, entries with LastUsedTimeStart set and LastUsedTimeStop == 0.
// Screen capture is best effort: only apps using Windows.Graphics.Capture appear there.
// Setting (dock.txt): island-privacy-apps.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using Microsoft.Win32;

namespace MacDock
{
    sealed class CapUse
    {
        public int Kind; // 0 microphone, 1 camera, 2 screen
        public string App;
    }

    static class PrivacyScan
    {
        static readonly string[] Caps = { "microphone", "webcam", "graphicsCaptureProgrammatic", "graphicsCaptureWithoutBorder" };
        static readonly Dictionary<string, string> names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // What the ConsentStore says is in use: kind, and a packaged app's name or an exe path. Reading it costs ~15 ms of
        // CPU and the menu bar asks every 1.5 s, so it is read again only when the ConsentStore changes (ConsentWatch).
        sealed class Entry { public int Kind; public string Package, Exe; }
        static readonly object regGate = new object();
        static List<Entry> regEntries; static int regVersion, regAt;

        static List<Entry> Registered()
        {
            lock (regGate)
            {
                int v = ConsentWatch.Version;
                if (regEntries != null && v == regVersion && unchecked(Environment.TickCount - regAt) < ConsentWatch.MaxAgeMs) return regEntries;
                var list = new List<Entry>();
                for (int i = 0; i < Caps.Length; i++)
                {
                    try
                    {
                        using (RegistryKey k = Registry.CurrentUser.OpenSubKey(ConsentWatch.Path + "\\" + Caps[i]))
                        {
                            if (k == null) continue;
                            foreach (string n in k.GetSubKeyNames())
                                using (RegistryKey s = k.OpenSubKey(n))
                                {
                                    if (s == null) continue;
                                    if (n != "NonPackaged") { if (Busy(s)) list.Add(new Entry { Kind = Math.Min(i, 2), Package = n }); continue; }
                                    foreach (string m in s.GetSubKeyNames())
                                        using (RegistryKey t = s.OpenSubKey(m))
                                            if (t != null && Busy(t)) list.Add(new Entry { Kind = Math.Min(i, 2), Exe = m.Replace('#', '\\') });
                                }
                        }
                    }
                    catch (Exception ignoredEx) { DockLog.Swallowed(ignoredEx); }
                }
                regEntries = list; regVersion = v; regAt = Environment.TickCount;
                return list;
            }
        }

        public static List<CapUse> Run()
        {
            var list = new List<CapUse>();
            foreach (Entry e in Registered())
            {
                if (e.Package != null) Add(list, e.Kind, PackageName(e.Package));
                // An app that crashed can leave its entry "in use": list it only while it runs.
                else if (Running(e.Exe)) Add(list, e.Kind, ExeName(e.Exe));
            }
            Perf.Bg("privacy.audio", () => PrivacyLive.Scan((kind, pid) =>
            {
                string exe = DockForm.ProcessPath(pid);
                if (exe != null) Add(list, kind, ExeName(exe));
            }));
            return list;
        }

        static bool Busy(RegistryKey k)
        {
            object a = k.GetValue("LastUsedTimeStart"), b = k.GetValue("LastUsedTimeStop");
            return a is long && b is long && (long)a > 0 && (long)b == 0;
        }

        static void Add(List<CapUse> list, int kind, string app)
        {
            if (!list.Exists(u => u.Kind == kind && u.App == app)) list.Add(new CapUse { Kind = kind, App = app });
        }

        // GetProcessesByName reads a snapshot of every process and thread (~18 ms), so its answer is kept for 10 s or until
        // the ConsentStore changes. A kept "running" is checked against the process ids found (microseconds each), so an
        // app that crashed or was killed, leaving its entry "in use", drops out at once.
        sealed class Seen { public int At, Version; public uint[] Pids; }
        static readonly Dictionary<string, Seen> running = new Dictionary<string, Seen>(StringComparer.OrdinalIgnoreCase);
        [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr h, out uint code);
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

        static bool Alive(uint pid)
        {
            IntPtr h = OpenProcess(0x1000 /*query limited information*/, false, pid);
            if (h == IntPtr.Zero) return System.Runtime.InteropServices.Marshal.GetLastWin32Error() == 5; // access denied: it exists
            try { uint code; return GetExitCodeProcess(h, out code) && code == 259 /*still active*/; }
            finally { CloseHandle(h); }
        }

        static bool Running(string exe)
        {
            int v = ConsentWatch.Version;
            Seen was;
            lock (running) running.TryGetValue(exe, out was);
            if (was != null && was.Version == v && unchecked(Environment.TickCount - was.At) < 10000)
            {
                if (was.Pids.Length == 0) return false;
                foreach (uint pid in was.Pids) if (Alive(pid)) return true;
            }
            Process[] p = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe));
            var pids = new uint[p.Length];
            for (int i = 0; i < p.Length; i++) { pids[i] = (uint)p[i].Id; p[i].Dispose(); }
            lock (running) running[exe] = new Seen { At = Environment.TickCount, Version = v, Pids = pids };
            return pids.Length > 0;
        }

        static string ExeName(string exe)
        {
            string name;
            lock (names) if (names.TryGetValue(exe, out name)) return name;
            name = AppInfo.Description(exe); // null until read in the background
            bool pending = name == null;
            if (string.IsNullOrWhiteSpace(name)) name = Path.GetFileNameWithoutExtension(exe);
            name = Typography.Safe(name.Trim());
            if (!pending) lock (names) names[exe] = name;
            return name;
        }

        static string PackageName(string family)
        {
            lock (AppDirectory.Names)
                foreach (var kv in AppDirectory.Names)
                    if (kv.Key.StartsWith(family + "!", StringComparison.OrdinalIgnoreCase)) return Typography.Safe(kv.Value);
            int cut = family.IndexOf('_');
            string n = cut > 0 ? family.Substring(0, cut) : family;
            return Typography.Safe(n.Substring(n.LastIndexOf('.') + 1));
        }
    }

    // Tells when anything under the ConsentStore changed (an app started or stopped using the microphone, camera or screen
    // capture), so readers of it can keep what they read until then. If the key can't be watched, Version changes on every
    // read and readers read every time, as before. A read is also redone after MaxAgeMs in any case.
    static class ConsentWatch
    {
        public const string Path = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore";
        public const int MaxAgeMs = 60000;
        [System.Runtime.InteropServices.DllImport("advapi32.dll")]
        static extern int RegNotifyChangeKeyValue(Microsoft.Win32.SafeHandles.SafeRegistryHandle key, bool subtree, int filter, Microsoft.Win32.SafeHandles.SafeWaitHandle ev, bool async);

        static readonly object gate = new object();
        static RegistryKey key; static System.Threading.AutoResetEvent signal; static bool tried, watching;
        static int version = 1, fallback;

        public static int Version
        {
            get
            {
                lock (gate)
                {
                    if (!tried) { tried = true; Start(); }
                    return watching ? System.Threading.Volatile.Read(ref version) : ++fallback;
                }
            }
        }

        static void Start()
        {
            try
            {
                key = Registry.CurrentUser.OpenSubKey(Path);
                if (key == null) return;
                signal = new System.Threading.AutoResetEvent(false);
                if (!Arm()) return;
                System.Threading.ThreadPool.RegisterWaitForSingleObject(signal, (s, timedOut) =>
                {
                    // Re-armed first, then counted: a change after this point signals again, one before it is in the next read.
                    if (!Arm()) lock (gate) watching = false;
                    System.Threading.Interlocked.Increment(ref version);
                }, null, -1, false);
                watching = true;
            }
            catch (Exception ex) { DockLog.Swallowed(ex); }
        }

        // Subtree; names and values; REG_NOTIFY_THREAD_AGNOSTIC so the watch outlives the pool thread that set it.
        static bool Arm() { return RegNotifyChangeKeyValue(key.Handle, true, 0x1 | 0x4 | 0x10000000, signal.SafeWaitHandle, true) == 0; }
    }

    static partial class IslandCfg
    {
        public static bool PrivacyAppsOn { get { return SetCfg.GetBool("island-privacy-apps", true); } }
        public static bool GlanceOn { get { return SetCfg.GetBool("island-glance", true); } }
    }

    sealed partial class IslandForm
    {
        const int PrivacyMaxRows = 3;
        static int PrivacyRowH { get { return (int)(22 * Ds); } }

        int PrivacyRowsHeight(GlanceData d) { return d.Uses.Count == 0 ? 0 : Math.Min(PrivacyMaxRows, d.Uses.Count) * PrivacyRowH + 6; }

        // Coloured badge, "App" and what it is using: orange mic, green camera, purple screen (as in macOS).
        float DrawPrivacyRows(Graphics g, RectangleF pill, float top, GlanceData d, Brush white, Brush gray, int alpha)
        {
            var fmt = new StringFormat { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
            int n = Math.Min(PrivacyMaxRows, d.Uses.Count);
            for (int i = 0; i < n; i++)
            {
                CapUse u = d.Uses[i];
                float y = top + i * PrivacyRowH, cy = y + PrivacyRowH / 2f, r = 8.5f * Ds, cx = pill.Left + 28 * Ds;
                Color c = u.Kind == 0 ? Color.FromArgb(255, 159, 10) : u.Kind == 1 ? Color.FromArgb(48, 209, 88) : Color.FromArgb(175, 82, 222);
                using (var br = new SolidBrush(A(c, alpha))) g.FillEllipse(br, cx - r, cy - r, r * 2, r * 2);
                IslandSharp.Cc(g, u.Kind == 0 ? "mic.fill" : u.Kind == 1 ? "video.fill" : "project", cx, cy, 0.5f * Ds, A(IslandTheme.Ink, alpha));
                string what = u.Kind == 0 ? "Microphone" : u.Kind == 1 ? "Camera" : "Screen capture";
                if (n == PrivacyMaxRows && i == n - 1 && d.Uses.Count > n) what += "  +" + (d.Uses.Count - n) + " more";
                float tx = cx + r + 8 * Ds;
                g.DrawStringAA(u.App, Typography.FontFor(nameFont, u.App), white, new RectangleF(tx, y, pill.Right - 150 * Ds - tx, PrivacyRowH), fmt);
                g.DrawStringAA(what, nameFont, gray, new RectangleF(pill.Right - 168 * Ds, y, 150 * Ds, PrivacyRowH), new StringFormat(fmt) { Alignment = StringAlignment.Far });
            }
            return PrivacyRowsHeight(d);
        }
    }

    static partial class CcGlyphs
    {
        static void PaintIsland(Graphics g, string name, SolidBrush b, Pen p)
        {
            p.Width = 2f;
            switch (name)
            {
                default: PaintPopup(g, name, b, p); break;
                case "mic.fill":
                    using (var cap = Round(-4f, -10f, 8f, 13.5f, 4f)) g.FillPath(b, cap);
                    g.DrawArc(p, -7f, -8f, 14f, 14.5f, 0, 180);
                    g.DrawLine(p, 0, 6.5f, 0, 10f);
                    break;
                case "video.fill":
                    using (var body = Round(-10.5f, -6.5f, 14f, 13f, 3f)) g.FillPath(b, body);
                    Solid(g, b, p, 1.6f, 5f, -1.8f, 10.2f, -5.6f, 10.2f, 5.6f, 5f, 1.8f);
                    break;
                case "cpu":
                    using (var o = Round(-7f, -7f, 14f, 14f, 3f)) g.DrawPath(p, o);
                    g.FillRectangle(b, -3f, -3f, 6f, 6f);
                    for (int k = -1; k <= 1; k++)
                    {
                        float q = k * 4f;
                        g.DrawLine(p, q, -10.5f, q, -8f); g.DrawLine(p, q, 8f, q, 10.5f);
                        g.DrawLine(p, -10.5f, q, -8f, q); g.DrawLine(p, 8f, q, 10.5f, q);
                    }
                    break;
                case "memorychip":
                    using (var o = Round(-10f, -6.5f, 20f, 11f, 2f)) g.DrawPath(p, o);
                    for (int k = -1; k <= 1; k++) g.FillRectangle(b, k * 5.4f - 1.6f, -3.4f, 3.2f, 5f);
                    for (int k = -2; k <= 2; k++) g.DrawLine(p, k * 4f, 6f, k * 4f, 9f);
                    break;
                case "doc.zipper":
                case "doc.on.doc":
                    if (name == "doc.on.doc")
                    {
                        using (var back = Round(-8.5f, -10f, 12f, 15f, 2.5f)) g.DrawPath(p, back);
                        using (var front = Round(-3.5f, -5f, 12f, 15f, 2.5f)) g.FillPath(b, front);
                        break;
                    }
                    using (var page = Round(-7.5f, -10f, 15f, 20f, 3f)) g.DrawPath(p, page);
                    for (int k = 0; k < 4; k++) g.FillRectangle(b, k % 2 == 0 ? -2.2f : 0f, -9f + k * 3f, 2.2f, 2.4f);
                    g.DrawEllipse(p, -2f, 3f, 4f, 4f);
                    break;
                case "arrow.down":
                case "arrow.up":
                    if (name == "arrow.up") g.ScaleTransform(1, -1);
                    p.Width = 2.6f;
                    g.DrawLine(p, 0, -8.5f, 0, 8f);
                    g.DrawLines(p, new[] { new PointF(-6.5f, 1.8f), new PointF(0, 8.5f), new PointF(6.5f, 1.8f) });
                    break;
            }
        }
    }
}
