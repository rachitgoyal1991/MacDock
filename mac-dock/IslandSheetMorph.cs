// While a card morphs, its content is drawn once at full size into a layer; each refresh only scales that picture to
// fit the growing or shrinking shape and fades it, so nothing is cut off or pops in.

using System;
using System.Drawing;

namespace MacDock
{
    sealed partial class IslandForm
    {
        Surface StackShot(int w, int h)
        {
            if (surface == null) return null;
            float us = IslandCfg.Scale;
            var shot = IslandCfg.NewSurface((int)(w * us), (int)(h * us));
            shot.Copy(surface, new Point(-(int)Math.Round((CanvasW - w) / 2f * us), -(int)Math.Round(TopY * us)), new Rectangle(0, 0, shot.Width, shot.Height));
            return shot;
        }
    }

    sealed partial class IslandSheet
    {
        const double FadeIn = 0.26, FadeOut = 0.17;
        Surface morph;
        bool morphStale = true;
        double morphStart = -1;
        bool morphing;
        bool opened; // the first opening is over: later changes draw directly

        Surface stackShot; // the open stack as it was when the card was tapped
        public void KeepStack(Surface shot) { stackShot = shot; }

        Surface plate; // the bare black shape with its shadow, drawn once and stretched each refresh
        const float Margin = 14;

        // The morph itself runs on the display's own thread: each refresh only copies cached pictures, so nothing the
        // dock does on the UI thread can drop a frame. The glass comes back when it lands.
        bool StartRun()
        {
            if (desk || view.Free || surface == null || motion != null) return false;
            if (morph == null || morphStale) Redraw(); // draws the layer
            if (morph == null) return false;
            if (plate == null)
            {
                var r = new RectangleF(Margin, Margin, (float)targetW, (float)targetH);
                plate = Layer(r.Width + 2 * Margin, r.Height + 2 * Margin, g =>
                {
                    IslandGlass.Shadow(g, r, 32f, 1);
                    using (var path = Layered.RoundedRect(r, 32f)) { using (var sf = new SolidBrush(IslandGlass.SheetColor)) g.FillPath(sf, path); };
                });
            }
            timer.Stop();
            if (frames != null) frames.Sleep();
            if (still == null) still = IslandCfg.NewSurface(Width, Height);
            var all = new Rectangle(0, 0, Width, Height);
            still.Clear(all);
            surface.GlassBase = 0;
            LiveBlur.Set(this);
            var run = new MorphRun(this) { Dirty = all };
            surface.Copy(still, Point.Empty, all);
            run.Frame(surface, 0.007);
            surface.Present(Handle, Left, Top);
            motionWindow = Handle; motionAt = Location;
            latency = System.Runtime.GCSettings.LatencyMode;
            System.Runtime.GCSettings.LatencyMode = System.Runtime.GCLatencyMode.SustainedLowLatency;
            if (mover == null) mover = new VsyncDriver(this, MotionFrame) { OffThread = true };
            motionLast = watch.Elapsed.TotalSeconds;
            motion = run;
            mover.Wake();
            return true;
        }

        sealed class MorphRun : SheetMotion
        {
            readonly IslandSheet s;
            readonly bool close;
            int count, late;
            double last = -1, worst, paint;

            public MorphRun(IslandSheet sheet) { s = sheet; close = sheet.closing; }
            public override void Retarget() { }
            public override void AddHits() { }

