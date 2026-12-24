// Liquid Glass for the dock (custom glass only; with "Live blur" Windows draws the blur). LiquidGlass needs a picture of what
// is behind the dock, and the dock is always there. The Magnifier API photographs the screen without the windows it is told
// to leave out: the dock and whatever lies over it. Nothing is hidden from the screen, from screenshots or from recordings
// (excluding the dock from capture would make it blink in every screen share). The pictures are taken on a thread of their
// own; the dock is redrawn only when one differs from the last.
//
// The dock is redrawn at the display's rate while its icons magnify and its width changes with every frame. The straight
// middle of the glass does not depend on the width, so it is computed once per picture; only the two ends are new each frame.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace MacDock
{
    sealed class DockGlass : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
        delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attribute, out int value, int size);

        const int Blur = 4, Margin = 24;                         // as light a blur as the Control Center's
        const int Rest = 250, Quick = 60, Settle = 500;          // ms between looks; while things move; until they stand still
        const int DeskEvery = 2000;                              // ms between pictures of a desktop that stands still

        readonly Form dock;
        readonly Func<Rectangle> pill;                            // the resting glass on the screen across the whole window
        readonly Func<bool> inSight;                              // the dock is not hidden
        readonly Action changed;
        readonly Timer look = new Timer { Interval = Rest };
        bool running, disposed; int ranAt;
        volatile int hurryUntil = Environment.TickCount;          // pictures at every look until then

        // Written by the worker, one at a time.
        string seen = ""; int shotAt; byte[] last; Rectangle lastAt;

        Bitmap behind; Rectangle behindAt;                        // UI thread: the picture and where it sits on the screen
        float mean; bool bright;
        Bitmap middle; string middleKey;

        public DockGlass(Form dock, Func<Rectangle> pill, Func<bool> inSight, Action changed)
        {
            this.dock = dock; this.pill = pill; this.inSight = inSight; this.changed = changed;
            look.Tick += (s, e) => Look();
            look.Start();
        }

        // There is a picture for this place. After a move to another screen the old one shows somewhere else entirely; a dock
        // that only grew a little keeps its glass until the next picture.
        public bool Fits(Rectangle strip)
        {
            if (behind == null || LiveBlur.On || strip.Width < 8) return false;
            Rectangle both = Rectangle.Intersect(strip, behindAt);
            return both.Height >= strip.Height - 2 && both.Width >= strip.Width * 3 / 4;
        }

        // The glass is bright (light theme over something white): marks on it are dark.
        public bool Bright { get { return bright && Fits(pill()); } }

        // Another wallpaper or theme: follow the change until its fade is over.
        public void Refresh() { Hurry(2500); }
        void Hurry(int ms) { hurryUntil = unchecked(Environment.TickCount + ms); look.Interval = Quick; }

        sealed class Shot { public Bitmap Picture; public Rectangle At; }

        void Look()
        {
            if (disposed || !dock.IsHandleCreated) return;
            if (running && unchecked(Environment.TickCount - ranAt) < 5000) return; // an answer lost with an old window handle is not waited for
            if (LiveBlur.On)
            {
                if (behind != null) { Drop(); last = null; changed(); }
                return;
            }
            if (!dock.Visible || !inSight()) { Hurry(Settle); return; } // what is behind it may be another page when it comes back
            Rectangle strip = pill();
            if (strip.Width < 8 || strip.Height < 8 || PopAnim.Busy) return;
            IntPtr h = dock.Handle;
            Rectangle screen = Screen.FromHandle(h).Bounds;
            running = true; ranAt = Environment.TickCount;
            Post(() =>
            {
                Shot shot = null;
                try { shot = Work(h, strip, screen); } catch (Exception ex) { DockLog.Swallowed(ex); }
                try { dock.BeginInvoke(new Action(() => Take(shot))); }
                catch (InvalidOperationException) { if (shot != null) shot.Picture.Dispose(); } // the dock is closing
            });
        }

        void Take(Shot shot)
        {
            running = false;
            if (disposed) { if (shot != null) shot.Picture.Dispose(); return; }
            int next = unchecked(hurryUntil - Environment.TickCount) > 0 ? Quick : Rest;
            if (look.Interval != next) look.Interval = next;
            if (shot == null) return;
            Drop();
            behind = shot.Picture; behindAt = shot.At;
            changed();
        }

        void Drop()
        {
            if (behind != null) { behind.Dispose(); behind = null; }
            if (middle != null) { middle.Dispose(); middle = null; }
            middleKey = null;
        }

        // ---- worker ----

        Control worker;                                           // lives on the worker's thread
        void Post(Action work)
        {
            if (worker == null)
            {
                var ready = new ManualResetEventSlim();
                var t = new Thread(() =>
                {
                    var c = new Control(); IntPtr made = c.Handle; worker = c; ready.Set();
                    Application.Run();
                });
                t.IsBackground = true; t.Name = "Dock glass"; t.SetApartmentState(ApartmentState.STA);
                t.Start();
                ready.Wait();
            }
            worker.BeginInvoke(work);
        }

        Shot Work(IntPtr h, Rectangle strip, Rectangle screen)
        {
            bool app;
            var over = new List<IntPtr> { h };
            string now = strip + Behind(h, strip, over, out app);
            int t = Environment.TickCount;
            if (now != seen) { seen = now; hurryUntil = unchecked(t + Settle); }
            bool moving = unchecked(hurryUntil - t) > 0 || app || WpLayer.VideoPlaying;
            if (last != null && !moving && unchecked(t - shotAt) < DeskEvery) return null;
            shotAt = t;

            Rectangle cap = Rectangle.Intersect(Rectangle.Inflate(strip, Margin, Margin), screen);
            if (cap.Width < 8 || cap.Height < 8) return null;
            using (Bitmap small = lens.Copy(cap, over, Blur))
            {
                if (small == null) return null;
                byte[] bytes = Bytes(small);
                if (cap == lastAt && Same(bytes, last)) return null;
                last = bytes; lastAt = cap;
                return new Shot { Picture = FastBlur.Grow(small, cap.Width, cap.Height, null), At = cap };
            }
        }

        readonly ScreenLens lens = new ScreenLens();

        // The windows behind the strip, from the top down to the desktop. "over" gets those lying over the dock.
        static string Behind(IntPtr dock, Rectangle strip, List<IntPtr> over, out bool app)
        {
            var list = new System.Text.StringBuilder();
            bool below = false, any = false;
            var cls = new System.Text.StringBuilder(64);
            EnumWindows((h, l) =>
            {
                if (h == dock) { below = true; return true; }
                if (!IsWindowVisible(h) || IsIconic(h)) return true;
                RECT r;
                if (!GetWindowRect(h, out r)) return true;
                Rectangle at = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
                if (!at.IntersectsWith(strip)) return true;
                int cloaked;
                if (DwmGetWindowAttribute(h, 14, out cloaked, 4) == 0 && cloaked != 0) return true;
                if (!below) { if (over.Count < 32) over.Add(h); return true; }
                cls.Length = 0; GetClassName(h, cls, 64);
                string name = cls.ToString();
                if (name == "Progman" || name == "WorkerW") return false; // the desktop: nothing further down shows
                any = true;
                list.Append('|').Append(h.ToInt64()).Append(at);
                return true;
            }, IntPtr.Zero);
            app = any;
            return list.ToString();
        }

        static byte[] Bytes(Bitmap b)
        {
            BitmapData d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
            try { var all = new byte[d.Stride * d.Height]; Marshal.Copy(d.Scan0, all, 0, all.Length); return all; }
            finally { b.UnlockBits(d); }
        }

        static bool Same(byte[] a, byte[] b)
        {
            if (b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (Math.Abs(a[i] - b[i]) > 2) return false;
            return true;
        }

        // ---- UI thread ----

        // Draws the glass at "to" (whole pixels of the window's surface). "rest": where it sits on the screen when the dock is
        // out: the picture belongs there, and glides along while the dock slides away.
        public void Draw(Graphics g, Rectangle to, Rectangle rest, float radius, float scale)
        {
            Rectangle strip = pill();
            float bezel = Math.Max(4f, Math.Min(24f * scale, Math.Min(radius, rest.Height * 0.38f)));
            int end = (int)Math.Ceiling(Math.Max(radius, bezel)) + 2;
            if (to.Width < 2 * end + 2) return;

            var wide = new Rectangle(strip.Left - behindAt.Left - end, rest.Top - behindAt.Top, strip.Width + 2 * end, rest.Height);
            string key = wide + " " + radius + " " + scale + Theme.Light + Styles.ClearWidgets;
            if (middle == null || middleKey != key)
            {
                if (middle != null) middle.Dispose();
                mean = LiquidGlass.Average(behind, new Rectangle(wide.Left + end, wide.Top, strip.Width, wide.Height));
                bright = Theme.Light && mean > (bright ? 192 : 208); // two limits: a page near one must not flip it back and forth
                middle = LiquidGlass.Render(behind, wide, radius, scale, bright, false, Ceiling, Styles.ClearWidgets, mean, bezel, end, end + strip.Width);
                middleKey = key;
            }

            var at = new Rectangle(rest.Left - behindAt.Left, rest.Top - behindAt.Top, to.Width, rest.Height);
            GraphicsState st = g.Save();
            g.ResetTransform();
            g.InterpolationMode = InterpolationMode.NearestNeighbor; g.PixelOffsetMode = PixelOffsetMode.Half; // 1:1 copies
            g.DrawImage(middle, new Rectangle(to.Left + end, to.Top, to.Width - 2 * end, to.Height), rest.Left + end - strip.Left, 0, to.Width - 2 * end, to.Height, GraphicsUnit.Pixel);
            using (Bitmap left = LiquidGlass.Render(behind, at, radius, scale, bright, false, Ceiling, Styles.ClearWidgets, mean, bezel, 0, end))
                g.DrawImage(left, new Rectangle(to.Left, to.Top, end, to.Height), 0, 0, end, to.Height, GraphicsUnit.Pixel);
            using (Bitmap right = LiquidGlass.Render(behind, at, radius, scale, bright, false, Ceiling, Styles.ClearWidgets, mean, bezel, to.Width - end, to.Width))
                g.DrawImage(right, new Rectangle(to.Right - end, to.Top, end, to.Height), 0, 0, end, to.Height, GraphicsUnit.Pixel);
            g.Restore(st);
        }

        static float Ceiling { get { return Theme.Light ? 170 : 128; } } // icons carry their own background: only the dots need contrast

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            look.Dispose();
            Drop();
            if (worker != null) try { worker.BeginInvoke(new Action(() => { lens.Close(); Application.ExitThread(); })); } catch (InvalidOperationException) { }
        }
    }
}
