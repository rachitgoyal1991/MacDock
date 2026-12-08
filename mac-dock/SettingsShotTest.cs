using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

namespace MacDock
{
    // "--settings-shot <folder> [page...]": opens Settings, shows each page and saves what is on screen as <page>.png.
    // Self-test builds only. Used to check the layout at the display's own scale.
    sealed partial class SettingsForm
    {
        public static int Shot(string folder, string[] pages)
        {
            Directory.CreateDirectory(folder);
            Application.EnableVisualStyles();
            ShowSettings();
            var f = instance;
            Action<int> pump = ms => { var sw = Stopwatch.StartNew(); while (sw.ElapsedMilliseconds < ms) { Application.DoEvents(); System.Threading.Thread.Sleep(1); } };
            f.TopMost = true; f.Activate();
            pump(1200);
            if (pages.Length == 0) pages = new[] { "general" };
            foreach (string page in pages)
            {
                try { f.GoTo(page, false); } catch (Exception ex) { Program.Log(ex); continue; }
                pump(1500);
                Rectangle r = f.Bounds;
                using (var b = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppArgb))
                {
                    using (var g = Graphics.FromImage(b)) g.CopyFromScreen(r.Location, Point.Empty, r.Size);
                    b.Save(Path.Combine(folder, page + ".png"), ImageFormat.Png);
                }
            }
            f.Close();
            return 0;
        }
    }
}
