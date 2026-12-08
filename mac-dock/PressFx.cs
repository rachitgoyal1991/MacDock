// macOS-style button feedback shared by the desktop widgets and the Dynamic Island: a soft highlight under the pointer,
// a small shrink and dim while pressed with a springy release, and a short cross-fade when a click changes the content.
// It works on the finished picture, so every click area gets it without its own drawing code. No frames at rest.
// Setting (dock.txt): widget-press-motion, on by default.

using System;
using System.Drawing;
using System.Windows.Forms;

namespace MacDock
{
    sealed class PressFx : IDisposable
    {
        public static bool On { get { return !Motion.Reduced && SetCfg.GetBool("widget-press-motion", true); } }

        readonly Control owner;
        readonly Func<PointF, RectangleF?> find; // the click area at a point, in the host's drawing units
        readonly Action redraw;                  // paint and present again (the host calls Apply or Compose)
        FrameTimer frames;
        readonly FrameClock clock = new FrameClock();
        bool running;

        RectangleF pressRect, hoverRect;
        PointF downAt, at;
        bool pressed, owed, inside; // owed: a quick click still shows the press before springing back
        Spring press, hover, gone, tile; // gone: the area just left, fading out; tile: the whole widget under the pointer
        RectangleF goneRect;
        public RectangleF Backing;       // lit for as long as the pointer is anywhere inside it (empty: none)
        bool backed, over;               // over: the pointer is in the window, even while nothing under it can be lit
        Spring spotX, spotY;             // the soft light on a tile or card, trailing the pointer by a few frames
        double fade;                // 1 -> 0: how much of the picture from before the click still shows
        uint[] old;
        Size oldSize;
        Surface buffer;
        public Predicate<RectangleF> Round; // areas drawn as circles or capsules

        float Corner(RectangleF r, float us) { return Radii != null ? Radii(r) * us : Round != null && Round(r) ? Math.Min(r.Width, r.Height) / 2 * us : Radius(r, us); }
        public Func<RectangleF, float> Radii;   // a host that knows each area's corner radius
        public bool AlwaysHand;                  // every area is a button, however tall
        public Predicate<RectangleF> Flat;       // sliders: the light only, so the track never moves under a drag

        public PressFx(Control owner, Func<PointF, RectangleF?> find, Action redraw) { this.owner = owner; this.find = find; this.redraw = redraw; }

        public bool Active { get { return pressed || owed || fade > 0 || press.Value != 0 || hover.Value > 0.001 || gone.Value > 0.001 || tile.Value > 0.001; } }

        public void Move(PointF p)
        {
            if (!On) return;
            at = p; over = true;
            if (pressed && Math.Abs(p.X - downAt.X) + Math.Abs(p.Y - downAt.Y) > 6) { pressed = owed = false; Run(); } // a drag, not a tap
            RectangleF? r = find(p);
            bool now = r.HasValue;
            bool within = Backing.Contains(p);
            if (tile.Value < 0.01 && (!inside || Small(hoverRect))) { spotX.Snap(p.X); spotY.Snap(p.Y); } // it appears under the pointer
            if (within != backed) { backed = within; Run(); }
            if (within || (now && !Small(r.Value))) Run();
            if (now && r.Value != hoverRect)
            {
                Spring back = r.Value == goneRect ? gone : new Spring(0); // returning to the area just left picks up where it was
                goneRect = hoverRect; gone = hover;
                hoverRect = r.Value; hover = back; inside = true; Run();
            }
            else if (now != inside) { inside = now; Run(); }
            // the pointing hand over buttons and rows; cards and whole tiles keep the arrow
            Hand(now && r.Value != Backing && (AlwaysHand || r.Value.Height <= 64 || Small(r.Value)));
        }

        void Hand(bool hand)
        {
            Cursor want = hand ? Cursors.Hand : Cursors.Default;
            if (owner.Cursor != want) owner.Cursor = want;
        }

        static bool Small(RectangleF r) { return r.Width * r.Height <= 8000; }

        public void Leave() { over = false; Hand(false); if (inside || pressed || backed) { inside = pressed = owed = backed = false; Run(); } }

        // The pointer is already there (a scroll has just ended): lit at once, with no fade in.
        public void Resume(PointF p)
        {
            if (!On) return;
            Move(p);
            spotX.Snap(p.X); spotY.Snap(p.Y); hover.Snap(inside ? 1 : 0); tile.Snap(backed ? 1 : 0);
        }

