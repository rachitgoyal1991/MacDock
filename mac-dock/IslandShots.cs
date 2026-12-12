// Screenshot actions in the island: full screen, this display, region or window, with a 3/5/10 s delay and
// save-or-clipboard choice, then a preview thumbnail (click to open, drag it into any app).
// Capture itself is the shared ScreenCapture.cs. Setting (dock.txt): island-screenshot; capture-delay, capture-save.

using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

namespace MacDock
{
    sealed partial class IslandForm
    {
        static bool ShotsOn { get { return SetCfg.GetBool("island-screenshot", true); } }
        static int ShotDelay { get { return IslandCfg.Int("capture-delay", 0, 0, 10); } }

        bool shotsHooked;
        Shot lastShot;
        bool shotSaved;         // a file was written: Delete applies
        Bitmap shotThumb;
        DateTime shotAt = DateTime.MinValue;
        bool PreviewShown { get { return shotThumb != null && (DateTime.Now - shotAt).TotalSeconds < 60; } }
        static int PreviewH { get { return ActionsH; } }
        static int ActionsH { get { return (int)(90 * Ds); } }
        int ShotsH { get { return ActionsH; } }

        Rectangle thumbRect;
        bool thumbDown;
        Point thumbDownAt;

        readonly Spring[] shotHover = { new Spring(0), new Spring(0), new Spring(0), new Spring(0) };
        readonly Rectangle[] shotRects = new Rectangle[4];
        Spring shotIn = new Spring(0), thumbIn = new Spring(0);

        void HookShots()
        {
            if (shotsHooked) return;
            shotsHooked = true;
            ScreenCapture.Taken += OnShot;
            CaptureAfter.IslandShot = PopShot;
            CaptureAfter.IslandFile = PopRecording;
        }

        void OnShot(Shot s)
        {
            if (IsDisposed || InvokeRequired) { s.Image.Dispose(); return; }
            CaptureAfter.Shot(s); // Settings > After capture
        }

        void KeepShot(Shot s)
        {
            if (lastShot != null) lastShot.Image.Dispose();
            if (shotThumb != null) shotThumb.Dispose();
            lastShot = s;
            shotSaved = s.Path != null;
            float k = Math.Min(1f, Math.Min(240f / s.Image.Width, 140f / s.Image.Height));
            shotThumb = new Bitmap(Math.Max(1, (int)(s.Image.Width * k)), Math.Max(1, (int)(s.Image.Height * k)), PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(shotThumb))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                g.DrawImage(s.Image, 0, 0, shotThumb.Width, shotThumb.Height);
            }
            shotAt = DateTime.Now;
            thumbIn.Snap(0);
        }

        void ShootNow(ShotKind kind)
        {
            int delay = ShotDelay;
            bool save = ScreenCapture.SaveToFile;
            AfterClose(() => ScreenCapture.Take(kind, delay, save));
        }

        bool StepShots(double dt)
        {
            if (mode != Mode.Panel) { shotIn.Snap(0); return false; }
            bool busy = false;
            Point cur = PointToClient(Cursor.Position);
            for (int i = 0; i < shotHover.Length; i++)
            {
                double to = shotRects[i].Contains(cur) ? 1 : 0;
                if (shotHover[i].IsSettled(to, 0.01)) shotHover[i].Snap(to);
                else { shotHover[i].Step(to, 22, 0.6, dt); busy = true; }
            }
            if (!shotIn.IsSettled(1, 0.004)) { shotIn.Step(1, 11, 0.85, dt); busy = true; } else shotIn.Snap(1);
            if (!thumbIn.IsSettled(1, 0.004)) { thumbIn.Step(1, 14, 0.65, dt); busy = true; } else thumbIn.Snap(1);
            return busy;
        }

        static readonly string[] ShotNames = { "Screen", "Display", "Region", "Window" };
        static readonly string[] ShotGlyphs = { "shot", "display", "area", "window" };

