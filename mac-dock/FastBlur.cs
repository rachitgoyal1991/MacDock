// The two resampling steps of the CPU glass blur (GlassPanel.BlurBitmap), done in managed code instead of GDI+.
// GDI+ took ~100 ms to shrink a Control Center sized capture (two high-quality bilinear passes) and ~230 ms to enlarge
// it again (high-quality bicubic), holding the process-wide GDI+ lock the whole time. Here: an area average down
// (~5 ms) and a separable cubic B-spline up (~30 ms), split across cores. The B-spline matches the old look most
// closely (mean difference under 2 of 255) and has no overshoot, so the old dark rim along the edges is gone.
// ShrinkFrame does the same area average for the minimized-window thumbnails (MinimizedDock).

using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace MacDock
{
    static class FastBlur
    {
        // Area average of "src" into a new sw x sh bitmap (premultiplied ARGB).
        public static Bitmap Shrink(Bitmap src, int sw, int sh)
        {
            var small = new Bitmap(sw, sh, PixelFormat.Format32bppPArgb);
            BitmapData s = src.LockBits(new Rectangle(0, 0, src.Width, src.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
            BitmapData d = small.LockBits(new Rectangle(0, 0, sw, sh), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            try { Average(s.Scan0, s.Stride, src.Width, src.Height, d.Scan0, d.Stride, sw, sh, false); }
            finally { src.UnlockBits(s); small.UnlockBits(d); }
            return small;
        }

        static unsafe void Average(IntPtr s0, int ss, int W, int H, IntPtr d0, int ds, int sw, int sh, bool opaque)
        {
            Parallel.For(0, sh, y =>
            {
                int y0 = (int)((long)y * H / sh), y1 = Math.Max(y0 + 1, (int)((long)(y + 1) * H / sh));
                byte* o = (byte*)d0 + (long)y * ds;
                for (int x = 0; x < sw; x++, o += 4)
                {
                    int x0 = (int)((long)x * W / sw), x1 = Math.Max(x0 + 1, (int)((long)(x + 1) * W / sw));
                    long b = 0, g = 0, r = 0, a = 0;
                    for (int yy = y0; yy < y1; yy++)
                    {
                        byte* p = (byte*)s0 + (long)yy * ss + x0 * 4L;
                        for (int xx = x0; xx < x1; xx++, p += 4) { b += p[0]; g += p[1]; r += p[2]; a += p[3]; }
                    }
                    long n = (long)(x1 - x0) * (y1 - y0), half = n / 2;
                    o[0] = (byte)((b + half) / n); o[1] = (byte)((g + half) / n); o[2] = (byte)((r + half) / n); o[3] = opaque ? (byte)255 : (byte)((a + half) / n);
                }
            });
        }

        // A top-down 32-bit GDI frame (W x H, alpha undefined) area-averaged into an opaque sw x sh bitmap, on the calling
        // thread: it runs in the background, where using fewer cores beats a shorter wait. When an output pixel covers 8 or
        // more source pixels each way, every second row and column is read: a quarter of the reads, the same look at
        // thumbnail size. ~14 ms of CPU for a 2900 x 1650 window, against ~165 ms for a HALFTONE StretchBlt.
        public static unsafe Bitmap ShrinkFrame(IntPtr bits, int W, int H, int sw, int sh)
        {
            var small = new Bitmap(sw, sh, PixelFormat.Format32bppPArgb);
            BitmapData d = small.LockBits(new Rectangle(0, 0, sw, sh), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            try
            {
                int step = W >= sw * 8 && H >= sh * 8 ? 2 : 1;
                for (int y = 0; y < sh; y++)
                {
                    int y0 = (int)((long)y * H / sh), y1 = Math.Max(y0 + 1, (int)((long)(y + 1) * H / sh));
                    byte* o = (byte*)d.Scan0 + (long)y * d.Stride;
                    for (int x = 0; x < sw; x++, o += 4)
                    {
                        int x0 = (int)((long)x * W / sw), x1 = Math.Max(x0 + 1, (int)((long)(x + 1) * W / sw));
                        long b = 0, g = 0, r = 0, n = 0;
                        for (int yy = y0; yy < y1; yy += step)
                        {
                            byte* p = (byte*)bits + ((long)yy * W + x0) * 4;
                            for (int xx = x0; xx < x1; xx += step, p += 4 * step) { b += p[0]; g += p[1]; r += p[2]; n++; }
                        }
                        long half = n / 2;
                        o[0] = (byte)((b + half) / n); o[1] = (byte)((g + half) / n); o[2] = (byte)((r + half) / n); o[3] = 255;
                    }
                }
            }
            finally { small.UnlockBits(d); }
            return small;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct BitmapInfoHeader { public int Size, Width, Height; public short Planes, BitCount; public int Compression, SizeImage, XPels, YPels, ClrUsed, ClrImportant; }
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hwnd);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapInfoHeader bmi, uint usage, out IntPtr bits, IntPtr section, uint offset);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll", SetLastError = true)] static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, uint rop);

        // Reads the screen area "cap" with plain GDI (no GDI+ lock, so a worker thread doesn't hold up the UI thread's
        // drawing) and returns it shrunk to sw x sh. The screen has no alpha: the result is opaque. Throws when the screen
        // can't be read (GDI handles exhausted, secure desktop), as Graphics.CopyFromScreen did, so callers fall back to no
        // backdrop instead of showing an all-black one.
        public static unsafe Bitmap ShrinkScreen(Rectangle cap, int sw, int sh)
        {
            var bmi = new BitmapInfoHeader { Size = Marshal.SizeOf(typeof(BitmapInfoHeader)), Width = cap.Width, Height = -cap.Height, Planes = 1, BitCount = 32 };
            IntPtr screen = GetDC(IntPtr.Zero), mem = CreateCompatibleDC(screen), bits, dib = CreateDIBSection(screen, ref bmi, 0, out bits, IntPtr.Zero, 0);
            if (dib == IntPtr.Zero || mem == IntPtr.Zero)
            {
                if (dib != IntPtr.Zero) DeleteObject(dib);
                if (mem != IntPtr.Zero) DeleteDC(mem);
                ReleaseDC(IntPtr.Zero, screen);
                throw new OutOfMemoryException("screen capture");
            }
            IntPtr old = SelectObject(mem, dib);
            try
            {
                if (!BitBlt(mem, 0, 0, cap.Width, cap.Height, screen, cap.Left, cap.Top, 0x00CC0020)) // SRCCOPY, as Graphics.CopyFromScreen
                    throw new System.ComponentModel.Win32Exception();
                var small = new Bitmap(sw, sh, PixelFormat.Format32bppPArgb);
                BitmapData d = small.LockBits(new Rectangle(0, 0, sw, sh), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
                try { Average(bits, cap.Width * 4, cap.Width, cap.Height, d.Scan0, d.Stride, sw, sh, true); }
                finally { small.UnlockBits(d); }
                return small;
            }
            finally { SelectObject(mem, old); DeleteObject(dib); DeleteDC(mem); ReleaseDC(IntPtr.Zero, screen); }
        }

        // Cubic B-spline taps for each of "dst" output pixels over "src" input pixels, pixel centres aligned.
        static void Taps(int dst, int src, out int[] idx, out float[] w)
        {
            idx = new int[dst * 4]; w = new float[dst * 4];
            double k = (double)src / dst;
            for (int i = 0; i < dst; i++)
            {
                double c = (i + 0.5) * k - 0.5;
                int b = (int)Math.Floor(c);
                double f = c - b; float sum = 0;
                for (int t = 0; t < 4; t++)
                {
                    double x = Math.Abs(f - (t - 1));
                    double v = x < 1 ? (3 * x * x * x - 6 * x * x + 4) / 6 : x < 2 ? (2 - x) * (2 - x) * (2 - x) / 6 : 0;
                    idx[i * 4 + t] = Math.Max(0, Math.Min(src - 1, b + t - 1));
                    w[i * 4 + t] = (float)v; sum += (float)v;
                }
                for (int t = 0; t < 4; t++) w[i * 4 + t] /= sum;
            }
        }

        // Enlarges "small" to W x H; only "region" is filled (the rest stays transparent), all of it when null.
        // With "crop" the result is region-sized (what GlassPanel used to cut out of the full-size result afterwards).
        public static unsafe Bitmap Grow(Bitmap small, int W, int H, Rectangle? region, bool crop = false)
        {
            int sw = small.Width, sh = small.Height;
            Rectangle rg = region.HasValue ? Rectangle.Intersect(region.Value, new Rectangle(0, 0, W, H)) : new Rectangle(0, 0, W, H);
            crop = crop && region.HasValue && region.Value.Width > 0 && region.Value.Height > 0;
            var cur = crop ? new Bitmap(region.Value.Width, region.Value.Height, PixelFormat.Format32bppPArgb) : new Bitmap(W, H, PixelFormat.Format32bppPArgb);
            if (rg.Width <= 0 || rg.Height <= 0) return cur;
            int ox = crop ? region.Value.Left : 0, oy = crop ? region.Value.Top : 0; // output offset; parts of the region off the source stay transparent
            int[] xi, yi; float[] xw, yw;
            Taps(W, sw, out xi, out xw); Taps(H, sh, out yi, out yw);
            int rw = rg.Width, x0 = rg.Left;

            // Pass 1: every small row, widened to the region's columns.
            float[] rows = new float[sh * rw * 4];
            BitmapData s = small.LockBits(new Rectangle(0, 0, sw, sh), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
            try
            {
                IntPtr s0 = s.Scan0; int ss = s.Stride;
                Parallel.For(0, sh, y =>
                {
                    byte* row = (byte*)s0 + (long)y * ss;
                    int o = y * rw * 4;
                    for (int i = 0; i < rw; i++, o += 4)
                    {
                        int x = x0 + i;
                        float b = 0, g = 0, r = 0, a = 0;
                        for (int t = 0; t < 4; t++)
                        {
                            byte* p = row + xi[x * 4 + t] * 4; float q = xw[x * 4 + t];
                            b += p[0] * q; g += p[1] * q; r += p[2] * q; a += p[3] * q;
                        }
                        rows[o] = b; rows[o + 1] = g; rows[o + 2] = r; rows[o + 3] = a;
                    }
                });
            }
            finally { small.UnlockBits(s); }

            // Pass 2: each output row from four widened rows.
            BitmapData d = cur.LockBits(new Rectangle(0, 0, cur.Width, cur.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            try
            {
                IntPtr d0 = d.Scan0; int ds = d.Stride, n4 = rw * 4;
                Parallel.For(rg.Top, rg.Bottom, y =>
                {
                    int r0 = yi[y * 4] * n4, r1 = yi[y * 4 + 1] * n4, r2 = yi[y * 4 + 2] * n4, r3 = yi[y * 4 + 3] * n4;
                    float w0 = yw[y * 4], w1 = yw[y * 4 + 1], w2 = yw[y * 4 + 2], w3 = yw[y * 4 + 3];
                    byte* o = (byte*)d0 + (long)(y - oy) * ds + (x0 - ox) * 4L;
                    for (int i = 0; i < n4; i += 4, o += 4)
                    {
                        int A = (int)(rows[r0 + i + 3] * w0 + rows[r1 + i + 3] * w1 + rows[r2 + i + 3] * w2 + rows[r3 + i + 3] * w3 + 0.5f);
                        A = A < 0 ? 0 : A > 255 ? 255 : A;
                        o[3] = (byte)A;
                        for (int c = 0; c < 3; c++)
                        {
                            int v = (int)(rows[r0 + i + c] * w0 + rows[r1 + i + c] * w1 + rows[r2 + i + c] * w2 + rows[r3 + i + c] * w3 + 0.5f);
                            o[c] = (byte)(v < 0 ? 0 : v > A ? A : v); // premultiplied: a colour never exceeds its alpha
                        }
                    }
                });
            }
            finally { cur.UnlockBits(d); }
            return cur;
        }
    }
}
