// The timer Live Activity's artwork, measured from an iPhone recording: the minute ruler, the running view with rolling
// digits, and the compact dial. All sizes are island drawing units (1 unit = 1 pt of the reference). Static, so it can be
// rendered off screen without the Island.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace MacDock
{
    static class TimerArt
    {
        public const float W = 408, RulerH = 183, RunH = 90, Corner = 44;
        public const float Pitch = 10;             // ruler units per minute
        public const int MaxMinutes = 180;
        public const double RollSeconds = 0.34;
        public static readonly Color Orange = Color.FromArgb(255, 136, 39);
        static readonly Color Dim = Color.FromArgb(90, 48, 16), Yellow = Color.FromArgb(255, 238, 96);

        // One changing line of digits: remembers what each place showed before, so it can roll.
        public sealed class Roller
        {
            public string Text = "", Old = "";
            public double Since = -10;
            public void Set(string text, double now)
            {
                if (text == Text) return;
                Old = Text; Text = text;
                Since = Old.Length == 0 ? -10 : now;
            }
            public bool Busy(double now) { return now - Since < RollSeconds; }
        }

        static Color A(Color c, float a) { return Color.FromArgb(Math.Max(0, Math.Min(255, (int)(c.A * a))), c); }
        static Color Mix(Color a, Color b, float t)
        {
            t = Math.Max(0, Math.Min(1, t));
            return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }

        // Outlines are built once and copied: a sliding ruler redraws its labels on every refresh.
        static readonly Dictionary<string, GraphicsPath> outlines = new Dictionary<string, GraphicsPath>();

        static GraphicsPath TextPath(string text, float em, Weight weight, float x, float baseline)
        {
            string key = text + "|" + em + "|" + weight;
            GraphicsPath cached;
            if (!outlines.TryGetValue(key, out cached)) outlines[key] = cached = Outline(text, em, weight);
            var copy = (GraphicsPath)cached.Clone();
            using (var m = new Matrix()) { m.Translate(x, baseline); copy.Transform(m); }
            return copy;
        }

        static GraphicsPath Outline(string text, float em, Weight weight)
        {
            Font f = Typography.Text(11f, weight);
            FontFamily family = f.FontFamily;
            FontStyle style = f.Style;
            var p = new GraphicsPath();
            float ascent = em * family.GetCellAscent(style) / family.GetEmHeight(style);
            p.AddString(text, family, (int)style, em, new PointF(0, -ascent), StringFormat.GenericTypographic);
            return p;
        }

        // Draws left-aligned at x, or centred / right-aligned on it (align 0, 1, 2). Returns the width.
        static float Text(Graphics g, string text, float em, Weight weight, float x, float baseline, int align, Color c)
        {
            using (GraphicsPath p = TextPath(text, em, weight, 0, baseline))
            {
                RectangleF b = p.GetBounds();
                float dx = align == 0 ? x - b.Left : align == 1 ? x - b.Left - b.Width / 2 : x - b.Right;
                using (var m = new Matrix()) { m.Translate(dx, 0); p.Transform(m); }
                using (var br = new SolidBrush(c)) g.FillPath(br, p);
                return b.Width;
            }
        }

        // ---------- the large light digits ----------

        const float DigitEm = 42, DigitCell = 25.4f, ColonCell = 12.4f;

        static float Cell(char c) { return c == ':' ? ColonCell : DigitCell; }

        static void Glyph(Graphics g, char c, float x, float baseline, float alpha)
        {
            if (alpha <= 0.02f) return;
            using (GraphicsPath p = TextPath(c.ToString(), DigitEm, Weight.Regular, 0, baseline))
            {
                RectangleF b = p.GetBounds();
                float cx = x + Cell(c) / 2;
                // The colon sits centred on the digits' height, as in the reference face.
                float dy = c == ':' ? (baseline - DigitEm * 0.364f) - (b.Top + b.Height / 2) : 0;
                using (var m = new Matrix()) { m.Translate(cx - (b.Left + b.Width / 2), dy); p.Transform(m); }
                using (var br = new SolidBrush(A(Orange, alpha))) g.FillPath(br, p);
                // The reference face is lighter than Inter Regular: shave the edges against the black card.
                using (var pen = new Pen(A(Color.Black, alpha), 0.95f) { LineJoin = LineJoin.Round }) g.DrawPath(pen, p);
            }
        }

        // Right-aligned on "right". A changed digit leaves downwards while the new one drops in. Returns the left edge.
        public static float Digits(Graphics g, Roller r, float right, float baseline, double now)
        {
            string text = r.Text, old = r.Old;
            float width = 0;
            foreach (char c in text) width += Cell(c);
            float x = right - width, left = x;
            double t = Math.Max(0, Math.Min(1, (now - r.Since) / RollSeconds));
            float p = (float)(1 - Math.Pow(1 - t, 3));
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                int j = old.Length - text.Length + i; // places line up from the right
                char was = j >= 0 && j < old.Length ? old[j] : c;
                if (t >= 1 || was == c) Glyph(g, c, x, baseline, 1);
                else
                {
                    float drop = 22, blur = (float)Math.Sin(Math.PI * t) * 3.5f;
                    for (int k = -1; k <= 1; k++)
                    {
                        float share = k == 0 ? 0.7f : 0.22f;
                        Glyph(g, was, x, baseline + p * drop + k * blur, (1 - p) * share);
                        Glyph(g, c, x, baseline - (1 - p) * drop + k * blur, p * (k == 0 ? 1 - 0.4f * (1 - p) : share));
                    }
                }
                x += Cell(c);
            }
            return left;
        }

        // ---------- the ruler ----------

        // Full strength near the marker, fading to nothing at the card's sides.
        static float SideFade(float distance)
        {
            float t = Math.Max(0, Math.Min(1, (Math.Abs(distance) - 105) / 90f));
            return 1 - t * t * (3 - 2 * t);
        }

        // "pos": minutes under the marker; "glow" 0-1: how strongly the ticks at the marker light up while sliding.
        public static void Ruler(Graphics g, float pos, float glow, Roller time, double now, bool hot)
        {
            float mid = W / 2;
            int first = Math.Max(0, (int)Math.Floor(pos - 21)), last = Math.Min(MaxMinutes, (int)Math.Ceiling(pos + 21));
            int lit = (int)Math.Round(pos);
            for (int m = first; m <= last; m++)
            {
                float d = (m - pos) * Pitch, a = SideFade(d);
                if (a <= 0.02f) continue;
                float on = Math.Max(0, Math.Min(1, pos - m + 0.75f));
                Color c = Mix(Dim, Orange, on);
                if (m <= lit && lit - m < 3) c = Mix(c, Yellow, glow * (1 - (lit - m) / 3f));
                // towards the sides the ticks soften
                float soft = Math.Max(0, Math.Min(1, (Math.Abs(d) - 120) / 60f));
                Bar(g, mid + d, 62, 3.4f, 34, A(c, a * (1 - 0.35f * soft)));
                if (soft > 0) Bar(g, mid + d, 61, 3.4f + 3.5f * soft, 36, A(c, a * 0.28f * soft));
                if (m % 5 == 0)
                    Text(g, m.ToString(), 16.2f, Weight.Semibold, mid + d, 54, 1, A(on > 0.5f ? Orange : Dim, a));
            }

            using (var tri = new GraphicsPath())
            {
                tri.AddPolygon(new[] { new PointF(mid, 105.2f), new PointF(mid + 5.4f, 114.2f), new PointF(mid - 5.4f, 114.2f) });
                using (var br = new SolidBrush(Orange)) g.FillPath(br, tri);
                using (var pen = new Pen(Orange, 2f) { LineJoin = LineJoin.Round }) g.DrawPath(pen, tri);
            }

            RectangleF button = StartButton;
            using (GraphicsPath path = Layered.RoundedRect(button, button.Height / 2))
            using (var br = new SolidBrush(hot ? Color.FromArgb(52, 30, 13) : Color.FromArgb(36, 21, 10))) g.FillPath(br, path);
            Text(g, "Start Timer", 16.4f, Weight.Semibold, button.Left + button.Width / 2, 143.6f, 1, Orange);

            Digits(g, time, 377, 153, now);
        }

        public static RectangleF StartButton { get { return new RectangleF(26, 117, 122, 41); } }

        static void Bar(Graphics g, float cx, float top, float w, float h, Color c)
        {
            using (GraphicsPath path = Layered.RoundedRect(new RectangleF(cx - w / 2, top, w, h), w / 2))
            using (var br = new SolidBrush(c)) g.FillPath(br, path);
        }

        // The card's hairline, as measured: solid, just inside the black, grey until the ruler has been slid.
        public static readonly Color EdgeRuler = Color.FromArgb(25, 25, 25), EdgeSlid = Color.FromArgb(50, 25, 2),
            EdgeRunning = Color.FromArgb(33, 33, 33), EdgeCompact = Color.FromArgb(37, 37, 37);
        public const float EdgeWidth = 1.5f;

        public static void Edge(Graphics g, RectangleF r, float radius, float width, Color c)
        {
            float half = width / 2;
            using (GraphicsPath path = IslandForm.Continuous(RectangleF.Inflate(r, -half, -half), radius - half))
            using (var pen = new Pen(c, width)) g.DrawPath(pen, path);
        }

        public static Color Blend(Color a, Color b, float t) { return Mix(a, b, t); }

        // ---------- running ----------

        public static RectangleF PauseButton { get { return new RectangleF(18, 20, 50, 50); } }
        public static RectangleF CancelButton { get { return new RectangleF(76, 20, 50, 50); } }

        public static void Running(Graphics g, Roller time, bool paused, int hot, double now)
        {
            RectangleF a = PauseButton, b = CancelButton;
            using (var br = new SolidBrush(hot == 0 ? Color.FromArgb(104, 57, 23) : Color.FromArgb(81, 44, 18))) g.FillEllipse(br, a);
            using (var br = new SolidBrush(hot == 1 ? Color.FromArgb(62, 62, 62) : Color.FromArgb(45, 45, 45))) g.FillEllipse(br, b);
            float cx = a.Left + a.Width / 2, cy = a.Top + a.Height / 2;
            if (paused)
            {
                using (var path = new GraphicsPath())
                {
                    path.AddPolygon(new[] { new PointF(cx - 5.6f, cy - 8.6f), new PointF(cx + 9.2f, cy), new PointF(cx - 5.6f, cy + 8.6f) });
                    using (var br = new SolidBrush(Orange)) g.FillPath(br, path);
                    using (var pen = new Pen(Orange, 2.6f) { LineJoin = LineJoin.Round }) g.DrawPath(pen, path);
                }
            }
            else
                for (int i = -1; i <= 1; i += 2)
                    using (GraphicsPath path = Layered.RoundedRect(new RectangleF(cx + i * 4.55f - 3.2f, cy - 10.4f, 6.4f, 20.8f), 1.8f))
                    using (var br = new SolidBrush(Orange)) g.FillPath(br, path);
            float xx = b.Left + b.Width / 2, xy = b.Top + b.Height / 2;
            using (var pen = new Pen(IslandTheme.Ink, 2.7f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.DrawLine(pen, xx - 8.2f, xy - 8.2f, xx + 8.2f, xy + 8.2f);
                g.DrawLine(pen, xx + 8.2f, xy - 8.2f, xx - 8.2f, xy + 8.2f);
            }
            float left = Digits(g, time, 377, 60, now);
            Text(g, "Timer", 17.6f, Weight.Medium, left - 5.5f, 60, 2, Orange);
        }

        // ---------- compact ----------

        // The dial: a ring that empties with the timer, its hand in the gap. "d" is the outer diameter.
        public static void Dial(Graphics g, float cx, float cy, float d, double left, Color c)
        {
            float w = d * 0.125f, r = (d - w) / 2;
            float sweep = (float)(Math.Max(0, Math.Min(1, left)) * 325);
            using (var pen = new Pen(c, w) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                if (sweep > 0.5f) g.DrawArc(pen, cx - r, cy - r, r * 2, r * 2, -90, sweep);
                double angle = (-90 + sweep + 17) * Math.PI / 180;
                g.DrawLine(pen, cx, cy, cx + (float)(Math.Cos(angle) * r * 0.58), cy + (float)(Math.Sin(angle) * r * 0.58));
            }
        }

        public static void Compact(Graphics g, RectangleF pill, string time, double left, Color c)
        {
            float h = pill.Height, d = h * 0.56f, inset = h * 0.23f;
            Dial(g, pill.Left + inset + d / 2, pill.Top + h / 2, d, left, c);
            float em = h * 0.56f, x = pill.Right - h * 0.34f;
            // fixed-width figures, so the line holds still as it counts
            for (int i = time.Length - 1; i >= 0; i--)
            {
                float cell = time[i] == ':' ? em * 0.3f : em * 0.62f;
                Text(g, time[i].ToString(), em, Weight.Medium, x - cell / 2, time[i] == ':' ? pill.Top + h / 2 + em * 0.3f : pill.Top + h / 2 + em * 0.363f, 1, c);
                x -= cell;
            }
        }
    }
}
