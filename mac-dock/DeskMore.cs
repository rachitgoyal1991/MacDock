// The second set of desktop widgets: World Clock, Calculator, Screen Time, Shortcuts, Activity, Photos, Stickies,
// Timer, Network and Disk, and Quick Switches. All local. (Online ones and the player: DeskNet.cs.)

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace MacDock
{
    static partial class DeskArt
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        static void Hit(List<KeyValuePair<RectangleF, Action>> hits, RectangleF r, Action a) { hits.Add(new KeyValuePair<RectangleF, Action>(r, a)); }

        static void Para(Graphics g, string text, float px, Color c, RectangleF area)
        {
            text = Typography.Safe(text);
            using (Font f = Typography.Pixel(px, FontStyle.Regular, text))
            using (var b = new SolidBrush(c))
            using (var sf = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.LineLimit })
                g.DrawStringAA(text, f, b, area, sf);
        }

        // Runs after the expanded view has closed (dialogs must not sit under it).
        static void After(Action work)
        {
            DeskExpand.Shut();
            var t = new System.Windows.Forms.Timer { Interval = 60 };
            t.Tick += (s, e) => { t.Dispose(); try { work(); } catch (Exception ex) { Program.Log("Widget: " + ex); } };
            t.Start();
        }

        static void Run(string target)
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
                catch (Exception e) { Program.Log("Widget launch " + target + ": " + e.Message); }
            });
        }

        // ---------- feed and redraw ----------

        static void FeedMore(string t, int second)
        {
            if (t == "screentime" || t == "activity") ScreenUse.Start();
            else if (t == "netdisk") { ActivityData.Sample(); if (second % 60 == 0 || drives.Length == 0) ReadDrives(); }
            else if (t == "switches" && second % 4 == 0) ReadSwitches();
            else if (DeskNet.Of(t) != null) DeskNet.Of(t).Want();
            else if (t == "pcmanager") Volumes.Want();
            else if (t == "activitymon") ActivityData.Sample();
            else if (t == "timer") TimerCheck();
        }

        static string SignatureMore(DeskItem i, string minute)
        {
            switch (i.Type)
            {
                case "calculator": return i.Data ?? "";
                case "screentime": case "activity": return minute + ScreenUse.Stamp + i.Data;
                case "shortcuts": return (i.Data ?? "") + iconVersion;
                case "photos": return PhotoSignature(i);
                case "stickies": return i.Data ?? "";
                case "timer": TimerState s = Clock(i); return s.Watch + " " + s.Running + (int)s.Value + s.Done;
                case "netdisk": return "" + ActivityData.Count + drives.Length;
                case "pcmanager": return DateTime.Now.Second / 5 + PcGlance.Status;
                case "activitymon": return "" + ActivityData.Count;
                case "quicklook": return string.Join("|", RecentFiles.Links);
                case "switches": return "" + wifi + bt + DoNotDisturb.IsOn();
                case "stocks": case "gold": case "cricket": case "funds": case "news": return SignatureNet(i);
                case "tips": return minute.Substring(0, 10) + TipShift;
                case "journal": return minute.Substring(0, 8) + string.Join("|", QuickNotes.All.ConvertAll(n => n.Id + n.Modified.Ticks).ToArray());
                case "podcasts": MediaInfo pm = MacDock.Feed.Media; MediaTimeline pt = MediaFeed.Timeline; return pm == null ? "" : pm.Title + pm.Artist + pm.Playing + (pm.Art == null ? 0 : pm.Art.GetHashCode()) + (pt == null ? 0 : (int)pt.Now);
                case "browser": return "" + iconVersion;
                case "books": return "" + iconVersion + listVersion;
                case "contacts": case "maps": case "tv": case "home": return "" + listVersion;
                case "applemusic": MediaInfo m = MacDock.Feed.Media; MediaTimeline t = MediaFeed.Timeline; return m == null ? "" : m.Title + m.Artist + m.Playing + (m.Art == null ? 0 : m.Art.GetHashCode()) + (t == null ? 0 : (int)t.Now);
                case "worldclock": return minute + string.Join(",", ClockCities.All().ToArray());
                default: return minute + i.Data;
            }
        }

        static void DrawMore(Graphics g, DeskItem i, RectangleF r, List<KeyValuePair<RectangleF, Action>> hits)
        {
            if (DrawMine(g, i, r, hits)) return;
            switch (i.Type)
            {
                case "worldclock": WorldClock(g, i, r, i.Size); break;
                case "calculator": Calculator(g, i, r, hits); break;
                case "screentime": ScreenTimeTile(g, r, i.Size); break;
                case "shortcuts": Shortcuts(g, i, r, i.Size, hits); break;
                case "activity": Activity(g, r, i.Size); break;
                case "photos": Photos(g, i, r); break;
                case "stickies": Stickies(g, i, r, hits); break;
                case "timer": TimerTile(g, i, r, i.Size, hits); break;
                case "netdisk": NetDisk(g, r, i.Size); break;
                case "pcmanager": PcTile(g, r, i.Size, hits); break;
                case "activitymon": ActivityMonTile(g, r, i.Size); break;
                case "quicklook": QuickLookTile(g, r, i.Size, hits); break;
                case "switches": Switches(g, r, i.Size, hits); break;
                case "stocks": case "gold": case "cricket": case "funds": DrawNet(g, i, r, hits); break;
                case "applemusic": AppleMusic(g, i, r, hits); break;
                case "podcasts": Podcasts(g, i, r, hits); break;
                case "news": News(g, i, r, hits); break;
                case "browser": Browser(g, i, r, hits); break;
                case "tips": Tips(g, i, r); break;
                case "journal": Journal(g, i, r, hits); break;
                case "actions": ActionsTile(g, r, i.Size, hits); break;
            }
        }

        // ---------- world clock ----------

        // The cities, their times and the face are the Island's own (ClockCities, Clock.cs).
        static readonly string[] MoreCities = { "London", "New York", "Tokyo", "Mumbai", "San Francisco", "Paris", "Dubai", "Singapore", "Beijing", "Sydney", "Berlin", "Sao Paulo" };

        static List<string> Chosen(DeskItem i) { return ClockCities.All(); }

        static bool CityTime(string name, out DateTime t, out string off)
        {
            t = DateTime.Now; off = "";
            if (MacDock.Cities.Zone(name) == null) return false;
            t = ClockCities.In(name); off = ClockCities.Offset(t);
            return true;
        }

        static void MiniFace(Graphics g, float cx, float cy, float rad, DateTime t) { ClockCities.Face(g, cx, cy, rad, t, false, 255); }

        static void WorldClock(Graphics g, DeskItem i, RectangleF r, int size)
        {
            List<string> l = Chosen(i);
            DateTime t; string off;
            if (l.Count == 0) { T(g, "No cities", 14, true, Dim, 8, r.Height / 2 - 10, r.Width - 16, 20, StringAlignment.Center); return; }
            if (size == 1)
            {
                float w = (r.Width - 16) / Math.Max(1, Math.Min(4, l.Count)); // the cities share the width
                for (int k = 0; k < Math.Min(4, l.Count); k++)
                {
                    if (!CityTime(l[k], out t, out off)) continue;
                    float cx = 8 + w * k + w / 2;
                    MiniFace(g, cx, 56, 34, t);
                    T(g, l[k], 11.5f, true, Ink, cx - w / 2, 98, w, 16, StringAlignment.Center);
                    T(g, WeatherFeed.Clock(t), 14, false, Ink, cx - w / 2, 116, w, 18, StringAlignment.Center);
                    T(g, off.Substring(off.IndexOf(' ') + 1), 10.5f, false, Dim, cx - w / 2, 136, w, 15, StringAlignment.Center);
                }
                return;
            }
            float row = size == 0 ? 36 : 50, y = size == 0 ? 11 : 20;
            for (int k = 0; k < Math.Min(size == 0 ? 4 : 6, l.Count); k++, y += row)
            {
                if (!CityTime(l[k], out t, out off)) continue;
                if (size == 0)
                {
                    T(g, l[k], 12.5f, true, Ink, 14, y, 84, 18);
                    T(g, off, 9.5f, false, Dim, 14, y + 17, 90, 13);
                    T(g, WeatherFeed.Clock(t), 15, false, Ink, 80, y + 3, 72, 24, StringAlignment.Far);
                }
                else
                {
                    MiniFace(g, 40, y + 21, 20, t);
                    T(g, l[k], 16, true, Ink, 72, y + 3, 170, 22);
                    T(g, off, 12, false, Dim, 72, y + 25, 170, 17);
                    T(g, WeatherFeed.Clock(t), 24, false, Ink, 190, y + 6, 134, 32, StringAlignment.Far);
                }
            }
        }

        // ---------- calculator ----------

        static readonly string[] Keys4 = { "C", "(", ")", "÷", "7", "8", "9", "×", "4", "5", "6", "−", "1", "2", "3", "+", "0", ".", "%", "=" };
        public static readonly List<string> Sums = new List<string>(); // this run only

        static string Answer(string e)
        {
            if (string.IsNullOrEmpty(e)) return "0";
            double plain;
            if (double.TryParse(e, NumberStyles.Float, Inv, out plain)) return e;
            string note, v = IslandCalc.Evaluate(e, out note);
            return v;
        }

        public static void CalcKey(DeskItem i, string k)
        {
            string e = i.Data ?? "";
            if (k == "C") e = "";
            else if (k == "Del") e = e.Length > 0 ? e.Substring(0, e.Length - 1) : "";
            else if (k == "=")
            {
                string v = e.Length == 0 ? null : Answer(e);
                if (v == null) return;
                if (v != e) { Sums.Insert(0, e + " = " + v); if (Sums.Count > 8) Sums.RemoveAt(8); }
                e = v.Replace(",", "");
            }
            else if (e.Length < 40) e += k;
            i.Data = e;
        }

        static void Keypad(Graphics g, DeskItem i, RectangleF a, float gap, float px, List<KeyValuePair<RectangleF, Action>> hits)
        {
            float w = (a.Width - gap * 3) / 4, h = (a.Height - gap * 4) / 5;
            for (int n = 0; n < Keys4.Length; n++)
            {
                string k = Keys4[n];
                var b = new RectangleF(a.X + (n % 4) * (w + gap), a.Y + (n / 4) * (h + gap), w, h);
                bool op = n % 4 == 3;
                Fill(g, op ? Orange : n < 3 ? Color.FromArgb(80, Ink) : Faint, b, Math.Min(w, h) / 2);
                T(g, k, px, true, op ? Color.White : Ink, b.X, b.Y, b.Width, b.Height, StringAlignment.Center);
                Hit(hits, b, () => CalcKey(i, k));
            }
        }

        static void Calculator(Graphics g, DeskItem i, RectangleF r, List<KeyValuePair<RectangleF, Action>> hits)
        {
            string e = i.Data ?? "", v = Answer(e);
            if (i.Size == 0)
            {
                T(g, e.Length == 0 ? "0" : e, 17, false, Ink, 12, 6, 140, 26, StringAlignment.Far);
                Keypad(g, i, new RectangleF(10, 34, 144, 122), 3, 11, hits);
                return;
            }
            RectangleF screen = i.Size == 1 ? new RectangleF(12, 30, 150, 104) : new RectangleF(16, 10, 312, 76);
            T(g, e.Length == 0 ? " " : e, 13, false, Dim, screen.X, screen.Y + 4, screen.Width, 20, StringAlignment.Far);
            T(g, v ?? "...", v != null && v.Length > 9 ? 22 : 34, false, Ink, screen.X, screen.Y + 28, screen.Width, 44, StringAlignment.Far);
            if (i.Size == 1) Keypad(g, i, new RectangleF(176, 10, 156, 144), 4, 12, hits);
            else Keypad(g, i, new RectangleF(16, 94, 312, 236), 8, 20, hits);
        }

        // ---------- screen time and activity ----------

        static void Bars(Graphics g, int[] bars, RectangleF a, Color c)
        {
            int max = Math.Max(60, bars.Max());
            float w = a.Width / bars.Length;
            using (var pen = new Pen(Faint)) g.DrawLine(pen, a.X, a.Bottom, a.Right, a.Bottom);
            for (int k = 0; k < bars.Length; k++)
            {
                float h = a.Height * bars[k] / max;
                if (h > 0.5f) Fill(g, c, new RectangleF(a.X + k * w + w * 0.15f, a.Bottom - Math.Max(2, h), w * 0.7f, Math.Max(2, h)), Math.Min(w * 0.3f, 3));
            }
        }

        static void AppRows(Graphics g, ScreenPeriod p, float x, float y, float width, int most, float row)
        {
            for (int k = 0; k < Math.Min(most, p.Apps.Count); k++, y += row)
            {
                ScreenApp a = p.Apps[k];
                Bitmap icon = ScreenUse.Icon(a.Key);
                float s = row - 6;
                if (icon != null) g.DrawImage(icon, x, y + 3, s, s); else Fill(g, Faint, new RectangleF(x, y + 3, s, s), 5);
                T(g, a.Name, 12.5f, false, Ink, x + s + 8, y, width - s - 70, row);
                T(g, ScreenUse.Span(a.Seconds), 12, false, Dim, x + width - 62, y, 62, row, StringAlignment.Far);
            }
        }

        const int ScreenGoal = 6 * 3600, HourGoal = 8, DoneGoal = 3;
        static void ActivityNumbers(out int screen, out int hours, out int done)
        {
            ScreenPeriod p = ScreenUse.Read(false);
            screen = p.Total; hours = p.Bars.Count(b => b >= 300);
            done = IslandNotes.All.Count(n => n.Done && n.Completed.Date == DateTime.Today);
        }

        static void Rings(Graphics g, float cx, float cy, float rad, float width, float[] part)
        {
            Color[] c = { Color.FromArgb(250, 17, 79), Color.FromArgb(146, 232, 42), Color.FromArgb(30, 234, 239) };
            for (int k = 0; k < 3; k++)
            {
                float a = rad - k * (width + 2);
                using (var pen = new Pen(Color.FromArgb(55, c[k]), width)) g.DrawEllipse(pen, cx - a, cy - a, a * 2, a * 2);
                if (part[k] > 0)
                    using (var pen = new Pen(c[k], width) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                        g.DrawArc(pen, cx - a, cy - a, a * 2, a * 2, -90, Math.Min(1, part[k]) * 359.9f);
            }
        }

        static void Activity(Graphics g, RectangleF r, int size)
        {
            int screen, hours, done;
            ActivityNumbers(out screen, out hours, out done);
            float[] part = { screen / (float)ScreenGoal, hours / (float)HourGoal, done / (float)DoneGoal };
            string[] names = { "Screen", "Active hours", "Reminders done" };
            string[] values = { ScreenUse.Span(screen) + " / 6h", hours + " / " + HourGoal, done + " / " + DoneGoal };
            Color[] c = { Color.FromArgb(250, 17, 79), Color.FromArgb(110, 200, 20), Color.FromArgb(0, 180, 200) };
            if (size == 0) { Rings(g, 82, 82, 62, 15, part); return; }
            if (size == 1) Rings(g, 82, 82, 62, 15, part); else Rings(g, 172, 112, 90, 22, part);
            for (int k = 0; k < 3; k++)
            {
                float x = size == 1 ? 172 : 24, y = size == 1 ? 18 + k * 46 : 214 + k * 40;
                T(g, names[k], 12, false, Dim, x, y, 160, 17);
                T(g, values[k], size == 1 ? 18 : 17, true, c[k], size == 1 ? x : 170, size == 1 ? y + 17 : y - 2, 154, 24, size == 1 ? StringAlignment.Near : StringAlignment.Far);
            }
        }

        // ---------- shortcuts ----------

        static readonly Dictionary<string, Bitmap> appIcons = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);
        static volatile int iconVersion;
        public static bool EditPins;

        static List<string> Pins(DeskItem i)
        {
            if (i.Data != null) return i.Data.Split('|').Where(p => p.Length > 0).ToList();
            string sys = Environment.GetFolderPath(Environment.SpecialFolder.System), win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            return new List<string> { Path.Combine(win, "explorer.exe"), Path.Combine(sys, "notepad.exe"), Path.Combine(sys, "calc.exe"), Path.Combine(sys, "Taskmgr.exe") };
        }

        static Bitmap AppIcon(string path)
        {
            lock (appIcons)
            {
                Bitmap b;
                if (appIcons.TryGetValue(path, out b)) return b;
                appIcons[path] = null;
            }
            var t = new Thread(() =>
            {
                try
                {
                    Bitmap b = ShellIcons.Load(path, 128) ?? DockForm.LoadShellIcon(path, 0, 0);
                    lock (appIcons) appIcons[path] = b;
                    iconVersion++;
                }
                catch (Exception e) { Program.Log("Widget icon: " + e.Message); }
            }) { IsBackground = true };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            return null;
        }

        public static void AddPin(DeskItem i)
        {
            After(() =>
            {
                using (var d = new MacOpenDialog { Title = "Pin an app or file", Filter = "Apps and shortcuts|*.exe;*.lnk;*.url|All files|*.*", DereferenceLinks = false })
                {
                    if (d.ShowDialog() != DialogResult.OK) return;
                    List<string> l = Pins(i); l.Add(d.FileName); i.Data = string.Join("|", l); DeskWidgets.Save();
                }
            });
        }

        static void Shortcuts(Graphics g, DeskItem i, RectangleF r, int size, List<KeyValuePair<RectangleF, Action>> hits)
        {
            List<string> l = Pins(i);
            int cols = size == 0 ? 2 : 4, rows = size == 2 ? 4 : 2;
            float cw = (r.Width - 16) / cols, ch = (r.Height - 16) / rows;
            if (l.Count == 0) T(g, "Click to pin apps", 13, false, Dim, 8, r.Height / 2 - 10, r.Width - 16, 20, StringAlignment.Center);
            for (int k = 0; k < Math.Min(l.Count, cols * rows); k++)
            {
                string path = l[k];
                float lower = l.Count <= cols && size > 0 ? (r.Height - 16 - ch) / 2 : 0; // one row only
                var cell = new RectangleF(8 + (k % cols) * cw, 8 + lower + (k / cols) * ch, cw, ch);
                float s = size == 0 ? 50 : 44;
                float y = cell.Y + (size == 0 ? (ch - s) / 2 : 6);
                Bitmap icon = AppIcon(path);
                if (icon != null) g.DrawImage(icon, cell.X + (cw - s) / 2, y, s, s); else Fill(g, Faint, new RectangleF(cell.X + (cw - s) / 2, y, s, s), 12);
                if (size > 0) T(g, Path.GetFileNameWithoutExtension(path), 11, false, Ink, cell.X + 2, y + s + 3, cw - 4, 16, StringAlignment.Center);
                Hit(hits, RectangleF.Inflate(new RectangleF(cell.X + (cw - s) / 2, y, s, s), 4, 4), () => Run(path));
            }
        }

        // ---------- photos ----------

        sealed class Album { public string Folder; public string[] Files = new string[0]; public Bitmap Shown; public string ShownPath, Wanted; public bool Busy; public DateTime Listed; public int Step; public int Version; }
        static readonly Dictionary<string, Album> albums = new Dictionary<string, Album>();

        static string PhotoFolder(DeskItem i) { return string.IsNullOrEmpty(i.Data) ? Environment.GetFolderPath(Environment.SpecialFolder.MyPictures) : i.Data; }

        static Album AlbumOf(DeskItem i)
        {
            string folder = PhotoFolder(i);
            Album a;
            if (!albums.TryGetValue(folder, out a)) albums[folder] = a = new Album { Folder = folder };
            lock (a)
            {
                if (a.Busy) return a;
                bool list = (DateTime.UtcNow - a.Listed).TotalMinutes > 5;
                string want = a.Files.Length == 0 ? null : a.Files[(int)(((DateTime.Now.Ticks / TimeSpan.TicksPerSecond / 15 + a.Step) % a.Files.Length + a.Files.Length) % a.Files.Length)];
                if (!list && (want == null || want == a.ShownPath)) return a;
                a.Busy = true;
                var t = new Thread(() =>
                {
                    try
                    {
                        if (list)
                        {
                            a.Listed = DateTime.UtcNow;
                            var found = new List<string>(); var folders = new Queue<string>(); folders.Enqueue(a.Folder);
                            for (int n = 0; folders.Count > 0 && n < 40 && found.Count < 500; n++)
                            {
                                string dir = folders.Dequeue();
                                try
                                {
                                    found.AddRange(Directory.EnumerateFiles(dir).Where(f => Path.GetFileName(f).IndexOf("screenshot", StringComparison.OrdinalIgnoreCase) < 0 && new[] { ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".heic", ".webp" }.Contains(Path.GetExtension(f).ToLowerInvariant())).Take(500 - found.Count));
                                    // screenshots can show private things: never in a slideshow unless that folder itself is chosen
                                    foreach (string sub in Directory.EnumerateDirectories(dir)) if (Path.GetFileName(sub).IndexOf("screenshot", StringComparison.OrdinalIgnoreCase) < 0) folders.Enqueue(sub);
                                }
                                catch (Exception e) { Program.Log("Widget photos: " + e.Message); }
                            }
                            a.Files = found.ToArray(); a.Version++;
                        }
                        else
                        {
                            Bitmap b = ShellIcons.LoadThumb(want, 1024);
                            // the old picture is left to the collector: it may be on screen right now
                            if (b != null) a.Shown = b;
                            a.ShownPath = want; a.Version++;
                        }
                    }
                    catch (Exception e) { Program.Log("Widget photos: " + e.Message); a.ShownPath = want; }
                    finally { a.Busy = false; }
                }) { IsBackground = true };
                t.SetApartmentState(ApartmentState.STA);
                t.Start();
            }
            return a;
        }

        static string PhotoSignature(DeskItem i) { Album a = AlbumOf(i); return a.Folder + a.Version; }

        static void Picture(Graphics g, Bitmap b, RectangleF to, float radius, bool fill)
        {
            float k = fill ? Math.Max(to.Width / b.Width, to.Height / b.Height) : Math.Min(to.Width / b.Width, to.Height / b.Height);
            float w = b.Width * k, h = b.Height * k, x = to.X + (to.Width - w) / 2, y = to.Y + (to.Height - h) / 2;
            RectangleF shown = fill ? to : new RectangleF(x, y, w, h);
            using (GraphicsPath p = Layered.RoundedRect(shown, radius))
            using (var brush = new TextureBrush(b, WrapMode.TileFlipXY, new RectangleF(0, 0, b.Width, b.Height)))
            {
                brush.TranslateTransform(x, y); brush.ScaleTransform(k, k);
                g.FillPath(brush, p);
            }
        }

        static void Photos(Graphics g, DeskItem i, RectangleF r)
        {
            Album a = AlbumOf(i);
            if (a.Shown != null) { Picture(g, a.Shown, r, Radius, true); return; }
            MenuGlyphs.Draw(g, "photo", r.Width / 2, r.Height / 2 - 16, 2.4f, Dim);
            T(g, a.Listed != DateTime.MinValue && !a.Busy && a.Files.Length == 0 ? "No pictures" : "Loading...", 13, false, Dim, 8, r.Height / 2 + 16, r.Width - 16, 20, StringAlignment.Center);
        }

        // ---------- stickies ----------

        // The first five keep their places: notes saved earlier name their paper by number.
        public static readonly Color[] Papers = { Color.FromArgb(255, 232, 110), Color.FromArgb(255, 184, 208), Color.FromArgb(180, 236, 160), Color.FromArgb(172, 214, 255), Color.FromArgb(218, 196, 255),
            Color.FromArgb(255, 196, 120), Color.FromArgb(255, 154, 142), Color.FromArgb(155, 232, 220), Color.FromArgb(232, 212, 176), Color.FromArgb(250, 250, 248), Color.FromArgb(206, 208, 214), Color.FromArgb(64, 66, 74) };

        // Data is "paper|text", the paper a number or "#RRGGBB", and the text's formatting after U+0002 (StickyText.cs).
        public static void StickyRead(DeskItem i, out string paper, out string text, out string format)
        {
            string d = i.Data ?? "";
            int bar = d.IndexOf('|');
            bool ok = bar > 0 && bar <= 7;
            paper = ok ? d.Substring(0, bar) : "0";
            text = ok ? d.Substring(bar + 1) : "";
            int mark = text.IndexOf('\u0002');
            format = mark < 0 ? "" : text.Substring(mark + 1);
            if (mark >= 0) text = text.Substring(0, mark);
        }

        public static void StickyStore(DeskItem i, string paper, string text, string format, bool save)
        {
            i.Data = paper + "|" + text + (format.Length > 0 ? "\u0002" + format : "");
            if (save) DeskWidgets.Save();
        }

        public static Color PaperColor(string paper)
        {
            int n;
            if (paper.Length == 7 && paper[0] == '#' && int.TryParse(paper.Substring(1), NumberStyles.HexNumber, Inv, out n)) return Color.FromArgb(unchecked((int)0xFF000000) | n);
            return Papers[int.TryParse(paper, out n) && n >= 0 && n < Papers.Length ? n : 0];
        }

        static void Stickies(Graphics g, DeskItem i, RectangleF r, List<KeyValuePair<RectangleF, Action>> hits)
        {
            string paper, text, format;
            StickyRead(i, out paper, out text, out format);
            Color sheet = PaperColor(paper), ink = StickyEditor.InkFor(sheet);
            Fill(g, sheet, r, Radius);
            float px = i.Size == 0 ? 14 : 16;
            var area = new RectangleF(r.Left + 16, r.Top + 16, r.Width - 30, r.Height - 28);
            RichText doc = RichText.Load(text, format);
            if (text.Length == 0 && doc.Paras[0] == 0) Para(g, "Click to write", px, Color.FromArgb(120, ink), area);
            else new RichLayout(doc, px, area.Width).Draw(g, area.Location, new RectangleF(r.Left, r.Top + 10, r.Width, r.Height - 18), ink, 0, 0, -1);
            if (!DeskExpand.Enabled) Hit(hits, r, () => After(() =>
            {
                string t = RenameBox.Show(text, "Sticky note");
                if (t == null) return;
                doc.SetPlain(t.Replace("\r", ""));
                StickyStore(i, paper, doc.Text, doc.Format(), true);
            }));
        }

        // ---------- timer and stopwatch ----------

        public sealed class TimerState
        {
            public bool Watch, Running, Done;
            public double Held;                     // seconds elapsed while paused
            double length = 300;
            public double Length { get { return length; } set { length = value; TimerStore.Changed(); } }
            public DateTime Since;
            public readonly List<double> Laps = new List<double>();
            public double Elapsed { get { return Held + (Running ? (DateTime.UtcNow - Since).TotalSeconds : 0); } }
            public double Value { get { return Watch ? Elapsed : Math.Max(0, Math.Ceiling(Length - Elapsed)); } }
            public bool Active { get { return Running || Held > 0 && !Done; } } // started and not finished or reset
            public bool Finished; // ran out and not yet announced by the island
            public void Toggle()
            {
                TimerStore.Changed();
                if (Running) { Held = Elapsed; Running = false; return; }
                if (!Watch && Held >= Length) Held = 0;
                Done = false; Since = DateTime.UtcNow; Running = true;
                ShowWatch = Watch;
            }
            public void Reset() { Running = Done = false; Held = 0; Laps.Clear(); TimerStore.Changed(); }
            public void Lap()
            {
                if (!Running) return;
                Laps.Add(Elapsed);
                if (Laps.Count > 99) Laps.RemoveAt(0);
                TimerStore.Changed();
            }
        }
        // One timer and one stopwatch, shared by the desktop widgets and the Island so both show the same activity.
        public static readonly TimerState SharedTimer = new TimerState(), SharedWatch = new TimerState { Watch = true };
        public static bool ShowWatch; // which of the two the widgets show: the last one started or picked
        public static TimerState Clock(DeskItem i) { return ShowWatch ? SharedWatch : SharedTimer; }
        public static bool AnyRunning(DeskItem i) { return Clock(i).Running; }

        public static void TimerCheck()
        {
            TimerState s = SharedTimer;
            if (s.Running && s.Elapsed >= s.Length) { s.Running = false; s.Held = s.Length; s.Done = s.Finished = true; TimerStore.Changed(); AlertSounds.Timer(); }
        }

        public static string Mmss(double v, bool tenths)
        {
            var t = TimeSpan.FromSeconds(v);
            string s = t.TotalHours >= 1 ? (int)t.TotalHours + ":" + t.Minutes.ToString("00") + ":" + t.Seconds.ToString("00") : t.Minutes.ToString("00") + ":" + t.Seconds.ToString("00");
            return tenths ? s + "." + t.Milliseconds / 100 : s;
        }

        static void TimerTile(Graphics g, DeskItem i, RectangleF r, int size, List<KeyValuePair<RectangleF, Action>> hits)
        {
            TimerState s = Clock(i);
            if (size == 2)
            {
                float part = s.Watch ? (float)(s.Elapsed % 60 / 60) : (float)(1 - s.Elapsed / s.Length);
                Ring(g, r.Width / 2, 150, 104, (int)(Math.Max(0, part) * 100), Orange, "");
                CcGlyphs.Draw(g, "timer", r.Width / 2, 98, 1.3f, Orange);
            }
            float mid = size == 2 ? 150 : 74;
            T(g, s.Watch ? "Stopwatch" : s.Done ? "Time is up" : "Timer", 12.5f, true, Orange, 8, mid - 46, r.Width - 16, 18, StringAlignment.Center);
            T(g, Mmss(s.Value, false), size == 0 ? 38 : 46, false, Ink, 0, mid - 26, r.Width, 54, StringAlignment.Center);
            float y = r.Height - 44, w = size == 0 ? 66 : 96, x = r.Width / 2 - w - 5;
            Pill(g, hits, new RectangleF(x, y, w, 30), s.Running ? "Pause" : "Start", s.Running, s.Toggle);
            Pill(g, hits, new RectangleF(x + w + 10, y, w, 30), "Reset", false, s.Reset);
        }

        // ---------- network and disk ----------

        sealed class Drive { public string Name; public long Total, Free; }
        static volatile Drive[] drives = new Drive[0];
        static int readingDrives;

        static void ReadDrives()
        {
            if (Interlocked.Exchange(ref readingDrives, 1) == 1) return;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try { drives = DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady && d.TotalSize > (1L << 30)).Select(d => new Drive { Name = d.Name.TrimEnd('\\'), Total = d.TotalSize, Free = d.AvailableFreeSpace }).ToArray(); }
                catch (Exception e) { Program.Log("Widget drives: " + e.Message); }
                finally { readingDrives = 0; }
            });
        }

        static void Graph(Graphics g, float[] a, float[] b, RectangleF r, Color ca, Color cb)
        {
            float max = Math.Max(10240, Math.Max(a.Max(), b.Max()));
            using (var pen = new Pen(Faint)) g.DrawLine(pen, r.X, r.Bottom, r.Right, r.Bottom);
            foreach (var s in new[] { new KeyValuePair<float[], Color>(a, ca), new KeyValuePair<float[], Color>(b, cb) })
            {
                var pts = new PointF[s.Key.Length];
                for (int k = 0; k < pts.Length; k++) pts[k] = new PointF(r.X + r.Width * k / (pts.Length - 1), r.Bottom - r.Height * Math.Min(1, s.Key[k] / max));
                using (var pen = new Pen(s.Value, 1.8f) { LineJoin = LineJoin.Round }) g.DrawLines(pen, pts);
            }
        }

        static string Rate(float v) { return SystemInfo.Speed((long)v); }
        static string Gb(long b) { return (b / 1073741824.0).ToString("0") + " GB"; }

        static void DriveRows(Graphics g, float x, float y, float w, int most)
        {
            Drive[] l = drives;
            for (int k = 0; k < Math.Min(most, l.Length); k++, y += 34)
            {
                T(g, l[k].Name, 12.5f, true, Ink, x, y, 40, 16);
                T(g, w < 180 ? Gb(l[k].Free) + " free" : Gb(l[k].Free) + " free of " + Gb(l[k].Total), 11, false, Dim, x + 30, y, w - 30, 16, StringAlignment.Far);
                Fill(g, Faint, new RectangleF(x, y + 20, w, 6), 3);
                float used = l[k].Total > 0 ? 1 - (float)l[k].Free / l[k].Total : 0;
                Fill(g, used > 0.9f ? Red : Blue, new RectangleF(x, y + 20, Math.Max(6, w * used), 6), 3);
            }
        }

        static void NetDisk(Graphics g, RectangleF r, int size)
        {
            int n = ActivityData.Points - 1;
            float w = size == 0 ? r.Width - 32 : size == 1 ? 148 : 312;
            T(g, "↓ " + Rate(ActivityData.Down[n]), 13, true, Blue, 16, 12, 150, 18);
            T(g, "↑ " + Rate(ActivityData.Up[n]), 13, true, Green, 16, 30, 150, 18);
            Graph(g, ActivityData.Down, ActivityData.Up, new RectangleF(16, 52, w, size == 0 ? 56 : size == 1 ? 96 : 76), Blue, Green);
            if (size == 0) { DriveRows(g, 16, 118, r.Width - 32, 1); return; }
            if (size == 1) { DriveRows(g, 182, 16, 146, 4); return; }
            T(g, "Disk read " + Rate(ActivityData.Read[n]), 12, true, Orange, 16, 134, 160, 18);
            T(g, "write " + Rate(ActivityData.Write[n]), 12, true, Purple, 176, 134, 152, 18, StringAlignment.Far);
            Graph(g, ActivityData.Read, ActivityData.Write, new RectangleF(16, 156, w, 62), Orange, Purple);
            DriveRows(g, 16, 232, 312, 3);
        }

        // ---------- quick switches ----------

        static bool? wifi, bt;
        static int readingSwitches;

        static void ReadSwitches()
        {
            if (Interlocked.Exchange(ref readingSwitches, 1) == 1) return;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try { wifi = DeviceFeed.RadioOn("WiFi"); bt = DeviceFeed.RadioOn("Bluetooth"); }
                catch (Exception e) { Program.Log("Widget switches: " + e.Message); }
                finally { readingSwitches = 0; }
            });
        }

        static void Radio(string kind, bool? now)
        {
            if (now == null) return;
            bool want = !now.Value;
            if (kind == "WiFi") wifi = want; else bt = want;
            ThreadPool.QueueUserWorkItem(_ => { if (!DeviceFeed.SetRadio(kind, want)) Program.Log("Widget switches: could not switch " + kind); ReadSwitches(); });
        }

        static void Switches(Graphics g, RectangleF r, int size, List<KeyValuePair<RectangleF, Action>> hits)
        {
            bool focus = DoNotDisturb.IsOn();
            string[] names = { "Wi-Fi", "Bluetooth", "Focus" }, glyphs = { "wifi", "bluetooth.tile", "moon" };
            bool?[] state = { wifi, bt, focus };
            Action[] act = { () => Radio("WiFi", wifi), () => Radio("Bluetooth", bt), () => { CcFocus.Set(null, null); DoNotDisturb.Set(!focus); } };
            for (int k = 0; k < 3; k++)
            {
                bool on = state[k] == true;
                Color lit = k == 2 ? Color.FromArgb(94, 92, 230) : Blue;
                float cx, cy;
                if (size == 1) { cx = 62 + k * 110; cy = 62; }
                else { cx = 36; cy = size == 0 ? 32 + k * 50 : 64 + k * 106; }
                float rad = size == 0 ? 20 : size == 1 ? 30 : 32;
                if (size == 2) { Fill(g, Faint, new RectangleF(16, cy - 44, r.Width - 32, 90), 20); cx = 62; }
                Dot(g, on ? lit : Color.FromArgb(50, Ink), cx, cy, rad);
                CcGlyphs.Draw(g, glyphs[k], cx, cy, rad / 17, on ? Color.White : Ink);
                string word = state[k] == null ? "Unavailable" : on ? "On" : "Off";
                if (size == 1) { T(g, names[k], 13, true, Ink, cx - 52, 104, 104, 18, StringAlignment.Center); T(g, word, 11.5f, false, Dim, cx - 52, 124, 104, 16, StringAlignment.Center); }
                else
                {
                    float x = cx + rad + 12;
                    T(g, names[k], size == 0 ? 13 : 17, true, Ink, x, cy - (size == 0 ? 17 : 23), 200, size == 0 ? 18 : 24);
                    T(g, word, size == 0 ? 11 : 13, false, Dim, x, cy + (size == 0 ? 1 : 3), 200, size == 0 ? 15 : 19);
                }
                Hit(hits, new RectangleF(cx - rad - 4, cy - rad - 4, rad * 2 + 8, rad * 2 + 8), act[k]);
            }
        }
    }
}
