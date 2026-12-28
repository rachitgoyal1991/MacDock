// Island rules: which apps may show on the island, Focus modes, notification snooze, tap feedback and the idle shape.
// Settings (dock.txt): island-tap-pulse, island-idle-shape (dot | time | hidden), island-apps-off ('|' list),
// island-apps-seen, island-focus-mode (off | work | personal | sleep), island-focus-<mode> (allowed kinds), island-snooze,
// island-notifs-dnd (show notifications during Do Not Disturb too).

using System;
using System.Collections.Generic;
using System.Linq;

namespace MacDock
{
    static class IslandRules
    {
        // Kinds of pop-up a Focus mode can let through.
        public static readonly string[] Kinds = { "notif", "reminder", "activity", "system", "device", "power", "copy" };
        public static readonly string[] KindNames = { "App notifications", "Reminders and timers", "Downloads and activities", "Volume, brightness and keys", "Device pop-ups", "Charging and battery", "Copied" };
        public static readonly string[] Modes = { "off", "work", "personal", "sleep" };
        public static readonly string[] ModeNames = { "Off", "Work", "Personal", "Sleep" };

        public static string Mode
        {
            get { string m = SetCfg.Get("island-focus-mode"); return Array.IndexOf(Modes, m) > 0 ? m : "off"; }
        }

        static string Defaults(string mode)
        {
            return mode == "work" ? "reminder,activity,system,power" : mode == "sleep" ? "reminder" : "notif,reminder,activity,system,device,power,copy";
        }

        public static bool ModeAllows(string mode, string kind)
        {
            return (SetCfg.Get("island-focus-" + mode) ?? Defaults(mode)).Split(',').Contains(kind);
        }

        public static void SetAllows(string mode, string kind, bool on)
        {
            List<string> l = (SetCfg.Get("island-focus-" + mode) ?? Defaults(mode)).Split(',').Where(k => k.Length > 0 && k != kind).ToList();
            if (on) l.Add(kind);
            SetCfg.Set("island-focus-" + mode, l.Count == 0 ? "none" : string.Join(",", l.ToArray()), false);
        }

        public static bool Allows(string kind) { string m = Mode; return m == "off" || ModeAllows(m, kind); }

        // Do Not Disturb holds back the pop-up and the banner; the list and the unread count still get the notification.
        public static bool Quiet(bool dnd, bool showAnyway, bool urgent) { return dnd && !showAnyway && !urgent; }

        // ---------- per-app rules ----------

        static List<string> List(string key) { return (SetCfg.Get(key) ?? "").Split('|').Where(a => a.Length > 0).ToList(); }
        static string Clean(string app) { return (app ?? "").Replace("|", " ").Replace("=", " ").Replace("\r", "").Replace("\n", " ").Trim(); }

        public static List<string> SeenApps() { return List("island-apps-seen"); }
        public static bool AppAllowed(string app) { return !List("island-apps-off").Contains(Clean(app), StringComparer.OrdinalIgnoreCase); }

        public static void SetApp(string app, bool allowed)
        {
            List<string> l = List("island-apps-off");
            l.RemoveAll(a => a.Equals(Clean(app), StringComparison.OrdinalIgnoreCase));
            if (!allowed) l.Add(Clean(app));
            SetCfg.Set("island-apps-off", l.Count == 0 ? null : string.Join("|", l.ToArray()), false);
        }

        // Remembers the apps that have sent something, so Settings can list them (newest first, 30 at most).
        public static void Saw(string app)
        {
            app = Clean(app);
            if (app.Length == 0) return;
            List<string> l = SeenApps();
            if (l.Contains(app, StringComparer.OrdinalIgnoreCase)) return;
            l.Insert(0, app);
            if (l.Count > 30) l.RemoveRange(30, l.Count - 30);
            SetCfg.Set("island-apps-seen", string.Join("|", l.ToArray()), false);
        }

