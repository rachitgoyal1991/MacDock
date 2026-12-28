// A folder in the Dock as a grid (its "Grid" view): everything in it, in a panel that scrolls. A folder in it opens in
// the same panel, with a button back. Opened by a click it also takes the keyboard (FolderGridKeys.cs). Only the rows in view are drawn; their icons and thumbnails are loaded on
// a background thread as they come near, and let go again far from view, so a folder with thousands of files opens at once.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace MacDock
{
    // What a click or a hover on a folder in the Dock opens: the fan or list (DownloadsFan), or the grid.
    abstract class FolderPopup : Form
    {
        public bool Pinned; // opened by a click: stays until the folder is clicked again or something in it is opened
        public abstract double Presence { get; } // 0..1 how far open it is (drives the dock tile's fade and scale)
        public abstract void Reveal();

        protected override CreateParams CreateParams
        {
            get { CreateParams cp = base.CreateParams; cp.ExStyle |= 0x80000 | 0x80 | 0x08000000; return cp; } // layered, tool, no-activate
        }
        protected override bool ShowWithoutActivation { get { return true; } }

        public static FolderPopup For(string folder, Point anchorTopCenter, Func<Point, bool> keepOpen, Action closed)
        {
            if (DownloadsFan.GetStyle() == "grid") return new FolderGrid(folder, anchorTopCenter, keepOpen, closed);
            return new DownloadsFan(folder, anchorTopCenter, keepOpen, closed);
        }

        // Reads a folder early, so its popup usually has everything ready the moment it opens.
        public static void Prefetch(string folder, float scale)
        {
            if (DownloadsFan.GetStyle() == "grid") FolderGrid.Prefetch(folder, scale); else DownloadsFan.Prefetch(folder, scale);
        }
    }

    sealed partial class FolderGrid : FolderPopup
    {
        internal sealed class Entry
        {
            public string Path, Name; public bool IsDir, Cloud; public long Time;
            public volatile Bitmap Icon, Thumb; public volatile bool Tried; // at the icon size, ready to draw
            public Bitmap Label; // UI thread only
            public Bitmap Picture { get { return Thumb ?? Icon; } }
            public bool WantsThumb { get { return !Tried && !IsDir && !Cloud && DownloadsFan.IsImage(Path); } }
        }

        // One folder on the way down from the one in the Dock.
        sealed class Page
        {
            public string Folder, Title;
            public List<Entry> Items;            // null until it has been read
            public volatile List<Entry> Arrived; // read in the background, taken over on the UI thread
            public volatile bool Failed;
            public float Scroll;
            public int Cols = 3, View;           // View: height of the rows in view
            public DateTime Since = DateTime.UtcNow;
            public long Stamp;                   // when the folder last changed, as of the last reading; 0 before that
            public volatile bool Busy;
        }

        // ---------- reading (background threads) ----------

        const int IconUnits = 60, Keep = 40, MostCols = 7; // Keep: items whose pictures stay in memory while the folder is closed
        sealed class Listing { public List<Entry> List; public DateTime Stamp; public int Used; public bool Pictures; }
        static readonly Dictionary<string, Listing> cache = new Dictionary<string, Listing>(StringComparer.OrdinalIgnoreCase); // by icon size, order and folder
        static readonly HashSet<string> inflight = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        static readonly ConcurrentDictionary<string, Bitmap> types = new ConcurrentDictionary<string, Bitmap>(); // icons shared by every file of a type
        static readonly HashSet<string> ownIcon = new HashSet<string> { ".exe", ".lnk", ".url", ".ico", ".cur", ".ani", ".scr", ".website", ".appref-ms", ".library-ms" };

        static string Key(string folder, int px, string sort) { return px + "|" + sort + "|" + folder.TrimEnd('\\'); }

        // The folder's items in the order asked for. Items that are still the same are the same objects as before, with their pictures.
        // Null when the folder can't be read.
        internal static List<Entry> Read(string folder, List<Entry> before, string sort = FolderSort.Date)
        {
            var known = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
            if (before != null) foreach (Entry e in before) known[e.Path] = e;
            var list = new List<Entry>();
            try
            {
                AppInfo.Probe(folder);
                string at = folder.EndsWith(":") ? folder + "\\" : folder;
                foreach (FileSystemInfo f in new DirectoryInfo(at).EnumerateFileSystemInfos())
                {
                    FileAttributes a = f.Attributes;
                    if ((a & FileAttributes.Hidden) != 0) continue;
                    string x = f.Extension.ToLowerInvariant();
                    if (x == ".crdownload" || x == ".tmp" || x == ".part" || x == ".partial") continue;
                    long time = Math.Max(f.CreationTimeUtc.Ticks, f.LastWriteTimeUtc.Ticks);
                    bool cloud = ((int)a & 0x441000) != 0; // offline or fetched on access
                    Entry e;
                    if (!known.TryGetValue(f.FullName, out e) || e.Time != time || e.Cloud != cloud)
                        e = new Entry { Path = f.FullName, Name = f.Name, IsDir = f is DirectoryInfo, Time = time, Cloud = cloud };
                    list.Add(e);
                }
                list.Sort((p, q) => FolderSort.Compare(p, q, sort));
            }
            catch (Exception ex) { DockLog.Swallowed(ex); return null; }
            return before != null && list.SequenceEqual(before) ? before : list;
        }

        static List<Entry> Cached(string folder, int px, string sort)
        {
            lock (cache) { Listing l; if (!cache.TryGetValue(Key(folder, px, sort), out l)) return null; l.Used = Environment.TickCount; return l.List; }
        }

        static void Store(string folder, int px, string sort, List<Entry> list, DateTime stamp)
        {
            lock (cache)
            {
                Listing l;
                if (!cache.TryGetValue(Key(folder, px, sort), out l)) cache[Key(folder, px, sort)] = l = new Listing();
                if (l.List != list) l.Pictures = false;
                l.List = list; l.Stamp = stamp; l.Used = Environment.TickCount;
                while (cache.Count > 12) cache.Remove(cache.OrderByDescending(p => unchecked(Environment.TickCount - p.Value.Used)).First().Key);
            }
        }

        static DateTime StampOf(string folder) { try { return Directory.GetLastWriteTimeUtc(folder); } catch (Exception ex) { DockLog.Swallowed(ex); return DateTime.MinValue; } }

        // The list and the first rows' pictures. Called every few seconds for every folder in the Dock: does nothing while it is unchanged.
        public static new void Prefetch(string folder, float scale)
        {
            int px = Dpi.S(IconUnits, scale);
            string sort = FolderSort.Of(folder), key = Key(folder, px, sort);
            lock (inflight) if (!inflight.Add(key)) return;
            var t = new Thread(() =>
            {
                try
                {
                    AppInfo.Probe(folder);
                    DateTime stamp = StampOf(folder);
                    Listing l; lock (cache) cache.TryGetValue(key, out l);
                    if (l != null && l.Stamp == stamp && l.Pictures && l.List.Take(Keep).All(e => e.Icon != null && !e.WantsThumb)) return; // another order may have let them go
                    List<Entry> list = Read(folder, l == null ? null : l.List, sort);
                    if (list == null) return;
                    Store(folder, px, sort, list, stamp);
                    foreach (Entry e in list.Take(Keep)) if (e.Icon == null) Fill(e, px);
                    foreach (Entry e in list.Take(Keep)) if (e.WantsThumb) Fill(e, px);
                    lock (cache) if (cache.TryGetValue(key, out l) && l.List == list) l.Pictures = true;
                }
                catch (Exception ex) { DockLog.Swallowed(ex); }
                finally { lock (inflight) inflight.Remove(key); }
            }) { IsBackground = true, Priority = ThreadPriority.BelowNormal };
            t.SetApartmentState(ApartmentState.STA); // shell icon and thumbnail handlers need it
            t.Start();
        }

        // The next picture an item lacks: its icon first, then its thumbnail.
        static void Fill(Entry e, int px)
        {
            if (e.Icon == null) { e.Icon = IconOf(e, px); return; }
            e.Tried = true;
            try { using (Bitmap b = DownloadsFan.MakeThumb(e.Path, px)) if (b != null) e.Thumb = Framed(b, px); }
            catch (Exception ex) { DockLog.Swallowed(ex); }
        }

        // An online-only item gets its type's icon: reading its own would download it and hold up every other icon.
        internal static Bitmap IconOf(Entry e, int px)
        {
            string x = System.IO.Path.GetExtension(e.Path).ToLowerInvariant(), type = null;
            bool plain = true;
            if (e.IsDir && !e.Cloud) { try { plain = (File.GetAttributes(e.Path) & (FileAttributes.ReadOnly | FileAttributes.System)) == 0; } catch (Exception ex) { DockLog.Swallowed(ex); } } // those may have an icon of their own
            if (e.Cloud || (e.IsDir ? plain : !ownIcon.Contains(x))) type = px + "|" + (e.Cloud ? "online|" : "") + (e.IsDir ? "folder" : x);
            Bitmap b;
            if (type != null && types.TryGetValue(type, out b)) return b;
            b = null;
            try
            {
                Bitmap src = e.Cloud ? DownloadsFan.TypeIcon(e.Path, e.Name, e.IsDir) : DownloadsFan.IconFor(e.Path, e.Name, e.IsDir);
                b = new Bitmap(px, px, PixelFormat.Format32bppPArgb);
                using (Graphics g = Graphics.FromImage(b)) using (var ia = new ImageAttributes())
                {
                    ia.SetWrapMode(WrapMode.TileFlipXY); g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.Half;
                    g.DrawImage(src, new Rectangle(0, 0, px, px), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel, ia);
                }
            }
            catch (Exception ex) { DockLog.Swallowed(ex); if (b == null) b = new Bitmap(px, px, PixelFormat.Format32bppPArgb); }
            IconGlass.Of(b); // the chosen icon look is made here, not while drawing
            if (type != null) types[type] = b;
            return b;
        }

        // A picture with rounded corners and a hairline, centred in the icon's square.
        static Bitmap Framed(Bitmap src, int px)
        {
            var b = new Bitmap(px, px, PixelFormat.Format32bppPArgb);
            float us = px / (float)IconUnits;
            int x = (px - src.Width) / 2, y = (px - src.Height) / 2;
            using (Graphics g = Graphics.FromImage(b))
            using (GraphicsPath p = Layered.RoundedRect(new RectangleF(x + us / 2, y + us / 2, src.Width - us, src.Height - us), Math.Max(3f * us, 0.1f * Math.Max(src.Width, src.Height))))
            using (var fill = new TextureBrush(src))
            using (var pen = new Pen(Color.FromArgb(85, 255, 255, 255), us))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                fill.WrapMode = WrapMode.Clamp; fill.TranslateTransform(x, y);
                g.FillPath(fill, p); g.DrawPath(pen, p);
            }
            return b;
        }

        // ---------- the open panel's loader ----------

        volatile Entry[] wanted = new Entry[0]; // in view first
        volatile bool quit, fresh;              // fresh: a picture arrived
        readonly AutoResetEvent wake = new AutoResetEvent(false);

        void LoadLoop()
        {
            while (!quit)
            {
                Entry[] w = wanted;
                Entry e = w.FirstOrDefault(x => x.Icon == null) ?? w.FirstOrDefault(x => x.WantsThumb);
                if (e == null) { wake.WaitOne(); continue; }
                Fill(e, icon);
                fresh = true;
            }
        }

        // Pictures for the rows in view and the next ones; far away ones are let go.
        int wantFirst = -1, wantLast; List<Entry> wantOf;
        void Want(List<Entry> list, int first, int last)
        {
            if (first == wantFirst && last == wantLast && list == wantOf) return;
            wantFirst = first; wantLast = last; wantOf = list;
            Trim(list, first - 150, last + 150);
            var w = new List<Entry>();
            for (int i = first; i < Math.Min(list.Count, last + 2 * MostCols); i++) w.Add(list[i]);
            for (int i = Math.Max(0, first - MostCols); i < first; i++) w.Add(list[i]);
            wanted = w.ToArray(); wake.Set();
        }

        static void Trim(List<Entry> list, int from, int to)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (i >= from && i < to) continue;
                Entry e = list[i];
                e.Thumb = null; e.Icon = null; e.Tried = false;
                if (e.Label != null) { e.Label.Dispose(); e.Label = null; }
            }
        }

        // ---------- layout ----------

        // Columns, and the height of the rows in view, for n items. A taller folder shows part of the next row, so it is seen to scroll.
        internal static void Fit(int n, int roomW, int roomH, int cellW, int cellH, out int cols, out int view)
        {
            cols = Math.Max(1, Math.Min(n <= 3 ? 3 : n <= 5 ? n : n <= 15 ? 5 : MostCols, roomW / cellW));
            int full = Math.Max(1, (n + cols - 1) / cols) * cellH;
            view = Math.Min(full, Math.Max(cellH, Math.Min(roomH, cellH * 44 / 10)));
        }

        readonly float us;
        readonly int icon, cellW, cellH, pad, head, foot, gap, anchorX;
        readonly Point home; // it slides up to here
        readonly Font caption, heading;
        readonly Func<Point, bool> keepOpen;
        readonly Action closed;
        readonly List<Page> path = new List<Page>();
        Page page, leaving; int dir;                 // leaving: the page sliding out, dir 1 = deeper
        Spring open, slide, panelX, panelW, panelH;  // slide: 1 -> 0
        double bar;                                  // the scroll bar's opacity
        DateTime barUsed = DateTime.MinValue;
        readonly SmoothScroll scroll;
        readonly VsyncDriver vsync;
        readonly FrameClock clock = new FrameClock();
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 20 };
        Surface surface; Bitmap card;
        bool closing, closeDone, menuOpen, dragging, wasDown = true;
        DateTime leftSince = DateTime.MaxValue;

        const int OnNothing = -1, OnBack = -2, OnOpen = -3, OnBar = -4;
        int hover = OnNothing, press = OnNothing; Point pressAt; float barGrab;

        int S(int v) { return Dpi.S(v, us); }

        public FolderGrid(string folder, Point anchorTopCenter, Func<Point, bool> keepOpen, Action closed, float scale = 0)
        {
            this.keepOpen = keepOpen; this.closed = closed;
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual;
            Rectangle area = Screen.FromPoint(anchorTopCenter).WorkingArea;
            us = scale > 0 ? scale : DownloadsFan.ScaleFor(Dpi.Of(new Rectangle(anchorTopCenter, new Size(1, 1))), area, anchorTopCenter.Y);
            icon = S(IconUnits); cellW = S(104); cellH = S(112); pad = S(14); head = S(44); foot = S(10); gap = S(6);
            caption = Typography.Text(Dpi.Points(9f, us)); heading = Typography.Text(Dpi.Points(10.5f, us), Weight.Semibold);
            // Large enough for the largest panel; what the panel leaves free is empty and lets the mouse through.
            int w = Math.Min(MostCols * cellW + 2 * pad, area.Width - 2 * gap), h = Math.Min(head + cellH * 44 / 10 + foot + gap, Math.Max(head + cellH + foot + gap, anchorTopCenter.Y - area.Top - gap));
            Bounds = new Rectangle(Math.Max(area.Left + gap, Math.Min(anchorTopCenter.X - w / 2, area.Right - gap - w)), anchorTopCenter.Y - h, w, h);
            home = Location; anchorX = anchorTopCenter.X - Left;
            open = new Spring(Motion.Reduced ? 1 : 0);
            vsync = new VsyncDriver(this, Frame);
            scroll = new SmoothScroll(this, () => page.Scroll, v => { page.Scroll = v; barUsed = DateTime.UtcNow; }, () => MaxScroll(page), () => page.View, () => { Run(); Render(); });
            timer.Tick += (s, e) => Poll();
            sort = FolderSort.Of(folder);
            page = PageFor(folder); path.Add(page);
            Arrange(true);
        }

        public override double Presence { get { return Math.Max(0, Math.Min(1, open.Value)); } }

        Page PageFor(string folder)
        {
            string name = System.IO.Path.GetFileName(folder.TrimEnd('\\'));
            var p = new Page { Folder = folder, Title = name.Length > 0 ? name : folder, Items = Cached(folder, icon, sort) };
            Load(p);
            return p;
        }

        // Shown as it was last time at once; read again in the background every time, and while it is open whenever it changes
        // (a download arrives, an item goes to the Recycle Bin).
        void Load(Page p, bool onlyIfChanged = false)
        {
            if (p.Busy) return;
            List<Entry> before = p.Items; string by = sort;
            p.Busy = true;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                DateTime stamp = StampOf(p.Folder);
                if (onlyIfChanged && stamp.Ticks == Interlocked.Read(ref p.Stamp)) { p.Busy = false; return; }
                Interlocked.Exchange(ref p.Stamp, stamp.Ticks);
                List<Entry> now = Read(p.Folder, before, by);
                p.Failed = now == null;
                if (now != null) Store(p.Folder, icon, by, now, stamp);
                p.Arrived = now ?? new List<Entry>();
                p.Busy = false;
            });
        }

        float MaxScroll(Page p) { return p.Items == null ? 0 : Math.Max(0, (p.Items.Count + p.Cols - 1) / p.Cols * cellH - p.View); }

        // The panel for the current page: at once, or gliding there.
        void Arrange(bool now)
        {
            if (page.Items != null || panelW.Value == 0)
            {
                int cols, view;
                Fit(page.Items == null ? 15 : page.Items.Count, Width - 2 * pad, Height - gap - head - foot, cellW, cellH, out cols, out view);
                page.Cols = cols; page.View = view;
            }
            else { page.Cols = Math.Max(1, (int)((goalW - 2 * pad) / cellW)); page.View = goalH - head - foot; } // not read yet: the panel stays as it is
            if (!now) { Rectangle was = Around(Panel); if (was.Contains(pointer())) held = was; }
            goalW = page.Cols * cellW + 2 * pad; goalH = head + page.View + foot;
            goalX = Math.Max(0, Math.Min(Width - goalW, anchorX - goalW / 2));
            page.Scroll = Math.Max(0, Math.Min(MaxScroll(page), page.Scroll));
            if (now || Motion.Reduced) { panelX.Snap(goalX); panelW.Snap(goalW); panelH.Snap(goalH); }
            Run();
        }
        int goalX, goalW, goalH;

        // The panel can shrink away from a pointer that rests on it (a smaller folder). Where it was counts as the panel until the
        // pointer is on it again, so a grid opened by hovering doesn't close under a hand that hasn't moved.
        Rectangle held;
        Func<Point> pointer = () => { NativeMethods.POINT q; NativeMethods.GetCursorPos(out q); return new Point(q.X, q.Y); };
        Rectangle Around(Rectangle p) { p.Offset(home); p.Inflate(S(10), S(10)); return p; }
        internal static bool Near(Rectangle panel, bool still, ref Rectangle held, Point p)
        {
            bool on = panel.Contains(p);
            if (on ? still : !held.Contains(p)) held = Rectangle.Empty;
            return on || held.Contains(p);
        }

        Rectangle Panel { get { int h = (int)Math.Round(panelH.Value); return new Rectangle((int)Math.Round(panelX.Value), Height - gap - h, (int)Math.Round(panelW.Value), h); } }
        static Rectangle Inside(Rectangle p, int head, int foot) { return new Rectangle(p.X, p.Y + head, p.Width, Math.Max(0, p.Height - head - foot)); }
        Rectangle BackRect { get { Rectangle p = Panel; return new Rectangle(p.Left + S(10), p.Top + S(9), S(28), S(28)); } }
        Rectangle OpenRect { get { Rectangle p = Panel; return new Rectangle(p.Right - S(38), p.Top + S(9), S(28), S(28)); } }

        // ---------- moving ----------

        void Go(Page to, int direction)
        {
            Gone();
            leaving = page; page = to; dir = direction; hover = press = OnNothing;
            slide.Snap(Motion.Reduced ? 0 : 1);
            if (Motion.Reduced) Gone();
            Arrange(false);
        }

        // The page that slid out. One that was left with Back keeps only its first pictures, for the next visit.
        void Gone()
        {
            Page p = leaving; leaving = null;
            if (p == null || p.Items == null || path.Exists(x => x.Items == p.Items)) return;
            if (wantOf == p.Items) { wanted = new Entry[0]; wantOf = null; }
            Trim(p.Items, 0, Keep);
        }

        void Enter(Entry e) { Page p = PageFor(e.Path); path.Add(p); Go(p, 1); }

        void Back()
        {
            if (path.Count < 2) return;
            path.RemoveAt(path.Count - 1);
            Page p = path[path.Count - 1];
            Load(p);
            Go(p, -1);
        }

        public override void Reveal()
        {
            var loader = new Thread(LoadLoop) { IsBackground = true, Priority = ThreadPriority.BelowNormal };
            loader.SetApartmentState(ApartmentState.STA);
            loader.Start();
            Show();
            Render();
            timer.Start();
            Run();
        }

        void Run() { if (IsHandleCreated && !vsync.Active) { clock.Reset(); vsync.Wake(); } }

        static bool Ease(ref Spring s, double goal, double omega, double close, double dt)
        {
            if (s.IsSettled(goal, close)) { s.Snap(goal); return false; }
            s.Step(goal, omega, 1, dt); return true;
        }

        bool wasBusy, wasOpening;
        int Rise { get { return (int)Math.Round(S(26) * (1 - Presence)); } }
        byte Opaque { get { return (byte)(255 * Presence); } }

        // One step per display refresh while something moves.
        void Frame()
        {
            if (IsDisposed) return;
            double dt = vsync.Frame(clock.Next());
            bool opens = Ease(ref open, closing ? 0 : 1, closing ? 34 : 26, 0.004, dt), late = fresh && !opens; // pictures wait until it is open
            if (closing && !opens) { closeDone = true; Close(); return; }
            bool busy = Ease(ref slide, 0, 20, 0.002, dt);
            if (slide.Value == 0) Gone();
            busy |= Ease(ref panelX, goalX, 24, 0.3, dt) | Ease(ref panelW, goalW, 24, 0.3, dt) | Ease(ref panelH, goalH, 24, 0.3, dt);
            double want = MaxScroll(page) > 0 && (hover == OnBar || press == OnBar || (DateTime.UtcNow - barUsed).TotalMilliseconds < 900) ? 1 : 0;
            bool waits = want == 1 && bar == 1; // shown for a moment longer: nothing to draw until it fades
            bar += (want - bar) * (1 - Math.Exp(-dt * 12)); if (Math.Abs(want - bar) < 0.01) bar = want;
            busy |= bar != want;
            if (busy || opens) PopAnim.Touch();
            if ((busy || wasBusy || late) && !scroll.Active) Render(); // while it scrolls, the scroll draws
            else if (opens || wasOpening) Surface.Move(Handle, home.X, home.Y + Rise, Opaque); // nothing to draw again
            wasBusy = busy; wasOpening = opens;
            if (!busy && !opens && !waits) vsync.Sleep();
        }

        // Every 20 ms: what arrived in the background, and whether the panel should close.
        void Poll()
        {
            if (IsDisposed || closing) return;
            KeysPoll();
            if (IsDisposed || closing) return;
            if (FolderSort.Of(path[0].Folder) != sort) Resort();
            List<Entry> got = page.Arrived;
            if (got != null)
            {
                page.Arrived = null;
                if (got != page.Items || page.Failed) 
                {
                    int was = hover; if (keyed && was >= 0) pick = page.Items[was].Path;
                    int top = was < 0 ? 0 : was / page.Cols * cellH; bool seen = was < 0 || (top + cellH > scroll.Goal && top < scroll.Goal + page.View);
                    page.Items = got; hover = press = OnNothing; Arrange(false); fresh = true;
                    if (keyed && seen) Choose(IndexOf(pick, was)); else if (keyed) hover = IndexOf(pick, was); // scrolled away from it: stay there
                }
            }
            else if (page.Items == null && !waitShown && (DateTime.UtcNow - page.Since).TotalMilliseconds > 250) { waitShown = true; fresh = true; }
            else if ((DateTime.UtcNow - looked).TotalMilliseconds > 800) { looked = DateTime.UtcNow; Load(page, true); }
            if (fresh && !vsync.Active && !scroll.Active) { fresh = false; Render(); }

            Point sp = pointer();
            bool down = (Win32.GetAsyncKeyState(0x01) & 0x8000) != 0;
            if (menuOpen || dragging || press == OnBar) { wasDown = down; leftSince = DateTime.MaxValue; return; }
            Rectangle p = Panel, at = Around(p);
            bool near = Near(at, p.Width == goalW && p.Height == goalH && p.X == goalX, ref held, sp) | Pinned || open.Value < 1 || keepOpen(sp);
            if (near) leftSince = DateTime.MaxValue;
            else if (leftSince == DateTime.MaxValue) leftSince = DateTime.UtcNow;
            if (down && !wasDown && near && !Pinned && !at.Contains(sp) && !keepOpen(sp) && !Stray(PointOnGrid(sp))) { Close(); return; } // a click beside it
            if (!near && ((down && !wasDown) || (DateTime.UtcNow - leftSince).TotalMilliseconds > 250)) { Close(); return; }
            wasDown = down;
            if (!Pinned && (Win32.GetAsyncKeyState(0x1B) & 0x8000) != 0) Close();
        }
        bool waitShown; DateTime looked = DateTime.UtcNow;

        // ---------- mouse ----------

        int HitAt(Point c)
        {
            Rectangle p = Panel, v = Inside(p, head, foot);
            if (!p.Contains(c) || slide.Value > 0.3) return OnNothing;
            if (path.Count > 1 && BackRect.Contains(c)) return OnBack;
            if (OpenRect.Contains(c)) return OnOpen;
            if (!v.Contains(c) || page.Items == null) return OnNothing;
            if (MaxScroll(page) > 0 && c.X >= v.Right - pad) return OnBar;
            int x = c.X - (v.X + (v.Width - page.Cols * cellW) / 2), y = c.Y - v.Y + (int)Math.Round(page.Scroll);
            if (x < 0 || x >= page.Cols * cellW || y < 0) return OnNothing;
            int i = y / cellH * page.Cols + x / cellW;
            return i < page.Items.Count ? i : OnNothing;
        }

        // The rest of a double-click whose first click changed the page: at the same spot, in the double-click time. It would land on
        // whatever the new page has there. A click elsewhere, or a later one, counts.
        Point turnedAt; int turnedTime; bool turned;
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern int GetMessageTime(); // when it was clicked, not when it got here
        bool Stray(Point c) { return turned && SameClick(unchecked(GetMessageTime() - turnedTime), c.X - turnedAt.X, c.Y - turnedAt.Y, SystemInformation.DoubleClickTime, S(6)); }
        internal static bool SameClick(int ms, int dx, int dy, int doubleClickMs, int slop) { return ms >= 0 && ms <= doubleClickMs && Math.Abs(dx) <= slop && Math.Abs(dy) <= slop; }
        Point PointOnGrid(Point screen) { return new Point(screen.X - home.X, screen.Y - home.Y); }

        void Point_(Point c)
        {
            int h = HitAt(c);
            if (h == hover) return;
            hover = h; Run();
            if (!scroll.Active) Render();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (closing || menuOpen) return;
            if (keyed && e.Location == mouseAt) return; // only what is under a resting pointer moved
            keyed = false; mouseAt = e.Location;
            if (press == OnBar) { DragBar(e.Y); return; }
            Point_(e.Location);
            if (press < 0 || e.Button != MouseButtons.Left || dragging || (Math.Abs(e.X - pressAt.X) <= S(6) && Math.Abs(e.Y - pressAt.Y) <= S(6))) return;
            // Dragging an item out: onto the Recycle Bin, Explorer, the desktop...
            string file = page.Items[press].Path;
            press = OnNothing; dragging = true;
            try { DoDragDrop(new DataObject(DataFormats.FileDrop, new[] { file }), DragDropEffects.Move | DragDropEffects.Copy | DragDropEffects.Link); } catch (Exception ex) { DockLog.Swallowed(ex); }
            dragging = false;
            if (!Pinned) Close();
        }

        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (!closing && press != OnBar && !keyed) Point_(new Point(-1, -1)); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (closing || dragging) return;
            if (e.Button == MouseButtons.XButton1) { Back(); return; }
            if (e.Button != MouseButtons.Left) return;
            if (Stray(e.Location)) { press = OnNothing; return; }
            press = HitAt(e.Location); pressAt = e.Location;
            if (press == OnBar)
            {
                RectangleF t = Thumb;
                barGrab = e.Y >= t.Top && e.Y <= t.Bottom ? e.Y - t.Top : t.Height / 2;
                DragBar(e.Y);
            }
            else if (press != OnNothing) Render();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (closing || dragging) return;
            int hit = HitAt(e.Location), was = press;
            if (e.Button == MouseButtons.Right) { if (hit >= 0) ItemMenu(page.Items[hit]); else if (hit == OnNothing && Panel.Contains(e.Location)) SortMenu(); return; }
            if (e.Button != MouseButtons.Left) return;
            press = OnNothing;
            if (was == OnNothing && hit == OnNothing) TakeFocus();
            if (was == OnNothing || was != hit || was == OnBar) { barUsed = DateTime.UtcNow; Run(); Render(); return; }
            Page before = page;
            Click(hit);
            if (page != before) { turned = true; turnedAt = e.Location; turnedTime = GetMessageTime(); TakeFocus(); }
        }

        void Click(int hit)
        {
            if (hit == OnBack) Back();
            else if (hit == OnOpen) { Close(); DownloadsFan.Open(page.Folder); }
            else if (hit >= 0 && page.Items[hit].IsDir) Enter(page.Items[hit]);
            else if (hit >= 0) { string file = page.Items[hit].Path; Close(); DownloadsFan.Open(file); }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (!closing && slide.Value < 0.3) scroll.Wheel(e.Delta, us);
        }

        void ItemMenu(Entry e)
        {
            menuOpen = true;
            DownloadsFan.ItemMenu(this, e.Path, e.Name, e.IsDir, Cursor.Position, () => { menuOpen = false; });
        }

        // ---------- the scroll bar ----------

        RectangleF Thumb
        {
            get
            {
                Rectangle v = Inside(Panel, head, foot); float max = MaxScroll(page), over = Math.Max(0, Math.Max(-page.Scroll, page.Scroll - max));
                float all = v.Height - S(4), len = Math.Max(S(18), Math.Max(S(36), all * page.View / (page.View + max)) - over), w = S(6);
                float t = max <= 0 ? 0 : Math.Max(0, Math.Min(1, page.Scroll / max));
                return new RectangleF(v.Right - w - S(4), v.Top + S(2) + (all - len) * t, w, len);
            }
        }

        void DragBar(int y)
        {
            Rectangle v = Inside(Panel, head, foot); RectangleF t = Thumb; float all = v.Height - S(4) - t.Height;
            page.Scroll = all <= 0 ? 0 : Math.Max(0, Math.Min(1, (y - barGrab - v.Top - S(2)) / all)) * MaxScroll(page);
            barUsed = DateTime.UtcNow; Run(); Render();
        }

        // ---------- drawing ----------

        void Render()
        {
            if (!IsHandleCreated || IsDisposed) return;
#if SELFTEST
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
#endif
            fresh = false;
            if (surface == null) surface = new Surface(Width, Height);
            using (Graphics g = surface.Begin()) Paint(g);
            surface.Present(Handle, home.X, home.Y + Rise, Opaque);
#if SELFTEST
            double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            Frames++; PaintMs += ms; PaintMax = Math.Max(PaintMax, ms);
#endif
        }

        void DrawCard(Graphics g, Rectangle p)
        {
            var r = new RectangleF(p.X + 0.5f, p.Y + 0.5f, p.Width - 1, p.Height - 1);
            using (GraphicsPath path = Layered.RoundedRect(r, S(18)))
            using (var fill = new SolidBrush(Color.FromArgb(250, 32, 34, 42)))
            using (var rim = new Pen(Color.FromArgb(56, 255, 255, 255), us))
            { g.FillPath(fill, path); if (!GlassRim.Around(g, p, S(18), 1f, us)) g.DrawPath(rim, path); }
        }

        void Paint(Graphics g)
        {
            Rectangle p = Panel, v = Inside(p, head, foot);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Typography.Prepare(g);
            if (p.Width == goalW && p.Height == goalH)
            {
                if (card == null || card.Width != p.Width || card.Height != p.Height)
                {
                    if (card != null) card.Dispose();
                    card = new Bitmap(p.Width, p.Height, PixelFormat.Format32bppPArgb);
                    using (Graphics c = Graphics.FromImage(card)) { c.SmoothingMode = SmoothingMode.AntiAlias; DrawCard(c, new Rectangle(0, 0, p.Width, p.Height)); }
                }
                g.CompositingMode = CompositingMode.SourceCopy; g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.DrawImage(card, p);
                g.CompositingMode = CompositingMode.SourceOver; g.InterpolationMode = InterpolationMode.Bilinear;
            }
            else DrawCard(g, p);
            g.SetClip(v);
            float dx = (float)(slide.Value * dir * v.Width);
            DrawPage(g, page, v, (int)Math.Round(dx), true);
            if (leaving != null) DrawPage(g, leaving, v, (int)Math.Round(dx - dir * v.Width), false);
            g.ResetClip();
            DrawHeader(g, p);
            if (bar > 0.01 && MaxScroll(page) > 0)
            {
                RectangleF t = Thumb;
                using (GraphicsPath tp = Layered.RoundedRect(t, t.Width / 2))
                using (var b = new SolidBrush(Color.FromArgb((int)((hover == OnBar || press == OnBar ? 150 : 105) * bar), 255, 255, 255))) g.FillPath(b, tp);
            }
        }

        void DrawHeader(Graphics g, Rectangle p)
        {
            string title = page.Title;
            if (hover == OnOpen) title = "Open in Explorer";
            else if (hover == OnBack && path.Count > 1) title = "Back to " + path[path.Count - 2].Title;
            title = Typography.Safe(title);
            using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
            using (var white = new SolidBrush(Color.FromArgb(250, 250, 252)))
                g.DrawStringAA(title, Typography.FontFor(heading, title), white, new RectangleF(p.X + S(44), p.Y + S(9), p.Width - S(88), S(28)), fmt);
            using (var pen = new Pen(Color.FromArgb(235, 255, 255, 255), 2.2f * us) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                if (path.Count > 1)
                {
                    Disc(g, BackRect, OnBack);
                    float x = BackRect.X + BackRect.Width / 2f, y = BackRect.Y + BackRect.Height / 2f;
                    g.DrawLines(pen, new[] { new PointF(x + 2 * us, y - 5 * us), new PointF(x - 3 * us, y), new PointF(x + 2 * us, y + 5 * us) });
                }
                Disc(g, OpenRect, OnOpen);
                float ox = OpenRect.X + OpenRect.Width / 2f, oy = OpenRect.Y + OpenRect.Height / 2f, u = OpenRect.Width / 44f; // the fan's arrow
                g.DrawBezier(pen, new PointF(ox - 9 * u, oy + 9 * u), new PointF(ox - 9.5f * u, oy - u), new PointF(ox - 6 * u, oy - 5 * u), new PointF(ox + 3 * u, oy - 5 * u));
                using (var b = new SolidBrush(pen.Color)) g.FillPolygon(b, new[] { new PointF(ox + 1.5f * u, oy - 12 * u), new PointF(ox + 11.5f * u, oy - 5 * u), new PointF(ox + 1.5f * u, oy + 2 * u) });
            }
        }

        void Disc(Graphics g, Rectangle r, int id)
        {
            using (var b = new SolidBrush(Color.FromArgb(press == id ? 70 : hover == id ? 52 : 26, 255, 255, 255))) g.FillEllipse(b, r);
        }

        void DrawPage(Graphics g, Page pg, Rectangle v, int dx, bool live)
        {
            if (dx <= -v.Width || dx >= v.Width) return;
            if (pg.Items == null || pg.Items.Count == 0)
            {
                string note = pg.Items == null ? ((DateTime.UtcNow - pg.Since).TotalMilliseconds > 250 ? "Loading…" : null) : pg.Failed ? "This folder can’t be opened" : "Folder is empty";
                if (note == null) return;
                using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                using (var grey = new SolidBrush(Color.FromArgb(170, 255, 255, 255))) g.DrawStringAA(note, caption, grey, new RectangleF(v.X + dx, v.Y, v.Width, v.Height), fmt);
                return;
            }
            int off = (int)Math.Round(pg.Scroll), x0 = v.X + dx + (v.Width - pg.Cols * cellW) / 2;
            int first = Math.Max(0, off / cellH) * pg.Cols, last = Math.Min(pg.Items.Count, (Math.Max(0, off + v.Height) / cellH + 1) * pg.Cols);
            bool lacking = false;
            InterpolationMode was = g.InterpolationMode; g.InterpolationMode = InterpolationMode.NearestNeighbor; // everything is drawn 1:1
            for (int i = first; i < last; i++)
            {
                Entry e = pg.Items[i];
                var c = new Rectangle(x0 + i % pg.Cols * cellW, v.Y + i / pg.Cols * cellH - off, cellW, cellH);
                if (live && (i == hover || i == press))
                    using (GraphicsPath hp = Layered.RoundedRect(new RectangleF(c.X + S(3), c.Y + S(2), c.Width - S(6), c.Height - S(4)), S(10)))
                    using (var b = new SolidBrush(Color.FromArgb(i == press || keyed ? 56 : 34, 255, 255, 255))) g.FillPath(b, hp);
                Bitmap img = e.Thumb ?? IconGlass.Of(e.Icon);
                if (img != null) g.DrawImage(img, new Rectangle(c.X + (cellW - icon) / 2, c.Y + S(9), icon, icon)); else lacking = true;
                if (e.Label == null) e.Label = NamePicture(e.Name);
                g.DrawImage(e.Label, new Rectangle(c.X + S(5), c.Y + S(73), e.Label.Width, e.Label.Height));
            }
            g.InterpolationMode = was;
            if (live) { Want(pg.Items, first, last); if (lacking) wake.Set(); }
        }

        // A name that is too long for its two lines loses its middle, so its end (a number, the type) can still be read.
        string Shorten(Graphics g, string s, Font f, SizeF box, StringFormat fmt)
        {
            int fit, lines, tail = Math.Min(10, s.Length / 3);
            g.MeasureString(s, f, box, fmt, out fit, out lines);
            if (fit >= s.Length) return s;
            string end = s.Substring(s.Length - tail).TrimStart();
            for (int head = Math.Min(fit, s.Length - tail); head > 1; head--)
            {
                string t = s.Substring(0, head).TrimEnd() + "…" + end;
                g.MeasureString(t, f, box, fmt, out fit, out lines);
                if (fit >= t.Length) return t;
            }
            return s;
        }

        // The name on up to two lines, drawn once.
        Bitmap NamePicture(string name)
        {
            var b = new Bitmap(cellW - S(10), S(35), PixelFormat.Format32bppPArgb);
            string s = Typography.Safe(name);
            using (Graphics g = Graphics.FromImage(b))
            using (var fmt = new StringFormat { Alignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.LineLimit })
            using (var white = new SolidBrush(Color.FromArgb(250, 250, 252)))
            {
                Typography.Prepare(g);
                Font f = Typography.FontFor(caption, s);
                s = Shorten(g, s, f, b.Size, fmt);
                g.DrawStringAA(s, f, white, new RectangleF(0, 0, b.Width, b.Height), fmt);
            }
            return b;
        }

        // ---------- closing ----------

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!closeDone && !IsDisposed && IsHandleCreated && Visible && !Motion.Reduced && e.CloseReason == CloseReason.UserClosing)
            {
                if (!closing) { closing = true; hover = press = OnNothing; GiveBack(); Run(); }
                e.Cancel = true; return;
            }
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            GiveBack();
            timer.Stop(); vsync.Sleep(); quit = true; wake.Set(); Gone();
            foreach (Page p in path) if (p.Items != null) Trim(p.Items, 0, Keep);
            base.OnFormClosed(e);
            if (closed != null) closed();
            MemTrim.Soon(400);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                quit = true; wake.Set(); timer.Dispose(); vsync.Dispose();
                if (surface != null) surface.Dispose(); if (card != null) card.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