        public void Down(PointF p)
        {
            if (!On) return;
            RectangleF? r = find(p);
            if (!r.HasValue || (Flat != null && Flat(r.Value))) return;
            if (r.Value != pressRect) press.Snap(0);
            pressRect = r.Value; downAt = p; pressed = owed = true;
            Run();
        }

        public void Up() { if (pressed) { pressed = false; Run(); } }

        // Call just before a click runs: what is on screen now fades into what the click draws.
        public void Fade(Surface shown)
        {
            if (!On || shown == null) return;
            if (old == null || old.Length != shown.Width * shown.Height) old = new uint[shown.Width * shown.Height];
            shown.Read(old);
            oldSize = new Size(shown.Width, shown.Height);
            fade = 1;
            Run();
        }

        public void DropFade() { fade = 0; old = null; }

        public void Reset()
        {
            if (inside) Hand(false);
            pressed = owed = inside = backed = over = false;
            press.Snap(0); hover.Snap(0); gone.Snap(0); tile.Snap(0); DropFade();
            if (frames != null) frames.Stop();
            running = false;
        }

        void Run()
        {
            if (running || owner.IsDisposed || !owner.IsHandleCreated) return;
            if (frames == null) { frames = new FrameTimer(owner); frames.Tick += (s, e) => { try { Tick(); } catch (Exception x) { Reset(); Program.Log("Press motion: " + x); } }; }
            running = true; clock.Reset(); frames.Start();
        }

        void Tick()
        {
            if (!running) return;
            double dt = clock.Next();
            PopAnim.Touch();
            bool down = pressed || owed;
            press.Step(down ? 1 : 0, down ? 48 : 30, down ? 1 : 0.55, dt);
            if (owed && press.Value > 0.7) owed = false;
            double h = inside ? 1 : 0;
            double t = backed ? 1 : 0;
            hover.Step(h, 24, 1, dt); gone.Step(0, 20, 1, dt); tile.Step(t, 18, 1, dt);
            spotX.Step(at.X, 38, 1, dt); spotY.Step(at.Y, 38, 1, dt);
            if (fade > 0) { fade = Math.Max(0, fade - dt / 0.18); if (fade == 0) old = null; }
            double p = pressed ? 1 : 0;
            if (!owed && fade == 0 && press.IsSettled(p, 0.01) && hover.IsSettled(h, 0.01) && gone.IsSettled(0, 0.01) && tile.IsSettled(t, 0.01) && spotX.IsSettled(at.X, 0.4) && spotY.IsSettled(at.Y, 0.4))
            {
                press.Snap(p); hover.Snap(h); gone.Snap(0); tile.Snap(t);
                running = false; frames.Stop();
            }
            redraw();
        }

        // The shrink a pressed area has now (1: none). us: pixels per drawing unit.
        float ScaleOf(RectangleF r, float us)
        {
            float big = Math.Max(r.Width, r.Height) * us;
            return 1 - (float)press.Value * Math.Min(0.08f, 7f * us / Math.Max(1, big));
        }

        // For a host whose own backdrop has to shrink with a press on the whole of it.
        public float WholeScale(RectangleF whole, float us) { return press.Value != 0 && pressRect == whole ? ScaleOf(pressRect, us) : 1; }

        // The picture to present when the host keeps its drawing between frames: a copy with the effects, or the drawing itself.
        public Surface Compose(Surface source, float us)
        {
            if (!Active) return source;
            if (buffer == null || buffer.Width != source.Width || buffer.Height != source.Height)
            {
                if (buffer != null) buffer.Dispose();
                buffer = new Surface(source.Width, source.Height);
            }
            var all = new Rectangle(0, 0, source.Width, source.Height);
            buffer.Copy(source, Point.Empty, all);
            buffer.GlassBase = source.GlassBase;
            Apply(buffer, us, all);
            return buffer;
        }

