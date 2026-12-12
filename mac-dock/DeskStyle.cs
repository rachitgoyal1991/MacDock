// The desktop widgets' one design system, taken from the Dynamic Island's cards (IslandTheme.cs): dark glass over
// Windows' live blur (solid black with the custom glass), the same card tint, hairline and corner radii. Like the
// Island it looks the same in the light and the dark theme.

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Collections.Generic;

namespace MacDock
{
    static partial class DeskArt
    {
        public const float Radius = IslandTheme.CardRadius;       // tiles
        public const float PanelRadius = 32;                      // the expanded view and the gallery, as the Island sheets
        const float Pad = IslandTheme.CardInset;
        const int ShellAlpha = 176;                               // the Island's open shell over the blur
        const float HeadSize = 13, TitleSize = 17, TextSize = 13, SmallSize = 11;

        public static Color Ink { get { return IslandTheme.TextPrimary; } }
        public static Color Dim { get { return IslandTheme.TextSecondary; } }
        static Color Faint { get { return IslandTheme.CardTop; } }

        // "moving": a picture for the expand animation, which has no blur behind it, so it is nearly solid.
        public static void Glass(Graphics g, GraphicsPath p, RectangleF r, bool moving = false, bool panel = false)
        {
            bool clear = Styles.ClearWidgets && LiveBlur.On; // Clear: the live blur with only a breath of shade for the white text
            int shell = !LiveBlur.On ? 255 : moving ? (clear ? 120 : 236) : clear ? 34 : ShellAlpha;
            using (var b = new SolidBrush(Color.FromArgb(shell, IslandTheme.Panel))) g.FillPath(b, p);
            if (!clear) using (var b = new LinearGradientBrush(RectangleF.Inflate(r, 0, 1), IslandTheme.CardTop, IslandTheme.CardBottom, 90f)) g.FillPath(b, p);
        }

        public static void Rim(Graphics g, RectangleF r, float radius)
        {
            if (GlassRim.Around(g, r, radius)) return;
            using (GraphicsPath p = Layered.RoundedRect(RectangleF.Inflate(r, -0.5f, -0.5f), radius - 0.5f))
            using (var pen = new Pen(radius >= PanelRadius ? IslandTheme.PanelRim : IslandTheme.Rim, 1f)) g.DrawPath(pen, p);
        }

        // ---------- controls: every button in every widget is drawn here ----------

        // macOS controls are small and quiet: they hug their label, 26 high, regular 13 pt, a faint fill. The hit area
        // stays the whole rectangle asked for.
        static RectangleF Hug(RectangleF r, string text, float px)
        {
            float w = Math.Min(r.Width, Math.Max(30, text.Length * px * 0.55f + 26)), h = Math.Min(26, r.Height);
            return new RectangleF(r.X + (r.Width - w) / 2, r.Y + (r.Height - h) / 2, w, h);
        }

        static void Button(Graphics g, List<KeyValuePair<RectangleF, Action>> hits, RectangleF r, string text, Color fill, Action a, float px)
        {
            px = Math.Min(px, TextSize);
            RectangleF box = Hug(r, text, px);
            Fill(g, fill, box, 7);
            T(g, text, px, false, IslandTheme.Ink, box.X, box.Y, box.Width, box.Height, StringAlignment.Center);
            Hit(hits, r, a);
        }

        static bool onTile; // set while a tile (not a large view) is being drawn

        // "primary": the one blue action of a view; everything else is a faint grey.
        static void Pill(Graphics g, List<KeyValuePair<RectangleF, Action>> hits, RectangleF r, string text, bool primary, Action a, float px = TextSize)
        {
            if (!onTile) { Button(g, hits, r, text, primary ? Blue : IslandTheme.InkA(28), a, px); return; }
            Fill(g, primary ? Blue : Faint, r, Math.Min(r.Width, r.Height) / 2);
            T(g, text, px, true, primary ? IslandTheme.Ink : Ink, r.X, r.Y, r.Width, r.Height, StringAlignment.Center);
            Hit(hits, r, a);
        }

        // One choice of several (Day / Week): the chosen one is a lighter grey, not blue.
        static void Segment(Graphics g, List<KeyValuePair<RectangleF, Action>> hits, RectangleF r, string text, bool chosen, Action a, float px = TextSize)
        {
            Button(g, hits, r, text, IslandTheme.InkA(chosen ? 62 : 14), a, px);
        }

        // A label and a small switch.
        static void Switch(Graphics g, List<KeyValuePair<RectangleF, Action>> hits, RectangleF r, string label, bool on, Action a)
        {
            T(g, label, SmallSize + 1, false, Ink, r.X, r.Y, r.Width - 34, r.Height);
            var track = new RectangleF(r.Right - 32, r.Y + r.Height / 2 - 9, 30, 18);
            Fill(g, on ? Green : IslandTheme.InkA(50), track, 9);
            Dot(g, IslandTheme.Ink, on ? track.Right - 9 : track.X + 9, track.Y + 9, 7.5f);
            Hit(hits, r, a);
        }

        // Nothing to show yet: the line sits in the middle of what is left under the title.
        static void Empty(Graphics g, RectangleF r, string text)
        {
            T(g, text, 12.5f, false, Dim, Pad, r.Height / 2 - 2, r.Width - Pad * 2, 20, StringAlignment.Center);
        }

        // Every tile's title: same place, size and weight.
        static void Header(Graphics g, string title, Color accent, float width)
        {
            T(g, title, HeadSize, true, accent, Pad, 12, width - Pad * 2, 18);
        }

        // Every large view's title.
        static void Title(Graphics g, string title) { T(g, title, TitleSize, true, Ink, 28, 18, 360, 28); }
    }
}
