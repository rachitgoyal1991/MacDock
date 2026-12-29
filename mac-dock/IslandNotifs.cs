// Island notifications: grouped by app (newest of each app with a count; click a group to open it).
// Settings (dock.txt): island-notifs, island-notifs-group, island-quicklook.
// Quick reply is not offered: Windows gives no way for another app to send a toast's reply.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;

namespace MacDock
{
    sealed partial class IslandForm
    {
        static bool NotifsOn { get { return SetCfg.GetBool("island-notifs", true); } }
        static bool NotifsGrouped { get { return SetCfg.GetBool("island-notifs-group", true); } }

        readonly Font badgeFont = Typography.Text(7f, Weight.Semibold);
        string openGroup; // app whose notifications are expanded

        static string GroupKey(NotificationInfo n) { return n.AppId ?? n.App ?? ""; }

        // The panel's rows, at most three.
        List<NotificationInfo> NotifRows()
        {
            if (demoRows != null) return demoRows.Take(3).ToList();
            if (!NotifsOn || demoNoRows) return new List<NotificationInfo>();
            var history = Feed.History.Where(IslandRules.Listed).ToList();
            if (!NotifsGrouped) return history.Take(3).ToList();
            if (openGroup != null)
            {
                var open = history.Where(n => GroupKey(n) == openGroup).Take(3).ToList();
                if (open.Count > 1) return open;
                openGroup = null;
            }
            return history.GroupBy(GroupKey).Select(grp => grp.First()).Take(3).ToList();
        }

        // How many notifications a collapsed row stands for.
        int GroupCount(NotificationInfo n)
        {
            if (!NotifsGrouped || openGroup != null) return 1;
            string key = GroupKey(n);
            return Feed.History.Count(x => GroupKey(x) == key);
        }

        // Swiping a collapsed group dismisses all of it.
        void NotifRemove(NotificationInfo n)
        {
            if (demoRows != null) { demoRows.Remove(n); return; } // test stand-ins only: real notifications stay
            if (GroupCount(n) < 2) { Feed.Remove(n); return; }
            string key = GroupKey(n);
            foreach (NotificationInfo x in Feed.History.Where(x => GroupKey(x) == key).ToList()) Feed.Remove(x);
        }

        bool NotifExpand(NotificationInfo n)
        {
            if (GroupCount(n) < 2) return false;
            openGroup = GroupKey(n);
            return true;
        }

        // Opens the notification as an expanded view over the panel; Back returns to Alerts. False when switched off.
        bool QuickLook(NotificationInfo n)
        {
            if (!Enabled || !SetCfg.GetBool("island-quicklook", true)) return false;
            int w = (int)springW.Value, h = (int)springH.Value;
            string card = stackId;
            Bitmap icon = IconFor(n);
            Action dismiss = () => { if (demoRows != null) demoRows.Remove(n); else Feed.Remove(n); };
            Action openApp = string.IsNullOrEmpty(n.AppId) ? (Action)null : () => { if (ActivateOwner(n)) Feed.Remove(n); };
            Color badge = AppColor(n.App);
            IslandSheet.Register("notif", () => new NotificationView(n, icon, badge, dismiss, openApp));
            sheetOwner = this;
            ClosePanel();
            IslandSheet.HandBack = TakeBack;
            IslandSheet.BackToStack = () => ReturnToStack(card, w, h);
            IslandSheet.Open("notif", w, h, (int)CompactW, IdleH, Ds);
            return true;
        }

        void PhotoReady() { if (IsHandleCreated && !IsDisposed) BeginInvoke((Action)(() => { dragDirty = true; Wake(); })); }

