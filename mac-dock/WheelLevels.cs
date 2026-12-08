// Mouse wheel and two-finger scroll over a volume or brightness control. Each window handles its own wheel messages
// (no hooks). Settings (dock.txt): wheel-levels, wheel-levels-reverse.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace MacDock
{
    static class WheelLevels
    {
        const double Notch = 0.04; // 4% per mouse notch; touchpads send fractions of a notch

        static string lastKey;
        static double held;
        static int lastAt;

        public static bool On { get { return SetCfg.GetBool("wheel-levels", true); } }

        // The new level (0..1). The exact value is kept through a scroll, so small touchpad steps add up and a
        // device that applies writes late doesn't pull the level back.
        public static double Next(string key, double current, int delta, double min = 0)
        {
            int now = Environment.TickCount;
            if (key != lastKey || unchecked(now - lastAt) > 600) held = current;
            lastKey = key; lastAt = now;
            if (SetCfg.GetBool("wheel-levels-reverse", false)) delta = -delta;
            held = Math.Max(min, Math.Min(1, held + delta / 120.0 * Notch));
            return held;
        }

        // Master volume; returns the new level, or -1 without an output device.
        public static float Volume(int delta)
        {
            float now = Audio.Volume;
            if (now < 0) return -1;
            float v = (float)Next("volume", Audio.Muted ? 0 : now, delta);
            Audio.SetLatest(v);
            return v;
        }
    }

    sealed partial class TopBar
    {
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            RectangleF r;
            if (WheelLevels.On && iconRects.TryGetValue("sound", out r) && r.Contains(e.X / K, e.Y / K)) WheelLevels.Volume(e.Delta);
        }
    }

    sealed partial class GlassPanel
    {
        // True when the wheel was over a level slider (the panel and its expanded cards).
        bool LevelWheel(MouseEventArgs e)
        {
            if (!WheelLevels.On || closing || Opening) return false;
            MediaView v = media;
            if (v != null)
            {
                if (v.Moving || v.Goal == 0) return false;
                if (v.Sound && v.Level >= 0 && v.Volume.Contains(e.Location))
                {
                    float level = WheelLevels.Volume(e.Delta);
                    if (level >= 0) { v.Level = level; MediaRefresh(); }
                    return true;
                }
                if (v.Sheet != null && v.ScrollMax > 0) return false; // a long list scrolls instead
                for (int i = 0; i < v.Bars.Count; i++)
                {
                    DisplayBar bar = v.Bars[i];
                    if (!bar.Hit.Contains(e.Location)) continue;
                    double to = WheelLevels.Next("bar" + i, bar.Value, e.Delta);
                    bar.Set(to);
                    if (bar.Brightness) Displays.Announce((int)Math.Round(to * 100));
                    MediaRefresh();
                    return true;
                }
                if (v.Volume.Contains(e.Location) && v.Level >= 0)
                {
                    float level = WheelLevels.Volume(e.Delta);
                    if (level >= 0) { v.Level = level; MediaRefresh(); }
                    return true;
                }
                return false;
            }
            foreach (PanelRow r in rows)
            {
                if (r.Kind != RowKind.Slider || r.Off || r.ValueChanged == null || !r.Rect.Contains(e.Location)) continue;
                double value = WheelLevels.Next(r.Key ?? r.Text + r.Rect.Y, r.Value, e.Delta);
                r.Value = value;
                r.ValueChanged(value);
                // the island shows its brightness pop-up (volume changes raise theirs on their own)
                if (r.Sun) Displays.Announce((int)Math.Round(r.Value * 100));
                RenderContent();
                Compose();
                return true;
            }
            return false;
        }
    }

    sealed partial class IslandForm
    {
        // Controls card and header sliders, and the volume and brightness pop-ups.
        bool LevelWheel(ref Message m)
        {
            long w = m.WParam.ToInt64(), l = m.LParam.ToInt64();
            if (m.Msg != 0x020A || (w & 0x000C) != 0 || editing || !WheelLevels.On) return false; // Shift, Ctrl: other gestures
            if (gesture != Gesture.None && IslandTime.Now - gestureT <= GestureQuiet) return false; // a swipe passing over
            int delta = (short)((w >> 16) & 0xFFFF);
            Point at = PointToClient(new Point((short)(l & 0xFFFF), (short)((l >> 16) & 0xFFFF)));
            if (delta == 0 || StackScrolling(at)) return false;

            if (mode == Mode.Panel && TogglesOn && togSlider.Contains(at))
            {
                float v = WheelLevels.Volume(delta);
                if (v >= 0) { togVolume = v; togMuted = false; dragDirty = true; }
            }
            else if (mode == Mode.Panel && CardOnScreen("controls") && volumeRect.Contains(at))
            {
                float v = WheelLevels.Volume(delta);
                if (v >= 0) { ctlVolume = v; ctlHold = DateTime.Now.AddSeconds(2); }
            }
            else if (mode == Mode.Panel && CardOnScreen("controls") && ctlBright >= 0 && brightRect.Contains(at))
            {
                ctlBright = (float)WheelLevels.Next("brightness", ctlBright, delta);
                ctlHold = DateTime.Now.AddSeconds(2);
                Brightness.SetLatest((int)Math.Round(ctlBright * 100));
            }
            else if (mode == Mode.Toast && toastKind == 1) WheelLevels.Volume(delta);
            else if (mode == Mode.Toast && (toastKind == 6 || toastKind == ToastDisplays))
            {
                string over = null;
                if (toastKind == ToastDisplays) foreach (var t in popTracks) if (t.Value.Contains(at)) over = t.Key;
                List<DisplayInfo> list = Displays.List();
                DisplayInfo d = over != null ? list.Find(x => x.Id == over) : list.Find(x => x.Internal) ?? list.Find(x => x.Supported);
                if (d == null || d.Percent < 0) return false;
                int to = (int)Math.Round(100 * WheelLevels.Next("pop:" + d.Id, d.Percent / 100.0, delta, d.Internal ? 0 : Displays.Min / 100.0));
                if (over != null) Displays.Set(d.Id, to); else Brightness.SetLatest(to);
                if (toastKind == 6) Displays.Announce(to);
                else { until = DateTime.Now.AddSeconds(2.4); toastMoving = true; }
            }
            else return false;
            lastHover = DateTime.Now;
            Wake();
            return true;
        }
    }
}
