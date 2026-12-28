// SF Symbols-style menu icons: single stroke with rounded caps, drawn centred on (0,0) in a 20-unit box.

using System.Drawing;
using System.Drawing.Drawing2D;

namespace MacDock
{
    static class MenuGlyphs
    {
        public static void Draw(Graphics g, string name, float cx, float cy, float scale, Color c)
        {
            GraphicsState state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TranslateTransform(cx, cy);
            g.ScaleTransform(scale, scale);
            using (var p = new Pen(c, 1.7f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                Paint(g, p, name);
            g.Restore(state);
        }

        static void Box(Graphics g, Pen p, float x, float y, float w, float h, float r)
        {
            using (GraphicsPath path = Layered.RoundedRect(new RectangleF(x, y, w, h), r)) g.DrawPath(p, path);
        }

        static void Line(Graphics g, Pen p, params float[] v)
        {
            var pts = new PointF[v.Length / 2];
            for (int i = 0; i < pts.Length; i++) pts[i] = new PointF(v[i * 2], v[i * 2 + 1]);
            g.DrawLines(p, pts);
        }

        static void HideWidgets(Graphics g, Pen p)
        {
            Box(g, p, -8f, -7.5f, 6.6f, 6.6f, 2f);
            Box(g, p, 1.4f, -7.5f, 6.6f, 6.6f, 2f);
            Box(g, p, -8f, 2f, 16f, 5.8f, 2f);
            Line(g, p, -8.5f, -9f, 8.5f, 9f);
        }

        static void Folder(Graphics g, Pen p)
        {
            using (var f = new GraphicsPath())
            {
                f.AddArc(-8.5f, -7f, 4f, 4f, 180, 90);
                f.AddLine(-3.2f, -7f, -1f, -4.8f);
                f.AddArc(4.5f, -4.8f, 4f, 4f, 270, 90);
                f.AddArc(4.5f, 3f, 4f, 4f, 0, 90);
                f.AddArc(-8.5f, 3f, 4f, 4f, 90, 90);
                f.CloseFigure();
                g.DrawPath(p, f);
            }
        }

        static void Paint(Graphics g, Pen p, string name)
        {
            switch (name)
            {
                case "open": // arrow.up.forward.app
                    Box(g, p, -8, -8, 16, 16, 4.5f);
                    Line(g, p, -3.2f, 3.2f, 3.2f, -3.2f);
                    Line(g, p, -1.8f, -3.2f, 3.2f, -3.2f, 3.2f, 1.8f);
                    break;
                case "folder": Folder(g, p); break;
                case "hidewidgets": HideWidgets(g, p); break;
                case "doc": Line(g, p, 2, -8.5f, -6, -8.5f, -6, 8.5f, 6, 8.5f, 6, -4.5f, 2, -8.5f, 2, -4.5f, 6, -4.5f); break;
                case "doc.on.doc": Box(g, p, -7, -4, 10, 12.5f, 2); Line(g, p, -3, -7, -3, -8.5f, 7, -8.5f, 7, 4, 5.5f, 4); break;
                case "link": Box(g, p, -9, -3.5f, 11, 7, 3.5f); Box(g, p, -2, -3.5f, 11, 7, 3.5f); break;
                case "envelope": Box(g, p, -8.5f, -6, 17, 12, 2.5f); Line(g, p, -7.5f, -4.5f, 0, 1.5f, 7.5f, -4.5f); break;
                case "printer": Box(g, p, -8.5f, -3, 17, 8, 2); Line(g, p, -5, -3, -5, -8.5f, 5, -8.5f, 5, -3); Box(g, p, -5, 2, 10, 6.5f, 1); break;
                case "square.and.arrow.up": Line(g, p, -3.5f, -2.5f, -6.5f, -2.5f, -6.5f, 8.5f, 6.5f, 8.5f, 6.5f, -2.5f, 3.5f, -2.5f); Line(g, p, 0, -9, 0, 2.5f); Line(g, p, -3.2f, -5.8f, 0, -9, 3.2f, -5.8f); break;
                case "folder.open": Folder(g, p); Line(g, p, -8.5f, -1.5f, 8.5f, -1.5f); break;
                case "folder.minus": Folder(g, p); Line(g, p, -3, 1.2f, 3, 1.2f); break;
                case "folder.plus": Folder(g, p); Line(g, p, -3, 1.2f, 3, 1.2f); Line(g, p, 0, -1.8f, 0, 4.2f); break;
                case "eye":
                    g.DrawBezier(p, -9, 0, -4.5f, -7.5f, 4.5f, -7.5f, 9, 0);
                    g.DrawBezier(p, -9, 0, -4.5f, 7.5f, 4.5f, 7.5f, 9, 0);
                    g.DrawEllipse(p, -2.6f, -2.6f, 5.2f, 5.2f);
                    break;
                case "eye.slash":
                    g.DrawBezier(p, -9, 0, -4.5f, -7.5f, 4.5f, -7.5f, 9, 0);
                    g.DrawBezier(p, -9, 0, -4.5f, 7.5f, 4.5f, 7.5f, 9, 0);
                    g.DrawEllipse(p, -2.6f, -2.6f, 5.2f, 5.2f);
                    Line(g, p, -7.5f, -7.5f, 7.5f, 7.5f);
                    break;
                case "pin":
                case "pin.slash":
                    Line(g, p, -3.5f, -8, 3.5f, -8);
                    Line(g, p, -2.5f, -8, -2.8f, -2.5f, -5.2f, 1.5f, 5.2f, 1.5f, 2.8f, -2.5f, 2.5f, -8);
                    Line(g, p, 0, 1.5f, 0, 8.5f);
                    if (name == "pin.slash") Line(g, p, -8, -7, 8, 7);
                    break;
                case "lock":
                case "lock.open":
                    Box(g, p, -6.5f, -1, 13, 9.5f, 2.5f);
                    if (name == "lock") { g.DrawArc(p, -4, -8.5f, 8, 8, 180, 180); Line(g, p, -4, -4.5f, -4, -1); Line(g, p, 4, -4.5f, 4, -1); }
                    else { g.DrawArc(p, -4, -9, 8, 8, 180, 180); Line(g, p, -4, -5, -4, -1); Line(g, p, 4, -5, 4, -3.5f); }
                    break;
                case "dock": // dock.rectangle
                    Box(g, p, -8.5f, -7, 17, 14, 3.5f);
                    Line(g, p, -4.5f, 3.2f, 4.5f, 3.2f);
                    break;
                case "grid": // square.grid.2x2
                    for (int i = 0; i < 4; i++) Box(g, p, i % 2 == 0 ? -8 : 1.4f, i < 2 ? -8 : 1.4f, 6.6f, 6.6f, 2);
                    break;
                case "workspace": // a desktop with its windows side by side
                    Box(g, p, -8.5f, -7, 17, 14, 3);
                    Line(g, p, 0, -7, 0, 7); Line(g, p, 0, 0, 8.5f, 0);
                    break;
                case "sort": // arrow.up.arrow.down
                    Line(g, p, -4, 8, -4, -8); Line(g, p, -7.5f, -4.5f, -4, -8, -0.5f, -4.5f);
                    Line(g, p, 4, -8, 4, 8); Line(g, p, 0.5f, 4.5f, 4, 8, 7.5f, 4.5f);
                    break;
                case "photo":
                    Box(g, p, -8.5f, -7, 17, 14, 3);
                    g.DrawEllipse(p, -5, -3.8f, 3, 3);
                    Line(g, p, -6, 7, 1.8f, -0.5f, 8.5f, 5);
                    break;
                case "pencil":
                    Line(g, p, -7.5f, 7.5f, -6.3f, 2.8f, 4, -7.5f, 7.5f, -4, -2.8f, 6.3f, -7.5f, 7.5f);
                    Line(g, p, 1.8f, -5.3f, 5.3f, -1.8f);
                    break;
                case "trash":
                    Line(g, p, -7.5f, -5, 7.5f, -5);
                    Line(g, p, -2.8f, -5, -2.2f, -8, 2.2f, -8, 2.8f, -5);
                    Line(g, p, -5.8f, -5, -4.8f, 6.5f, -3.2f, 8, 3.2f, 8, 4.8f, 6.5f, 5.8f, -5);
                    Line(g, p, -1.8f, -1.5f, -1.6f, 4.5f);
                    Line(g, p, 1.8f, -1.5f, 1.6f, 4.5f);
                    break;
                case "chevron": Line(g, p, -2, -4.5f, 2.5f, 0, -2, 4.5f); break;
            }
        }
    }
}