            public override bool Frame(Surface target, double dt)
            {
                double began = s.watch.Elapsed.TotalSeconds;
                if (last >= 0) { worst = Math.Max(worst, began - last); if (began - last > 0.0125) late++; }
                last = began; count++;
                double tw = !close ? s.targetW : s.toStack ? s.backW : s.idleW, th = !close ? s.targetH : s.toStack ? s.backH : s.idleH;
                s.sw.Step(tw, 19, 1.0, dt);
                s.sh.Step(th, 19, 1.0, dt);
                double t = Math.Max(0, Math.Min(1, (began - s.morphStart) / (close ? FadeOut : FadeIn)));
                bool more = t < 1 || Math.Abs(s.sw.Value - tw) >= (close ? 3 : 0.6) || Math.Abs(s.sh.Value - th) >= (close ? 3 : 0.6)
                    || (close && s.toStack && began - s.morphStart < 0.2);
                if (!more && !close) { s.sw.Snap(tw); s.sh.Snap(th); }

                float us = s.us, w = (float)s.sw.Value, h = (float)s.sh.Value;
                var pill = new RectangleF((s.canvasW - w) / 2f, 4, w, h);
                if (h >= 100)
                {
                    var outer = Rectangle.Round(new RectangleF((pill.X - Margin) * us, (pill.Y - Margin) * us, (w + 2 * Margin) * us, (h + 2 * Margin) * us));
                    target.NineSlice(s.plate, outer, (int)((32 + Margin) * us), 255);
                }
                else // nearly the idle pill: its ends are round
                    using (Graphics g = Graphics.FromImage(target.Bitmap))
                    {
                        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                        g.ScaleTransform(us, us);
                        using (var path = Layered.RoundedRect(pill, Math.Min(h / 2f, 32f))) { using (var sf = new SolidBrush(IslandGlass.SheetColor)) g.FillPath(sf, path); };
                    }

                var all = new Rectangle(0, 0, target.Width, target.Height);
                double alpha = close ? (1 - t) * (1 - t) : t * t * (3 - 2 * t); // opens on a smooth S-curve: no abrupt start
                float k = (float)Math.Min(1, Math.Min(w / s.targetW, h / s.targetH));
                if (alpha > 0)
                    target.BlendScaled(s.morph, Rectangle.Round(new RectangleF(s.canvasW / 2f * (1 - k) * us, 4 * (1 - k) * us, s.morph.Width * k, s.morph.Height * k)), all, (byte)(255 * alpha));
                double back = close && s.toStack && s.stackShot != null ? Math.Min(1, (began - s.morphStart - 0.06) / 0.14) : 0;
                if (back > 0)
                {
                    float f = Math.Min(w / s.backW, h / s.backH);
                    target.BlendScaled(s.stackShot, Rectangle.Round(new RectangleF((s.canvasW - s.backW * f) / 2f * us, 4 * us, s.backW * f * us, s.backH * f * us)), all, (byte)(255 * back));
                }
                paint = Math.Max(paint, s.watch.Elapsed.TotalSeconds - began);
                return more;
            }

            public override void Finish()
            {
                Program.Log(string.Format("Sheet morph ({0}): {1} frames, {2} late, worst gap {3:0.0} ms, worst paint {4:0.0} ms", close ? "close" : "open", count, late, worst * 1000, paint * 1000));
                if (close) { s.timer.Interval = 1; s.timer.Start(); return; } // Step hands back to the island
                if (s.closing) return; // cut short by Back
                s.opened = true;
                if (s.morph != null) { s.morph.Dispose(); s.morph = null; }
                s.sw.Snap(s.targetW); s.sh.Snap(s.targetH);
            }
        }

        // True when the sheet's content was composited from the layer; false: paint it directly.
        bool PaintMorph(Graphics g, RectangleF pill)
        {
            morphing = false;
            if (desk || surface == null) return false;
            if (!closing)
            {
                if (opened) return false;
                // the fade starts with the first step, once the window is up (Step sets morphStart)
            }
            double t = morphStart < 0 ? 0 : (watch.Elapsed.TotalSeconds - morphStart) / (closing ? FadeOut : FadeIn);
            if (!closing && t >= 1 && Math.Abs(sw.Value - targetW) < 1 && Math.Abs(sh.Value - targetH) < 1) { opened = true; if (morph != null) { morph.Dispose(); morph = null; } return false; }
            t = Math.Max(0, Math.Min(1, t));
            double alpha = closing ? (1 - t) * (1 - t) : t * t * (3 - 2 * t); // opens on a smooth S-curve: no abrupt start

            var full = new RectangleF((float)Math.Round((canvasW - targetW) / 2), 4, (float)targetW, (float)targetH);
            if (morph == null) { morph = IslandCfg.NewSurface(Width, Height); morphStale = true; }
            if (morphStale)
            {
                morphStale = false;
                Surface main = surface;
                surface = morph; // views that blit cached pictures write into the layer too
                try
                {
                    using (Graphics m = morph.Begin())
                    {
                        Prepare(m);
                        m.SetClip(RectangleF.Inflate(full, -1, -1));
                        PaintContent(m, full, full, Math.Min(full.Height / 2f, 32f), 255, false);
                    }
                }
                finally { surface = main; }
            }
            // never larger than the shape, so no edge of the content is ever clipped
            float k = Math.Min(1f, Math.Min(pill.Width / full.Width, pill.Height / full.Height));
            var dest = new RectangleF(canvasW / 2f - full.Width * k / 2f, 4, full.Width * k, full.Height * k);
            var source = new RectangleF((canvasW / 2f) * (1 - k), 4 * (1 - k), Width / us * k, Height / us * k); // the whole layer, scaled about the top centre
            if (dest.Width >= 1 && alpha > 0) Blit(g, morph, source, (int)(255 * alpha));
            // going Back, the stack's picture comes in over the shrinking shape, so it never shows empty
            double back = closing && toStack && stackShot != null ? Math.Min(1, (watch.Elapsed.TotalSeconds - morphStart - 0.06) / 0.14) : 0;
            if (back > 0)
            {
                float s = Math.Min(pill.Width / backW, pill.Height / backH);
                Blit(g, stackShot, new RectangleF(canvasW / 2f - backW * s / 2f, 4, backW * s, backH * s), (int)(255 * back));
            }
            morphing = !closing;
            return true;
        }
    }
}
