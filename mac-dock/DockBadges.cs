// An app that wants attention: its dock icon bounces and carries a red badge, like macOS.
//
// The number on a badge, best source first:
//   1. the count the app itself gave Windows (Store-style apps: WhatsApp, Teams, Phone Link), kept in the same database
//      the notifications are read from;
//   2. the "(3)" in front of a web app's or a chat app's window title;
//   3. the app's notifications that arrived since it was last in front.
// An app that only flashes (what the hidden taskbar would show in orange) gets a dot until it is opened.
// The bounce comes from Windows' shell messages: no polling and no hook in other programs.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace MacDock
{
    static class DockBadges
    {
        public const int Dot = -1; // wants attention, without a number

        public static bool On { get { return SetCfg.GetBool("dock-badges", true); } }
        public static bool BounceOn { get { return SetCfg.GetBool("dock-attention", true); } }

        // App id -> count (0: the app says there is nothing). Replaced as a whole by the feed thread.
        static volatile Dictionary<string, int> own = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        static volatile List<NotificationInfo> waiting = new List<NotificationInfo>(); // app and time only, newest first
        public static List<NotificationInfo> Waiting { get { return waiting; } }

        // Called by the feed thread each time Windows' notification database has changed.
        public static void Publish(Dictionary<string, int> next, List<NotificationInfo> toasts)
        {
            foreach (string app in own.Keys) if (!next.ContainsKey(app)) next[app] = 0; // it took its count back: nothing unread
            own = next;
            waiting = toasts;
            DockForm d = DockForm.Instance;
            try { if (d != null && d.IsHandleCreated) d.BeginInvoke((Action)d.UpdateBadges); } catch (InvalidOperationException) { }
        }

        // "<badge value="3"/>": a number, or a word ("attention", "newMessage", "busy", "none", ...).
        public static int FromPayload(string xml)
        {
            Match m = Regex.Match(xml ?? "", @"<badge\b[^>]*\bvalue\s*=\s*[""']([^""']*)[""']", RegexOptions.IgnoreCase);
            if (!m.Success) return 0;
            string v = m.Groups[1].Value.Trim();
            int n;
            if (int.TryParse(v, out n)) return Math.Max(0, n);
            return v.Equals("attention", StringComparison.OrdinalIgnoreCase) || v.Equals("alert", StringComparison.OrdinalIgnoreCase)
                || v.Equals("newMessage", StringComparison.OrdinalIgnoreCase) ? Dot : 0;
        }

        // "(3) WhatsApp", "(12+) Messenger": the unread count web and chat apps put in front of their title; 0 when there is none.
        public static int FromTitle(string title)
        {
            Match m = Regex.Match(title ?? "", @"^\s*\((\d{1,5})\+?\)\s+\S");
            return m.Success ? int.Parse(m.Groups[1].Value) : 0;
        }

        // Only these titles are trusted: "(1) notes.txt" in an editor or a browser tab is not a count of messages.
        static readonly string[] Chat = { "whatsapp", "telegram", "slack", "discord", "teams", "ms-teams", "signal", "messenger", "skype", "viber", "line", "wechat" };
        public static bool TitleCounts(string target)
        {
            string id = Pwa.IdOfTarget(target);
            // Web app ids have an underscore ("._crx_", "www.host_/"); "Chrome.UserData.Profile1" is an ordinary browser window.
            if (Pwa.IsWebAppId(id) && id.IndexOf('_') > 0) return true;
            string name;
            try { name = Path.GetFileNameWithoutExtension(target ?? ""); } catch (ArgumentException) { return false; }
            return Chat.Contains(name, StringComparer.OrdinalIgnoreCase);
        }

        // The count the app gave Windows, by its app id or, for a packaged exe, by the package the exe lives in. Null: it never gave one.
        public static int? Own(string target, string aumid)
        {
            Dictionary<string, int> map = own;
            if (map.Count == 0) return null;
            int n;
            string id = Pwa.IdOfTarget(target);
            if (id != null && map.TryGetValue(id, out n)) return n;
            if (!string.IsNullOrEmpty(aumid) && map.TryGetValue(aumid, out n)) return n;
            if (target != null && target.IndexOf("\\WindowsApps\\", StringComparison.OrdinalIgnoreCase) >= 0)
                foreach (var kv in map) if (InPackage(target, kv.Key)) return kv.Value;
            return null;
        }

        // "<Name>_<publisher>!<App>" against "...\WindowsApps\<Name>_<version>_<arch>__<publisher>\app.exe".
        public static bool InPackage(string exe, string aumid)
        {
            int bang = aumid.IndexOf('!'), us = bang > 0 ? aumid.LastIndexOf('_', bang) : -1;
            if (us <= 0) return false;
            return exe.IndexOf("\\WindowsApps\\" + aumid.Substring(0, us) + "_", StringComparison.OrdinalIgnoreCase) >= 0
                && exe.IndexOf("__" + aumid.Substring(us + 1, bang - us - 1) + "\\", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // Whether a notification came from this app.
        public static bool From(NotificationInfo n, string target, string aumid, string label)
        {
            if (!string.IsNullOrEmpty(n.AppId))
            {
                if (string.Equals(n.AppId, aumid, StringComparison.OrdinalIgnoreCase) || string.Equals(n.AppId, Pwa.IdOfTarget(target), StringComparison.OrdinalIgnoreCase)) return true;
                if (target != null && InPackage(target, n.AppId)) return true;
            }
            return !string.IsNullOrEmpty(n.App) && string.Equals(n.App, label, StringComparison.OrdinalIgnoreCase);
        }
    }

    sealed partial class DockForm
    {
        [DllImport("user32.dll")] static extern bool RegisterShellHookWindow(IntPtr h);
        static readonly uint ShellHookMsg = Win32.RegisterWindowMessage("SHELLHOOK");
        const int HSHELL_WINDOWACTIVATED = 4, HSHELL_RUDEAPPACTIVATED = 0x8004, HSHELL_FLASH = 0x8006;

        readonly HashSet<IntPtr> flashing = new HashSet<IntPtr>();                                     // windows that asked for attention and were not opened yet
        readonly Dictionary<string, DateTime> lastFront = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase); // by item key
        readonly DateTime badgesSince = DateTime.Now; // older notifications may have been read long ago
        readonly HashSet<string> titleCounted = new HashSet<string>(StringComparer.OrdinalIgnoreCase); // items whose title has shown a count
        List<NotificationInfo> unopened = new List<NotificationInfo>(); // that may still count, for this update
        string frontKey;

        void OnShellHook(int code, IntPtr hwnd)
        {
            if (code == HSHELL_FLASH) WantsAttention(hwnd);
            else if (code == HSHELL_WINDOWACTIVATED || code == HSHELL_RUDEAPPACTIVATED) { NoteUsed(hwnd); UpdateBadges(); }
        }

        // The app icon this window belongs to; a dialog counts for the window that owns it.
        Item ItemOf(IntPtr hwnd)
        {
            for (int i = 0; i < 4 && hwnd != IntPtr.Zero; i++, hwnd = NativeMethods.GetWindow(hwnd, 4)) // GW_OWNER
            {
                Item it = items.FirstOrDefault(x => x.Kind == Kind.App && x.Handles.Contains(hwnd));
                if (it != null) return it;
            }
            return null;
        }

        void WantsAttention(IntPtr hwnd)
        {
            Item it = ItemOf(hwnd);
            if (it == null || it == ItemOf(Win32.GetForegroundWindow())) return;
            // Compared with the clock: a hidden dock does not clear these.
            if (DateTime.Now < it.FocusUntil || DateTime.Now < it.RefocusAt) return; // just opened from the dock: it is about to be in front
            if (!flashing.Add(hwnd)) return; // Windows repeats this for every blink: one request, one bounce
            if (DockBadges.BounceOn && Visible && !it.Bouncing && hideSpring.Value < 0.5)
            {
                it.BounceVelocity = LaunchSpeed * 1.4; // twice as high as a launch: it has to catch the eye
                if (!vsync.Active) { animTimer.Interval = 16; if (!animTimer.Enabled) animTimer.Start(); } // else already drawing
            }
            UpdateBadges();
        }

        // Runs after every refresh (2 s), when another window comes to the front and when a count changes. Cheap: it only
        // reads what is already in memory and the cached window titles.
        internal void UpdateBadges()
        {
            Item front = ItemOf(Win32.GetForegroundWindow());
            DateTime now = DateTime.Now;
            if (frontKey != null) lastFront[frontKey] = now; // seen up to the moment it was left
            frontKey = front == null ? null : front.Key;
            if (front != null) { lastFront[front.Key] = now; flashing.RemoveWhere(h => front.Handles.Contains(h) || ItemOf(h) == front); }
            flashing.RemoveWhere(h => !NativeMethods.IsWindow(h));

            bool changed = false, on = DockBadges.On;
            unopened = !on ? new List<NotificationInfo>() : DockBadges.Waiting.TakeWhile(x => x.Time > badgesSince).Where(x => !NotificationFeed.IsDismissed(x) && IslandRules.Listed(x)).ToList();
            foreach (Item it in items)
            {
                int n = on && it.Kind == Kind.App ? BadgeOf(it) : 0;
                if (n != it.Badge) { it.Badge = n; changed = true; }
            }
            if (changed && Visible) Redraw();
        }

        int BadgeOf(Item it)
        {
            bool asks = flashing.Count > 0 && flashing.Any(h => ItemOf(h) == it);
            int? own = DockBadges.Own(it.Target, it.Aumid);
            if (own.HasValue) return own.Value == 0 && asks ? DockBadges.Dot : own.Value;
            if (DockBadges.TitleCounts(it.Target))
            {
                foreach (IntPtr h in it.Handles)
                {
                    var t = new StringBuilder(64);
                    Win32.GetWindowText(h, t, t.Capacity);
                    int k = DockBadges.FromTitle(t.ToString());
                    if (k > 0) { titleCounted.Add(it.Key); return k; }
                }
                if (it.Handles.Count > 0 && titleCounted.Contains(it.Key)) return asks ? DockBadges.Dot : 0; // the count is gone from the title: read, here or on the phone
            }
            DateTime since;
            if (!lastFront.TryGetValue(it.Key, out since)) since = badgesSince;
            int waiting = unopened.Count(x => x.Time > since && DockBadges.From(x, it.Target, it.Aumid, it.Label));
            return waiting > 0 ? waiting : asks ? DockBadges.Dot : 0;
        }

        // The number as an outline, one em high at 100 units: drawn at any size it stays smooth while the icons magnify.
        static readonly Dictionary<string, GraphicsPath> badgeText = new Dictionary<string, GraphicsPath>();
        static GraphicsPath BadgeText(string s)
        {
            GraphicsPath p;
            if (badgeText.TryGetValue(s, out p)) return p;
            if (badgeText.Count > 200) { foreach (GraphicsPath old in badgeText.Values) old.Dispose(); badgeText.Clear(); }
            Font f = Typography.Text(9f, Weight.Semibold);
            p = new GraphicsPath();
            p.AddString(s, f.FontFamily, (int)f.Style, 100, PointF.Empty, StringFormat.GenericTypographic);
            return badgeText[s] = p;
        }

        // Red pill on the icon's top right corner, a little over its edge.
        internal static void DrawBadge(Graphics g, int count, RectangleF icon)
        {
            if (count == 0 || icon.Height < 1) return; // an icon growing back from nothing (DockDragOff.cs)
            bool dot = count == DockBadges.Dot;
            float h = icon.Height * (dot ? 0.28f : 0.40f), w = h, over = h * 0.14f;
            GraphicsPath text = null; RectangleF tb = RectangleF.Empty; float k = 0;
            if (!dot)
            {
                text = BadgeText(count > 9999 ? "9999+" : count.ToString());
                tb = text.GetBounds();
                k = h * 0.52f / Math.Max(1, tb.Height); // the digits fill about half the pill's height
                w = Math.Max(h, tb.Width * k + h * 0.56f);
            }
            var r = new RectangleF(icon.Right + over - w, icon.Top - over, w, h);
            using (var pill = new GraphicsPath())
            using (var red = new SolidBrush(Color.FromArgb(255, 59, 48)))
            {
                pill.AddArc(r.Left, r.Top, h, h, 90, 180);
                pill.AddArc(r.Right - h, r.Top, h, h, 270, 180);
                pill.CloseFigure();
                g.FillPath(red, pill);
            }
            if (dot) return;
            GraphicsState st = g.Save();
            g.TranslateTransform(r.Left + r.Width / 2, r.Top + r.Height / 2);
            g.ScaleTransform(k, k);
            g.TranslateTransform(-(tb.Left + tb.Width / 2), -(tb.Top + tb.Height / 2));
            g.FillPath(Brushes.White, text);
            g.Restore(st);
        }
    }
}
