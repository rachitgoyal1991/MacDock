// Profile pictures: monogram, symbols, illustrations (AvatarArt.cs), memoji-style faces, emoji, the Windows account picture or a cropped photo.
// The choice is "@avatar <id>" in dock.txt: system, photo, 0 and g1..g11 (monogram), 1..11 (symbol), i0..i11 (illustration),
// e0..e11 (emoji), m0..m11 (face). "@avatar-pictures off" shows the Windows picture everywhere and keeps the choice.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace MacDock
{
    static class Avatars
    {
        public static readonly string PhotoFile = Path.Combine(AppPaths.DataDir, "profile-photo.png");
        // Raised after the choice changes or the Windows picture finishes loading (any thread).
        public static event Action Changed;
        static void Raise() { var h = Changed; if (h != null) h(); }
        public static void NameChanged() { foreach (string id in MonogramIds()) Forget(id); Raise(); }

        public static bool Enabled { get { return SetCfg.GetBool("avatar-pictures", true); } }
        public static void SetEnabled(bool on) { SetCfg.SetBool("avatar-pictures", on); Raise(); }

        // Up to two letters, as macOS monograms show: first and last word of the shown name.
        static string Monogram()
        {
            string[] w = Typography.Safe(ProfileName.Current()).Split(new[] { ' ', '.', '_', '-' }, StringSplitOptions.RemoveEmptyEntries)
                .Where(p => char.IsLetterOrDigit(p, 0)).ToArray();
            if (w.Length < 2) return Initial();
            return (System.Globalization.StringInfo.GetNextTextElement(w[0]) + System.Globalization.StringInfo.GetNextTextElement(w[w.Length - 1])).ToUpperInvariant();
        }

        // First letter of the shown name, for the initial picture.
        public static string Initial()
        {
            string user = Typography.Safe(ProfileName.Current());
            return string.IsNullOrEmpty(user) ? "M" : System.Globalization.StringInfo.GetNextTextElement(user).ToUpperInvariant();
        }

        static readonly Color[][] Colors =
        {
            Pair(120, 124, 150, 120, 124, 150), Pair(255, 149, 0, 255, 94, 58), Pair(52, 199, 89, 0, 150, 136),
            Pair(10, 132, 255, 94, 92, 230), Pair(255, 55, 95, 191, 90, 242), Pair(255, 204, 0, 255, 149, 0),
            Pair(90, 200, 250, 10, 132, 255), Pair(175, 82, 222, 88, 86, 214), Pair(142, 142, 147, 72, 72, 78),
            Pair(255, 105, 97, 255, 55, 95), Pair(48, 209, 88, 163, 214, 40), Pair(100, 210, 255, 48, 176, 199)
        };
        static Color[] Pair(int r, int g, int b, int r2, int g2, int b2) { return new[] { Color.FromArgb(r, g, b), Color.FromArgb(r2, g2, b2) }; }

        static readonly string[] Emoji = { "😀", "😎", "🐶", "🐱", "🦊", "🐼", "🚀", "🌸", "⚽", "🎧", "🍕", "🎮" };

        public static string[] FaceIds() { return Enumerable.Range(0, 12).Select(i => "m" + i).ToArray(); }
        // Tapback's background colours, for memojis made in MemojiMaker.
        public static readonly Color[] MemojiColors = new[] { 0xF794E9, 0xFF93B6, 0xF5A67E, 0xF9C584, 0xA5ED9A, 0x6CF2A2, 0x5FECEE, 0x87C6ED, 0xAAC7DE,
            0xB3E0E0, 0xC8B7FA, 0xC7B8D2, 0xC7C0B7, 0x969CA8, 0xC1D2BD, 0xDCACA8, 0xDFC39E, 0x5B5B5B }.Select(v => Rgb(v)).ToArray();

        // "k<n>" (from the grid; colour -1) or "k<n>c<colour>[f]" (from the maker).
        public static bool ParseMemoji(string id, out int n, out int colour, out bool flip)
        {
            n = 0; colour = -1; flip = false;
            var m = System.Text.RegularExpressions.Regex.Match(id ?? "", @"^k(\d{1,2})(?:c(\d{1,2})(f)?)?$");
            if (!m.Success) return false;
            n = int.Parse(m.Groups[1].Value);
            if (m.Groups[2].Success) colour = int.Parse(m.Groups[2].Value);
            flip = m.Groups[3].Success;
            return n >= 1 && n <= Memojis && colour < 18;
        }
        // "u<hex code points joined by ->_<colour>[f]": any bundled colour emoji, from MemojiMaker's "Create Emoji".
        public static string EmojiId(string text, int colour, bool flip)
        {
            var codes = new List<string>();
            for (int i = 0; i < text.Length; i += char.IsSurrogatePair(text, i) ? 2 : 1) codes.Add(char.ConvertToUtf32(text, i).ToString("x"));
            return "u" + string.Join("-", codes.ToArray()) + "_" + colour + (flip ? "f" : "");
        }

        public static bool ParseEmoji(string id, out string text, out int colour, out bool flip)
        {
            text = null; colour = 0; flip = false;
            var m = System.Text.RegularExpressions.Regex.Match(id ?? "", @"^u([0-9a-f]{1,6}(?:-[0-9a-f]{1,6}){0,15})_(\d{1,2})(f)?$");
            if (!m.Success) return false;
            try { text = string.Concat(m.Groups[1].Value.Split('-').Select(h => char.ConvertFromUtf32(Convert.ToInt32(h, 16))).ToArray()); }
            catch (ArgumentOutOfRangeException) { return false; }
            colour = int.Parse(m.Groups[2].Value);
            flip = m.Groups[3].Success;
            return colour < 18;
        }
        public static string[] EmojiIds() { return Enumerable.Range(0, Emoji.Length).Select(i => "e" + i).ToArray(); }
        const int Memojis = 58; // k1..k58: Tapback Memojis (MIT), packed in memoji\memoji.zip
        public static string[] MemojiIds() { return Enumerable.Range(1, Memojis).Select(i => "k" + i).ToArray(); }
        public static string[] SymbolIds() { return Enumerable.Range(1, AvatarArt.Symbols).Select(i => i.ToString()).ToArray(); }
        public static string[] MonogramIds() { return Enumerable.Range(0, 12).Select(i => i == 0 ? "0" : "g" + i).ToArray(); }
        public static string[] IllustrationIds() { return Enumerable.Range(0, AvatarArt.Illustrations).Select(i => "i" + i).ToArray(); }
        public static string[] PictureIds()
        {
            var l = new List<string> { "system" };
            if (File.Exists(PhotoFile)) l.Add("photo");
            return l.ToArray();
        }

        // The saved choice; anything unknown, or a photo that has gone missing, falls back to the Windows picture.
        public static string Current()
        {
            if (!Enabled) return "system";
            string v = (SetCfg.Get("avatar") ?? "").Trim().ToLowerInvariant();
            if (v == "photo" && File.Exists(PhotoFile)) return v;
            int n;
            int colour; bool flipped;
            if (ParseMemoji(v, out n, out colour, out flipped)) return v;
            string text;
            if (ParseEmoji(v, out text, out colour, out flipped)) return v;
            if (v.Length > 1 && "megi".IndexOf(v[0]) >= 0 && int.TryParse(v.Substring(1), out n) && n >= 0 && n < 12) return v;
            if (int.TryParse(v, out n) && n >= 0 && n <= AvatarArt.Symbols) return v;
            return "system";
        }

        public static void Select(string id)
        {
            SetCfg.Set("avatar", id, false);
            Raise();
        }

        // Saves a cropped square as the custom photo and selects it.
        public static void SavePhoto(Bitmap square)
        {
            Directory.CreateDirectory(AppPaths.DataDir);
            string tmp = PhotoFile + ".tmp";
            square.Save(tmp, ImageFormat.Png);
            File.Copy(tmp, PhotoFile, true);
            File.Delete(tmp);
            Forget("photo");
            Select("photo");
        }

        static readonly Dictionary<string, Bitmap> cache = new Dictionary<string, Bitmap>();
        static void Forget(string id)
        {
            lock (cache)
                foreach (string k in cache.Keys.Where(k => k.StartsWith(id + "@")).ToList()) { cache[k].Dispose(); cache.Remove(k); }
        }

        static int Pixels(Graphics g, float width)
        {
            float scale = Math.Max(g.DpiX / 96f, g.Transform.Elements[0]);
            return Math.Max(8, (int)Math.Ceiling(width * Math.Max(1f, scale)));
        }

        // Everyone waiting for a decode: a rebuilt page asks again while the old page's request is still queued.
        static readonly Dictionary<string, List<Action>> pending = new Dictionary<string, List<Action>>();

        // For the picker grid: a memoji not decoded yet shows a placeholder and is decoded off the UI thread.
        public static void DrawLazy(Graphics g, RectangleF r, string id, Action ready)
        {
            if (id[0] != 'k') { Draw(g, r, id); return; }
            int px = Pixels(g, r.Width);
            string key = id + "@" + px;
            bool have;
            lock (cache) have = cache.ContainsKey(key);
            if (have) { Draw(g, r, id); return; }
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var br = new SolidBrush(Color.FromArgb(40, 128, 128, 128))) g.FillEllipse(br, r);
            lock (pending)
            {
                List<Action> waiting;
                if (pending.TryGetValue(key, out waiting)) { if (!waiting.Contains(ready)) waiting.Add(ready); return; }
                pending[key] = new List<Action> { ready };
            }
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    Bitmap b = Render(id, px);
                    lock (cache) { if (cache.ContainsKey(key)) b.Dispose(); else cache[key] = b; }
                }
                catch (Exception ex) { Program.Log(ex); return; } // stays pending: no retry on every repaint
                List<Action> done;
                lock (pending) { done = pending[key]; pending.Remove(key); }
                foreach (Action a in done) a();
            });
        }

        // A transparent memoji over a soft colour, read from the packed resource.
        static void Memoji(Graphics g, string id, int px)
        {
            int n, colour; bool flip;
            if (!ParseMemoji(id, out n, out colour, out flip)) throw new ArgumentException(id);
            var full = new Rectangle(0, 0, px, px);
            if (colour < 0) // from the grid: a soft gradient
            {
                Color c = Colors[(n * 5) % 12][0];
                Func<int, int, int> mix = (v, white) => v + (255 - v) * white / 100;
                using (var br = new LinearGradientBrush(new Rectangle(-1, -1, px + 2, px + 2),
                    Color.FromArgb(mix(c.R, 78), mix(c.G, 78), mix(c.B, 78)), Color.FromArgb(mix(c.R, 52), mix(c.G, 52), mix(c.B, 52)), 90f))
                    g.FillRectangle(br, full);
            }
            else // from the maker: Tapback's layout, 920/1024 of the circle, 10/1024 lower, optionally mirrored
            {
                using (var br = new SolidBrush(MemojiColors[colour])) g.FillRectangle(br, full);
                if (flip) { g.TranslateTransform(px, 0); g.ScaleTransform(-1, 1); }
                int side = (int)Math.Round(px * 920 / 1024.0);
                full = new Rectangle((px - side) / 2, (px - side) / 2 + (int)Math.Round(px * 10 / 1024.0), side, side);
            }
            using (var res = typeof(Avatars).Assembly.GetManifestResourceStream("memoji.zip"))
            using (var zip = new System.IO.Compression.ZipArchive(res, System.IO.Compression.ZipArchiveMode.Read))
            using (var png = zip.GetEntry(n + ".png").Open())
            using (var ms = new MemoryStream())
            {
                png.CopyTo(ms);
                using (var img = new Bitmap(ms))
                using (var a = new ImageAttributes())
                {
                    a.SetWrapMode(WrapMode.TileFlipXY);
                    g.DrawImage(img, full, 0, 0, img.Width, img.Height, GraphicsUnit.Pixel, a);
                }
            }
        }

        // Draws the current picture as a circle filling r.
        public static void Draw(Graphics g, RectangleF r) { Draw(g, r, Current()); }

        public static void Draw(Graphics g, RectangleF r, string id)
        {
            int px = Pixels(g, r.Width);
            var old = g.InterpolationMode;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            if (id == "system")
            {
                AccountPic.Start(Raise);
                Bitmap sys = AccountPic.Get(px);
                if (sys != null) { g.DrawImage(sys, r); g.InterpolationMode = old; return; }
                id = "0";
            }
            lock (cache)
            {
                Bitmap b;
                if (!cache.TryGetValue(id + "@" + px, out b))
                {
                    try { b = Render(id, px); } catch (Exception ex) { Program.Log(ex); b = Render("0", px); }
                    cache[id + "@" + px] = b;
                }
                g.DrawImage(b, r);
            }
            g.InterpolationMode = old;
        }

        // The picture is painted square, then used as the brush of an anti-aliased circle (smooth edge).
        internal static Bitmap Render(string id, int px)
        {
            using (var art = new Bitmap(px, px, PixelFormat.Format32bppPArgb))
            {
                using (var g = Graphics.FromImage(art)) Paint(g, id, px);
                var o = new Bitmap(px, px, PixelFormat.Format32bppPArgb);
                using (var g = Graphics.FromImage(o))
                using (var br = new TextureBrush(art, WrapMode.TileFlipXY))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.FillEllipse(br, 0, 0, px, px);
                }
                return o;
            }
        }

        static void Paint(Graphics g, string id, int px)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            var full = new Rectangle(0, 0, px, px);
            if (id == "photo")
            {
                using (var ms = new MemoryStream(File.ReadAllBytes(PhotoFile)))
                using (var img = new Bitmap(ms))
                using (var a = new ImageAttributes())
                {
                    a.SetWrapMode(WrapMode.TileFlipXY);
                    g.DrawImage(img, full, 0, 0, img.Width, img.Height, GraphicsUnit.Pixel, a);
                }
                return;
            }
            char kind = id[0];
            if (kind == 'k') { Memoji(g, id, px); return; }
            if (kind == 'u')
            {
                string text; int colour; bool flip;
                if (!ParseEmoji(id, out text, out colour, out flip)) throw new ArgumentException(id);
                using (var br = new SolidBrush(MemojiColors[colour])) g.FillRectangle(br, full);
                if (flip) { g.TranslateTransform(px, 0); g.ScaleTransform(-1, 1); }
                Bitmap picture = EmojiFont.Image(text, 136); // the font's own size
                int side = (int)Math.Round(px * 0.66);
                if (picture != null) lock (picture) g.DrawImage(picture, new Rectangle((px - side) / 2, (px - side) / 2, side, side));
                return;
            }
            int n = int.Parse(char.IsLetter(kind) ? id.Substring(1) : id);
            Color[] c = kind == 'i' ? AvatarArt.Background(n) : Colors[kind == 'm' ? (n * 5 + 3) % 12 : kind == 'e' ? (n * 7 + 6) % 12 : n];
            using (var br = new LinearGradientBrush(new Rectangle(-1, -1, px + 2, px + 2), c[0], c[1], 55f)) g.FillRectangle(br, full);
            if (kind == 'm') { g.ScaleTransform(px / 100f, px / 100f); Face(g, n); return; }
            if (kind == 'e') { Glyph(g, Emoji[n], Typography.SystemFamily("Segoe UI Emoji"), FontStyle.Regular, px, 0.62f); return; }
            if (kind == 'i') { g.ScaleTransform(px / 100f, px / 100f); AvatarArt.Illustration(g, n); return; }
            if (kind != 'g' && n > 0) { g.ScaleTransform(px / 100f, px / 100f); AvatarArt.Symbol(g, n); return; }
            string initial = Monogram();
            Font f = Typography.FontFor(Typography.Text(12f, Weight.Semibold), initial); // cached font: not disposed
            Glyph(g, initial, f.FontFamily, f.Style, px, initial.Length > 1 ? 0.56f : 0.46f);
        }

        // White glyph outline, centred on its ink and scaled so its larger side is "fill" of the circle.
        static void Glyph(Graphics g, string text, FontFamily family, FontStyle style, int px, float fill)
        {
            using (var p = new GraphicsPath())
            {
                p.AddString(text, family, (int)style, 100f, PointF.Empty, StringFormat.GenericTypographic);
                RectangleF b = p.GetBounds();
                if (b.Width <= 0 || b.Height <= 0) return;
                float s = px * fill / Math.Max(b.Width, b.Height);
                using (var m = new Matrix())
                {
                    m.Translate(px / 2f, px / 2f); m.Scale(s, s); m.Translate(-(b.X + b.Width / 2), -(b.Y + b.Height / 2));
                    p.Transform(m);
                }
                p.FillMode = FillMode.Winding;
                if (char.IsSurrogate(text[0]) || text[0] >= 0x2600) p.FillMode = FillMode.Alternate; // emoji outlines have holes
                using (var white = new SolidBrush(Color.White)) g.FillPath(white, p);
            }
        }

        // ----- memoji-style faces, drawn in a 100 x 100 space -----
        // skin, hair colour, shirt colour, hair style (0 short, 1 long, 2 curly, 3 bun, 4 bald, 5 cap), glasses, beard
        static readonly int[][] Faces =
        {
            new[] { 0xF9D3B4, 0x4A2E1F, 0x2F3B52, 0, 0, 0 }, new[] { 0xE8B08A, 0x2B1B14, 0xF2F2F7, 1, 0, 0 },
            new[] { 0x8D5A3B, 0x16100D, 0xFFD60A, 2, 0, 0 }, new[] { 0xF6C7A3, 0xC8782F, 0x30B0C7, 3, 1, 0 },
            new[] { 0xC98E66, 0x1E1512, 0x48484A, 4, 1, 1 }, new[] { 0xFBDCC4, 0xE9C46A, 0xFF6482, 1, 0, 0 },
            new[] { 0xA9714B, 0x201510, 0x34C759, 5, 0, 0 }, new[] { 0xF1C09C, 0x8E8E93, 0x3A5BA0, 0, 1, 1 },
            new[] { 0x6B4430, 0x100B09, 0xFF9F0A, 3, 0, 0 }, new[] { 0xF9D3B4, 0xB23A48, 0x1C1C1E, 2, 1, 0 },
            new[] { 0xDDA177, 0x3B2416, 0xE5E5EA, 0, 0, 1 }, new[] { 0xF2C6A8, 0x5E5CE6, 0xFFFFFF, 1, 1, 0 }
        };

        static Color Rgb(int v) { return Color.FromArgb(unchecked((int)0xFF000000) | v); }

        static void Face(Graphics g, int n)
        {
            int[] f = Faces[n];
            Color skin = Rgb(f[0]), hair = Rgb(f[1]), shirt = Rgb(f[2]), ink = Color.FromArgb(48, 34, 30);
            int style = f[3];
            using (var s = new SolidBrush(skin))
            using (var h = new SolidBrush(hair))
            using (var t = new SolidBrush(shirt))
            using (var dark = new SolidBrush(ink))
            using (var shade = new SolidBrush(Color.FromArgb(36, 0, 0, 0)))
            using (var blush = new SolidBrush(Color.FromArgb(55, 255, 70, 90)))
            using (var line = new Pen(ink, 2.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                // behind the head
                if (style == 1) using (var p = SetUi.Round(new RectangleF(19, 17, 62, 68), 29)) g.FillPath(h, p);
                if (style == 3) g.FillEllipse(h, 37, 5, 26, 24);
                if (style == 2) foreach (var pt in new[] { new[] { 20, 30 }, new[] { 25, 18 }, new[] { 38, 11 }, new[] { 54, 11 }, new[] { 66, 19 }, new[] { 69, 32 }, new[] { 19, 44 }, new[] { 69, 45 } }) g.FillEllipse(h, pt[0] - 2, pt[1], 16, 16);

                // shoulders, neck, ears, head
                g.FillEllipse(t, 15, 76, 70, 48);
                g.FillRectangle(s, 41, 62, 18, 19);
                g.FillPie(s, 41, 72, 18, 17, 0, 180);
                g.FillRectangle(shade, 41, 68, 18, 5);
                g.FillEllipse(s, 22, 41, 11, 14); g.FillEllipse(s, 67, 41, 11, 14);
                g.FillEllipse(s, 27, 19, 46, 55);

                // beard
                if (f[5] == 1)
                {
                    using (var p = new GraphicsPath())
                    {
                        p.AddArc(27, 19, 46, 55, 8, 164);
                        p.AddBezier(33, 52, 40, 62, 60, 62, 67, 52);
                        p.CloseFigure();
                        g.FillPath(h, p);
                    }
                    g.FillEllipse(s, 42, 58, 16, 9);
                }

                // hair or cap on top
                if (style != 4)
                {
                    using (var p = new GraphicsPath())
                    {
                        p.AddArc(25, 15, 50, 52, 180, 180);
                        if (style == 5) p.AddLine(75, 35, 25, 35);
                        else { p.AddBezier(75, 41, 70, 25, 62, 30, 52, 27); p.AddBezier(52, 27, 44, 37, 30, 31, 25, 41); }
                        p.CloseFigure();
                        g.FillPath(style == 5 ? t : h, p);
                    }
                    if (style == 5) using (var p = SetUi.Round(new RectangleF(22, 31, 56, 7), 3.5f)) { g.FillPath(t, p); g.FillPath(shade, p); }
                }

                // features
                g.FillEllipse(dark, 37.5f, 43, 6, 7.5f); g.FillEllipse(dark, 56.5f, 43, 6, 7.5f);
                g.FillEllipse(Brushes.White, 40, 44.2f, 2.2f, 2.2f); g.FillEllipse(Brushes.White, 59, 44.2f, 2.2f, 2.2f);
                using (var brow = new Pen(style == 4 || style == 5 ? ink : ControlPaint.Dark(hair, 0.1f), 2.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                { g.DrawArc(brow, 35.5f, 37.5f, 10, 7, 205, 130); g.DrawArc(brow, 54.5f, 37.5f, 10, 7, 205, 130); }
                g.FillEllipse(blush, 31, 52, 9, 6); g.FillEllipse(blush, 60, 52, 9, 6);
                using (var nose = new Pen(Color.FromArgb(70, 0, 0, 0), 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawArc(nose, 46.5f, 48, 7, 7, 25, 130);
                g.DrawArc(line, 42, 51, 16, 13, 30, 120);
                if (f[4] == 1)
                {
                    g.DrawEllipse(line, 33, 39.5f, 15, 14.5f); g.DrawEllipse(line, 52, 39.5f, 15, 14.5f);
                    g.DrawArc(line, 47, 43, 6, 5, 200, 140);
                }
            }
        }
    }

    // Large current picture with the user's name, at the top of the Profile page.
    sealed class SetAvatarHero : Control, IFlowGrid
    {
        public SetAvatarHero()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor | ControlStyles.ResizeRedraw, true);
            BackColor = Color.Transparent;
        }

        public int HeightFor(int width) { return SetUi.S(138); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Avatars.Draw(e.Graphics, new RectangleF((Width - SetUi.S(96)) / 2, SetUi.S(4), SetUi.S(96), SetUi.S(96)));
            SetText.DrawText(e.Graphics, ProfileName.Current(), Typography.Title(), new Rectangle(0, SetUi.S(106), Width, SetUi.S(28)), SetUi.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        }
    }

    // A grid of circular pictures; clicking one selects it.
    sealed class SetAvatarGrid : Control, IFlowGrid
    {
        static int Size_ { get { return SetUi.S(52); } }
        static int Gap { get { return SetUi.S(16); } }
        readonly string[] ids;
        int hover = -1;

        public SetAvatarGrid(string[] ids)
        {
            this.ids = ids;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor | ControlStyles.ResizeRedraw, true);
            BackColor = Color.Transparent; // shows the page behind it (Clear() would paint an opaque black box on the acrylic)
            Cursor = Cursors.Hand;
        }

        int PerRow(int width) { return Math.Max(1, (width + Gap - 8) / (Size_ + Gap)); }

        public int HeightFor(int width)
        {
            int rows = (ids.Length + PerRow(width) - 1) / PerRow(width);
            return rows * (Size_ + Gap) - Gap + 12;
        }

        Rectangle Cell(int i)
        {
            int per = PerRow(Width);
            return new Rectangle(5 + (i % per) * (Size_ + Gap), 5 + (i / per) * (Size_ + Gap), Size_, Size_);
        }

        int IndexAt(Point p)
        {
            for (int i = 0; i < ids.Length; i++) if (Cell(i).Contains(p)) return i;
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); int i = IndexAt(e.Location); if (i != hover) { hover = i; Invalidate(); } }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (hover != -1) { hover = -1; Invalidate(); } }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            int i = IndexAt(e.Location);
            if (i >= 0 && e.Button == MouseButtons.Left) Avatars.Select(ids[i]);
        }

        void Repaint()
        {
            try { if (IsHandleCreated) BeginInvoke((MethodInvoker)Invalidate); } catch (InvalidOperationException) { } // page closed meanwhile
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            string sel = Avatars.Current();
            for (int i = 0; i < ids.Length; i++)
            {
                Rectangle r = Cell(i);
                if (!e.ClipRectangle.IntersectsWith(Rectangle.Inflate(r, 6, 6))) continue;
                Avatars.DrawLazy(g, r, ids[i], Repaint);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                if (ids[i] == sel)
                    using (var p = new Pen(SetUi.Accent, 2.5f)) g.DrawEllipse(p, r.X - 4, r.Y - 4, r.Width + 8, r.Height + 8);
                else if (i == hover)
                    using (var p = new Pen(SetUi.Dim, 1.5f)) g.DrawEllipse(p, r.X - 3, r.Y - 3, r.Width + 6, r.Height + 6);
            }
        }
    }

    // Circle crop for a chosen photo: drag to move, wheel or slider to zoom.
    sealed class AvatarCrop : Form
    {
        const int View = 320, Edge = 20, Out = 512;
        public static bool IsOpen;
        readonly Bitmap img;
        float zoom = 1f, cx, cy; // cx, cy: image pixel shown at the circle's centre
        Point last;
        bool drag;
        readonly SetSlider slider = new SetSlider();

        // Lets the person pick a file, crop it and save it; does nothing if they cancel.
        public static void Choose(IWin32Window owner)
        {
            IsOpen = true;
            try
            {
                string file;
                using (var d = new MacOpenDialog { Title = "Choose a photo", Filter = "Images (*.jpg;*.jpeg;*.png;*.bmp;*.gif)|*.jpg;*.jpeg;*.png;*.bmp;*.gif|All files (*.*)|*.*" })
                {
                    if (d.ShowDialog(owner) != DialogResult.OK) return;
                    file = d.FileName;
                }
                Bitmap pic;
                try { pic = Load(file); }
                catch (Exception ex) { Program.Log(ex); MacBox.Show(owner, "That file couldn't be opened as a picture.", "MacDock"); return; }
                using (pic)
                using (var f = new AvatarCrop(pic))
                {
                    if (f.ShowDialog(owner) != DialogResult.OK) return;
                    try { using (var square = f.Result()) Avatars.SavePhoto(square); }
                    catch (Exception ex) { Program.Log(ex); MacBox.Show(owner, "The photo couldn't be saved.\n" + ex.Message, "MacDock"); }
                }
            }
            finally { IsOpen = false; }
        }

        // Upright copy (camera rotation applied), at most 2048 px on the long side.
        static Bitmap Load(string file)
        {
            using (var ms = new MemoryStream(File.ReadAllBytes(file)))
            using (var src = new Bitmap(ms))
            {
                if (src.PropertyIdList.Contains(0x112))
                {
                    int o = src.GetPropertyItem(0x112).Value[0];
                    if (o == 3) src.RotateFlip(RotateFlipType.Rotate180FlipNone);
                    else if (o == 6) src.RotateFlip(RotateFlipType.Rotate90FlipNone);
                    else if (o == 8) src.RotateFlip(RotateFlipType.Rotate270FlipNone);
                }
                float k = Math.Min(1f, 2048f / Math.Max(src.Width, src.Height));
                return new Bitmap(src, Math.Max(1, (int)(src.Width * k)), Math.Max(1, (int)(src.Height * k)));
            }
        }

        AvatarCrop(Bitmap pic)
        {
            img = pic; cx = pic.Width / 2f; cy = pic.Height / 2f;
            Text = "Crop photo";
            MacLook.Sheet(this, false);
            MaximizeBox = MinimizeBox = ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            TopMost = true;
            KeyPreview = true;
            DoubleBuffered = true;
            BackColor = SetUi.Content;
            ClientSize = new Size(View + 2 * Edge, View + 2 * Edge + 90);
            slider.SetBounds(Edge, View + Edge + 12, View, 28);
            slider.BackColor = SetUi.Content;
            slider.Changed += v => { zoom = 1f + (float)v * 4f; Clamp(); Invalidate(); };
            Controls.Add(slider);
            AcceptButton = Pill("Use photo", DialogResult.OK, ClientSize.Width - Edge - 110, true);
            CancelButton = Pill("Cancel", DialogResult.Cancel, ClientSize.Width - Edge - 220, false);
        }

        Button Pill(string text, DialogResult result, int x, bool primary)
        {
            var b = new Button { Text = text, DialogResult = result, FlatStyle = FlatStyle.Flat, Font = Typography.Body(), ForeColor = primary ? Color.White : SetUi.Text, BackColor = primary ? SetUi.Accent : SetUi.PillFill, UseVisualStyleBackColor = false, Cursor = Cursors.Hand };
            b.SetBounds(x, View + Edge + 52, 100, 32);
            b.FlatAppearance.BorderSize = 0;
            MacLook.Pill(b, primary);
            Controls.Add(b);
            return b;
        }

        float Scale_ { get { return View * zoom / Math.Min(img.Width, img.Height); } }

        // The circle always stays inside the picture.
        void Clamp()
        {
            float half = View / 2f / Scale_;
            cx = Math.Max(half, Math.Min(img.Width - half, cx));
            cy = Math.Max(half, Math.Min(img.Height - half, cy));
        }

        void Render(Graphics g, RectangleF to)
        {
            float side = View / Scale_;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            using (var a = new ImageAttributes())
            {
                a.SetWrapMode(WrapMode.TileFlipXY);
                g.DrawImage(img, new[] { to.Location, new PointF(to.Right, to.Top), new PointF(to.Left, to.Bottom) }, new RectangleF(cx - side / 2, cy - side / 2, side, side), GraphicsUnit.Pixel, a);
            }
        }

        Bitmap Result()
        {
            var o = new Bitmap(Out, Out, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(o)) Render(g, new RectangleF(0, 0, Out, Out));
            return o;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var area = new RectangleF(Edge, Edge, View, View);
            Render(g, area);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var shade = new GraphicsPath())
            {
                shade.AddRectangle(RectangleF.Inflate(area, 1, 1));
                shade.AddEllipse(area);
                using (var b = new SolidBrush(Color.FromArgb(170, SetUi.Content))) g.FillPath(b, shade);
            }
            using (var p = new Pen(Color.White, 2f)) g.DrawEllipse(p, area);
        }

        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) { drag = true; last = e.Location; Cursor = Cursors.SizeAll; } }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); drag = false; Cursor = Cursors.Default; }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!drag) return;
            cx -= (e.X - last.X) / Scale_; cy -= (e.Y - last.Y) / Scale_; last = e.Location;
            Clamp(); Invalidate();
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            zoom = Math.Max(1f, Math.Min(5f, zoom * (e.Delta > 0 ? 1.1f : 1f / 1.1f)));
            slider.Value = (zoom - 1f) / 4f;
            Clamp(); Invalidate();
        }
    }
}
