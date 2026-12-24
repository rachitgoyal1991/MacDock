// "Edit Controls", as in macOS Tahoe: the Control Center grid in edit mode on the right (remove badges, drag to
// rearrange, corner resize, empty slots) and the controls sheet on its left. A dragged control rides in its own small
// window that only moves, so dragging costs no redraw. No hooks: Esc is polled while MacDock is in front.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Windows.Forms;

namespace MacDock
{
    // How one control looks while editing and in the sheet. Rects and s (DPI scale) are in pixels.
    static class CcPaint
    {
        public static StringFormat Centered(bool wrap)
        {
            var f = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter };
            if (!wrap) f.FormatFlags |= StringFormatFlags.NoWrap;
            return f;
        }

        public static void Prepare(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            Typography.Prepare(g);
        }

        public static void Fill(Graphics g, RectangleF r, float radius, Color c)
        {
            if (r.Width < 1 || r.Height < 1) return;
            using (var path = Layered.RoundedRect(r, Math.Min(radius, Math.Min(r.Width, r.Height) / 2f)))
            using (var b = new SolidBrush(c)) g.FillPath(b, path);
        }

        public static float Radius(RectangleF r, float s)
        {
            return Math.Min(Math.Min(r.Width, r.Height) / 2f, r.Height > (CcLayout.Unit + 8) * s ? CcLayout.CardRadius * s : CcLayout.Unit * s / 2f);
        }

        // Icon and text of a control on top of an already painted tile.
        public static void Content(Graphics g, CcInfo info, RectangleF r, float s, bool light = false)
        {
            string name = Panels.CcName(info.Id) ?? info.Name;
            Font title = CcText.Heading(), small = CcText.Caption();
            Color fg = light ? Color.FromArgb(28, 28, 30) : Color.White; // "light": on bright glass
            float u = CcLayout.Unit * s;
            using (var tb = new SolidBrush(fg))
            using (var gray = new SolidBrush(Color.FromArgb(160, fg)))
            using (var left = Typography.Format())
            {
                if (info.Id == "display" || info.Id == "sound")
                {
                    g.DrawStringAA(name, title, tb, new RectangleF(r.Left + 18 * s, r.Top + 8 * s, r.Width - 30 * s, 20 * s), left);
                    var track = new RectangleF(r.Left + 36 * s, r.Top + r.Height - 23 * s, r.Width - 74 * s, 6 * s);
                    Fill(g, track, 3 * s, Color.FromArgb(light ? 34 : 70, fg));
                    Fill(g, new RectangleF(track.X, track.Y, track.Width * 0.38f, track.Height), 3 * s, fg);
                    bool sun = info.Id == "display";
                    CcGlyphs.Draw(g, sun ? "sunmin" : "speaker", r.Left + 20 * s, track.Y + 3 * s, 0.68f * s, fg);
                    CcGlyphs.Draw(g, sun ? "warm" : "speakerwave", r.Right - 19 * s, track.Y + 3 * s, 0.75f * s, fg);
                    return;
                }
                if (info.Id == "now")
                {
                    Fill(g, new RectangleF(r.Left + 18 * s, r.Top + 16 * s, 40 * s, 40 * s), 9 * s, Color.FromArgb(light ? 40 : 52, fg));
                    CcGlyphs.Draw(g, "music.note", r.Left + 38 * s, r.Top + 36 * s, s, fg);
                    g.DrawStringAA(name, title, tb, new RectangleF(r.Left + 18 * s, r.Top + 67 * s, r.Width - 28 * s, 20 * s), left);
                    float cx = r.Left + r.Width / 2f, by = r.Bottom - 25 * s;
                    CcGlyphs.Draw(g, "backward", cx - 40 * s, by, 0.9f * s, fg);
                    CcGlyphs.Draw(g, "play", cx, by, s, fg);
                    CcGlyphs.Draw(g, "forward", cx + 40 * s, by, 0.9f * s, fg);
                    return;
                }
                if (info.Id == "stage" || info.Id == "widgets")
                {
                    bool stage = info.Id == "stage";
                    CcGlyphs.Draw(g, stage ? "stage" : "grid", r.Left + Math.Min(u, r.Width / 2f) / 2f, r.Top + r.Height / 2f, 1.1f * s, fg);
                    CcGlyphs.Draw(g, stage ? "mirror" : "sidebar", r.Right - Math.Min(u, r.Width / 2f) / 2f, r.Top + r.Height / 2f, 1.1f * s, fg);
                    return;
                }
                if (r.Width < u * 1.4f && r.Height < u * 1.4f)
                {
                    CcGlyphs.Draw(g, info.Glyph, r.Left + r.Width / 2f, r.Top + r.Height / 2f, 1.15f * s * r.Width / u, fg);
                    return;
                }
                string text = info.Id == "battery" && SystemInfo.HasBattery ? SystemInfo.BatteryPercent + "%" : name;
                float icon = 40 * s;
                bool card = r.Height > u * 1.4f;
                var ic = card ? new RectangleF(r.Left + 16 * s, r.Top + 16 * s, icon, icon) : new RectangleF(r.Left + 12 * s, r.Top + (r.Height - icon) / 2f, icon, icon);
                using (var b = new SolidBrush(Color.FromArgb(light ? 24 : 62, fg))) g.FillEllipse(b, ic);
                CcGlyphs.Draw(g, info.Glyph, ic.X + icon / 2, ic.Y + icon / 2, 1.05f * s, fg);
                RectangleF tr = card ? new RectangleF(r.Left + 16 * s, r.Bottom - 52 * s, r.Width - 28 * s, 38 * s) : new RectangleF(r.Left + 60 * s, r.Top + 8 * s, r.Width - 70 * s, r.Height - 16 * s);
                if (tr.Width < 8) return;
                using (var wrap = new StringFormat(StringFormat.GenericTypographic) { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisWord })
                {
                    // a single word that is a little too long gets smaller instead of breaking
                    float wide = text.IndexOf(' ') >= 0 ? 0 : g.MeasureString(text, title, new PointF(0, 0), StringFormat.GenericTypographic).Width + 2;
                    if (wide <= tr.Width) g.DrawStringAA(text, title, tb, tr, wrap);
                    else using (var less = new Font(title.FontFamily, Math.Max(title.Size * 0.7f, title.Size * tr.Width / wide * 0.97f), title.Style, title.Unit)) g.DrawStringAA(text, less, tb, tr, wrap);
                }
            }
        }

