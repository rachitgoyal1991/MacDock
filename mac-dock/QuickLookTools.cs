// Quick Look's macOS extras: share, copy, show in folder, Get Info, print, move to the Recycle Bin, zoom keys, find,
// PDF page thumbnails, index sheet, slideshow, playback speed, subtitles, float on top and image markup.
// The file being previewed is never written to: markup saves a copy.

using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Printing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace MacDock
{
    sealed partial class QuickLookWindow
    {
        public static bool Tools { get { return SetCfg.GetBool("quicklook-tools", true); } }

        List<string> chosen;                 // several files selected together; arrows stay inside them
        bool tools2;
        readonly Rectangle[] extra = new Rectangle[5]; // share, markup, info, more, delete
        int clicked = -1;                    // menus open on release: a held button would close them at once
        bool rightDown;
        int hotExtra = -1;
        bool thumbs;                         // PDF page sidebar
        System.Windows.Forms.Timer slides;
        IndexSheet index;
        List<KeyValuePair<double[], string>> cues;
        bool subsOn;
        string cue = "";
        string found = "";
        int turns;                           // quarter turns of the view, clockwise

        int Side { get { return isPdf && thumbs ? P(110) : 0; } }
        int SubBand { get { return isVideo && subsOn && cues != null ? P(46) : 0; } }
        int MarkBand { get { return marking ? P(42) : 0; } }

        // ---------- motion: grow out of the source, cross-fade between items ----------
        internal Point Origin;
        bool swapped;
        internal void From(Point p, bool swap) { Origin = p; swapped = swap; }
        protected override Point PopOrigin { get { return Origin; } }
        protected override bool Swapping { get { return swapped; } }

        // Stays under its successor while that one fades in, then goes without an animation of its own.
        internal void Leave(QuickLookWindow next)
        {
            OnLeaving();
            var t = new System.Windows.Forms.Timer { Interval = (int)(170 * Math.Max(0, Motion.Scale)) + 1 };
            t.Tick += (s, e) => { t.Dispose(); if (!IsDisposed) Vanish(); };
            t.Start();
        }

        void InitTools()
        {
            tools2 = Tools;
            if (!tools2) return;
            if (isVideo) LoadSubtitles();
            if (isMedia && !isVideo) LoadWave();
            beat.Tick += (s, e) => SubTick();
        }

        // ---------- toolbar ----------
        void PaintExtra(Graphics g, Pen pen)
        {
            for (int i = 0; i < 5; i++) extra[i] = Rectangle.Empty;
            if (!tools2) return;
            int x = CanRotate ? P(82) : P(46);
            float u = P(1);
            for (int i = 0; i < 5; i++)
            {
                if (i == 1 && !CanMark) continue;
                extra[i] = new Rectangle(x, P(6), P(32), P(28)); x += P(36);
                float cx = extra[i].X + extra[i].Width / 2f, cy = extra[i].Y + extra[i].Height / 2f;
                if (i == 0) // square.and.arrow.up
                {
                    g.DrawLines(pen, new[] { new PointF(cx - 3 * u, cy - 2 * u), new PointF(cx - 6 * u, cy - 2 * u), new PointF(cx - 6 * u, cy + 8 * u), new PointF(cx + 6 * u, cy + 8 * u), new PointF(cx + 6 * u, cy - 2 * u), new PointF(cx + 3 * u, cy - 2 * u) });
                    g.DrawLine(pen, cx, cy + 2 * u, cx, cy - 8 * u);
                    g.DrawLines(pen, new[] { new PointF(cx - 3 * u, cy - 5 * u), new PointF(cx, cy - 8 * u), new PointF(cx + 3 * u, cy - 5 * u) });
                }
                else if (i == 1) // pencil.tip.crop.circle
                {
                    g.DrawEllipse(pen, cx - 8 * u, cy - 8 * u, 16 * u, 16 * u);
                    g.DrawLines(pen, new[] { new PointF(cx - 3 * u, cy + 7 * u), new PointF(cx - 3 * u, cy), new PointF(cx, cy - 4 * u), new PointF(cx + 3 * u, cy), new PointF(cx + 3 * u, cy + 7 * u) });
                }
                else if (i == 2) // info.circle
                {
                    g.DrawEllipse(pen, cx - 8 * u, cy - 8 * u, 16 * u, 16 * u);
                    g.DrawLine(pen, cx, cy - u, cx, cy + 4 * u); g.DrawLine(pen, cx, cy - 4.5f * u, cx, cy - 4 * u);
                }
                else if (i == 4) // trash, in red
                {
                    using (var red = new Pen(Color.FromArgb(255, 69, 58), pen.Width) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                    {
                        g.DrawLine(red, cx - 7 * u, cy - 5 * u, cx + 7 * u, cy - 5 * u);
                        g.DrawLines(red, new[] { new PointF(cx - 2.5f * u, cy - 5 * u), new PointF(cx - 2 * u, cy - 8 * u), new PointF(cx + 2 * u, cy - 8 * u), new PointF(cx + 2.5f * u, cy - 5 * u) });
                        g.DrawLines(red, new[] { new PointF(cx - 5.5f * u, cy - 5 * u), new PointF(cx - 4.5f * u, cy + 8 * u), new PointF(cx + 4.5f * u, cy + 8 * u), new PointF(cx + 5.5f * u, cy - 5 * u) });
                        g.DrawLine(red, cx - 2 * u, cy - 2 * u, cx - 1.6f * u, cy + 5 * u); g.DrawLine(red, cx + 2 * u, cy - 2 * u, cx + 1.6f * u, cy + 5 * u);
                    }
                }
                else // ellipsis.circle
                {
                    g.DrawEllipse(pen, cx - 8 * u, cy - 8 * u, 16 * u, 16 * u);
                    for (int d = -1; d <= 1; d++) g.DrawLine(pen, cx + d * 4 * u, cy, cx + d * 4 * u + 0.1f, cy);
                }
            }
        }

        void ExtraClick(int i)
        {
            Point under = PointToScreen(new Point(extra[i].X, Strip));
            if (i == 0) ShareIt();
            else if (i == 1) { if (marking) EndMark(); else StartMark(); }
            else if (i == 2) ShowInfo(under);
            else if (i == 3) ShowMore(under);
            else Bin();
        }

        void ShowMore(Point at)
        {
            var m = new List<MenuEntry>();
            m.Add(Row("Copy", CopyIt));
            m.Add(Row("Show in Folder", Reveal));
            m.Add(Row("Print…", CanPrint ? (Action)PrintIt : null));
            m.Add(Row("Get Info", () => ShowInfo(at)));
            if (CanRotate && !marking) { m.Add(MenuEntry.Sep()); m.Add(Row("Rotate Left", () => Turn(false))); m.Add(Row("Rotate Right", () => Turn(true))); }
            if (text != null || isPdf && pages.Count > 0) { m.Add(MenuEntry.Sep()); m.Add(Row("Find…", text != null ? (Action)Find : FindInPdf)); }
            if (CanMark && !marking) m.Add(Row("Markup", StartMark));
            if (isPdf && pages.Count > 1)
            {
                m.Add(MenuEntry.Sep());
                var t = Row("Page Thumbnails", () => { thumbs = !thumbs; ClampScroll(); Invalidate(); }); t.Checked = thumbs; m.Add(t);
                m.Add(Row("Go to Page…", GoToPage));
            }
            if (isMedia)
            {
                m.Add(MenuEntry.Sep());
                m.Add(Row("Trim…", length > 0 ? (Action)Trim : null));
                var speeds = new List<MenuEntry>();
                foreach (double v in new[] { 0.5, 1.0, 1.25, 1.5, 2.0 })
                {
                    double speed = v;
                    var r = Row(v + "×", () => media.SpeedRatio = speed); r.Checked = Math.Abs(media.SpeedRatio - v) < 0.01; speeds.Add(r);
                }
                m.Add(MenuEntry.Menu("Playback Speed", null, speeds));
                if (cues != null) { var r = Row("Subtitles", () => { subsOn = !subsOn; cue = ""; Arrange(); Invalidate(); }); r.Checked = subsOn; m.Add(r); }
            }
            m.Add(MenuEntry.Sep());
            if (Siblings().Count > 1) m.Add(Row("Index Sheet", ToggleIndex));
            if (IsStill(path) && Siblings().Count(IsStill) > 1) { var r = Row("Slideshow", ToggleSlides); r.Checked = slides != null; m.Add(r); }
            var top = Row("Float on Top", () => TopMost = !TopMost); top.Checked = TopMost; m.Add(top);
            m.Add(MenuEntry.Sep());
            var bin = Row("Move to Recycle Bin", Bin); bin.Icon = "trash"; m.Add(bin);
            ShowMenu(m, at);
        }

        bool ToolKeys(Keys k)
        {
            if (!tools2) return false;
            if (k == Keys.Escape && popup != null && !popup.IsDisposed) return true; // Esc closes the menu, not Quick Look
            if (trimming && k == Keys.Escape) { trimming = false; Invalidate(); return true; }
            if (index != null && (k == Keys.Escape || k == (Keys.Control | Keys.Return))) { ToggleIndex(); return true; }
            if (marking)
            {
                if (k == Keys.Escape || k == Keys.Space) { EndMark(); return true; }
                if (k == (Keys.Control | Keys.Z)) { Undo(); return true; }
                if (k == (Keys.Control | Keys.S)) { SaveCopy(); return true; }
                if (isPdf && (k == Keys.Left || k == Keys.Up)) MarkStep(-1);
                if (isPdf && (k == Keys.Right || k == Keys.Down)) MarkStep(1);
                return k == Keys.Left || k == Keys.Right || k == Keys.Up || k == Keys.Down || k == Keys.Enter || k == Keys.PageUp || k == Keys.PageDown;
            }
            if (k == (Keys.Control | Keys.C)) { if (text != null && text.SelectionLength > 0) text.Copy(); else CopyIt(); return true; }
            if (k == (Keys.Control | Keys.I)) { ShowInfo(PointToScreen(new Point(P(46), Strip))); return true; }
            if (k == (Keys.Control | Keys.P) && CanPrint) { PrintIt(); return true; }
            if (k == (Keys.Control | Keys.Delete) || k == Keys.Delete) { Bin(); return true; }
            if (k == (Keys.Control | Keys.F) && text != null) { Find(); return true; }
            if (k == (Keys.Control | Keys.F) && isPdf) { FindInPdf(); return true; }
            if (k == (Keys.Control | Keys.G) && hits.Count > 0) { hit = (hit + 1) % hits.Count; ShowHit(); return true; }
            if (k == (Keys.Control | Keys.Shift | Keys.R) && CanRotate) { Turn(true); return true; }
            if (k == (Keys.Control | Keys.Return)) { if (Siblings().Count > 1) ToggleIndex(); return true; }
            if (picture != null && !plain && !isPdf)
            {
                if (k == (Keys.Control | Keys.Oemplus) || k == (Keys.Control | Keys.Add)) { Zoom(zoom * 1.25f); return true; }
                if (k == (Keys.Control | Keys.OemMinus) || k == (Keys.Control | Keys.Subtract)) { Zoom(zoom / 1.25f); return true; }
                if (k == (Keys.Control | Keys.D0) || k == (Keys.Control | Keys.NumPad0)) { Zoom(1); return true; }
            }
            return false;
        }

        void Zoom(float to) { if (feel != null) feel.Stop(); smartGlide = false; zoom = Math.Max(1, Math.Min(8, to)); if (zoom == 1) pan = PointF.Empty; Invalidate(); }

        void Turn(bool right)
        {
            picture.RotateFlip(right ? RotateFlipType.Rotate90FlipNone : RotateFlipType.Rotate270FlipNone); // the view only
            turns = (turns + (right ? 1 : 3)) % 4;
            Invalidate();
        }

        // ---------- file actions ----------
        void Toast(string s) { ScreenCapture.Toast(s); }

        void ShareIt()
        {
            if (!File.Exists(path)) { CopyIt(); return; }
            if (!ShareSheet.On) { CopyIt(); return; }
            ShareSheet.Show(this, new[] { path }, message => { Toast(message); });
        }

        void CopyIt()
        {
            try
            {
                var data = new DataObject();
                data.SetFileDropList(new StringCollection { path });
                if (picture != null && !plain) data.SetImage(picture);
                Clipboard.SetDataObject(data, true, 5, 80);
                Toast("Copied");
            }
            catch (Exception ex) { Program.Log(ex); Toast("Couldn't copy that"); }
        }

        void Reveal()
        {
            try { System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + path + "\""); Close(); }
            catch (Exception ex) { Program.Log(ex); }
        }

        void Bin()
        {
            bool folder = Directory.Exists(path);
            if (!folder && !File.Exists(path)) return;
            if (MacSheet.Show(this, "Move to the Recycle Bin?", "“" + Text + "” will be moved to the Recycle Bin.", "Move to Bin", null, true) == null) return;
            string doomed = path;
            StopMedia();
            if (media != null) media.Source = null;
            Close();
            var t = new Thread(() =>
            {
                Thread.Sleep(600); // the player lets go of the file
                RecycleBin.Delete(new[] { doomed }, Cursor.Position);
            }) { IsBackground = true };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        // ---------- Get Info ----------
        void ShowInfo(Point at)
        {
            var m = new List<MenuEntry>();
            Action<string, string> line = (k, v) => { if (!string.IsNullOrEmpty(v)) m.Add(MenuEntry.Item(k + ": " + v, null, null)); };
            try
            {
                line("Name", Text);
                var f = new FileInfo(path);
                if (f.Exists) line("Size", SizeText(f.Length));
                FileSystemInfo i = f.Exists ? (FileSystemInfo)f : new DirectoryInfo(path);
                line("Kind", f.Exists ? (f.Extension.TrimStart('.').ToUpperInvariant() + " file") : "Folder");
                line("Created", i.CreationTime.ToString("g"));
                line("Modified", i.LastWriteTime.ToString("g"));
                if (picture != null && !plain && !isPdf) line("Dimensions", Prop("System.Image.Dimensions") ?? picture.Width + " × " + picture.Height);
                if (isPdf) line("Pages", pages.Count + (pages.Count >= 30 ? "+" : ""));
                if (isMedia)
                {
                    if (length > 0) line("Duration", Clock(length));
                    if (isVideo && media.NaturalVideoWidth > 0) line("Dimensions", media.NaturalVideoWidth + " × " + media.NaturalVideoHeight);
                    line("Codec", string.Join(", ", new[] { Prop("System.Video.Compression"), Prop("System.Audio.Format") }.Where(x => x != null && x.Length < 24)));
                }
            }
            catch (Exception ex) { Program.Log(ex); }
            ShowMenu(m, at);
        }

        string Prop(string name)
        {
            try
            {
                Func<object, string, object[], object> call = (o, n, a) => o.GetType().InvokeMember(n, BindingFlags.InvokeMethod, null, o, a);
                object shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
                object dir = call(shell, "NameSpace", new object[] { Path.GetDirectoryName(path) });
                object item = call(dir, "ParseName", new object[] { Path.GetFileName(path) });
                string s = call(item, "ExtendedProperty", new object[] { name }) as string;
                return string.IsNullOrEmpty(s) ? null : s.Trim('‎', '‏', ' ');
            }
            catch (Exception ex) { Program.Log(ex); return null; }
        }

        // ---------- find and pages ----------
        void Find()
        {
            string want = MacSheet.Show(this, "Find", "", "Find Next", found);
            if (string.IsNullOrEmpty(want)) return;
            int from = want == found ? text.SelectionStart + text.SelectionLength : 0;
            found = want;
            int at = text.Text.IndexOf(want, Math.Min(from, text.TextLength), StringComparison.CurrentCultureIgnoreCase);
            if (at < 0) at = text.Text.IndexOf(want, StringComparison.CurrentCultureIgnoreCase);
            if (at < 0) { Toast("Not found"); return; }
            text.HideSelection = false;
            text.Select(at, want.Length);
            text.ScrollToCaret();
        }

        float PageTop(int n)
        {
            float y = 0;
            for (int i = 0; i < n && i < pages.Count; i++) y += PageHeight(pages[i]) + P(12);
            return y;
        }

        int PageNow()
        {
            int n = 0;
            while (n + 1 < pages.Count && PageTop(n + 1) <= scroll + ClientSize.Height / 3f) n++;
            return n;
        }

        void GoToPage()
        {
            string s = MacSheet.Show(this, "Go to Page", "1 to " + pages.Count, "Go", (PageNow() + 1).ToString());
            int n;
            if (s == null || !int.TryParse(s, out n)) return;
            scroll = PageTop(Math.Max(1, Math.Min(pages.Count, n)) - 1); ClampScroll(); Invalidate();
        }

        Rectangle ThumbAt(int i)
        {
            int first = Math.Max(0, PageNow() - 2);
            return new Rectangle(P(16), Strip + P(8) + (i - first) * P(122), Side - P(32), P(106));
        }

        void PaintPdfTools(Graphics g)
        {
            if (!tools2 || pages.Count == 0) return;
            if (thumbs)
            {
                using (var b = new SolidBrush(BackColor)) g.FillRectangle(b, 0, Strip, Side, ClientSize.Height - Strip);
                int now = PageNow();
                for (int i = Math.Max(0, now - 2); i < pages.Count; i++)
                {
                    Rectangle r = ThumbAt(i);
                    if (r.Y > ClientSize.Height) break;
                    Fit(g, pages[i], r, true);
                    if (i == now) using (var pen = new Pen(Accent, 2f * S)) g.DrawRectangle(pen, r);
                    Say(g, (i + 1).ToString(), new Rectangle(r.X, r.Bottom + P(1), r.Width, P(14)), Typography.Secondary(), Ink);
                }
            }
            if (pages.Count < 2) return;
            var pill = new Rectangle(Side + (ClientSize.Width - Side) / 2 - P(64), ClientSize.Height - P(34), P(128), P(24));
            using (GraphicsPath p = Round(pill, P(12))) using (var b = new SolidBrush(Color.FromArgb(150, 0, 0, 0))) g.FillPath(b, p);
            Say(g, "Page " + (PageNow() + 1) + " of " + pages.Count, new Rectangle(pill.X, pill.Y + P(4), pill.Width, P(18)), Typography.Secondary(), Color.White);
        }

        // ---------- several items ----------
        List<string> Siblings()
        {
            if (chosen != null && chosen.Count > 1) return chosen;
            var all = new List<string>();
            try
            {
                string dir = Path.GetDirectoryName(path.TrimEnd('\\'));
                if (dir == null) return all;
                foreach (FileSystemInfo i in new DirectoryInfo(dir).GetFileSystemInfos())
                    if ((i.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0) all.Add(i.FullName);
                all.Sort(StringComparer.CurrentCultureIgnoreCase);
            }
            catch (Exception ex) { Program.Log(ex); }
            return all;
        }

        static bool IsStill(string f)
        {
            string x = Path.GetExtension(f).ToLowerInvariant();
            return x != ".svg" && x != ".gif" && Array.IndexOf(images, x) >= 0;
        }

        void ToggleIndex()
        {
            if (index != null) { Controls.Remove(index); index.Dispose(); index = null; Focus(); Invalidate(); return; }
            if (media != null && playing) TogglePlay();
            var list = Siblings().Take(200).ToList();
            var keep = chosen;
            index = new IndexSheet(list, path, S, BackColor, Ink, f => IsStill(f) ? LoadPicture(f, 192) : ShellIcons.Thumbnail(f, 192), file => BeginInvoke((Action)(() => QuickLook.Show(file, keep))));
            index.SetBounds(0, Strip, ClientSize.Width, ClientSize.Height - Strip);
            Controls.Add(index);
            index.BringToFront();
        }

        void ToggleSlides()
        {
            if (slides != null) { slides.Dispose(); slides = null; return; }
            slides = new System.Windows.Forms.Timer { Interval = 3000 };
            slides.Tick += (s, e) =>
            {
                if (marking || index != null) return;
                var list = Siblings().Where(IsStill).ToList();
                if (list.Count < 2) return;
                string next = list[(list.FindIndex(x => string.Equals(x, path, StringComparison.OrdinalIgnoreCase)) + 1) % list.Count];
                try
                {
                    Bitmap b = LoadPicture(next);
                    if (picture != null) picture.Dispose();
                    picture = b; path = next; Text = Path.GetFileName(next); openLabel = null; turns = 0; Zoom(1);
                }
                catch (Exception ex) { Program.Log(ex); slides.Stop(); }
            };
            slides.Start();
        }

        // ---------- subtitles: an .srt or .vtt with the video's name ----------
        void LoadSubtitles()
        {
            try
            {
                string file = new[] { ".srt", ".vtt" }.Select(x => Path.ChangeExtension(path, x)).FirstOrDefault(File.Exists);
                if (file == null || new FileInfo(file).Length > 2000000) return;
                var found2 = new List<KeyValuePair<double[], string>>();
                foreach (string block in Regex.Split(File.ReadAllText(file).Replace("\r", ""), "\n\n+"))
                {
                    Match m = Regex.Match(block, @"(?:(\d+):)?(\d\d):(\d\d)[,.](\d{3})\s*-->\s*(?:(\d+):)?(\d\d):(\d\d)[,.](\d{3})[^\n]*\n([\s\S]+)");
                    if (!m.Success) continue;
                    Func<int, double> at2 = i => (m.Groups[i].Success ? int.Parse(m.Groups[i].Value) * 3600 : 0) + int.Parse(m.Groups[i + 1].Value) * 60 + int.Parse(m.Groups[i + 2].Value) + int.Parse(m.Groups[i + 3].Value) / 1000.0;
                    found2.Add(new KeyValuePair<double[], string>(new[] { at2(1), at2(5) }, Regex.Replace(m.Groups[9].Value, "<[^>]+>", "").Trim()));
                }
                if (found2.Count > 0) { cues = found2; subsOn = true; }
            }
            catch (Exception ex) { Program.Log(ex); }
        }

        void SubTick()
        {
            if (SubBand == 0) return;
            double now = media.Position.TotalSeconds;
            string say = cues.Where(c => now >= c.Key[0] && now <= c.Key[1]).Select(c => c.Value).FirstOrDefault() ?? "";
            if (say == cue) return;
            cue = say; Invalidate(SubRect());
        }

        Rectangle SubRect() { return new Rectangle(0, ClientSize.Height - P(56) - SubBand, ClientSize.Width, SubBand); }

        void PaintSubs(Graphics g)
        {
            if (SubBand == 0 || cue.Length == 0) return;
            Say(g, cue, new Rectangle(P(16), SubRect().Y + P(4), ClientSize.Width - P(32), SubBand - P(4)), Typography.Body(), Ink);
        }

        // ---------- print ----------
        bool CanPrint { get { return text != null || pages.Count > 0 || picture != null && !plain; } }

        void PrintIt()
        {
            try
            {
                var doc = new PrintDocument { DocumentName = Text, PrintController = new StandardPrintController() };
                if (MacSheet.Show(this, "Print “" + Text + "”?", "Printer: " + doc.PrinterSettings.PrinterName, "Print") == null) return;
                int page = 0, from = 0;
                string body = text == null ? null : text.Text;
                var font = text == null ? null : (Font)Typography.Body().Clone();
                var sheets = isPdf ? pages.Select(p => (Bitmap)p.Clone()).ToList() : picture != null && text == null ? new List<Bitmap> { (Bitmap)picture.Clone() } : null;
                doc.PrintPage += (s, e) =>
                {
                    Rectangle a = e.MarginBounds;
                    if (sheets != null)
                    {
                        Fit(e.Graphics, sheets[page], a, true);
                        e.HasMorePages = ++page < sheets.Count;
                        return;
                    }
                    int chars, lines;
                    string rest = body.Substring(from);
                    e.Graphics.MeasureString(rest, font, a.Size, StringFormat.GenericTypographic, out chars, out lines);
                    e.Graphics.DrawString(rest.Substring(0, chars), font, Brushes.Black, a, StringFormat.GenericTypographic);
                    from += chars;
                    e.HasMorePages = chars > 0 && from < body.Length;
                };
                doc.EndPrint += (s, e) => { if (font != null) font.Dispose(); if (sheets != null) foreach (var b in sheets) b.Dispose(); };
                doc.Print();
                Toast("Sent to the printer");
            }
            catch (Exception ex) { Program.Log(ex); Toast("Couldn't print that"); }
        }

        // ---------- markup (pictures) ----------
        sealed class Mark { public int Kind; public Color Color; public List<PointF[]> Strokes; public List<PointF> Points = new List<PointF>(); public string Words; }
        static readonly string[] markTools = { "Draw", "Arrow", "Box", "Oval", "Text", "Crop", "Sign" };
        static readonly Color[] inks = { Color.FromArgb(255, 59, 48), Color.FromArgb(255, 204, 0), Color.FromArgb(52, 199, 89), Color.FromArgb(10, 132, 255), Color.Black, Color.White };
        bool marking, drawing;
        int markTool, markInk;
        readonly List<Mark> marks = new List<Mark>();
        RectangleF crop;                     // in picture pixels; empty = whole picture
        bool dirty;
        readonly Rectangle[] bar = new Rectangle[16]; // 7 tools, 6 colours, undo, save, done

        bool CanMark { get { return isPdf ? pages.Count > 0 : CanRotate; } }

        void StartMark()
        {
            if (slides != null) ToggleSlides();
            marking = true; Zoom(1);
            if (isPdf) { pageMarks.Clear(); OpenPage(PageNow()); }
        }

        void EndMark()
        {
            if (dirty && MacSheet.Show(this, "Discard your markup?", "It has not been saved to a copy.", "Discard", null, true) == null) return;
            marking = drawing = false; dirty = false; marks.Clear(); crop = RectangleF.Empty; pageMarks.Clear();
            if (isPdf) picture = null; // it was one of the pages
            Invalidate();
        }

        void Undo()
        {
            if (marks.Count > 0) marks.RemoveAt(marks.Count - 1);
            else crop = RectangleF.Empty;
            dirty = marks.Count > 0 || !crop.IsEmpty || isPdf && pageMarks.Any(x => x.Key != markPage && (x.Value.Key.Count > 0 || !x.Value.Value.IsEmpty)); Invalidate();
        }

        RectangleF PictureRect()
        {
            float aw = ClientSize.Width, ah = ClientSize.Height - Strip - MarkBand;
            float k = Math.Min(aw / picture.Width, ah / picture.Height);
            return new RectangleF((aw - picture.Width * k) / 2, Strip + MarkBand + (ah - picture.Height * k) / 2, picture.Width * k, picture.Height * k);
        }

        PointF ToPicture(Point p)
        {
            RectangleF r = PictureRect();
            return new PointF(Math.Max(0, Math.Min(picture.Width, (p.X - r.X) * picture.Width / r.Width)), Math.Max(0, Math.Min(picture.Height, (p.Y - r.Y) * picture.Height / r.Height)));
        }

        static RectangleF Between(PointF a, PointF b) { return new RectangleF(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y)); }

        // marks are drawn in picture pixels, so the screen and the saved copy match
        static void DrawMarks(Graphics g, IEnumerable<Mark> list, float width)
        {
            float line = Math.Max(2, width / 220f);
            foreach (Mark m in list)
                using (var pen = new Pen(m.Color, line) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                {
                    PointF a = m.Points[0], b = m.Points[m.Points.Count - 1];
                    if (m.Kind == 0 && m.Points.Count > 1) g.DrawLines(pen, m.Points.ToArray());
                    else if (m.Kind == 1)
                    {
                        g.DrawLine(pen, a, b);
                        double d = Math.Atan2(b.Y - a.Y, b.X - a.X);
                        foreach (double side in new[] { 2.6, -2.6 }) g.DrawLine(pen, b, new PointF(b.X + (float)Math.Cos(d + side) * line * 5, b.Y + (float)Math.Sin(d + side) * line * 5));
                    }
                    else if (m.Kind == 2) { RectangleF r = Between(a, b); g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height); }
                    else if (m.Kind == 3) g.DrawEllipse(pen, Between(a, b));
                    else if (m.Kind == 6)
                    {
                        RectangleF r = Between(a, b);
                        foreach (PointF[] stroke in m.Strokes) g.DrawLines(pen, stroke.Select(p => new PointF(r.X + p.X * r.Width, r.Y + p.Y * r.Height)).ToArray());
                    }
                    else if (m.Kind == 4)
                    {
                        var state = g.Save();
                        float k = Math.Max(1, width / 600f);
                        g.TranslateTransform(a.X, a.Y); g.ScaleTransform(k, k);
                        string safe = Typography.Safe(m.Words);
                        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                        using (var brush = new SolidBrush(m.Color)) g.DrawString(safe, Typography.FontFor(Typography.Text(18f), safe), brush, 0, 0);
                        g.Restore(state);
                    }
                }
        }

        void PaintMarkup(Graphics g)
        {
            if (!marking) return;
            RectangleF r = PictureRect();
            var state = g.Save();
            g.TranslateTransform(r.X, r.Y); g.ScaleTransform(r.Width / picture.Width, r.Height / picture.Height);
            DrawMarks(g, marks, picture.Width);
            if (!crop.IsEmpty)
            {
                using (var outside = new Region(new RectangleF(0, 0, picture.Width, picture.Height)))
                using (var shade = new SolidBrush(Color.FromArgb(130, 0, 0, 0))) { outside.Exclude(crop); g.FillRegion(shade, outside); }
            }
            g.Restore(state);

            using (var b = new SolidBrush(BackColor)) g.FillRectangle(b, 0, Strip, ClientSize.Width, MarkBand);
            int n = 16;
            var wide = new int[n];
            for (int i = 0; i < n; i++) wide[i] = i >= 7 && i < 13 ? P(20) : TextRenderer.MeasureText(MarkLabel(i), Typography.Secondary()).Width + P(8);
            float unit = Math.Min(1f, (ClientSize.Width - P(16)) / (float)wide.Sum());
            int x = P(8);
            for (int i = 0; i < n; i++)
            {
                int w = (int)(wide[i] * unit);
                bar[i] = new Rectangle(x, Strip + P(7), w, P(28)); x += w;
                if (i >= 7 && i < 13)
                {
                    int d = Math.Min(w - P(4), P(16));
                    var dot = new Rectangle(bar[i].X + (w - d) / 2, bar[i].Y + (bar[i].Height - d) / 2, d, d);
                    using (var fill = new SolidBrush(inks[i - 7])) g.FillEllipse(fill, dot);
                    using (var edge = new Pen(i - 7 == markInk ? Accent : Color.FromArgb(120, 128, 128, 128), (i - 7 == markInk ? 2.5f : 1f) * S)) g.DrawEllipse(edge, dot);
                    continue;
                }
                if (i == markTool) using (GraphicsPath p = Round(bar[i], P(8))) using (var fill = new SolidBrush(Color.FromArgb(60, Accent))) g.FillPath(fill, p);
                Say(g, MarkLabel(i), new Rectangle(bar[i].X, bar[i].Y + P(5), w, P(22)), Typography.Secondary(), i == 14 ? Accent : Ink);
            }
        }

        static string MarkLabel(int i) { return i < 7 ? markTools[i] : i == 13 ? "Undo" : i == 14 ? "Save" : "Done"; }

        bool MarkDown(Point at)
        {
            for (int i = 0; i < bar.Length; i++)
            {
                if (!bar[i].Contains(at)) continue;
                if (i == 6) { if (NeedSignature(markTool == 6)) markTool = 6; }
                else if (i < 7) markTool = i;
                else if (i < 13) markInk = i - 7;
                else if (i == 13) Undo();
                else if (i == 14) SaveCopy();
                else EndMark();
                Invalidate(); return true;
            }
            if (!PictureRect().Contains(at)) return true;
            PointF p = ToPicture(at);
            var m = new Mark { Kind = markTool, Color = inks[markInk] };
            m.Points.Add(p);
            if (markTool == 6) m.Strokes = signature;
            if (markTool == 4)
            {
                m.Words = MacSheet.Show(this, "Add Text", "", "Add", "");
                if (!string.IsNullOrEmpty(m.Words)) { marks.Add(m); dirty = true; }
            }
            else { drawing = true; if (markTool == 5) crop = new RectangleF(p, SizeF.Empty); else marks.Add(m); anchor = p; }
            Invalidate();
            return true;
        }

        PointF anchor;

        void MarkMove(Point at)
        {
            if (!drawing) return;
            PointF p = ToPicture(at);
            if (markTool == 5) crop = Between(anchor, p);
            else
            {
                var m = marks[marks.Count - 1];
                PointF q = p;
                if (m.Kind == 6) q = new PointF(p.X, anchor.Y + Math.Abs(p.X - anchor.X) / signatureRatio); // keeps the signature's shape
                if (m.Kind != 0 && m.Points.Count > 1) m.Points[1] = q; else m.Points.Add(q);
            }
            dirty = true; Invalidate();
        }

        void MarkUp()
        {
            if (!drawing) return;
            drawing = false;
            if (markTool == 5) { if (crop.Width < 8 || crop.Height < 8) crop = RectangleF.Empty; }
            else if (marks.Count > 0 && marks[marks.Count - 1].Points.Count < 2) marks.RemoveAt(marks.Count - 1);
            Invalidate();
        }

        // Full resolution, next to the original, never over an existing file.
        void SaveCopy()
        {
            try
            {
                if (isPdf) { SavePdfCopy(); return; }
                string dir = Path.GetDirectoryName(path), stem = Path.GetFileNameWithoutExtension(path);
                bool jpg = path.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase);
                string ext = jpg ? ".jpg" : ".png", to = Path.Combine(dir, stem + " (markup)" + ext);
                for (int i = 2; File.Exists(to); i++) to = Path.Combine(dir, stem + " (markup " + i + ")" + ext);
                using (Bitmap full = LoadPicture(path, 12000))
                {
                    if (turns != 0) full.RotateFlip(turns == 1 ? RotateFlipType.Rotate90FlipNone : turns == 2 ? RotateFlipType.Rotate180FlipNone : RotateFlipType.Rotate270FlipNone);
                    float k = full.Width / (float)picture.Width;
                    using (var g = Graphics.FromImage(full))
                    {
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        g.ScaleTransform(k, k);
                        DrawMarks(g, marks, picture.Width);
                    }
                    var cut = new Rectangle(0, 0, full.Width, full.Height);
                    if (!crop.IsEmpty) cut.Intersect(Rectangle.Round(new RectangleF(crop.X * k, crop.Y * k, crop.Width * k, crop.Height * k)));
                    using (Bitmap made = full.Clone(cut, PixelFormat.Format32bppArgb))
                    using (var s = new FileStream(to, FileMode.CreateNew)) made.Save(s, jpg ? ImageFormat.Jpeg : ImageFormat.Png);
                }
                dirty = false;
                Toast("Saved " + Path.GetFileName(to));
            }
            catch (Exception ex) { Program.Log(ex); Toast("Couldn't save a copy"); }
        }

        void StopTools()
        {
            if (slides != null) slides.Dispose();
        }
    }

    // The grid of every item, like Quick Look's index sheet.
    sealed class IndexSheet : Control
    {
        readonly List<string> files;
        readonly string current;
        readonly float s;
        readonly Color ink;
        readonly Action<string> open;
        readonly Func<string, Bitmap> load;
        readonly Bitmap[] shots;
        int scroll, hover = -1;
        SmoothScroll smooth;
        volatile bool gone;

        int P(float v) { return (int)Math.Round(v * s); }

        public IndexSheet(List<string> files, string current, float scale, Color back, Color ink, Func<string, Bitmap> load, Action<string> open)
        {
            this.files = files; this.current = current; s = scale; this.ink = ink; this.load = load; this.open = open;
            BackColor = back;
            shots = new Bitmap[files.Count];
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false); // keys stay with the window
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            var t = new Thread(() =>
            {
                for (int i = 0; i < files.Count && !gone; i++)
                {
                    try
                    {
                        Bitmap b = load(files[i]);
                        if (b == null) continue;
                        int at = i;
                        BeginInvoke((Action)(() => { shots[at] = b; Invalidate(); }));
                    }
                    catch (Exception ex) { Program.Log(ex); }
                }
            }) { IsBackground = true };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        int Columns { get { return Math.Max(1, (Width - P(16)) / P(128)); } }
        Rectangle Cell(int i) { int left = (Width - Columns * P(128)) / 2; return new Rectangle(left + i % Columns * P(128), P(8) + i / Columns * P(128) - scroll, P(128), P(128)); }
        int At(Point p) { for (int i = 0; i < files.Count; i++) if (Cell(i).Contains(p)) return i; return -1; }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            for (int i = 0; i < files.Count; i++)
            {
                Rectangle c = Cell(i);
                if (c.Bottom < 0 || c.Y > Height) continue;
                bool mine = string.Equals(files[i], current, StringComparison.OrdinalIgnoreCase);
                if (mine || i == hover)
                    using (GraphicsPath p = Layered.RoundedRect(Rectangle.Inflate(c, -P(4), -P(4)), P(10)))
                    using (var b = new SolidBrush(mine ? Color.FromArgb(70, 10, 132, 255) : Color.FromArgb(30, 128, 128, 128))) g.FillPath(b, p);
                if (shots[i] != null)
                {
                    float k = Math.Min(P(96) / (float)shots[i].Width, P(80) / (float)shots[i].Height);
                    float w = shots[i].Width * k, h = shots[i].Height * k;
                    g.DrawImage(shots[i], c.X + (c.Width - w) / 2, c.Y + P(12) + (P(80) - h) / 2, w, h);
                }
                string name = Typography.Safe(Path.GetFileName(files[i]));
                TextRenderer.DrawText(g, name, Typography.FontFor(Typography.Secondary(), name), new Rectangle(c.X + P(8), c.Y + P(96), c.Width - P(16), P(28)), ink, TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            int all = P(16) + (files.Count + Columns - 1) / Columns * P(128);
            (smooth ?? (smooth = new SmoothScroll(this, () => scroll, v => scroll = (int)Math.Round(v), () => P(16) + (files.Count + Columns - 1) / Columns * P(128) - Height, () => Height, Invalidate))).Wheel(e.Delta, 1);
        }

        protected override void OnMouseMove(MouseEventArgs e) { int h = At(e.Location); if (h != hover) { hover = h; Invalidate(); } }
        protected override void OnMouseLeave(EventArgs e) { hover = -1; Invalidate(); }
        protected override void OnMouseUp(MouseEventArgs e) { int i = At(e.Location); if (i >= 0 && e.Button == MouseButtons.Left) open(files[i]); }

        protected override void Dispose(bool disposing)
        {
            gone = true;
            if (disposing) foreach (Bitmap b in shots) if (b != null) b.Dispose();
            base.Dispose(disposing);
        }
    }
}
