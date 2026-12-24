// Liquid Glass for the Control Center tiles and the dock (DockGlass), computed pixel by pixel from the lightly blurred picture behind the panel.
//
// Each tile is a slab of glass with a rounded (squircle profile) bezel. Seen from straight above, light entering the bezel
// bends by Snell's law, so near the rim the glass shows what lies further inside the tile, squeezed together; the flat middle
// shows what is straight behind it. On top: a little saturation, a smoky or bright tone that keeps the text readable on any
// background, and a rim lit from the upper left, with its echo at the lower right, in the colour of what is behind it.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Threading.Tasks;

namespace MacDock
{
    static class LiquidGlass
    {
        const double Index = 1.5; // refractive index of glass

        // How far the picture is shifted inwards by depth into the bezel (0 = rim, 1 = where the flat part starts); 1 at most.
        internal static readonly float[] Bend = MakeBend();
        static float[] MakeBend()
        {
            const int n = 128;
            var b = new float[n + 1];
            double most = 0;
            for (int i = 0; i <= n; i++)
            {
                double t = Math.Max(0.002, (double)i / n), u = 1 - t, u4 = u * u * u * u;
                double height = Math.Pow(1 - u4, 0.25), slope = u * u * u * Math.Pow(1 - u4, -0.75);
                double hit = Math.Atan(slope), inside = Math.Asin(Math.Sin(hit) / Index);
                double shift = Math.Tan(hit - inside) * (height + 0.6);
                b[i] = (float)shift; most = Math.Max(most, shift);
            }
            for (int i = 0; i <= n; i++) b[i] = (float)(b[i] / most);
            b[n] = 0;
            return b;
        }

        // UI thread only: finished tiles, for one backdrop at a time (a hover or a toggle redraws every tile).
        static Bitmap madeFor;
        static readonly Dictionary<string, Bitmap> made = new Dictionary<string, Bitmap>();
        static readonly Dictionary<Rectangle, float> lumas = new Dictionary<Rectangle, float>();

        public static void Forget(Bitmap backdrop)
        {
            if (madeFor == backdrop) Use(null);
        }

        static void Use(Bitmap backdrop)
        {
            if (madeFor == backdrop) return;
            Clear();
            madeFor = backdrop;
        }

        static void Clear()
        {
            foreach (Bitmap b in made.Values) b.Dispose();
            made.Clear(); lumas.Clear();
        }

        // Average brightness (0-255) of the picture behind "at" (in the backdrop's pixels).
        public static float Luma(Bitmap backdrop, Rectangle at)
        {
            Use(backdrop);
            float l;
            if (lumas.TryGetValue(at, out l)) return l;
            l = Average(backdrop, at);
            if (lumas.Count > 400) lumas.Clear();
            lumas[at] = l;
            return l;
        }

        // The same, not remembered: the dock has a picture of its own and must not push out the panel's tiles.
        internal static unsafe float Average(Bitmap backdrop, Rectangle at)
        {
            int W = backdrop.Width, H = backdrop.Height;
            BitmapData d = backdrop.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
            try
            {
                double sum = 0;
                for (int j = 0; j < 8; j++)
                    for (int i = 0; i < 12; i++)
                    {
                        int x = Math.Max(0, Math.Min(W - 1, at.Left + (int)((i + .5) * at.Width / 12))), y = Math.Max(0, Math.Min(H - 1, at.Top + (int)((j + .5) * at.Height / 8)));
                        byte* p = (byte*)d.Scan0 + (long)y * d.Stride + x * 4L;
                        sum += p[2] * .2126 + p[1] * .7152 + p[0] * .0722;
                    }
                return (float)(sum / 96);
            }
            finally { backdrop.UnlockBits(d); }
        }