        // Count bubble on the corner of a collapsed group's app icon.
        void DrawGroupBadge(Graphics g, float iconRight, float iconTop, int count, int alpha)
        {
            if (count < 2) return;
            string text = count > 99 ? "99+" : count.ToString();
            float h = 14 * Ds, w = Math.Max(h, (7 + 6 * text.Length) * Ds);
            var r = new RectangleF(iconRight - w + 6 * Ds, iconTop - 4 * Ds, w, h);
            using (var path = Layered.RoundedRect(r, h / 2f))
            using (var b = new SolidBrush(A(Color.FromArgb(255, 69, 58), alpha))) g.FillPath(b, path);
            var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip };
            using (var b = new SolidBrush(A(Color.White, alpha)))
                g.DrawStringAA(text, badgeFont, b, r, center);
        }
    }

    // A notification's quick look: icon, app and time over the full text (scrolls when long), actions at the bottom.
    sealed class NotificationView : SheetView
    {
        readonly NotificationInfo n;
        readonly Bitmap icon;
        readonly Color badge;
        readonly Action dismiss, openApp;

        public NotificationView(NotificationInfo n, Bitmap icon, Color badge, Action dismiss, Action openApp)
        {
            this.n = n; this.icon = icon; this.badge = badge; this.dismiss = dismiss; this.openApp = openApp;
        }

        public override string Title { get { return "Notification"; } }
        public override string Symbol { get { return null; } }
        public override Color Tint { get { return IslandTheme.Accent; } }
        public override int RefreshMs { get { return n.Image != null && NotifPhotos.Loading(n.Image) ? 100 : 0; } }

        public override void Draw(Graphics g, RectangleF area, int a)
        {
            float ds = S.Ds, inset = IslandTheme.CardInset, pad = 16 * ds, d = 40 * ds, bh = 40 * ds;
            // One inset inside the sheet's 32 px corners: radius 20 keeps the card and the capsules concentric.
            var buttons = new RectangleF(area.Left + inset, area.Bottom - inset - bh, area.Width - 2 * inset, bh);
            float x = buttons.Left, w = buttons.Width, tw = w - 2 * pad;
            string app = string.IsNullOrEmpty(n.App) ? "Notification" : n.App;
            string title = Typography.Safe(n.Title ?? "").Trim(), body = Typography.Safe(n.Body ?? "").Trim();
            Font tf = Typography.FontFor(S.Row, title.Replace("\r", "").Replace('\n', ' '));
            Font bf = Typography.FontFor(S.Number, body.Replace("\r", "").Replace('\n', ' '));
            bool photo = NotifPhotos.IsPhotoOnly(n);
            if (photo) body = "";
            Bitmap shot = NotifPhotos.Get(n.Image, null);
            using (var wrap = new StringFormat())
            {
                float th = title.Length == 0 ? 0 : (float)Math.Ceiling(g.MeasureString(title, tf, (int)tw, wrap).Height);
                float yh = body.Length == 0 ? 0 : (float)Math.Ceiling(g.MeasureString(body, bf, (int)tw, wrap).Height);
                float gap = th > 0 && yh > 0 ? 6 * ds : 0, text = th + gap + yh;
                // Under the words: the picture, or a tile saying there was one the app did not share.
                float ph = shot != null ? Math.Min(240 * ds, tw * shot.Height / shot.Width) : photo ? 120 * ds : 0;
                float above = ph > 0 && text > 0 ? text + 12 * ds : text;
                text = above + ph;
                float head = pad + d + (text > 0 ? 12 * ds : 0);
                var card = new RectangleF(x, area.Top, w, Math.Min(buttons.Top - inset - area.Top, head + text + pad));
                S.Round(g, card, IslandTheme.SheetRadius - 2, S.Fill(a));

                var ir = new RectangleF(x + pad, card.Top + pad, d, d);
                if (icon != null) g.DrawImage(icon, ir);
                else
                {
                    S.Dot(g, IslandSheet.A(badge, a), ir.Left + d / 2, ir.Top + d / 2, d);
                    S.Say(g, app.Substring(0, 1).ToUpperInvariant(), S.Row, S.White(a), ir, StringAlignment.Center);
                }
                float tx = ir.Right + 12 * ds, hw = card.Right - pad - tx;
                string when = n.Time.Date == DateTime.Today ? "Today, " + TimeText.Of(n.Time, "h:mm tt") : TimeText.Of(n.Time, "ddd d MMM, h:mm tt");
                S.Say(g, app, S.Row, S.White(a), new RectangleF(tx, ir.Top, hw, d / 2));
                if (!string.IsNullOrEmpty(n.PhoneName)) when += "  ·  " + Typography.Safe(n.PhoneName);
                S.Say(g, when, S.Caption, S.Gray(a), new RectangleF(tx, ir.Top + d / 2, hw, d / 2));

                var view = new RectangleF(x + pad, card.Top + head, tw, Math.Max(0, card.Height - head - pad));
                S.ScrollLimit(text - view.Height);
                if (text > 0)
                {
                    GraphicsState saved = g.Save();
                    g.SetClip(view, CombineMode.Intersect);
                    float y = view.Top - S.Scroll;
                    using (var white = new SolidBrush(S.White(a)))
                    using (var soft = new SolidBrush(IslandSheet.A(Color.FromArgb(215, 255, 255, 255), a)))
                    {
                        if (th > 0) g.DrawStringAA(title, tf, white, new RectangleF(view.Left, y, tw, th + 2), wrap);
                        if (yh > 0) g.DrawStringAA(body, bf, soft, new RectangleF(view.Left, y + th + gap, tw, yh + 2), wrap);
                    }
                    if (ph > 0)
                    {
                        float pw = shot == null ? tw : Math.Min(tw, ph * shot.Width / shot.Height);
                        var pr = new RectangleF(view.Left + (tw - pw) / 2, y + above, pw, ph);
                        if (shot != null) NotifPhotos.Draw(g, shot, pr, 8 * ds, a);
                        else
                        {
                            S.Round(g, pr, 8 * ds, S.Fill(a));
                            IslandSharp.Stack(g, "photo", pr.Left + pr.Width / 2, pr.Top + pr.Height / 2 - 14 * ds, 1.6f * ds, S.Gray(a));
                            S.Say(g, "Photo", S.Row, S.Gray(a), new RectangleF(pr.Left, pr.Top + pr.Height / 2 + 10 * ds, pr.Width, 24 * ds), StringAlignment.Center);
                        }
                    }
                    g.Restore(saved);
                }
            }

            float each = openApp == null ? buttons.Width : (buttons.Width - 8 * ds) / 2;
            S.Button(g, new RectangleF(buttons.Left, buttons.Top, each, bh), "Dismiss", IslandTheme.Badge, a, () => { dismiss(); S.Dismiss(true); });
            if (openApp != null)
                S.Button(g, new RectangleF(buttons.Right - each, buttons.Top, each, bh), "Open app", Tint, a, () => S.CloseThen(openApp));
        }
    }
}
