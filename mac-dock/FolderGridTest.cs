// `MacDock.exe --grid-test <folder> <display number> <output folder> [scale in %]`: opens the grid on its own, scrolls it, opens its first
// folder and goes back, without touching the mouse; saves pictures of each step and the frame times (times.txt).
#if SELFTEST
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

namespace MacDock
{
    sealed partial class FolderGrid
    {
        int Frames; double PaintMs, PaintMax;

        internal static int Test(string folder, int display, string outDir, float scale)
        {
            Application.EnableVisualStyles(); Directory.CreateDirectory(outDir);
            Rectangle wa = Screen.AllScreens[display - 1].WorkingArea;
            var log = new List<string>();
            var at0 = new Point(wa.Left + wa.Width / 2, wa.Bottom - 100);
            // Without a scale it is made as the Dock makes it: the profile (--test-profile) has "grid" in data\fanstyle.txt.
            var f = scale > 0 ? new FolderGrid(folder, at0, p => true, () => { }, scale) : (FolderGrid)FolderPopup.For(folder, at0, p => true, () => { });
            f.Pinned = true;
            Action<string> shot = n =>
            {
                using (var b = new Bitmap(f.Width, f.Height, PixelFormat.Format32bppArgb))
                using (Graphics g = Graphics.FromImage(b)) { g.Clear(Color.SeaGreen); g.DrawImage(f.surface.Bitmap, 0, 0, f.Width, f.Height); b.Save(Path.Combine(outDir, n + ".png")); }
                log.Add(n + ": folder=" + f.page.Title + " items=" + (f.page.Items == null ? -1 : f.page.Items.Count) + " cols=" + f.page.Cols + " panel=" + f.Panel + " scroll=" + f.page.Scroll + "/" + f.MaxScroll(f.page)
                    + " frames=" + f.Frames + " avg=" + (f.PaintMs / Math.Max(1, f.Frames)).ToString("0.0") + " max=" + f.PaintMax.ToString("0.0"));
                f.Frames = 0; f.PaintMs = f.PaintMax = 0;
            };
            Func<int, Point> cell = i =>
            {
                Rectangle v = Inside(f.Panel, f.head, f.foot);
                return new Point(v.X + (v.Width - f.page.Cols * f.cellW) / 2 + i % f.page.Cols * f.cellW + f.cellW / 2, v.Y + i / f.page.Cols * f.cellH - (int)f.page.Scroll + f.cellH / 2);
            };
            Action hits = () =>
            {
                int bad = 0, n = 0; Rectangle v = Inside(f.Panel, f.head, f.foot);
                for (int i = 0; i < f.page.Items.Count; i++) { Point c = cell(i); if (!v.Contains(c)) continue; n++; if (f.HitAt(c) != i) bad++; }
                log.Add("hits: " + n + " in view, " + bad + " wrong; back " + (f.HitAt(new Point(f.BackRect.X + 5, f.BackRect.Y + 9)) == OnBack) + ", open " + (f.HitAt(new Point(f.OpenRect.X + 5, f.OpenRect.Y + 9)) == OnOpen));
            };
            Action<Point> click = c => { f.OnMouseMove(new MouseEventArgs(MouseButtons.None, 0, c.X, c.Y, 0)); f.OnMouseDown(new MouseEventArgs(MouseButtons.Left, 1, c.X, c.Y, 0)); f.OnMouseUp(new MouseEventArgs(MouseButtons.Left, 1, c.X, c.Y, 0)); };
            Action<int> wheel = d => f.OnMouseWheel(new MouseEventArgs(MouseButtons.None, 0, 0, 0, d));
            var steps = new Queue<KeyValuePair<int, Action>>(); // wait, then do
            Action<int, Action> at = (ms, a) => steps.Enqueue(new KeyValuePair<int, Action>(ms, a));
            at(70, () => shot("1-opening"));
            at(1200, () => { shot("2-open"); hits(); });
            at(10, () => { Point c = cell(1); f.OnMouseMove(new MouseEventArgs(MouseButtons.None, 0, c.X, c.Y, 0)); });
            at(200, () => shot("3-hover"));
            for (int i = 0; i < 6; i++) at(60, () => wheel(-120));
            at(60, () => shot("4-scrolling"));
            at(1500, () => { shot("5-scrolled"); hits(); });
            for (int i = 0; i < 12; i++) at(20, () => wheel(-960));
            at(1500, () => { shot("6-end"); hits(); });
            at(10, () => { f.page.Scroll = 0; f.Render(); });
            at(400, () => { int i = f.page.Items == null ? -1 : f.page.Items.FindIndex(e => e.IsDir); if (i >= 0 && i < 4 * f.page.Cols) click(cell(i)); else log.Add("no folder in view"); });
            at(110, () => shot("7-entering"));
            at(1200, () => { shot("8-inside"); hits(); });
            at(10, () => click(new Point(f.BackRect.X + f.BackRect.Width / 2, f.BackRect.Y + f.BackRect.Height / 2)));
            at(110, () => shot("9-going-back"));
            at(1000, () => { shot("10-back"); hits(); });
            at(10, () => File.WriteAllText(Path.Combine(folder, "new download.txt"), "x"));
            at(1400, () => { log.Add("a new file: " + f.page.Items.Count + ", first " + f.page.Items[0].Name + ", " + f.page.Items.Exists(e => e.Name == "new download.txt")); File.Delete(Path.Combine(folder, "new download.txt")); });
            at(1400, () => log.Add("and gone: " + f.page.Items.Count + ", " + f.page.Items.Exists(e => e.Name == "new download.txt")));
            at(10, () => { Entry none = f.page.Items.Find(e => e.Name.StartsWith("Empty")); if (none != null) f.Enter(none); });
            at(700, () => shot("12-empty"));
            at(10, () => f.OnMouseDown(new MouseEventArgs(MouseButtons.XButton1, 1, 0, 0, 0)));
            at(700, () => log.Add("mouse back button: " + f.page.Title));
            at(10, () => f.Close());
            at(50, () => { if (!f.IsDisposed) shot("11-closing"); });
            at(400, () => { log.Add("closed: " + f.IsDisposed); File.WriteAllLines(Path.Combine(outDir, "times.txt"), log); Application.ExitThread(); });
            var t = new System.Windows.Forms.Timer { Interval = steps.Peek().Key };
            t.Tick += (s, e) =>
            {
                t.Stop();
                try { steps.Dequeue().Value(); } catch (Exception ex) { log.Add("FAILED " + ex); }
                if (steps.Count > 0) { t.Interval = steps.Peek().Key; t.Start(); }
            };
            f.Reveal(); t.Start();
            Application.Run();
            return 0;
        }
    }
}
#endif
