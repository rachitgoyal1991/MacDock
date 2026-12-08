// The wallpaper mode switch, drawn as a macOS segmented control: a compact rounded track, a raised pill with a soft
// shadow on the chosen segment, hairline dividers between the others, and medium-weight text labels.

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace MacDock
{
    sealed class SetModeBar : Control, IFlowGrid
    {
        public int Selected;
        public event Action<int> Picked;
        int hover = -1;
        const int Count = 3;
        static int TrackH { get { return SetUi.S(30); } }

        public SetModeBar()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor | ControlStyles.ResizeRedraw, true);
            BackColor = SetUi.Content;
            Cursor = Cursors.Hand;
        }

        public int HeightFor(int width) { return TrackH + SetUi.S(4); }

        // Centred in the column, each segment at most 130px wide.
        RectangleF Track()
        {
            float w = Math.Min(Width - 2, Count * SetUi.F(130));
            return new RectangleF((int)((Width - w) / 2), 1, w, TrackH);
        }

        RectangleF Seg(int i)
        {
            RectangleF t = Track();
            float w = (t.Width - 4) / Count;
            return new RectangleF(t.X + 2 + i * w, t.Y + 2, w, t.Height - 4);
        }

        int IndexAt(Point p) { for (int i = 0; i < Count; i++) if (Seg(i).Contains(p)) return i; return -1; }

        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); int i = IndexAt(e.Location); if (i != hover) { hover = i; Invalidate(); } }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = -1; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); int i = IndexAt(e.Location); if (i >= 0 && i != Selected && Picked != null) { Selected = i; Invalidate(); Picked(i); } }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(SetUi.Content);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            bool dark = SetUi.Dark;
            using (var path = SetUi.Round(Track(), SetUi.F(8)))
            using (var b = new SolidBrush(dark ? Color.FromArgb(54, 54, 58) : Color.FromArgb(227, 227, 232))) g.FillPath(b, path);
            for (int i = 0; i < Count; i++)
            {
                RectangleF r = Seg(i);
                bool on = i == Selected;
                if (i > 0 && !on && i - 1 != Selected)
                    using (var p = new Pen(dark ? Color.FromArgb(34, 255, 255, 255) : Color.FromArgb(34, 0, 0, 0), 1f)) g.DrawLine(p, r.X, r.Y + 6, r.X, r.Bottom - 6);
                if (on)
                {
                    for (int s = 2; s >= 1; s--) // soft shadow under the pill
                        using (var sp = SetUi.Round(new RectangleF(r.X - s * 0.5f, r.Y + s * 0.5f, r.Width + s, r.Height + s * 0.5f), 6 + s * 0.5f))
                        using (var b = new SolidBrush(Color.FromArgb(dark ? 34 : 18, 0, 0, 0))) g.FillPath(b, sp);
                    using (var path = SetUi.Round(r, 6))
                    using (var b = new SolidBrush(dark ? Color.FromArgb(104, 104, 110) : Color.White)) g.FillPath(b, path);
                }
                else if (i == hover)
                    using (var path = SetUi.Round(r, 6))
                    using (var b = new SolidBrush(SetUi.HoverFill)) g.FillPath(b, path);
                SetText.DrawText(g, Wallpapers.Modes[i], Typography.Text(9.5f, Weight.Medium), Rectangle.Round(r), dark && on ? Color.White : SetUi.Text,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            }
        }
    }
}
