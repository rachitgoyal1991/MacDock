// Battery levels as in the iOS Batteries widget: a thick ring (grey track, rounded ends), the device in the middle, a
// bolt cut into the top of the ring while charging, the percentage underneath. Green; yellow in battery saver; red at
// 20% and below. This PC is drawn as a MacBook. Each state is drawn once and kept.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace MacDock
{
    sealed partial class IslandForm
    {
        static readonly Color RingGreen = Color.FromArgb(102, 211, 110);
        readonly Dictionary<string, Bitmap> batteryRings = new Dictionary<string, Bitmap>();

        static string DeviceKind(string name)
        {
            string n = (name ?? "").ToLowerInvariant();
            if (n.Contains("airpod") || n.Contains("bud") || n.Contains("head") || n.Contains("wh-") || n.Contains("speaker")) return "headphones";
            if (n.Contains("mouse") || n.Contains("mx ")) return "mouse";
            if (n.Contains("keyboard") || n.Contains("keys")) return "keyboard";
            if (n.Contains("phone") || n.Contains("galaxy") || n.Contains("pixel")) return "phone";
            return "headphones";
        }

        // A ring "d" across at (left, top); the bolt reaches a little above it.
        void DrawBatteryRing(Graphics g, float left, float top, float d, int pct, bool charging, bool saver, string device, int alpha)
        {
            float us = IslandCfg.Scale;
            string key = d + "|" + pct + "|" + charging + "|" + saver + "|" + device + "|" + us;
            Bitmap b;
            if (!batteryRings.TryGetValue(key, out b))
            {
                if (batteryRings.Count > 24) { foreach (Bitmap old in batteryRings.Values) old.Dispose(); batteryRings.Clear(); }
                batteryRings[key] = b = RenderBatteryRing(d, pct, charging, saver, device, us);
            }
            float pad = d * 0.14f;
            var at = new RectangleF(left - pad, top - pad, d + 2 * pad, d + 2 * pad);
            if (alpha >= 255) { g.DrawImage(b, at); return; }
            using (var ia = new ImageAttributes())
            {
                ia.SetColorMatrix(new ColorMatrix { Matrix33 = alpha / 255f });
                g.DrawImage(b, Rectangle.Round(at), 0, 0, b.Width, b.Height, GraphicsUnit.Pixel, ia);
            }
        }

        static Bitmap RenderBatteryRing(float d, int pct, bool charging, bool saver, string device, float scale)
        {
            float pad = d * 0.14f, side = d + 2 * pad, w = d * 0.09f;
            var bmp = new Bitmap((int)Math.Ceiling(side * scale), (int)Math.Ceiling(side * scale), PixelFormat.Format32bppPArgb);
            Color level = saver ? Color.FromArgb(255, 204, 0) : !charging && pct <= 20 ? IslandTheme.Badge : RingGreen;
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.ScaleTransform(scale, scale);
                var ring = new RectangleF(pad + w / 2, pad + w / 2, d - w, d - w);
                using (var track = new Pen(Color.FromArgb(255, 58, 58, 58), w)) g.DrawEllipse(track, ring);
                using (var arc = new Pen(level, w) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    if (pct >= 100) g.DrawEllipse(arc, ring); else if (pct > 0) g.DrawArc(arc, ring, -90, 3.6f * pct);
                float cx = side / 2, cy = side / 2;
                if (charging)
                {
                    float bh = d * 0.28f, bw = bh * 0.64f, by = pad + w / 2;
                    // the gap in the ring behind the bolt
                    g.CompositingMode = CompositingMode.SourceCopy;
                    using (var clear = new SolidBrush(Color.Transparent)) g.FillEllipse(clear, cx - bw * 0.82f, by - bh * 0.36f, bw * 1.64f, bh * 0.72f);
                    g.CompositingMode = CompositingMode.SourceOver;
                    using (var fill = new SolidBrush(level))
                        g.FillPolygon(fill, new[] { new PointF(cx + bw * 0.18f, by - bh / 2), new PointF(cx - bw / 2, by + bh * 0.08f), new PointF(cx - bw * 0.04f, by + bh * 0.08f),
                            new PointF(cx - bw * 0.18f, by + bh / 2), new PointF(cx + bw / 2, by - bh * 0.08f), new PointF(cx + bw * 0.04f, by - bh * 0.08f) });
                }
                DeviceGlyph(g, device, cx, cy, d / 40f);
            }
            return bmp;
        }

        // White device symbols in a 40-unit ring, centred.
        static void DeviceGlyph(Graphics g, string device, float cx, float cy, float s)
        {
            IslandSharp.Run(g, cx, cy, 30 * s, IslandTheme.Ink, (o, x, y, k) => DeviceGlyphArt(o, device, x, y, s));
        }

        static void DeviceGlyphArt(Graphics g, string device, float cx, float cy, float s)
        {
            var state = g.Save();
            g.TranslateTransform(cx, cy); g.ScaleTransform(s, s);
            using (var pen = new Pen(IslandTheme.Ink, 1.7f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                switch (device)
                {
                    case "macbook": // laptopcomputer: a rounded screen over a thin, wider base
                        using (var screen = Layered.RoundedRect(new RectangleF(-7.6f, -6.4f, 15.2f, 10.6f), 1.8f)) g.DrawPath(pen, screen);
                        using (var foot = Layered.RoundedRect(new RectangleF(-11f, 5.4f, 22f, 2f), 1f)) g.FillPath(IslandTheme.InkBrush, foot);
                        break;
                    case "phone":
                        using (var body = Layered.RoundedRect(new RectangleF(-5, -9, 10, 18), 2.6f)) g.DrawPath(pen, body);
                        g.DrawLine(pen, -1.5f, -6.4f, 1.5f, -6.4f);
                        break;
                    case "mouse":
                        using (var body = Layered.RoundedRect(new RectangleF(-5.5f, -8.5f, 11, 17), 5.4f)) g.DrawPath(pen, body);
                        g.DrawLine(pen, 0, -5, 0, -1.5f);
                        break;
                    case "keyboard":
                        using (var body = Layered.RoundedRect(new RectangleF(-10, -6, 20, 12), 2.4f)) g.DrawPath(pen, body);
                        for (int i = -6; i <= 6; i += 4) g.FillEllipse(IslandTheme.InkBrush, i - 0.9f, -2.8f, 1.8f, 1.8f);
                        g.DrawLine(pen, -4, 2.4f, 4, 2.4f);
                        break;
                    default: // headphones
                        g.DrawArc(pen, -8, -8.5f, 16, 17, 180, 180);
                        using (var a = Layered.RoundedRect(new RectangleF(-9, -0.5f, 4.6f, 8), 2)) g.FillPath(IslandTheme.InkBrush, a);
                        using (var b = Layered.RoundedRect(new RectangleF(4.4f, -0.5f, 4.6f, 8), 2)) g.FillPath(IslandTheme.InkBrush, b);
                        break;
                }
            g.Restore(state);
        }

        // The header's copy: a small ring with this PC in it and the level underneath, right-aligned.
        void DrawHeaderBattery(Graphics g, float right, float top, int pct, bool charging, bool saver, int alpha)
        {
            const float d = 40;
            float left = right - d - 4;
            DrawBatteryRing(g, left, top + 6, d, pct, charging, saver, "macbook", alpha);
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
            using (var white = new SolidBrush(A(IslandTheme.Ink, alpha)))
                g.DrawStringAA(pct + "%", nameFont, white, new RectangleF(left - 12, top + 6 + d + 1, d + 24, 18 * Ds), sf);
        }

        // Test hook: the ring in the states worth checking, saved side by side.
        void SaveBatteryStates(string file)
        {
            int[] pct = { 100, 60, 15, 40 };
            bool[] charging = { true, false, false, false }, saver = { false, false, false, true };
            float us = IslandCfg.Scale * 3; // enlarged, to judge the shapes
            using (var sheet = new Bitmap((int)(pct.Length * 80 * us), (int)(84 * us)))
            using (Graphics g = Graphics.FromImage(sheet))
            {
                g.Clear(Color.Black);
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                for (int i = 0; i < pct.Length; i++)
                {
                    using (Bitmap b = RenderBatteryRing(52, pct[i], charging[i], saver[i], "macbook", us))
                        g.DrawImageUnscaled(b, (int)((i * 80 + 7) * us), (int)(2 * us));
                    var state = g.Save(); g.ScaleTransform(us, us);
                    using (var sf = new StringFormat { Alignment = StringAlignment.Center })
                        g.DrawStringAA(pct[i] + "%", bodyFont, IslandTheme.InkBrush, new RectangleF(i * 80, 62, 80, 22), sf);
                    g.Restore(state);
                }
                sheet.Save(file, ImageFormat.Png);
            }
        }
    }
}
