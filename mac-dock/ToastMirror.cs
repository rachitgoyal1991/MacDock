// Windows app notifications as MacDock banners (Settings > Island > Notifications, "notif-style", Island by default).
// They come from the same feed as the Island's alerts; here they get the app's icon, buttons, a click that opens
// the app and a swipe to the right that dismisses. Windows' own banner is the user's to switch off, in Windows Settings.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Net;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace MacDock
{
    static class ToastMirror
    {
        // "notif-style": island, banner or both. Unset follows the older "toast-banners" switch (off = Island).
        public static string Style { get { return SetCfg.Get("notif-style") ?? (SetCfg.GetBool("toast-banners", false) ? "banner" : "island"); } }
        public static bool On { get { return Style != "island"; } } // banners wanted

        // The toast's buttons as { label, link }. Windows lets another app run only the ones that are links;
        // a toast with other buttons gets one "Open" button instead (link null: opens the app).
        public static List<string[]> Actions(string payload)
        {
            var list = new List<string[]>();
            bool other = false;
            foreach (Match m in Regex.Matches(payload, @"<action\b([^>]*)>", RegexOptions.Singleline))
            {
                string attrs = m.Groups[1].Value;
                string label = Attr(attrs, "content"), link = Attr(attrs, "arguments");
                Uri safe;
                if (Attr(attrs, "activationType") == "protocol" && !string.IsNullOrEmpty(label) && Pwa.IsSafeLink(link, out safe))
                { if (list.Count < 2) list.Add(new[] { label, safe.AbsoluteUri }); }
                else if (Attr(attrs, "activationType") != "system") other = true;
            }
            if (list.Count == 0 && other) list.Add(new[] { "Open", null });
            return list;
        }

        // Windows marks the toast of a ringing alarm or timer with scenario="alarm".
        internal static bool IsAlarm(string payload)
        {
            Match toast = Regex.Match(payload ?? "", @"<toast\b([^>]*)>", RegexOptions.Singleline);
            return toast.Success && string.Equals(Attr(toast.Groups[1].Value, "scenario"), "alarm", StringComparison.OrdinalIgnoreCase);
        }

        static string Attr(string attrs, string name)
        {
            Match m = Regex.Match(attrs, @"\b" + name + @"\s*=\s*(?:""([^""]*)""|'([^']*)')");
            return m.Success ? WebUtility.HtmlDecode(m.Groups[1].Value + m.Groups[2].Value) : null;
        }
    }

    sealed partial class UpdateToast
    {
        const float ButtonH = 26, ButtonGap = 8;

        Bitmap picture;                 // the sending app's icon; null on MacDock's own banners
        List<string[]> buttons;
        Action open_;                   // a click on a mirrored banner
        readonly List<RectangleF> buttonAreas = new List<RectangleF>(); // unscaled
        int pressX, drag;
        bool pressed, dragged;

        // UI thread only.
        // "press" takes over the buttons and "closed" runs when the banner goes: for a pop-up the banner stands in
        // for (DriveNotices.cs), which then stays until answered and ignores clicks outside its buttons.
        internal static void Mirror(NotificationInfo n, Bitmap icon, Action openApp, Action<int> press = null, Action closed = null)
        {
            string title = Typography.Safe(n.Title ?? n.App ?? ""), body = Typography.Safe(n.Body ?? "");
            var banner = new UpdateToast { heading = title, open_ = openApp, buttons = n.Actions, press = press, picture = icon == null ? null : new Bitmap(icon) };
            if (closed != null) banner.FormClosed += (s, e) => closed();
            banner.Say(body, press == null ? 6 : 3600);
            Place(banner);
        }

        Action<int> press;

        float ButtonSpace { get { return buttons == null || buttons.Count == 0 ? 0 : ButtonH + ButtonGap; } }

        void DrawButtons(Graphics g, float top, float width, Color ink, bool light)
        {
            buttonAreas.Clear();
            if (ButtonSpace == 0) return;
            float each = (width - ButtonGap * (buttons.Count - 1)) / buttons.Count;
            Font font = Typography.Text(9.5f / system, Weight.Semibold);
            using (var fill = new SolidBrush(light ? Color.FromArgb(22, 0, 0, 0) : Color.FromArgb(38, 255, 255, 255)))
            using (var fg = new SolidBrush(ink))
            using (var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                for (int i = 0; i < buttons.Count; i++)
                {
                    var r = new RectangleF(TextX + i * (each + ButtonGap), top, each, ButtonH);
                    buttonAreas.Add(r);
                    using (var p = Layered.RoundedRect(r, ButtonH / 2)) g.FillPath(fill, p);
                    string label = Typography.Safe(buttons[i][0]);
                    g.DrawStringAA(label, Typography.FontFor(font, label), fg, r, center);
                }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            pressed = true; dragged = false; pressX = Cursor.Position.X;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!pressed || leaving) return;
            int dx = Cursor.Position.X - pressX;
            if (Math.Abs(dx) > 4 * scale) dragged = true;
            if (dragged) { drag = Math.Max(0, dx); Push(); }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            bool wasDrag = pressed && dragged;
            pressed = false;
            if (wasDrag)
            {
                if (drag > 60 * scale) Leave(); else { drag = 0; Push(); }
                return;
            }
            if (e.Button == MouseButtons.Left && open_ != null && !leaving)
            {
                var at = new PointF(e.X / scale, e.Y / scale);
                int i = buttonAreas.FindIndex(r => r.Contains(at));
                if (press != null && i < 0) return;
                string link = i < 0 ? null : buttons[i][1];
                try
                {
                    if (press != null) press(i);
                    else if (link == null) open_();
                    else System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(link) { UseShellExecute = true });
                }
                catch (Exception ex) { Program.Log("banner: " + ex); }
            }
            Leave();
        }

        // As on a Mac, a mirrored banner stays while the pointer rests on it.
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); if (open_ != null) life.Stop(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (open_ != null && !leaving) life.Start(); }
    }
}
