// SF-symbol-style glyphs (about 20 px at scale 1) and the progress ring used by the island hub.

using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace MacDock
{
    static class HubArt
    {
        // frac < 0: spinning (size unknown).
        public static void Ring(Graphics g, RectangleF r, float width, Color c, double frac, int alpha)
        {
            using (var track = new Pen(IslandTheme.InkA(55 * alpha / 255), width))
            using (var pen = new Pen(Color.FromArgb(alpha, c), width) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.DrawEllipse(track, r);
                if (frac < 0) g.DrawArc(pen, r, (float)(IslandTime.Now * 333 % 360), 100);
                else if (frac > 0.002) g.DrawArc(pen, r, -90, (float)(359.9 * Math.Min(1, frac)));
            }
        }

        public static void Draw(Graphics g, string name, float cx, float cy, float scale, Color c)
        {
            GraphicsState state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TranslateTransform(cx, cy);
            g.ScaleTransform(scale, scale);
            using (var b = new SolidBrush(c))
            using (var p = new Pen(c, IslandTheme.GlyphStroke) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                bool slash = name.EndsWith(".slash");
                switch (slash ? name.Substring(0, name.Length - 6) : name)
                {
                    case "mic":
                        Fill(g, b, -3.2f, -9f, 6.4f, 11.5f, 3.2f);
                        g.DrawArc(p, -6f, -6f, 12f, 12f, 0, 180);
                        g.DrawLine(p, 0, 6f, 0, 9f);
                        g.DrawLine(p, -3.5f, 9f, 3.5f, 9f);
                        break;
                    case "video":
                        Fill(g, b, -10f, -6f, 13f, 12f, 3f);
                        g.FillPolygon(b, new[] { new PointF(4.5f, -1.5f), new PointF(10f, -5.5f), new PointF(10f, 5.5f), new PointF(4.5f, 1.5f) });
                        break;
                    case "phone.down":
                        using (var thick = new Pen(c, 4.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                            g.DrawArc(thick, -8.5f, -3f, 17f, 12f, 205, 130);
                        break;
                    case "window":
                        using (GraphicsPath path = Layered.RoundedRect(new RectangleF(-9f, -7f, 18f, 14f), 3f)) g.DrawPath(p, path);
                        g.DrawLine(p, -9f, -2.5f, 9f, -2.5f);
                        break;
                    case "arrow.down":
                        g.DrawLine(p, 0, -7f, 0, 6f);
                        g.DrawLines(p, new[] { new PointF(-5f, 1.5f), new PointF(0, 6.5f), new PointF(5f, 1.5f) });
                        break;
                    case "checkmark":
                        g.DrawLines(p, new[] { new PointF(-6f, 0.5f), new PointF(-2f, 5f), new PointF(6.5f, -5f) });
                        break;
                    case "headphones":
                        g.DrawArc(p, -7.5f, -8f, 15f, 15f, 180, 180);
                        Fill(g, b, -9f, -0.5f, 4.5f, 8f, 2f);
                        Fill(g, b, 4.5f, -0.5f, 4.5f, 8f, 2f);
                        break;
                    case "mouse":
                        using (GraphicsPath path = Layered.RoundedRect(new RectangleF(-5.5f, -9f, 11f, 18f), 5.5f)) g.DrawPath(p, path);
                        g.DrawLine(p, 0, -5.5f, 0, -2f);
                        break;
                    case "keyboard":
                        using (GraphicsPath path = Layered.RoundedRect(new RectangleF(-10f, -6f, 20f, 12f), 2.5f)) g.DrawPath(p, path);
                        for (int i = -6; i <= 6; i += 4) g.FillEllipse(b, i - 1f, -3f, 2f, 2f);
                        g.DrawLine(p, -4f, 2.5f, 4f, 2.5f);
                        break;
                    case "iphone":
                        using (GraphicsPath path = Layered.RoundedRect(new RectangleF(-5.5f, -9f, 11f, 18f), 3f)) g.DrawPath(p, path);
                        g.DrawLine(p, -1.5f, -6f, 1.5f, -6f);
                        break;
                    case "laptop":
                        using (GraphicsPath path = Layered.RoundedRect(new RectangleF(-7.5f, -6.5f, 15f, 11f), 2f)) g.DrawPath(p, path);
                        g.DrawLine(p, -10f, 7f, 10f, 7f);
                        break;
                }
                if (slash)
                {
                    using (var gap = new Pen(Color.FromArgb(c.A, 30, 30, 30), 4f)) g.DrawLine(gap, -8f, -9.5f, 9f, 7.5f);
                    g.DrawLine(p, -9f, -9f, 8.5f, 8.5f);
                }
            }
            g.Restore(state);
        }

        static void Fill(Graphics g, Brush b, float x, float y, float w, float h, float r)
        {
            using (GraphicsPath path = Layered.RoundedRect(new RectangleF(x, y, w, h), r)) g.FillPath(b, path);
        }
    }
}
