// Brightness pop-up with several displays: one draggable slider per screen and the Link displays switch.
// Raised when Windows reports a panel change it did not get from us (brightness keys, auto brightness).

using System;
using System.Collections.Generic;
using System.Drawing;

namespace MacDock
{
    sealed partial class IslandForm
    {
        const int ToastDisplays = 44;
        const int DisplayRow = 46, DisplayPad = 10, LinkRow = 38;
        readonly Dictionary<string, Spring> popBars = new Dictionary<string, Spring>(); // eased fill per display
        readonly Dictionary<string, Rectangle> popTracks = new Dictionary<string, Rectangle>(); // drag areas, design units
        string popDrag, popOver;                 // display id being dragged / under the pointer

        // The pop-up stays while the pointer is on it or a slider is held; its timer restarts when both end.
        bool HoldDisplayPop(bool hover)
        {
            if (mode != Mode.Toast || toastKind != ToastDisplays) { popDrag = popOver = null; return false; }
            if (popDrag != null && (MouseButtons & System.Windows.Forms.MouseButtons.Left) == 0) popDrag = null;
            if (!hover && popDrag == null) { popOver = null; return false; }
            until = DateTime.Now.AddSeconds(2.4);
            return true;
        }

        bool StepDisplayBars(double dt)
        {
            bool done = true;
            foreach (DisplayInfo d in popDisplays = Displays.List())
            {
                double target = Math.Max(0, d.Percent) / 100.0;
                Spring s;
                if (!popBars.TryGetValue(d.Id, out s)) s = new Spring(target * 0.4);
                s.Step(target, 22, 1.0, dt);
                if (s.IsSettled(target, 0.003)) s = new Spring(target); else done = false;
                popBars[d.Id] = s;
            }
            return done;
        }

        bool DisplayPopMouseDown(System.Windows.Forms.MouseEventArgs e)
        {
            if (mode != Mode.Toast || toastKind != ToastDisplays) return false;
            foreach (var t in popTracks)
                if (t.Value.Contains(e.Location)) { popDrag = t.Key; Capture = true; DisplaySlide(e.X); return true; }
            return false;
        }

        bool DisplayPopMouseMove(System.Windows.Forms.MouseEventArgs e)
        {
            if (mode != Mode.Toast || toastKind != ToastDisplays) { popDrag = popOver = null; return false; }
            if (popDrag != null && e.Button != System.Windows.Forms.MouseButtons.Left) popDrag = null;
            if (popDrag != null) { DisplaySlide(e.X); return true; }
            string over = null;
            foreach (var t in popTracks) if (t.Value.Contains(e.Location)) over = t.Key;
            if (over != popOver) { popOver = over; Redraw(); }
            return false;
        }

        bool DisplayPopMouseUp()
        {
            if (popDrag == null) return false;
            popDrag = null; Capture = false;
            until = DateTime.Now.AddSeconds(2.4);
            Redraw();
            return true;
        }

        const int TrackSlack = 10; // the drag area reaches past both ends of the bar

        void DisplaySlide(int x)
        {
            Rectangle area;
            if (!popTracks.TryGetValue(popDrag, out area)) return;
            double v = Math.Max(0, Math.Min(1, (x - area.Left - TrackSlack) / (double)Math.Max(1, area.Width - 2 * TrackSlack)));
            Displays.Set(popDrag, (int)Math.Round(v * 100)); // clamps externals; the write happens off this thread
            int now = Displays.PercentOf(popDrag);
            if (now >= 0) popBars[popDrag] = new Spring(now / 100.0); // the held bar follows the pointer exactly
            until = DateTime.Now.AddSeconds(2.4);
            lastHover = DateTime.Now;
            toastMoving = true; // linked bars ease on the island's vsync frames
            Wake();
        }
        List<DisplayInfo> popDisplays = new List<DisplayInfo>();
        int lastPanelSerial;

        bool PopLinkShown { get { return popDisplays.Exists(d => !d.Internal && d.Supported); } }
        int DisplayPopHeight { get { return DisplayPad * 2 + popDisplays.Count * DisplayRow + (PopLinkShown ? LinkRow : 0); } }