        // For an opaque form that paints in OnPaint: drawn off screen, given the effects, then copied out.
        public void Paint(System.Windows.Forms.PaintEventArgs e, Size size, Action<Graphics> draw)
        {
            if (!Active) { draw(e.Graphics); return; }
            if (buffer == null || buffer.Width != size.Width || buffer.Height != size.Height)
            {
                if (buffer != null) buffer.Dispose();
                buffer = new Surface(size.Width, size.Height);
            }
            using (Graphics g = buffer.Begin()) draw(g);
            buffer.Opaque(); // GDI text leaves no alpha behind
            Apply(buffer, 1, new Rectangle(Point.Empty, size));
            e.Graphics.DrawImageUnscaled(buffer.Bitmap, 0, 0);
        }

        // Changes freshly painted pixels in place. clip: the pixels this paint renewed.
        public void Apply(Surface s, float us, Rectangle clip)
        {
            if (!Active) return;
            clip.Intersect(new Rectangle(0, 0, s.Width, s.Height));
            if (fade > 0 && old != null && oldSize.Width == s.Width && oldSize.Height == s.Height) s.Mix(old, (int)(256 * fade * fade), clip);
            // the content under the pointer may have changed or scrolled since the pointer last moved
            if (pressed || press.Value != 0) { RectangleF? r = find(downAt); if (!r.HasValue || r.Value != pressRect) { pressed = owed = false; press.Snap(0); } }
            if (over && !inside && find(at).HasValue) { inside = true; Run(); }
            if (inside)
            {
                RectangleF? r = find(at);
                if (!r.HasValue) { inside = false; Run(); }
                else if (r.Value != hoverRect) { hoverRect = r.Value; Run(); }
            }
            double p = press.Value, h = hover.Value;
            bool same = p != 0 && h > 0.001 && hoverRect == pressRect;
            float lit = (float)Math.Max(0, Math.Min(1, tile.Value));
            if (lit > 0.001f) s.Press(Pixels(Backing, us), Corner(Backing, us), us, 1, 0, 0, clip, Spot(us), TileShine * lit);
            if (gone.Value > 0.001 && goneRect != Backing && goneRect != pressRect) Over(s, goneRect, gone.Value, us, clip);
            if (p != 0) s.Press(Pixels(pressRect, us), Corner(pressRect, us), us, ScaleOf(pressRect, us) * (same ? Grow(hoverRect, h) : 1), (float)Math.Max(0, p) * 0.16f, same ? Lift(hoverRect, h) : 0, clip);
            if (h > 0.001 && !same && hoverRect != Backing) Over(s, hoverRect, h, us, clip);
        }

        // Under the pointer: a button lights up and rises; a row or card gets the light that follows the pointer.
        void Over(Surface s, RectangleF r, double h, float us, Rectangle clip)
        {
            if (Small(r) && (Flat == null || !Flat(r))) s.Press(Pixels(r, us), Corner(r, us), us, Grow(r, h), 0, Lift(r, h), clip);
            else s.Press(Pixels(r, us), Corner(r, us), us, 1, 0, 0, clip, Spot(us), 0.037f * (float)Math.Max(0, Math.Min(1, h)));
        }

        PointF Spot(float us) { return new PointF((float)spotX.Value * us, (float)spotY.Value * us); }

        public const float TileShine = 0.034f;

        // The tile's light as a picture, for motion drawn by the graphics card.
        public static Bitmap Glow(float us)
        {
            int side = (int)(260 * us), half = side / 2;
            var b = new Bitmap(side, side, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            var d = b.LockBits(new Rectangle(0, 0, side, side), System.Drawing.Imaging.ImageLockMode.WriteOnly, b.PixelFormat);
            var row = new int[side];
            for (int y = 0; y < side; y++)
            {
                for (int x = 0; x < side; x++)
                {
                    float dx = x + 0.5f - half, dy = y + 0.5f - half, far = (dx * dx + dy * dy) / (16900 * us * us);
                    int a = far < 1 ? (int)(255 * TileShine * (1 - far) * (1 - far) + 0.5f) : 0;
                    row[x] = a * 0x01010101;
                }
                System.Runtime.InteropServices.Marshal.Copy(row, 0, d.Scan0 + y * d.Stride, side);
            }
            b.UnlockBits(d);
            return b;
        }

        static RectangleF Pixels(RectangleF r, float us) { return new RectangleF(r.X * us, r.Y * us, r.Width * us, r.Height * us); }
        static float Lift(RectangleF r, double h) { return Small(r) ? (float)Math.Max(0, Math.Min(1, h)) * 0.042f : 0; }
        // A button rises towards the pointer, by up to 1 unit a side.
        static float Grow(RectangleF r, double h) { return Small(r) ? 1 + (float)Math.Max(0, Math.Min(1, h)) * Math.Min(0.03f, 2 / Math.Max(1, Math.Max(r.Width, r.Height))) : 1; }

        static float Radius(RectangleF r, float us)
        {
            float small = Math.Min(r.Width, r.Height), large = Math.Max(r.Width, r.Height);
            float radius = small <= 48 && large <= small * 2.2f ? small / 2 : large > 150 && small > 100 ? 22 : Math.Min(12, small / 2); // small ones: round buttons and capsule keys
            return radius * us;
        }

        public void Dispose()
        {
            running = false;
            if (frames != null) frames.Dispose();
            if (buffer != null) { buffer.Dispose(); buffer = null; }
            old = null;
        }
    }