        void DrawShots(IslandCardContext c, RectangleF r)
        {
            Graphics g = c.G;
            shotsBand = r;
            float y = r.Top;
            if (PreviewShown)
            {
                for (int i = 0; i < 4; i++) shotRects[i] = Rectangle.Empty;
                DrawPreview(c, new RectangleF(r.Left + 12, y + 2, r.Width - 24, PreviewH - 6));
                return;
            }

            float w = (r.Width - 24) / 4f, d = 34 * c.Scale;
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
            {
                for (int i = 0; i < 4; i++)
                {
                    var kind = (ShotKind)i;
                    var hit = new Rectangle((int)(r.Left + 12 + i * w), (int)y, (int)w, (int)(54 * c.Scale));
                    shotRects[i] = hit;
                    c.AddHit(hit, () => ShootNow(kind));
                    float hov = (float)shotHover[i].Value, pop = (float)Math.Max(0, Math.Min(1.15, shotIn.Value * 1.5 - i * 0.16)); // staggered entrance
                    float cx = hit.Left + w / 2f, cy = y + 4 * c.Scale + d / 2f - 2 * hov * c.Scale, dd = d * (0.6f + 0.4f * pop) * (1 + 0.12f * hov);
                    using (var b = new SolidBrush(c.Fade(Color.FromArgb((int)(40 + 50 * Math.Max(0, Math.Min(1, hov))), 255, 255, 255))))
                        g.FillEllipse(b, cx - dd / 2f, cy - dd / 2f, dd, dd);
                    DrawToolGlyph(g, ShotGlyphs[i], cx, cy, 0.9f * c.Scale * dd / d, c.Fade(IslandTheme.Ink));
                    g.DrawStringAA(ShotNames[i], nameFont, c.Gray, new RectangleF(hit.Left - 4, y + d + 10 * c.Scale, w + 8, 18 * c.Scale), sf);
                }
                // delay, destination and the last area again
                float cw = Math.Min(112 * c.Scale, (r.Width - 40) / 3f), ch = 22 * c.Scale, top = y + 63 * c.Scale, first = r.Left + (r.Width - 3 * cw - 16) / 2f;
                Chip(c, new RectangleF(first + 2 * (cw + 8), top, cw, ch), "Repeat area", false, sf, () => ShootNow(ShotKind.Repeat));
                Chip(c, new RectangleF(first, top, cw, ch), ShotDelay == 0 ? "No delay" : "Delay " + ShotDelay + " s", ShotDelay != 0, sf, () =>
                {
                    int now = ShotDelay, next = now == 0 ? 3 : now < 5 ? 5 : now < 10 ? 10 : 0;
                    SetCfg.Set("capture-delay", next.ToString(), false);
                });
                bool save = ScreenCapture.SaveToFile;
                Chip(c, new RectangleF(first + cw + 8, top, cw, ch), save ? "Save file" : "Clipboard only", !save, sf, () => ScreenCapture.SaveToFile = !ScreenCapture.SaveToFile);
            }
        }

        void Chip(IslandCardContext c, RectangleF r, string text, bool lit, StringFormat sf, Action click)
        {
            var hit = Rectangle.Round(r);
            c.AddHit(hit, click);
            using (var path = Layered.RoundedRect(r, r.Height / 2f))
            using (var b = new SolidBrush(c.Fade(lit ? Color.FromArgb(!PressFx.On && hit.Contains(c.Cursor) ? 255 : 220, 10, 132, 255) : IslandTheme.InkA(!PressFx.On && hit.Contains(c.Cursor) ? 80 : 40))))
                c.G.FillPath(b, path);
            ButtonLabel(c.G, text, nameFont, c.White, r);
        }

