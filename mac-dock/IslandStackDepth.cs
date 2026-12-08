// Smart Stack depth, as on iOS: a card leaving the front shrinks and fades back while the next one grows as it comes
// forward. Cards are resampled (bicubic) from their device-resolution layers; at rest they are copied 1:1.
// Setting (dock.txt): island-stack-depth. Off, or with Windows animation effects off: the flat slide.

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace MacDock
{
    sealed partial class Surface
    {
        [DllImport("gdi32.dll")] static extern bool GdiFlush();

        // This surface redrawn as "source" shrunk to "scale" about (cx, cy) and faded to "opacity": Catmull-Rom, which
        // keeps text edges crisp. Pixels outside the source count as transparent. Premultiplied in and out.
        // Only rows "top" to "bottom" are written: the ones that will be on screen.
        public unsafe void Resample(Surface source, float scale, float cx, float cy, int opacity, int top, int bottom)
        {
            Writable(true);
            top = Math.Max(0, top); bottom = Math.Min(Height, bottom);
            if (bottom <= top) return;
            GdiFlush();
            int w = Width, sw = source.Width, sh = source.Height;
            // Columns: the first of four taps and their weights; only [left, right) has all four inside the source.
            var col = new int[w];
            var wx = new int[w * 4];
            int left = w, right = 0;
            for (int x = 0; x < w; x++)
            {
                col[x] = Taps((x + 0.5f - cx) / scale + cx - 0.5f, wx, x * 4) - 1;
                if (col[x] >= 0 && col[x] + 3 < sw) { if (x < left) left = x; right = x + 1; }
            }
            IntPtr from = source.bits, to = bits;
            System.Threading.Tasks.Parallel.For(top, bottom, () => new int[sw * 4], (y, state, line) =>
            {
                int* wy = stackalloc int[4];
                int row = Taps((y + 0.5f - cy) / scale + cy - 0.5f, wy);
                uint* d = (uint*)to + (long)y * w;
                for (int x = 0; x < w; x++) d[x] = 0;
                if (row - 1 < 0 || row + 2 >= sh) return line; // the layer's transparent margin
                uint* s0 = (uint*)from + (long)(row - 1) * sw, s1 = s0 + sw, s2 = s1 + sw, s3 = s2 + sw;
                int f0 = wy[0], f1 = wy[1], f2 = wy[2], f3 = wy[3];
                fixed (int* l = line, xs = col, ws = wx)
                {
                    // down first: one filtered line of the source, four channels per column
                    int* o = l;
                    for (int x = 0; x < sw; x++, o += 4)
                    {
                        uint a0 = s0[x], a1 = s1[x], a2 = s2[x], a3 = s3[x];
                        o[0] = (int)(a0 & 255) * f0 + (int)(a1 & 255) * f1 + (int)(a2 & 255) * f2 + (int)(a3 & 255) * f3;
                        o[1] = (int)((a0 >> 8) & 255) * f0 + (int)((a1 >> 8) & 255) * f1 + (int)((a2 >> 8) & 255) * f2 + (int)((a3 >> 8) & 255) * f3;
                        o[2] = (int)((a0 >> 16) & 255) * f0 + (int)((a1 >> 16) & 255) * f1 + (int)((a2 >> 16) & 255) * f2 + (int)((a3 >> 16) & 255) * f3;
                        o[3] = (int)(a0 >> 24) * f0 + (int)(a1 >> 24) * f1 + (int)(a2 >> 24) * f2 + (int)(a3 >> 24) * f3;
                    }
                    for (int x = left; x < right; x++)
                    {
                        int* p = l + xs[x] * 4, q = ws + x * 4;
                        int q0 = q[0], q1 = q[1], q2 = q[2], q3 = q[3];
                        int a = (p[3] * q0 + p[7] * q1 + p[11] * q2 + p[15] * q3 + (1 << 21)) >> 22;
                        if (a <= 0) continue;
                        if (a > 255) a = 255;
                        int b = (p[0] * q0 + p[4] * q1 + p[8] * q2 + p[12] * q3 + (1 << 21)) >> 22;
                        int g = (p[1] * q0 + p[5] * q1 + p[9] * q2 + p[13] * q3 + (1 << 21)) >> 22;
                        int r = (p[2] * q0 + p[6] * q1 + p[10] * q2 + p[14] * q3 + (1 << 21)) >> 22;
                        b = b < 0 ? 0 : b > a ? a : b; g = g < 0 ? 0 : g > a ? a : g; r = r < 0 ? 0 : r > a ? a : r;
                        // faded by "opacity" (0..256)
                        d[x] = (uint)((a * opacity) >> 8) << 24 | (uint)((r * opacity) >> 8) << 16 | (uint)((g * opacity) >> 8) << 8 | (uint)((b * opacity) >> 8);
                    }
                }
                return line;
            }, line => { });
        }

        // The source index at or before "at" and the four weights around it (11-bit fixed point, summing to 2048).
        static unsafe int Taps(float at, int[] weights, int offset)
        {
            fixed (int* p = weights) return Taps(at, p + offset);
        }

        static unsafe int Taps(float at, int* weights)
        {
            int i = (int)Math.Floor(at);
            float t = at - i, t2 = t * t, t3 = t2 * t;
            int a = (int)Math.Round((-t3 + 2 * t2 - t) * 1024), c = (int)Math.Round((-3 * t3 + 4 * t2 + t) * 1024), e = (int)Math.Round((t3 - t2) * 1024);
            weights[0] = a; weights[1] = 2048 - a - c - e; weights[2] = c; weights[3] = e;
            return i;
        }
    }

    sealed partial class IslandForm
    {
        const float DepthShrink = 0.08f;    // a card one whole place back is this much smaller
        const float DepthSharp = 0.998f;    // nearer full size than this, the exact 1:1 pixels are used
        const double DepthDamping = 0.86;   // the iOS settle: barely past the card, then home
        static bool? depthForced;           // the bench compares both ways without touching the setting
        static bool StackDepth { get { return depthForced ?? (!Motion.Reduced && SetCfg.GetBool("island-stack-depth", true)); } }

        Surface depthScratch;

        static float DepthScale(float away) { return 1 - DepthShrink * Math.Min(1, away); }

        // The card layer at "scale" in a scratch surface of the layer's size, to be placed where the layer would go.
        // (px, py) is the layer's origin in device pixels; the card shrinks about the middle of its tile.
        // "y" is where it will be placed; rows outside the stack's window are not worked out.
        Surface DepthLayer(Surface layer, float scale, float us, int px, int py, int y, int opacity)
        {
            if (depthScratch == null || depthScratch.Width != layer.Width || depthScratch.Height != layer.Height)
            {
                if (depthScratch != null) depthScratch.Dispose();
                depthScratch = IslandCfg.NewSurface(layer.Width, layer.Height);
            }
            float cx = (stackPill.Left + stackPill.Width / 2f) * us - px, cy = (stackArea.Top + stackArea.Height / 2f) * us - py;
            int tall = (int)Math.Ceiling(stackArea.Height * us) + 2;
            depthScratch.Resample(layer, scale, cx, cy, opacity + (opacity >> 7), py - y, py - y + tall);
            return depthScratch;
        }

        // How far a shrunk card is drawn back towards the front one, so the gap between them stays as it is at rest.
        int DepthPull(int i, double pos, float scale, float us)
        {
            return Math.Sign(i - pos) * (int)Math.Round((1 - scale) * stackArea.Height * us / 2);
        }

        // The same picture for a full repaint that lands in the middle of a swipe.
        void DrawDepthCard(Graphics g, IIslandCard card, float scale, int i, double pos, float us, int opacity)
        {
            int px = (int)Math.Floor(stackArea.Left * us), py = (int)Math.Floor(stackArea.Top * us);
            int y = py + StackShift(i, pos, StackPitch, us) - DepthPull(i, pos, scale, us);
            Surface s = DepthLayer(Slide(card, us, px, py), scale, us, px, py, y, opacity);
            var state = g.Save();
            g.SetClip(RectangleF.Inflate(stackArea, -2, 0), CombineMode.Intersect);
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(s.Bitmap, new RectangleF(px / us, y / us, s.Width / us, s.Height / us), new RectangleF(0, 0, s.Width, s.Height), GraphicsUnit.Pixel);
            g.Restore(state);
        }
    }
}
