// PC Manager: Microsoft PC Manager's jobs in a macOS System Settings style window. Anything that deletes or switches
// something off asks first.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace MacDock
{
    sealed partial class PCManagerApp : MacWindow
    {
        public const string Target = ShellIcons.AppsFolderPrefix + "macdock:pcmanager";
        public static bool Enabled { get { return SetCfg.GetBool("pcmanager-app", true); } }

        static PCManagerApp inst;
        public static void OpenWindow()
        {
            if (!Enabled) return;
            if (inst == null || inst.IsDisposed) inst = new PCManagerApp();
            if (!inst.Visible) inst.Show();
            if (inst.WindowState == FormWindowState.Minimized) inst.WindowState = FormWindowState.Normal;
            WinUtil.Focus(inst.Handle);
        }

        // A gauge: one round-capped arc and needle on a blue tile.
        public static Bitmap AppIcon(int size)
        {
            var b = new Bitmap(size, size, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(b))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                float m = size * 0.08f, w = size - 2 * m;
                var tile = new RectangleF(m, m, w, w);
                using (GraphicsPath p = Layered.RoundedRect(tile, w * 0.23f))
                using (var blue = new LinearGradientBrush(tile, Color.FromArgb(70, 186, 255), Color.FromArgb(8, 96, 230), 90f)) g.FillPath(blue, p);
                Glyph(g, 0, new RectangleF(m + w * 0.18f, m + w * 0.2f, w * 0.64f, w * 0.64f), Color.White, w * 0.075f);
            }
            return b;
        }

        // Single-stroke symbols with rounded caps, one per page.
        static void Glyph(Graphics g, int kind, RectangleF r, Color c, float width)
        {
            float x = r.X, y = r.Y, u = r.Width / 16f;
            Func<float, float, PointF> at = (a, b) => new PointF(x + a * u, y + b * u);
            using (var pen = new Pen(c, width) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                if (kind == 0) { g.DrawArc(pen, x + u, y + u, 14 * u, 14 * u, 140, 260); g.DrawLine(pen, at(8, 8), at(11.2f, 4.8f)); }
                else if (kind == 1) { g.DrawEllipse(pen, x + 2 * u, y + 2 * u, 12 * u, 4 * u); g.DrawLine(pen, at(2, 4), at(2, 12)); g.DrawLine(pen, at(14, 4), at(14, 12)); g.DrawArc(pen, x + 2 * u, y + 10 * u, 12 * u, 4 * u, 0, 180); }
                else if (kind == 2) { g.DrawLine(pen, at(3, 13), at(9, 7)); g.DrawLine(pen, at(9, 7), at(13, 3)); g.DrawLines(pen, new[] { at(5, 8), at(8, 11), at(5, 14), at(2, 11), at(5, 8) }); }
                else if (kind == 3) g.DrawLines(pen, new[] { at(1, 9), at(4, 9), at(6, 3), at(10, 13), at(12, 8), at(15, 8) });
                else if (kind == 4) { g.DrawArc(pen, x + 2 * u, y + 3 * u, 12 * u, 12 * u, -55, 290); g.DrawLine(pen, at(8, 1), at(8, 7)); }
                else if (kind == 5) { g.DrawEllipse(pen, x + 1.5f * u, y + 1.5f * u, 13 * u, 13 * u); g.DrawEllipse(pen, x + 5 * u, y + 1.5f * u, 6 * u, 13 * u); g.DrawLine(pen, at(1.5f, 8), at(14.5f, 8)); }
                else if (kind == 6) { g.DrawRectangle(pen, x + 2 * u, y + 5 * u, 9 * u, 8 * u); g.DrawLines(pen, new[] { at(5, 2.5f), at(14, 2.5f), at(14, 10) }); }
                else if (kind == 10) { g.DrawArc(pen, x, y + 4 * u, 8 * u, 8 * u, 90, 180); g.DrawArc(pen, x + 8 * u, y + 4 * u, 8 * u, 8 * u, 270, 180); g.DrawLine(pen, at(4, 4), at(12, 4)); g.DrawLine(pen, at(4, 12), at(12, 12)); g.DrawLine(pen, at(3, 8), at(7, 8)); g.DrawLine(pen, at(5, 6), at(5, 10)); g.DrawEllipse(pen, x + 10.5f * u, y + 7 * u, 2 * u, 2 * u); }
                else if (kind == 11) { g.DrawRectangle(pen, x + 1.5f * u, y + 2 * u, 13 * u, 12 * u); g.DrawLine(pen, at(8.5f, 2), at(8.5f, 14)); g.DrawLine(pen, at(8.5f, 8), at(14.5f, 8)); }
                else if (kind == 9) { g.DrawLines(pen, new[] { at(7, 2), at(8.6f, 7.4f), at(14, 9), at(8.6f, 10.6f), at(7, 16), at(5.4f, 10.6f), at(0, 9), at(5.4f, 7.4f), at(7, 2) }); g.DrawLine(pen, at(13, 1), at(13, 5)); g.DrawLine(pen, at(11, 3), at(15, 3)); }
                else if (kind == 8) { g.DrawLine(pen, at(2.5f, 4), at(13.5f, 4)); g.DrawLine(pen, at(6, 1.8f), at(10, 1.8f)); g.DrawLines(pen, new[] { at(4, 4.5f), at(5, 14), at(11, 14), at(12, 4.5f) }); }
                else { g.DrawLines(pen, new[] { at(8, 1.5f), at(14, 4), at(13, 10), at(8, 14.5f), at(3, 10), at(2, 4), at(8, 1.5f) }); g.DrawLines(pen, new[] { at(5.5f, 8), at(7.3f, 9.8f), at(10.6f, 6.2f) }); }
            }
        }

        static readonly string[] pages = { "Health Check", "Storage", "Deep Cleanup", "Processes", "Startup Apps", "Browser Protection", "Pop-up Manager", "Security & Updates", "Debloater", "AI Leftovers", "Game Booster", "Space Map" };
        static readonly Color[] tints = { Color.FromArgb(10, 132, 255), Color.FromArgb(142, 142, 147), Color.FromArgb(175, 82, 222), Color.FromArgb(52, 199, 89), Color.FromArgb(255, 149, 0), Color.FromArgb(0, 160, 200), Color.FromArgb(255, 69, 58), Color.FromArgb(48, 176, 100), Color.FromArgb(255, 55, 95), Color.FromArgb(94, 92, 230), Color.FromArgb(255, 45, 85), Color.FromArgb(0, 175, 170) };

        // one line of a page: a heading, or a row with an optional switch, check mark, bar and up to two buttons
        sealed class Item
        {
            public string Title, Sub, Value, Button, Second, Key;
            public bool Head, Warn, Donut, Sweep, Fresh;
            public VolumeRow Drive; public List<Tuple<string, long>> Parts; // a drive's own donut
            public double Gone;
            public Item Copy() { return (Item)MemberwiseClone(); }
            public bool? Switch, Check;
            public double Bar = -1;
            public Action Run, Run2, Flip;
        }
        sealed class Hot { public Rectangle R; public string Id; public Action Run; }

        int page, scroll, content;
        string hover = "", status = "";
        bool working, byCpu, sampling;
        OverlayScrollbar bar;
        readonly List<Hot> hots = new List<Hot>();
        Rubber rubber;
        SmoothScroll smooth;
        readonly System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer { Interval = 2000 };
        readonly ProcSampler sampler = new ProcSampler();

        // what the workers read; null until read
        List<PcJunk> junk;
        List<PcFile> large;
        List<PcStartup> startup;
        List<PcFact> browser, security, updates;
        ProcResult procs;
        List<string> senders;

        int Side { get { return P(220); } }
        int Top_ { get { return P(64); } }

        PCManagerApp() : base(Target)
        {
            Text = "PC Manager";
            AutoScaleMode = AutoScaleMode.None;
            MinimumSize = new Size(P(720), P(480));
            Size = new Size(P(880), P(620));
            bar = Scroller(() => content, () => ClientSize.Height - Top_, () => scroll, v => scroll = v);
            Arrange();
            tick.Tick += (s, e) => { if (Visible && WindowState != FormWindowState.Minimized) { if (Waiting) Invalidate();
 if (page == 3) Sample(); else if (page == 0 || page == 1 || page == 11) { Volumes.Want(); Invalidate(); } } };
        }

        // Loading and the donut's sweep wait for the window to finish opening: their repaints stretched the open to 1.6 s.
        protected override void OnShown(EventArgs e) { donut.Restart(); base.OnShown(e); }
        protected override void Opened() { tick.Start(); Go(page); }
        protected override void OnFormClosed(FormClosedEventArgs e) { if (disk != null) disk.Cancel = true; if (map != null) map.Cancel = true; tick.Dispose(); if (motion != null) motion.Dispose(); motion = null; if (inst == this) inst = null; base.OnFormClosed(e); }
        protected override void Arrange() { Place(bar, new Rectangle(Side, Top_, ClientSize.Width - Side, ClientSize.Height - Top_)); }

        // ---------- reading, off the UI thread ----------
        void Work(string saying, Action job, Action then = null)
        {
            if (saying != null) { working = true; status = saying; Invalidate(); }
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string failed = null;
                try { job(); }
                catch (Exception ex) { Program.Log(ex); failed = ex.Message; }
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        if (saying != null) { working = false; if (status == saying) status = ""; }
                        if (failed != null) status = failed; else if (then != null) then();
                        Invalidate();
                    }));
                }
                catch (InvalidOperationException) { } // the window has gone
            });
        }

        static List<PcJunk> Measured(List<PcJunk> old)
        {
            List<PcJunk> now = PcData.JunkKinds();
            foreach (PcJunk j in now) { if (old != null) j.Picked = old.Any(o => o.Name == j.Name && o.Picked); PcData.Measure(j); }
            return now;
        }

        void Go(int to)
        {
            page = to; scroll = 0; status = ""; bar.Reset();
            if (to == 0) { donut.Restart(); StorageCategories.Want(); Animate(); }
            Load_(to, false);
            Invalidate();
        }

        void Load_(int p, bool again)
        {
            Volumes.Want();
            if ((p == 0 || p == 1 || p == 2 || p == 9) && (junk == null || again)) Work("Checking your PC…", () => junk = Measured(junk));
            if (p == 0 && (startup == null || again)) Work(null, () => startup = PcData.Startup());
            if (p == 0 && (security == null || again)) Work(null, () => security = PcData.Security());
            if (p == 1 && (large == null || again)) Work("Looking for large files…", () => large = PcData.LargeFiles());
            if (p == 3) Sample();
            if (p == 10) { Work(null, () => heavy = PcGame.HeavyApps()); Work(null, () => unplayed = PcData.UnplayedGames()); }
            if (p == 4) Work(null, () => startup = PcData.Startup());
            if (p == 5) Work(null, () => browser = PcData.Browser());
            if (p == 6) Work(null, () => senders = PcData.Senders());
            if (p == 8 && (apps == null || again)) Work("Looking for removable apps…", () => apps = PcBloat.List());
            if (p == 7) Work("Reading security status…", () => { security = PcData.Security(); updates = PcData.Updates(); });
        }

        void Sample()
        {
            if (sampling) return;
            sampling = true;
            Work(null, () =>
            {
                try { ProcResult r = sampler.Sample(); if (procs == null) { Thread.Sleep(500); r = sampler.Sample(); } procs = r; }
                finally { sampling = false; }
            });
        }

        // ---------- actions ----------
        bool Sure(string title, string message, string yes)
        {
            using (Bitmap picture = AppIcon(128))
            using (var ask = new MacAlert(title, message, picture, new[] { yes, "Cancel" }, 1, 0)) // Cancel is the default
            {
                ask.ShowDialog(this);
                return ask.Answer == yes;
            }
        }

        static string Size_(long b) { return StorageInfo.Size(b); }

        void Boost()
        {
            if (Busy || junk == null) return;
            List<PcJunk> temp = junk.Take(2).ToList();
            if (!Sure("Boost this PC?", "Permanently deletes " + Size_(temp.Sum(j => j.Bytes)) + " of temporary files older than a day, and frees idle memory. Documents, photos, videos and other personal files are kept.", "Boost")) return;
            Start("Boosting…", total => "Freed " + Size_(total), temp.Select(CleanStep).Concat(new[] { MemoryStep() }), () => Work(null, () => junk = Measured(junk)));
        }

        void FreeMemory() { Start("Freeing memory…", total => "Freed " + Size_(total), new[] { MemoryStep() }); }

        void CleanPicked()
        {
            if (Busy || junk == null) return;
            List<PcJunk> picked = junk.Where(j => j.Picked && !j.Admin && j.Files > 0 && j.Ai == (page == 9)).ToList();
            if (picked.Count == 0) { status = "Nothing selected to clean."; Invalidate(); return; }
            CleanThese(picked);
        }
        void Trash(PcFile f)
        {
            if (!Sure("Move to Recycle Bin?", Path.GetFileName(f.Path) + " (" + Size_(f.Size) + ")", "Move to Bin")) return;
            ToBin(f, () => { large.Remove(f); junk = null; });
        }

        // To the Recycle Bin; asks first when it can only be deleted for good.
        void ToBin(PcFile f, Action gone)
        {
            var sent = RecycleBin.Sent.Failed;
            Work("Moving…", () => sent = RecycleBin.Delete(f.Path), () =>
            {
                if (File.Exists(f.Path)) return;
                gone();
                if (sent == RecycleBin.Sent.Failed || sent == RecycleBin.Sent.Cancelled) { status = "That file is no longer there."; return; } // something else removed it
                bool bin = sent == RecycleBin.Sent.Done;
                removed.Insert(0, DateTime.Now.ToString("HH:mm") + "  " + Path.GetFileName(f.Path) + (bin ? "  ·  to Recycle Bin" : "  ·  deleted for good"));
                status = bin ? "Moved " + Size_(f.Size) + " to the Recycle Bin." : "Deleted " + Size_(f.Size) + " for good.";
                Animate();
            });
        }

        static void Reveal(string path) { try { Process.Start("explorer.exe", "/select,\"" + path + "\""); } catch (Exception ex) { Program.Log(ex); } }
        static void Settings_(string uri) { SetUi.OpenTarget(uri); }

        void EndProcess(TmRow r)
        {
            string why = TaskMgr.Why(r);
            if (why != null) { status = why; Invalidate(); return; }
            if (!Sure("Quit “" + r.Name + "”?", "It is closed at once (PID " + r.Pid + "). Unsaved work in it is lost.", "Force Quit")) return;
            try { using (Process p = Process.GetProcessById(r.Pid)) if (p.ProcessName.Equals(r.Name, StringComparison.OrdinalIgnoreCase)) p.Kill(); }
            catch (ArgumentException) { }
            catch (Exception ex) { Program.Log(ex); status = "Windows didn't allow ending “" + r.Name + "”."; }
            Sample();
        }

        void FlipStartup(PcStartup s)
        {
            string risk = Risky(s) ? "Careful: this looks like a security, audio or driver helper, and something may stop working. " : "";
            if (s.Enabled && !Sure("Turn off “" + s.Name + "” at sign-in?", risk + "It will no longer start by itself. You can turn it on again here.", "Turn Off")) return;
            try { PcData.SetStartup(s, !s.Enabled); } catch (Exception ex) { Program.Log(ex); status = ex.Message; }
            Invalidate();
        }

        void FlipPopup(string name, bool on, Action<bool> set)
        {
            if (on && !Sure("Turn off “" + name + "”?", "These pop-ups stop until you turn them on again here.", "Turn Off")) return;
            try { set(!on); } catch (Exception ex) { Program.Log(ex); status = ex.Message; }
            Invalidate();
        }

        // ---------- the pages ----------
        static bool Risky(PcStartup s) { return new[] { "security", "defender", "antivirus", "audio", "realtek", "driver", "amd", "nvidia", "intel", "synaptics", "logi", "dolby", "lenovo" }.Any(w => (s.Name + " " + s.Command).IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0); }
        static Item Head(string t) { return new Item { Title = t, Head = true }; }
        static Item Fact(PcFact f) { return new Item { Title = f.Name, Value = f.Value, Warn = !f.Good }; }

        List<Item> Build()
        {
            var l = new List<Item>();
            if (page == 0)
            {
                int load; long free, total;
                PcData.Memory(out load, out free, out total);
                l.Add(new Item { Title = "Boost", Sub = "Removes old temporary files and frees idle memory", Button = "Boost", Run = Boost });
                l.Add(new Item { Title = "Auto Boost", Sub = PcAuto.Status, Button = PcAuto.Label(PcAuto.Minutes), Run = AutoMenu });
                l.Add(new Item { Donut = true });
                AddRecommended(l);
                l.Add(Head("Health"));
                l.Add(new Item { Title = "Memory", Sub = Size_(free) + " free of " + Size_(total), Value = load + "%", Warn = load > 85, Bar = load / 100.0, Button = "Free Up", Run = FreeMemory });
                VolumeRow sys = Volumes.Rows.FirstOrDefault(v => v.System);
                if (sys != null) l.Add(new Item { Title = "Storage", Sub = Size_(sys.Free) + " free on " + sys.Title, Bar = sys.Fraction, Warn = sys.Fraction > 0.9, Button = "Manage", Run = () => Go(1) });
                if (junk != null) l.Add(new Item { Title = "Temporary files", Sub = junk[0].Files + junk[1].Files + " files", Value = Size_(junk[0].Bytes + junk[1].Bytes), Button = "Review", Run = () => Go(2) });
                if (startup != null) l.Add(new Item { Title = "Startup apps", Value = startup.Count(s => s.Enabled) + " on", Button = "Review", Run = () => Go(4) });
                if (security != null) l.Add(new Item { Title = "Protection", Value = security.All(f => f.Good) ? "Good" : "Needs attention", Warn = !security.All(f => f.Good), Button = "Details", Run = () => Go(7) });
                if (PcData.RestartPending) l.Add(new Item { Title = "Restart needed", Sub = "An update finishes after a restart", Warn = true });
            }
            else if (page == 1)
            {
                l.Add(Head("Drives"));
                AddDrives(l);
                AddRecommendations(l);
                l.Add(new Item { Title = "Storage Sense", Sub = "Windows' automatic cleanup", Value = PcData.StorageSenseOn ? "On" : "Off", Button = "Settings", Run = () => Settings_("ms-settings:storagesense") });
                l.Add(new Item { Title = "Cleanup", Sub = "Temporary files, caches and the Recycle Bin", Button = "Open", Run = () => Go(2) });
                l.Add(Head("Large files (100 MB and up)"));
                if (large != null)
                    foreach (PcFile file in large)
                    {
                        PcFile f = file;
                        l.Add(new Item { Key = "f" + f.Path, Title = Path.GetFileName(f.Path), Sub = Path.GetDirectoryName(f.Path), Value = Size_(f.Size), Button = "Show", Run = () => Reveal(f.Path), Second = "Delete", Run2 = () => Trash(f) });
                    }
                if (large != null && large.Count == 0) l.Add(new Item { Title = "No large files in your folders" });
            }
            else if (page == 2 && junk != null)
            {
                l.Add(new Item { Title = "Selected: " + Size_(junk.Where(j => j.Picked && !j.Admin && !j.Ai).Sum(j => j.Bytes)), Button = "Clean", Run = CleanPicked, Second = "Rescan", Run2 = () => Load_(2, true) });
                l.Add(Head("What to remove"));
                foreach (PcJunk kind in junk.Where(k => !k.Ai).OrderBy(k => k.YourCall))
                {
                    PcJunk j = kind;
                    if (j.YourCall && !l.Any(x => x.Head && x.Title.StartsWith("Your call"))) l.Add(Head("Your call: tick only what you can do without"));
                    if (j.Admin) l.Add(new Item { Title = j.Name, Sub = j.Note, Value = j.Bytes > 0 ? Size_(j.Bytes) : "", Warn = true, Button = "Open", Run = () => Settings_("ms-settings:storagesense") });
                    else l.Add(new Item { Title = j.Name, Sub = j.Note, Value = Size_(j.Bytes), Check = j.Picked, Flip = () => { if (Busy) return; j.Picked = !j.Picked; Invalidate(); } });
                }
                if (removed.Count > 0)
                {
                    l.Add(Head("Removed"));
                    foreach (string line in removed.Take(20)) l.Add(new Item { Title = line });
                }
            }
            else if (page == 3 && procs != null)
            {
                l.Add(new Item { Title = procs.Procs.Count + " processes", Sub = "CPU " + procs.SysCpu.ToString("0") + "%  ·  Memory " + procs.MemLoad + "%", Button = byCpu ? "Sort: CPU" : "Sort: Memory", Run = () => { byCpu = !byCpu; Invalidate(); }, Second = "Activity Monitor", Run2 = () => TaskMgr.Open(0) });
                l.Add(Head("Busiest"));
                foreach (TmRow row in (byCpu ? procs.Procs.OrderByDescending(r => r.Cpu) : procs.Procs.OrderByDescending(r => r.Mem)).Take(40))
                {
                    TmRow r = row;
                    l.Add(new Item { Title = r.Name, Sub = "CPU " + r.Cpu.ToString("0.0") + "%" + (TaskMgr.Why(r) == null ? "" : "  ·  System process, protected"), Value = Size_(r.Mem), Button = TaskMgr.Why(r) == null ? "Quit" : null, Run = () => EndProcess(r) });
                }
            }
            else if (page == 4 && startup != null)
            {
                l.Add(new Item { Title = "Windows startup settings", Sub = "Store apps and entries for all users are changed there", Button = "Open", Run = () => Settings_("ms-settings:startupapps") });
                l.Add(Head("Starts when you sign in"));
                foreach (PcStartup entry in startup)
                {
                    PcStartup s = entry;
                    bool own = s.Name.StartsWith("MacDock", StringComparison.OrdinalIgnoreCase);
                    l.Add(new Item { Title = s.Name.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? s.Name.Substring(0, s.Name.Length - 4) : s.Name, Sub = (Risky(s) ? "Recommended to keep  ·  " : "") + s.Where + "  ·  " + s.Command, Switch = s.Machine || own ? (bool?)null : s.Enabled, Value = s.Machine || own ? (s.Enabled ? "On" : "Off") : null, Flip = () => FlipStartup(s) });
                }
            }
            else if (page == 5 && browser != null)
            {
                l.Add(Head("Default apps"));
                l.AddRange(browser.Take(4).Select(Fact));
                l.Add(new Item { Title = "Change default apps", Sub = "Windows lets only you choose these", Button = "Open", Run = () => Settings_("ms-settings:defaultapps") });
                l.Add(Head("Protection"));
                l.AddRange(browser.Skip(4).Select(Fact));
                l.Add(new Item { Title = "Proxy settings", Button = "Open", Run = () => Settings_("ms-settings:network-proxy") });
            }
            else if (page == 6 && senders != null)
            {
                l.Add(Head("Windows suggestions and ads"));
                foreach (string[] tip in PcData.Tips)
                {
                    string[] t = tip; bool on = PcData.TipOn(t);
                    l.Add(new Item { Title = t[0], Switch = on, Flip = () => FlipPopup(t[0], on, v => PcData.SetTip(t, v)) });
                }
                l.Add(Head("App notifications"));
                foreach (string sender in senders)
                {
                    string id = sender, name = PcData.SenderName(id); bool on = PcData.SenderOn(id);
                    l.Add(new Item { Title = name, Switch = on, Flip = () => FlipPopup(name, on, v => PcData.SetSender(id, v)) });
                }
            }
            else if (page == 7 && updates != null)
            {
                l.Add(Head("Protection"));
                l.AddRange(security.Select(Fact));
                l.Add(new Item { Title = "Virus scan", Sub = "Scans run in Windows Security", Button = "Open", Run = () => Settings_("windowsdefender://threat") });
                l.Add(Head("Windows Update"));
                l.AddRange(updates.Select(Fact));
                l.Add(new Item { Title = "Check for updates", Button = "Open", Run = () => Settings_("ms-settings:windowsupdate") });
            }
            else if (page == 8) AddDebloat(l);
            else if (page == 9 && junk != null) AddAiPage(l);
            else if (page == 10) { AddGamePage(l); AddUnplayed(l); }
            else if (page == 11) AddMap(l);
            return l;
        }

        // ---------- input ----------
        Hot At(Point p) { return hots.LastOrDefault(h => h.R.Contains(p)); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (run != null && e.X > Side) { if (run.Finished != null) { run = null; Invalidate(); } return; }
            Hot h = At(e.Location);
            if (h != null && e.Button == MouseButtons.Left) Arm(h.R, h.Run);
        }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); Hot h = At(e.Location); string id = h == null ? "" : h.Id; if (id != hover) { hover = id; Invalidate(); } }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (hover != "") { hover = ""; Invalidate(); } }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (e.X < Side) return;
            (smooth ?? (smooth = new SmoothScroll(this, () => scroll, v => scroll = (int)Math.Round(v), () => content - (ClientSize.Height - Top_), () => ClientSize.Height - Top_,
                () => { bar.Poke(); ScrollFrame(); }))).Wheel(e.Delta, S * 0.6f);
        }
        protected override bool ProcessCmdKey(ref Message msg, Keys keys)
        {
            if (keys == (Keys.Control | Keys.W)) { Close(); return true; }
            if (keys == Keys.F5) { Load_(page, true); return true; }
            return base.ProcessCmdKey(ref msg, keys);
        }

        // ---------- painting ----------
        static Color Wash(int light, int dark) { return Theme.Light ? Color.FromArgb(light, 0, 0, 0) : Color.FromArgb(dark, 255, 255, 255); }
        static void Pill(Graphics g, Rectangle r, Color c, float radius) { using (GraphicsPath p = Round(r, radius)) using (var b = new SolidBrush(c)) g.FillPath(b, p); }
        void Hit(string id, Rectangle r, Action run) { hots.Add(new Hot { Id = id, R = r, Run = run }); }

        protected override void OnPaint(PaintEventArgs e) { if (PaintFilm(e.Graphics)) return; DropFilm(); Draw(e.Graphics); PaintCross(e.Graphics); FilmSoon(); }

        void Draw(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Back);
            hots.Clear();
            int w = ClientSize.Width, h = filming ? filmHeight : ClientSize.Height;
            Color soft = Theme.Light ? Color.FromArgb(120, 120, 126) : Color.FromArgb(150, 150, 156);
            using (var pen = new Pen(Wash(24, 28))) g.DrawLine(pen, Side, 0, Side, h);
            for (int i = 0; i < pages.Length; i++)
            {
                int n = i;
                var r = new Rectangle(P(10), P(14) + i * P(38), Side - P(20), P(34));
                if (page == i) Pill(g, r, Accent, P(8)); else if (hover == "p" + i) Pill(g, r, Wash(14, 20), P(8));
                var chip = new Rectangle(r.X + P(7), r.Y + P(5), P(24), P(24));
                Pill(g, chip, tints[i], P(6));
                Glyph(g, i, new RectangleF(chip.X + P(4), chip.Y + P(4), P(16), P(16)), Color.White, 1.6f * S);
                Say(g, pages[i], Typography.Body(), page == i ? Color.White : Ink, new Rectangle(r.X + P(39), r.Y, r.Width - P(41), r.Height));
                Hit("p" + i, r, () => Go(n));
            }

            int x = Side + P(22), right = w - P(22);
            using (Font big = Typography.Pixel(24 * S, FontStyle.Bold, pages[page]))
            using (var b = new SolidBrush(Ink)) g.DrawStringAA(pages[page], big, b, x - P(4), P(12));
            if (status.Length > 0) Say(g, status, Typography.Secondary(), soft, new Rectangle(x, P(44), right - x, P(20)));

            List<Item> items = WithGhosts(Build());
            g.SetClip(new Rectangle(Side + 1, Top_, w - Side - 1, h - Top_), CombineMode.Intersect);
            int y = Top_ + P(4) - scroll + (rubber == null ? 0 : rubber.Offset), start = y;
            for (int i = 0; i < items.Count; i++)
            {
                Item it = items[i];
                if (it.Head) { Say(g, it.Title, Typography.Label(), soft, new Rectangle(x, y + P(8), right - x, P(22))); y += P(34); continue; }
                int high = it.Donut ? P(190) : it.Bar >= 0 ? P(66) : P(52);
                var row = new Rectangle(x - P(8), y, right - x + P(16), high);
                y += (int)((high + P(4)) * (1 - it.Gone * it.Gone));
                if (row.Bottom < Top_ || row.Y > h) continue;
                if (it.Gone > 0)
                {
                    // leaving: squeezed and faded, never clickable
                    row.Height = Math.Max(1, (int)(high * (1 - it.Gone * it.Gone)));
                    Pill(g, row, Wash((int)(8 * (1 - it.Gone)), (int)(12 * (1 - it.Gone))), P(10));
                    if (row.Height > P(24)) Say(g, it.Title, Typography.Body(), Color.FromArgb(soft.R, soft.G, soft.B), new Rectangle(row.X + P(14), row.Y, row.Width - P(28), row.Height));
                    continue;
                }
                Pill(g, row, Wash(8, 12), P(10));
                if (it.Fresh && !it.Donut) freshRows.Add(row);
                if (it.Donut) { PaintDonut(g, row, soft, it.Drive, it.Parts); if (it.Fresh) Veil(g, row); continue; }
                bool live = row.Y + P(26) > Top_;
                int left = row.X + P(14), end = row.Right - P(12), mid = row.Y + P(26);
                if (it.Check != null)
                {
                    var box = new Rectangle(left, mid - P(8), P(16), P(16));
                    if (it.Check == true)
                    {
                        Pill(g, box, Accent, P(4));
                        using (var pen = new Pen(Color.White, 1.8f * S) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawLines(pen, new[] { new Point(box.X + P(4), box.Y + P(8)), new Point(box.X + P(7), box.Y + P(11)), new Point(box.X + P(12), box.Y + P(5)) });
                    }
                    else using (GraphicsPath p = Round(box, P(4))) using (var pen = new Pen(soft, 1.2f * S)) g.DrawPath(pen, p);
                    left += P(28);
                    if (live) Hit("c" + i, row, it.Flip);
                }
                if (it.Switch != null)
                {
                    var track = new Rectangle(end - P(38), mid - P(11), P(38), P(22));
                    Pill(g, track, it.Switch == true ? Color.FromArgb(52, 199, 89) : Wash(40, 60), P(11));
                    using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, it.Switch == true ? track.Right - P(20) : track.X + P(2), track.Y + P(2), P(18), P(18));
                    if (live) Hit("s" + i, track, it.Flip);
                    end = track.X - P(10);
                }
                foreach (var button in new[] { new { Label = it.Second, Run = it.Run2 }, new { Label = it.Button, Run = it.Run } })
                {
                    if (button.Label == null) continue;
                    int wide = TextRenderer.MeasureText(button.Label, Typography.Secondary()).Width + P(18);
                    var r = new Rectangle(end - wide, mid - P(13), wide, P(26));
                    bool main = button.Label == "Boost" || button.Label == "Clean" || button.Label == "Remove";
                    string id = "b" + i + button.Label;
                    Pill(g, r, main ? Accent : Wash(hover == id ? 34 : 20, hover == id ? 52 : 34), P(13));
                    Say(g, button.Label, Typography.Secondary(), main ? Color.White : Ink, r, TextFormatFlags.HorizontalCenter);
                    if (live) Hit(id, r, button.Run);
                    end = r.X - P(8);
                }
                if (it.Value != null)
                {
                    int wide = Math.Min(P(220), TextRenderer.MeasureText(it.Value, Typography.Secondary()).Width + P(6));
                    Say(g, it.Value, Typography.Secondary(), it.Warn ? Color.FromArgb(255, 105, 60) : soft, new Rectangle(end - wide, mid - P(13), wide, P(26)), TextFormatFlags.Right);
                    end -= wide + P(8);
                }
                bool two = !string.IsNullOrEmpty(it.Sub);
                Say(g, it.Title, Typography.Body(), Ink, new Rectangle(left, row.Y + (two ? P(6) : P(14)), end - left, P(22)));
                if (two) Say(g, it.Sub, Typography.Secondary(), it.Warn && it.Value == null && !it.Sweep ? Color.FromArgb(255, 105, 60) : soft, new Rectangle(left, row.Y + P(28), end - left, P(18)));
                if (it.Bar >= 0)
                {
                    var track = new Rectangle(left, row.Y + P(52), row.Right - P(14) - left, P(6));
                    Pill(g, track, Wash(24, 36), P(3));
                    Pill(g, new Rectangle(track.X, track.Y, Math.Max(P(6), (int)(track.Width * Math.Min(1, it.Bar))), track.Height), it.Warn ? Color.FromArgb(255, 105, 60) : Accent, P(3));
                }
            }
            foreach (var fresh in freshRows) Veil(g, fresh);
            freshRows.Clear();
            content = y - start + P(12);
            if (items.Count == 0) Say(g, working ? status : "Loading…", Typography.Body(), soft, new Rectangle(Side, h / 2 - P(15), w - Side, P(30)), TextFormatFlags.HorizontalCenter);
            g.ResetClip();
            PaintRun(g, soft);
            PaintPress(g);
            int most = Math.Max(0, content - (h - Top_));
            if (filming) return;
            if (scroll > most && (smooth == null || !smooth.Active)) { scroll = most; Invalidate(); }
            bar.Sync();
        }

        // "--test-profile <dir> --pcmanager-shot <out>": every page's real data drawn off screen. Reads only.
        public static int Shot(string outDir)
        {
            try
            {
                Typography.Configure(AppPaths.Config); Theme.Refresh(); Motion.Refresh();
                Directory.CreateDirectory(outDir);
                var report = new List<string>();
                using (var f = new PCManagerApp())
                {
                    IntPtr made = f.Handle;
                    f.junk = Measured(null); f.large = PcData.LargeFiles(); f.startup = PcData.Startup(); f.browser = PcData.Browser();
                    f.senders = PcData.Senders(); f.security = PcData.Security(); f.updates = PcData.Updates();
                    f.procs = f.sampler.Sample(); Thread.Sleep(500); f.procs = f.sampler.Sample();
                    f.unplayed = PcData.UnplayedGames(); f.map = new PcMap { Root = new PcDir { Path = Path.GetDirectoryName(Path.GetFullPath(outDir)) } }; PcData.ScanMap(f.map); f.at = f.map.Root;
                    f.apps = PcBloat.List(); f.heavy = PcGame.HeavyApps(); f.donut.Start(); StorageCategories.Want();
                    var scan = new PcScan { Root = @"C:\" }; PcData.ScanDrive(scan); f.disk = scan; f.cleanable[scan.Root] = true;
                    var other = new PcScan { Root = @"D:\" }; PcData.ScanDrive(other); report.Add("scan D: " + other.Seen + " files" + (other.Partial ? " (stopped at limit)" : "") + "; " + string.Join(", ", other.Groups.Select(x => x.Name + " " + Size_(x.Bytes)).ToArray()) + "; large " + other.Large.Count);
                    report.Add("scan C: " + scan.Seen + " files" + (scan.Partial ? " (stopped at limit)" : "") + "; " + string.Join(", ", scan.Groups.Select(x => x.Name + " " + Size_(x.Bytes)).ToArray()) + "; large " + scan.Large.Count);
                    report.Add("removable apps: " + string.Join(", ", f.apps.Select(a => a.Name + " " + Size_(a.Bytes)).ToArray()));
                    report.Add("cleanup kinds: " + string.Join(", ", f.junk.Select(j => j.Name + (j.Admin ? " [admin]" : "") + " " + Size_(j.Bytes)).ToArray()));
                    Volumes.Want(); Thread.Sleep(2000);
                    for (int i = 0; i < pages.Length; i++)
                    {
                        f.page = i;
                        using (var b = new Bitmap(f.ClientSize.Width, f.ClientSize.Height))
                        using (var g = Graphics.FromImage(b)) { f.Draw(g); b.Save(Path.Combine(outDir, "page" + i + ".png"), ImageFormat.Png); }
                        report.Add(pages[i] + ": " + f.Build().Count + " rows");
                    }
                // the progress card, on made-up steps: nothing is run
                    f.page = 0;
                    f.run = new Run { Title = "Boosting…", Ring = 0.55 };
                    Thread.Sleep(600);
                    f.run.Steps.Add(new Step { Name = "Temporary files", State = 2, Bytes = 734003200 });
                    f.run.Steps.Add(new Step { Name = "Windows temporary files", State = 1 });
                    f.run.Steps.Add(new Step { Name = "Memory" });
                    using (var b = new Bitmap(f.ClientSize.Width, f.ClientSize.Height))
                    using (var g = Graphics.FromImage(b)) { f.Draw(g); b.Save(Path.Combine(outDir, "progress.png"), ImageFormat.Png); }
                    f.run = null;
                }
                using (Bitmap icon = AppIcon(256)) icon.Save(Path.Combine(outDir, "icon.png"), ImageFormat.Png);
                using (var b = new Bitmap(860, 360))
                using (var g = Graphics.FromImage(b))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Color.Black);
                    int at = 10, n = 0;
                    foreach (var z in new[] { new Size(156, 156), new Size(328, 156), new Size(328, 328) })
                    {
                        var state = g.Save(); g.TranslateTransform(at, 10);
                        using (var back = new SolidBrush(Color.FromArgb(40, 40, 44))) g.FillRectangle(back, 0, 0, z.Width, z.Height);
                        DeskArt.PcTile(g, new RectangleF(0, 0, z.Width, z.Height), n++, new List<KeyValuePair<RectangleF, Action>>());
                        g.Restore(state); at += z.Width + 12;
                    }
                    b.Save(Path.Combine(outDir, "widget.png"), ImageFormat.Png);
                }

                // cleanup, on a folder made for the test: old files go, new ones stay
                string dir = Path.Combine(outDir, "junk");
                Directory.CreateDirectory(dir);
                string old = Path.Combine(dir, "old.tmp"), fresh = Path.Combine(dir, "new.tmp");
                File.WriteAllText(old, "12345"); File.WriteAllText(fresh, "1");
                string photo = Path.Combine(dir, "photo.jpg"); File.WriteAllText(photo, "123"); File.SetCreationTimeUtc(photo, DateTime.UtcNow.AddDays(-3)); File.SetLastWriteTimeUtc(photo, DateTime.UtcNow.AddDays(-3));
                File.SetCreationTimeUtc(old, DateTime.UtcNow.AddDays(-3)); File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-3));
                long freed = PcData.Clean(new PcJunk { Folders = new[] { dir }, MinAgeHours = 24 });
                report.Add("clean: " + (freed == 5 && !File.Exists(old) && File.Exists(fresh) && File.Exists(photo) ? "ok" : "FAILED"));
                report.Add("memory freed: " + Size_(PcData.FreeMemory()));
                File.WriteAllLines(Path.Combine(outDir, "report.txt"), report);
                return 0;
            }
            catch (Exception ex) { Directory.CreateDirectory(outDir); File.WriteAllText(Path.Combine(outDir, "report.txt"), ex.ToString()); return 1; }
        }
    }
}
