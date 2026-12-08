// Settings > Wallpaper > Aerial video wallpapers (Aerial.cs). Off until switched on.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace MacDock
{
    sealed partial class SettingsForm
    {
        static int aerialCategory, aerialTime, aerialShown = 12;
        System.Windows.Forms.Timer aerialTick;
        SetWallGrid aerialGrid;
        List<Aerial.Clip> aerialTiles;

        void AerialSection()
        {
            Head("Aerial video wallpapers");
            SetCard c = NewCard();
            Toggle(c, "Aerial", Aerial.Wanted, v =>
            {
                SetCfg.SetBool("wallpaper-aerial", v);
                if (!v) { Aerial.PauseAll(); ApplyWallpaper(() => !Wallpapers.On || !Wallpapers.IsAerial || Wallpapers.Disable()); }
                else BeginInvoke((Action)RebuildWallpaper);
            });
            if (!Aerial.Wanted) { Note("4K aerial videos from Apple, Amazon and two creators. Off: nothing is contacted."); return; }
            WatchAerial();
            PickerRow(c, "Category", Aerial.Categories, aerialCategory, i => { aerialCategory = i; aerialShown = 12; OnUi(RebuildWallpaper); return true; }, "");
            PickerRow(c, "Time of day", Aerial.Times, aerialTime, i => { aerialTime = i; aerialShown = 12; OnUi(RebuildWallpaper); return true; }, "");
            string[] caps = Array.ConvertAll(Aerial.CapsGb, g => g + " GB");
            PickerRow(c, "Storage limit", caps, Math.Max(0, Array.IndexOf(Aerial.CapsGb, Aerial.CapGb)), i => { SetCfg.Set("wallpaper-aerial-cap", Aerial.CapsGb[i].ToString(), false); OnUi(RebuildWallpaper); return true; }, "");
            Info(c, "Storage used", Size(Aerial.Used));
            Toggle(c, "Memory saver", Aerial.MemorySaver, v => { SetCfg.SetBool("wallpaper-aerial-saver", v); ApplyWallpaper(() => { Wallpapers.Sync(); return true; }); });
            Note("Plays a 2K copy (downloaded once) instead of 4K: far less memory, slightly softer picture.");

            // downloaded clips first, so they are never hidden behind "More"
            var all = Aerial.All.Where(a => !a.Legacy || a.Now != Aerial.State.None).ToList();
            var list = all.Where(a => (aerialCategory == 0 || a.Category == Aerial.Categories[aerialCategory]) && (aerialTime == 0 || a.Time == Aerial.Times[aerialTime]))
                .OrderByDescending(a => a.Now == Aerial.State.Ready).ToList();
            Note(list.Count + " of " + all.Count + " clips in 4K, up to about 1 GB each.");
            var shown = list.GetRange(0, Math.Min(aerialShown, list.Count));
            var grid = new SetWallGrid();
            grid.Tag = "grid";
            foreach (Aerial.Clip a in shown) grid.Cells.Add(new SetWallGrid.Cell { Title = a.Name, Thumb = AerialThumb(a), Badge = WallBadge.Of(a) });
            grid.Selected = Wallpapers.On ? shown.FindIndex(a => a.Now == Aerial.State.Ready && Wallpapers.UsingFile(Aerial.PathOf(a))) : -1;
            grid.Asked += (n, at) => ClipMenu(at, shown[n]);
            // one click: a downloaded clip is applied; otherwise it downloads, and a second click pauses it
            grid.Picked += i => BeginInvoke((Action)(() =>
            {
                var a = shown[i];
                if (a.Now == Aerial.State.Ready) ApplyWallpaper(() => Wallpapers.UseAerial(a));
                else
                {
                    if (a.Now == Aerial.State.Queued || a.Now == Aerial.State.Downloading) Aerial.Pause(a); else Aerial.Start(a);
                    RebuildWallpaper();
                }
            }));
            Add(grid);
            aerialGrid = grid; aerialTiles = shown;
            var failed = shown.FirstOrDefault(a => a.Error != null);
            if (failed != null) Note(failed.Name + ": " + failed.Error);
            if (list.Count > shown.Count) Link(NewCard(), "More", (list.Count - shown.Count) + " left", () => { aerialShown += 12; RebuildWallpaper(); });
        }

        static string Size(long bytes) { return bytes < 1073741824L ? (bytes / 1048576) + " MB" : (bytes / 1073741824.0).ToString("0.0") + " GB"; }

        // Live progress and a rebuild when a clip changes state, only while this page exists.
        void WatchAerial()
        {
            if (aerialTick != null) return;
            bool stale = false; // rebuilt on a tick that finds the page at rest, never in the middle of a scroll
            Action changed = () => OnUi(() => stale = true);
            Aerial.Changed += changed;
            aerialTick = new System.Windows.Forms.Timer { Interval = 500 };
            aerialTick.Tick += (s, e) =>
            {
                if (current != "wallpaper-aerial") { stale = false; return; }
                if (stale && !Scrolling) { stale = false; RebuildWallpaper(); return; }
                if (aerialGrid == null || aerialGrid.IsDisposed) return;
                for (int i = 0; i < aerialTiles.Count && i < aerialGrid.Cells.Count; i++)
                {
                    var cell = aerialGrid.Cells[i];
                    int badge = WallBadge.Of(aerialTiles[i]);
                    Bitmap thumb = AerialThumb(aerialTiles[i]); // a preview may have arrived
                    if (cell.Badge != badge || cell.Thumb != thumb) { cell.Badge = badge; cell.Thumb = thumb; aerialGrid.Invalidate(); }
                }
            };
            aerialTick.Start();
            Disposed += (s, e) => { Aerial.Changed -= changed; aerialTick.Dispose(); };
        }

        // The clip's first frame, else its preview picture, else a plate with its category's symbol; the source's name
        // in the corner.
        static Bitmap AerialThumb(Aerial.Clip a)
        {
            string picture = a.Now == Aerial.State.Ready && System.IO.File.Exists(Aerial.Still(a)) ? Aerial.Still(a)
                : System.IO.File.Exists(Aerial.Preview(a)) ? Aerial.Preview(a) : null;
            if (picture == null) Aerial.LoadPreview(a);
            string key = "aerial|" + a.File + "|" + picture;
            Bitmap b;
            lock (thumbs) if (thumbs.TryGetValue(key, out b)) return b;
            b = new Bitmap(328, 206);
            bool drawn = false;
            using (var g = Graphics.FromImage(b))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                if (picture != null)
                    try
                    {
                        using (var src = new Bitmap(picture))
                        {
                            // fill the tile, trimming the longer side
                            float w = Math.Min(src.Width, src.Height * 328f / 206), h = w * 206 / 328;
                            g.DrawImage(src, new RectangleF(0, 0, b.Width, b.Height), new RectangleF((src.Width - w) / 2, (src.Height - h) / 2, w, h), GraphicsUnit.Pixel);
                        }
                        drawn = true;
                    }
                    catch (Exception ex) { Program.Log(ex); }
                if (!drawn)
                {
                    Color top = a.Time == "night" ? Color.FromArgb(28, 32, 62) : a.Time == "sunset" ? Color.FromArgb(214, 112, 82) : Color.FromArgb(84, 146, 210);
                    using (var fill = new LinearGradientBrush(new Rectangle(0, 0, b.Width, b.Height), top, Color.FromArgb(24, 34, 48), 90f)) g.FillRectangle(fill, 0, 0, b.Width, b.Height);
                    Symbol(g, a.Category, b.Width / 2f, b.Height / 2f);
                }
                Font font = Typography.Text(13f, Weight.Semibold);
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                SizeF size = g.MeasureString(a.Source, font);
                var plate = new RectangleF(10, b.Height - size.Height - 16, size.Width + 14, size.Height + 6);
                using (var path = SetUi.Round(plate, plate.Height / 2))
                using (var shade = new SolidBrush(Color.FromArgb(150, 0, 0, 0))) g.FillPath(shade, path);
                g.DrawStringAA(a.Source, font, Brushes.White, plate.X + 7, plate.Y + 3);
            }
            if (drawn || picture == null) lock (thumbs) thumbs[key] = b; // a picture deleted or half written is tried again
            return b;
        }

        // Line symbols in the SF Symbols manner: mountain, buildings, globe, fish.
        static void Symbol(Graphics g, string category, float x, float y)
        {
            using (var p = new Pen(Color.FromArgb(230, 255, 255, 255), 5f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                if (category == "Landscapes") g.DrawLines(p, new[] { new PointF(x - 48, y + 28), new PointF(x - 14, y - 24), new PointF(x + 6, y + 6), new PointF(x + 20, y - 10), new PointF(x + 48, y + 28), new PointF(x - 48, y + 28) });
                else if (category == "Cities") { g.DrawRectangle(p, x - 38, y - 10, 24, 40); g.DrawRectangle(p, x - 14, y - 32, 28, 62); g.DrawRectangle(p, x + 14, y - 2, 24, 32); }
                else if (category == "Space") { g.DrawEllipse(p, x - 34, y - 34, 68, 68); g.DrawEllipse(p, x - 15, y - 34, 30, 68); g.DrawLine(p, x - 34, y, x + 34, y); }
                else { g.DrawBezier(p, x - 30, y, x - 10, y - 32, x + 24, y - 28, x + 42, y); g.DrawBezier(p, x - 30, y, x - 10, y + 32, x + 24, y + 28, x + 42, y); g.DrawLines(p, new[] { new PointF(x - 30, y), new PointF(x - 48, y - 18), new PointF(x - 48, y + 18), new PointF(x - 30, y) }); }
            }
        }
    }
}
