// macOS-style mouse cursors: the arrow, I-beam, pointing hand, crosshair, resize arrows, move, not-allowed, help and the
// busy ball, drawn here (black with a white outline, as on a Mac) and swapped in for the Windows system cursors while MacDock
// runs. Windows keeps them for the session only: Restore() (switch off, exit) puts the user's own cursors back.
// "Mac cursor" in Settings (@mac-cursor).

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace MacDock
{
    static class MacCursor
    {
        public static bool On { get { return SetCfg.GetBool("mac-cursor", true); } }

        [StructLayout(LayoutKind.Sequential)]
        struct IconInfo { public bool fIcon; public int xHotspot, yHotspot; public IntPtr hbmMask, hbmColor; }
        [DllImport("user32.dll")] static extern bool GetIconInfo(IntPtr h, out IconInfo info);
        [DllImport("user32.dll")] static extern IntPtr CreateIconIndirect(ref IconInfo info);
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
        [DllImport("user32.dll")] static extern bool SetSystemCursor(IntPtr h, uint id);
        [DllImport("user32.dll")] static extern bool SystemParametersInfo(uint action, uint param, IntPtr value, uint flags);
        [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);

        const uint Arrow = 32512, IBeam = 32513, Wait = 32514, Cross = 32515, SizeNwse = 32642, SizeNesw = 32643, SizeWe = 32644,
            SizeNs = 32645, SizeAll = 32646, No = 32648, Hand = 32649, Starting = 32650, Help = 32651;
        static bool applied;
        static int shadowWas = -1; // the Windows "pointer shadow" setting before we turned it off (-1: not changed)
        [DllImport("user32.dll")] static extern bool SystemParametersInfo(uint action, uint param, ref int value, uint flags);

        // Swaps the Windows cursors for the Mac ones (or puts them back). Safe to call again.
        public static void Set(bool on)
        {
            try { if (on) Apply(); else Restore(); }
            catch (Exception ex) { DockLog.Swallowed(ex); }
        }

        public static void Apply()
        {
            if (!On) return;
            int size = Math.Max(18, (int)Math.Round(GetSystemMetrics(13) * 0.5)); // SM_CXCURSOR follows the Windows pointer size setting; scaled down to the Mac pointer's size on screen
            foreach (uint id in new[] { Arrow, IBeam, Wait, Cross, SizeNwse, SizeNesw, SizeWe, SizeNs, SizeAll, No, Hand, Starting, Help })
            {
                IntPtr h = Make(id, size);
                if (h != IntPtr.Zero && !SetSystemCursor(h, id)) DestroyIcon(h); // on success Windows owns the handle
            }
            if (shadowWas < 0)
            {   // the Mac pointer has no Windows-style drop shadow: switch it off for this session only (not saved)
                int on = 0;
                if (SystemParametersInfo(0x101A, 0, ref on, 0)) { shadowWas = on; SystemParametersInfo(0x101B, 0, (IntPtr)0, 0); }
            }
            applied = true;
        }

        public static void Restore()
        {
            if (!applied) return;
            applied = false;
            SystemParametersInfo(0x57, 0, IntPtr.Zero, 0); // SPI_SETCURSORS: reload the user's own cursors
            if (shadowWas >= 0) { SystemParametersInfo(0x101B, 0, (IntPtr)shadowWas, 0); shadowWas = -1; } // and their pointer shadow setting
        }

        static IntPtr Make(uint id, int size)
        {
            Point hot;
            using (Bitmap bmp = Render(id, size, out hot)) return FromBitmap(bmp, hot);
        }

        // The cursor's picture at "size" pixels; "hot" is its click point.
        internal static Bitmap Render(uint id, int size, out Point hot)
        {
            const int Ss = 4; // drawn four times larger, then shrunk: smooth edges
            int big = size * Ss;
            var hi = new Bitmap(big, big, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            float u = big / 32f; // a design unit: the cursors are laid out on a 32 x 32 grid
            PointF h = new PointF(16, 16);
            using (Graphics g = Graphics.FromImage(hi))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.ScaleTransform(u, u);
                switch (id)
                {
                    case Arrow: h = DrawArrow(g, 0, 0); break;
                    case IBeam: DrawIBeam(g); h = new PointF(16, 16); break;
                    case Cross: DrawCross(g); break;
                    case Hand: h = DrawHand(g); break;
                    case SizeWe: DrawDouble(g, 0); break;
                    case SizeNs: DrawDouble(g, 90); break;
                    case SizeNwse: DrawDouble(g, 45); break;
                    case SizeNesw: DrawDouble(g, 135); break;
                    case SizeAll: DrawMove(g); break;
                    case No: h = DrawArrow(g, -2, -2); DrawBadge(g, "no"); break;
                    case Help: h = DrawArrow(g, -2, -2); DrawBadge(g, "?"); break;
                    case Starting: h = DrawArrow(g, -2, -2); DrawBall(g, 22, 22, 6.5f); break;
                    default: DrawBall(g, 16, 16, 10f); break; // Wait: the spinning ball, still
                }
            }
            hot = new Point((int)Math.Round(h.X * size / 32f), (int)Math.Round(h.Y * size / 32f));
            var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(hi, new Rectangle(0, 0, size, size), 0, 0, big, big, GraphicsUnit.Pixel);
            }
            hi.Dispose();
            return bmp;
        }

        static IntPtr FromBitmap(Bitmap bmp, Point hot)
        {
            IntPtr icon = bmp.GetHicon();
            IconInfo info;
            if (!GetIconInfo(icon, out info)) return icon;
            info.fIcon = false; info.xHotspot = hot.X; info.yHotspot = hot.Y;
            IntPtr cursor = CreateIconIndirect(ref info);
            if (info.hbmMask != IntPtr.Zero) DeleteObject(info.hbmMask);
            if (info.hbmColor != IntPtr.Zero) DeleteObject(info.hbmColor);
            DestroyIcon(icon);
            return cursor;
        }

        // ---- drawing: white outline first, black fill on top (the Mac's look) ----
        static readonly Color Ink = Color.FromArgb(255, 20, 20, 20);

        static void Outlined(Graphics g, GraphicsPath p, Color fill, float edge = 1.6f)
        {
            using (var pen = new Pen(Color.White, edge * 2) { LineJoin = LineJoin.Round }) g.DrawPath(pen, p);
            using (var b = new SolidBrush(fill)) g.FillPath(b, p);
        }

        static PointF DrawArrow(Graphics g, float dx, float dy)
        {
            // the pointer: a tip at the top left, a notched tail
            var pts = new[] { new PointF(0, 0), new PointF(0, 16.6f), new PointF(3.8f, 13.2f), new PointF(6.5f, 19.4f), new PointF(9.1f, 18.3f), new PointF(6.4f, 12.3f), new PointF(11.4f, 12.3f) };
            for (int i = 0; i < pts.Length; i++) pts[i] = new PointF(pts[i].X + 4 + dx, pts[i].Y + 3 + dy);
            using (var p = new GraphicsPath()) { p.AddPolygon(pts); Outlined(g, p, Ink, 1.4f); }
            return new PointF(4 + dx, 3 + dy);
        }

        static void DrawIBeam(Graphics g)
        {
            using (var p = new GraphicsPath())
            {
                p.AddRectangle(new RectangleF(15.1f, 6, 1.8f, 20));
                p.AddRectangle(new RectangleF(11.5f, 4.6f, 9f, 1.8f));
                p.AddRectangle(new RectangleF(11.5f, 25.6f, 9f, 1.8f));
                using (var pen = new Pen(Color.White, 2.4f) { LineJoin = LineJoin.Round }) g.DrawPath(pen, p);
                using (var b = new SolidBrush(Ink)) g.FillPath(b, p);
            }
        }

        static void DrawCross(Graphics g)
        {
            using (var p = new GraphicsPath())
            {
                p.AddRectangle(new RectangleF(15.2f, 5, 1.6f, 22));
                p.AddRectangle(new RectangleF(5, 15.2f, 22, 1.6f));
                using (var pen = new Pen(Color.White, 2.2f)) g.DrawPath(pen, p);
                using (var b = new SolidBrush(Ink)) g.FillPath(b, p);
            }
        }

        static PointF DrawHand(Graphics g)
        {
            // pointing hand: white with a black outline
            using (var p = new GraphicsPath())
            {
                AddRound(p, 11.5f, 3.5f, 4.2f, 14f, 2.1f);   // index finger
                AddRound(p, 8.5f, 14f, 15.5f, 13.5f, 5f);    // palm
                AddRound(p, 15.5f, 11.2f, 3.8f, 8f, 1.9f);   // middle knuckle
                AddRound(p, 19f, 11.8f, 3.6f, 8f, 1.8f);     // ring knuckle
                AddRound(p, 22.4f, 12.8f, 3.4f, 8f, 1.7f);   // little knuckle
                AddRound(p, 5.6f, 15.5f, 7f, 4.2f, 2.1f);    // thumb
                using (var pen = new Pen(Ink, 3.2f) { LineJoin = LineJoin.Round }) g.DrawPath(pen, p);
                using (var b = new SolidBrush(Color.White)) g.FillPath(b, p);
            }
            return new PointF(13.6f, 3.6f);
        }

        static void AddRound(GraphicsPath p, float x, float y, float w, float h, float r)
        {
            var gp = new GraphicsPath();
            float d = Math.Min(Math.Min(w, h), r * 2);
            gp.AddArc(x, y, d, d, 180, 90); gp.AddArc(x + w - d, y, d, d, 270, 90);
            gp.AddArc(x + w - d, y + h - d, d, d, 0, 90); gp.AddArc(x, y + h - d, d, d, 90, 90);
            gp.CloseFigure();
            p.AddPath(gp, false);
            gp.Dispose();
        }

        static void Arrowhead(GraphicsPath p, float tipX, float tipY, float dirX)
        {
            // one arrow end, pointing along x: "dirX" is -1 (left) or 1 (right)
            p.AddPolygon(new[] { new PointF(tipX, tipY), new PointF(tipX - dirX * 5.2f, tipY - 4.4f), new PointF(tipX - dirX * 5.2f, tipY - 1.2f),
                new PointF(tipX - dirX * 8f, tipY - 1.2f), new PointF(tipX - dirX * 8f, tipY + 1.2f), new PointF(tipX - dirX * 5.2f, tipY + 1.2f), new PointF(tipX - dirX * 5.2f, tipY + 4.4f) });
        }

        static void DrawDouble(Graphics g, float degrees)
        {
            GraphicsState s = g.Save();
            g.TranslateTransform(16, 16);
            g.RotateTransform(degrees);
            g.TranslateTransform(-16, -16);
            using (var p = new GraphicsPath(FillMode.Winding))
            {
                p.AddRectangle(new RectangleF(10f, 14.8f, 12f, 2.4f));
                p.AddPolygon(new[] { new PointF(4, 16), new PointF(10.4f, 10.4f), new PointF(10.4f, 21.6f) });
                p.AddPolygon(new[] { new PointF(28, 16), new PointF(21.6f, 10.4f), new PointF(21.6f, 21.6f) });
                Outlined(g, p, Ink, 1.3f);
            }
            g.Restore(s);
        }

        static void DrawMove(Graphics g)
        {
            for (int i = 0; i < 4; i++)
            {
                GraphicsState s = g.Save();
                g.TranslateTransform(16, 16); g.RotateTransform(90 * i); g.TranslateTransform(-16, -16);
                using (var p = new GraphicsPath(FillMode.Winding))
                {
                    p.AddRectangle(new RectangleF(15, 8, 2, 8));
                    p.AddPolygon(new[] { new PointF(16, 2.5f), new PointF(11.6f, 8.6f), new PointF(20.4f, 8.6f) });
                    Outlined(g, p, Ink, 1.1f);
                }
                g.Restore(s);
            }
        }

        static void DrawBadge(Graphics g, string kind)
        {
            var r = new RectangleF(16, 16, 13, 13);
            using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, RectangleF.Inflate(r, 1.2f, 1.2f));
            if (kind == "no")
            {
                using (var pen = new Pen(Color.FromArgb(255, 235, 60, 50), 2.2f)) { g.DrawEllipse(pen, RectangleF.Inflate(r, -1.6f, -1.6f)); g.DrawLine(pen, r.Left + 3, r.Bottom - 3, r.Right - 3, r.Top + 3); }
            }
            else
            {   // a question mark drawn as a path (no font: this PC has thousands of them)
                float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
                using (var pen = new Pen(Ink, 1.9f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                using (var b = new SolidBrush(Ink))
                {
                    g.DrawArc(pen, cx - 2.6f, cy - 4.6f, 5.2f, 5.2f, 200, 250);
                    g.DrawLine(pen, cx, cy - 0.6f, cx, cy + 1.2f);
                    g.FillEllipse(b, cx - 1.1f, cy + 2.4f, 2.2f, 2.2f);
                }
            }
        }

        // the macOS busy ball: a rainbow of wedges
        static void DrawBall(Graphics g, float cx, float cy, float rad)
        {
            var box = new RectangleF(cx - rad, cy - rad, rad * 2, rad * 2);
            using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, RectangleF.Inflate(box, 1.3f, 1.3f));
            Color[] wedge = { Color.FromArgb(255, 80, 70), Color.FromArgb(255, 160, 50), Color.FromArgb(255, 220, 60), Color.FromArgb(90, 200, 90), Color.FromArgb(70, 140, 250), Color.FromArgb(170, 90, 220) };
            for (int i = 0; i < wedge.Length; i++)
                using (var b = new SolidBrush(wedge[i])) g.FillPie(b, box.X, box.Y, box.Width, box.Height, i * 60f - 90, 60f);
            using (var pen = new Pen(Color.FromArgb(90, 0, 0, 0), 0.8f)) g.DrawEllipse(pen, box);
        }
    }
}
