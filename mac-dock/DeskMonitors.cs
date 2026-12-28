// Desktop widgets on several monitors. A widget belongs to a monitor by the monitor's own identity (Windows renames
// \\.\DISPLAYn when screens come and go). While its monitor is away it waits in a free slot on the main screen without
// losing its saved place. It stays there when the monitor returns: only the person moves a widget on screen.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MacDock
{
    static partial class DeskWidgets
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DisplayDevice
        {
            public int Size;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Text;
            public int Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Key;
        }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplayDevices(string device, int n, ref DisplayDevice d, int flags);

        // widgets shown on the main screen because their monitor was away, with where (96-dpi units); never saved
        static readonly Dictionary<DeskItem, Point> away = new Dictionary<DeskItem, Point>();

        // EnumDisplayDevices asks the display driver and took up to 3.6 s on the UI thread while widgets were placed at start.
        // A monitor's identity only changes with the displays, so a worker reads them all at start and after every change;
        // the old ones serve until then.
        static readonly Dictionary<string, string> ids = new Dictionary<string, string>();
        static bool watching, readingIds;
        static int idsWanted = 1, idsRead, arrangedFor; // under the lock on ids: goes up when the displays change; the change last read; and last arranged for

        static string AskId(string device)
        {
            var d = new DisplayDevice(); d.Size = Marshal.SizeOf(typeof(DisplayDevice));
            return EnumDisplayDevices(device, 0, ref d, 1) ? d.Id : null; // 1: the interface path, steady across restarts
        }

        // Null while a worker is still reading: Arrange fills it in then.
        internal static string MonitorId(Screen s)
        {
            string id; lock (ids) return idsRead == idsWanted && ids.TryGetValue(s.DeviceName, out id) ? id : null;
        }

        // Reads every screen's identity on a worker, so the UI thread finds them ready.
        public static void ReadIdsAhead()
        {
            lock (ids)
            {
                if (!watching) { watching = true; Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (o, e) => { lock (ids) idsWanted++; ReadIdsAhead(); }; }
                if (readingIds) return; // it goes round again if the displays change meanwhile
                readingIds = true;
            }
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                while (true)
                {
                    int want; lock (ids) want = idsWanted;
                    var found = new Dictionary<string, string>();
                    try
                    {
                        foreach (Screen s in Screen.AllScreens) found[s.DeviceName] = AskId(s.DeviceName);
                        // one that was just plugged in may not answer yet; some never do
                        for (int again = 0; again < 3 && found.ContainsValue(null); again++)
                        {
                            System.Threading.Thread.Sleep(500);
                            foreach (string name in new List<string>(found.Keys)) if (found[name] == null) found[name] = AskId(name);
                        }
                    }
                    catch (Exception ex) { Program.Log(ex); }
                    lock (ids)
                    {
                        foreach (var f in found) ids[f.Key] = f.Value;
                        idsRead = want;
                        if (want == idsWanted) { readingIds = false; return; }
                    }
                }
            });
        }

        // Were identities read since the widgets were last arranged?
        static bool NewIds { get { lock (ids) return arrangedFor != idsRead; } }

        // Are the identities of the screens connected now known? If not, a worker is reading them: ask again later.
        static bool IdsReady()
        {
            lock (ids) if (idsRead == idsWanted && Array.TrueForAll(Screen.AllScreens, s => ids.ContainsKey(s.DeviceName))) return true;
            ReadIdsAhead();
            return false;
        }

        // The widget's own monitor, or null while it is not connected.
        static Screen Home(DeskItem i)
        {
            if (!string.IsNullOrEmpty(i.Monitor))
            {
                lock (ids) foreach (Screen s in Screen.AllScreens) { string id; if (ids.TryGetValue(s.DeviceName, out id) && id == i.Monitor) return s; } // never waits
                return null;
            }
            foreach (Screen s in Screen.AllScreens) if (s.DeviceName == i.Screen) return s;
            return null;
        }

        public static void Belong(DeskItem i, Screen s) { i.Screen = s.DeviceName; i.Monitor = MonitorId(s); away.Remove(i); }

        // Where it is drawn: its saved place, or its waiting slot.
        public static Point Spot(DeskItem i) { Point p; return away.TryGetValue(i, out p) ? p : new Point(i.X, i.Y); }

        // After the screens change (and at start): learn identities, and give every widget without a monitor a free slot.
        static void Arrange()
        {
            lock (ids) arrangedFor = idsRead;
            var homeless = new List<DeskItem>();
            bool learnt = false;
            foreach (DeskItem i in file.Widgets)
            {
                if (away.ContainsKey(i)) continue; // stays where it is until it is moved
                Screen s = Home(i);
                if (s == null) { homeless.Add(i); continue; }
                string id = MonitorId(s);
                if (i.Screen != s.DeviceName || (i.Monitor != id && id != null)) { i.Screen = s.DeviceName; i.Monitor = id; learnt = true; }
            }
            if (homeless.Count > 0)
            {
                Screen main = Screen.PrimaryScreen;
                var placed = new List<Rectangle>();
                foreach (DeskItem o in file.Widgets)
                    if (!homeless.Contains(o) && ScreenOf(o).DeviceName == main.DeviceName) placed.Add(new Rectangle(Spot(o), Logical(o.Size)));
                float k = Dpi.Of(main);
                int aw = (int)(main.WorkingArea.Width / k), ah = (int)(main.WorkingArea.Height / k);
                foreach (DeskItem i in homeless)
                {
                    Size z = Logical(i.Size);
                    // its own coordinates if they are free here, else the first free slot from the right
                    var want = new Rectangle(Math.Max(Gap, Math.Min(aw - Gap - z.Width, i.X)), Math.Max(Gap, Math.Min(ah - Gap - z.Height, i.Y)), z.Width, z.Height);
                    bool found = Clear(placed, want);
                    for (int x = aw - Gap - z.Width; x >= Gap && !found; x -= Step)
                        for (int y = Gap; y + z.Height <= ah - Gap && !found; y += Step)
                        {
                            var r = new Rectangle(x, y, z.Width, z.Height);
                            if (Clear(placed, r)) { want = r; found = true; }
                        }
                    placed.Add(want);
                    away[i] = want.Location;
                    Program.Log("Widget " + i.Type + " waits on the main screen at " + want.Location + " for " + i.Screen);
                }
            }
            if (learnt) Save();
        }

        static bool Clear(List<Rectangle> placed, Rectangle r)
        {
            r.Inflate(Gap / 2 - 1, Gap / 2 - 1);
            foreach (Rectangle o in placed) if (Rectangle.Inflate(o, Gap / 2, Gap / 2).IntersectsWith(r)) return false;
            return true;
        }
    }
}
