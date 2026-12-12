// Shuffle and repeat for the expanded Now Playing card, through the Windows media session (SMTC). A button shows
// only when the player says it supports it. Repeat cycles off, all, one.

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading.Tasks;

namespace MacDock
{
    // Never changed once published.
    sealed class MediaModes
    {
        public bool CanShuffle, CanRepeat, Shuffle;
        public int Repeat; // MediaPlaybackAutoRepeatMode: 0 off, 1 this track, 2 the whole list
    }

    static partial class MediaFeed
    {
        public static volatile MediaModes Modes;
        static volatile MediaModes asked; // shown briefly, until the app reports the change
        static DateTime askedAt;
        static string loggedModes;

        // Called from PollNow (background thread) with the current session; during a track change the last answer stays.
        static void ReadModes(object s)
        {
            try
            {
                object info = Rt.Call(s, "GetPlaybackInfo"), controls = Rt.Get(info, "Controls");
                object shuffle = Rt.Get(info, "IsShuffleActive"), repeat = Rt.Get(info, "AutoRepeatMode");
                var m = new MediaModes
                {
                    CanShuffle = (bool)Rt.Get(controls, "IsShuffleEnabled"),
                    CanRepeat = (bool)Rt.Get(controls, "IsRepeatEnabled"),
                    Shuffle = shuffle != null && (bool)shuffle,
                    Repeat = repeat == null ? 0 : Convert.ToInt32(repeat)
                };
                string line = "Media modes: shuffle " + (m.CanShuffle ? (m.Shuffle ? "on" : "off") : "unsupported") + ", repeat " + (m.CanRepeat ? m.Repeat.ToString() : "unsupported");
                if (line != loggedModes) { loggedModes = line; Program.Log(line); }
                MediaModes want = asked;
                if (want != null && (DateTime.UtcNow - askedAt).TotalSeconds < 3 && (want.Shuffle != m.Shuffle || want.Repeat != m.Repeat)) return;
                asked = null;
                Modes = m;
            }
            catch { Modes = null; }
        }

        public static void ToggleShuffle()
        {
            MediaModes m = Modes;
            if (m == null || !m.CanShuffle) return;
            bool on = !m.Shuffle;
            Ask(new MediaModes { CanShuffle = true, CanRepeat = m.CanRepeat, Shuffle = on, Repeat = m.Repeat }, "TryChangeShuffleActiveAsync", on);
        }

        public static void CycleRepeat()
        {
            MediaModes m = Modes;
            if (m == null || !m.CanRepeat) return;
            int next = m.Repeat == 0 ? 2 : m.Repeat == 2 ? 1 : 0;
            Type mode = Rt.Winrt("Windows.Media.MediaPlaybackAutoRepeatMode");
            if (mode == null) return;
            Ask(new MediaModes { CanShuffle = m.CanShuffle, CanRepeat = true, Shuffle = m.Shuffle, Repeat = next }, "TryChangeAutoRepeatModeAsync", Enum.ToObject(mode, next));
        }

        static void Ask(MediaModes shown, string method, object value)
        {
            object s = session;
            if (s == null) return;
            askedAt = DateTime.UtcNow;
            Modes = asked = shown;
            Task.Run(() => { try { Rt.Call(s, method, value); } catch (Exception e) { Program.Log("Media " + method + ": " + e.Message); } });
        }
    }

    sealed partial class IslandForm
    {
        internal sealed partial class NowPlayingView
        {
            // Outside the transport buttons: shuffle on the left, repeat on the right.
            void ModeButtons(Graphics g, float cx, float cy, int a)
            {
                MediaModes m = MediaFeed.Modes;
                if (m == null) return;
                if (m.CanShuffle) ModeButton(g, cx - 150 * S.Ds, cy, m.Shuffle, false, false, a, MediaFeed.ToggleShuffle);
                if (m.CanRepeat) ModeButton(g, cx + 150 * S.Ds, cy, m.Repeat != 0, true, m.Repeat == 1, a, MediaFeed.CycleRepeat);
            }

            void ModeButton(Graphics g, float cx, float cy, bool on, bool repeat, bool one, int a, Action act)
            {
                float s = S.Ds;
                var r = new RectangleF(cx - 18 * s, cy - 18 * s, 36 * s, 36 * s);
                if (on) S.Dot(g, IslandSheet.A(Color.FromArgb(!PressFx.On && r.Contains(S.Pointer) ? 90 : 56, Tint), a), cx, cy, 36 * s);
                else if (!PressFx.On && r.Contains(S.Pointer)) S.Dot(g, IslandSheet.A(IslandTheme.InkA(36), a), cx, cy, 36 * s);
                Color c = on ? IslandSheet.A(Tint, a) : S.Gray(a);
                var st = g.Save();
                g.TranslateTransform(cx, cy); g.ScaleTransform(s, s);
                using (var pen = new Pen(c, IslandTheme.GlyphStroke) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                {
                    if (repeat)
                    {
                        // Two halves of a rounded loop, each ending in an arrow head.
                        using (var top = new GraphicsPath())
                        {
                            top.AddArc(-9, -6, 8, 8, 180, 90); top.AddLine(-5, -6, 7, -6);
                            g.DrawPath(pen, top);
                        }
                        using (var low = new GraphicsPath())
                        {
                            low.AddArc(1, -2, 8, 8, 0, 90); low.AddLine(5, 6, -7, 6);
                            g.DrawPath(pen, low);
                        }
                        g.DrawLines(pen, new[] { new PointF(4.5f, -9), new PointF(7.5f, -6), new PointF(4.5f, -3) });
                        g.DrawLines(pen, new[] { new PointF(-4.5f, 3), new PointF(-7.5f, 6), new PointF(-4.5f, 9) });
                    }
                    else
                    {
                        g.DrawBezier(pen, -9, -5, -1, -5, 0, 5, 8, 5);
                        g.DrawBezier(pen, -9, 5, -1, 5, 0, -5, 8, -5);
                        g.DrawLines(pen, new[] { new PointF(5.5f, -8), new PointF(8.5f, -5), new PointF(5.5f, -2) });
                        g.DrawLines(pen, new[] { new PointF(5.5f, 2), new PointF(8.5f, 5), new PointF(5.5f, 8) });
                    }
                }
                g.Restore(st);
                if (one) // repeat-one badge
                {
                    float bx = cx + 9 * s, by = cy - 9 * s;
                    S.Dot(g, IslandSheet.A(Tint, a), bx, by, 12 * s);
                    using (var pen = new Pen(IslandSheet.A(IslandTheme.Ink, a), 1.4f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                        g.DrawLines(pen, new[] { new PointF(bx - 1.6f * s, by - 1.4f * s), new PointF(bx + 0.4f * s, by - 3 * s), new PointF(bx + 0.4f * s, by + 3 * s) });
                }
                S.AddRoundHit(Rectangle.Round(r), () => { act(); S.Changed(); });
            }
        }
    }
}
