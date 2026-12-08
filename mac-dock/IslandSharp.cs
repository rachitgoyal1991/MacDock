// The Island's small symbols as sharp as the digits beside them: each is drawn at screen pixels, its soft edges are
// tightened (text gets this from hinting, shapes don't) and the result is copied across one to one. Large symbols are
// crisp already and are drawn straight.

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace MacDock
{
    static class IslandSharp
    {
        // "reach": the width, in the caller's units, the symbol stays within; "paint" draws it opaque round (x, y).
        public static void Run(Graphics g, float cx, float cy, float reach, Color c, Action<Graphics, float, float, Color> paint)
        {
            float px, py, sx, sy;
            bool turned;
            using (Matrix m = g.Transform)
            {
                float[] e = m.Elements;
                px = e[0]; py = e[3]; sx = cx * px + e[4]; sy = cy * py + e[5];
                turned = e[1] != 0 || e[2] != 0 || px <= 0 || Math.Abs(px - py) > 0.001f;
            }
            int side = turned ? 0 : (int)Math.Ceiling(reach * px) / 2 * 2 + 4;
            if (side < 6 || side > 96) { paint(g, cx, cy, c); return; }
            using (var bmp = new Bitmap(side, side, PixelFormat.Format32bppArgb))
            {
                using (Graphics own = Graphics.FromImage(bmp))
                {
                    own.SmoothingMode = SmoothingMode.AntiAlias;
                    own.ScaleTransform(px, px);
                    paint(own, side / 2f / px, side / 2f / px, Color.FromArgb(255, c));
                }
                var data = bmp.LockBits(new Rectangle(0, 0, side, side), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
                var bytes = new byte[data.Stride * side];
                Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
                for (int i = 3; i < bytes.Length; i += 4)
                    bytes[i] = (byte)(Math.Max(0, Math.Min(255, (bytes[i] - 128) * 17 / 10 + 136)) * c.A / 255);
                Marshal.Copy(bytes, 0, data.Scan0, bytes.Length);
                bmp.UnlockBits(data);
                GraphicsState state = g.Save();
                g.ResetTransform();
                // One to one in pixels: DrawImageUnscaled would resize by the DPI difference (the bitmap is at the screen's,
                // the island canvas at 120) and shift the symbol towards its top-left corner.
                g.DrawImage(bmp, new Rectangle((int)Math.Round(sx) - side / 2, (int)Math.Round(sy) - side / 2, side, side), 0, 0, side, side, GraphicsUnit.Pixel);
                g.Restore(state);
            }
        }

        public static void Cc(Graphics g, string name, float cx, float cy, float scale, Color c)
        {
            Run(g, cx, cy, 30 * scale, c, (o, x, y, k) => CcGlyphs.Draw(o, name, x, y, scale, k));
        }
        public static void CcAnimated(Graphics g, string name, float cx, float cy, float scale, Color c, double v)
        {
            Run(g, cx, cy, 30 * scale, c, (o, x, y, k) => CcGlyphs.DrawAnimated(o, name, x, y, scale, k, v));
        }
        public static void Stack(Graphics g, string name, float cx, float cy, float scale, Color c)
        {
            Run(g, cx, cy, 30 * scale, c, (o, x, y, k) => StackSymbols.Draw(o, name, x, y, scale, k));
        }
        public static void Hub(Graphics g, string name, float cx, float cy, float scale, Color c)
        {
            Run(g, cx, cy, 34 * scale, c, (o, x, y, k) => HubArt.Draw(o, name, x, y, scale, k));
        }
    }
}
