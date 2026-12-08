// Hiding menu bar status icons: "@bar-hidden id,id" in dock.txt. Right-click an icon to remove it; restore from
// Settings > Menu bar & island > Icons, a right-click on empty bar space, or the logo menu.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace MacDock
{
    static partial class BarLayout
    {
        internal static readonly Dictionary<string, string> Names = new Dictionary<string, string> { { "clock", "Date & time" }, { "profile", "Account picture" }, { "bell", "Notifications" }, { "screenshot", "Screenshot button" }, { "record", "Screen record button" },
            { "control", "Control Center" }, { "ccbar", "Controls added from Edit Controls" }, { "privacy", "Microphone and camera indicator" },{ "search", "Search" }, { "siri", "Siri" }, { "dictation", "Dictation" }, { "pcmanager", "PC Manager" }, { "battery", "Battery" }, { "wifi", "Network" }, { "sound", "Volume" }, { "bluetooth", "Bluetooth" }, { "weather", "Weather" }, { "netspeed", "Network speed" }, { "stats", "Status readouts (CPU, memory...)" }, { "tray", "Windows tray icons" },
            { "app-quicklook", "Quick Look" }, { "app-notes", "Notes" }, { "app-calculator", "Calculator" }, { "app-reminders", "Reminders" }, { "app-calendar", "Calendar" }, { "app-activity", "Activity Monitor" } };

        // Locked: items can't be dragged, reordered or removed from the bar itself.
        internal static bool Locked { get { return SetCfg.GetBool("bar-lock", false); } set { SetCfg.SetBool("bar-lock", value); } }

        internal static HashSet<string> Hidden()
        {
            return new HashSet<string>((SetCfg.Get("bar-hidden") ?? "").Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries).Where(id => Array.IndexOf(BarDefaultOrder, id) >= 0));
        }

        internal static void SetHidden(string id, bool hide)
        {
            HashSet<string> h = Hidden();
            if (hide ? !h.Add(id) : !h.Remove(id)) return;
            SetCfg.Set("bar-hidden", h.Count == 0 ? null : string.Join(",", BarDefaultOrder.Where(h.Contains).ToArray()), false);
        }

        internal static void RestoreAll() { SetCfg.Set("bar-hidden", null, false); }
    }

    sealed partial class TopBar
    {
        // How much of each item is showing (0 = removed, 1 = fully shown); slides between the two.
        readonly Dictionary<string, float> itemShown = new Dictionary<string, float>();
        readonly Stopwatch itemWatch = new Stopwatch();
        HashSet<string> hiddenItems = new HashSet<string>();
        VsyncDriver itemVsync;
        bool itemsMoving;

        void DrawBlock(Graphics g, string id, Action draw, Func<float> edge, Action<float> setEdge, int gap)
        {
            float target = hiddenItems.Contains(id) ? 0f : 1f, t;
            if (!itemShown.TryGetValue(id, out t)) itemShown[id] = t = target;
            if (t != target && !itemsMoving)
            {
                itemsMoving = true;
                itemWatch.Restart();
                if (itemVsync == null) itemVsync = new VsyncDriver(this, ItemStep);
                itemVsync.Wake();
            }
            if (t <= 0f) return;

            float before = edge();
            int firstHit = hits.Count;
            if (t >= 1f)
            {
                draw();
                if (edge() < before) setEdge(edge() - gap);
            }
            else
            {
                // Measure invisibly, then draw it sliding out from behind its right-hand neighbour.
                GraphicsState s = g.Save();
                g.SetClip(RectangleF.Empty);
                draw();
                float w = before - edge();
                if (w > 0) w += gap;
                g.Restore(s);
                setEdge(before);
                float eased = t * t * (3 - 2 * t), part = w * eased;
                s = g.Save();
                g.SetClip(new RectangleF(before - part, -PadY, part, DesignH));
                g.TranslateTransform(w - part, 0);
                draw();
                g.Restore(s);
                setEdge(before - part);
                hits.RemoveRange(firstHit, hits.Count - firstHit); // not clickable while moving
            }
            for (int i = firstHit; i < hits.Count; i++) hits[i].Block = id;
        }

        void ItemStep()
        {
            float step = (float)(itemWatch.Elapsed.TotalMilliseconds / 220.0);
            itemWatch.Restart();
            bool more = false;
            foreach (string id in itemShown.Keys.ToList())
            {
                float target = hiddenItems.Contains(id) ? 0f : 1f, t = itemShown[id];
                t = target > t ? Math.Min(target, t + step) : Math.Max(target, t - step);
                itemShown[id] = t;
                if (t != target) more = true;
            }
            if (!more) { itemsMoving = false; itemVsync.Sleep(); }
            Redraw();
        }

        // "Add Status Bar Icon": every item by category. cc: ids are Control Center controls (@ccbar), the rest @bar-hidden.
        static readonly string[][] IconGroups = {
            new[] { "System", "clock", "profile", "bell", "control", "search", "siri", "dictation", "privacy", "tray", "cc:focus", "cc:lock", "cc:settings" },
            new[] { "Connectivity", "wifi", "bluetooth", "netspeed", "cc:airdrop", "cc:localsend", "cc:iphone", "cc:airplane", "cc:cast" },
            new[] { "Sound & Display", "sound", "cc:mute", "cc:now", "cc:display", "cc:dark", "cc:nightlight", "cc:project" },
            new[] { "Battery", "battery", "cc:saver" },
            new[] { "Apps", "app-quicklook", "app-notes", "app-calculator", "app-reminders", "app-calendar", "app-activity", "pcmanager" },
            new[] { "Productivity", "weather", "cc:timer", "cc:quicknote", "cc:stage", "cc:stagemanager", "cc:widgets" },
            new[] { "Utilities", "screenshot", "record", "stats" },
            new[] { "Accessibility", "cc:accessibility", "cc:magnifier", "cc:narrator", "cc:voice", "cc:osk", "cc:hearing", "cc:captions" } };

        List<MenuEntry> AddIconMenu()
        {
            HashSet<string> hidden = BarLayout.Hidden();
            List<string> controls = CcLayout.Bar();
            var groups = new List<MenuEntry>();
            foreach (string[] group in IconGroups)
            {
                var sub = new List<MenuEntry>();
                foreach (string each in group.Skip(1))
                {
                    string id = each, cc = id.StartsWith("cc:") ? id.Substring(3) : null;
                    // An app switched off in Settings draws no icon, so its row is greyed out.
                    bool off = id == "pcmanager" ? !PCManagerApp.Enabled : id.StartsWith("app-") && !AppSurfaces.Shown(id);
                    bool on = cc != null ? !hidden.Contains("ccbar") && controls.Contains(cc)
                        : !off && !hidden.Contains(id) && (id != "screenshot" || ScreenCapture.BarShot) && (id != "record" || ScreenCapture.BarRec);
                    sub.Add(new MenuEntry { Text = cc != null ? CcLayout.Info(cc).Name : BarLayout.Names[id], Checked = on, Disabled = off || (on && BarLayout.Locked), Action = () =>
                    {
                        if (cc != null) { if (on) CcLayout.RemoveFromBar(cc); else CcLayout.AddToBar(cc); }
                        else
                        {
                            if (!on && id == "screenshot") ScreenCapture.BarShot = true;
                            if (!on && id == "record") ScreenCapture.BarRec = true;
                            BarLayout.SetHidden(id, on);
                        }
                        CcRefresh();
                    } });
                }
                groups.Add(MenuEntry.Menu(group[0], null, sub));
            }
            return groups;
        }

        // Right-click on a status icon, or on empty bar space (the way back when icons were removed).
        void OpenIconMenu(string id, int x)
        {
            CloseMenu();
            ClosePanel();
            if (PopupOpening != null) PopupOpening();
            var m = new List<MenuEntry>();
            if (id != null)
            {
                m.Add(MenuEntry.Item("Remove from Menu Bar", null, BarLayout.Locked ? null : (Action)(() => { BarLayout.SetHidden(id, true); Redraw(); })));
                m.Add(MenuEntry.Sep());
            }
            m.Add(MenuEntry.Menu("Add Status Bar Icon", null, AddIconMenu()));
            // Same setting as Settings > Menu bar > "Automatically hide the status bar"; the item lock doesn't affect it.
            bool autoHide = SetCfg.GetBool("bar-autohide", false);
            m.Add(new MenuEntry { Text = "Auto-Hide Menu Bar", Checked = autoHide, Action = () => { SetCfg.SetBool("bar-autohide", !autoHide); VisibilityNow(); } });
            bool locked = BarLayout.Locked;
            m.Add(new MenuEntry { Text = "Lock Menu Bar Items",Checked = locked, Action = () => { BarLayout.Locked = !locked; Redraw(); } });
            m.Add(MenuEntry.Item("Restore All Status Bar Icons", null, BarLayout.Hidden().Count == 0 ? null : (Action)(() => { BarLayout.RestoreAll(); Redraw(); })));
            m.Add(MenuEntry.Item("Menu Bar Settings...", null, () => SettingsForm.ShowSettings("menubar")));
            MenuPopup self = null;
            self = new MenuPopup(m, new Point(Left + Math.Min(x, Width - 260), Top + BarHeight + 2), BarHeight, () => { if (popup != self) return; popup = null; lastKey = null; });
            popup = self;
            popup.Show();
        }
    }

    sealed partial class SettingsForm
    {
        // Settings > Menu Bar icon sub-pages: page key (see SubPages), then ids in bar order (right to left, as BarDefaultOrder).
        static readonly string[][] SettingsIconGroups = {
            new[] { "menubar-clock", "clock", "profile", "bell" },
            new[] { "menubar-controls", "control", "ccbar", "search", "siri", "dictation" },
            new[] { "menubar-status", "privacy", "battery", "wifi", "sound", "bluetooth", "weather", "netspeed", "stats", "tray" },
            new[] { "menubar-tools", "screenshot", "record", "pcmanager" },
            new[] { "menubar-apps" } }; // last: every id not listed above, so a new item is never left out

        static string SettingsIconLabel(string id)
        {
            switch (id)
            {
                case "screenshot": return "Screenshot";
                case "record": return "Screen recording";
                case "ccbar": return "Added controls";
                case "stats": return "System readouts";
                default: return BarLayout.Names[id];
            }
        }

        static IEnumerable<string> SettingsIconIds(string[] group)
        {
            return group.Length > 1 ? group.Skip(1) : BarLayout.BarDefaultOrder.Where(i => !SettingsIconGroups.Any(g => g.Skip(1).Contains(i)));
        }

        static bool SettingsIconOn(HashSet<string> hidden, string id)
        {
            return !hidden.Contains(id) && (id != "screenshot" || ScreenCapture.BarShot) && (id != "record" || ScreenCapture.BarRec);
        }

        // On the Menu Bar page: one row per icon group with how many are on, then the lock and restore rows.
        void StatusIconsCard()
        {
            HashSet<string> hidden = BarLayout.Hidden();
            Head("Icons");
            SetCard c = NewCard();
            foreach (string[] group in SettingsIconGroups)
            {
                string key = group[0];
                List<string> ids = SettingsIconIds(group).ToList();
                SetRow row = Link(c, TitleOf(key), ids.Count(i => SettingsIconOn(hidden, i)) + " of " + ids.Count + " on", () => BeginInvoke((Action)(() => GoTo(key, true))));
                row.Icon = key;
            }
            c = NewCard();
            Toggle(c, "Lock menu bar items", BarLayout.Locked, v => BarLayout.Locked = v);
            Link(c, "Restore all icons", null, () => { BarLayout.RestoreAll(); BeginInvoke((Action)(() => BuildPage("menubar"))); });
        }

        void StatusIconsPage(string key)
        {
            HashSet<string> hidden = BarLayout.Hidden();
            SetCard c = NewCard();
            foreach (string each in SettingsIconIds(SettingsIconGroups.First(g => g[0] == key)))
            {
                string id = each;
                Toggle(c, SettingsIconLabel(id), SettingsIconOn(hidden, id), v =>
                {
                    if (v && id == "screenshot") ScreenCapture.BarShot = true;
                    if (v && id == "record") ScreenCapture.BarRec = true;
                    BarLayout.SetHidden(id, !v);
                });
                if (id == "battery")
                {
                    Toggle(c, "Show battery percentage", TopBar.BatteryPercentShown, v => TopBar.BatteryPercentShown = v);
                    if (Lenovo.IsLenovoPc) Toggle(c, "Lenovo shortcuts in the battery menu", Panels.LenovoShortcutsOn, v => Panels.LenovoShortcutsOn = v);
                }
            }
            Note(key == "menubar-controls" ? "Added controls are the ones placed from Edit Controls." : "Switch an item off to remove it from the menu bar.");
        }
    }
}
