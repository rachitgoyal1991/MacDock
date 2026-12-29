// The Calendar app, laid out like macOS Calendar (day, week, month, year), over the same events the Calendar widgets and
// the Island show: LocalEvents (calendar-events.json) can be edited; subscribed and Outlook events are read only.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace MacDock
{
    sealed class CalendarApp : MacWindow
    {
        public const string Target = ShellIcons.AppsFolderPrefix + "macdock:calendar";
        public static bool Enabled { get { return SetCfg.GetBool("calendar-app", true); } }

        static CalendarApp inst;
        public static void OpenWindow()
        {
            if (!Enabled) return;
            if (inst == null || inst.IsDisposed) inst = new CalendarApp();
            if (!inst.Visible) inst.Show();
            if (inst.WindowState == FormWindowState.Minimized) inst.WindowState = FormWindowState.Normal;
            WinUtil.Focus(inst.Handle);
        }

        public static Bitmap AppIcon(int size)
        {
            var b = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(b))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                float m = size * 0.08f, w = size - 2 * m;
                using (GraphicsPath p = Layered.RoundedRect(new RectangleF(m, m, w, w), w * 0.23f)) g.FillPath(Brushes.White, p);
                string month = DateTime.Today.ToString("MMM", CultureInfo.InvariantCulture).ToUpperInvariant(), day = DateTime.Today.Day.ToString();
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip })
                using (Font small = Typography.Pixel(w * 0.18f, FontStyle.Bold, month))
                using (Font big = Typography.Pixel(w * 0.48f, FontStyle.Regular, day))
                using (var red = new SolidBrush(Color.FromArgb(255, 59, 48)))
                using (var black = new SolidBrush(Color.FromArgb(30, 30, 32)))
                {
                    g.DrawStringAA(month, small, red, new RectangleF(m, m + w * 0.08f, w, w * 0.24f), sf);
                    g.DrawStringAA(day, big, black, new RectangleF(m, m + w * 0.3f, w, w * 0.64f), sf);
                }
            }
            return b;
        }

        // ---------- state ----------
        sealed class Hot { public Rectangle R; public string Id; public Action Click, Double, Menu; public CalEvent Event; public DateTime Day; }
        static readonly string[] views = { "Day", "Week", "Month", "Year" };
        static readonly string[] sourceNames = { "Subscribed", "calendar.ics", "Outlook", "On This PC" };
        static readonly Color[] sourceColors = { Color.FromArgb(175, 82, 222), Color.FromArgb(52, 199, 89), Color.FromArgb(0, 122, 255), Color.FromArgb(255, 149, 0) };
        static readonly Color Red = Color.FromArgb(255, 69, 58);
        int view = 2;
        DateTime day = DateTime.Today;      // the selected day
        readonly bool[] shown = { true, true, true, true };
        bool showHolidays = true;
        List<CalEvent> events = new List<CalEvent>();
        DateTime loadedFrom, loadedTo;
        int loading, ticks, wheel;
        string hover = "", picked;
        readonly List<Hot> hots = new List<Hot>();
        readonly TextBox search = new TextBox { BorderStyle = BorderStyle.None };
        readonly System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer { Interval = 2000 };
        float hourScroll = -1;
        SmoothScroll smooth;
        Hot dragged; Point pressedAt; bool dragging, resizing;
        LocalEvent clipboard;
        OverlayScrollbar bar;
        Rectangle Hours { get { Rectangle b = Body; return view < 2 ? new Rectangle(b.X, b.Y + P(54), b.Width, Math.Max(0, b.Height - P(54))) : Rectangle.Empty; } }

        // the inspector: macOS's event popover, docked on the right
        LocalEvent editing;
        bool isNew;
        readonly TextBox[] fields = { Box(), Box(), Box(), Box(), Box() }; // title, location, starts, ends, notes
        static TextBox Box() { return new TextBox { BorderStyle = BorderStyle.None, Visible = false }; }
        static readonly string[] fieldNames = { "Title", "Location", "Starts", "Ends", "Notes" };

        int Side { get { return P(200); } }
        int Pane { get { return editing == null ? 0 : P(270); } }
        int Bar { get { return P(92); } }
        Rectangle Body { get { return new Rectangle(Side, Bar, Math.Max(P(100), ClientSize.Width - Side - Pane), Math.Max(P(100), ClientSize.Height - Bar)); } }

        CalendarApp() : base(Target)
        {
            Text = "Calendar";
            AutoScaleMode = AutoScaleMode.None;
            MinimumSize = new Size(P(900), P(560));
            Size = new Size(P(1100), P(700));
            search.Font = Typography.Secondary();
            Controls.Add(search);
            SearchCaret.Attach(search); for (int i = 0; i < 4; i++) SearchCaret.Attach(fields[i]);
            search.TextChanged += (s, e) => Invalidate();
            foreach (TextBox f in fields) { f.Font = Typography.Secondary(); Controls.Add(f); }
            fields[4].Multiline = true;
            bar = Scroller(() => 24 * P(48), () => Hours.Height, () => (int)Math.Max(0, hourScroll), v => hourScroll = v);
            Reskin(); Arrange();
            CalendarFeed.Ensure();
            Load_();
            tick.Tick += (s, e) => { if (++ticks % 5 == 0) Load_(); else Invalidate(); };
            tick.Start();
        }

        protected override void Reskin()
        {
            foreach (TextBox t in fields.Concat(new[] { search }))
            {
                t.BackColor = Theme.Light ? Color.FromArgb(232, 232, 236) : Color.FromArgb(56, 56, 60);
                t.ForeColor = Ink;
            }
        }

        protected override void Arrange()
        {
            search.SetBounds(ClientSize.Width - P(178), P(12) + (P(28) - search.Height) / 2, P(158), search.Height);
            Place(bar, Hours);
            if (editing == null) return;
            int x = ClientSize.Width - Pane + P(16), w = Pane - P(32);
            int[] y = { 44, 82, 164, 202, 332 };
            for (int i = 0; i < 5; i++)
            {
                int left = i == 2 || i == 3 ? P(56) : 0;
                fields[i].SetBounds(x + left + P(8), Bar + P(y[i] - 40) + P(6), w - left - P(16), i == 4 ? P(70) : fields[i].Height);
            }
        }

        // ---------- events ----------
        DateTime FirstOfGrid(DateTime month)
        {
            var first = new DateTime(month.Year, month.Month, 1);
            int lead = ((int)first.DayOfWeek - (int)CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek + 7) % 7;
            return first.AddDays(-lead);
        }

        DateTime WeekStart { get { return day.AddDays(-(((int)day.DayOfWeek - (int)CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek + 7) % 7)); } }

        // Outlook and large .ics files can be slow, so the events are gathered off the UI thread.
        void Load_()
        {
            DateTime from = view == 3 ? new DateTime(day.Year, 1, 1) : FirstOfGrid(day).AddDays(-7);
            DateTime to = view == 3 ? from.AddYears(1) : from.AddDays(56);
            int mine = ++loading;
            var t = new Thread(() =>
            {
                try
                {
                    List<CalEvent> got = CalendarFeed.Range(from, to);
                    if (IsHandleCreated && !IsDisposed) BeginInvoke((Action)(() => { if (mine != loading) return; events = got; loadedFrom = from; loadedTo = to; Invalidate(); }));
                }
                catch (Exception ex) { Program.Log(ex); }
            }) { IsBackground = true };
            t.SetApartmentState(ApartmentState.STA);
            if (IsHandleCreated) t.Start(); else HandleCreated += (s, e) => { if (t.ThreadState.HasFlag(System.Threading.ThreadState.Unstarted)) t.Start(); };
        }

        static Color ColourOf(CalEvent e) { return e.LocalId != null ? LocalEvents.Colours[Math.Abs(e.Colour) % LocalEvents.Colours.Length] : sourceColors[Math.Max(0, Math.Min(2, e.Source))]; }

        bool Visible_(CalEvent e)
        {
            string q = search.Text.Trim();
            return shown[e.LocalId != null ? 3 : Math.Max(0, Math.Min(2, e.Source))] && (q.Length == 0 || (e.Title ?? "").IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0);
        }

        List<CalEvent> On(DateTime d)
        {
            return events.Where(e => Visible_(e) && e.Start < d.AddDays(1) && (e.End > d || e.Start >= d)).ToList();
        }

        static string Key(CalEvent e) { return (e.LocalId ?? e.Title) + "@" + e.Start.Ticks; }

        // ---------- the inspector ----------
        const string Stamp = "yyyy-MM-dd HH:mm";

        void New(DateTime start, bool allDay)
        {
            var e = new LocalEvent { Id = Guid.NewGuid().ToString("N"), Title = "New Event", AllDay = allDay, Start = LocalEvents.Text(start), End = LocalEvents.Text(allDay ? start.Date.AddDays(1) : start.AddHours(1)) };
            Open(e, true);
        }

        void Open(LocalEvent e, bool fresh)
        {
            // edit a copy: nothing changes until Done
            editing = new LocalEvent { Id = e.Id, Title = e.Title, Location = e.Location, Notes = e.Notes, Start = e.Start, End = e.End, AllDay = e.AllDay, Repeat = e.Repeat, Alert = e.Alert, Colour = e.Colour, Alerted = e.Alerted };
            isNew = fresh;
            DateTime s, t;
            LocalEvents.Parse(e.Start, out s); LocalEvents.Parse(e.End, out t);
            if (e.AllDay) t = t.AddDays(-1);
            fields[0].Text = e.Title; fields[1].Text = e.Location; fields[4].Text = e.Notes;
            fields[2].Text = s.ToString(e.AllDay ? "yyyy-MM-dd" : Stamp); fields[3].Text = t.ToString(e.AllDay ? "yyyy-MM-dd" : Stamp);
            foreach (TextBox f in fields) f.Visible = f != fields[2] && f != fields[3]; // dates are picked, not typed
            Arrange(); Invalidate();
            
            fields[0].Focus(); fields[0].SelectAll();
        }

        void CloseEditor()
        {
            editing = null;
            foreach (TextBox f in fields) f.Visible = false;
            ActiveControl = null; Arrange(); Invalidate();
        }

        void Done()
        {
            if (editing == null) return;
            DateTime s, t;
            if (!DateTime.TryParse(fields[2].Text, CultureInfo.CurrentCulture, DateTimeStyles.None, out s) || !DateTime.TryParse(fields[3].Text, CultureInfo.CurrentCulture, DateTimeStyles.None, out t))
            {
                MacSheet.Show(this, "Check the dates", "Write them like 2026-12-31 18:00.", "OK");
                return;
            }
            if (editing.AllDay) { s = s.Date; t = (t.Date < s ? s : t.Date).AddDays(1); }
            else if (t <= s) t = s.AddHours(1);
            if (editing.Start != LocalEvents.Text(s)) editing.Alerted = null;
            editing.Start = LocalEvents.Text(s); editing.End = LocalEvents.Text(t);
            editing.Title = fields[0].Text.Trim().Length == 0 ? "New Event" : fields[0].Text.Trim();
            editing.Location = fields[1].Text.Trim(); editing.Notes = fields[4].Text;
            LocalEvents.Put(editing);
            day = s.Date;
            CloseEditor(); Load_();
        }

        void Delete(string id)
        {
            Cross();
            LocalEvent e = LocalEvents.Find(id);
            if (e == null) return;
            if (MacSheet.Show(this, "Delete “" + e.Title + "”?", e.Repeat != 0 ? "All its repeats are deleted too." : "", "Delete", null, true) == null) return;
            LocalEvents.Remove(id);
            CloseEditor(); Load_();
        }

        void Pick(CalEvent e)
        {
            picked = Key(e); day = e.Start.Date;
            LocalEvent local = e.LocalId == null ? null : LocalEvents.Find(e.LocalId);
            if (local != null) Open(local, false);
            else { CloseEditor(); MacSheet.Show(this, e.Title ?? "Event", e.Start.ToString(e.AllDay ? "D" : "f") + "\n" + sourceNames[Math.Max(0, Math.Min(2, e.Source))] + " calendar (read only)", "OK"); }
        }

        // Dragging an event of this PC to another day (month) or time (day and week) moves it.
        void Move(CalEvent from, DateTime to, bool keepTime)
        {
            LocalEvent e = LocalEvents.Find(from.LocalId);
            DateTime s, t;
            if (e == null || !LocalEvents.Parse(e.Start, out s) || !LocalEvents.Parse(e.End, out t)) return;
            TimeSpan by = keepTime ? to.Date - from.Start.Date : to - from.Start;
            if (by == TimeSpan.Zero) return;
            e.Start = LocalEvents.Text(s + by); e.End = LocalEvents.Text(t + by); e.Alerted = null;
            LocalEvents.Put(e);
            CloseEditor(); Load_();
        }

        void Stretch(CalEvent from, DateTime to)
        {
            LocalEvent e = LocalEvents.Find(from.LocalId);
            DateTime s, t;
            if (e == null || !LocalEvents.Parse(e.Start, out s) || !LocalEvents.Parse(e.End, out t)) return;
            TimeSpan length = from.Start.Date.Add(to.TimeOfDay) - from.Start;
            if (length < TimeSpan.FromMinutes(15)) length = TimeSpan.FromMinutes(15);
            e.End = LocalEvents.Text(s + length);
            LocalEvents.Put(e);
            CloseEditor(); Load_();
        }

        LocalEvent Picked()
        {
            CalEvent e = events.Find(x => x.LocalId != null && Key(x) == picked);
            return e == null ? null : LocalEvents.Find(e.LocalId);
        }

        // pasted onto the selected day, at the copied event's time
        void Paste()
        {
            DateTime s, t;
            if (clipboard == null || !LocalEvents.Parse(clipboard.Start, out s) || !LocalEvents.Parse(clipboard.End, out t)) return;
            DateTime start = day.Date + s.TimeOfDay;
            LocalEvents.Put(new LocalEvent { Id = Guid.NewGuid().ToString("N"), Title = clipboard.Title, Location = clipboard.Location, Notes = clipboard.Notes, AllDay = clipboard.AllDay, Repeat = clipboard.Repeat, Alert = clipboard.Alert, Colour = clipboard.Colour, Start = LocalEvents.Text(start), End = LocalEvents.Text(start + (t - s)) });
            Load_();
        }

        void GoToDate(Point at) { MacDatePicker.Show(this, at, day, false, d => { day = d.Date; Load_(); Invalidate(); }); }

        // ---------- moving through time ----------
        void Go(int by)
        {
            Cross();
            day = view == 0 ? day.AddDays(by) : view == 1 ? day.AddDays(7 * by) : view == 2 ? day.AddMonths(by) : day.AddYears(by);
            Load_(); Invalidate();
        }

        void Show_(int v) { Cross(); view = v; Arrange(); Load_(); Invalidate(); }

        // ---------- input ----------
        Hot At(Point p) { return hots.LastOrDefault(h => h.R.Contains(p)); }

        // the day (and, in day and week view, the quarter hour) under the pointer
        DateTime TimeAt(Point p, out bool timed)
        {
            timed = false;
            Rectangle b = Body;
            if (view == 2)
            {
                int col = Math.Max(0, Math.Min(6, (p.X - b.X) * 7 / b.Width)), row = Math.Max(0, Math.Min(5, (p.Y - b.Y - P(22)) * 6 / Math.Max(1, b.Height - P(22))));
                return FirstOfGrid(day).AddDays(row * 7 + col);
            }
            int cols = view == 0 ? 1 : 7, gutter = P(54);
            int c = Math.Max(0, Math.Min(cols - 1, (p.X - b.X - gutter) * cols / Math.Max(1, b.Width - gutter)));
            DateTime d = (view == 0 ? day : WeekStart).AddDays(c);
            int top = b.Y + P(54);
            if (p.Y < top) return d;
            timed = true;
            double hours = Math.Max(0, Math.Min(23.5, (p.Y - top + hourScroll) / (double)P(48)));
            return d.AddMinutes(Math.Floor(hours * 4) * 15);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            ActiveControl = null;
            Hot h = At(e.Location);
            if (h == null) return;
            if (e.Button == MouseButtons.Right) { if (h.Menu != null) h.Menu(); return; }
            if (e.Clicks > 1 && h.Double != null) { h.Double(); return; }
            if (h.Event != null && h.Event.LocalId != null)
            {
                dragged = h; pressedAt = e.Location; dragging = false; // decided on release
                resizing = view < 2 && !h.Event.AllDay && e.Y >= h.R.Bottom - P(7);
                return;
            }
            if (h.Click != null) Arm(h.R, h.Click);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragged != null)
            {
                if (!dragging && (Math.Abs(e.X - pressedAt.X) > P(6) || Math.Abs(e.Y - pressedAt.Y) > P(6))) dragging = true;
                if (dragging) { Cursor = resizing ? Cursors.SizeNS : Cursors.Hand; return; }
            }
            Hot h = At(e.Location);
            string id = h == null ? "" : h.Id;
            if (id != hover) { hover = id; Invalidate(); }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            Hot h = dragged; dragged = null; Cursor = Cursors.Default;
            if (h == null) return;
            if (!dragging) { Pick(h.Event); return; }
            dragging = false;
            if (!Body.Contains(e.Location)) return;
            bool timed;
            DateTime to = TimeAt(e.Location, out timed);
            if (resizing) { if (timed) Stretch(h.Event, to); return; }
            Move(h.Event, to, !timed || h.Event.AllDay);
        }

        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (hover != "") { hover = ""; Invalidate(); } }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (!Body.Contains(e.Location)) return;
            if (view < 2)
            {
                (smooth ?? (smooth = new SmoothScroll(this, () => hourScroll, v => hourScroll = v, () => 24 * P(48) - Hours.Height, () => Hours.Height, () => { bar.Poke(); Invalidate(); }))).Wheel(e.Delta, S * 0.5f);
                return;
            }
            wheel += e.Delta; // a touchpad sends small steps: one page per notch's worth
            while (Math.Abs(wheel) >= 120) { Go(wheel > 0 ? -1 : 1); wheel -= Math.Sign(wheel) * 120; }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keys)
        {
            if (keys == (Keys.Control | Keys.W)) { Close(); return true; }
            if (keys == (Keys.Control | Keys.N)) { New(day.AddHours(Math.Min(23, DateTime.Now.Hour + 1)), false); return true; }
            if (keys == (Keys.Control | Keys.F)) { search.Focus(); return true; }
            if (keys == (Keys.Control | Keys.Shift | Keys.T)) { GoToDate(PointToScreen(new Point(Side + P(8), P(88)))); return true; }
            if (keys == (Keys.Control | Keys.T)) { day = DateTime.Today; Load_(); Invalidate(); return true; }
            for (int i = 0; i < 4; i++) if (keys == (Keys.Control | (Keys.D1 + i))) { Show_(i); return true; }
            if (editing != null)
            {
                if (keys == Keys.Escape) { CloseEditor(); return true; }
                if (keys == Keys.Enter && !fields[4].Focused) { Done(); return true; }
                if (fields.Any(f => f.Focused)) return base.ProcessCmdKey(ref msg, keys);
            }
            if (!search.Focused && !fields.Any(f => f.Focused))
            {
                if (keys == (Keys.Control | Keys.C)) { LocalEvent c = Picked(); if (c != null) clipboard = c; return true; }
                if (keys == (Keys.Control | Keys.V)) { Paste(); return true; }
                if ((keys == Keys.Delete || keys == Keys.Back) && Picked() != null) { Delete(Picked().Id); return true; }
            }
            if (search.Focused) { if (keys == Keys.Escape) { search.Text = ""; ActiveControl = null; return true; } return base.ProcessCmdKey(ref msg, keys); }
            if (keys == Keys.Left) { Go(-1); return true; }
            if (keys == Keys.Right) { Go(1); return true; }
            if ((keys == Keys.Delete || keys == Keys.Back) && editing != null && !isNew) { Delete(editing.Id); return true; }
            return base.ProcessCmdKey(ref msg, keys);
        }

        // ---------- painting ----------
        static Color Wash(int light, int dark) { return Theme.Light ? Color.FromArgb(light, 0, 0, 0) : Color.FromArgb(dark, 255, 255, 255); }
        static Color Soft { get { return Theme.Light ? Color.FromArgb(120, 120, 126) : Color.FromArgb(150, 150, 156); } }
        void Pill(Graphics g, Rectangle r, Color c, float radius) { using (GraphicsPath p = Round(r, radius)) using (var b = new SolidBrush(c)) g.FillPath(b, p); }
        Hot Hit(string id, Rectangle r, Action click, Action twice = null, Action menu = null) { var h = new Hot { Id = id, R = r, Click = click, Double = twice, Menu = menu }; hots.Add(h); return h; }

        void Button_(Graphics g, string id, string label, Rectangle r, bool on, Action click)
        {
            if (on) Pill(g, r, Wash(34, 48), P(7)); else Pill(g, r, Wash(12, 18), P(7));
            Say(g, label, Typography.Secondary(), Ink, r, TextFormatFlags.HorizontalCenter);
            Hit(id, r, click);
        }

        void DayNumber(Graphics g, DateTime d, Rectangle r, Color ink)
        {
            if (d.Date == DateTime.Today) { using (var b = new SolidBrush(Red)) g.FillEllipse(b, r); ink = Color.White; }
            else if (d.Date == day.Date) using (var b = new SolidBrush(Wash(30, 44))) g.FillEllipse(b, r);
            Say(g, d.Day.ToString(), Typography.Secondary(), ink, new Rectangle(r.X - P(4), r.Y, r.Width + P(8), r.Height), TextFormatFlags.HorizontalCenter);
        }

        void EventHit(CalEvent e, Rectangle r)
        {
            CalEvent ev = e;
            Hot h = Hit("e" + Key(ev), r, () => Pick(ev), null, ev.LocalId == null ? (Action)null : () => ShowMenu(new List<MenuEntry>
            {
                Row("Edit…", () => Pick(ev)),
                Row("Duplicate", () =>
                {
                    LocalEvent copy = LocalEvents.Find(ev.LocalId);
                    if (copy == null) return;
                    Open(copy, true); editing.Id = Guid.NewGuid().ToString("N"); editing.Alerted = null; Done();
                }),
                MenuEntry.Sep(),
                Row("Delete", () => Delete(ev.LocalId))
            }, Cursor.Position));
            h.Event = ev;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Back);
            hots.Clear();
            int w = ClientSize.Width, h = ClientSize.Height;

            // sidebar: calendars and a small month
            using (var pen = new Pen(Wash(24, 28))) g.DrawLine(pen, Side, 0, Side, h);
            Say(g, "Calendars", Typography.Label(), Soft, new Rectangle(P(14), P(12), Side - P(28), P(22)));
            int y = P(38);
            for (int i = 0; i < 5; i++, y += P(28))
            {
                int k = i;
                bool on = i == 4 ? showHolidays : shown[i];
                Color c = i == 4 ? Red : sourceColors[i];
                var box = new Rectangle(P(16), y + P(6), P(15), P(15));
                Pill(g, box, on ? c : Wash(30, 40), P(4));
                if (on) using (var pen = new Pen(Color.White, 1.7f * S) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawLines(pen, new[] { new PointF(box.X + P(3), box.Y + P(8)), new PointF(box.X + P(6), box.Y + P(11)), new PointF(box.X + P(12), box.Y + P(4)) });
                Say(g, i == 4 ? "Holidays" : sourceNames[i], Typography.Secondary(), Ink, new Rectangle(P(40), y, Side - P(50), P(27)));
                Hit("c" + i, new Rectangle(P(8), y, Side - P(16), P(27)), () => { if (k == 4) showHolidays = !showHolidays; else shown[k] = !shown[k]; Invalidate(); });
            }
            MiniMonth(g, day, new Rectangle(P(8), h - P(196), Side - P(16), P(186)), true);

            // toolbar
            Button_(g, "add", "+", new Rectangle(Side + P(12), P(12), P(32), P(28)), false, () => New(day.AddHours(Math.Min(23, DateTime.Now.Hour + 1)), false));
            int segment = P(64), left = Side + (w - Side - 4 * segment) / 2;
            for (int i = 0; i < 4; i++) { int v = i; Button_(g, "v" + i, views[i], new Rectangle(left + i * segment, P(12), segment - P(2), P(28)), view == i, () => Show_(v)); }
            Pill(g, new Rectangle(w - P(200), P(12), P(188), P(28)), search.BackColor, P(8));
            using (var pen = new Pen(Soft, 1.4f * S)) { g.DrawEllipse(pen, w - P(194), P(20), P(8), P(8)); g.DrawLine(pen, w - P(187), P(27), w - P(183), P(31)); }
            string title = view == 3 ? day.Year.ToString() : view == 0 ? day.ToString("d MMMM yyyy") : day.ToString("MMMM yyyy");
            using (Font big = Typography.Pixel(26 * S, FontStyle.Bold, title))
            using (var b = new SolidBrush(Ink))
            {
                g.DrawStringAA(Typography.Safe(title), big, b, Side + P(8), P(50));
                Hit("goto", new Rectangle(Side + P(8), P(50), (int)g.MeasureString(title, big).Width, P(38)), () => GoToDate(PointToScreen(new Point(Side + P(8), P(90))))); // Go to Date
            }
            int right = w - Pane - P(12);
            Button_(g, "next", "›", new Rectangle(right - P(28), P(56), P(28), P(28)), false, () => Go(1));
            Button_(g, "today", "Today", new Rectangle(right - P(98), P(56), P(68), P(28)), false, () => { day = DateTime.Today; Load_(); Invalidate(); });
            Button_(g, "prev", "‹", new Rectangle(right - P(128), P(56), P(28), P(28)), false, () => Go(-1));

            Rectangle body = Body;
            g.SetClip(body);
            if (view == 2) MonthView(g, body);
            else if (view == 3) YearView(g, body);
            else TimeView(g, body, view == 0 ? 1 : 7);
            g.ResetClip();
            if (editing != null) Inspector(g);
            PaintPress(g);
            Hot over = hover == "" || dragging ? null : At(PointToClient(Cursor.Position));
            PaintHover(g, over == null ? null : over.Id, over == null ? Rectangle.Empty : over.R);
            if (bar.Visible != (view < 2)) Place(bar, Hours);
            bar.Sync();
            PaintCross(g);
        }

        void MonthView(Graphics g, Rectangle b)
        {
            DateTime first = FirstOfGrid(day);
            float cw = b.Width / 7f, ch = (b.Height - P(22)) / 6f;
            for (int i = 0; i < 7; i++) Say(g, first.AddDays(i).ToString("ddd"), Typography.Secondary(), Soft, new Rectangle((int)(b.X + i * cw), b.Y, (int)cw - P(8), P(22)), TextFormatFlags.Right);
            for (int n = 0; n < 42; n++)
            {
                DateTime d = first.AddDays(n);
                var cell = Rectangle.Round(new RectangleF(b.X + (n % 7) * cw, b.Y + P(22) + (n / 7) * ch, cw, ch));
                if (d.DayOfWeek == DayOfWeek.Saturday || d.DayOfWeek == DayOfWeek.Sunday) using (var br = new SolidBrush(Wash(6, 6))) g.FillRectangle(br, cell);
                using (var pen = new Pen(Wash(24, 26))) { g.DrawLine(pen, cell.X, cell.Y, cell.Right, cell.Y); g.DrawLine(pen, cell.X, cell.Y, cell.X, cell.Bottom); }
                Color ink = d.Month == day.Month ? Ink : Color.FromArgb(110, Soft);
                Hit("d" + n, cell, () => { day = d; if (d.Month != loadedFrom.AddDays(21).Month) Load_(); Invalidate(); }, () => New(d.AddHours(9), false));
                DayNumber(g, d, new Rectangle(cell.Right - P(28), cell.Y + P(3), P(23), P(23)), ink);
                if (n % 7 == 0) Say(g, "W" + CultureInfo.CurrentCulture.Calendar.GetWeekOfYear(d, CultureInfo.CurrentCulture.DateTimeFormat.CalendarWeekRule, CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek), Typography.Label(), Color.FromArgb(130, Soft), new Rectangle(cell.X + P(5), cell.Y + P(5), P(40), P(18)));
                string holiday = showHolidays && Holidays.On ? Holidays.NameOn(d) : null;
                var lines = On(d);
                int y = cell.Y + P(28), room = Math.Max(0, (cell.Bottom - y) / P(19));
                if (!string.IsNullOrEmpty(holiday) && room > 0)
                {
                    var r = new Rectangle(cell.X + P(3), y, cell.Width - P(6), P(18));
                    Pill(g, r, Color.FromArgb(50, Red), P(5));
                    Say(g, holiday, Typography.Label(), Red, new Rectangle(r.X + P(5), r.Y, r.Width - P(7), r.Height));
                    y += P(19); room--;
                }
                int fits = lines.Count > room ? Math.Max(0, room - 1) : lines.Count;
                for (int i = 0; i < fits; i++, y += P(19))
                {
                    CalEvent ev = lines[i];
                    var r = new Rectangle(cell.X + P(3), y, cell.Width - P(6), P(18));
                    Color c = ColourOf(ev);
                    bool sel = picked == Key(ev);
                    if (ev.AllDay || sel) Pill(g, r, sel ? c : Color.FromArgb(60, c), P(5));
                    if (!ev.AllDay) Pill(g, new Rectangle(r.X + P(3), r.Y + P(4), P(3), P(10)), sel ? Color.White : c, P(1.5f));
                    Say(g, (ev.AllDay ? "" : ev.Start.ToString("H:mm") + " ") + ev.Title, Typography.Label(), sel ? Color.White : Ink, new Rectangle(r.X + P(9), r.Y, r.Width - P(10), r.Height));
                    EventHit(ev, r);
                }
                if (lines.Count > fits) { var more = new Rectangle(cell.X + P(8), y, cell.Width - P(12), P(18)); Say(g, (lines.Count - fits) + " more", Typography.Label(), Soft, more); Hit("m" + n, more, () => { day = d; Show_(0); }); }
            }
        }

        // What the all-day row has no room for: "+2", or null when everything shows.
        internal static string MoreAllDay(int events, bool holiday)
        {
            int hidden = events + (holiday ? 1 : 0) - 1;
            return hidden > 0 ? "+" + hidden : null;
        }

        void AllDayMenu(List<CalEvent> allDay, string holiday, Point at)
        {
            var rows = allDay.Select(ev => Row(Typography.Safe(string.IsNullOrEmpty(ev.Title) ? "Event" : ev.Title.Length > 40 ? ev.Title.Substring(0, 39) + "…" : ev.Title), () => Pick(ev))).ToList();
            if (!string.IsNullOrEmpty(holiday)) rows.Add(Row(holiday, null));
            ShowMenu(rows, at);
        }

        void TimeView(Graphics g, Rectangle b, int cols)
        {
            DateTime first = cols == 1 ? day : WeekStart;
            int gutter = P(54), top = b.Y + P(54), hour = P(48);
            float cw = (b.Width - gutter) / (float)cols;
            if (smooth == null || !smooth.Active)
            {
                if (hourScroll == -1) hourScroll = 7 * hour;
                hourScroll = Math.Max(0, Math.Min(24 * hour - (b.Bottom - top), hourScroll));
            }
            Say(g, "all-day", Typography.Label(), Soft, new Rectangle(b.X, b.Y + P(28), gutter - P(6), P(22)), TextFormatFlags.Right);
            for (int c = 0; c < cols; c++)
            {
                DateTime d = first.AddDays(c);
                int x = (int)(b.X + gutter + c * cw);
                Say(g, d.ToString("ddd"), Typography.Secondary(), Soft, new Rectangle(x, b.Y, (int)cw / 2, P(24)), TextFormatFlags.Right);
                DayNumber(g, d, new Rectangle(x + (int)cw / 2 + P(6), b.Y, P(23), P(23)), Ink);
                var allDay = On(d).Where(ev => ev.AllDay).ToList();
                var strip = new Rectangle(x + P(2), b.Y + P(29), (int)cw - P(4), P(20));
                Hit("a" + c, strip, () => { day = d; Invalidate(); }, () => New(d, true));
                string holiday = showHolidays && Holidays.On ? Holidays.NameOn(d) : null;
                if (allDay.Count > 0)
                {
                    string more = MoreAllDay(allDay.Count, !string.IsNullOrEmpty(holiday));
                    var badge = new Rectangle(strip.Right - P(26), strip.Y, P(26), strip.Height);
                    Pill(g, strip, Color.FromArgb(70, ColourOf(allDay[0])), P(5));
                    Say(g, allDay[0].Title, Typography.Label(), Ink, Rectangle.FromLTRB(strip.X + P(5), strip.Y, more == null ? strip.Right - P(5) : badge.X, strip.Bottom));
                    EventHit(allDay[0], strip);
                    if (more != null) // after EventHit: the last area under the pointer wins
                    {
                        Say(g, more, Typography.Label(), Ink, badge, TextFormatFlags.HorizontalCenter);
                        Hit("am" + c, badge, () => AllDayMenu(allDay, holiday, PointToScreen(new Point(badge.X, badge.Bottom))));
                    }
                }
                else if (!string.IsNullOrEmpty(holiday)) { Pill(g, strip, Color.FromArgb(50, Red), P(5)); Say(g, holiday, Typography.Label(), Red, Rectangle.Inflate(strip, -P(5), 0)); }
            }
            Region old = g.Clip;
            g.SetClip(new Rectangle(b.X, top, b.Width, b.Bottom - top));
            using (var pen = new Pen(Wash(20, 24)))
            {
                for (int i = 0; i < 24; i++)
                {
                    int y = (int)(top + i * hour - hourScroll);
                    g.DrawLine(pen, b.X + gutter, y, b.Right, y);
                    Say(g, TimeText.H24 ? i.ToString("00") + ":00" : DateTime.Today.AddHours(i).ToString("h tt"), Typography.Label(), Soft, new Rectangle(b.X, y - P(9), gutter - P(6), P(18)), TextFormatFlags.Right);
                }
                for (int c = 0; c < cols; c++) g.DrawLine(pen, b.X + gutter + c * cw, top, b.X + gutter + c * cw, b.Bottom);
            }
            for (int c = 0; c < cols; c++)
            {
                DateTime d = first.AddDays(c);
                int x = (int)(b.X + gutter + c * cw);
                for (int i = 0; i < 24; i++)
                {
                    int at = i;
                    var slot = Rectangle.Intersect(new Rectangle(x, (int)(top + i * hour - hourScroll), (int)cw, hour), new Rectangle(b.X, top, b.Width, b.Bottom - top));
                    if (slot.Height > 0) Hit("s" + c + "." + i, slot, () => { day = d; Invalidate(); }, () => New(d.AddHours(at), false));
                }
                // overlapping events sit side by side
                var timed = On(d).Where(ev => !ev.AllDay).OrderBy(ev => ev.Start).ToList();
                var ends = new List<DateTime>();
                var column = new int[timed.Count];
                for (int i = 0; i < timed.Count; i++)
                {
                    int k = ends.FindIndex(t => t <= timed[i].Start);
                    if (k < 0) { k = ends.Count; ends.Add(DateTime.MinValue); }
                    ends[k] = timed[i].End > timed[i].Start.AddMinutes(30) ? timed[i].End : timed[i].Start.AddMinutes(30);
                    column[i] = k;
                }
                for (int i = 0; i < timed.Count; i++)
                {
                    CalEvent ev = timed[i];
                    double from = Math.Max(0, (ev.Start - d).TotalHours), to = Math.Min(24, Math.Max(from + 0.5, (ev.End - d).TotalHours));
                    float part = (cw - P(4)) / Math.Max(1, ends.Count);
                    var r = new Rectangle((int)(x + P(2) + column[i] * part), (int)(top + from * hour - hourScroll) + 1, (int)part - P(2), (int)((to - from) * hour) - 2);
                    Color col = ColourOf(ev);
                    bool sel = picked == Key(ev);
                    Pill(g, r, sel ? col : Color.FromArgb(70, col), P(6));
                    Pill(g, new Rectangle(r.X + P(2), r.Y + P(3), P(3), Math.Max(P(4), r.Height - P(6))), col, P(1.5f));
                    Say(g, ev.Title, Typography.Label(), sel ? Color.White : Ink, new Rectangle(r.X + P(8), r.Y + P(1), r.Width - P(10), Math.Min(P(18), r.Height)));
                    if (r.Height >= P(36)) Say(g, ev.Start.ToString("t"), Typography.Label(), sel ? Color.White : Soft, new Rectangle(r.X + P(8), r.Y + P(18), r.Width - P(10), P(16)));
                    Rectangle seen = Rectangle.Intersect(r, new Rectangle(b.X, top, b.Width, b.Bottom - top));
                    if (seen.Height > 0) EventHit(ev, seen);
                }
                if (d == DateTime.Today)
                {
                    int y = (int)(top + DateTime.Now.TimeOfDay.TotalHours * hour - hourScroll);
                    using (var pen = new Pen(Red, 1.5f * S)) g.DrawLine(pen, x, y, x + cw, y);
                    using (var br = new SolidBrush(Red)) g.FillEllipse(br, x - P(4), y - P(4), P(8), P(8));
                }
            }
            g.Clip = old;
        }

        void MiniMonth(Graphics g, DateTime month, Rectangle r, bool side)
        {
            DateTime first = FirstOfGrid(month);
            Say(g, month.ToString(side ? "MMMM yyyy" : "MMMM"), Typography.Heading(), !side && month.Month == DateTime.Today.Month && month.Year == DateTime.Today.Year ? Red : Ink, new Rectangle(r.X + P(4), r.Y, r.Width - P(8), P(22)));
            float cw = r.Width / 7f, ch = (r.Height - P(40)) / 6f;
            for (int i = 0; i < 7; i++) Say(g, first.AddDays(i).ToString("ddd").Substring(0, 1), Typography.Label(), Soft, new Rectangle((int)(r.X + i * cw), r.Y + P(22), (int)cw, P(16)), TextFormatFlags.HorizontalCenter);
            for (int n = 0; n < 42; n++)
            {
                DateTime d = first.AddDays(n);
                if (d.Month != month.Month) continue;
                var cell = Rectangle.Round(new RectangleF(r.X + (n % 7) * cw, r.Y + P(40) + (n / 7) * ch, cw, ch));
                int dot = Math.Max(P(14), Math.Min(cell.Width, cell.Height));
                var circle = new Rectangle(cell.X + (cell.Width - dot) / 2, cell.Y + (cell.Height - dot) / 2, dot, dot);
                if (d == DateTime.Today) using (var b = new SolidBrush(Red)) g.FillEllipse(b, circle);
                else if (side && d == day.Date) using (var b = new SolidBrush(Wash(30, 44))) g.FillEllipse(b, circle);
                Say(g, d.Day.ToString(), Typography.Label(), d == DateTime.Today ? Color.White : Ink, Rectangle.Inflate(cell, P(4), P(2)), TextFormatFlags.HorizontalCenter);
                Hit((side ? "mm" : "y" + month.Month + ".") + n, cell, () => { day = d; if (!side) view = 0; Load_(); Invalidate(); });
            }
        }

        void YearView(Graphics g, Rectangle b)
        {
            float cw = (b.Width - P(16)) / 4f, ch = (b.Height - P(8)) / 3f;
            for (int m = 0; m < 12; m++)
                MiniMonth(g, new DateTime(day.Year, m + 1, 1), Rectangle.Round(new RectangleF(b.X + P(8) + (m % 4) * cw + P(6), b.Y + (m / 4) * ch + P(4), cw - P(12), ch - P(8))), false);
        }

        void Inspector(Graphics g)
        {
            int x = ClientSize.Width - Pane, w = Pane, top = Bar - P(40);
            using (var b = new SolidBrush(Theme.Light ? Color.FromArgb(240, 240, 243) : Color.FromArgb(40, 40, 44))) g.FillRectangle(b, x, top, w, ClientSize.Height - top);
            using (var pen = new Pen(Wash(24, 28))) g.DrawLine(pen, x, top, x, ClientSize.Height);
            x += P(16); w -= P(32);
            Func<int, int> at = v => Bar + P(v - 40);
            Say(g, isNew ? "New Event" : "Event", Typography.Label(), Soft, new Rectangle(x, at(16), w, P(22)));
            int[] ys = { 44, 82, 164, 202, 332 };
            for (int i = 0; i < 5; i++)
            {
                int left = i == 2 || i == 3 ? P(56) : 0;
                if (left > 0 || i == 4 || i == 1) { if (left > 0) Say(g, fieldNames[i], Typography.Secondary(), Soft, new Rectangle(x, at(ys[i]), left, P(30))); }
                Pill(g, new Rectangle(x + left, at(ys[i]), w - left, i == 4 ? P(82) : P(30)), fields[i].BackColor, P(8));
                if ((i == 1 || i == 4) && fields[i].Text.Length == 0) Say(g, fieldNames[i], Typography.Label(), Soft, new Rectangle(x + w - P(70), at(ys[i]), P(62), P(30)), TextFormatFlags.Right);
            }
            for (int i = 2; i <= 3; i++)
            {
                TextBox store = fields[i];
                var r = new Rectangle(x + P(56), at(ys[i]), w - P(56), P(30));
                DateTime when;
                if (!DateTime.TryParse(store.Text, CultureInfo.CurrentCulture, DateTimeStyles.None, out when)) when = day;
                Say(g, when.ToString(editing.AllDay ? "ddd d MMM yyyy" : "ddd d MMM yyyy  HH:mm"), Typography.Secondary(), Ink, new Rectangle(r.X + P(8), r.Y, r.Width - P(10), r.Height));
                Hit("date" + i, r, () => MacDatePicker.Show(this, PointToScreen(new Point(r.Right - P(232), r.Bottom + P(4))), when, !editing.AllDay, picked_ =>
                {
                    if (editing == null) return;
                    store.Text = picked_.ToString(editing.AllDay ? "yyyy-MM-dd" : Stamp);
                    Invalidate();
                }));
            }

            Say(g, "All-day", Typography.Secondary(), Ink, new Rectangle(x, at(124), w - P(50), P(30)));
            var sw = new Rectangle(x + w - P(40), at(129), P(40), P(21));
            Pill(g, sw, editing.AllDay ? Color.FromArgb(52, 199, 89) : Wash(40, 50), sw.Height / 2f);
            Pill(g, new Rectangle(editing.AllDay ? sw.Right - P(25) : sw.X + P(2), sw.Y + P(2), P(23), P(17)), Color.White, P(8.5f));
            Hit("allday", sw, () => { editing.AllDay = !editing.AllDay; Invalidate(); });

            var rep = new Rectangle(x, at(240), w, P(28));
            Button_(g, "repeat", "Repeat: " + LocalEvents.RepeatNames[Math.Max(0, Math.Min(4, editing.Repeat))] + "  ▾", rep, false,
                () => ShowMenu(LocalEvents.RepeatNames.Select((n, i) => Row(n, () => { if (editing != null) { editing.Repeat = i; Invalidate(); } })).ToList(), PointToScreen(new Point(rep.X, rep.Bottom))));
            var al = new Rectangle(x, at(272), w, P(28));
            int a = Math.Max(0, Array.IndexOf(LocalEvents.Alerts, editing.Alert));
            Button_(g, "alert", "Alert: " + LocalEvents.AlertNames[a] + "  ▾", al, false,
                () => ShowMenu(LocalEvents.AlertNames.Select((n, i) => Row(n, () => { if (editing != null) { editing.Alert = LocalEvents.Alerts[i]; editing.Alerted = null; Invalidate(); } })).ToList(), PointToScreen(new Point(al.X, al.Bottom))));
            for (int i = 0; i < LocalEvents.Colours.Length; i++)
            {
                int k = i;
                var dot = new Rectangle(x + i * P(30), at(306), P(18), P(18));
                using (var b = new SolidBrush(LocalEvents.Colours[i])) g.FillEllipse(b, dot);
                if (editing.Colour == i) using (var pen = new Pen(Ink, 1.5f * S)) g.DrawEllipse(pen, Rectangle.Inflate(dot, P(3), P(3)));
                Hit("col" + i, Rectangle.Inflate(dot, P(5), P(5)), () => { editing.Colour = k; Invalidate(); });
            }
            int half = (w - P(8)) / 2, foot = at(430);
            Button_(g, "cancel", "Cancel", new Rectangle(x, foot, half, P(30)), false, CloseEditor);
            var ok = new Rectangle(x + half + P(8), foot, half, P(30));
            Pill(g, ok, Accent, P(7));
            Say(g, "Done", Typography.Heading(), Color.White, ok, TextFormatFlags.HorizontalCenter);
            Hit("done", ok, Done);
            if (!isNew) { string id = editing.Id; var del = new Rectangle(x, foot + P(36), w, P(30)); Button_(g, "delete", "Delete Event", del, false, () => Delete(id)); }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            loading++;
            tick.Dispose();
            if (inst == this) inst = null;
            base.OnFormClosed(e);
        }
    }
}