    sealed partial class Surface
    {
        public unsafe void Opaque()
        {
            Writable(true);
            uint* d = (uint*)bits;
            for (long i = 0, n = (long)Width * Height; i < n; i++) d[i] |= 0xFF000000;
        }

        public unsafe void Read(uint[] into)
        {
            fixed (uint* to = into) Buffer.MemoryCopy((void*)bits, to, into.Length * 4L, Width * Height * 4L);
        }

        // Blends a kept picture back over this one. weight: 0..256 of the kept one.
        public unsafe void Mix(uint[] kept, int weight, Rectangle area)
        {
            Writable(true);
            uint w = (uint)Math.Max(0, Math.Min(256, weight)), v = 256 - w;
            for (int y = area.Top; y < area.Bottom; y++)
            {
                uint* d = (uint*)bits + (long)y * Width;
                for (int x = area.Left; x < area.Right; x++)
                {
                    uint a = d[x], b = kept[y * Width + x];
                    if (a == b) continue;
                    d[x] = ((((a & 0x00FF00FF) * v + (b & 0x00FF00FF) * w) >> 8) & 0x00FF00FF) | ((((a >> 8) & 0x00FF00FF) * v + ((b >> 8) & 0x00FF00FF) * w) & 0xFF00FF00);
                }
            }
        }

        uint[] pressCopy;

        // Shrinks the rounded area r about its centre (the picture around it eases back to normal, so no seam shows),
        // darkens it by "dim" and lays "lift" of white over it.
        public unsafe void Press(RectangleF r, float radius, float us, float scale, float dim, float lift, Rectangle clip, PointF spot = default(PointF), float shine = 0)
        {
            Writable(true);
            float hw = r.Width / 2, hh = r.Height / 2, cx = r.X + hw, cy = r.Y + hh;
            float pad = Math.Abs(1 - scale) * Math.Max(hw, hh) + 3 * us;
            Rectangle area = Rectangle.Ceiling(RectangleF.Inflate(r, pad, pad));
            area.Intersect(clip);
            area.Intersect(new Rectangle(0, 0, Width, Height));
            if (area.Width <= 0 || area.Height <= 0 || hw <= 0 || hh <= 0) return;
            bool warp = scale != 1;
            if (warp)
            {
                if (pressCopy == null) pressCopy = new uint[Width * Height];
                for (int y = area.Top; y < area.Bottom; y++)
                    for (int x = area.Left; x < area.Right; x++) pressCopy[y * Width + x] = ((uint*)bits)[(long)y * Width + x];
            }
            float inv = 1 / scale, mw = hw * scale, mh = hh * scale, mr = Math.Min(radius * scale, Math.Min(mw, mh));
            System.Threading.Tasks.Parallel.For(area.Top, area.Bottom, y => // a whole tile has to fit in one refresh
            {
                uint* d = (uint*)bits + (long)y * Width;
                float dy = y + 0.5f - cy;
                for (int x = area.Left; x < area.Right; x++)
                {
                    float dx = x + 0.5f - cx;
                    uint c = d[x];
                    if (warp)
                    {
                        float ex = (dx < 0 ? -dx : dx) - hw, ey = (dy < 0 ? -dy : dy) - hh, t = (ex > ey ? ex : ey) / pad;
                        float k = t <= 0 ? inv : t >= 1 ? 1 : inv + (1 - inv) * t;
                        c = Sample(pressCopy, area, cx + dx * k - 0.5f, cy + dy * k - 0.5f);
                    }
                    float qx = (dx < 0 ? -dx : dx) - (mw - mr), qy = (dy < 0 ? -dy : dy) - (mh - mr);
                    float cover; // of the rounded shape: only its corners need a distance
                    if (qx > 0 && qy > 0) cover = 0.5f - ((float)Math.Sqrt(qx * qx + qy * qy) - mr);
                    else cover = 0.5f - ((qx > qy ? qx : qy) - mr);
                    cover = cover < 0 ? 0 : cover > 1 ? 1 : cover;
                    uint a = c >> 24;
                    if (cover > 0 && a > 0)
                    {
                        float keep = 1 - dim * cover, glow = lift;
                        if (shine > 0) // a round soft light about the pointer, fading to nothing 130 units out
                        {
                            float lx = x + 0.5f - spot.X, ly = y + 0.5f - spot.Y, far = (lx * lx + ly * ly) / (16900 * us * us);
                            if (far < 1) glow += shine * (1 - far) * (1 - far);
                        }
                        float white = glow * cover * Math.Min(1, a / 64f);
                        float na = a + (255 - a) * white;
                        float nr = ((c >> 16) & 255) * keep, ng = ((c >> 8) & 255) * keep, nb = (c & 255) * keep;
                        nr += (255 - nr) * white; ng += (255 - ng) * white; nb += (255 - nb) * white;
                        c = ((uint)na << 24) | ((uint)Math.Min(nr, na) << 16) | ((uint)Math.Min(ng, na) << 8) | (uint)Math.Min(nb, na);
                    }
                    d[x] = c;
                }
            });
        }