        void DrawPreview(IslandCardContext c, RectangleF box)
        {
            Graphics g = c.G;
            DrawCard(g, box, c.Alpha);
            float maxW = 100 * c.Scale, maxH = box.Height - 10;
            float k = Math.Min(1f, Math.Min(maxW / shotThumb.Width, maxH / shotThumb.Height)) * (float)(0.6 + 0.4 * thumbIn.Value);
            var t = new RectangleF(box.Left + 8 + (maxW - shotThumb.Width * k) / 2f, box.Top + (box.Height - shotThumb.Height * k) / 2f, shotThumb.Width * k, shotThumb.Height * k);
            using (var ia = new ImageAttributes())
            {
                ia.SetColorMatrix(new ColorMatrix { Matrix33 = c.Alpha / 255f });
                g.DrawImage(shotThumb, Rectangle.Round(t), 0, 0, shotThumb.Width, shotThumb.Height, GraphicsUnit.Pixel, ia);
            }
            float tx = box.Left + maxW + 16, rowTop = box.Top + 30 * c.Scale;
            bool hot = new RectangleF(box.Left, box.Top, maxW + 12, box.Height).Contains(c.Cursor);
            using (var pen = new Pen(c.Fade(IslandTheme.InkA(hot ? 230 : 90)), 1f))
                g.DrawRectangle(pen, t.X, t.Y, t.Width, t.Height);
            thumbRect = Rectangle.Round(new RectangleF(box.Left, box.Top, maxW + 12, box.Height));

            using (var sf = new StringFormat { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                g.DrawStringAA(shotSaved ? "Saved and copied" : "Copied to clipboard", bodyFont, c.White, new RectangleF(tx, box.Top + 5 * c.Scale, box.Right - 32 - tx, 22 * c.Scale), sf);
            // Open, Folder, Share, Copy, Delete (CaptureActions.cs); a clipboard-only shot has no file to show or delete.
            CaptureAction[] row = shotSaved ? CaptureActions.Saved : CaptureActions.Unsaved;
            string file = lastShot.Path;
            float cell = (box.Right - 6 - tx) / row.Length, ch = box.Bottom - 5 * c.Scale - rowTop;
            for (int i = 0; i < row.Length; i++)
            {
                CaptureAction a = row[i];
                var hit = Rectangle.Round(new RectangleF(tx + i * cell, rowTop, cell - 3 * c.Scale, ch));
                c.AddHit(hit, () => PreviewAction(a));
                using (var path = Layered.RoundedRect(hit, 8 * c.Scale))
                using (var b = new SolidBrush(c.Fade(CaptureActions.Plate(a, file, !PressFx.On && hit.Contains(c.Cursor))))) g.FillPath(b, path);
                Color ink = c.Fade(CaptureActions.Ink(a, file));
                CaptureActions.Glyph(g, a, hit.Left + hit.Width / 2f, hit.Top + hit.Height * 0.34f, 0.85f * c.Scale, ink);
                using (var b = new SolidBrush(ink))
                    ButtonLabel(g, CaptureActions.Label(a, file), nameFont, b, new RectangleF(hit.Left, hit.Top + hit.Height * 0.56f, hit.Width, hit.Height * 0.4f));
            }
            var x = new Rectangle((int)box.Right - 28, (int)box.Top + 6, 22, 22);
            c.AddHit(x, () => shotAt = DateTime.MinValue);
            using (var pen = new Pen(c.Fade(IslandTheme.InkA(x.Contains(c.Cursor) ? 230 : 110)), 1.5f))
            {
                g.DrawLine(pen, x.Left + 7, x.Top + 7, x.Right - 7, x.Bottom - 7);
                g.DrawLine(pen, x.Right - 7, x.Top + 7, x.Left + 7, x.Bottom - 7);
            }
        }

        void PreviewAction(CaptureAction a)
        {
            try
            {
                string f = ShotFile();
                if (!CaptureActions.Run(a, f)) { lastHover = DateTime.Now.AddSeconds(4); Wake(); return; }
                if (a == CaptureAction.Delete) { shotSaved = false; shotAt = DateTime.MinValue; }
                else if (a != CaptureAction.Copy) ClosePanel();
            }
            catch (Exception ex) { Program.Log("Island screenshot action: " + ex.Message); }
        }

        // The file behind the preview; a clipboard-only shot is written to the scratch folder only when opened or dragged.
        string ShotFile()
        {
            if (lastShot == null) return null;
            if (lastShot.Path != null)
            {
                ScreenCapture.WaitSaved(lastShot.Path); // the path changes if Pictures refused the write
                return File.Exists(lastShot.Path) ? lastShot.Path : null;
            }
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MacDock", "scratch", "shots");
            string p = ScreenCapture.NewFile(dir);
            lastShot.Image.Save(p, ImageFormat.Png);
            lastShot.Path = p;
            return p;
        }

        bool ShotMouseDown(MouseEventArgs e)
        {
            if (!HomeTab || !PreviewShown || thumbRect.IsEmpty || !thumbRect.Contains(e.Location)) return false;
            thumbDown = true; thumbDownAt = e.Location;
            return true;
        }

        bool ShotMouseMove(MouseEventArgs e)
        {
            if (!thumbDown) return false;
            if (e.Button != MouseButtons.Left) { thumbDown = false; return false; }
            Size d = SystemInformation.DragSize;
            if (Math.Abs(e.X - thumbDownAt.X) < d.Width && Math.Abs(e.Y - thumbDownAt.Y) < d.Height) return true;
            thumbDown = false;
            try
            {
                string f = ShotFile();
                if (f == null) return true;
                draggingOut = true; // the file shelf ignores our own drag
                DoDragDrop(new DataObject(DataFormats.FileDrop, new[] { f }), DragDropEffects.Copy | DragDropEffects.Link);
            }
            catch (Exception ex) { Program.Log("Island screenshot drag: " + ex.Message); }
            finally { draggingOut = false; }
            Wake();
            return true;
        }

        bool ShotMouseUp(MouseEventArgs e)
        {
            if (!thumbDown) return false;
            thumbDown = false;
            try
            {
                string f = ShotFile();
                ClosePanel();
                if (f != null) { ScreenCapture.WaitSaved(f); CaptureOpen.Open(f); }
            }
            catch (Exception ex) { Program.Log("Island screenshot open: " + ex.Message); }
            return true;
        }
    }
}
