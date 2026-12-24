// The Island over the live blur: its black shell turns into dark glass as it opens. With the custom glass (or while
// closed) it stays solid black.

using System;
using System.Drawing;
using System.Windows.Forms;

namespace MacDock
{
    static class IslandGlass
    {
        public static byte Floor { get { return Styles.ClearWidgets ? (byte)72 : (byte)176; } } // alpha of the black shell when fully open

        // Dark glass fill for the Island shell when LiveBlur is off (matches Mission Control's dark glass tint).
        // Stays solid black while closed (open == 0) and when LiveBlur is on (GlassBase handles translucency there).
        public static Color ShellColor(float open)
        {
            if (LiveBlur.On || open <= 0.01f) return Color.Black;
            float k = Math.Max(0f, Math.Min(1f, open));
            byte targetA = Styles.ClearWidgets ? (byte)148 : (byte)236;
            return Color.FromArgb((int)Math.Round(255 - (255 - targetA) * k), (int)Math.Round(14 * k), (int)Math.Round(14 * k), (int)Math.Round(17 * k));
        }

        // The opaque colour the edit and note sheets are filled with: the glass panel at rest, so opening one does not jump to black.
        public static Color SheetColor { get { return LiveBlur.On ? Color.Black : Color.FromArgb(22, 22, 25); } }

        // Premultiplied ARGB version of ShellColor for Surface.OverBlack's fast single-pass fill.
        public static uint ShellPargb(float open)
        {
            Color c = ShellColor(open);
            uint a = c.A, r = (uint)((c.R * a + 127) / 255), g = (uint)((c.G * a + 127) / 255), b = (uint)((c.B * a + 127) / 255);
            return (a << 24) | (r << 16) | (g << 8) | b;
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool SetWindowDisplayAffinity(IntPtr h, uint affinity);

        // Captures the screen region behind the Island off the UI thread, blurs only the panel area (blurRgn),
        // and pre-tints it with ShellColor(1f) so painting the open panel is a single fast TextureBrush fill.
        public static Bitmap CaptureBlurred(IntPtr hwnd, Rectangle screenRect, Rectangle? blurRgn = null)
        {
            if (screenRect.Width <= 0 || screenRect.Height <= 0) return null;
            var shot = new Bitmap(screenRect.Width, screenRect.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            try
            {
                if (hwnd != IntPtr.Zero) SetWindowDisplayAffinity(hwnd, 0x11); // WDA_EXCLUDEFROMCAPTURE
                try
                {
                    using (Graphics g = Graphics.FromImage(shot))
                        g.CopyFromScreen(screenRect.Location, Point.Empty, screenRect.Size);
                }
                finally { if (hwnd != IntPtr.Zero) SetWindowDisplayAffinity(hwnd, 0); }

                using (Bitmap blurred = GlassPanel.BlurBitmap(shot, 28, blurRgn))
                {
                    var tinted = new Bitmap(screenRect.Width, screenRect.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                    using (Graphics g = Graphics.FromImage(tinted))
                    {
                        g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
                        using (var ia = new System.Drawing.Imaging.ImageAttributes())
                        {   // desaturate and dim the wallpaper behind the glass so it reads as one even tone, not a colour ramp
                            float sat = 0.7f, br = 0.8f, ir = (1 - sat) * 0.3086f, ig = (1 - sat) * 0.6094f, ib = (1 - sat) * 0.0820f;
                            ia.SetColorMatrix(new System.Drawing.Imaging.ColorMatrix(new float[][] {
                                new float[] { (ir + sat) * br, ir * br, ir * br, 0, 0 }, new float[] { ig * br, (ig + sat) * br, ig * br, 0, 0 },
                                new float[] { ib * br, ib * br, (ib + sat) * br, 0, 0 }, new float[] { 0, 0, 0, 1, 0 }, new float[] { 0, 0, 0, 0, 1 } }));
                            g.DrawImage(blurred, new Rectangle(0, 0, screenRect.Width, screenRect.Height), 0, 0, blurred.Width, blurred.Height, GraphicsUnit.Pixel, ia);
                        }
                        g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceOver;
                        using (var tint = new SolidBrush(ShellColor(1f)))
                            g.FillRectangle(tint, 0, 0, screenRect.Width, screenRect.Height);
                    }
                    return tinted;
                }
            }
            catch { return null; }
            finally { shot.Dispose(); }
        }

        // A soft drop shadow: thin layers that add up towards the edge, so it has no visible border.
        public static void Shadow(Graphics g, RectangleF pill, float radius, float strength)
        {
            int a = (int)Math.Round(3 * Math.Max(0f, Math.Min(1f, strength)));
            if (a <= 0) return;
            var state = g.Save();
            if (pill.Width > 2 * radius + 4 && pill.Height > 12) // the body covers the middle: don't fill it eight times
                g.ExcludeClip(Rectangle.Round(RectangleF.FromLTRB(pill.Left + radius, pill.Top + 2, pill.Right - radius, pill.Bottom - 6)));
            using (var brush = new SolidBrush(Color.FromArgb(a, 0, 0, 0)))
                for (int i = 1; i <= 8; i++)
                {
                    float grow = i * 1.25f - 3;
                    RectangleF r = RectangleF.Inflate(pill, grow, grow);
                    r.Offset(0, 3);
                    using (var path = Layered.RoundedRect(r, Math.Max(1f, radius + grow))) g.FillPath(brush, path);
                }
            g.Restore(state);
        }

        // "pill" and "radius" are in canvas units, "us" the canvas-to-pixel scale, "open" 0 (closed) to 1.
        public static void Apply(Control host, Surface surface, RectangleF pill, float radius, double open, float us)
        {
            float k = LiveBlur.On && !double.IsNaN(open) ? (float)Math.Max(0, Math.Min(1, open)) : 0;
            surface.GlassBase = k > 0.01f ? (byte)Math.Round(255 - (255 - Floor) * k) : (byte)0;
            if (surface.GlassBase == 0) { LiveBlur.Set(host); return; }
            var px = new RectangleF(pill.X * us, pill.Y * us, pill.Width * us, pill.Height * us);
            LiveBlur.Set(host, new GlassShape(RectangleF.Inflate(px, -1f, -1f), radius * us - 1));
        }
    }
}