        // Bilinear sample of the copied area; outside the surface is clear, outside the area repeats its edge.
        uint Sample(uint[] from, Rectangle area, float x, float y)
        {
            if (x < -0.5f || y < -0.5f || x > Width - 0.5f || y > Height - 0.5f) return 0;
            x = Math.Max(area.Left, Math.Min(area.Right - 1, x)); y = Math.Max(area.Top, Math.Min(area.Bottom - 1, y));
            int x0 = (int)x, y0 = (int)y, x1 = Math.Min(area.Right - 1, x0 + 1), y1 = Math.Min(area.Bottom - 1, y0 + 1);
            uint fx = (uint)((x - x0) * 256), fy = (uint)((y - y0) * 256);
            return Lerp(Lerp(from[y0 * Width + x0], from[y0 * Width + x1], fx), Lerp(from[y1 * Width + x0], from[y1 * Width + x1], fx), fy);
        }

        static uint Lerp(uint a, uint b, uint w)
        {
            uint v = 256 - w;
            return ((((a & 0x00FF00FF) * v + (b & 0x00FF00FF) * w) >> 8) & 0x00FF00FF) | ((((a >> 8) & 0x00FF00FF) * v + ((b >> 8) & 0x00FF00FF) * w) & 0xFF00FF00);
        }
    }

    // ---------- the hosts ----------

    static class PressAreas
    {
        public static RectangleF? Last(System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<RectangleF, Action>> hits, PointF p)
        {
            for (int i = hits.Count - 1; i >= 0; i--) if (hits[i].Key.Contains(p)) return hits[i].Key;
            return null;
        }

        public static RectangleF? Last(System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<Rectangle, Action>> hits, PointF p)
        {
            for (int i = hits.Count - 1; i >= 0; i--) if (((RectangleF)hits[i].Key).Contains(p)) return hits[i].Key;
            return null;
        }
    }

    sealed partial class DeskWindow
    {
        PressFx fx;
        PressFx Fx
        {
            get
            {
                if (fx == null) fx = new PressFx(this, FxArea, () => { if (shown >= 1 && !vanishing && !paging && under == null && surface != null) Push(); });
                fx.Backing = DeskEditMode.On ? RectangleF.Empty : Whole; // the size can change
                return fx;
            }
        }
        RectangleF Whole { get { return new RectangleF(PointF.Empty, DeskWidgets.Logical(Item.Size)); } }

        RectangleF? FxArea(PointF p)
        {
            if (DeskEditMode.On) return null;
            RectangleF? r = PressAreas.Last(hits, p);
            if (r.HasValue) return r;
            return DeskExpand.Enabled && Whole.Contains(p) ? Whole : (RectangleF?)null;
        }

        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (fx != null) fx.Leave(); }

