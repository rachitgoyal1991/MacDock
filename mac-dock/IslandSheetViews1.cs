// Expanded views, batch 1: Now Playing and Weather (Reminders is in IslandReminders.cs, Quick Note is in QuickNotesView.cs).

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace MacDock
{
    sealed partial class IslandForm
    {
        internal sealed partial class NowPlayingView : SheetView
        {
            public override string Title { get { return "Now Playing"; } }
            public override string Symbol { get { return "music"; } }
            public override Color Tint { get { return SysPink; } }
            public override int RefreshMs { get { return kept != null ? 100 : 500; } }

            void Cover(Graphics g, MediaInfo m, RectangleF box, float radius, int a)
            {
                S.Round(g, box, radius, IslandSheet.A(IslandTheme.InkA(40), a));
                Bitmap cover = m.Art;
                if (cover != null)
                    using (var path = Layered.RoundedRect(box, radius))
                    using (var brush = new TextureBrush(cover, WrapMode.TileFlipXY))
                    {
                        float k = Math.Max(box.Width / cover.Width, box.Height / cover.Height);
                        brush.TranslateTransform(box.Left + (box.Width - cover.Width * k) / 2, box.Top + (box.Height - cover.Height * k) / 2);
                        brush.ScaleTransform(k, k);
                        g.FillPath(brush, path);
                    }
                else IslandSharp.Stack(g, "music", box.Left + box.Width / 2, box.Top + box.Height / 2, 3f * box.Width / 176, S.Gray(a));
            }

            void Scrubber(Graphics g, float left, float y, float w, int a)
            {
                float s = S.Ds;
                MediaTimeline t = MediaFeed.Timeline;
                if (t == null || t.Duration <= 0) return;
                double pos = t.Now;
                S.Slider(g, new RectangleF(left, y, w, 6 * s), (float)(pos / t.Duration), S.White(a), a, t.CanSeek ? (Action<float>)(f => MediaFeed.Seek(f * t.Duration)) : null);
                S.Say(g, Time(pos), S.Caption, S.Gray(a), new RectangleF(left, y + 9 * s, 80 * s, 18 * s));
                S.Say(g, "-" + Time(t.Duration - pos), S.Caption, S.Gray(a), new RectangleF(left + w - 80 * s, y + 9 * s, 80 * s, 18 * s), StringAlignment.Far);
            }

            void Volume(Graphics g, float left, float y, float w, int a)
            {
                float s = S.Ds, volume = Audio.Volume;
                if (volume < 0) return;
                IslandSharp.Cc(g, "speaker0", left + 8 * s, y + 3 * s, 0.8f * s, S.Gray(a));
                IslandSharp.Cc(g, "speakerwave", left + w - 8 * s, y + 3 * s, 0.8f * s, S.Gray(a));
                S.Slider(g, new RectangleF(left + 28 * s, y, w - 60 * s, 6 * s), volume, S.White(a), a, f => Audio.Volume = f);
                S.AddWheel(Rectangle.Round(new RectangleF(left, y - 10 * s, w, 26 * s)), "volume", volume, f => Audio.Volume = f);
            }

            static string Time(double seconds) { var t = TimeSpan.FromSeconds(Math.Max(0, seconds)); return (t.TotalHours >= 1 ? (int)t.TotalHours + ":" + t.Minutes.ToString("00") : t.Minutes.ToString()) + ":" + t.Seconds.ToString("00"); }

            void Transport(Graphics g, float cx, float cy, string glyph, float scale, int a, Action act)
            {
                var r = new RectangleF(cx - 23 * S.Ds, cy - 23 * S.Ds, 46 * S.Ds, 46 * S.Ds);
                if (!PressFx.On && r.Contains(S.Pointer)) S.Dot(g, IslandSheet.A(IslandTheme.InkA(36), a), cx, cy, 46 * S.Ds);
                IslandGlyphs.DrawSharp(g, glyph, cx, cy, scale * S.Ds, S.White(a));
                S.AddRoundHit(Rectangle.Round(r), () => { act(); S.Changed(); });
            }
        }

    }
}
