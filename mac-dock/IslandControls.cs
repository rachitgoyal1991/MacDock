// Home-style controls card: Wi-Fi, Bluetooth, Night Light and Mobile hotspot, with brightness and volume sliders.
// Public Windows APIs only (radios, WMI brightness, Core Audio, tethering manager). Switch: island-controls.
// Touchpad pinch and spread: switch island-pinch.

using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MacDock
{
    // Mobile hotspot through the public tethering manager. Null state: no internet connection to share, or not allowed.
    static class Hotspot
    {
        static object Manager()
        {
            Type info = Rt.Winrt("Windows.Networking.Connectivity.NetworkInformation");
            object profile = Rt.CallStatic(info, "GetInternetConnectionProfile");
            if (profile == null) return null;
            return Rt.CallStatic(Rt.Winrt("Windows.Networking.NetworkOperators.NetworkOperatorTetheringManager"), "CreateFromConnectionProfile", profile);
        }

        public static bool? IsOn()
        {
            try { object m = Manager(); return m == null ? (bool?)null : Rt.Get(m, "TetheringOperationalState").ToString() == "On"; }
            catch { return null; }
        }

        public static void Set(bool on)
        {
            object m = Manager();
            if (m != null) Rt.CallAsync(m, on ? "StartTetheringAsync" : "StopTetheringAsync");
        }
    }

    sealed partial class IslandForm
    {
        static bool ControlsOn { get { return SetCfg.GetBool("island-controls", true); } }

        readonly bool?[] ctlState = new bool?[4]; // Wi-Fi, Bluetooth, Night Light, Hotspot
        float ctlBright = -1, ctlVolume = -1;     // 0..1, or -1 when Windows offers no such control
        volatile bool ctlReading;
        DateTime ctlRead = DateTime.MinValue, ctlHold = DateTime.MinValue;
        Rectangle brightRect, volumeRect;
        int ctlDrag;                              // 0 none, 1 brightness, 2 volume

        void RegisterControlsCard() { More("controls", 47, () => ControlsOn, DrawControlsCard); }

        void ControlsRefresh()
        {
            if (ctlReading || (DateTime.Now - ctlRead).TotalSeconds < 5 || DateTime.Now < ctlHold) return;
            ctlReading = true;
            Task.Run(() =>
            {
                var s = new bool?[4];
                float bright = -1, volume = -1;
                try
                {
                    s[0] = DeviceFeed.RadioOn("WiFi"); s[1] = DeviceFeed.RadioOn("Bluetooth"); s[2] = NightLight.IsOn(); s[3] = Hotspot.IsOn();
                    int b = Brightness.Get(); bright = b < 0 ? -1 : b / 100f;
                    volume = Audio.Volume;
                }
                catch (Exception ex) { Program.Log(ex); }
                try
                {
                    BeginInvoke((Action)delegate
                    {
                        if (DateTime.Now >= ctlHold) { Array.Copy(s, ctlState, 4); ctlBright = bright; ctlVolume = volume; }
                        ctlRead = DateTime.Now; ctlReading = false; Wake();
                    });
                }
                catch { ctlReading = false; }
            });
        }

        void ControlsFlip(int i)
        {
            if (ctlState[i] == null) return;
            bool want = !ctlState[i].Value;
            ctlState[i] = want;
            ctlHold = DateTime.Now.AddSeconds(5);
            Task.Run(() =>
            {
                try
                {
                    if (i == 2) NightLight.Set(want);
                    else if (i == 3) Hotspot.Set(want);
                    else DeviceFeed.SetRadio(i == 0 ? "WiFi" : "Bluetooth", want);
                }
                catch (Exception ex) { Program.Log(ex); }
                ctlRead = DateTime.MinValue;
            });
            togRead = DateTime.MinValue; // the header strip follows
            Wake();
        }

        void DrawControlsCard(IslandCardContext c, RectangleF r)
        {
            ControlsRefresh();
            float s = c.Scale, slot = (r.Width - 36) / 4f, d = 26 * s;
            string[] glyph = { "wifi", "bluetooth", "warm", "hotspot" }, label = { "Wi-Fi", "Bluetooth", "Night Light", "Hotspot" };
            Color[] lit = { SysBlue, SysBlue, SysOrange, SysGreen };
            for (int i = 0; i < 4; i++)
            {
                int n = i;
                float x = r.Left + 18 + i * slot;
                var circle = new RectangleF(x + (slot - d) / 2, r.Top + 2 * s, d, d);
                bool on = ctlState[i] == true;
                using (var b = new SolidBrush(c.Fade(on ? lit[i] : IslandTheme.InkA(46)))) c.G.FillEllipse(b, circle);
                Color ink = c.Fade(ctlState[i] == null ? IslandTheme.InkA(90) : IslandTheme.Ink);
                if (i == 3) DrawHotspotGlyph(c.G, circle.X + d / 2, circle.Y + d / 2, d / 36f, ink);
                else IslandSharp.Cc(c.G, glyph[i], circle.X + d / 2, circle.Y + d / 2, d / 36f, ink);
                CardText(c, label[i], tinyFont, on ? IslandTheme.Ink : Secondary, x - 2, circle.Bottom + 4 * s, slot + 4, 14 * s, StringAlignment.Center);
                c.AddHit(Rectangle.Round(new RectangleF(x, circle.Top, slot, d + 18 * s)), () => ControlsFlip(n));
            }
            brightRect = ControlSlider(c, r, r.Top + 50 * s, "sun", ctlBright);
            volumeRect = ControlSlider(c, r, r.Top + 71 * s, "speaker", ctlVolume);
        }

        Rectangle ControlSlider(IslandCardContext c, RectangleF r, float top, string glyph, float value)
        {
            float s = c.Scale, h = 16 * s;
            var track = new RectangleF(r.Left + 40, top + h / 2 - 2.5f * s, r.Width - 58, 5 * s);
            Bar(c, track.X, track.Y, track.Width, track.Height, Math.Max(0, value), IslandTheme.Ink);
            IslandSharp.Cc(c.G, glyph, r.Left + 18 + h / 2, top + h / 2, h / 34f, c.Fade(IslandTheme.InkA(value < 0 ? 70 : 220)));
            if (value < 0) return Rectangle.Empty;
            SliderKnob.Draw(c.G, track, value, ctlDrag == (glyph == "sun" ? 1 : 2), s * 0.75f, c.Fade(IslandTheme.Ink), c.Fade(IslandTheme.InkA(46)), "card-" + glyph, () => { dragDirty = true; Wake(); });
            var hit = Rectangle.Round(RectangleF.Inflate(track, 0, 8 * s));
            c.AddHit(hit, () => { });
            return hit;
        }

        void DrawHotspotGlyph(Graphics g, float cx, float cy, float s, Color c)
        {
            IslandSharp.Run(g, cx, cy, 36 * s, c, (o, x, y, k) => DrawHotspotGlyphArt(o, x, y, s, k));
        }

        void DrawHotspotGlyphArt(Graphics g, float cx, float cy, float s, Color c)
        {
            using (var p = new Pen(c, 1.8f * s) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round })
            using (var b = new SolidBrush(c))
            {
                g.FillEllipse(b, cx - 2.2f * s, cy - 2.2f * s, 4.4f * s, 4.4f * s);
                foreach (float rad in new[] { 6f, 10.5f })
                {
                    var box = new RectangleF(cx - rad * s, cy - rad * s, 2 * rad * s, 2 * rad * s);
                    g.DrawArc(p, box, 140, 80); g.DrawArc(p, box, -40, 80);
                }
            }
        }

        bool ControlsMouseDown(MouseEventArgs e)
        {
            ctlDrag = 0;
            if (mode != Mode.Panel || !CardOnScreen("controls")) return false;
            ctlDrag = brightRect.Contains(e.Location) ? 1 : volumeRect.Contains(e.Location) ? 2 : 0;
            if (ctlDrag == 0) return false;
            ControlsSlide(e.X);
            return true;
        }

        bool ControlsMouseMove(MouseEventArgs e)
        {
            if (ctlDrag == 0) return false;
            if (e.Button != MouseButtons.Left) { ctlDrag = 0; return false; }
            ControlsSlide(e.X);
            return true;
        }

        bool ControlsMouseUp()
        {
            if (ctlDrag == 0) return false;
            ctlDrag = 0;
            Wake(); // the knob goes back to its resting shape
            return true;
        }

        void ControlsSlide(int x)
        {
            Rectangle t = ctlDrag == 1 ? brightRect : volumeRect;
            float v = Math.Max(0, Math.Min(1, (x - t.Left) / (float)Math.Max(1, t.Width)));
            if (ctlDrag == 1) { ctlBright = v; Brightness.SetLatest((int)Math.Round(v * 100)); }
            else { ctlVolume = v; Audio.SetLatest(v); }
            ctlHold = DateTime.Now.AddSeconds(2);
            lastHover = DateTime.Now;
            Wake();
        }

        // ---------- touchpad pinch / spread ----------

        double pinchAt;
        int pinchSum;
        bool pinchDone;

        // A precision touchpad reports pinch as Ctrl + wheel. Spread opens the island (or the card under it),
        // pinch closes it.
        bool PinchWheel(ref Message m)
        {
            long w = m.WParam.ToInt64();
            if (m.Msg != 0x020A || (w & 0x0008) == 0 || !SetCfg.GetBool("island-pinch", true) || editing) return false;
            double now = IslandTime.Now;
            if (now - pinchAt > 0.25) { pinchSum = 0; pinchDone = false; }
            pinchAt = now;
            lastHover = DateTime.Now;
            pinchSum += (short)((w >> 16) & 0xFFFF);
            if (pinchDone || Math.Abs(pinchSum) < 90) return true;
            pinchDone = true;
            if (pinchSum > 0)
            {
                if (mode != Mode.Panel) { mode = Mode.Panel; Feed.Unread = 0; gestureShut = false; }
                else if (HomeTab && IslandStack.On && stackId != null && IslandSheet.Has(stackId)) ExpandCard(stackId);
            }
            else { mode = Mode.Idle; gestureShut = true; }
            Wake();
            return true;
        }
    }
}