        void CheckBrightness()
        {
            int serial = Displays.PanelSerial;
            if (serial == lastPanelSerial) return;
            lastPanelSerial = serial;
            if (!IslandCfg.BrightOn) return;
            int b = Displays.PanelLevel;
            popDisplays = Displays.List();
            if (popDisplays.Count < 2) ShowToast("Brightness", b + "%", IslandTheme.Ink, 6, b / 100.0, 1.6, null, null);
            else
            {
                if (mode != Mode.Toast || toastKind != ToastDisplays) popBars.Clear(); // a new pop-up fills its bars in
                ShowToast("Brightness", "", IslandTheme.Ink, ToastDisplays, b / 100.0, 2.4, "sunmin", null);
            }
        }

        void DrawDisplayPop(Graphics g, RectangleF pill, int alpha)
        {
            popDisplays = Displays.List(); // linked levels move while the pop-up is up
            popTracks.Clear();
            float left = (float)Math.Round(pill.Left + 18), right = (float)Math.Round(pill.Right - 18), y = (float)Math.Round(pill.Top + DisplayPad);
            float arrive = (float)Math.Max(0, Math.Min(1, (aPop.Value - 0.55) / 0.45)); // rows settle into place as it opens
            using (var title = new SolidBrush(A(IslandTheme.TextPrimary, alpha)))
            using (var detail = new SolidBrush(A(IslandTheme.TextSecondary, alpha)))
            {
                int row = 0;
                foreach (DisplayInfo d in popDisplays)
                {
                    float top = y + (1 - arrive) * 5 * (row++ + 1);
                    bool known = d.Supported && d.Percent >= 0, held = popDrag == d.Id, hot = held || popOver == d.Id;
                    Spring s;
                    double level = !known ? 0 : popBars.TryGetValue(d.Id, out s) ? s.Value : d.Percent / 100.0 * 0.4;
                    level = Math.Max(0, Math.Min(1, level));

                    // First line: name left, percent right, on one baseline. Second: the slider under both.
                    float baseline = (float)Math.Round(top + 16), x = left + 28;
                    string value = known ? d.Percent + "%" : "No DDC/CI";
                    float valueW = PopWidth(g, known ? "100%" : value, boldFont);
                    PopLine(g, Typography.Safe(d.Name), boldFont, known ? title : detail, x, right - x - valueW - 10, baseline);
                    PopLine(g, value, boldFont, detail, right - valueW, valueW, baseline, StringAlignment.Far);
                    IslandSharp.Cc(g, "sunmin", left + 9, top + 22, 0.72f + 0.2f * (float)level, A(known ? IslandTheme.Ink : IslandTheme.TextSecondary, alpha));

                    float h = hot ? 8 : 6, cy = top + 30;
                    var track = new RectangleF(x, cy - h / 2, right - x, h);
                    using (var empty = new SolidBrush(A(IslandTheme.Button, alpha)))
                    using (var path = Layered.RoundedRect(track, h / 2)) g.FillPath(empty, path);
                    if (!known) { y += DisplayRow; continue; }
                    float w = Math.Max(h, (float)(track.Width * level));
                    if (level > 0.005)
                        using (var path = Layered.RoundedRect(new RectangleF(track.Left, track.Top, w, h), h / 2)) g.FillPath(title, path);
                    if (alpha >= 128) SliderKnob.Draw(g, track, level, held, 0.8f, A(IslandTheme.TextPrimary, alpha), A(IslandTheme.Button, alpha), "pop" + d.Id, () => { dragDirty = true; Wake(); });
                    popTracks[d.Id] = Rectangle.Round(new RectangleF(track.Left - TrackSlack, cy - 12, track.Width + 2 * TrackSlack, 24));
                    y += DisplayRow;
                }
                if (!PopLinkShown) return;
                float mid = y + LinkRow / 2f + 2;
                PopLine(g, "Link displays", boldFont, title, left, 160, (float)Math.Round(mid + PopCap(g, boldFont) / 2));
                bool on = Displays.Linked;
                var sw = new RectangleF(right - 36, mid - 11, 36, 22);
                using (var track = new SolidBrush(A(on ? Color.FromArgb(52, 199, 89) : IslandTheme.Button, alpha)))
                using (var path = Layered.RoundedRect(sw, 11)) g.FillPath(track, path);
                using (var knob = new SolidBrush(A(IslandTheme.Ink, alpha))) g.FillEllipse(knob, on ? sw.Right - 20 : sw.Left + 2, sw.Top + 2, 18, 18);
                hits.Add(new Hit { Rect = Rectangle.Round(new RectangleF(left, mid - 15, right - left, 30)), Click = () =>
                {
                    SetCfg.SetBool(Displays.LinkKey, !Displays.Linked);
                    until = DateTime.Now.AddSeconds(2.4);
                    Redraw();
                } });
            }
        }
    }
}