        // "keep": false for a shape that changes every frame (a growing card). "calmer" darkens the smoky tone for more text.
        // Draws the tile "rc"; "origin" is where the backdrop's top left corner sits in the same coordinates.
        public static void Draw(Graphics g, Rectangle rc, float radius, float scale, bool light, bool hot, Bitmap backdrop, Point origin, bool keep = true, float calmer = 0)
        {
            if (rc.Width < 4 || rc.Height < 4) return;
            Use(backdrop);
            var at = new Rectangle(rc.X - origin.X, rc.Y - origin.Y, rc.Width, rc.Height);
            float ceiling = (Theme.Light ? 160 : 122) - calmer;
            if (!keep)
            {
                using (Bitmap once = Render(backdrop, at, radius, scale, light, hot, ceiling, Styles.ClearWidgets, Luma(backdrop, at))) Put(g, once, rc);
                return;
            }
            string key = rc.X + "," + rc.Y + "," + rc.Width + "," + rc.Height + "," + radius + (light ? "l" : "d") + ceiling + (hot ? "h" : "") + (Styles.ClearWidgets ? "c" : "") + origin.X + "," + origin.Y;
            Bitmap tile;
            if (!made.TryGetValue(key, out tile))
            {
                if (made.Count >= 96) Clear(); // tiles gliding to new places: every frame has new ones
                made[key] = tile = Render(backdrop, at, radius, scale, light, hot, ceiling, Styles.ClearWidgets, Luma(backdrop, at));
            }
            Put(g, tile, rc);
        }

        static void Put(Graphics g, Bitmap tile, Rectangle rc)
        {
            GraphicsState st = g.Save();
            g.InterpolationMode = InterpolationMode.NearestNeighbor; g.PixelOffsetMode = PixelOffsetMode.Half; // 1:1 copy
            g.DrawImage(tile, rc, 0, 0, tile.Width, tile.Height, GraphicsUnit.Pixel);
            g.Restore(st);
        }