        // ---------- snooze (kept for this run only) ----------

        public static bool SnoozeOn { get { return SetCfg.GetBool("island-snooze", true); } }
        static readonly Dictionary<string, DateTime> snoozed = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

        public static void Snooze(string app, int minutes) { lock (snoozed) snoozed[Clean(app)] = DateTime.Now.AddMinutes(minutes); }
        public static bool Snoozed(string app)
        {
            lock (snoozed) { DateTime until; return snoozed.Count > 0 && snoozed.TryGetValue(Clean(app), out until) && DateTime.Now < until; }
        }

        // Shown in the panel's list: Focus modes only quiet the pop-ups, the list keeps everything allowed.
        public static bool Listed(NotificationInfo n) { return AppAllowed(n.App) && !(SnoozeOn && Snoozed(n.App)); }
    }

    sealed partial class IslandForm
    {
        // A short squash on every tap; the island's own springs carry it back.
        void TapPulse()
        {
            if (!SetCfg.GetBool("island-tap-pulse", true)) return;
            springW.Velocity -= 150;
            springH.Velocity -= 90;
            Wake();
        }

        static string IdleShape { get { return SetCfg.Get("island-idle-shape") ?? "dot"; } }

        // "Hidden until hover": nothing is drawn while the island rests with nothing live to show.
        bool IdleGhost
        {
            get { return mode == Mode.Idle && compact == Compact.None && !PrivacyActive && curW < IdleW + 1.5 && curH < IdleH + 1.5 && IdleShape == "hidden"; }
        }
    }

    sealed partial class SettingsForm
    {
        void IslandFeelSettings()
        {
            Head("Feel and idle shape");
            SetCard c = NewCard();
            HubToggle(c, "Pulse when tapped", "island-tap-pulse", true);
            ChoiceRow(c, "Idle shape", "island-idle-shape", new[] { "dot", "time", "hidden" }, new[] { "Dot", "Pill with time", "Hidden until hover" });
        }

        void FocusModeSettings()
        {
            Head("Focus modes");
            SetCard c = NewCard();
            ChoiceRow(c, "Focus mode", "island-focus-mode", IslandRules.Modes, IslandRules.ModeNames);
            string mode = IslandRules.Mode;
            if (mode != "off")
                for (int i = 0; i < IslandRules.Kinds.Length; i++)
                {
                    string kind = IslandRules.Kinds[i];
                    Toggle(c, "Allow: " + IslandRules.KindNames[i], IslandRules.ModeAllows(mode, kind), v => IslandRules.SetAllows(mode, kind, v));
                }
            Note("A Focus mode chooses which pop-ups appear.");

            Head("Apps allowed on the island");
            List<string> apps = IslandRules.SeenApps();
            if (apps.Count == 0) { Note("Apps appear here after their first notification."); return; }
            c = NewCard();
            foreach (string a in apps)
            {
                string app = a;
                Toggle(c, Typography.Safe(app), IslandRules.AppAllowed(app), v => IslandRules.SetApp(app, v));
            }
        }

        void LiveAndShareSettings()
        {
            SetCard c = NewCard();
            HubToggle(c, "Manual live activity card", "island-liveactivity", true);
            HubToggle(c, "Timers and laps card", "island-multitimer", true);
            HubToggle(c, "Recent screenshots card", "island-shotstrip", true);
            HubToggle(c, "Share button (Nearby sharing)", "island-share", true);
            HubToggle(c, "Pin clipboard items (needs clipboard shelf)", "island-clippins", true);
        }

        // A row that steps through named choices on each click.
        void ChoiceRow(SetCard card, string label, string key, string[] values, string[] names)
        {
            int at = Math.Max(0, Array.IndexOf(values, SetCfg.Get(key)));
            Link(card, label, names[at], () =>
            {
                SetCfg.Set(key, values[(at + 1) % values.Length], false);
                BuildPage(current);
            });
        }
    }
}
