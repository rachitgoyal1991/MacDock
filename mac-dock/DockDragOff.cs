// Dragging an icon off the dock removes it, like macOS: pulled well above the dock it leaves the row (which closes up) and
// follows the pointer; after a moment "Remove" appears above it, and letting go then removes it. Let go earlier, or bring it
// back, and it returns to its place. Only the icon goes: the app stays installed, and an open one stays open.

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace MacDock
{
    sealed partial class DockForm
    {
        const int RemoveMs = 350;  // out of the dock this long before letting go removes it: a quick slip of the hand does not
        bool dragOff; int offSince;
        DragGhost ghost;

        // Only what has a place of its own in the dock: open apps without one, dock widgets and the Recycle Bin stay.
        bool CanDragOff { get { return dragItem != null && !dragNew && dragItem.Entry != null && dragItem.Kind != Kind.Trash && dragItem.Kind != Kind.Widget; } }
        bool OffAndReady { get { return dragOff && unchecked(Environment.TickCount - offSince) >= RemoveMs; } }

        // Each frame of a drag. True while the icon is out of the dock (it is not being rearranged then).
        bool StepDragOff(Point local)
        {
            if (!CanDragOff) return false;
            float line = pillRect.Top - BasePx * (dragOff ? 0.35f : 0.9f); // back in only when clearly back
            bool off = local.Y < line;
            if (off != dragOff)
            {
                dragOff = off;
                offSince = Environment.TickCount;
                combineHot = combineCandidate = null;
                if (off) ghost = new DragGhost(dragItem.Kind == Kind.Widget || dragItem.Kind == Kind.Minimized ? dragItem.Icon : IconGlass.Of(dragItem.Icon), (int)Math.Round(BasePx * DragScale), Sc, labelFont, LabelFill);
                else DropGhost();
            }
            if (dragOff && ghost != null) ghost.Follow(PointToScreen(local), OffAndReady);
            return dragOff;
        }

        void CancelDragOff()
        {
            if (!dragOff) return;
            DropGhost();
            dragOff = false;
            dragX = -1; // over nothing, so not over the Recycle Bin either
        }

        void DropGhost()
        {
            if (ghost != null) { ghost.Close(); ghost.Dispose(); ghost = null; }
        }

        // The end of a drag. True: the icon was dropped outside and is gone.
        bool EndDragOff(Item moved)
        {
            bool remove = OffAndReady && moved != null && moved.Entry != null;
            dragOff = false;
            if (!remove) { DropGhost(); return false; }
            if (ghost != null) { ghost.Vanish(); ghost = null; }
            Program.Log("DOCK dragged off: " + moved.Label);
            if (moved.Kind == Kind.Start) SetStartIcon(false);
            else if (moved.Kind == Kind.AppFolder) { DeleteFolder(moved.Entry.Raw); RebuildItems(); } // its apps return to the dock
            else RemovePin(moved.Entry.Raw);
            animTimer.Interval = 16;
            return true;
        }
    }

    // The icon under the pointer while it is out of the dock. Clicks go through it and it never takes the focus.
    sealed class DragGhost : Form
    {
        readonly Surface surface;
        readonly Bitmap icon; // a copy: the dock may reload its icons while one is held
        readonly int size, head; readonly float s; readonly Font font; readonly Color fill;
        bool drawn, label;
        Point at;
        Timer fade; int fadeFrom;

        public DragGhost(Bitmap icon, int size, float s, Font font, Color fill)
        {
            if (icon != null)
            {
                this.icon = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                using (Graphics g = Graphics.FromImage(this.icon))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.DrawImage(icon, new Rectangle(0, 0, size, size));
                }
            }
            this.size = size; this.s = s; this.font = font; this.fill = fill;
            Text = "MacDock drag";
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.Manual; TopMost = true;
            head = (int)Math.Ceiling(40 * s);
            surface = new Surface(Math.Max(size, (int)(110 * s)) + 4, size + head + 4);
            Size = new Size(surface.Width, surface.Height);
        }

        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get { CreateParams cp = base.CreateParams; cp.ExStyle |= 0x80000 | 0x20 | 0x80 | 0x08000000 | 0x8; return cp; } // layered, click-through, tool window, no focus, topmost
        }

        public void Follow(Point pointer, bool remove)
        {
            at = new Point(pointer.X - surface.Width / 2, pointer.Y - head - size / 2);
            if (!drawn || remove != label) { label = remove; Draw(1f); }
            surface.Present(Handle, at.X, at.Y);
            if (!Visible) Show();
        }

        void Draw(float scale)
        {
            drawn = true;
            using (Graphics g = surface.Begin())
            {
                g.SmoothingMode = SmoothingMode.AntiAlias; g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                Typography.Prepare(g);
                float w = size * scale, cx = surface.Width / 2f, cy = head + size / 2f;
                if (icon != null) g.DrawImage(icon, new RectangleF(cx - w / 2, cy - w / 2, w, w));
                if (!label) return;
                using (var sf = Typography.Format(StringAlignment.Center))
                {
                    SizeF t = g.MeasureString("Remove", font, new SizeF(surface.Width, 64 * s), sf);
                    float lw = t.Width + 20 * s, lh = Math.Max(24 * s, (float)Math.Ceiling(t.Height + 6 * s));
                    var r = new RectangleF(cx - lw / 2, head - lh - 10 * s, lw, lh);
                    using (GraphicsPath p = Layered.RoundedRect(r, 7 * s))
                    using (var b = new SolidBrush(fill)) g.FillPath(b, p);
                    using (var white = new SolidBrush(Color.White)) g.DrawStringAA("Remove", font, white, r, sf);
                }
            }
        }

        // Shrinks and fades where it was dropped, then closes itself.
        public void Vanish()
        {
            label = false;
            fadeFrom = Environment.TickCount;
            fade = new Timer { Interval = 15 };
            fade.Tick += (o, e) =>
            {
                float k = Motion.Reduced ? 1 : Math.Min(1f, unchecked(Environment.TickCount - fadeFrom) / 180f);
                if (k >= 1 || IsDisposed) { Close(); Dispose(); return; }
                Draw(1 - 0.45f * k);
                surface.Present(Handle, at.X, at.Y, (byte)(255 * (1 - k)));
            };
            fade.Start();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { if (fade != null) fade.Dispose(); surface.Dispose(); if (icon != null) icon.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
