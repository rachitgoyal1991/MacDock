// The settings window: search across every page. Split out of Settings.cs.

// MacDock settings window: a dark, macOS "System Settings"-style page (sidebar + grouped rows).
//
// Launcher options are stored as "@key value" lines in dock.txt (the same file the dock reads), so changes made here
// are picked up by the running dock (the taskbar option applies at once) and by the next start (the rest).
// The last sidebar section holds Windows-level settings: links into the Settings app and a few registry toggles.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace MacDock
{
    sealed partial class SettingsForm
    {
        // ----- search -----

        sealed class Hit { public string Page, PageName, Section, Label, Note = ""; public int Rank; }
        List<Hit> index;
        Hit firstHit, pendingHit;
        string beforeSearch = "general";
        bool resettingSearch;

        string Query { get { return searchPlaceholder ? "" : search.Text.Trim(); } }

        static readonly string[] OwnPages = { "general", "appearance", "icons", "windows-apps", "windows-quicklook", "windows-stage", "windows-minimize", "windows-previews", "corners", "widgets-gallery", "widgets-data", "capture-recording", "screensaver-standby", "screensaver-media", "menubar-clock", "menubar-controls", "menubar-status", "menubar-tools", "menubar-apps", "menubar-readouts", "menubar-order", "wallpaper", "wallpaper-online", "wallpaper-aerial", "wallpaper-credits", "wallpaper-auto", "wallpaper-location", "dock", "windows", "launchpad", "widgets", "capture", "dictation", "dictation-engine", "dictation-advanced", "screensaver", "menubar", "tray", "island", "island-widgets", "island-nowplaying", "island-alerts", "island-popups", "island-gestures", "island-internet", "island-siri", "island-advanced", "phone", "controlcenter", "touchpad", "shortcuts", "advanced", "about", "profile", "sys-files", "sys-about" };

        // Rows of the Windows pages that are built from live queries, listed here so searching never has to run those queries.
        static readonly string[] LiveRows = {
            "sys-network-wifi|Wi-Fi networks|Wi-Fi networks", "sys-network-wifi|Saved networks|Saved networks", "sys-network-bluetooth|Bluetooth devices|Bluetooth devices", "sys-network-advanced|Hotspot and VPN|Mobile hotspot", "sys-network-advanced|Hotspot and VPN|VPN", "sys-network-advanced|Connections|IP and DNS", "sys-network-advanced|Connections|Data usage", "sys-network-advanced|Proxy|Proxy",
            "sys-display|Display & Sound|HDR", "sys-display|Display & Sound|Resolution", "sys-display|Display & Sound|Refresh rate", "sys-display|Display & Sound|Orientation", "sys-display|Display & Sound|Multiple displays", "sys-display-sound|Sound devices|Input volume", "sys-display-sound|Sound devices|Output device", "sys-display-sound|App volume|App volume", "sys-display-sound|Sound options|Mono audio",
            "sys-power|Power & Battery|Lid close action", "sys-power|Power & Battery|Power button action", "sys-power|Power & Battery|Hibernate",
            "sys-personal|Personalization|Taskbar auto-hide", "sys-personal|Personalization|Taskbar alignment", "sys-personal|Personalization|Hidden files",
            "sys-notif|Notifications & Focus|Do Not Disturb", "sys-notif|Notifications & Focus|Notification sounds", "sys-notif-apps|Apps|App notifications",
            "sys-input|Keyboard, Mouse & Touchpad|Key repeat rate", "sys-input|Keyboard, Mouse & Touchpad|On-screen keyboard", "sys-input|Keyboard, Mouse & Touchpad|Pointer speed", "sys-input|Keyboard, Mouse & Touchpad|Scroll lines", "sys-input|Keyboard, Mouse & Touchpad|Touchpad", "sys-input|Keyboard, Mouse & Touchpad|Tap to click",
            "sys-system|Storage & System|Storage Sense", "sys-system|Storage & System|Empty Recycle Bin", "sys-system|Storage & System|Clipboard history", "sys-system|Storage & System|Game Mode", "sys-system|Storage & System|Snap layouts",
            "sys-apps-startup|Start with Windows|Startup apps", "sys-apps-installed|Installed apps (click to uninstall)|Uninstall apps", "sys-time|Time & Language|24-hour clock", "sys-update|Windows Update|Pause updates", "sys-accounts|Accounts|Dynamic lock",
            "sys-privacy-permissions|Camera|Camera access", "sys-privacy-permissions|Microphone|Microphone access", "sys-privacy-permissions|Location|Location access", "sys-privacy|Privacy & Security|Firewall", "sys-privacy|Privacy & Security|Defender quick scan",
            "sys-access|Accessibility|Magnifier", "sys-access|Accessibility|Narrator", "sys-access|Accessibility|Sticky keys", "sys-access|Accessibility|Filter keys", "sys-access|Accessibility|Visual alerts",
            "sys-devices|Devices|Printers and scanners", "sys-devices|Devices|Eject USB", "sys-devices|Devices|AutoPlay",
            "sys-display|Display|Brightness", "sys-display|Display|External monitor brightness", "sys-display|Display|Link all displays", "sys-display|Display|Show a slider per display", "sys-display|Display|Brightness pop-up", "sys-display|Display|Night light", "sys-display|Sound|Output volume", "sys-display|Sound|Mute",
            "sys-network|Wireless|Wi-Fi", "sys-network|Wireless|Bluetooth", "sys-network|Wireless|Airplane mode",
            "sys-power|Battery|Battery level", "sys-power|Battery|Turn on Battery Saver automatically", "sys-power|Power mode|Power mode",
            "sys-power|Screen and sleep|Turn screen off - plugged in", "sys-power|Screen and sleep|Sleep - plugged in",
            "sys-power|Power|Sleep", "sys-power|Power|Lock screen", "sys-power|Power|Restart...", "sys-power|Power|Shut down...",
            "sys-personal|Appearance|Dark mode", "sys-personal|Appearance|Transparency effects" };

        // Built from the pages themselves (once per window), so a newly added setting is searchable without extra bookkeeping.
        // One page per timer tick: all of them at once froze the dock for seconds. The pages are real controls, so
        // this cannot move to another thread.
        System.Windows.Forms.Timer indexTimer;
        List<Hit> indexing;
        int indexAt;
        Stopwatch indexClock;

        void StartIndex()
        {
            if (indexTimer == null) { indexTimer = new System.Windows.Forms.Timer { Interval = 15 }; indexTimer.Tick += (s, e) => IndexStep(); }
            if (indexTimer.Enabled) return;
            indexing = new List<Hit>(); indexAt = 0; indexClock = Stopwatch.StartNew();
            indexTimer.Start();
        }

        void IndexStep()
        {
            // left the search page (or closed): building more would replace the page now showing
            if (IsDisposed || current != "search") { indexTimer.Stop(); return; }
            if (indexAt < OwnPages.Length)
            {
                string page = OwnPages[indexAt++];
                ClearBody();
                current = page;
                try { FillPage(page); }
                catch (Exception ex) { Program.Log(ex); }
                string section = "";
                var last = new List<Hit>();
                foreach (Control ctl in flow)
                {
                    var card = ctl as SetCard;
                    if ((ctl.Tag as string) == "head") { section = ctl.Text; last.Clear(); }
                    else if (card != null)
                    {
                        last.Clear();
                        foreach (SetRow r in card.Rows) last.Add(new Hit { Page = page, PageName = TitleOf(page), Section = section, Label = r.Label, Note = r.Sub });
                        indexing.AddRange(last.Where(h => !card.Rows.Any(r => r.Label == h.Label && r.Icon != null))); // sub-page rows are indexed on their own page
                    }
                    else if (ctl is Label) { foreach (Hit h in last) h.Note += " " + ctl.Text; }
                    else if (ctl is SetAvatarGrid) indexing.Add(new Hit { Page = page, PageName = TitleOf(page), Section = section, Label = section });
                }
                ClearBody();
                current = "search";
                return;
            }
            indexTimer.Stop();
            foreach (string row in LiveRows)
            {
                string[] p = row.Split('|');
                indexing.Add(new Hit { Page = p[0], PageName = TitleOf(p[0]), Section = p[1], Label = p[2] });
            }
            foreach (string[] p in SystemPages)
            {
                bool live = p[0] == "sys-display" || p[0] == "sys-network" || p[0] == "sys-power" || p[0] == "sys-personal";
                for (int i = 3; i < p.Length; i++)
                    indexing.Add(new Hit { Page = p[0], PageName = p[1], Section = live ? "More..." : p[1], Label = p[i].Substring(0, p[i].IndexOf('|')) });
            }
            index = indexing; indexing = null;
            Program.Log("SET search index " + index.Count + " entries in " + indexClock.ElapsedMilliseconds + " ms, one page per tick");
            ApplySearch();
        }

        static bool HasAll(string text, string[] words)
        {
            foreach (string w in words) if (text.IndexOf(w, StringComparison.OrdinalIgnoreCase) < 0) return false;
            return true;
        }

        // Best matches first: the label itself, then section / category names, then the description under the card.
        List<Hit> FindHits(string q)
        {
            string[] words = q.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var hits = new List<Hit>();
            foreach (Hit h in index)
            {
                string named = h.Label + " " + h.Section + " " + h.PageName;
                if (HasAll(h.Label, words)) h.Rank = 0;
                else if (HasAll(named, words)) h.Rank = 1;
                else if (HasAll(named + " " + h.Note, words)) h.Rank = 2;
                else continue;
                hits.Add(h);
            }
            if (hits.Any(h => h.Rank < 2)) hits.RemoveAll(h => h.Rank == 2); // description matches only when nothing is named that way
            return hits.OrderBy(h => h.Rank).ToList(); // stable: page order is kept inside a rank
        }

        readonly System.Windows.Forms.Timer searchTimer = new System.Windows.Forms.Timer { Interval = 40 };

        void FlushSearch()
        {
            if (!searchTimer.Enabled) return;
            searchTimer.Stop();
            if (!searchPlaceholder) ApplySearch();
        }

        void ApplySearch()
        {
            searchHost.Invalidate();
            if (Query.Length == 0)
            {
                if (current != "search") return;
                side.Filter(null);
                GoTo(beforeSearch, false);
                return;
            }
            if (current != "search") beforeSearch = current;
            HideFade();
            SendMessage(viewport.Handle, 0x000B, IntPtr.Zero, IntPtr.Zero); // WM_SETREDRAW off: build without flicker
            try { side.Selected = null; BuildPage("search"); }
            finally { SendMessage(viewport.Handle, 0x000B, (IntPtr)1, IntPtr.Zero); viewport.Invalidate(true); }
            Invalidate(new Rectangle(SideW, 0, Width - SideW, TopH));
        }

        void BuildSearch()
        {
            const int Max = 60;
            if (index == null) { firstHit = null; side.Filter(null); Note("Searching…"); Relayout(); StartIndex(); return; }
            string q = Query;
            List<Hit> hits = FindHits(q);
            side.Filter(new HashSet<string>(hits.Select(h => ParentOf(h.Page))));
            firstHit = hits.Count > 0 ? hits[0] : null;
            if (hits.Count == 0)
            {
                Head("No results");
                Note("No settings match your search. Press Esc to clear.");
            }
            else
                foreach (var group in hits.Take(Max).GroupBy(h => h.Page))
                {
                    Head(ParentOf(group.Key) == group.Key ? group.First().PageName : TitleOf(Up(group.Key)) + "  \u203a  " + group.First().PageName);
                    SetCard c = NewCard();
                    foreach (Hit h in group)
                    {
                        Hit hit = h;
                        Link(c, h.Label, h.Section == h.Label || h.Section == h.PageName ? null : h.Section, () => BeginInvoke((Action)(() => OpenHit(hit))));
                    }
                }
            if (hits.Count > Max) Note((hits.Count - Max) + " more results. Type more to narrow them down.");
            Relayout();
        }

        void OpenHit(Hit hit)
        {
            pendingHit = hit;
            GoTo(hit.Page, true);
        }

        void ResetSearch()
        {
            if (Query.Length == 0) return;
            resettingSearch = true;
            searchPlaceholder = !search.Focused;
            search.Text = searchPlaceholder ? "Search" : "";
            search.ForeColor = searchPlaceholder ? SetUi.Dim : SetUi.Text;
            resettingSearch = false;
            side.Filter(null);
            searchHost.Invalidate();
        }

        // Scrolls a freshly built page to the row a search result pointed at, and flashes it.
        void FocusPendingHit()
        {
            Hit hit = pendingHit;
            if (hit == null || hit.Page != current) return;
            string section = "";
            Control target = null;
            SetRow row = null;
            foreach (Control ctl in flow)
            {
                if ((ctl.Tag as string) == "head")
                {
                    section = ctl.Text;
                    if (section == hit.Section && target == null) target = ctl; // fallback: picture grids, live values
                    continue;
                }
                var card = ctl as SetCard;
                if (card == null || section != hit.Section) continue;
                row = card.Rows.FirstOrDefault(r => r.Label == hit.Label);
                if (row != null) { target = card; break; }
            }
            if (target == null) return;
            pendingHit = null;
            scroll = Math.Max(0, row != null ? target.Top + row.Top - viewport.Height / 3 : target.Top - 6);
            ApplyScroll();
            Kin.Jump(scroll);
            if (row == null) return;
            row.Highlight = true;
            var t = new System.Windows.Forms.Timer { Interval = 2500 };
            t.Tick += (s, e) => { t.Dispose(); if (!row.IsDisposed) { row.Highlight = false; row.Invalidate(true); } };
            t.Start();
        }

        void BuildSystemLinks(string key)
        {
            SetCard c;
            foreach (string[] p in SystemPages)
            {
                if (p[0] != key) continue;
                if (key == "sys-personal")
                {
                    Head("Appearance");
                    c = NewCard();
                    Toggle(c, "Dark mode", SetUi.RegInt(Personalize, "AppsUseLightTheme", 1) == 0, v =>
                    {
                        SetUi.RegSet(Personalize, "AppsUseLightTheme", v ? 0 : 1);
                        SetUi.RegSet(Personalize, "SystemUsesLightTheme", v ? 0 : 1);
                        SetUi.BroadcastSettingChange("ImmersiveColorSet");
                        if (SetUi.ThemeSetting() == "system") ReapplyTheme();
                    });
                    Toggle(c, "Transparency effects", SetUi.RegInt(Personalize, "EnableTransparency", 1) == 1, v =>
                    {
                        SetUi.RegSet(Personalize, "EnableTransparency", v ? 1 : 0);
                        SetUi.BroadcastSettingChange("ImmersiveColorSet");
                    });
                }
                statusNote = null;
                bool live = key == "sys-display" || key == "sys-network" || key == "sys-power" || key == "sys-personal";
                if (key == "sys-display") { DisplayControls(); sysReady = false; }
                else if (key == "sys-network") { NetworkControls(); sysReady = false; }
                else if (key == "sys-power") PowerControls();
                else if (key == "sys-personal")
                {
                    Head("Wallpaper");
                    c = NewCard();
                    Link(c, "Choose a wallpaper...", null, () => GoTo("wallpaper", true));
                }
                SysPanel(key);
                Head(live ? "More..." : p[1]);
                c = NewCard();
                for (int i = 3; i < p.Length; i++)
                {
                    int bar = p[i].IndexOf('|');
                    Open(c, p[i].Substring(0, bar), p[i].Substring(bar + 1));
                }
                if (key == "sys-power")
                {
                    Head("Power");
                    c = NewCard();
                    Link(c, "Sleep", null, () => Application.SetSuspendState(PowerState.Suspend, false, false));
                    Link(c, "Lock screen", "Win + L", Saver.Lock);
                    Link(c, "Restart...", null, Confirm("Restart this PC now?", () => Process.Start("shutdown", "/r /t 0")));
                    Link(c, "Shut down...", null, Confirm("Shut down this PC now?", () => Process.Start("shutdown", "/s /t 0")));
                }
                return;
            }
        }
    }
}
