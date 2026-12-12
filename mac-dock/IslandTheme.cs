// The island's design tokens: one set of surfaces, corner radii and motion, in order of elevation
// panel > tab pill > cards > rows and buttons. No blur anywhere.

using System.Drawing;

namespace MacDock
{
    static class IslandTheme
    {
        // surfaces (white at this alpha over the black panel)
        // Light amount, 0 (the black island) to 1 (a light panel): Windows' light theme turns the opened panel light while the
        // small pill stays black like a notch. Set once per step from how far the island is open (IslandForm.Step).
        public static float Lt;
        static int Mix(int dark, int light) { return (int)System.Math.Round(dark + (light - dark) * Lt); }
        // The foreground: white on the black panel, near-black on the light one. InkA: the same at an alpha.
        public static Color Ink { get { return Color.FromArgb(Mix(255, 28), Mix(255, 28), Mix(255, 30)); } }
        public static Color InkA(int alpha) { return Color.FromArgb(alpha, Mix(255, 28), Mix(255, 28), Mix(255, 30)); }
        static readonly SolidBrush darkInk = new SolidBrush(Color.FromArgb(28, 28, 30));
        public static Brush InkBrush { get { return Lt < 0.5f ? Brushes.White : (Brush)darkInk; } }
        public static Color Panel { get { return Color.FromArgb(Mix(0, 244), Mix(0, 244), Mix(0, 247)); } }
        public static Color PillFill { get { return White(33); } }          // the tab pill's track
        public static Color PillActive { get { return White(52); } }
        public static Color CardTop { get { return White(Styles.ClearWidgets ? 10 : 33); } }
        public static Color CardBottom { get { return White(Styles.ClearWidgets ? 6 : 28); } }
        public static Color Row { get { return White(Styles.ClearWidgets ? 8 : 20); } }
        public static Color Button { get { return White(44); } }
        public static Color Rim { get { return White(Lt > 0.5f ? 30 : 16); } }               // the one hairline
        public static Color PanelRim { get { return White(Lt > 0.5f ? 50 : 38); } }
        public static Color Sheet { get { return Color.FromArgb(Mix(24, 234), Mix(24, 234), Mix(24, 238)); } } // the edit view's dim sheet and bottom bar

        // text and accents
        public static Color TextPrimary { get { return Ink; } }
        public static Color TextSecondary { get { return White(Styles.ClearWidgets ? 215 : 150); } }
        public static Color TextTertiary { get { return White(90); } }
        public static readonly Color Accent = Color.FromArgb(10, 132, 255);
        public static readonly Color Positive = Color.FromArgb(48, 209, 88);
        public static readonly Color Badge = Color.FromArgb(255, 69, 58);

        // corner radii by level
        public const int PanelRadius = 34;
        public const int CardInset = 16;                          // one gap: panel sides and bottom, header to tab pill to card, card to card
        public const int CardRadius = PanelRadius - CardInset;    // concentric with the panel's corners
        public const int SheetRadius = CardRadius;

        // motion: critically damped springs only (no bounce), by how far the thing travels
        public const double OpenSpring = 22;                        // the panel and pop-ups growing and shrinking
        public const double PageSpring = 19;                        // card stack and tab pages
        public const double ListSpring = 20;                        // reorder, scroll
        public const double FadeIn = 18, FadeOut = 26;              // edit view and picker
        public const double Carry = 0.18;                           // seconds of release speed that pick the page

        public const float GlyphStroke = 1.8f;                      // every outline symbol, in its 24-unit box

        // pop-ups: one inset and one icon well
        public const float PopInset = 16, PopWell = 32;
        // pop-up text: gap beside the well and between columns, space between stacked lines, cap height per em
        public const float PopGap = 10, PopLineGap = 8, CapHeight = 0.72f;

        // doc.on.doc: two rounded pages, the front one covering the back.
        public static void DocOnDoc(Graphics g, float cx, float cy, Color c, float line = 1.6f)
        {
            using (var pen = new Pen(c, line) { LineJoin = System.Drawing.Drawing2D.LineJoin.Round, StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round })
            using (var front = Layered.RoundedRect(new RectangleF(cx - 6.5f, cy - 4f, 10f, 12f), 2.4f))
            {
                g.DrawPath(pen, front);
                g.DrawLines(pen, new[] { new PointF(cx - 2.5f, cy - 5.4f), new PointF(cx - 2.2f, cy - 8f), new PointF(cx + 6.5f, cy - 8f), new PointF(cx + 6.5f, cy + 4f), new PointF(cx + 4.6f, cy + 4.2f) });
            }
        }

        static Color White(int alpha) { return InkA(alpha); } // an overlay in the foreground colour
    }
}
