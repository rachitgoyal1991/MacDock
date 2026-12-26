// What you can do with a finished screenshot or recording: Open, show in folder, Share, Copy, Delete (two clicks,
// Recycle Bin). CaptureCard is the small popup holding that row; the island preview draws the same row.
// If the Windows share sheet is off or unavailable, the card offers Copy file, Copy image and Open with instead.

using System;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace MacDock
{
    enum CaptureAction { Open, Folder, Share, Copy, Delete, CopyFile, CopyImage, OpenWith, Back, Trim }

    static class CaptureActions
    {
        public static readonly CaptureAction[] Saved = { CaptureAction.Open, CaptureAction.Folder, CaptureAction.Share, CaptureAction.Copy, CaptureAction.Delete };
        public static readonly CaptureAction[] SavedVideo = { CaptureAction.Trim, CaptureAction.Open, CaptureAction.Folder, CaptureAction.Share, CaptureAction.Copy, CaptureAction.Delete };
        public static readonly CaptureAction[] Unsaved = { CaptureAction.Open, CaptureAction.Share, CaptureAction.Copy };

        static string armed;            // Delete was clicked once for this file
        static long armedAt;
        static readonly Stopwatch clock = Stopwatch.StartNew();
        static Control ui;              // long-lived UI-thread handle for the share sheet's callbacks

        public static bool Armed(string path) { return path != null && path == armed && clock.ElapsedMilliseconds - armedAt < 4000; }

        public static bool IsImage(string path)
        {
            string x = Path.GetExtension(path ?? "").ToLowerInvariant();
            return x == ".png" || x == ".jpg" || x == ".jpeg" || x == ".bmp" || x == ".gif";
        }

        public static CaptureAction[] Fallbacks(string path)
        {
            return IsImage(path) ? new[] { CaptureAction.CopyFile, CaptureAction.CopyImage, CaptureAction.OpenWith, CaptureAction.Back }
                                 : new[] { CaptureAction.CopyFile, CaptureAction.OpenWith, CaptureAction.Back };
        }

        public static string Label(CaptureAction a, string path)
        {
            switch (a)
            {
                case CaptureAction.Folder: return "Folder";
                case CaptureAction.Delete: return Armed(path) ? "Confirm" : "Delete";
                case CaptureAction.CopyFile: return "Copy file";
                case CaptureAction.CopyImage: return "Copy image";
                case CaptureAction.OpenWith: return "Open with";
                default: return a.ToString();
            }
        }

        // Runs one action on a file (call on the UI thread). True when the surface showing the row should close.
        public static bool Run(CaptureAction a, string path)
        {
            if (path == null) return false;
            ScreenCapture.WaitSaved(path);
            if (!File.Exists(path)) { ScreenCapture.Toast("That file is no longer there"); return true; }
            try
            {
                switch (a)
                {
                    case CaptureAction.Trim: RecTrim.Open(path); return true;
                    case CaptureAction.Open: CaptureOpen.Open(path); return true;
                    case CaptureAction.Folder: Sta(() => ShowInFolder(path), "Couldn't open the folder"); return true;
                    case CaptureAction.Share: Share(path); return true;
                    case CaptureAction.Copy:
                    case CaptureAction.CopyImage:
                    case CaptureAction.CopyFile: Copy(path, a != CaptureAction.CopyFile, a != CaptureAction.CopyImage); return a != CaptureAction.Copy;
                    case CaptureAction.OpenWith: Sta(() => OpenWith(path), "Couldn't show Open with"); return true;
                    case CaptureAction.Delete:
                        if (!Armed(path)) { armed = path; armedAt = clock.ElapsedMilliseconds; return false; }
                        armed = null;
                        Delete(path);
                        return true;
                }
            }
            catch (Exception e) { Program.Log("Capture " + a + ": " + e.Message); ScreenCapture.Toast("Couldn't " + Label(a, null).ToLowerInvariant() + " that file"); }
            return false;
        }

        static void Share(string path)
        {
            Action fallback = () => CaptureCard.Show(path, true);
            if (!ShareSheet.On) { fallback(); return; }
            if (ui == null || ui.IsDisposed) { ui = new Control(); ui.CreateControl(); IntPtr h = ui.Handle; }
            ShareSheet.Show(ui, new[] { path }, message => { ScreenCapture.Toast(message); fallback(); });
        }

        static void Copy(string path, bool image, bool file)
        {
            var data = new DataObject();
            if (file) data.SetFileDropList(new StringCollection { path });
            Bitmap bmp = null;
            if (image && IsImage(path))
            {
                using (var stream = new MemoryStream(File.ReadAllBytes(path)))
                using (var src = Image.FromStream(stream)) bmp = new Bitmap(src);
                data.SetImage(bmp);
            }
            try { Clipboard.SetDataObject(data, true, 5, 80); ScreenCapture.Toast("Copied"); }
            finally { if (bmp != null) bmp.Dispose(); }
        }

        static void Delete(string path)
        {
            Sta(() =>
            {
                RecycleBin.Sent sent = RecycleBin.Delete(new[] { path }, System.Windows.Forms.Cursor.Position);
                if (sent == RecycleBin.Sent.Done) ScreenCapture.Toast("Moved to the Recycle Bin");
                else if (sent == RecycleBin.Sent.ForGood) ScreenCapture.Toast("Deleted for good");
            }, "Couldn't delete that file");
        }

        static void Sta(Action work, string failure)
        {
            var t = new Thread(() =>
            {
                try { work(); }
                catch (Exception e) { Program.Log(failure + ": " + e.Message); ScreenCapture.Toast(failure); }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.IsBackground = true;
            t.Start();
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern void SHParseDisplayName(string name, IntPtr context, out IntPtr pidl, uint attributes, out uint found);
        [DllImport("shell32.dll", PreserveSig = false)]
        static extern void SHOpenFolderAndSelectItems(IntPtr folder, uint count, IntPtr items, uint flags);

        static void ShowInFolder(string path)
        {
            IntPtr pidl; uint found;
            SHParseDisplayName(path, IntPtr.Zero, out pidl, 0, out found);
            try { SHOpenFolderAndSelectItems(pidl, 0, IntPtr.Zero, 0); }
            finally { Marshal.FreeCoTaskMem(pidl); }
        }



        static void OpenWith(string path)
        {
            MacOpenWith.Show(path);
        }

        // Line icon centred on (cx, cy), about 18 x 18 at s = 1.
        public static void Glyph(Graphics g, CaptureAction a, float cx, float cy, float s, Color c)
        {
            var state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TranslateTransform(cx, cy);
            g.ScaleTransform(s, s);
            using (var p = new Pen(c, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                switch (a)
                {
                    case CaptureAction.Trim: // scissors
                        g.DrawEllipse(p, -8, 2, 5, 5); g.DrawEllipse(p, 3, 2, 5, 5);
                        g.DrawLine(p, -4, 3, 5, -8); g.DrawLine(p, 4, 3, -5, -8);
                        break;
                    case CaptureAction.Open:
                        g.DrawLines(p, new[] { new PointF(-1, -6), new PointF(-7, -6), new PointF(-7, 7), new PointF(6, 7), new PointF(6, 1) });
                        g.DrawLine(p, -1, 1, 7, -7); g.DrawLines(p, new[] { new PointF(2, -7), new PointF(7, -7), new PointF(7, -2) });
                        break;
                    case CaptureAction.Folder:
                        g.DrawPolygon(p, new[] { new PointF(-8, -6), new PointF(-3, -6), new PointF(-1, -3), new PointF(8, -3), new PointF(8, 6), new PointF(-8, 6) });
                        break;
                    case CaptureAction.Share:
                    case CaptureAction.OpenWith:
                        g.DrawLines(p, new[] { new PointF(-3, -2), new PointF(-6, -2), new PointF(-6, 8), new PointF(6, 8), new PointF(6, -2), new PointF(3, -2) });
                        g.DrawLine(p, 0, 3, 0, -8); g.DrawLines(p, new[] { new PointF(-3.5f, -4.5f), new PointF(0, -8), new PointF(3.5f, -4.5f) });
                        break;
                    case CaptureAction.Copy:
                    case CaptureAction.CopyFile:
                    case CaptureAction.CopyImage:
                        g.DrawRectangle(p, -3, -3, 10, 11);
                        g.DrawLines(p, new[] { new PointF(-6, 4), new PointF(-7, 4), new PointF(-7, -8), new PointF(3, -8), new PointF(3, -6) });
                        break;
                    case CaptureAction.Delete:
                        g.DrawLine(p, -7, -5, 7, -5); g.DrawLines(p, new[] { new PointF(-2.5f, -5), new PointF(-2.5f, -8), new PointF(2.5f, -8), new PointF(2.5f, -5) });
                        g.DrawLines(p, new[] { new PointF(-5, -5), new PointF(-4, 8), new PointF(4, 8), new PointF(5, -5) });
                        break;
                    case CaptureAction.Back:
                        g.DrawLines(p, new[] { new PointF(2, -6), new PointF(-4, 0), new PointF(2, 6) });
                        break;
                }
            g.Restore(state);
        }

        public static Color Ink(CaptureAction a, string path) { return a == CaptureAction.Delete ? (Armed(path) ? Color.White : Color.FromArgb(255, 105, 97)) : Color.White; }
        public static Color Plate(CaptureAction a, string path, bool hot)
        {
            if (a == CaptureAction.Delete && Armed(path)) return Color.FromArgb(hot ? 255 : 235, 255, 59, 48);
            return Color.FromArgb(hot ? 70 : 32, 255, 255, 255);
        }
    }

}
