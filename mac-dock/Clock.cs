// World clock: the saved city list, the menu bar's Clock panel (opens from the time), and the island's Clock card.
// Settings (dock.txt): island-worldclock = comma-separated cities ("none" = empty), shared with the weather card;
// bar-time-opens = clock (default) | calendar | both. No network: cities map to Windows time zones (Cities, IslandWeather.cs).

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace MacDock
{
    static class ClockCities
    {
        const string Key = "island-worldclock", Default = "London, New York, Tokyo";
        public static readonly Color Orange = Color.FromArgb(255, 159, 10);

        public static string TimeOpens { get { return SetCfg.Get("bar-time-opens") ?? "clock"; } }

        public static List<string> All()
        {
            return (SetCfg.Get(Key) ?? Default).Split(',').Select(c => c.Trim()).Where(c => Cities.Zone(c) != null).ToList();
        }

        static void Save(List<string> l) { SetCfg.Set(Key, l.Count == 0 ? "none" : string.Join(", ", l.ToArray()), true); }
        public static void Add(string city) { var l = All(); if (!l.Contains(city)) { l.Add(city); Save(l); } }
        public static void Remove(string city) { var l = All(); l.Remove(city); Save(l); }
        public static void MoveUp(string city)
        {
            var l = All();
            int i = l.IndexOf(city);
            if (i < 1) return;
            l.RemoveAt(i); l.Insert(i - 1, city); Save(l);
        }

        // Cities not in the list yet whose name matches: names that start with the text first.
        public static List<string> Search(string text, int max)
        {
            text = (text ?? "").Trim();
            if (text.Length == 0) return new List<string>();
            var have = All();
            return Cities.Names().Where(n => !have.Contains(n) && n.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0)
                .OrderBy(n => n.StartsWith(text, StringComparison.OrdinalIgnoreCase) ? 0 : 1).ThenBy(n => n).Take(max).ToList();
        }

        public static DateTime In(string city) { return TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Cities.Zone(city)); }

        // "Today, +3:30h", as in the macOS Clock app.
        public static string Offset(DateTime there)
        {
            DateTime here = DateTime.Now;
            int minutes = (int)Math.Round((there - here).TotalMinutes / 15) * 15, a = Math.Abs(minutes);
            int days = (there.Date - here.Date).Days;
            return (days > 0 ? "Tomorrow" : days < 0 ? "Yesterday" : "Today") + ", " + (minutes < 0 ? "-" : "+") + a / 60 + (a % 60 == 0 ? "" : ":" + (a % 60).ToString("00")) + "h";
        }

        // An analog face: white by day, dark by night. "seconds" draws the orange second hand.
        public static void Face(Graphics g, float cx, float cy, float r, DateTime t, bool seconds, int alpha)
        {
            bool day = t.Hour >= 6 && t.Hour < 18;
            Color face = Color.FromArgb(alpha, day ? Color.FromArgb(250, 250, 252) : Color.FromArgb(44, 44, 46));
            Color ink = Color.FromArgb(alpha, day ? Color.FromArgb(28, 28, 30) : Color.White);
            var state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var b = new SolidBrush(face)) g.FillEllipse(b, cx - r, cy - r, r * 2, r * 2);
            using (var rim = new Pen(Color.FromArgb(alpha / 5, 128, 128, 128), 1f)) g.DrawEllipse(rim, cx - r, cy - r, r * 2, r * 2);
            if (r > 24)
                using (var tick = new Pen(Color.FromArgb(alpha / 2, ink), Math.Max(1f, r / 45)))
                    for (int i = 0; i < 12; i++) Hand(g, tick, cx, cy, i * Math.PI / 6, r * (i % 3 == 0 ? 0.78f : 0.85f), r * 0.92f);
            using (var p = new Pen(ink, Math.Max(1.6f, r / 12)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                Hand(g, p, cx, cy, (t.Hour % 12 + t.Minute / 60.0) * Math.PI / 6, 0, r * 0.52f);
            using (var p = new Pen(ink, Math.Max(1.2f, r / 18)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                Hand(g, p, cx, cy, (t.Minute + t.Second / 60.0) * Math.PI / 30, 0, r * 0.76f);
            Color orange = Color.FromArgb(alpha, Orange);
            if (seconds)
                using (var p = new Pen(orange, Math.Max(1f, r / 40)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    Hand(g, p, cx, cy, t.Second * Math.PI / 30, -r * 0.16f, r * 0.84f);
            float d = Math.Max(1.5f, r / 22);
            using (var b = new SolidBrush(orange)) g.FillEllipse(b, cx - d, cy - d, d * 2, d * 2);
            g.Restore(state);
        }

        static void Hand(Graphics g, Pen p, float cx, float cy, double angle, float from, float to)
        {
            float x = (float)Math.Sin(angle), y = -(float)Math.Cos(angle);
            g.DrawLine(p, cx + x * from, cy + y * from, cx + x * to, cy + y * to);
        }
    }

    // ===================================================================== the menu bar's Clock panel
    sealed partial class GlassPanel
    {
        static Font clockBig, clockTime;
        bool worldClock, clockEdit;
        string clockQuery;

        // The rows of whichever date panel this is (the calendar redraws itself through this too).
        public List<PanelRow> DateRows() { return worldClock ? ClockRows() : CalendarRows(); }

        public List<PanelRow> ClockRows()
        {
            worldClock = true;
            if (clockBig == null) { clockBig = Typography.Display(24f, Weight.Semibold); clockTime = Typography.Display(17f, Weight.Regular); }
            bool both = ClockCities.TimeOpens == "both";
            var rows = new List<PanelRow>();
            rows.Add(PanelRow.Title("World Clock"));
            int second = -1;
            var big = new PanelRow { Kind = RowKind.Custom, Tall = both ? 62 : 214, Paint = (g, r, text, muted) => DrawLocalClock(g, r, text, muted, both) };
            big.Sync = () => { int s = DateTime.Now.Second; if (s == second) return false; second = s; return true; };
            rows.Add(big);
            rows.Add(PanelRow.Separator());
            foreach (string c in ClockCities.All())
            {
                string city = c;
                rows.Add(new PanelRow { Kind = RowKind.Custom, Tall = 46, Paint = (g, r, text, muted) => DrawCity(g, r, city, text, muted) });
            }
            if (clockEdit)
            {
                if (clockQuery != null)
                {
                    List<string> found = ClockCities.Search(clockQuery, 6);
                    rows.Add(PanelRow.Header(found.Count == 0 ? "No city called " + Typography.Safe(clockQuery) : "Add"));
                    foreach (string f in found)
                    {
                        string city = f;
                        rows.Add(ClockButton(city, () => { ClockCities.Add(city); clockQuery = null; SetRows(ClockRows()); }));
                    }
                }
                PanelRow add = ClockButton("Add City…", null);
                add.Click = () => SearchCity(add);
                rows.Add(add);
            }
            rows.Add(ClockButton(clockEdit ? "Done" : "Edit Cities", () => { clockEdit = !clockEdit; clockQuery = null; SetRows(ClockRows()); }));
            if (IslandForm.CanOpenTimers) rows.Add(PanelRow.Button("Stopwatch and Timers", IslandForm.OpenTimersFromBar));
            if (both) { rows.Add(PanelRow.Separator()); rows.AddRange(CalendarRows()); }
            return rows;
        }

        static PanelRow ClockButton(string text, Action click)
        {
            PanelRow r = PanelRow.Button(text, click);
            r.KeepOpen = true;
            return r;
        }

        // Types into a small field over the "Add City" row; Return lists the matches.
        void SearchCity(PanelRow r)
        {
            if (nameEditor != null || closing || Opening) return;
            nameEditor = new NameEditor(RectangleToScreen(r.Rect), "", body, Theme.Light, text =>
            {
                nameEditor = null;
                wasEscape = true;
                if (IsDisposed || string.IsNullOrWhiteSpace(text)) return;
                clockQuery = text.Trim();
                BeginInvoke(new Action(() => SetRows(ClockRows())));
            });
            nameEditor.Show(this);
        }

        void DrawLocalClock(Graphics g, PanelRow r, Color text, Color muted, bool compact)
        {
            Rectangle rc = r.Rect;
            DateTime n = DateTime.Now;
            string time = TimeText.Of(n, "h:mm:ss tt"), date = n.ToString("dddd, d MMMM");
            if (compact)
            {
                float d = Sx(52);
                ClockCities.Face(g, rc.Left + 6 + d / 2, rc.Top + rc.Height / 2f, d / 2, n, true, 255);
                DrawCalendarText(g, time, clockBig, text, new RectangleF(rc.Left + 18 + d, rc.Top + Sx(4), rc.Width - d - 20, Sx(34)), StringAlignment.Near);
                DrawCalendarText(g, date, small, muted, new RectangleF(rc.Left + 19 + d, rc.Top + Sx(38), rc.Width - d - 20, Sx(18)), StringAlignment.Near);
                return;
            }
            float radius = Sx(72);
            ClockCities.Face(g, rc.Left + rc.Width / 2f, rc.Top + radius + Sx(4), radius, n, true, 255);
            DrawCalendarText(g, time, clockBig, text, new RectangleF(rc.Left, rc.Top + Sx(154), rc.Width, Sx(36)), StringAlignment.Center);
            DrawCalendarText(g, date, small, muted, new RectangleF(rc.Left, rc.Top + Sx(190), rc.Width, Sx(18)), StringAlignment.Center);
        }

        void DrawCity(Graphics g, PanelRow r, string city, Color text, Color muted)
        {
            r.Hits.Clear();
            Rectangle rc = r.Rect;
            DateTime t = ClockCities.In(city);
            float d = Sx(34);
            ClockCities.Face(g, rc.Left + 6 + d / 2, rc.Top + rc.Height / 2f, d / 2, t, false, 255);
            float x = rc.Left + 16 + d, right = clockEdit ? Sx(66) : Sx(100);
            DrawCalendarText(g, city, semibold, text, new RectangleF(x, rc.Top + Sx(3), rc.Right - x - right, Sx(21)), StringAlignment.Near);
            DrawCalendarText(g, ClockCities.Offset(t), small, muted, new RectangleF(x, rc.Top + Sx(24), rc.Right - x - right, Sx(17)), StringAlignment.Near);
            if (!clockEdit)
            {
                DrawCalendarText(g, TimeText.Of(t, "h:mm tt"), clockTime, text, new RectangleF(rc.Right - Sx(110), rc.Top, Sx(104), rc.Height), StringAlignment.Far);
                return;
            }
            // chevron.up, minus.circle.fill
            for (int i = 0; i < 2; i++)
            {
                var b = new Rectangle(rc.Right - Sx(32) * (2 - i), rc.Top + (rc.Height - Sx(28)) / 2, Sx(28), Sx(28));
                float cx = b.Left + b.Width / 2f, cy = b.Top + b.Height / 2f, u = b.Height / 8f;
                if (i == 1) using (var red = new SolidBrush(CalRed)) g.FillEllipse(red, cx - u * 2.5f, cy - u * 2.5f, u * 5, u * 5);
                using (var pen = new Pen(i == 1 ? Color.White : muted, 1.8f * PanelRow.Scale) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                    if (i == 1) g.DrawLine(pen, cx - u * 1.3f, cy, cx + u * 1.3f, cy);
                    else g.DrawLines(pen, new[] { new PointF(cx - u * 1.3f, cy + u * 0.65f), new PointF(cx, cy - u * 0.65f), new PointF(cx + u * 1.3f, cy + u * 0.65f) });
                int which = i;
                r.Hits.Add(new KeyValuePair<Rectangle, Action>(b, () => { if (which == 0) ClockCities.MoveUp(city); else ClockCities.Remove(city); SetRows(ClockRows()); }));
            }
        }
    }

    // ===================================================================== the island's Clock card and its expanded view
    sealed partial class IslandForm
    {
        void DrawClockCard(IslandCardContext c, RectangleF r)
        {
            float s = c.Scale;
            DateTime n = DateTime.Now;
            float radius = 29 * s, cx = r.Left + 18 + radius;
            ClockCities.Face(c.G, cx, r.Top + 8 * s + radius, radius, n, false, c.Alpha);
            CardText(c, TimeText.Of(n, "h:mm tt"), boldFont, Color.White, cx - radius - 10 * s, r.Top + 69 * s, radius * 2 + 20 * s, 18 * s, StringAlignment.Center);
            float x = r.Left + 34 + radius * 2, w = r.Right - 18 - x, y = r.Top + 10 * s;
            List<string> cities = ClockCities.All();
            if (cities.Count == 0) CardText(c, "Click to add cities", bodyFont, Secondary, x, r.Top + 36 * s, w, 20 * s);
            foreach (string city in cities.Take(3))
            {
                DateTime t = ClockCities.In(city);
                ClockCities.Face(c.G, x + 10 * s, y + 12 * s, 10 * s, t, false, c.Alpha);
                CardText(c, city, nameFont, Color.White, x + 24 * s, y + 2 * s, w - 106 * s, 20 * s);
                CardText(c, TimeText.Of(t, "h:mm tt"), bodyFont, Secondary, r.Right - 18 - 84 * s, y + 2 * s, 84 * s, 20 * s, StringAlignment.Far);
                y += 25 * s;
            }
        }

        public static bool CanOpenTimers { get { return Enabled && live != null && MultiTimerOn; } }

        // Waits for the menu bar panel to close first, then springs the island open on its timers.
        public static void OpenTimersFromBar()
        {
            var wait = new System.Windows.Forms.Timer { Interval = 250 };
            wait.Tick += (s, e) =>
            {
                wait.Dispose();
                IslandForm f = live;
                if (f == null || f.IsDisposed || !Enabled) return;
                sheetOwner = f;
                f.ClosePanel();
                IslandSheet.HandBack = f.TakeBack;
                IslandSheet.BackToStack = IslandSheet.HandBack;
                IslandSheet.Open("multitimer", (int)f.CompactW, IdleH, (int)f.CompactW, IdleH, Ds);
            };
            wait.Start();
        }

        internal sealed class WorldClockView : SheetView
        {
            readonly LineInput input = new LineInput(40);
            public override string Title { get { return "Clock"; } }
            public override string Symbol { get { return "clockface"; } }
            public override Color Tint { get { return ClockCities.Orange; } }
            public override int RefreshMs { get { return 530; } }

            public override void Typed(char c) { input.Type(c); S.ScrollTop(); S.Changed(); }

            public override bool Key(Keys key)
            {
                if (key == Keys.Return)
                {
                    List<string> found = ClockCities.Search(input.Text, 1);
                    if (found.Count > 0) Pick(found[0]);
                    return true;
                }
                if (!input.Key(key)) return false;
                S.Changed(); return true;
            }

            void Pick(string city) { ClockCities.Add(city); input.Clear(); S.ScrollTop(); S.Changed(); }

            public override void Draw(Graphics g, RectangleF p, int a)
            {
                float s = S.Ds, left = p.Left + 18, w = p.Width - 36, y = p.Top + 4 * s;
                DateTime n = DateTime.Now;
                ClockCities.Face(g, left + 50 * s, y + 50 * s, 50 * s, n, true, a);
                S.Say(g, TimeText.Of(n, "h:mm tt"), S.Huge, S.White(a), new RectangleF(left + 116 * s, y + 18 * s, w - 116 * s, 46 * s));
                S.Say(g, n.ToString("dddd, d MMMM"), S.Row, S.Gray(a), new RectangleF(left + 118 * s, y + 66 * s, w - 118 * s, 20 * s));
                y += 112 * s;
                var field = new RectangleF(left, y, w, 32 * s);
                S.Round(g, field, 10 * s, S.Fill(a));
                input.Draw(g, new RectangleF(field.Left + 10, field.Top, field.Width - 20, field.Height), S.Row, S.White(a), IslandSheet.A(ClockCities.Orange, a), S.Faint(a), "Add a city", true);
                y += 40 * s;

                bool searching = input.Text.Trim().Length > 0;
                List<string> list = searching ? ClockCities.Search(input.Text, 20) : ClockCities.All();
                var area = RectangleF.FromLTRB(p.Left, y, p.Right, p.Bottom);
                float rh = 44 * s;
                S.ScrollLimit(list.Count * rh - area.Height);
                if (list.Count == 0) S.Say(g, searching ? "No matching city" : "No cities", S.Caption, S.Faint(a), new RectangleF(left, y + 12 * s, w, 22 * s), StringAlignment.Center);
                var state = g.Save();
                g.SetClip(area, CombineMode.Intersect);
                float ry = y - S.Scroll;
                foreach (string item in list)
                {
                    string city = item;
                    var row = new RectangleF(left, ry, w, rh - 6 * s);
                    ry += rh;
                    if (row.Bottom < area.Top || row.Top > area.Bottom) continue;
                    bool whole = row.Top >= area.Top - 2 && row.Bottom <= area.Bottom + 2; // clipped rows take no clicks
                    S.Round(g, row, 12 * s, S.Fill(a));
                    DateTime t = ClockCities.In(city);
                    ClockCities.Face(g, row.Left + 22 * s, row.Top + row.Height / 2, 13 * s, t, false, a);
                    float x = row.Left + 42 * s;
                    S.Say(g, city, S.Row, S.White(a), new RectangleF(x, row.Top + 2 * s, 170 * s, 19 * s));
                    S.Say(g, ClockCities.Offset(t), S.Small, S.Gray(a), new RectangleF(x, row.Top + 20 * s, 170 * s, 15 * s));
                    float bh = 24 * s, by = row.Top + (row.Height - bh) / 2;
                    if (searching)
                    {
                        if (whole) S.Button(g, new RectangleF(row.Right - 62 * s, by, 54 * s, bh), "Add", ClockCities.Orange, a, () => Pick(city));
                        continue;
                    }
                    S.Say(g, TimeText.Of(t, "h:mm tt"), S.Row, S.White(a), new RectangleF(row.Right - 160 * s, row.Top, 80 * s, row.Height), StringAlignment.Far);
                    if (!whole) continue;
                    S.Button(g, new RectangleF(row.Right - 72 * s, by, 30 * s, bh), "↑", Color.White, a, () => { ClockCities.MoveUp(city); S.Changed(); });
                    S.Button(g, new RectangleF(row.Right - 38 * s, by, 30 * s, bh), "−", Color.FromArgb(255, 69, 58), a, () => { ClockCities.Remove(city); S.Changed(); });
                }
                g.Restore(state);
            }
        }
    }
}
