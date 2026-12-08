// Smart Stack card order: saved order and hidden cards, plus the "Card order" list in Settings > Dynamic Island.
// Settings (dock.txt): island-card-order, island-cards-off (comma-separated card ids).

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace MacDock
{
    static class IslandCardOrder
    {
        const string OrderKey = "island-card-order", OffKey = "island-cards-off";

        // Built-in cards in their default order. Listed here because Settings can open before the island registers them.
        static readonly string[,] Known =
        {
            { "media", "Now Playing" }, { "activities", "Live activities" }, { "calendar", "Calendar" },
            { "weather", "Weather and clocks" }, { "reminders", "Reminders" }, { "worldclock", "Clock" }, { "screenshot", "Screenshot" }, { "rings", "Focus and habit rings" },
            { "lenovo", "Shortcuts (Lenovo)" }, { "tools", "Tools" },
            { "image-reducer", "Reduce image size" }, { "image-converter", "Convert images" },
            { "battery", "Batteries" }, { "system", "System activity rings" }, { "storage", "Storage" }, { "pcmanager", "PC Manager" }, { "activitymon", "Activity Monitor" }, { "calculator", "Calculator" }, { "quicklook", "Quick Look" },
            { "network", "Connectivity" }, { "month", "Month calendar" }, { "sun", "Sunrise and sunset" },
            { "moonphase", "Moon phase" }, { "screentime", "Screen Time" }, { "note", "Quick Note" }, { "photo", "Wallpaper" },
            { "yearprogress", "Time progress" }, { "countdown", "Countdown" }, { "converter", "Unit converter" },
            { "recentfiles", "Recent files" }, { "recentplayed", "Recently played" }, { "memories", "Photo memories" },
            { "ai-apps", "AI Apps" },
            { "liveactivity", "Live activity" }, { "multitimer", "Timers and laps" }, { "shotstrip", "Recent screenshots" }, { "controls", "Controls" }, { "siri", "Siri" }, { "search", "Search" }, { "watchlist", "Watchlist (online)" }, { "translate", "Translate and currency" }, { "quote", "Daily quote" }, { "word", "Word of the day" }, { "tips", "Tips" }
        };
        static readonly List<string> extra = new List<string>(); // registered cards not listed above

        public static void Know(string id)
        {
            for (int i = 0; i < Known.GetLength(0); i++) if (Known[i, 0] == id) return;
            lock (extra) if (!extra.Contains(id)) extra.Add(id);
        }

        public static string Name(string id)
        {
            for (int i = 0; i < Known.GetLength(0); i++) if (Known[i, 0] == id) return Known[i, 1];
            return id.Length == 0 ? id : char.ToUpper(id[0]) + id.Substring(1).Replace('-', ' ');
        }

        static List<string> Read(string key)
        {
            return (SetCfg.Get(key) ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).ToList();
        }

        // Saved cards first in saved order; cards that aren't in the list go to the end in their default order.
        static IEnumerable<T> Sort<T>(IEnumerable<T> items, Func<T, string> id)
        {
            List<string> saved = Read(OrderKey);
            return items.OrderBy(x => { int i = saved.IndexOf(id(x)); return i < 0 ? int.MaxValue : i; });
        }

        public static List<IIslandCard> Apply(List<IIslandCard> cards)
        {
            List<string> off = Read(OffKey);
            return Sort(cards.Where(c => !off.Contains(c.Id)), c => c.Id).ToList();
        }

        public static List<string> All()
        {
            var l = new List<string>();
            for (int i = 0; i < Known.GetLength(0); i++) l.Add(Known[i, 0]);
            lock (extra) l.AddRange(extra);
            return Sort(l, s => s).ToList();
        }

        public static bool Shown(string id) { return !Read(OffKey).Contains(id); }

        public static void SetShown(string id, bool on)
        {
            List<string> off = Read(OffKey);
            off.Remove(id);
            if (!on) off.Add(id);
            SetCfg.Set(OffKey, off.Count == 0 ? null : string.Join(",", off.ToArray()), false);
        }

        // The listed cards take, in their new order, the places they held among all cards; others (another row) stay put.
        public static void Save(List<string> order)
        {
            List<string> all = All();
            var listed = new HashSet<string>(order);
            int k = 0;
            for (int i = 0; i < all.Count && k < order.Count; i++) if (listed.Contains(all[i])) all[i] = order[k++];
            for (; k < order.Count; k++) all.Add(order[k]);
            SetCfg.Set(OrderKey, string.Join(",", all.Distinct().ToArray()), false);
        }
        public static void Reset() { SetCfg.Set(OrderKey, null, false); }
    }

    // A settings card whose rows can be dragged, or moved with the up and down buttons.
    sealed class CardOrderList : Control
    {
        static int RowH { get { return SetCard.RowH; } }
        static int UpX { get { return SetUi.S(128); } }
        static int DownX { get { return SetUi.S(96); } }
        static int BtnW { get { return SetUi.S(28); } }
        static float F(float v) { return SetUi.F(v); }

        sealed class Item { public string Id; public Spring Y; public SetToggle Switch; }

        readonly List<Item> items = new List<Item>();
        readonly FrameClock clock = new FrameClock();
        VsyncDriver vsync;
        Item drag;
        int grabY, hotRow = -1, hotBtn;
        bool moved;

        Func<string, string> name = IslandCardOrder.Name;
        Action<List<string>> save = IslandCardOrder.Save;

        // Any other list of switchable, orderable things (the island's tabs).
        public CardOrderList(List<string> ids, Func<string, string> name, Func<string, bool> shown, Action<string, bool> set, Action<List<string>> save)
        {
            Init(); this.name = name; this.save = save;
            foreach (string id in ids) AddItem(id, shown(id), set);
            Height = items.Count * RowH;
        }

        void Init()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = SetUi.Content;
        }

        public CardOrderList(int row = -1) // -1: every card
        {
            Init();
            foreach (string id in IslandCardOrder.All())
                if (row < 0 || IslandStackRows.RowOf(id) == row) AddItem(id, IslandCardOrder.Shown(id), IslandCardOrder.SetShown);
            Height = items.Count * RowH;
        }

        void AddItem(string id, bool on, Action<string, bool> set)
        {
            var t = new SetToggle { On = on };
            t.Changed += (s, e) => set(id, t.On);
            items.Add(new Item { Id = id, Y = new Spring(items.Count * RowH), Switch = t });
            Controls.Add(t);
        }

        public void ResetOrder()
        {
            IslandCardOrder.Reset();
            List<string> order = IslandCardOrder.All();
            items.Sort((a, b) => order.IndexOf(a.Id).CompareTo(order.IndexOf(b.Id)));
            Animate();
        }

        void PlaceSwitches()
        {
            foreach (Item it in items)
                it.Switch.Location = new Point(Width - SetUi.S(12) - it.Switch.Width, (int)Math.Round(it.Y.Value) + (RowH - it.Switch.Height) / 2);
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); PlaceSwitches(); }

        void Animate()
        {
            if (!IsHandleCreated) return;
            if (vsync == null) vsync = new VsyncDriver(this, Step);
            if (!vsync.Active) { clock.Reset(); vsync.Wake(); }
        }

        void Step()
        {
            if (IsDisposed) return;
            double dt = vsync.Frame(clock.Next());
            bool busy = false;
            for (int i = 0; i < items.Count; i++)
            {
                Item it = items[i];
                if (it == drag && moved) continue;
                double to = i * RowH;
                if (it.Y.IsSettled(to, 0.4)) it.Y.Snap(to);
                else { it.Y.Step(to, 22, 0.9, dt); busy = true; }
            }
            PlaceSwitches();
            Invalidate(true);
            if (!busy) vsync.Sleep();
        }

        // 1 = up, -1 = down, 0 = the row itself.
        int ButtonAt(int x)
        {
            if (x >= Width - UpX && x < Width - UpX + BtnW) return 1;
            if (x >= Width - DownX && x < Width - DownX + BtnW) return -1;
            return 0;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            int i = e.Y / RowH;
            if (e.Button != MouseButtons.Left || i < 0 || i >= items.Count) return;
            int b = ButtonAt(e.X);
            if (b != 0)
            {
                int j = i - b;
                if (j < 0 || j >= items.Count) return;
                Item it = items[i]; items[i] = items[j]; items[j] = it;
                Save();
                Animate();
                return;
            }
            drag = items[i]; moved = false;
            grabY = e.Y - (int)drag.Y.Value;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (drag == null)
            {
                int row = e.Y / RowH, b = ButtonAt(e.X);
                Cursor = b != 0 ? Cursors.Hand : Cursors.SizeNS;
                if (row != hotRow || b != hotBtn) { hotRow = row; hotBtn = b; Invalidate(); }
                return;
            }
            int y = Math.Max(0, Math.Min(Height - RowH, e.Y - grabY));
            if (!moved && Math.Abs(y - drag.Y.Value) < 4) return;
            moved = true;
            drag.Y.Snap(y);
            drag.Switch.BringToFront();
            int from = items.IndexOf(drag), at = Math.Max(0, Math.Min(items.Count - 1, (y + RowH / 2) / RowH));
            if (at != from) { items.RemoveAt(from); items.Insert(at, drag); }
            PlaceSwitches();
            Invalidate(true);
            Animate();
        }

        void Drop()
        {
            if (drag == null) return;
            bool changed = moved;
            drag = null; moved = false;
            if (changed) { Save(); Animate(); }
        }

        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); Drop(); }
        protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); if (!Capture) Drop(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hotRow = -1; Invalidate(); }

        void Save() { save(items.Select(i => i.Id).ToList()); }

        protected override void Dispose(bool disposing)
        {
            if (disposing && vsync != null) { vsync.Dispose(); vsync = null; }
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(SetUi.Content);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = SetUi.Round(new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), F(14)))
            {
                using (var b = new SolidBrush(SetUi.Card)) g.FillPath(b, path);
                using (var p = new Pen(SetUi.CardLine)) g.DrawPath(p, path);
            }
            using (var p = new Pen(SetUi.RowLine))
                for (int i = 1; i < items.Count; i++) g.DrawLine(p, F(16), i * RowH, Width - F(16), i * RowH);
            for (int i = 0; i < items.Count; i++) if (items[i] != drag || !moved) PaintRow(g, i);
            if (drag != null && moved) PaintRow(g, items.IndexOf(drag)); // on top of the rows it passes
        }

        void PaintRow(Graphics g, int i)
        {
            Item it = items[i];
            float y = (float)it.Y.Value, mid = y + RowH / 2f;
            if (it == drag && moved)
                using (var path = SetUi.Round(new RectangleF(F(4.5f), y + F(2.5f), Width - F(9), RowH - F(5)), F(10)))
                {
                    using (var b = new SolidBrush(SetUi.Card)) g.FillPath(b, path);
                    using (var b = new SolidBrush(Color.FromArgb(60, 10, 132, 255))) g.FillPath(b, path);
                }
            using (var pen = new Pen(SetUi.Chevron, F(1.6f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                for (int k = -1; k <= 1; k++) g.DrawLine(pen, F(16), mid + k * F(4), F(28), mid + k * F(4)); // grip
            SetText.DrawText(g, name(it.Id), Typography.Body(), new Rectangle(SetUi.S(40), (int)Math.Round(y), Math.Max(0, Width - UpX - SetUi.S(48)), RowH), SetUi.Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.Left);
            PaintArrow(g, i, 1, Width - UpX, mid, i > 0);
            PaintArrow(g, i, -1, Width - DownX, mid, i < items.Count - 1);
        }

        void PaintArrow(Graphics g, int row, int dir, int x, float mid, bool enabled)
        {
            if (enabled && drag == null && hotRow == row && hotBtn == dir)
                using (var b = new SolidBrush(SetUi.HoverFill)) g.FillEllipse(b, x, mid - BtnW / 2f, BtnW, BtnW);
            float cx = x + BtnW / 2f;
            using (var pen = new Pen(Color.FromArgb(enabled ? 255 : 70, SetUi.Dim), F(1.8f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawLines(pen, new[] { new PointF(cx - F(5), mid + F(2.5f) * dir), new PointF(cx, mid - F(2.5f) * dir), new PointF(cx + F(5), mid + F(2.5f) * dir) });
        }
    }

    sealed partial class SettingsForm
    {
        void CardOrderSettings()
        {
            Head("Smart Stack layout");
            RowSettings(NewCard());
            int rowsShown = IslandStackRows.Count;
            var lists = new List<CardOrderList>();
            for (int r = 0; r < rowsShown; r++)
            {
                Head(rowsShown > 1 ? "Row " + (r + 1) + " card order" : "Smart Stack card order");
                var one = new CardOrderList(rowsShown > 1 ? r : -1) { Tag = "card-order" };
                Add(one);
                lists.Add(one);
            }
            if (IslandStackRows.Requested > 1) RowCardLists();
            SetCard c = NewCard();
            Link(c, "Reset order", null, () => { foreach (CardOrderList one in lists) one.ResetOrder(); });
            Toggle(c, "Smart Rotate (show the most relevant card)", SetCfg.GetBool("island-smart-rotate", false), v => SetCfg.SetBool("island-smart-rotate", v));
            Toggle(c, "Widget Suggestions (add a card while it is relevant)", SetCfg.GetBool("island-suggestions", false), v => SetCfg.SetBool("island-suggestions", v));
            Note("Drag cards to reorder them; a switch hides a card.");
        }
    }
}
