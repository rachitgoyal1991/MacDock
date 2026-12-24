// Control Center tile drawing helpers: the parts that don't depend on what is behind a tile, or that were being rebuilt
// for every tile, are made once and reused. (Nothing here reads the screen.)

using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace MacDock
{
    static class CcShadow
    {
        const int Pad = 18;
        static readonly Dictionary<long, Bitmap> shadows = new Dictionary<long, Bitmap>(); // UI thread only

        // The six faint rings under each glass tile, drawn once per tile size.
        public static void Draw(Graphics g, Rectangle rc, float radius)
        {
            long key = ((long)rc.Width << 40) | ((long)rc.Height << 16) | (long)(radius * 4) | (LiveBlur.On ? 1L << 62 : 0);
            Bitmap b;
            if (!shadows.TryGetValue(key, out b))
            {
                if (shadows.Count >= 40) { foreach (Bitmap old in shadows.Values) old.Dispose(); shadows.Clear(); }
                b = new Bitmap(rc.Width + 2 * Pad, rc.Height + 2 * Pad, PixelFormat.Format32bppPArgb);
                using (Graphics bg = Graphics.FromImage(b))
                {
                    bg.SmoothingMode = SmoothingMode.AntiAlias;
                    bg.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    Paint(bg, new Rectangle(Pad, Pad, rc.Width, rc.Height), radius);
                }
                shadows[key] = b;
            }
            g.DrawImage(b, new Rectangle(rc.X - Pad, rc.Y - Pad, b.Width, b.Height), 0, 0, b.Width, b.Height, GraphicsUnit.Pixel);
        }

        // Shadow only outside the tile (so it never muddies the glass), built from faint widening rings.
        public static void Paint(Graphics g, Rectangle rc, float radius)
        {
            var rf = new RectangleF(rc.Left + 0.5f, rc.Top + 0.5f, rc.Width - 1, rc.Height - 1);
            GraphicsState st = g.Save();
            if (LiveBlur.On) // see-through tiles: no shadow anywhere inside the shape
                using (GraphicsPath inside = Layered.RoundedRect(rf, radius)) g.SetClip(inside, CombineMode.Exclude);
            else
                g.ExcludeClip(Rectangle.Inflate(rc, -2, -2) == rc ? rc : new Rectangle(rc.Left + (int)(radius * 0.3f), rc.Top + (int)(radius * 0.3f), rc.Width - (int)(radius * 0.6f), rc.Height - (int)(radius * 0.6f)));
            for (int i = 5; i >= 1; i--) // macOS glass tiles have almost no drop shadow: just a faint lift
            {
                RectangleF s = rf; s.Inflate(i * 1.0f, i * 1.0f); s.Offset(0, i * 0.8f);
                using (GraphicsPath sp = Layered.RoundedRect(s, radius + i * 1.2f))
                using (var sb = new SolidBrush(Color.FromArgb(Theme.Light ? 2 : 4, 0, 0, 0)))
                    g.FillPath(sb, sp);
            }
            g.Restore(st);
        }

        // A TextureBrush copies its whole image when it is created. One brush per backdrop is enough: each tile only moves it.
        static Bitmap brushOf;
        static TextureBrush brush;
        public static TextureBrush Backdrop(Bitmap backdrop, Point origin)
        {
            if (brushOf != backdrop || brush == null)
            {
                if (brush != null) brush.Dispose();
                brush = new TextureBrush(backdrop, WrapMode.Clamp);
                brushOf = backdrop;
            }
            brush.ResetTransform();
            brush.TranslateTransform(origin.X, origin.Y);
            return brush;
        }

        // GlassLayers.Build draws its coverage mask with a white stand-in backdrop: the brush of the real one is set aside
        // meanwhile and put back after, so the next render doesn't copy the whole backdrop again (under the GDI+ lock).
        static Bitmap heldOf;
        static TextureBrush held;
        public static void Hold() { heldOf = brushOf; held = brush; brushOf = null; brush = null; }
        public static void Restore()
        {
            if (brush != null) brush.Dispose();
            brush = held; brushOf = heldOf; held = null; heldOf = null;
        }

        public static void Forget(Bitmap backdrop)
        {
            if (brushOf != backdrop) return;
            if (brush != null) brush.Dispose();
            brush = null; brushOf = null;
        }
    }
}
