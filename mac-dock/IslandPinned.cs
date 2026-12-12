// Pinned cards: drag a Smart Stack card out of the island's side (or well below it) and it stays on screen as a small
// floating widget. Drag it to move it, hover and press the cross to unpin.
// Settings (dock.txt): island-pinout, island-pinned ("card@x@y|...").

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace MacDock
{
    sealed partial class IslandForm
    {
        static bool PinOutOn { get { return SetCfg.GetBool("island-pinout", true); } }

        readonly List<PinnedCard> pinned = new List<PinnedCard>();
        PinnedCard pinDrag;
        bool pinnedRestored;

        bool PinOutMouseMove(MouseEventArgs e)
        {
            if (pinDrag != null)
            {
                if (e.Button != MouseButtons.Left) { pinDrag = null; SavePinned(); return false; }
                pinDrag.FollowCursor();
                return true;
            }
            if (!stackDown || e.Button != MouseButtons.Left || !PinOutOn || mode != Mode.Panel || stackId == null) return false;
            double half = curW / 2 + 30;
            if (Math.Abs(e.X - CanvasW / 2) < half && e.Y < curH + 40) return false;
            stackDown = stackDragging = false;
            PinnedCard old = pinned.FirstOrDefault(p => p.CardId == stackId);
            if (old == null) { old = new PinnedCard(this, stackId); pinned.Add(old); old.FollowCursor(); old.Show(); }
            pinDrag = old;
            old.FollowCursor();
            StartFrames();
            return true;
        }

        bool PinOutMouseUp()
        {
            if (pinDrag == null) return false;
            pinDrag = null;
            SavePinned();
            return true;
        }

        void SavePinned()
        {
            string value = string.Join("|", pinned.Select(p => p.CardId + "@" + p.Left + "@" + p.Top).ToArray());
            SetCfg.Set("island-pinned", value.Length == 0 ? null : value, false);
        }

        // Once, after the cards exist: the widgets pinned last time come back where they were.
        void TickPinned()
        {
            if (!PinOutOn) { if (pinned.Count > 0) { foreach (var p in pinned.ToArray()) p.Close(); pinned.Clear(); pinnedRestored = false; } return; }
            if (pinnedRestored || !cardsReady) return;
            pinnedRestored = true;
            foreach (string item in (SetCfg.Get("island-pinned") ?? "").Split('|'))
            {
                string[] f = item.Split('@');
                int x, y;
                if (f.Length != 3 || !int.TryParse(f[1], out x) || !int.TryParse(f[2], out y)) continue;
                var at = new Point(x, y);
                if (!Screen.AllScreens.Any(sc => sc.WorkingArea.IntersectsWith(new Rectangle(at, new Size(120, 60))))) continue;
                var card = new PinnedCard(this, f[0]) { Location = at };
                pinned.Add(card);
                card.Show();
            }
        }

        // Draws one card the way the card check does, keeping the island's own click areas untouched.
        void RenderPinned(Graphics g, string id, RectangleF tile, Point cursor, List<Hit> into)
        {
            EnsureCards();
            DrawTile(g, tile, 255);
            DrawTint(g, tile, id, 255);
            IIslandCard card = IslandStack.Available().FirstOrDefault(c => c.Id == id);
            int keep = hits.Count;
            Rectangle thumb = thumbRect, scrub = scrubRect, bright = brightRect, volume = volumeRect;
            RectangleF rings = ringsBand, shots = shotsBand; bool loop = loopDrawn;
            var strips = stripRects.ToList();
            using (var wb = new SolidBrush(IslandTheme.Ink))
            using (var gb = new SolidBrush(IslandTheme.TextSecondary))
            {
                var c = new IslandCardContext { G = g, Scale = Ds, Alpha = 255, White = wb, Gray = gb, Cursor = cursor, AddHit = (rc, click) => hits.Add(new Hit { Rect = rc, Click = click }) };
                if (card == null) CardText(c, "Nothing to show right now", bodyFont, Secondary, tile.Left + 18, tile.Top, tile.Width - 36, tile.Height);
                else
                {
                    int own = card.Height(Ds);
                    var r = new RectangleF(tile.Left - 4, tile.Top + Math.Max(0, ((int)tile.Height - own) / 2), tile.Width + 8, own);
                    inTile = true;
                    try { card.Draw(c, r); }
                    catch (Exception ex) { Program.Log("Island pinned " + id + ": " + ex.Message); }
                    finally { inTile = false; }
                }
            }
            into.Clear();
            if (hits.Count > keep) { into.AddRange(hits.Skip(keep)); hits.RemoveRange(keep, hits.Count - keep); }
            thumbRect = thumb; scrubRect = scrub; brightRect = bright; volumeRect = volume;
            ringsBand = rings; shotsBand = shots; loopDrawn = loop;
            stripRects.Clear(); stripRects.AddRange(strips);
        }

        sealed class PinnedCard : Form
        {
            const int Pad = 10;
            public readonly string CardId;
            readonly IslandForm island;
            readonly Timer timer = new Timer { Interval = 1000 };
            readonly List<Hit> clicks = new List<Hit>();
            float us = IslandCfg.Scale; // of the monitor the card is on
            Surface surface;
            PressFx fx;
            PressFx Fx { get { return fx ?? (fx = new PressFx(this, p => { var at = Point.Round(p); foreach (Hit h in clicks) if (h.Rect.Contains(at)) return h.Rect; return null; }, () => Paint_())); } }
            Point grab, pressed;
            bool down, moved, hover;

            public PinnedCard(IslandForm island, string id)
            {
                this.island = island; CardId = id;
                FormBorderStyle = FormBorderStyle.None;
                ShowInTaskbar = false;
                TopMost = true;
                StartPosition = FormStartPosition.Manual;
                Size = Wanted;
                timer.Tick += (s, e) =>
                {
                    bool hide = Fullscreen.Active || !Enabled_;
                    if (hide == Visible) Visible = !hide;
                    if (!hide) Paint_();
                };
                timer.Start();
            }

            static bool Enabled_ { get { return IslandForm.Enabled; } }
            static float TileW { get { return 420 - 2 * IslandTheme.CardInset; } }
            static float TileH { get { return (int)(IslandCfg.CardHeight * Ds); } }

            protected override CreateParams CreateParams
            {
                get { CreateParams cp = base.CreateParams; cp.ExStyle |= 0x80000 | 0x80 | 0x08000000 | 0x8; return cp; }
            }
            protected override bool ShowWithoutActivation { get { return true; } }
            protected override void OnShown(EventArgs e) { base.OnShown(e); Paint_(); }

            public void FollowCursor() { Location = new Point(Cursor.Position.X - Width / 2, Cursor.Position.Y - Height / 2); Paint_(); }

            Size Wanted { get { return new Size((int)Math.Ceiling((TileW + 2 * Pad) * us), (int)Math.Ceiling((TileH + 2 * Pad) * us)); } }

            // The card's monitor, its DPI or the user size may have changed since the last paint.
            void Rescale()
            {
                us = IslandCfg.ScaleFor(Math.Max(1f, Dpi.Of(Bounds)));
                if (Size == Wanted) return;
                Size = Wanted;
                if (surface != null) { surface.Dispose(); surface = null; }
            }
            protected override void WndProc(ref Message m)
            {
                if (m.Msg == 0x02E0) { Paint_(); m.Result = IntPtr.Zero; return; } // WM_DPICHANGED
                base.WndProc(ref m);
            }

            Point Local(Point p) { return new Point((int)(p.X / us), (int)(p.Y / us)); }

            void Paint_()
            {
                if (!IsHandleCreated || IsDisposed) return;
                Rescale();
                if (surface == null) surface = IslandCfg.NewSurface(Width, Height);
                using (Graphics g = surface.Begin())
                {
                    g.ScaleTransform(us, us);
                    g.SmoothingMode = SmoothingMode.AntiAlias; Typography.Prepare(g);
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    var tile = new RectangleF(Pad, Pad, TileW, TileH);
                    using (var path = Continuous(RectangleF.Inflate(tile, 1, 1), IslandTheme.CardRadius + 1))
                    using (var black = new SolidBrush(IslandTheme.Panel)) g.FillPath(black, path);
                    island.RenderPinned(g, CardId, tile, hover ? Local(PointToClient(Cursor.Position)) : new Point(-1000, -1000), clicks);
                    if (hover)
                    {
                        var x = CloseBox;
                        using (var b = new SolidBrush(Color.FromArgb(235, 90, 90, 96))) g.FillEllipse(b, x);
                        using (var pen = new Pen(IslandTheme.Ink, 1.6f))
                        {
                            g.DrawLine(pen, x.Left + 6, x.Top + 6, x.Right - 6, x.Bottom - 6);
                            g.DrawLine(pen, x.Right - 6, x.Top + 6, x.Left + 6, x.Bottom - 6);
                        }
                    }
                }
                if (fx != null) fx.Apply(surface, us, new Rectangle(0, 0, surface.Width, surface.Height));
                surface.Present(Handle, Left, Top);
            }

            static Rectangle CloseBox { get { return new Rectangle(1, 1, 20, 20); } }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Left) return;
                down = true; moved = false; grab = e.Location; pressed = Cursor.Position;
                Fx.Down(Local(e.Location));
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                bool was = hover;
                hover = true;
                Fx.Move(Local(e.Location));
                if (down)
                {
                    Point now = Cursor.Position;
                    if (!moved && Math.Abs(now.X - pressed.X) + Math.Abs(now.Y - pressed.Y) > 5) moved = true;
                    if (moved) { Location = new Point(now.X - grab.X, now.Y - grab.Y); Paint_(); }
                }
                else if (!was) Paint_();
            }

            protected override void OnMouseLeave(EventArgs e) { hover = false; if (fx != null) fx.Leave(); Paint_(); }

            protected override void OnMouseUp(MouseEventArgs e)
            {
                if (!down) return;
                down = false;
                if (fx != null) fx.Up();
                if (moved) { island.SavePinned(); return; }
                Point at = Local(e.Location);
                if (CloseBox.Contains(at)) { island.pinned.Remove(this); island.SavePinned(); Close(); return; }
                Hit hit = clicks.FirstOrDefault(h => h.Rect.Contains(at));
                if (hit.Click != null) { Fx.Fade(surface); hit.Click(); Paint_(); }
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing) { timer.Dispose(); if (fx != null) fx.Dispose(); if (surface != null) surface.Dispose(); }
                base.Dispose(disposing);
            }
        }
    }
}
