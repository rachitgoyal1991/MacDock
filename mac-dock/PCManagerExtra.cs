// PC Manager's moving parts: the progress ring for Boost, Free Up, cleanup and removal, rows that shrink away,
// the storage donut, Recommended Cleanup and the Debloater page.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace MacDock
{
    sealed partial class PCManagerApp
    {
        // ---------- a job in steps, off the UI thread ----------
        sealed class Step
        {
            public string Name, Result;
            public Func<Step, long> Work;
            public volatile int State; // 0 waiting, 1 running, 2 done, 3 failed
            public double Part;
            public long Bytes;
        }
        sealed class Run
        {
            public string Title, Summary;
            public List<Step> Steps = new List<Step>();
            public Stopwatch Done, Finished;
            public readonly Stopwatch Clock = Stopwatch.StartNew();
            public double Ring;
        }

        Run run;
        VsyncDriver motion;
        readonly Stopwatch donut = new Stopwatch();
        readonly List<string> removed = new List<string>(); // this window's log
        const double Stays = 5, Fades = 0.6, Leaves = 0.35;

        void Animate() { if (motion == null) { if (!IsHandleCreated) return; motion = new VsyncDriver(this, Step_); } motion.Wake(); }

        void Step_()
        {
            bool more = false;
            if (run != null)
            {
                double goal = run.Steps.Sum(s => s.State >= 2 ? 1.0 : s.State == 1 ? Math.Min(0.95, s.Part) : 0) / run.Steps.Count;
                // never faster than MinShow, so a small clean is still seen
                run.Ring += (Math.Min(goal, run.Clock.Elapsed.TotalSeconds / MinShow) - run.Ring) * 0.2;
                if (run.Finished == null && run.Done != null && run.Clock.Elapsed.TotalSeconds >= MinShow) { run.Finished = Stopwatch.StartNew(); run.Ring = 1; }
                if (run.Finished != null && run.Finished.Elapsed.TotalSeconds > Stays) run = null; else more = true;
            }
            if (ghosts.Count > 0) more = true;
            if ((page == 0 || page == 1) && donut.IsRunning && donut.Elapsed.TotalSeconds < 0.8) more = true;
            if (!more && motion != null) motion.Sleep();
            if (motion != null) motion.Limit = WindowState == FormWindowState.Minimized ? 4 : 0; // otherwise every refresh // minimized: keep time, not frames
            Invalidate();
        }

        bool Busy { get { return working || run != null && run.Done == null; } }

        // done: the summary line, from the bytes of all steps
        void Start(string title, Func<long, string> done, IEnumerable<Step> steps, Action after = null)
        {
            if (Busy) return;
            var r = new Run { Title = title, Steps = steps.ToList() };
            if (r.Steps.Count == 0) return;
            run = r; status = ""; PcData.Current = null;
            Animate();
            ThreadPool.QueueUserWorkItem(_ =>
            {
                foreach (Step s in r.Steps)
                {
                    s.State = 1;
                    try { s.Bytes = s.Work(s); s.State = s.State == 3 ? 3 : 2; }
                    catch (Exception ex) { Program.Log(ex); s.Result = ex.Message; s.State = 3; }
                }
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        r.Summary = done(r.Steps.Sum(s => s.Bytes));
                        r.Done = Stopwatch.StartNew();
                        foreach (Step s in r.Steps)
                            removed.Insert(0, DateTime.Now.ToString("HH:mm") + "  " + s.Name + "  ·  " + (s.Result ?? Size_(s.Bytes)));
                        if (after != null) after();
                        Animate();
                    }));
                }
                catch (InvalidOperationException) { } // the window has gone
            });
        }

        Step CleanStep(PcJunk j)
        {
            return new Step
            {
                Name = j.Name,
                Work = s =>
                {
                    long had = j.Bytes; int files = Math.Max(1, j.Files), n = 0;
                    long freed = PcData.Clean(j, size => { n++; s.Part = (double)n / files; j.Bytes = Math.Max(0, had -= size); s.Bytes += size; });
                    PcData.Measure(j);
                    return freed;
                }
            };
        }

        Step MemoryStep() { return new Step { Name = "Memory", Work = s => PcData.FreeMemory() }; }

        // The big cleaning animation: papers fly into a bin inside the ring, then the ring turns green with a tick.
        const double MinShow = 2.6;

        void PaintRun(Graphics g, Color soft)
        {
            if (run == null) return;
            double t = run.Clock.Elapsed.TotalSeconds, age = run.Finished == null ? 0 : run.Finished.Elapsed.TotalSeconds;
            bool over = run.Finished != null;
            double appear = Math.Min(1, t / 0.22);
            int a = (int)(255 * Math.Max(0, Math.Min(appear, (Stays - age) / Fades)));
            if (a <= 0) return;
            var area = new Rectangle(Side + 1, 0, ClientSize.Width - Side - 1, ClientSize.Height);
            using (var b = new SolidBrush(Color.FromArgb(a * 190 / 255, Back))) g.FillRectangle(b, area);
            int lines = Math.Min(6, run.Steps.Count), wide = Math.Min(P(380), area.Width - P(24)), high = P(268) + lines * P(20);
            var box = new Rectangle(area.X + (area.Width - wide) / 2, Math.Max(P(8), (area.Height - high) / 2) + (int)((1 - appear) * P(16)), wide, high);
            using (GraphicsPath p = Round(box, P(18)))
            {
                using (var b = new SolidBrush(Color.FromArgb(a, Theme.Light ? Color.White : Color.FromArgb(46, 46, 50)))) g.FillPath(b, p);
                using (var pen = new Pen(Color.FromArgb(a * 40 / 255, Theme.Light ? Color.Black : Color.White))) g.DrawPath(pen, p);
            }
            float cx = box.X + wide / 2f, cy = box.Y + P(94), rad = P(68);
            Color green = Color.FromArgb(52, 199, 89), ink = Color.FromArgb(a, Ink), faint = Color.FromArgb(a, soft);
            var ring = new RectangleF(cx - rad, cy - rad, rad * 2, rad * 2);
            using (var pen = new Pen(Color.FromArgb(a * 45 / 255, soft), 7 * S)) g.DrawEllipse(pen, ring);
            using (var pen = new Pen(Color.FromArgb(a, over ? green : Accent), 7 * S) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawArc(pen, ring, -90, (float)(360 * (over ? 1 : run.Ring)) + 0.1f);
            if (!over)
            {
                // papers spiral in from the ring and shrink into the bin
                for (int i = 0; i < 6; i++)
                {
                    double k = (t * 0.9 + i / 6.0) % 1.0, angle = i * 1.9 + k * 1.4, dist = rad * 0.86 * (1 - k * k);
                    float px = cx + (float)(Math.Cos(angle) * dist), py = cy + (float)(Math.Sin(angle) * dist), size = (float)(P(16) * (1 - 0.75 * k));
                    int fade = (int)(a * Math.Min(1, Math.Min(k * 5, (1 - k) * 4)));
                    var state = g.Save();
                    g.TranslateTransform(px, py); g.RotateTransform((float)(k * 160 - 40 + i * 25));
                    using (GraphicsPath paper = Round(new RectangleF(-size * 0.4f, -size / 2, size * 0.8f, size), size * 0.14f))
                    {
                        using (var b = new SolidBrush(Color.FromArgb(fade, Theme.Light ? Color.FromArgb(235, 242, 255) : Color.FromArgb(225, 235, 250)))) g.FillPath(b, paper);
                        using (var pen = new Pen(Color.FromArgb(fade, Accent), 1.2f * S)) g.DrawPath(pen, paper);
                    }
                    g.Restore(state);
                }
            }
            float u = S;
            if (!over)
            {
                float shake = (float)(Math.Sin(t * 22) * 1.2 * u);
                using (var pen = new Pen(ink, 3 * u) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                {
                    g.DrawLines(pen, new[] { new PointF(cx - 16 * u + shake, cy - 10 * u), new PointF(cx - 12 * u + shake, cy + 24 * u), new PointF(cx + 12 * u + shake, cy + 24 * u), new PointF(cx + 16 * u + shake, cy - 10 * u) });
                    for (int i = -1; i <= 1; i++) g.DrawLine(pen, cx + i * 7 * u + shake, cy - 1 * u, cx + i * 6 * u + shake, cy + 15 * u);
                    var state = g.Save(); // the lid, lifted on its hinge
                    g.TranslateTransform(cx - 20 * u, cy - 15 * u); g.RotateTransform((float)(-22 - Math.Sin(t * 7) * 10));
                    g.DrawLine(pen, 0, 0, 40 * u, 0);
                    g.DrawLines(pen, new[] { new PointF(13 * u, 0), new PointF(14 * u, -7 * u), new PointF(26 * u, -7 * u), new PointF(27 * u, 0) });
                    g.Restore(state);
                }
            }
            else
            {
                double k = Math.Min(1, age / 0.35);
                var from = new PointF(cx - 26 * u, cy + 2 * u); var mid = new PointF(cx - 8 * u, cy + 20 * u); var to = new PointF(cx + 28 * u, cy - 18 * u);
                using (var pen = new Pen(Color.FromArgb(a, green), 8 * u) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                {
                    float first = (float)Math.Min(1, k / 0.4), second = (float)Math.Max(0, (k - 0.4) / 0.6);
                    g.DrawLine(pen, from, new PointF(from.X + (mid.X - from.X) * first, from.Y + (mid.Y - from.Y) * first));
                    if (second > 0) g.DrawLines(pen, new[] { from, mid, new PointF(mid.X + (to.X - mid.X) * second, mid.Y + (to.Y - mid.Y) * second) });
                }
            }
            using (var one = new StringFormat { Alignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
            using (var strong = new SolidBrush(ink))
            using (var weak = new SolidBrush(faint))
            {
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                long sofar = run.Steps.Sum(s => s.Bytes);
                string title = over ? run.Summary : run.Title + "  " + (int)(run.Ring * 100) + "%";
                string under = over ? "Click to close" : sofar > 0 ? Size_(sofar) + " freed" + (PcData.Current == null ? "" : "  ·  " + PcData.Current) : run.Steps.Where(s => s.State == 1).Select(s => s.Name).FirstOrDefault() ?? "Finishing…";
                g.DrawStringAA(Typography.Safe(title), over ? Typography.Body() : Typography.Heading(), strong, new RectangleF(box.X + P(12), box.Y + P(174), wide - P(24), P(26)), one);
                g.DrawStringAA(Typography.Safe(under), Typography.Secondary(), weak, new RectangleF(box.X + P(20), box.Y + P(202), wide - P(40), P(22)), one);
                using (var near = new StringFormat(one) { Alignment = StringAlignment.Near })
                using (var far = new StringFormat(one) { Alignment = StringAlignment.Far })
                    for (int i = 0; i < lines; i++)
                    {
                        Step s = run.Steps[i];
                        string right = s.State == 0 ? "Waiting" : s.State == 1 ? "Working…" : s.Result ?? Size_(s.Bytes);
                        var line = new RectangleF(box.X + P(24), box.Y + P(244) + i * P(20), wide - P(48), P(20));
                        g.DrawStringAA(Typography.Safe(s.Name), Typography.Secondary(), s.State == 1 ? strong : weak, new RectangleF(line.X, line.Y, line.Width * 0.62f, line.Height), near);
                        g.DrawStringAA(Typography.Safe(right), Typography.Secondary(), weak, new RectangleF(line.X + line.Width * 0.62f, line.Y, line.Width * 0.38f, line.Height), far);
                    }
            }
        }

        // ---------- rows that leave: they shrink and fade, then the list closes up ----------
        sealed class Ghost { public Item Row; public int At; public Stopwatch Since; }
        readonly List<Ghost> ghosts = new List<Ghost>();
        List<Item> shown = new List<Item>();
        int shownPage = -1;

        List<Item> WithGhosts(List<Item> now)
        {
            if (shownPage != page) { ghosts.Clear(); shownPage = page; }
            else
            {
                var keys = new HashSet<string>(now.Where(i => i.Key != null).Select(i => i.Key));
                for (int i = 0; i < shown.Count; i++)
                    if (shown[i].Key != null && !keys.Contains(shown[i].Key) && Motion.Scale > 0) { ghosts.Add(new Ghost { Row = shown[i], At = i, Since = Stopwatch.StartNew() }); Animate(); }
            }
            shown = now;
            ghosts.RemoveAll(x => x.Since.Elapsed.TotalSeconds >= Leaves);
            var all = new List<Item>(now);
            foreach (Ghost x in ghosts.OrderBy(v => v.At))
            {
                Item copy = x.Row.Copy();
                copy.Gone = Math.Min(1, x.Since.Elapsed.TotalSeconds / Leaves);
                all.Insert(Math.Min(x.At, all.Count), copy);
            }
            return all;
        }

        // ---------- storage donut ----------
        static readonly Color[] slices = { Color.FromArgb(255, 69, 58), Color.FromArgb(255, 159, 10), Color.FromArgb(175, 82, 222), Color.FromArgb(142, 142, 147), Color.FromArgb(10, 132, 255) };

        void PaintDonut(Graphics g, Rectangle row, Color soft, VolumeRow drive, List<Tuple<string, long>> found)
        {
            VolumeRow sys = drive ?? Volumes.Rows.FirstOrDefault(v => v.System);
            if (sys == null || sys.Total <= 0) { Say(g, "Reading drives…", Typography.Secondary(), soft, row, TextFormatFlags.HorizontalCenter); return; }
            long[] known = found == null ? StorageCategories.Sizes : null;
            var parts = new List<Tuple<string, long, Color>>();
            long counted = 0;
            if (known != null)
                for (int i = 0; i < known.Length; i++)
                {
                    long v = Math.Max(0, Math.Min(known[i], sys.Used - counted));
                    parts.Add(Tuple.Create(StorageCategories.Names[i], v, slices[i])); counted += v;
                }
            if (found != null) for (int i = 0; i < found.Count; i++) parts.Add(Tuple.Create(found[i].Item1, found[i].Item2, slices[i % slices.Length]));
            else parts.Add(Tuple.Create(known == null ? "Used" : "Other", Math.Max(0, sys.Used - counted), slices[4]));
            double t = Math.Min(1, donut.Elapsed.TotalSeconds / 0.7), grow = 1 - Math.Pow(1 - t, 3);
            int d = row.Height - P(36);
            var ring = new Rectangle(row.X + P(22), row.Y + P(18), d, d);
            using (var pen = new Pen(Wash(24, 36), P(18))) g.DrawEllipse(pen, ring);
            float at = -90;
            foreach (var part in parts)
            {
                float sweep = (float)(360.0 * part.Item2 / sys.Total * grow);
                if (sweep > 0.2f) using (var pen = new Pen(part.Item3, P(18))) g.DrawArc(pen, ring, at, sweep);
                at += sweep;
            }
            Say(g, Size_(sys.Free), Typography.Heading(), Ink, new Rectangle(ring.X, ring.Y + d / 2 - P(20), d, P(22)), TextFormatFlags.HorizontalCenter);
            Say(g, "free", Typography.Secondary(), soft, new Rectangle(ring.X, ring.Y + d / 2 + P(2), d, P(18)), TextFormatFlags.HorizontalCenter);
            int x = ring.Right + P(36), y = row.Y + P(18), right = row.Right - P(18);
            Say(g, sys.Title + "  ·  " + Size_(sys.Used) + " of " + Size_(sys.Total) + " used", Typography.Body(), Ink, new Rectangle(x, y, right - x, P(22)));
            y += P(28);
            foreach (var part in parts)
            {
                using (var b = new SolidBrush(part.Item3)) g.FillEllipse(b, x, y + P(5), P(10), P(10));
                Say(g, part.Item1, Typography.Secondary(), Ink, new Rectangle(x + P(18), y, P(120), P(20)));
                Say(g, Size_(part.Item2), Typography.Secondary(), soft, new Rectangle(right - P(100), y, P(100), P(20)), TextFormatFlags.Right);
                y += P(21);
            }
        }

        // ---------- Recommended Cleanup ----------
        void AddRecommended(List<Item> l)
        {
            if (junk == null) return;
            List<PcJunk> worth = junk.Where(j => j.Recommended && j.Bytes > 0).ToList();
            l.Add(Head("Recommended cleanup"));
            if (worth.Count == 0) { l.Add(new Item { Title = "Nothing to clean right now" }); return; }
            foreach (PcJunk each in worth)
            {
                PcJunk j = each;
                l.Add(new Item { Key = "r" + j.Name, Title = j.Name, Sub = j.Note, Value = Size_(j.Bytes), Button = "Clean", Run = () => CleanThese(new List<PcJunk> { j }) });
            }
        }

        void CleanThese(List<PcJunk> picked)
        {
            if (Busy || picked.Count == 0) return;
            string text = string.Join(", ", picked.Select(j => j.Name + " (" + Size_(j.Bytes) + ")").ToArray()) + ".";
            if (picked.Any(j => j.ToBin)) text += " Downloads older than 30 days go to the Recycle Bin; any too big for it stay where they are.";
            if (picked.Any(j => !j.ToBin && !j.Bin)) text += " Caches and temporary files are deleted for good.";
            if (picked.Any(j => j.Bin)) text += " The Recycle Bin is emptied: this can't be undone.";
            if (picked.Any(j => j.Ai)) text += " AI app leftovers do not go to the Recycle Bin and can't be restored. Chats, sign-ins, memory and models are kept.";
            if (picked.Any(j => j.YourCall)) text += " The Your call items are deleted for good too.";
            if (!Sure("Clean " + Size_(picked.Sum(j => j.Bytes)) + "?", text, "Clean")) return;
            // emptying the bin goes first, so what this run moves there stays recoverable
            Start("Cleaning…", total => "Freed " + Size_(total) + (picked.Any(j => j.ToBin) ? ". Files in use or too big for the Recycle Bin were left." : ". Files in use were left."), picked.OrderByDescending(j => j.Bin).Select(CleanStep), () => Work(null, () => junk = Measured(junk)));
        }

        // ---------- Debloater ----------
        List<PcApp> apps;

        void AddDebloat(List<Item> l)
        {
            if (apps == null) return;
            List<PcApp> picked = apps.Where(a => a.Picked).ToList();
            l.Add(new Item { Title = picked.Count + " selected  ·  " + Size_(picked.Sum(a => a.Bytes)), Sub = "Your account only. All users would need an administrator", Button = "Remove", Run = () => RemoveApps(picked) });
            foreach (bool recommended in new[] { true, false })
            {
                if (!apps.Any(a => a.Recommended == recommended)) continue;
                l.Add(Head(recommended ? "Recommended to remove" : "Optional: keep if you use them"));
                foreach (PcApp each in apps.Where(a => a.Recommended == recommended))
                {
                    PcApp a = each;
                    l.Add(new Item { Key = "a" + a.FullName, Title = a.Name, Sub = a.Category, Value = a.Bytes > 0 ? Size_(a.Bytes) : "Size unknown", Check = a.Picked, Flip = () => { if (!Busy) { a.Picked = !a.Picked; Invalidate(); } } });
                }
            }
            if (removed.Count > 0)
            {
                l.Add(Head("Log"));
                foreach (string line in removed.Take(20)) l.Add(new Item { Title = line });
            }
        }

        void RemoveApps(List<PcApp> picked)
        {
            if (Busy || picked.Count == 0) return;
            string names = string.Join(", ", picked.Take(8).Select(a => a.Name).ToArray()) + (picked.Count > 8 ? " and " + (picked.Count - 8) + " more" : "");
            if (!Sure("Remove " + picked.Count + (picked.Count == 1 ? " app?" : " apps?"), names + " (" + Size_(picked.Sum(a => a.Bytes)) + "). Their data on this PC is deleted. Reinstall from Microsoft Store.", "Remove")) return;
            var steps = picked.Select(a => new Step
            {
                Name = a.Name,
                Work = s =>
                {
                    string why = PcBloat.Remove(a, part => s.Part = part);
                    if (why != null) { s.Result = "Not removed"; s.State = 3; Program.Log("PC Manager remove " + a.FullName + ": " + why); return 0; }
                    s.Result = "Removed";
                    return a.Bytes;
                }
            }).ToList();
            Start("Removing apps…", total => "Removed " + steps.Count(s => s.State == 2) + " of " + steps.Count + " (" + Size_(total) + ")", steps, () => Work(null, () => apps = PcBloat.List()));
        }
    }
}
