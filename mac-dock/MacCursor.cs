// macOS-style mouse cursors, drawn here and swapped in for the Windows system cursors while MacDock runs: the arrow, I-beam,
// pointing hand, crosshair, resize triangles, move, not-allowed, help and the spinning ball. Windows keeps them for the
// session only: Restore() (switch off, exit) puts the user's own cursors back. "Mac cursor" in Settings (@mac-cursor).
//
// Windows shows a cursor made in memory at one size and stretches it for the pointer size and for every display's scale: a
// smudge. One loaded from a file with many sizes stays sharp: it takes the picture that fits each display. So the cursors
// are drawn once into files (a second or so, in the background) and loaded from there.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace MacDock
{
    static class MacCursor
    {
        public static bool On { get { return SetCfg.GetBool("mac-cursor", true); } }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr LoadImage(IntPtr instance, string name, uint type, int w, int h, uint flags);
        [DllImport("user32.dll")] static extern bool DestroyCursor(IntPtr h);
        [DllImport("user32.dll")] static extern bool SetSystemCursor(IntPtr h, uint id);
        [DllImport("user32.dll")] static extern bool SystemParametersInfo(uint action, uint param, IntPtr value, uint flags);
        [DllImport("user32.dll")] static extern bool SystemParametersInfo(uint action, uint param, ref int value, uint flags);

        internal const uint Arrow = 32512, IBeam = 32513, Wait = 32514, Cross = 32515, SizeNwse = 32642, SizeNesw = 32643, SizeWe = 32644,
            SizeNs = 32645, SizeAll = 32646, No = 32648, Hand = 32649, Starting = 32650, Help = 32651;
        internal static readonly uint[] All = { Arrow, IBeam, Wait, Cross, SizeNwse, SizeNesw, SizeWe, SizeNs, SizeAll, No, Hand, Starting, Help };

        const int Version = 2;                  // of the drawings: a new number makes new files
        const int Turn = 18;                    // pictures in one turn of the ball
        static readonly object gate = new object();
        static bool wanted, applied;
        static int shadowWas = -1;              // the Windows "pointer shadow" setting before we turned it off (-1: not changed)

        // Swaps the Windows cursors for the Mac ones (or puts them back). Safe to call again.
        public static void Set(bool on)
        {
            try { if (on) Apply(); else Restore(); }
            catch (Exception ex) { DockLog.Swallowed(ex); }
        }

        public static void Apply()
        {
            if (!On) return;
            lock (gate) wanted = true;
            ThreadPool.QueueUserWorkItem(x =>
            {
                try
                {
                    int cell = Cell();
                    for (int i = 0; i < 2; i++) // once more when a damaged file had to go
                    {
                        string dir = Files(cell);
                        lock (gate) if (!wanted || Use(dir)) break;
                    }
                }
                catch (Exception ex) { DockLog.Swallowed(ex); }
            });
        }

        // False when a file could not be loaded (cut short by a power failure, say): it is deleted, to be made again.
        static bool Use(string dir)
        {
            bool all = true;
            foreach (uint id in All)
            {
                IntPtr h = LoadImage(IntPtr.Zero, FileOf(dir, id), 2, 32, 32, 0x10); // IMAGE_CURSOR, LR_LOADFROMFILE
                if (h == IntPtr.Zero)
                {
                    all = false;
                    Program.Log("Mac cursor " + id + " could not be loaded: Windows' own stays");
                    try { File.Delete(FileOf(dir, id)); } catch (Exception ex) { DockLog.Swallowed(ex); }
                }
                else if (!SetSystemCursor(h, id)) DestroyCursor(h);                  // on success Windows owns the handle
            }
            if (shadowWas < 0)
            {   // no Windows-style drop shadow: switched off for this session only (not saved)
                int on = 0;
                if (SystemParametersInfo(0x101A, 0, ref on, 0)) { shadowWas = on != 0 || SavedShadow() ? 1 : 0; SystemParametersInfo(0x101B, 0, (IntPtr)0, 0); }
            }
            applied = true;
            return all;
        }

        // The user's own shadow setting: the session's is still off after a dock that was killed.
        static bool SavedShadow()
        {
            using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop"))
            {
                var mask = k == null ? null : k.GetValue("UserPreferencesMask") as byte[];
                return mask != null && mask.Length > 1 && (mask[1] & 0x20) != 0;
            }
        }

        public static void Restore()
        {
            lock (gate)
            {
                wanted = false;
                if (!applied) return;
                applied = false;
                SystemParametersInfo(0x57, 0, IntPtr.Zero, 0); // SPI_SETCURSORS: reload the user's own cursors
                if (shadowWas >= 0) { SystemParametersInfo(0x101B, 0, (IntPtr)shadowWas, 0); shadowWas = -1; } // and their pointer shadow setting
            }
        }

        // ---- the files ----

        // The side of a cursor's picture at 100 %: Windows' own pointer size setting (32 unless the user changed it).
        static int Cell()
        {
            using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Control Panel\Cursors"))
            {
                object v = k == null ? null : k.GetValue("CursorBaseSize");
                return v is int ? Math.Max(32, Math.Min(256, (int)v)) : 32;
            }
        }

        static string FileOf(string dir, uint id) { return Path.Combine(dir, id + (Turns(id) ? ".ani" : ".cur")); }
        static bool Turns(uint id) { return id == Wait || id == Starting; }

        static readonly object making = new object();
        static string Files(int cell)
        {
            string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"MacDock\cursors");
            string dir = Path.Combine(root, "v" + Version + "-" + cell);
            lock (making)
            {
                if (All.All(id => File.Exists(FileOf(dir, id)))) return dir;
                Directory.CreateDirectory(dir);
                foreach (uint id in All)
                {
                    string to = FileOf(dir, id), part = to + ".part"; // a half-written file never gets the real name
                    File.WriteAllBytes(part, Turns(id) ? Animated(id, cell) : Still(id, cell, 0, Scales));
                    if (File.Exists(to)) File.Delete(to);
                    File.Move(part, to);
                }
                foreach (string old in Directory.GetDirectories(root)) // earlier drawings and pointer sizes
                    if (!string.Equals(old, dir, StringComparison.OrdinalIgnoreCase)) try { Directory.Delete(old, true); } catch (Exception ex) { DockLog.Swallowed(ex); }
                return dir;
            }
        }

        static readonly float[] Scales = { 1, 1.25f, 1.5f, 1.75f, 2, 2.25f, 2.5f, 3 };

        // A .cur file: the cursor at every display scale. "turn": how far the ball has turned, 0 to 1.
        internal static byte[] Still(uint id, int cell, float turn, float[] scales)
        {
            int[] sizes = scales.Select(s => (int)Math.Round(cell * s)).Where(s => s <= 256).Distinct().ToArray();
            var head = new MemoryStream(); var body = new MemoryStream();
            var w = new BinaryWriter(head); var b = new BinaryWriter(body);
            w.Write((short)0); w.Write((short)2); w.Write((short)sizes.Length);
            foreach (int size in sizes)
            {
                Point hot;
                using (Bitmap bmp = Render(id, size, cell, turn, out hot))
                {
                    int at = 6 + 16 * sizes.Length + (int)body.Length, maskRow = (size + 31) / 32 * 4;
                    w.Write((byte)size); w.Write((byte)size); w.Write((short)0); w.Write((short)hot.X); w.Write((short)hot.Y); // 256 is written as 0
                    w.Write(40 + size * size * 4 + maskRow * size); w.Write(at);
                    b.Write(40); b.Write(size); b.Write(size * 2); b.Write((short)1); b.Write((short)32); b.Write(new byte[24]);
                    var row = new byte[size * 4]; var mask = new byte[maskRow * size];
                    BitmapData d = bmp.LockBits(new Rectangle(0, 0, size, size), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                    try
                    {
                        for (int y = size - 1, m = 0; y >= 0; y--, m++) // bottom row first
                        {
                            Marshal.Copy(new IntPtr(d.Scan0.ToInt64() + (long)y * d.Stride), row, 0, row.Length);
                            b.Write(row);
                            for (int x = 0; x < size; x++) if (row[x * 4 + 3] == 0) mask[m * maskRow + x / 8] |= (byte)(0x80 >> (x % 8));
                        }
                    }
                    finally { bmp.UnlockBits(d); }
                    b.Write(mask);
                }
            }
            body.WriteTo(head);
            return head.ToArray();
        }

        // Windows does not load an .ani file with more than 128 KB in one of its steps: the sizes that matter most, while they fit.
        internal static float[] BallScales(int cell)
        {
            var some = new List<float>(); double bytes = 0;
            foreach (float s in new[] { 1, 2, 1.5f, 3 })
            {
                double more = cell * s * cell * s * 4.3 + 200;
                if (cell * s <= 256 && bytes + more < 125000) { some.Add(s); bytes += more; }
            }
            return some.Count > 0 ? some.ToArray() : new[] { 128f / cell };
        }

        // An .ani file: one .cur for each step of the turn.
        internal static byte[] Animated(uint id, int cell)
        {
            var scales = BallScales(cell);
            var frames = new List<byte[]>();
            for (int i = 0; i < Turn; i++) frames.Add(Still(id, cell, i / (float)Turn, scales));
            int list = 4 + frames.Sum(f => 8 + f.Length + (f.Length & 1));
            var s = new MemoryStream(); var w = new BinaryWriter(s, System.Text.Encoding.ASCII);
            Action<string> tag = t => w.Write(System.Text.Encoding.ASCII.GetBytes(t));
            tag("RIFF"); w.Write(4 + 8 + 36 + 8 + list); tag("ACON");
            tag("anih"); w.Write(36); foreach (int v in new[] { 36, Turn, Turn, 0, 0, 0, 0, 3, 1 }) w.Write(v); // each shown for 3/60 s
            tag("LIST"); w.Write(list); tag("fram");
            foreach (byte[] f in frames) { tag("icon"); w.Write(f.Length); w.Write(f); if ((f.Length & 1) != 0) w.Write((byte)0); }
            return s.ToArray();
        }

        // ---- the pictures ----

        const float Larger = 1.2f;              // than the Mac's default pointer

        // The cursor's picture, "size" pixels wide, for a pointer that is "cell" wide at 100 %; "hot" is its click point. The
        // drawings are laid out in Mac points, one point to a pixel at 100 %, times Larger. Only a Windows pointer size above
        // 48 makes them larger still.
        internal static Bitmap Render(uint id, int size, int cell, float turn, out Point hot)
        {
            float unit = size / (float)cell * Math.Max(1f, cell / 48f) * Larger;
            const int Fine = 8; // drawn eight times larger, then averaged: smooth slants, and edges on whole pixels stay hard
            PointF h;
            using (var hi = new Bitmap(size * Fine, size * Fine, PixelFormat.Format32bppPArgb))
            {
                var to = new Grid(unit);
                float shift = to.Whole(5); // the drawings leave more room than that at the left and the top
                using (Graphics g = Graphics.FromImage(hi))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.Half;
                    g.ScaleTransform(unit * Fine, unit * Fine); g.TranslateTransform(-shift, -shift);
                    h = Draw(g, id, turn, to);
                }
                hot = new Point(Math.Min(size - 1, (int)((h.X - shift) * unit)), Math.Min(size - 1, (int)((h.Y - shift) * unit)));
                using (Bitmap small = FastBlur.Shrink(hi, size, size))
                {
                    AddShadow(small, unit);
                    return small.Clone(new Rectangle(0, 0, size, size), PixelFormat.Format32bppArgb);
                }
            }
        }

        // Puts straight edges on whole pixels of a picture with "u" pixels to a point, so that they stay hard.
        struct Grid
        {
            readonly float u; public readonly float Line; // a line about a point wide: a whole number of pixels
            public Grid(float unit) { u = unit; Line = Math.Max(1, (int)Math.Round(unit * 0.95f)) / unit; }
            public float Whole(float v) { return (float)Math.Round(v * u) / u; }
            public float Middle(float v) { return Whole(v - Line / 2) + Line / 2; } // of a line
        }

        // A faint, soft shadow just below the pointer.
        static void AddShadow(Bitmap b, float unit)
        {
            int n = b.Width, reach = (int)Math.Ceiling(unit * 2.6f), down = Math.Max(1, (int)Math.Round(unit * 0.9f));
            var weight = new float[reach + 1]; float sum = 0;
            for (int i = 0; i <= reach; i++) { weight[i] = (float)Math.Exp(-i * i / (2f * unit * unit)); sum += i == 0 ? weight[i] : 2 * weight[i]; }
            BitmapData d = b.LockBits(new Rectangle(0, 0, n, n), ImageLockMode.ReadWrite, PixelFormat.Format32bppPArgb);
            try
            {
                var px = new byte[d.Stride * n]; Marshal.Copy(d.Scan0, px, 0, px.Length);
                var across = new float[n * n];
                for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
                    for (int i = -reach; i <= reach; i++) if (x + i >= 0 && x + i < n) across[y * n + x] += px[y * d.Stride + (x + i) * 4 + 3] * weight[Math.Abs(i)] / sum;
                for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
                {
                    float soft = 0; int a = y * d.Stride + x * 4 + 3;
                    for (int i = -reach; i <= reach; i++) { int from = y - down + i; if (from >= 0 && from < n) soft += across[from * n + x] * weight[Math.Abs(i)] / sum; }
                    px[a] = (byte)Math.Min(255, Math.Round(px[a] + 0.38f * soft * (255 - px[a]) / 255)); // black under the picture: only the alpha changes
                }
                Marshal.Copy(px, 0, d.Scan0, px.Length);
            }
            finally { b.UnlockBits(d); }
        }

        static PointF Draw(Graphics g, uint id, float turn, Grid to)
        {
            float mid = to.Whole(16);
            switch (id)
            {
                case Arrow: return DrawArrow(g, to);
                case IBeam: DrawIBeam(g, to); return new PointF(to.Middle(16.5f), to.Middle(16.5f));
                case Cross: DrawCross(g, to); return new PointF(to.Middle(16.5f), to.Middle(16.5f));
                case Hand: return DrawHand(g);
                case SizeWe: DrawEnds(g, to, 0, 180); break;
                case SizeNs: DrawEnds(g, to, 90, 270); break;
                case SizeNwse: DrawEnds(g, to, 45, 225); break;
                case SizeNesw: DrawEnds(g, to, 135, 315); break;
                case SizeAll: DrawEnds(g, to, 0, 90, 180, 270); break;
                case No: { PointF p = DrawArrow(g, to); DrawForbidden(g, 21, 23); return p; }
                case Help: DrawQuestion(g); break;
                case Starting: { PointF p = DrawArrow(g, to); DrawBall(g, 21, 23, 5.5f, turn); return p; }
                default: DrawBall(g, 16, 16, 10, turn); break;
            }
            return new PointF(mid, mid);
        }

        // Black with a white edge about one point wide, as on a Mac.
        static void Outlined(Graphics g, GraphicsPath p, Grid to)
        {
            using (var pen = new Pen(Color.White, 2 * to.Line) { LineJoin = LineJoin.Round }) g.DrawPath(pen, p);
            g.FillPath(Brushes.Black, p);
        }

        // Adds a polygon with its corners rounded, starting "r" before each of them.
        static void AddSoft(GraphicsPath p, float r, params float[] xy)
        {
            int n = xy.Length / 2;
            p.StartFigure();
            for (int i = 0; i < n; i++)
            {
                var a = new PointF(xy[(i + n - 1) % n * 2], xy[(i + n - 1) % n * 2 + 1]); var b = new PointF(xy[i * 2], xy[i * 2 + 1]); var c = new PointF(xy[(i + 1) % n * 2], xy[(i + 1) % n * 2 + 1]);
                float near = Math.Min(r, 0.45f * Math.Min(Far(a, b), Far(b, c))); // short sides get smaller corners
                PointF from = Toward(b, a, near), to = Toward(b, c, near);
                p.AddBezier(from, Toward(b, from, near / 3), Toward(b, to, near / 3), to);
            }
            p.CloseFigure();
        }

        static float Far(PointF a, PointF b) { return (float)Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y)); }

        static PointF Toward(PointF from, PointF to, float by)
        {
            float dx = to.X - from.X, dy = to.Y - from.Y, len = (float)Math.Sqrt(dx * dx + dy * dy);
            return len < 0.001f ? from : new PointF(from.X + dx / len * by, from.Y + dy / len * by);
        }

        static PointF DrawArrow(Graphics g, Grid to)
        {
            float x = to.Whole(11);
            using (var p = new GraphicsPath())
            {
                AddSoft(p, 1.5f, x, 8.2f, x, 21.1f, x + 2.8f, 18.6f, x + 5.1f, 24, x + 7.3f, 23.1f, x + 4.9f, 17.8f, x + 8.8f, 17.6f);
                Outlined(g, p, to);
            }
            return new PointF(x + 0.1f, 8.8f);
        }

        static void DrawIBeam(Graphics g, Grid to)
        {
            float x = to.Middle(16.5f), y = to.Middle(16.5f), top = to.Middle(8.5f), end = 2 * y - top;
            using (var p = new GraphicsPath())
            {
                p.AddBezier(x - 3.5f, top, x - 1.5f, top, x, top + 0.9f, x, top + 2.5f); p.AddLine(x, top + 2.5f, x, end - 2.5f); p.AddBezier(x, end - 2.5f, x, end - 0.9f, x - 1.5f, end, x - 3.5f, end);
                p.StartFigure(); p.AddBezier(x + 3.5f, top, x + 1.5f, top, x, top + 0.9f, x, top + 2.5f);
                p.StartFigure(); p.AddBezier(x, end - 2.5f, x, end - 0.9f, x + 1.5f, end, x + 3.5f, end);
                p.StartFigure(); p.AddLine(x - 1.5f, y, x + 1.5f, y);
                Lines(g, p, to);
            }
        }

        static void DrawCross(Graphics g, Grid to)
        {
            float m = to.Middle(16.5f);
            using (var p = new GraphicsPath())
            {
                p.AddLine(m, m - 6.5f, m, m + 6.5f); p.StartFigure(); p.AddLine(m - 6.5f, m, m + 6.5f, m);
                Lines(g, p, to);
            }
        }

        // Black lines about one point wide with a white edge.
        static void Lines(Graphics g, GraphicsPath p, Grid to)
        {
            using (var white = new Pen(Color.White, 3 * to.Line) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }) g.DrawPath(white, p);
            using (var black = new Pen(Color.Black, to.Line) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawPath(black, p);
        }

        // White with a black outline: slim fingers and a round palm.
        static PointF DrawHand(Graphics g)
        {
            using (var p = new GraphicsPath())
            {
                p.AddBezier(12.9f, 17.6f, 12.7f, 15.2f, 12.3f, 12.6f, 12.1f, 10.4f);      // index finger, up
                p.AddBezier(12.1f, 10.4f, 11.9f, 8.2f, 14.5f, 7.9f, 14.9f, 10.1f);
                p.AddLine(14.9f, 10.1f, 15.6f, 14.6f);
                p.AddBezier(15.6f, 14.6f, 15.3f, 12.3f, 17.9f, 12.1f, 18.2f, 14);          // the folded ones
                p.AddLine(18.2f, 14, 18.4f, 15.1f);
                p.AddBezier(18.4f, 15.1f, 18.2f, 13, 20.6f, 12.9f, 20.9f, 14.7f);
                p.AddLine(20.9f, 14.7f, 21, 15.8f);
                p.AddBezier(21, 15.8f, 21, 13.9f, 23.2f, 13.9f, 23.2f, 15.9f);
                p.AddBezier(23.2f, 15.9f, 23.3f, 18.6f, 22.9f, 20.4f, 21.9f, 22.2f);      // the palm
                p.AddBezier(21.9f, 22.2f, 20.4f, 24.9f, 15.4f, 25.1f, 13.6f, 22.5f);
                p.AddBezier(13.6f, 22.5f, 12.3f, 20.7f, 11.2f, 19.2f, 9.9f, 17.6f);       // the thumb
                p.AddBezier(9.9f, 17.6f, 8.8f, 16.1f, 10.4f, 14.7f, 11.6f, 16);
                p.AddLine(11.6f, 16, 12.9f, 17.6f);
                p.CloseFigure();
                using (var pen = new Pen(Color.Black, 2.4f) { LineJoin = LineJoin.Round }) g.DrawPath(pen, p);
                g.FillPath(Brushes.White, p);
                using (var pen = new Pen(Color.Black, 1) { StartCap = LineCap.Round, EndCap = LineCap.Round }) // between the fingers
                {
                    g.DrawLine(pen, 15.6f, 14.2f, 15.8f, 16.4f); g.DrawLine(pen, 18.35f, 14.6f, 18.45f, 16.6f); g.DrawLine(pen, 21, 15.4f, 21, 17);
                    g.DrawLine(pen, 12.85f, 16.9f, 12.95f, 18.2f);
                }
            }
            return new PointF(13.4f, 8.4f);
        }

        // Triangles pointing away from each other, with a gap between them.
        static void DrawEnds(Graphics g, Grid to, params float[] directions)
        {
            bool four = directions.Length > 2, slanted = directions[0] % 90 != 0; // a slanted one is a corner with level sides
            const float Slant = 0.70711f;
            float mid = to.Whole(16), inner = slanted ? 1.6f : to.Whole(four ? 5 : 2), tip = four ? 9.4f : slanted ? to.Whole(5.2f) / Slant : 7.6f, half = four ? 3.2f : slanted ? tip - inner : 4.4f;
            using (var p = new GraphicsPath())
            {
                foreach (float a in directions)
                    using (var one = new GraphicsPath()) using (var m = new Matrix())
                    {
                        AddSoft(one, 1.3f, tip, 0, inner, -half, inner, half);
                        m.Translate(mid, mid); m.Rotate(a); one.Transform(m); p.AddPath(one, false);
                    }
                Outlined(g, p, to);
            }
        }

        static void DrawForbidden(Graphics g, float x, float y)
        {
            using (var p = new GraphicsPath())
            {
                const float R = 4.5f; float d = R * 0.7071f;
                p.AddEllipse(x - R, y - R, 2 * R, 2 * R); p.StartFigure(); p.AddLine(x - d, y - d, x + d, y + d);
                using (var pen = new Pen(Color.White, 3.5f)) g.DrawPath(pen, p);
                using (var pen = new Pen(Color.FromArgb(105, 105, 105), 1.5f)) g.DrawPath(pen, p);
            }
        }

        static void DrawQuestion(Graphics g)
        {   // drawn as lines, not as text (no font: this PC has thousands of them)
            using (var p = new GraphicsPath())
            {
                p.AddBezier(12.7f, 13.2f, 12.7f, 8.6f, 19.3f, 8.6f, 19.3f, 13); p.AddBezier(19.3f, 13, 19.3f, 15.6f, 16, 15.4f, 16, 18.6f);
                p.StartFigure(); p.AddLine(16, 20.9f, 16, 22.9f);
                using (var white = new Pen(Color.White, 4) { StartCap = LineCap.Square, EndCap = LineCap.Square, LineJoin = LineJoin.Round }) g.DrawPath(white, p);
                using (var black = new Pen(Color.Black, 2)) g.DrawPath(black, p);
            }
        }

        // The spinning ball: six colours, their edges half circles from the middle to the rim.
        static void DrawBall(Graphics g, float x, float y, float r, float turn)
        {
            Color[] colours = { Color.FromArgb(240, 174, 60), Color.FromArgb(236, 88, 62), Color.FromArgb(176, 92, 206), Color.FromArgb(82, 154, 240), Color.FromArgb(104, 192, 66), Color.FromArgb(246, 212, 68) };
            GraphicsState s = g.Save();
            g.TranslateTransform(x, y); g.RotateTransform(turn * 360);
            for (int i = 0; i < 6; i++)
                using (var p = new GraphicsPath()) using (var b = new SolidBrush(colours[i]))
                {
                    HalfCircle(p, r, i * 60 - 90, true); p.AddArc(-r, -r, 2 * r, 2 * r, i * 60 - 90, 60); HalfCircle(p, r, i * 60 - 30, false);
                    p.CloseFigure();
                    using (var seam = new Pen(b, 0.15f)) g.DrawPath(seam, p); // no hairline between two colours
                    g.FillPath(b, p);
                }
            g.Restore(s);
        }

        // From the middle out to the rim at "angle", or back.
        static void HalfCircle(GraphicsPath p, float r, float angle, bool outward)
        {
            double a = angle * Math.PI / 180;
            var box = new RectangleF((float)Math.Cos(a) * r / 2 - r / 2, (float)Math.Sin(a) * r / 2 - r / 2, r, r);
            p.AddArc(box, outward ? angle + 180 : angle, outward ? 180 : -180);
        }
    }
}
