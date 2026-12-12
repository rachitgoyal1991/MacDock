// Focus / Do Not Disturb switcher on the island's Focus tab: Off, On, or on for 30 or 60 minutes.
// Setting (dock.txt): island-dnd-until holds the end time of a timed session (UTC ticks).

using System;
using System.Drawing;
using System.Windows.Forms;

namespace MacDock
{
    static class FocusTimer
    {
        public static DateTime? Until
        {
            get
            {
                long t;
                return long.TryParse(SetCfg.Get("island-dnd-until"), out t) && t > 0 && t < DateTime.MaxValue.Ticks ? new DateTime(t, DateTimeKind.Utc) : (DateTime?)null;
            }
        }

        public static void Start(bool on, int minutes)
        {
            DoNotDisturb.Set(on);
            SetCfg.Set("island-dnd-until", on && minutes > 0 ? DateTime.UtcNow.AddMinutes(minutes).Ticks.ToString() : null, false);
        }

        public static void Poll()
        {
            DateTime? end = Until;
            if (end == null) return;
            if (!DoNotDisturb.IsOn()) SetCfg.Set("island-dnd-until", null, false); // switched off elsewhere
            else if (DateTime.UtcNow >= end.Value) Start(false, 0);
        }
    }

    sealed partial class IslandForm
    {
        int DndRowH { get { return HubCfg.Dnd ? FocusRowH : 0; } }

        void DrawDndRow(Graphics g, RectangleF pill, float top, Brush white, Brush gray, int alpha)
        {
            if (!HubCfg.Dnd) return;
            float rh = FocusRowH, cy = top + rh / 2f;
            bool on = dnd == 1;
            DateTime? end = FocusTimer.Until;
            string sub = !on ? "Off" : end == null ? "On" : "On, " + Math.Max(1, (int)Math.Ceiling((end.Value - DateTime.UtcNow).TotalMinutes)) + " min left";
            float w = 46 * Ds, right = FocusRight(pill);
            FocusRowText(g, pill, top, "moon", on ? Color.FromArgb(125, 122, 255) : IslandTheme.Ink, "Do Not Disturb", sub, right - 3 * w - 12, white, gray, alpha);

            string[] labels = { "1 h", "30 m", on ? "Off" : "On" };
            Action[] actions =
            {
                () => SetDnd(true, 60),
                () => SetDnd(true, 30),
                () => SetDnd(!on, 0)
            };
            DrawBtn(g, pill, right, cy, w, labels[0], alpha, actions[0]);
            DrawBtn(g, pill, right - w - 6, cy, w, labels[1], alpha, actions[1]);
            DrawBtn(g, pill, right - 2 * (w + 6), cy, w, labels[2], alpha, actions[2]);
        }

        void SetDnd(bool on, int minutes)
        {
            FocusTimer.Start(on, minutes);
            dnd = on ? 1 : 0;
            lastDnd = dnd; // the panel already shows it: no pop-up on top
            Wake();
        }
    }
}
