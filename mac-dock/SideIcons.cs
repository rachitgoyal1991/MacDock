// Settings sidebar icons, macOS System Settings style: a coloured rounded tile with a white SF Symbols-style symbol drawn
// as vectors (one stroke weight, round caps and joins). Symbols are laid out on a 24px tile, centred on 0,0 (about -8..8).
using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace MacDock
{
    static class SideIcons
    {
        static readonly Color Blue = Color.FromArgb(10, 132, 255), Grey = Color.FromArgb(142, 142, 147), Green = Color.FromArgb(48, 190, 84),
            Orange = Color.FromArgb(255, 149, 0), Red = Color.FromArgb(255, 69, 58), Pink = Color.FromArgb(255, 55, 110),
            Indigo = Color.FromArgb(94, 92, 230), Purple = Color.FromArgb(175, 82, 222), Cyan = Color.FromArgb(42, 168, 224),
            Teal = Color.FromArgb(0, 166, 180), Black = Color.FromArgb(22, 22, 24);

        static bool Tint(string key, out Color c)
        {
            switch (key)
            {
                case "general": case "menubar": case "menubar-clock": case "menubar-controls": case "menubar-status": case "menubar-tools": case "menubar-apps": case "menubar-readouts": case "menubar-order": case "tray": case "controlcenter":
                case "shortcuts": case "advanced": case "island-advanced": case "sys-accounts": case "sys-update": case "sys-about":
                case "sys-input": case "sys-system": case "sys-display-sound": case "sys-network-bluetooth": case "sys-devices": c = Grey; return true;
                case "appearance": case "windows-minimize": case "corners": case "dock": case "island": c = Black; return true;
                case "icons": case "island-popups": c = Orange; return true;
                case "island-nowplaying": c = Pink; return true;
                case "windows-stage": case "windows-previews": case "windows": case "about": case "sys-display": case "sys-network-wifi": case "sys-network": case "sys-privacy-permissions": case "sys-privacy": case "sys-time": case "windows-quicklook": case "sys-files": case "widgets-data": case "sys-network-advanced": case "island-internet": case "sys-access": c = Blue; return true;
                case "windows-apps": case "launchpad": case "screensaver-standby": case "screensaver": case "sys-apps-startup": case "sys-apps-installed": case "sys-apps": case "island-siri": c = Indigo; return true;
                case "screensaver-media": case "wallpaper": case "wallpaper-online": case "wallpaper-aerial": case "wallpaper-auto": case "wallpaper-location": case "wallpaper-credits": c = Cyan; return true;
                case "widgets-gallery": case "widgets": case "island-widgets": case "sys-power": case "phone": c = Green; return true;
                case "capture-recording": case "capture": case "dictation": case "dictation-engine": case "dictation-advanced": case "island-gestures": case "touchpad": c = Purple; return true;
                case "sys-notif-apps": case "sys-notif": case "island-alerts": c = Red; return true;
                case "sys-personal": c = Teal; return true;
            }
            c = Grey; return false;
        }

        // Returns false when the key has no symbol (the caller then draws its own fallback). glyph and fontName are unused.
        public static bool Draw(Graphics g, string key, RectangleF r, string glyph, string fontName)
        {
            Color c;
            if (!Tint(key, out c)) return false;
            var old = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            Tile(g, r, c);
            g.TranslateTransform(r.X + r.Width / 2f, r.Y + r.Height / 2f);
            g.ScaleTransform(r.Width / 24f, r.Height / 24f);
            using (var pen = new Pen(Color.White, 1.45f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            using (var fill = new SolidBrush(Color.White))
                Symbol(g, key, pen, fill);
            g.Restore(old);
            return true;
        }

        // The one tile every Settings icon sits on.
        public static void Tile(Graphics g, RectangleF r, Color c)
        {
            using (var path = SetUi.Round(r, r.Width * 0.27f))
            using (var lg = new LinearGradientBrush(new RectangleF(r.X, r.Y - 1, r.Width, r.Height + 2), Lift(c, 22), c, 90f))
            {
                g.FillPath(lg, path);
                if (c == Black) using (var rim = new Pen(Color.FromArgb(46, 255, 255, 255))) g.DrawPath(rim, path);
            }
        }

        static Color Lift(Color c, int by) { return Color.FromArgb(Math.Min(255, c.R + by), Math.Min(255, c.G + by), Math.Min(255, c.B + by)); }

        static void Box(Graphics g, Pen p, float x, float y, float w, float h, float rad) { using (var path = SetUi.Round(new RectangleF(x, y, w, h), rad)) g.DrawPath(p, path); }
        static void Solid(Graphics g, Brush b, float x, float y, float w, float h, float rad) { using (var path = SetUi.Round(new RectangleF(x, y, w, h), rad)) g.FillPath(b, path); }
        static void Ring(Graphics g, Pen p, float x, float y, float rad) { g.DrawEllipse(p, x - rad, y - rad, rad * 2, rad * 2); }
        static void Dot(Graphics g, Brush b, float x, float y, float rad) { g.FillEllipse(b, x - rad, y - rad, rad * 2, rad * 2); }
        static void Line(Graphics g, Pen p, params float[] v)
        {
            var pts = new PointF[v.Length / 2];
            for (int i = 0; i < pts.Length; i++) pts[i] = new PointF(v[i * 2], v[i * 2 + 1]);
            g.DrawLines(p, pts);
        }

        static void Gear(Graphics g, Pen p)
        {
            var pts = new PointF[32];
            for (int i = 0; i < 32; i++)
            {
                double a = (i - 0.5) * Math.PI / 16; float rad = (i % 4) < 2 ? 7.2f : 5.4f;
                pts[i] = new PointF((float)(Math.Cos(a) * rad), (float)(Math.Sin(a) * rad));
            }
            g.DrawPolygon(p, pts); Ring(g, p, 0, 0, 2.3f);
        }

        static void Bell(Graphics g, Pen p)
        {
            using (var path = new GraphicsPath())
            {
                path.AddBezier(-6.5f, 3.8f, -3.5f, 1.5f, -5.5f, -6.2f, 0, -6.2f);
                path.AddBezier(0, -6.2f, 5.5f, -6.2f, 3.5f, 1.5f, 6.5f, 3.8f);
                path.CloseFigure(); g.DrawPath(p, path);
            }
            g.DrawArc(p, -2, 4, 4, 3.4f, 15, 150);
        }

        static void Globe(Graphics g, Pen p)
        {
            Ring(g, p, 0, 0, 7); g.DrawEllipse(p, -3.2f, -7, 6.4f, 14); g.DrawLine(p, -7, 0, 7, 0);
        }

        static void Symbol(Graphics g, string key, Pen p, Brush b)
        {
            switch (key)
            {
                case "general": Gear(g, p); break;
                case "appearance": // half-filled circle
                    Ring(g, p, 0, 0, 6.8f); g.FillPie(b, -6.8f, -6.8f, 13.6f, 13.6f, -90, 180); break;
                case "icons": // star
                {
                    var s = new PointF[10];
                    for (int i = 0; i < 10; i++)
                    {
                        double a = -Math.PI / 2 + i * Math.PI / 5; float rad = i % 2 == 0 ? 7.6f : 3.4f;
                        s[i] = new PointF((float)(Math.Cos(a) * rad), (float)(Math.Sin(a) * rad) + 0.6f);
                    }
                    g.FillPolygon(b, s); g.DrawPolygon(p, s); break;
                }
                case "windows-minimize": case "dock": Box(g, p, -7.5f, -6, 15, 12, 2.8f); Solid(g, b, -4.8f, 1.6f, 9.6f, 2.4f, 1.1f); break;
                case "windows-stage": case "windows-previews": case "windows": Box(g, p, -7.5f, -6, 15, 12, 2.8f); g.DrawLine(p, -7.5f, -2.4f, 7.5f, -2.4f); Dot(g, b, -5.1f, -4.2f, 0.8f); Dot(g, b, -2.7f, -4.2f, 0.8f); break;
                case "windows-apps": case "launchpad": case "sys-apps-startup": case "sys-apps-installed": case "sys-apps": case "menubar-apps":
                    for (int x = 0; x < 3; x++) for (int y = 0; y < 3; y++) Solid(g, b, -7 + x * 5.1f, -7 + y * 5.1f, 3.8f, 3.8f, 1.1f);
                    break;
                case "screensaver-media": case "wallpaper": case "wallpaper-online": case "wallpaper-auto": case "wallpaper-location":
                    Box(g, p, -7.5f, -6.2f, 15, 12.4f, 2.8f); Dot(g, b, -3.4f, -2.4f, 1.5f);
                    g.DrawBezier(p, -7, 3.6f, -1, -2.6f, 1.5f, 5.6f, 7, 0.4f); break;
                case "wallpaper-aerial": Box(g, p, -7.5f, -6, 15, 12, 2.8f); g.FillPolygon(b, new[] { new PointF(-2, -3), new PointF(3.4f, 0), new PointF(-2, 3) }); break;
                case "wallpaper-credits": case "about": case "sys-about": Ring(g, p, 0, 0, 7); Dot(g, b, 0, -3.4f, 1.05f); g.DrawLine(p, 0, -0.6f, 0, 3.8f); break;
                case "widgets-gallery": case "widgets": case "island-widgets":
                    Solid(g, b, -7, -7, 6.2f, 6.2f, 1.6f); Box(g, p, 1.3f, -6.4f, 5.2f, 5.2f, 1.4f); Box(g, p, -6.4f, 1.3f, 12.9f, 5.2f, 1.6f); break;
                case "screensaver-standby": case "screensaver": Box(g, p, -7.5f, -6.5f, 15, 10.5f, 2.2f); g.DrawLine(p, -3.5f, 7, 3.5f, 7); g.DrawLine(p, 0, 4, 0, 7); Dot(g, b, 0, -1.2f, 2); break;
                case "menubar": Box(g, p, -7.5f, -6, 15, 12, 2.8f); Solid(g, b, -5.4f, -4.1f, 10.8f, 2.2f, 1); break;
                case "menubar-clock": Ring(g, p, 0, 0, 7); Line(g, p, 0, -4, 0, 0, 3, 2); break;
                case "menubar-status": Box(g, p, -7.5f, -4, 13, 8, 2.4f); Solid(g, b, -5.6f, -2.1f, 6.5f, 4.2f, 1); g.DrawLine(p, 7.6f, -1.4f, 7.6f, 1.4f); break;
                case "menubar-tools": Line(g, p, -7, -3, -7, -6, -3, -6); Line(g, p, 3, -6, 7, -6, 7, -3); Line(g, p, 7, 3, 7, 6, 3, 6); Line(g, p, -3, 6, -7, 6, -7, 3); Dot(g, b, 0, 0, 2.4f); break;
                case "menubar-readouts": g.DrawLine(p, -5, 6, -5, 1); g.DrawLine(p, 0, 6, 0, -6); g.DrawLine(p, 5, 6, 5, -2); break;
                case "menubar-order": for (int i = -1; i <= 1; i++) { g.DrawLine(p, -2.5f, i * 4.6f, 6.5f, i * 4.6f); Dot(g, b, -6, i * 4.6f, 1.1f); } break;
                case "tray": Box(g, p, -7, -6, 14, 12, 2.8f); Line(g, p, -7, 1, -2.8f, 1, -1.6f, 3, 1.6f, 3, 2.8f, 1, 7, 1); break;
                case "controlcenter": case "menubar-controls":
                    Box(g, p, -7, -6.4f, 14, 5.4f, 2.7f); Dot(g, b, 4.3f, -3.7f, 1.6f);
                    Box(g, p, -7, 1, 14, 5.4f, 2.7f); Dot(g, b, -4.3f, 3.7f, 1.6f); break;
                case "island": Solid(g, b, -7.5f, -3.2f, 15, 6.4f, 3.2f); using (var k = new SolidBrush(Black)) Dot(g, k, 4.3f, 0, 1.4f); break;
                case "island-nowplaying":
                    Dot(g, b, -3.8f, 4.4f, 2.2f); Dot(g, b, 4.2f, 3, 2.2f); Line(g, p, -2, 4.4f, -2, -4.6f, 6, -6.2f, 6, 3); g.DrawLine(p, -2, -2, 6, -3.6f); break;
                case "island-alerts": case "sys-notif-apps": case "sys-notif": Bell(g, p); break;
                case "island-popups": Box(g, p, -7, -6, 14, 10, 3); Line(g, p, -3.5f, 4, -3.5f, 7, 0, 4); break;
                case "corners": Box(g, p, -7.5f, -6, 15, 12, 2.8f); Dot(g, b, -4.6f, -3.1f, 1.5f); Dot(g, b, 4.6f, 3.1f, 1.5f); break;
                case "island-gestures": case "touchpad": Box(g, p, -7.5f, -6, 15, 12, 2.8f); Dot(g, b, -2.6f, -1.2f, 1.6f); Dot(g, b, 2.6f, -1.2f, 1.6f); g.DrawLine(p, -7.5f, 2.6f, 7.5f, 2.6f); break;
                case "island-siri": Box(g, p, -2.6f, -7, 5.2f, 9, 2.6f); g.DrawArc(p, -5.4f, -5.6f, 10.8f, 10, 10, 160); g.DrawLine(p, 0, 4.4f, 0, 7); break;
                case "widgets-data": case "sys-network-advanced": case "island-internet": case "sys-time": Globe(g, p); break;
                case "phone": Box(g, p, -4.4f, -7.5f, 8.8f, 15, 2.4f); g.DrawLine(p, -1.4f, 4.6f, 1.4f, 4.6f); break;
                case "island-advanced": case "advanced": case "dictation-advanced":
                    for (int i = -1; i <= 1; i++) g.DrawLine(p, -7, i * 4.8f, 7, i * 4.8f);
                    using (var k = new SolidBrush(Grey)) { float[] kx = { -3, 3.2f, -0.6f }; for (int i = 0; i < 3; i++) { Dot(g, k, kx[i], (i - 1) * 4.8f, 2); Ring(g, p, kx[i], (i - 1) * 4.8f, 2); } }
                    break;
                case "dictation": case "dictation-engine": // mic.fill
                    g.FillEllipse(b, -2.6f, -7.5f, 5.2f, 5.2f); g.FillRectangle(b, -2.6f, -4.9f, 5.2f, 4.7f); g.FillEllipse(b, -2.6f, -2.8f, 5.2f, 5.2f);
                    g.DrawArc(p, -4.8f, -4.6f, 9.6f, 9.4f, 0, 180); g.DrawLine(p, 0, 4.8f, 0, 7.2f); g.DrawLine(p, -2.8f, 7.2f, 2.8f, 7.2f); break;
                case "capture-recording": case "capture":
                    Line(g, p, -4, -3.8f, -2.4f, -6, 2.4f, -6, 4, -3.8f); Box(g, p, -7.5f, -3.8f, 15, 10, 2.6f); Ring(g, p, 0, 1.2f, 2.6f); break;
                case "shortcuts":
                    Box(g, p, -7.5f, -5.2f, 15, 10.4f, 2.4f);
                    for (int i = -1; i <= 1; i++) Dot(g, b, i * 4.2f, -1.8f, 0.95f);
                    g.DrawLine(p, -3.4f, 2, 3.4f, 2); break;
                case "sys-display":
                    Ring(g, p, 0, 0, 3);
                    for (int i = 0; i < 8; i++) { double a = i * Math.PI / 4; float cx = (float)Math.Cos(a), cy = (float)Math.Sin(a); g.DrawLine(p, cx * 5.3f, cy * 5.3f, cx * 7.1f, cy * 7.1f); }
                    break;
                case "sys-network-wifi": case "sys-network":
                    g.DrawArc(p, -9, -5, 18, 18, 225, 90); g.DrawArc(p, -5.6f, -1.2f, 11.2f, 11.2f, 225, 90); Dot(g, b, 0, 4.8f, 1.5f); break;
                case "sys-power": Box(g, p, -8, -4.2f, 13.6f, 8.4f, 2.4f); Solid(g, b, -5.9f, -2.1f, 7.6f, 4.2f, 1); g.DrawLine(p, 7.8f, -1.4f, 7.8f, 1.4f); break;
                case "sys-personal": // paintbrush
                    Line(g, p, 7, -7, 0, 0.4f);
                    using (var path = new GraphicsPath()) { path.AddBezier(-1.2f, -1, -5.5f, -0.5f, -3.5f, 4, -7, 6.2f); path.AddBezier(-7, 6.2f, -1, 8, 2.5f, 4.5f, 1.4f, 1.6f); path.CloseFigure(); g.FillPath(b, path); g.DrawPath(p, path); }
                    break;
                case "sys-privacy-permissions": case "sys-privacy": // raised shield with a check
                    using (var path = new GraphicsPath())
                    {
                        path.AddBezier(0, -7.2f, 2, -5.6f, 4, -5, 6, -5);
                        path.AddBezier(6, -5, 6.4f, 1.5f, 4, 5, 0, 7.2f);
                        path.AddBezier(0, 7.2f, -4, 5, -6.4f, 1.5f, -6, -5);
                        path.AddBezier(-6, -5, -4, -5, -2, -5.6f, 0, -7.2f);
                        g.DrawPath(p, path);
                    }
                    Line(g, p, -2.6f, 0, -0.7f, 2, 2.8f, -1.8f); break;
                case "sys-accounts": Dot(g, b, 0, -3.4f, 3.2f); g.FillPie(b, -6.6f, 1.2f, 13.2f, 11.6f, 180, 180); break;
                case "sys-update":
                    g.DrawArc(p, -6.4f, -6.4f, 12.8f, 12.8f, 200, 130); g.DrawArc(p, -6.4f, -6.4f, 12.8f, 12.8f, 20, 130);
                    Line(g, p, 6.4f, -6.6f, 5.8f, -2.8f, 2.2f, -3.4f); Line(g, p, -6.4f, 6.6f, -5.8f, 2.8f, -2.2f, 3.4f); break;
                case "windows-quicklook": case "sys-files":
                    using (var path = new GraphicsPath())
                    {
                        path.AddLines(new[] { new PointF(-7.4f, 4), new PointF(-7.4f, -4.4f), new PointF(-5.6f, -6), new PointF(-2.4f, -6), new PointF(-0.4f, -3.8f), new PointF(5.6f, -3.8f), new PointF(7.4f, -2), new PointF(7.4f, 4), new PointF(5.6f, 5.8f), new PointF(-5.6f, 5.8f) });
                        path.CloseFigure(); g.DrawPath(p, path);
                    }
                    g.DrawLine(p, -7.4f, -1, 7.4f, -1); break;
                case "sys-input": Box(g, p, -5, -7.5f, 10, 15, 5); g.DrawLine(p, 0, -4.4f, 0, -1.4f); break; // mouse
                case "sys-system": Box(g, p, -7.5f, -4.6f, 15, 9.2f, 2.6f); Dot(g, b, 4.2f, 1.2f, 1.1f); g.DrawLine(p, -4.6f, 1.2f, -0.6f, 1.2f); break; // drive
                case "sys-access": Ring(g, p, 0, 0, 7.4f); Dot(g, b, 0, -3.9f, 1.3f); Line(g, p, -4, -1.6f, 4, -1.6f); Line(g, p, 0, -1.6f, 0, 1); Line(g, p, -2.4f, 4.8f, 0, 1, 2.4f, 4.8f); break;
                case "sys-display-sound": case "sys-network-bluetooth": case "sys-devices": g.DrawArc(p, -6.4f, -6.4f, 12.8f, 12.8f, 180, 180); Line(g, p, -6.4f, 0, -6.4f, 2); Line(g, p, 6.4f, 0, 6.4f, 2); Solid(g, b, -7.2f, 1, 3.8f, 6, 1.7f); Solid(g, b, 3.4f, 1, 3.8f, 6, 1.7f); break; // headphones
            }
        }
    }
}