        // While a stack scrolls: the same light on the moving cards.
        void LightUnderPointer(Surface s)
        {
            Point c = Cursor.Position;
            if (!PressFx.On || !Bounds.Contains(c)) return;
            var all = new Rectangle(0, 0, s.Width, s.Height);
            s.Press(new RectangleF(0, 0, s.Width, s.Height), DeskArt.Radius * scale, scale, 1, 0, 0, all, new PointF(c.X - Left, c.Y - Top), PressFx.TileShine);
        }

        // The scroll is over: the tile is lit again without waiting for the pointer to move.
        void ResumeHover()
        {
            Point c = Cursor.Position;
            if (!Bounds.Contains(c) || vanishing || IsDisposed) return;
            Fx.Resume(new PointF((c.X - Left) / scale, (c.Y - Top) / scale));
            Push();
        }
    }

    sealed partial class DeskExpand
    {
        PressFx fx;
        PressFx Fx { get { return fx ?? (fx = new PressFx(this, p => PressAreas.Last(hits, p), () => { if (!closing && settled) Present(); })); } }
        void Present() { (fx == null ? surface : fx.Compose(surface, scale)).Present(Handle, Left, Top); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (fx != null) fx.Leave(); }
    }

    sealed partial class IslandForm
    {
        PressFx fx;
        PressFx Fx { get { return fx ?? (fx = new PressFx(this, FxArea, () => { if (!fxSliding) Wake(); }) { Flat = a => a == (RectangleF)brightRect || a == (RectangleF)volumeRect || a == (RectangleF)togSlider }); } }
        bool fxSliding;          // the stack or the tab pages are moving, painted by their fast paths
        RectangleF fxPages;      // where the sliding tab pages are (their buttons are off meanwhile)

        // The same areas a click tries, in the same order; a closed pill or a pop-up is one button.
        RectangleF? FxArea(PointF p)
        {
            if (editing) return null;
            if (tabMoving) return fxPages.Contains(p) ? fxPages : (RectangleF?)null;
            var at = new Point((int)p.X, (int)p.Y);
            foreach (Hit h in hits) if (h.Rect.Contains(at)) return h.Rect;
            if (mode == Mode.Panel)
            {
                if (brightRect.Contains(at)) return brightRect;
                if (volumeRect.Contains(at)) return volumeRect;
                if (togSlider.Contains(at)) return togSlider;
                foreach (RowRect r in rowRects) if (r.Rect.Contains(at)) return r.Rect;
                if (HomeTab && IslandStack.On && stackRect.Contains(at)) return stackArea; // a card on the move is still under the pointer
                return null;
            }
            var pill = new RectangleF((CanvasW - (float)targetW) / 2f, TopY + IdleYOff(), (float)targetW, (float)targetH);
            return pill.Contains(p) ? pill : (RectangleF?)null;
        }

        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (fx != null) fx.Leave(); }
    }

    sealed partial class IslandSheet
    {
        PressFx fx;
        PressFx Fx { get { return fx ?? (fx = new PressFx(this, SheetArea, () => { if (!closing && motion == null && (frames == null || !frames.Active)) Changed(); }) { Flat = IsSlider, Round = a => roundHits.Exists(h => (RectangleF)h == a) }); } }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (fx != null) fx.Leave(); }
        static RectangleF Reach(RectangleF track) { return RectangleF.Inflate(track, 6, 8); }
        bool IsSlider(RectangleF a) { return sliders.Exists(x => Reach(x.Item1) == a); }
        RectangleF? SheetArea(PointF p)
        {
            foreach (var x in sliders) if (Reach(x.Item1).Contains(p)) return Reach(x.Item1);
            return PressAreas.Last(hits, p);
        }
    }

    sealed partial class IslandEntry
    {
        PressFx fx;
        PressFx Fx { get { return fx ?? (fx = new PressFx(this, p => PressAreas.Last(hits, p), () => { if (!closing) Redraw(); })); } }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left && !closing) Fx.Down(new PointF(e.X / us, e.Y / us)); }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if (!closing) Fx.Move(new PointF(e.X / us, e.Y / us)); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (fx != null) fx.Leave(); }
    }
}
