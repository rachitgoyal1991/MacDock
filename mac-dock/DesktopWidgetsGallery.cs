// "Edit Widgets": the desktop widget gallery. Pick a widget on the left, click a size to put it on the desktop.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace MacDock
{
    sealed partial class DeskGallery : Form
    {
        const int W = 1040, H = 700, Side = 530;
        const float Mini = 0.75f;
        static DeskGallery open;

        public static void Toggle()
        {
            if (open != null && !open.IsDisposed) { Shut(); return; }
            open = new DeskGallery();
            open.Show();
            open.Activate();
            open.Begin();
        }

        // Drawn once off screen after start: fonts, previews and code are then ready for the first open.
        public static void Warm()
        {
            if (open != null) return;
            using (var g = new DeskGallery()) { IntPtr made = g.Handle; g.Render(); }
        }

        public static void Shut() { if (open != null && !open.IsDisposed) open.Dismiss(); }
        public static void Pick(string type) { if (open != null && DeskArt.Known(type)) { open.picked = type; open.Render(); open.Push(); } }
        public static void SavePicture(string path) { if (open != null && open.surface != null) open.surface.Bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png); }

        readonly float scale;
        readonly Surface surface, moving;
        readonly FrameTimer frames;
        readonly FrameClock clock = new FrameClock();
        readonly System.Windows.Forms.Timer live = new System.Windows.Forms.Timer { Interval = 1000 };
        readonly List<KeyValuePair<RectangleF, Action>> hits = new List<KeyValuePair<RectangleF, Action>>();
        double shown; bool closing;
        string picked = "clock";
        string query = ""; // type to filter the list

        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ExStyle |= 0x80000 | 0x80; return cp; }
        }

        DeskGallery()
        {
            Screen s = Screen.FromPoint(Cursor.Position);
            Rectangle a = s.WorkingArea;
            scale = Math.Min(Dpi.Of(s), Math.Min((a.Width - 24f) / W, (a.Height - 24f) / H));
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            TopMost = true;
            KeyPreview = true;
            int w = (int)(W * scale), h = (int)(H * scale);
            Bounds = new Rectangle(a.Left + (a.Width - w) / 2, a.Top + (a.Height - h) / 2, w, h);
            surface = new Surface(w, h);
            moving = new Surface(w, h);
            frames = new FrameTimer(this);
            frames.Tick += (o, e) => Frame();
            live.Tick += (o, e) => { if (shown >= 1 && !closing) { Render(); Push(); } };
        }

        void Begin()
        {
            WeatherFeed.Ensure();
            Render();
            LiveBlur.Set(this, new GlassShape(new RectangleF(0, 0, Width, Height), DeskArt.PanelRadius * scale));
            live.Start();
            if (Motion.Reduced) { shown = 1; Push(); return; }
            Point c = Cursor.Position;
            origin = new PointF(Math.Max(0, Math.Min(Width, c.X - Left)), Math.Max(0, Math.Min(Height, c.Y - Top)));
            try
            {
                IntPtr made = Handle;
                DeskGlide.Hold(this, true);     // drawn in full, blur and all, while it is still off screen
                surface.Present(Handle, Left, Top);
                if (Glide(false, () => { if (closing) return; shown = 1; DeskGlide.Swap(gpu, false, this); Activate(); FanGpu g = gpu; Later(50, () => { if (gpu == g) Drop(); }); })) return;
            }
            catch (Exception e) { FanGpu.Fail(e); Drop(); }
            DeskGlide.Hold(this, false);
            clock.Reset(); Frame(); frames.Start();
        }

        void Dismiss()
        {
            if (closing) return;
            closing = true; live.Stop();
            if (open == this) open = null;
            if (Motion.Reduced) { Close(); return; }
            Drop();
            try
            {
                surface.Present(Handle, Left, Top);
                if (Glide(true, Close)) return;
            }
            catch (Exception e) { FanGpu.Fail(e); Drop(); }
            clock.Reset(); frames.Start();
        }

        void Push() { LiveBlur.Transform(this, 1, 0, 0, 0); surface.Present(Handle, Left, Top); }

        void Frame()
        {
            double dt = clock.Next();
            PopAnim.Touch();
            shown = closing ? shown - dt * 1000 / CloseMs : shown + dt * 1000 / OpenMs;
            if (closing && shown <= 0) { frames.Stop(); Close(); return; }
            if (!closing && shown >= 1) { shown = 1; frames.Stop(); Push(); return; }
            float t = (float)(closing ? 1 - Curve(1 - shown) : Curve(shown)), k = 0.86f + 0.14f * t;
            using (Graphics g = moving.Begin())
            {
                g.InterpolationMode = InterpolationMode.Bilinear;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(surface.Bitmap, new RectangleF(origin.X * (1 - k), origin.Y * (1 - k), Width * k, Height * k));
            }
            LiveBlur.Transform(this, k, origin.X, origin.Y, 0);
            moving.Present(Handle, Left, Top, (byte)Math.Max(1, (int)(255 * t)));
        }

        void Render()
        {
            hits.Clear();
            using (Graphics g = surface.Begin())
            {
                g.ScaleTransform(scale, scale);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                var all = new RectangleF(0, 0, W, H);
                Color ink = DeskArt.Ink, dim = DeskArt.Dim;
                using (GraphicsPath p = Layered.RoundedRect(all, DeskArt.PanelRadius)) DeskArt.Glass(g, p, all, false, true);
                DeskArt.Rim(g, all, DeskArt.PanelRadius);

                WxArt.Text(g, "Widgets", 20, true, ink, 24, 18, 120, 28);
                string[][] shownTypes = DeskArt.Matching(query);
                WxArt.Text(g, query.Length == 0 ? "Type to search" : "Search: " + query, 12.5f, false, dim, 130, 24, Side - 150, 20);
                if (shownTypes.Length == 0) WxArt.Text(g, "No widgets match. Press Esc to clear.", 13.5f, false, dim, 24, 60, Side - 48, 24);
                int half = Math.Max(1, (DeskArt.Types.Length + 2) / 3), n = 0;
                foreach (string[] row in shownTypes)
                {
                    string type = row[0];
                    var r = new RectangleF(10 + (n / half) * 171, 56 + (n % half) * 41, 168, 37);
                    n++;
                    if (type == picked)
                        using (GraphicsPath p = Layered.RoundedRect(r, 11))
                        using (var b = new SolidBrush(Color.FromArgb(10, 132, 255))) g.FillPath(b, p);
                    WxArt.Text(g, row[1], 13.5f, type == picked, type == picked ? Color.White : ink, r.X + 12, r.Y, r.Width - 14, r.Height);
                    hits.Add(new KeyValuePair<RectangleF, Action>(r, () => { picked = type; }));
                }
                using (var pen = new Pen(Color.FromArgb(40, ink))) g.DrawLine(pen, Side, 16, Side, H - 16);

                string[] info = Array.Find(DeskArt.Types, t => t[0] == picked);
                WxArt.Text(g, info[1], 20, true, ink, Side + 28, 18, 400, 28);
                WxArt.Text(g, info[2], 12.5f, false, dim, Side + 28, 46, W - Side - 56, 20);
                WxArt.Text(g, DeskArt.Reach(picked), 11.5f, true, dim, Side + 28, 64, W - Side - 56, 18);
                Preview(g, 0, Side + 28, 84);
                Preview(g, 1, Side + 28 + 123 + 24, 84);
                Preview(g, 2, Side + 28, 84 + 123 + 44);
                WxArt.Text(g, "Click a size to add it.", 12, false, dim, Side + 28 + 276, 340, 190, 20);
                WxArt.Text(g, "Drag widgets to move them.", 12, false, dim, Side + 28 + 276, 362, 190, 20);
                WxArt.Text(g, "Right-click to resize or remove.", 12, false, dim, Side + 28 + 276, 384, 200, 20);

                var done = new RectangleF(W - 118, H - 56, 94, 34);
                using (GraphicsPath p = Layered.RoundedRect(done, 17))
                using (var b = new SolidBrush(Color.FromArgb(10, 132, 255))) g.FillPath(b, p);
                WxArt.Text(g, "Done", 14, true, Color.White, done.X, done.Y, done.Width, done.Height, StringAlignment.Center);
                hits.Add(new KeyValuePair<RectangleF, Action>(done, Dismiss));

                var hide = new RectangleF(done.X - 164, done.Y, 152, 34);
                using (GraphicsPath p = Layered.RoundedRect(hide, 17))
                using (var b = new SolidBrush(Color.FromArgb(36, ink))) g.FillPath(b, p);
                MenuGlyphs.Draw(g, "hidewidgets", hide.X + 22, hide.Y + 17, 0.9f, ink);
                WxArt.Text(g, DeskWidgets.HideLabel, 13.5f, true, ink, hide.X + 34, hide.Y, hide.Width - 40, hide.Height, StringAlignment.Center);
                hits.Add(new KeyValuePair<RectangleF, Action>(hide, () => DeskWidgets.SetHidden(!DeskWidgets.Hidden)));
            }
        }

        void Preview(Graphics g, int size, float x, float y)
        {
            Size z = DeskWidgets.Logical(size);
            var item = new DeskItem { Id = "preview", Type = picked, Size = size };
            GraphicsState state = g.Save();
            g.TranslateTransform(x, y);
            g.ScaleTransform(Mini, Mini);
            DeskArt.Draw(g, item, new RectangleF(PointF.Empty, z), new List<KeyValuePair<RectangleF, Action>>());
            g.Restore(state);
            var r = new RectangleF(x, y, z.Width * Mini, z.Height * Mini);
            WxArt.Text(g, new[] { "+ Small", "+ Medium", "+ Large" }[size], 12.5f, true, DeskArt.Ink, r.X, r.Bottom + 5, r.Width, 20, StringAlignment.Center);
            string type = picked;
            hits.Add(new KeyValuePair<RectangleF, Action>(new RectangleF(r.X, r.Y, r.Width, r.Height + 26), () => DeskWidgets.Add(type, size)));
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || closing) return;
            var at = new PointF(e.X / scale, e.Y / scale);
            foreach (var h in hits)
                if (h.Key.Contains(at))
                {
                    try { h.Value(); } catch (Exception ex) { Program.Log(ex); }
                    if (!closing) { Render(); Push(); }
                    return;
                }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) { if (query.Length > 0) Search(""); else Dismiss(); }
            else if (e.KeyCode == Keys.Back && query.Length > 0) Search(query.Substring(0, query.Length - 1));
        }

        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            if (!char.IsControl(e.KeyChar) && query.Length < 30) Search(query + e.KeyChar);
            base.OnKeyPress(e);
        }

        void Search(string q)
        {
            query = q;
            string[][] found = DeskArt.Matching(q);
            if (found.Length > 0 && !Array.Exists(found, t => t[0] == picked)) picked = found[0][0];
            Render(); Push();
        }
        protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); if (shown >= 1) Dismiss(); }
        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (open == this) open = null;
                Drop();
                Drop(); live.Dispose(); frames.Dispose(); surface.Dispose(); moving.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