        public static void Tile(Graphics g, CcInfo info, RectangleF r, float s, Bitmap backdrop, Point backdropOrigin)
        {
            GlassPanel.DrawGlass(g, Rectangle.Round(r), Radius(r, s), false, 0, backdrop, backdropOrigin, true);
            Content(g, info, r, s);
        }
    }

    // A per-pixel-alpha tool window the editor presents itself.
    class CcLayer : Form
    {
        readonly int exStyle;
        public Surface Surface;
        public CcLayer(bool activates, bool clickThrough)
        {
            exStyle = 0x80000 | 0x80 | (activates ? 0 : 0x08000000) | (clickThrough ? 0x20 : 0);
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual;
            this.activates = activates;
        }
        readonly bool activates;
        protected override CreateParams CreateParams { get { CreateParams cp = base.CreateParams; cp.ExStyle |= exStyle; return cp; } }
        protected override bool ShowWithoutActivation { get { return !activates; } }
        public void Place(Rectangle r)
        {
            Bounds = r;
            if (Surface == null || Surface.Width != r.Width || Surface.Height != r.Height) { if (Surface != null) Surface.Dispose(); Surface = new Surface(r.Width, r.Height); }
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing && Surface != null) { Surface.Dispose(); Surface = null; }
            base.Dispose(disposing);
        }
    }

    static class CcEditor
    {
        static CcEditSession session;
        public static bool Active { get { return session != null && !session.Closing; } }
        public static bool SheetShown { get { return session != null && session.SheetShown; } }
        public static bool Showing { get { return session != null; } } // open or still animating away

        public static void Open(Point anchor, int barBottom)
        {
            if (Active) return;
            Close(); // one that is still animating away
            try { session = new CcEditSession(anchor, barBottom); session.Show(); GlassPanel.CutAllControlPanels(); }
            catch (Exception ex) { Program.Log(ex); Close(); }
            RefreshBar();
        }

        public static void Close()
        {
            CcEditSession s = session;
            if (s == null) return;
            session = null;
            s.Dispose();
            RefreshBar();
            MemTrim.Soon(400);
        }

        public static void ToggleSheet() { if (Active) { session.ToggleSheet(); RefreshBar(); } }

        // Animated close. "then" (Done: show the panel again) runs once the sheet has gone.
        public static void Dismiss(Action then)
        {
            if (!Active) return;
            session.BeginClose(then);
            RefreshBar();
        }

        internal static void Finished(CcEditSession s, Action then)
        {
            if (session != s) return;
            if (then == null) { Close(); return; }
            session = null;
            GlassPanel.Hand(s.backdrop == null ? null : s.backdrop.Clone(new Rectangle(Point.Empty, s.backdrop.Size), s.backdrop.PixelFormat), s.backAt);
            GlassPanel.NextInstant = true; // the panel takes the grid's place without an animation of its own
            try { then(); } catch (Exception ex) { Program.Log(ex); }
            GlassPanel.NextInstant = false;
            GlassPanel.Hand(null, Rectangle.Empty); // not used after all
            var later = new Timer { Interval = 60 }; // the grid stays until the panel has painted
            later.Tick += (o, e) => { later.Stop(); later.Dispose(); s.Dispose(); MemTrim.Soon(400); };
            later.Start();
        }

        static void RefreshBar() { TopBar bar = TopBar.CcHost; if (bar != null && !bar.IsDisposed) bar.CcRefresh(); }
    }

    sealed partial class CcEditSession : IDisposable
    {
        sealed class Tile
        {
            public CcItem Item;
            public Spring X, Y, W, H, Pop;
            public Rectangle Target;           // pixels, in the grid window
            public bool Placed, Removing;
            public Bitmap Sprite; public bool Bright;
        }

        const double OpenSec = 0.32, CloseSec = 0.22;
        const int Pad = 24;                    // logical room around the grid for badges, shadows and the resize arc
        readonly float s;                      // DPI scale
        readonly Point anchor;
        readonly int barBottom;
        readonly Rectangle screen;
        readonly int floor;                    // the sheet and the grid end above the dock
        readonly List<Tile> tiles = new List<Tile>();
        readonly CcLayer grid = new CcLayer(false, false), ghost = new CcLayer(false, true);
        readonly VsyncDriver vsync;
        readonly FrameClock clock = new FrameClock();
        readonly Timer poll = new Timer { Interval = 30 };
        readonly List<CapUse> uses;
        internal Bitmap backdrop; internal Rectangle backAt; // the blurred screen, and which part of the screen it is
        double progress;                       // opening 0..1: badges and empty places appear
        bool closing;
        Action afterClose;
        int top;                               // y of the first grid row in the grid window
        bool wasEscape, modal, disposed, running;

        // pointer state
        Tile pressed, resizing, hot;
        Point pressAt;                         // screen coordinates

        // the control being dragged
        CcInfo dragInfo;
        Size dragSize;                         // in cells
        Tile dragTile;                         // its grid tile (null when it comes from the sheet and is not over the grid)
        bool dragging, fromGrid, overBar, landing;
        PointF grab;                           // cursor offset inside the ghost, pixels
        Spring ghostScale = new Spring(1), ghostX, ghostY;
        PointF landAt;
        float ghostDrawn = -1;
        Bitmap ghostSprite;

        int Px(float v) { return (int)Math.Round(v * s); }

        public CcEditSession(Point anchor, int barBottom)
        {
            this.anchor = anchor;
            this.barBottom = barBottom;
            s = Panels.CcScale(anchor); // the panel's scale, so the tiles do not jump
            PanelRow.Scale = s;
            screen = Screen.FromPoint(anchor).Bounds;
            floor = DockForm.ClearBottom(Screen.FromPoint(anchor));
            uses = CcPrivacy.On ? CcPrivacy.Last : new List<CapUse>();

            // Same horizontal place as the panel, so the tiles do not jump when editing starts.
            int panelW = Px(CcLayout.Width) + 40;
            int left = Math.Max(screen.Left, Math.Min(anchor.X - panelW / 2, screen.Right - panelW)) + 20 - Px(Pad);
            int y = anchor.Y + 6 - Px(Pad) / 2;
            var bounds = new Rectangle(left, Math.Max(barBottom, y), Px(CcLayout.Width + Pad * 2), floor - Math.Max(barBottom, y));
            top = anchor.Y + 6 - bounds.Top + (uses.Count > 0 ? Px(28 + CcLayout.Gap) : 0);

            CreateSheet(bounds.Left);
            if (!LiveBlur.On)
            {
                backdrop = GlassPanel.CleanCopy(out backAt);
                if (backdrop == null) backdrop = GlassPanel.Snapshot(backAt = bounds);
            }
            grid.Place(bounds);

            // Exactly what the panel shows, so nothing moves.
            foreach (CcItem item in CcLayout.Load())
                if (!(item.Id == "shot" && !ScreenCapture.TileShot) && !(item.Id == "rec" && !ScreenCapture.TileRec))
                    tiles.Add(new Tile { Item = item });
            displayRows = Math.Max(1, Displays.Shown().Count);
            Arrange(true);
            foreach (Tile t in tiles) t.Pop = new Spring(1); // tiles stay where the panel showed them
            if (Motion.Reduced) progress = 1;

            grid.MouseDown += GridDown;
            grid.MouseMove += (o, e) => PointerMove();
            grid.MouseUp += (o, e) => PointerUp();
            grid.MouseLeave += (o, e) => { if (hot != null && resizing == null) { hot = null; Wake(); } };
            vsync = new VsyncDriver(grid, Step);
            poll.Tick += (o, e) => Poll();
        }

        public void Show()
        {
            grid.Show();
            ShowSheet();
            poll.Start();
            Frame();
            Wake();
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            poll.Stop(); poll.Dispose();
            vsync.Dispose();
            DisposeSheet();
            grid.Dispose(); ghost.Dispose();
            foreach (Tile t in tiles) if (t.Sprite != null) t.Sprite.Dispose();
            if (ghostSprite != null) ghostSprite.Dispose();
            if (backdrop != null) { CcShadow.Forget(backdrop); LiquidGlass.Forget(backdrop); backdrop.Dispose(); }
        }

        void Wake()
        {
            if (disposed || running) return;
            running = true;
            clock.Reset();
            vsync.Wake();
        }

        void Save() { CcLayout.Save(tiles.Where(t => !t.Removing).Select(t => t.Item).ToList()); }

        // ---------- layout ----------

        Rectangle CellRect(Rectangle c)
        {
            int step = Px(CcLayout.Unit + CcLayout.Gap), gap = Px(CcLayout.Gap);
            return new Rectangle(Px(Pad) + c.X * step, top + c.Y * step, c.Width * step - gap, c.Height * step - gap);
        }

        int usedRows, displayRows = 1;         // the panel gives each screen its own slider row
        void Arrange(bool snap)
        {
            List<Tile> live = tiles.Where(t => !t.Removing).ToList();
            Rectangle[] cells = CcLayout.Pack(live.Select(t => t.Item.Id == "display" ? new CcItem("display", t.Item.W, displayRows) : t.Item).ToList());
            usedRows = 0;
            for (int i = 0; i < live.Count; i++)
            {
                Tile t = live[i];
                t.Target = CellRect(cells[i]);
                usedRows = Math.Max(usedRows, cells[i].Bottom);
                if (snap || !t.Placed || Motion.Reduced)
                {
                    t.X.Snap(t.Target.X); t.Y.Snap(t.Target.Y); t.W.Snap(t.Target.Width); t.H.Snap(t.Target.Height);
                    t.Placed = true;
                }
            }
        }

        // ---------- drawing ----------

        // "bare": only the contents (Frame draws the tile's Liquid Glass under them); "bright": for bright glass.
        Bitmap Render(CcInfo info, int w, int h, bool bare = false, bool bright = false)
        {
            int m = Px(14);
            var bmp = new Bitmap(w + m * 2, h + m * 2, PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                CcPaint.Prepare(g);
                if (bare) CcPaint.Content(g, info, new RectangleF(m, m, w, h), s, bright);
                else CcPaint.Tile(g, info, new RectangleF(m, m, w, h), s, null, Point.Empty);
            }
            return bmp;
        }

        void Frame()
        {
            var shapes = new List<GlassShape>();
            using (Graphics g = grid.Surface.Begin())
            {
                CcPaint.Prepare(g);
                if (uses.Count > 0)
                    CcPrivacy.Draw(g, uses, new RectangleF(Px(Pad), top - Px(28 + CcLayout.Gap), Px(CcLayout.Width), Px(28)), CcText.Caption(), s,
                        pill => Glass(g, shapes, Rectangle.Round(pill), pill.Height / 2f));

                // Empty places: every free cell, plus two spare rows under the last control.
                var live = tiles.Where(t => !t.Removing && !(dragging && t == dragTile && !landing)).ToList();
                int step = Px(CcLayout.Unit + CcLayout.Gap);
                int rowsShown = Math.Min(usedRows + 2, (grid.Height - top - Px(52)) / step);
                for (int y = 0; y < rowsShown; y++)
                    for (int x = 0; x < CcLayout.Cols; x++)
                    {
                        Rectangle cell = CellRect(new Rectangle(x, y, 1, 1));
                        var mid = new Point(cell.X + cell.Width / 2, cell.Y + cell.Height / 2);
                        if (live.Any(t => t.Target.Contains(mid))) continue;
                        float a = Appear();
                        CcPaint.Fill(g, cell, cell.Height / 2f, Color.FromArgb((int)(58 * a), 12, 12, 18));
                        using (var rim = new Pen(Color.FromArgb((int)(22 * a), 255, 255, 255)))
                            g.DrawEllipse(rim, cell);
                    }

                foreach (Tile t in tiles)
                {
                    if (dragging && t == dragTile) continue;
                    var r = new RectangleF((float)t.X.Value, (float)t.Y.Value, (float)t.W.Value, (float)t.H.Value);
                    float k = (float)Math.Max(0, t.Pop.Value);
                    if (k < 0.05f) continue;
                    var shown = new RectangleF(r.X + r.Width * (1 - k) / 2, r.Y + r.Height * (1 - k) / 2, r.Width * k, r.Height * k);
                    int w = (int)Math.Round(r.Width), h = (int)Math.Round(r.Height), m = Px(14);
                    var glass = Rectangle.Round(shown);
                    Rectangle u = backAt;
                    var origin = new Point(u.X - grid.Left, u.Y - grid.Top);
                    bool bright = backdrop != null && Theme.Light && LiquidGlass.Luma(backdrop, new Rectangle(t.Target.X - origin.X, t.Target.Y - origin.Y, t.Target.Width, t.Target.Height)) > 205;
                    if (t.Sprite == null || t.Bright != bright || t.Sprite.Width != w + m * 2 || t.Sprite.Height != h + m * 2)
                    {
                        if (t.Sprite != null) t.Sprite.Dispose();
                        t.Sprite = Render(CcLayout.Info(t.Item.Id), w, h, backdrop != null, bright); t.Bright = bright;
                    }
                    if (backdrop != null)
                    {
                        CcShadow.Draw(g, glass, CcPaint.Radius(shown, s));
                        LiquidGlass.Draw(g, glass, CcPaint.Radius(shown, s), s, bright, false, backdrop, origin);
                    }
                    if (Math.Abs(k - 1) < 0.001f) g.DrawImageUnscaled(t.Sprite, (int)Math.Round(r.X) - m, (int)Math.Round(r.Y) - m);
                    else
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                        g.DrawImage(t.Sprite, new RectangleF(shown.X - m * k, shown.Y - m * k, t.Sprite.Width * k, t.Sprite.Height * k));
                    }
                    if (!t.Removing) shapes.Add(new GlassShape(RectangleF.Inflate(shown, -0.5f, -0.5f), CcPaint.Radius(shown, s)));
                }

                // Badges and the resize arc go over every tile.
                float b = Appear(), grown = 0.85f + 0.15f * b; // badges fade in while growing to full size
                foreach (Tile t in tiles)
                {
                    if (t.Removing || (dragging && t == dragTile) || b < 0.01f) continue;
                    PointF c = BadgeAt(t);
                    float rad = Px(9) * grown;
                    using (var fill = new SolidBrush(Color.FromArgb((int)(240 * b), 92, 92, 100))) g.FillEllipse(fill, c.X - rad, c.Y - rad, rad * 2, rad * 2);
                    using (var pen = new Pen(Color.FromArgb((int)(255 * b), Color.White), 1.8f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawLine(pen, c.X - rad * 0.45f, c.Y, c.X + rad * 0.45f, c.Y);
                }
                Tile arc = resizing ?? (dragging ? null : hot);
                if (arc != null && !arc.Removing && CcLayout.Info(arc.Item.Id).Sizes.Length > 1)
                {
                    float right = (float)(arc.X.Value + arc.W.Value), bottom = (float)(arc.Y.Value + arc.H.Value);
                    float rr = CcPaint.Radius(new RectangleF(0, 0, (float)arc.W.Value, (float)arc.H.Value), s);
                    using (var pen = new Pen(Color.White, 4.5f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                        g.DrawArc(pen, right - rr * 2 - 2 * s, bottom - rr * 2 - 2 * s, rr * 2 + 4 * s, rr * 2 + 4 * s, 14, 62);
                }
            }
            LiveBlur.Set(grid, shapes);
            // Solid from the first frame (it replaces the panel); fades only when closing without the panel coming back.
            double alpha = closing && afterClose == null ? Ease(progress) : 1;
            grid.Surface.Present(grid.Handle, grid.Left, grid.Top, (byte)Math.Round(255 * alpha));
        }

        void Glass(Graphics g, List<GlassShape> shapes, Rectangle r, float radius)
        {
            Rectangle u = backAt;
            GlassPanel.DrawGlass(g, r, radius, false, 0, backdrop, new Point(u.X - grid.Left, u.Y - grid.Top), true);
            shapes.Add(new GlassShape(r, radius));
        }

        PointF BadgeAt(Tile t) { return new PointF((float)t.X.Value + Px(8), (float)t.Y.Value + Px(8)); }

        bool NearCorner(Tile t, Point p)
        {
            return Math.Abs(p.X - (t.X.Value + t.W.Value - Px(10))) < Px(18) && Math.Abs(p.Y - (t.Y.Value + t.H.Value - Px(10))) < Px(18);
        }

        // ---------- animation ----------

        void Step()
        {
            if (disposed) return;
            double dt = vsync.Frame(clock.Next());
            PopAnim.Touch();
            bool moving = false;
            moving |= Advance(ref progress, closing ? 0 : 1, dt);
            bool gridDirty = moving;
            for (int i = tiles.Count - 1; i >= 0; i--)
            {
                Tile t = tiles[i];
                double pop = t.Removing ? 0 : 1;
                bool still = t.Pop.IsSettled(pop) && t.X.IsSettled(t.Target.X, 0.3) && t.Y.IsSettled(t.Target.Y, 0.3) && t.W.IsSettled(t.Target.Width, 0.3) && t.H.IsSettled(t.Target.Height, 0.3);
                if (still)
                {
                    if (t.Pop.Value != pop || t.X.Value != t.Target.X || t.Y.Value != t.Target.Y) gridDirty = true;
                    t.Pop.Snap(pop); t.X.Snap(t.Target.X); t.Y.Snap(t.Target.Y); t.W.Snap(t.Target.Width); t.H.Snap(t.Target.Height);
                    if (t.Removing) { if (t.Sprite != null) t.Sprite.Dispose(); tiles.RemoveAt(i); if (hot == t) hot = null; gridDirty = true; }
                    continue;
                }
                if (Motion.Reduced) { t.Pop.Snap(pop); t.X.Snap(t.Target.X); t.Y.Snap(t.Target.Y); t.W.Snap(t.Target.Width); t.H.Snap(t.Target.Height); }
                else
                {
                    if (t.Removing) t.Pop.Step(0, 30, 1, dt); else t.Pop.Step(1, 24, 1, dt);
                    t.X.Step(t.Target.X, 22, 1, dt); t.Y.Step(t.Target.Y, 22, 1, dt);
                    t.W.Step(t.Target.Width, 24, 1, dt); t.H.Step(t.Target.Height, 24, 1, dt);
                }
                moving = gridDirty = true;
            }
            moving |= StepGhost(dt);
            moving |= StepSheet(dt);
            if (gridDirty || dirty) { dirty = false; Frame(); }
            if (!moving) { running = false; vsync.Sleep(); }
            if (closing && progress <= 0 && sheetP <= 0 && !finishing)
            {
                finishing = true;
                Action then = afterClose;
                grid.BeginInvoke(new Action(() => CcEditor.Finished(this, then))); // not from inside the frame driver
            }
        }

        bool finishing;
        public bool Closing { get { return closing; } }

        public void BeginClose(Action then)
        {
            if (closing) return;
            closing = true;
            afterClose = then;
            poll.Stop();
            pressed = resizing = hot = null;
            if (dragging) { ghost.Hide(); dragging = landing = false; dragTile = null; Arrange(true); Save(); }
            grid.Capture = false;
            if (sheet != null && !sheet.IsDisposed && sheet.Visible) sheet.Close();
            running = false;
            Wake();
        }

        // Linear progress toward 0 or 1; the curve is applied when drawing. True while it moves.
        static bool Advance(ref double p, double goal, double dt)
        {
            if (p == goal) return false;
            if (Motion.Reduced) p = goal;
            else p = goal > p ? Math.Min(goal, p + dt / OpenSec) : Math.Max(goal, p - dt / CloseSec);
            return true;
        }

        // cubic-bezier(0.2, 0.8, 0.2, 1)
        static double Ease(double x)
        {
            if (x <= 0) return 0;
            if (x >= 1) return 1;
            double lo = 0, hi = 1, t = x;
            for (int i = 0; i < 24; i++)
            {
                t = (lo + hi) / 2;
                double u = 1 - t, at = 3 * u * u * t * 0.2 + 3 * u * t * t * 0.2 + t * t * t;
                if (at < x) lo = t; else hi = t;
            }
            double v = 1 - t;
            return 3 * v * v * t * 0.8 + 3 * v * t * t * 1.0 + t * t * t;
        }

        float Appear() { return (float)Ease(Math.Min(1, progress * OpenSec / 0.2)); } // badges: about 200 ms

        bool dirty;
        void Redraw() { dirty = true; Wake(); }

        // ---------- pointer ----------

        void GridDown(object sender, MouseEventArgs e)
        {
            if (landing || closing) return;
            Tile on = tiles.LastOrDefault(t => !t.Removing && Rectangle.Inflate(t.Target, Px(6), Px(6)).Contains(e.Location));
            if (on == null) return;
            if (e.Button == MouseButtons.Right)
            {
                if (on.Item.Id != "now" && on.Item.Id != "display" && on.Item.Id != "sound")
                {
                    modal = true;
                    sheet.Hide(); // the name box must not open behind the sheet
                    try { Panels.CcRename(on.Item.Id); } finally { modal = false; if (!disposed && sheetWanted) { sheet.Show(); sheetDirty = true; } }
                    if (disposed) return;
                    if (on.Sprite != null) { on.Sprite.Dispose(); on.Sprite = null; }
                    Redraw();
                }
                return;
            }
            if (e.Button != MouseButtons.Left) return;
            PointF b = BadgeAt(on);
            if (Math.Abs(e.X - b.X) < Px(14) && Math.Abs(e.Y - b.Y) < Px(14))
            {
                on.Removing = true;
                if (on.Item.Id == "shot") ScreenCapture.TileShot = false;
                if (on.Item.Id == "rec") ScreenCapture.TileRec = false;
                Save(); Arrange(false); Redraw(); RenderSheetBase();
                return;
            }
            pressAt = Cursor.Position;
            if (CcLayout.Info(on.Item.Id).Sizes.Length > 1 && NearCorner(on, e.Location)) { resizing = on; grid.Capture = true; Redraw(); return; }
            pressed = on; grid.Capture = true;
            Redraw();
        }

        // Shared by the grid and the sheet: whichever window holds the mouse capture reports the moves.
        void PointerMove()
        {
            if (closing) return;
            Point p = Cursor.Position, local = new Point(p.X - grid.Left, p.Y - grid.Top);
            if (resizing != null) { Resize(local); return; }
            if (dragging && !landing) { DragTo(p); return; }
            if (pressed != null && Moved(p))
            {
                Tile t = pressed; pressed = null;
                grab = new PointF(local.X - (float)t.X.Value, local.Y - (float)t.Y.Value);
                dragTile = t; fromGrid = true;
                StartDrag(CcLayout.Info(t.Item.Id), new Size(t.Item.W, t.Item.H), p);
                return;
            }
            if (SheetPress(p)) return;
            Tile over = tiles.LastOrDefault(t => !t.Removing && Rectangle.Inflate(t.Target, Px(4), Px(4)).Contains(local));
            if (over != hot) { hot = over; Redraw(); }
        }

        bool Moved(Point p) { return Math.Abs(p.X - pressAt.X) > Px(4) || Math.Abs(p.Y - pressAt.Y) > Px(4); }

        // The size whose bottom-right corner is nearest to the pointer.
        void Resize(Point local)
        {
            CcInfo info = CcLayout.Info(resizing.Item.Id);
            Size best = new Size(resizing.Item.W, resizing.Item.H);
            double bestD = double.MaxValue;
            foreach (Size z in info.Sizes)
            {
                double w = z.Width * Px(CcLayout.Unit + CcLayout.Gap) - Px(CcLayout.Gap), h = z.Height * Px(CcLayout.Unit + CcLayout.Gap) - Px(CcLayout.Gap);
                double dx = resizing.Target.X + w - local.X, dy = resizing.Target.Y + h - local.Y, d = dx * dx + dy * dy;
                if (d < bestD) { bestD = d; best = z; }
            }
            if (best.Width == resizing.Item.W && best.Height == resizing.Item.H) return;
            resizing.Item.W = best.Width; resizing.Item.H = best.Height;
            Arrange(false);
            Redraw();
        }

        void PointerUp()
        {
            if (closing) return;
            grid.Capture = false;
            if (resizing != null) { resizing = null; Save(); Redraw(); return; }
            pressed = null;
            if (dragging && !landing) Drop(Cursor.Position);
        }

        // ---------- dragging ----------

        Size DragPixels()
        {
            int step = Px(CcLayout.Unit + CcLayout.Gap), gap = Px(CcLayout.Gap);
            return new Size(dragSize.Width * step - gap, dragSize.Height * step - gap);
        }

        void StartDrag(CcInfo info, Size cells, Point p)
        {
            dragging = true; landing = false; overBar = false;
            dragInfo = info; dragSize = cells;
            Size z = DragPixels();
            if (ghostSprite != null) ghostSprite.Dispose();
            ghostSprite = Render(info, z.Width, z.Height);
            ghostScale = new Spring(1); ghostDrawn = -1; hot = null;
            ghost.Place(new Rectangle(p.X, p.Y, (int)(ghostSprite.Width * 1.15f) + 2, (int)(ghostSprite.Height * 1.15f) + 2));
            PresentGhost(new PointF(p.X - grab.X, p.Y - grab.Y));
            ghost.Show();
            Redraw();
        }

        // Places the ghost so the tile's top-left (unscaled) is at "at"; pixels are sent only while its scale changes.
        void PresentGhost(PointF at)
        {
            ghostX.Value = at.X; ghostY.Value = at.Y;
            float k = (float)ghostScale.Value;
            Size z = DragPixels();
            int x = (int)Math.Round(at.X + z.Width / 2f - ghost.Width / 2f), y = (int)Math.Round(at.Y + z.Height / 2f - ghost.Height / 2f);
            if (Math.Abs(k - ghostDrawn) < 0.002f) { ghost.Location = new Point(x, y); Surface.Move(ghost.Handle, x, y, 245); return; }
            ghostDrawn = k;
            var shown = new RectangleF(ghost.Width / 2f - z.Width * k / 2, ghost.Height / 2f - z.Height * k / 2, z.Width * k, z.Height * k);
            using (Graphics g = ghost.Surface.Begin())
            {
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                g.DrawImage(ghostSprite, new RectangleF(ghost.Width / 2f - ghostSprite.Width * k / 2, ghost.Height / 2f - ghostSprite.Height * k / 2, ghostSprite.Width * k, ghostSprite.Height * k));
            }
            ghost.Location = new Point(x, y);
            LiveBlur.Set(ghost, new GlassShape(shown, CcPaint.Radius(shown, s)));
            ghost.Surface.Present(ghost.Handle, x, y, 245);
        }

        bool OverGrid(Point p)
        {
            int bottom = grid.Top + top + (usedRows + 3) * Px(CcLayout.Unit + CcLayout.Gap);
            return p.X >= grid.Left - Px(10) && p.X < grid.Right + Px(10) && p.Y >= barBottom && p.Y < bottom;
        }

        void DragTo(Point p)
        {
            overBar = p.Y < barBottom;
            PresentGhost(new PointF(p.X - grab.X, p.Y - grab.Y));
            double lift = overBar ? 0.55 : 1.07;
            if (Math.Abs(ghostScale.Value - lift) > 0.002) Wake();
            if (OverGrid(p))
            {
                if (dragTile == null)
                {
                    Tile same = tiles.FirstOrDefault(t => !t.Removing && t.Item.Id == dragInfo.Id);
                    if (same != null) { dragTile = same; fromGrid = true; same.Item.W = dragSize.Width; same.Item.H = dragSize.Height; }
                    else { dragTile = new Tile { Item = new CcItem(dragInfo.Id, dragSize.Width, dragSize.Height), Pop = new Spring(1) }; tiles.Add(dragTile); }
                    Arrange(false);
                    Redraw();
                }
                Reorder(new Point((int)(ghostX.Value - grid.Left), (int)(ghostY.Value - grid.Top)));
            }
            else if (dragTile != null && !fromGrid) { tiles.Remove(dragTile); dragTile = null; Arrange(false); Redraw(); }
        }

        // Moves the dragged control to the place in the order that puts it closest to where it is held.
        void Reorder(Point at)
        {
            int now = tiles.IndexOf(dragTile), best = now;
            Func<double> distance = () => { double dx = dragTile.Target.X - at.X, dy = dragTile.Target.Y - at.Y; return Math.Sqrt(dx * dx + dy * dy); };
            Arrange(false);
            double bestD = distance() - Px(12); // hysteresis: another place must be clearly better
            var others = tiles.Where(t => t != dragTile).ToList();
            for (int i = 0; i <= others.Count; i++)
            {
                tiles.Clear(); tiles.AddRange(others); tiles.Insert(i, dragTile);
                Arrange(false);
                double d = distance();
                if (d < bestD) { bestD = d; best = i; }
            }
            tiles.Clear(); tiles.AddRange(others); tiles.Insert(Math.Max(0, Math.Min(best, others.Count)), dragTile);
            Arrange(false);
            if (best != now) Redraw();
        }

        void Drop(Point p)
        {
            dragging = true; landing = true;
            Size z = DragPixels();
            if (p.Y < barBottom)
            {
                if (dragTile != null && !fromGrid) tiles.Remove(dragTile);
                dragTile = null;
                CcLayout.AddToBar(dragInfo.Id);
                Arrange(false);
                Save();
                EndDrag();
                TopBar bar = TopBar.CcHost; if (bar != null && !bar.IsDisposed) bar.CcRefresh();
                return;
            }
            if (dragTile != null)
            {
                if (dragInfo.Id == "shot") ScreenCapture.TileShot = true;
                if (dragInfo.Id == "rec") ScreenCapture.TileRec = true;
                Arrange(false); Save(); RenderSheetBase();
                landAt = new PointF(grid.Left + dragTile.Target.X, grid.Top + dragTile.Target.Y);
            }
            else landAt = new PointF(pressAt.X - grab.X, pressAt.Y - grab.Y); // let go elsewhere: it flies back
            ghostX.Velocity = ghostY.Velocity = 0;
            if (Motion.Reduced) EndDrag(); else Wake();
        }

        void EndDrag()
        {
            if (dragTile != null)
            {
                dragTile.X.Snap(dragTile.Target.X); dragTile.Y.Snap(dragTile.Target.Y); dragTile.W.Snap(dragTile.Target.Width); dragTile.H.Snap(dragTile.Target.Height);
                dragTile.Pop = new Spring(1);
            }
            dragging = landing = false; dragTile = null;
            ghost.Hide();
            Redraw();
        }

        bool StepGhost(double dt)
        {
            if (!dragging) return false;
            ghostScale.Step(landing ? 1 : overBar ? 0.55 : 1.07, 26, 1, dt);
            if (landing)
            {
                ghostX.Step(landAt.X, 26, 1, dt); ghostY.Step(landAt.Y, 26, 1, dt);
                PresentGhost(new PointF((float)ghostX.Value, (float)ghostY.Value));
                if (ghostX.IsSettled(landAt.X, 0.5) && ghostY.IsSettled(landAt.Y, 0.5) && ghostScale.IsSettled(1, 0.004)) { EndDrag(); }
                return true;
            }
            PresentGhost(new PointF((float)ghostX.Value, (float)ghostY.Value));
            return !ghostScale.IsSettled(overBar ? 0.55 : 1.07);
        }

        // ---------- Esc ----------

        void Poll()
        {
            if (modal || disposed || closing) return;
            bool escape = (Win32.GetAsyncKeyState(0x1B) & 0x8000) != 0;
            bool pressedEscape = escape && !wasEscape;
            wasEscape = escape;
            if (pressedEscape && Form.ActiveForm != null && !EscapeSearch()) { CcEditor.Dismiss(null); return; }
            bool down = (Win32.GetAsyncKeyState(0x01) & 0x8000) != 0;
            // A release outside our windows can go unreported: end the drag from here.
            if (!down && (dragging && !landing || resizing != null)) PointerUp();
            BlinkCaret();
        }
    }
}
