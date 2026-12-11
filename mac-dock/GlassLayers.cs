// Control Center's under-layers, made once per layout instead of on every render.
// Per tile, GDI+ spent ~3.7 ms on the soft shadow (six anti-aliased rings) and ~2.5 ms on the backdrop (a clipped blit plus an
// anti-aliased texture ring) - ~125 ms for 20 tiles, on every open and every redraw. Neither depends on anything but where the
// tiles are: here the shadows of all tiles are drawn once into one bitmap, and the glass outline of all tiles (how much of each
// pixel the backdrop covers, edges anti-aliased exactly as FillBackdrop draws them) into a coverage mask. A render then starts
// with one managed pass, split across cores: shadow layer, backdrop through the mask on top (~5 ms).
// All shadows now sit under all tiles; a shadow only ever reaches outside its own tile and the backdrop is opaque, so where a
// neighbour's faint ring met a tile's edge it is covered as before.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MacDock
{
    sealed partial class GlassPanel
    {
        static class GlassLayers
        {
            // UI thread only.
            static int W, H;
            static List<KeyValuePair<Rectangle, float>> shapes;
            static Bitmap shadow; // premultiplied ARGB, W x H: every tile's shadow
            static byte[] cover;  // W x H: how much of each pixel the backdrop covers (0-255)

            static Timer soon; static int pendW, pendH; static List<KeyValuePair<Rectangle, float>> pend;

            static bool stale; // the tiles moved since the layers were made: renders skip them until Build replaces them

            public static bool Fits(int w, int h) { return !stale && shadow != null && W == w && H == h; }

            public static void Stale() { stale = true; }

            // The layers were made for exactly these tile shapes, in this order.
            public static bool Same(List<KeyValuePair<Rectangle, float>> s)
            {
                if (shapes == null || shapes.Count != s.Count) return false;
                for (int i = 0; i < s.Count; i++)
                    if (shapes[i].Key != s[i].Key || shapes[i].Value != s[i].Value) return false;
                return true;
            }

            // Made at a calm moment (~125 ms on the UI thread), not while the panel is opening.
            public static void BuildSoon(int w, int h, List<KeyValuePair<Rectangle, float>> s)
            {
                pendW = w; pendH = h; pend = new List<KeyValuePair<Rectangle, float>>(s);
                if (soon == null)
                {
                    soon = new Timer { Interval = Warmup.RetryMs };
                    soon.Tick += (o, e) =>
                    {
                        if (!Warmup.Calm) return;
                        soon.Stop();
                        try { Build(); } catch (Exception ex) { Program.Log(ex); }
                        finally { Warmup.Done(); }
                    };
                }
                if (!soon.Enabled) soon.Start(); // a render on every frame (a glide, a drag) must not keep pushing the build back
            }

#if SELFTEST
            public static void BuildNow(int w, int h, List<KeyValuePair<Rectangle, float>> s) { pendW = w; pendH = h; pend = new List<KeyValuePair<Rectangle, float>>(s); Build(); }
#endif

            static void Build()
            {
                if (pend == null || pendW <= 0 || pendH <= 0) return;
                int w = pendW, h = pendH; var s = pend; pend = null;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var sh = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
                var cov = new byte[w * h];
                try
                {
                    // The same Graphics settings as the panel's render (GlassPanel.DrawRows).
                    using (Graphics g = Graphics.FromImage(sh))
                    {
                        g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        foreach (var kv in s) CcShadow.Paint(g, kv.Key, kv.Value);
                    }
                    using (var white = new Bitmap(w, h, PixelFormat.Format32bppPArgb))
                    using (var mask = new Bitmap(w, h, PixelFormat.Format32bppPArgb))
                    {
                        using (Graphics g = Graphics.FromImage(white)) g.Clear(Color.White);
                        CcShadow.Hold();
                        try
                        {
                            using (Graphics g = Graphics.FromImage(mask))
                            {
                                g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                                foreach (var kv in s)
                                {
                                    Rectangle rc = kv.Key;
                                    var rf = new RectangleF(rc.Left + 0.5f, rc.Top + 0.5f, rc.Width - 1, rc.Height - 1); // as DrawGlass
                                    using (GraphicsPath path = Layered.RoundedRect(rf, kv.Value))
                                        FillBackdrop(g, rc, rf, kv.Value, path, white, Point.Empty);
                                }
                            }
                        }
                        finally { CcShadow.Restore(); }
                        BitmapData d = mask.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
                        try { unsafe { for (int y = 0; y < h; y++) { byte* p = (byte*)d.Scan0 + (long)y * d.Stride + 3; for (int x = 0; x < w; x++, p += 4) cov[y * w + x] = *p; } } }
                        finally { mask.UnlockBits(d); }
                    }
                }
                catch { sh.Dispose(); throw; }
                if (shadow != null) shadow.Dispose();
                shadow = sh; cover = cov; W = w; H = h; shapes = s; stale = false;
                Program.Log("CC glass layers made in " + sw.ElapsedMilliseconds + " ms for " + s.Count + " tiles");
            }

            // Fills "content" (W x H, its old pixels are replaced) with the shadows and, through the glass outline, "backdrop"
            // placed at "origin". Beyond the backdrop there is only the shadow, as with the GDI+ path: its clamped texture
            // brush gives transparent pixels outside the image (a panel taller than the screen area it was captured from).
            public static unsafe void ComposeUnder(Bitmap content, Bitmap backdrop, Point origin)
            {
                int w = W, h = H, bw = backdrop.Width, bh = backdrop.Height;
                byte[] cov = cover;
                BitmapData dd = content.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
                BitmapData sd = shadow.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
                BitmapData bd = backdrop.LockBits(new Rectangle(0, 0, bw, bh), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
                try
                {
                    IntPtr d0 = dd.Scan0, s0 = sd.Scan0, b0 = bd.Scan0; int ds = dd.Stride, ss = sd.Stride, bs = bd.Stride;
                    Parallel.For(0, h, y =>
                    {
                        uint* d = (uint*)((byte*)d0 + (long)y * ds), s = (uint*)((byte*)s0 + (long)y * ss);
                        int by = y - origin.Y;
                        bool inside = by >= 0 && by < bh;
                        uint* b = (uint*)((byte*)b0 + (long)(inside ? by : 0) * bs);
                        int row = y * w;
                        for (int x = 0; x < w; x++)
                        {
                            int a = cov[row + x], bx = x - origin.X;
                            uint sp = s[x];
                            if (a == 0 || !inside || bx < 0 || bx >= bw) { d[x] = sp; continue; }
                            uint bp = b[bx];
                            // premultiplied: backdrop scaled by its coverage, over the shadow
                            uint bb = ((bp & 0xFF) * (uint)a + 127) / 255, bg = (((bp >> 8) & 0xFF) * (uint)a + 127) / 255,
                                 br = (((bp >> 16) & 0xFF) * (uint)a + 127) / 255, ba = ((bp >> 24) * (uint)a + 127) / 255;
                            uint k = 255 - ba;
                            uint ob = bb + ((sp & 0xFF) * k + 127) / 255, og = bg + (((sp >> 8) & 0xFF) * k + 127) / 255,
                                 or = br + (((sp >> 16) & 0xFF) * k + 127) / 255, oa = ba + ((sp >> 24) * k + 127) / 255;
                            d[x] = (Math.Min(oa, 255u) << 24) | (Math.Min(or, 255u) << 16) | (Math.Min(og, 255u) << 8) | Math.Min(ob, 255u);
                        }
                    });
                }
                finally { content.UnlockBits(dd); shadow.UnlockBits(sd); backdrop.UnlockBits(bd); }
            }
        }
    #if SELFTEST
        // Test hook "@cclayers": renders the open Control Center twice from the same backdrop, as before (GDI+ draws every
        // layer) and with GlassLayers, saves both as scratch\cclayers-old.png / -new.png and logs how far they differ.
        internal static void LayersSelfTest()
        {
            GlassPanel p = null;
            foreach (Form f in Application.OpenForms) { var gp = f as GlassPanel; if (gp != null && gp.glass && !gp.closing && gp.backdrop != null) p = gp; }
            if (p == null) { Program.Log("CCLAYERS no open Control Center with a backdrop"); return; }
            p.LayersCompare();
        }

        void LayersCompare()
        {
            Bitmap keep = content;
            try
            {
                var t = System.Diagnostics.Stopwatch.StartNew();
                content = new Bitmap(Width, Height, PixelFormat.Format32bppPArgb);
                layered = false; DrawRows(); rendering = false;
                Bitmap a = content; double oldMs = t.Elapsed.TotalMilliseconds;
                GlassLayers.BuildNow(a.Width, a.Height, baseShapes);
                t.Restart();
                content = new Bitmap(Width, Height, PixelFormat.Format32bppPArgb);
                layered = true; GlassLayers.ComposeUnder(content, backdrop, BackdropOrigin); DrawRows(); layered = false; rendering = false;
                Bitmap b = content; double newMs = t.Elapsed.TotalMilliseconds;
                long n = 0, over2 = 0, over8 = 0; int max = 0; long px = (long)a.Width * a.Height;
                BitmapData da = a.LockBits(new Rectangle(0, 0, a.Width, a.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
                BitmapData db = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
                unsafe
                {
                    for (int y = 0; y < a.Height; y++)
                    {
                        byte* pa = (byte*)da.Scan0 + (long)y * da.Stride, pb = (byte*)db.Scan0 + (long)y * db.Stride;
                        for (int x = 0; x < a.Width; x++, pa += 4, pb += 4)
                        {
                            int d = 0; for (int c = 0; c < 4; c++) d = Math.Max(d, Math.Abs(pa[c] - pb[c]));
                            if (d > 0) n++; if (d > 2) over2++; if (d > 8) over8++; if (d > max) max = d;
                        }
                    }
                }
                a.UnlockBits(da); b.UnlockBits(db);
                string dir = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "scratch");
                System.IO.Directory.CreateDirectory(dir);
                a.Save(System.IO.Path.Combine(dir, "cclayers-old.png")); b.Save(System.IO.Path.Combine(dir, "cclayers-new.png"));
                Program.Log("CCLAYERS old render " + oldMs.ToString("0") + " ms, layered render " + newMs.ToString("0") + " ms; pixels differing " + n + " of " + px + ", by >2: " + over2 + ", by >8: " + over8 + ", max " + max);
                a.Dispose(); b.Dispose();
            }
            finally { content = keep; layered = false; rendering = false; }
        }
#endif
    }
}