        // "light": dark text sits on it, so the glass stays bright; otherwise it is kept below the brightness "ceiling".
        // Only the columns "from" to "until" are computed (all of them by default).
        internal static unsafe Bitmap Render(Bitmap backdrop, Rectangle at, float radius, float scale, bool light, bool hot, float ceiling, bool clear, float mean, float bezel = 0, int from = 0, int until = 0)
        {
            int w = at.Width, h = at.Height, W = backdrop.Width, H = backdrop.Height;
            float r = Math.Min(radius, Math.Min(w, h) / 2f), hw = w / 2f, hh = h / 2f;
            if (until <= 0) until = w;
            if (bezel <= 0) bezel = Math.Max(4f, Math.Min(24f * scale, Math.Min(w, h) * 0.38f));
            float reach = Math.Min(bezel * 2f, Math.Min(w, h) * 0.6f);
            float rimWide = Math.Max(1f, 1.05f * scale);
            var bmp = new Bitmap(until - from, h, PixelFormat.Format32bppPArgb);
            BitmapData dd = bmp.LockBits(new Rectangle(0, 0, until - from, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            BitmapData bd = backdrop.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
            try
            {
                IntPtr d0 = dd.Scan0, b0 = bd.Scan0; int ds = dd.Stride, bs = bd.Stride;
                float smoke = clear ? 0f : 0.03f, bright = clear ? 0.02f : 0.05f;
                if (clear) ceiling += 20;
                if (mean > ceiling) smoke = Math.Max(smoke, (mean - ceiling) / (mean - 34)); // one tone for the whole tile keeps the shapes behind it
                float most = ceiling + 15;
                Parallel.For(0, h, y =>
                {
                    byte* o = (byte*)d0 + (long)y * ds;
                    float py = y + .5f - hh;
                    for (int x = from; x < until; x++, o += 4)
                    {
                        float px = x + .5f - hw;
                        float qx = Math.Abs(px) - (hw - r), qy = Math.Abs(py) - (hh - r), nx, ny, depth;
                        if (qx > 0 && qy > 0) { float len = (float)Math.Sqrt(qx * qx + qy * qy); depth = r - len; nx = qx / len; ny = qy / len; }
                        else if (qx > qy) { depth = r - qx; nx = 1; ny = 0; }
                        else { depth = r - qy; nx = 0; ny = 1; }
                        float cover = depth + .5f;
                        if (cover <= 0) { *(uint*)o = 0; continue; }
                        if (cover > 1) cover = 1;
                        if (px < 0) nx = -nx;
                        if (py < 0) ny = -ny;

                        // what is seen through the glass here
                        float sx = at.X + x, sy = at.Y + y, t = depth / bezel;
                        if (t < 1)
                        {
                            float shift = Bend[(int)(Math.Max(0, t) * 128)] * reach;
                            sx -= nx * shift; sy -= ny * shift;
                        }
                        sx = sx < 0 ? 0 : sx > W - 1.001f ? W - 1.001f : sx; sy = sy < 0 ? 0 : sy > H - 1.001f ? H - 1.001f : sy;
                        int ix = (int)sx, iy = (int)sy; float fx = sx - ix, fy = sy - iy;
                        byte* a = (byte*)b0 + (long)iy * bs + ix * 4L; byte* c = iy + 1 < H ? a + bs : a; int e = ix + 1 < W ? 4 : 0;
                        float k0 = (1 - fx) * (1 - fy), k1 = fx * (1 - fy), k2 = (1 - fx) * fy, k3 = fx * fy;
                        float B = a[0] * k0 + a[e] * k1 + c[0] * k2 + c[e] * k3;
                        float G = a[1] * k0 + a[e + 1] * k1 + c[1] * k2 + c[e + 1] * k3;
                        float R = a[2] * k0 + a[e + 2] * k1 + c[2] * k2 + c[e + 2] * k3;

                        // richer colour, then the tone the text needs
                        float l = R * .2126f + G * .7152f + B * .0722f;
                        R = l + (R - l) * 1.1f; G = l + (G - l) * 1.1f; B = l + (B - l) * 1.1f;
                        if (light)
                        {
                            float m = bright, to = 250;
                            if (l < 182) m = Math.Max(m, (182 - l) / (250 - l));
                            R += (to - R) * m; G += (to - G) * m; B += (to - B) * m;
                            float now = l + (to - l) * m;
                            float cap = 238 - (t < 1 ? 24 * (1 - t) * (1 - t) : 0) - 8f * y / h; // still a curved slab on a white page
                            if (now > cap) { float f = cap / now; R *= f; G *= f; B *= f * 1.008f; }
                        }
                        else
                        {
                            float m = smoke;
                            if (l > most) m = Math.Max(m, (l - most) / (l - 34)); // no spot too bright for white text
                            R += (32 - R) * m; G += (34 - G) * m; B += (42 - B) * m;
                        }

                        // the lit rim: a hairline all the way round, strongest facing the light and at the opposite corner
                        float facing = Math.Abs(nx * .5f + ny * .866f); facing *= facing;
                        float glow = t < 1 ? (1 - t) * (1 - t) * (.05f + .13f * facing) : 0;
                        float edge = depth < rimWide + .5f ? Math.Min(1, rimWide + .5f - depth) : 0;
                        float lit = glow + edge * (light ? .45f + .35f * facing : .2f + .34f * facing);
                        if (hot) lit += .07f;
                        if (lit > 0)
                        {
                            if (lit > 1) lit = 1;
                            // three parts white, one part the colour behind it, brightened
                            float top = Math.Max(1, Math.Max(R, Math.Max(G, B))), up = 255 / top;
                            R += (191 + R * up * .25f - R) * lit; G += (191 + G * up * .25f - G) * lit; B += (191 + B * up * .25f - B) * lit;
                        }
                        o[0] = (byte)(Clamp(B) * cover + .5f); o[1] = (byte)(Clamp(G) * cover + .5f); o[2] = (byte)(Clamp(R) * cover + .5f); o[3] = (byte)(255 * cover + .5f);
                    }
                });
            }
            finally { bmp.UnlockBits(dd); backdrop.UnlockBits(bd); }
            return bmp;
        }

        static float Clamp(float v) { return v < 0 ? 0 : v > 255 ? 255 : v; }
    }
}
