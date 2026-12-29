// Focus / Do Not Disturb switcher on the island's Focus tab: Off, On, or on for 30 or 60 minutes.
// The end time of a timed session is Control Center's (CcFocus, CcSheet.cs).

using System;
using System.Drawing;
using System.Windows.Forms;

namespace MacDock
{
    static class FocusTimer
    {
        public static DateTime? Until { get { return CcFocus.UntilUtc; } } // UTC

        // A Focus mode that is on stays; only its end changes.
        public static void Start(bool on, int minutes)
        {
            CcFocus.Switch(on, on && DoNotDisturb.IsOn() ? CcFocus.Mode : null, minutes > 0 ? DateTime.UtcNow.AddMinutes(minutes).ToLocalTime() : (DateTime?)null);
        }

        public static void Poll() { CcFocus.Tick(); }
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
            FocusRowText(g, pill, top, "moon", on ? Color.FromArgb(125, 122, 255) : Color.White, "Do Not Disturb", sub, right - 3 * w - 12, white, gray, alpha);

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
