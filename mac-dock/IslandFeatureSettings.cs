// Settings > Dynamic Island pages: General, Widgets, Now Playing, Alerts, Pop-ups, Gestures, Advanced (Internet: NetCfg.cs).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace MacDock
{
    sealed partial class SettingsForm
    {
        // General and appearance.
        void IslandPage()
        {
            Head("General and size");
            SetCard c = NewCard();
            Toggle(c, "Show Dynamic Island", SetCfg.GetBool("island", true), v => { SetCfg.SetBool("island", v); IslandForm.SetEnabled(v); });
            {
                SetRow sizeRow = null;
                int span = IslandCfg.MaxSize - IslandCfg.MinSize;
                sizeRow = SliderRow(c, "Island size  " + IslandCfg.Size + "%", (IslandCfg.Size - IslandCfg.MinSize) / (double)span, true, v =>
                {
                    int pct = IslandCfg.MinSize + (int)Math.Round(v * span / 5) * 5; // 5% steps
                    if (pct == IslandCfg.Size) return;
                    IslandCfg.Size = pct;
                    sizeRow.Label = "Island size  " + pct + "%"; sizeRow.Invalidate();
                });
            }

            {
                string[] tiles = { "medium", "large", "small" }, names = { "Medium", "Large", "Small" };
                int at = Math.Max(0, Array.IndexOf(tiles, SetCfg.Get("island-tile-size")));
                Link(c, "Tile size", names[at], () =>
                {
                    SetCfg.Set("island-tile-size", tiles[(at + 1) % tiles.Length], false);
                    IslandForm.RefreshSize(); // the open island takes the new tiles at once
                    BuildPage(current);
                });
            }

            Head("Features");
            SubPageCard("island-widgets", "island-nowplaying", "island-alerts", "island-popups", "island-gestures", "island-internet", "island-siri", "phone", "island-advanced");

            IslandTabBarSettings();

            IslandFeelSettings();

            CardColourSettings();

            AppStyleSettings();
        }

        // Everything that is a card in the island, grouped by type.
        void IslandWidgetsPage()
        {
            Head("Smart Stack");
            SetCard c = NewCard();
            HubToggle(c, "Smart Stack (swipe between cards)", "island-stack", true);
            HubToggle(c, "Stack depth animation", "island-stack-depth", true);

            CardOrderSettings();

            PlaceCardSettings();

            Head("Productivity");
            c = NewCard();
            HubToggle(c, "Quick notes and reminders", "island-notes", true);
            HubToggle(c, "Timer and stopwatch", "island-timer", true);
            HubToggle(c, "Screen Time (count app use, kept on this PC)", "screentime-on", true);

            Head("Activities and sharing");
            LiveAndShareSettings();

            Head("Focus and health");
            c = NewCard();
            HubToggle(c, "Do Not Disturb switcher (Focus tab)", "island-dnd", true);
            HubToggle(c, "Pomodoro timer", "island-pomodoro", true);
            HubToggle(c, "Water reminders", "island-water", true);
            HubToggle(c, "Stand-up reminders", "island-stand", true);
            HubToggle(c, "Focus and habit rings", "island-rings", true);
            CycleRow(c, "Focus length", "island-pomo-focus", new[] { 15, 25, 30, 45, 50, 60 }, 25, " min");
            CycleRow(c, "Break length", "island-pomo-break", new[] { 5, 10, 15 }, 5, " min");
            CycleRow(c, "Daily water goal", "island-water-goal", new[] { 4, 6, 8, 10, 12 }, 8, " glasses");
            CycleRow(c, "Water reminder every", "island-water-every", new[] { 30, 45, 60, 90, 120 }, 60, " min");
            CycleRow(c, "Stand-up reminder every", "island-stand-every", new[] { 30, 45, 60, 90 }, 45, " min");
            Note("Open the Focus tab for the timer and trackers.");

            Head("Calendar");
            c = NewCard();
            HubToggle(c, "Next meeting with Join button", "island-calendar", true);
            Field(c, "Calendar link or .ics file", SetCfg.Get("island-ics"), null, true, v => SetCfg.Set("island-ics", v.Length == 0 ? null : v, true));
            Note("Paste a secret iCal address or the path to an .ics file.");
            c = NewCard();
            CalendarRegionSettings(c);
            Note("Tap the calendar card for the month view.");

            Head("Media");
            c = NewCard();
            HubToggle(c, "Screenshot actions", "island-screenshot", true);

            CaptureLink();

            Head("Weather and info");
            WeatherSettings();

            Head("Tools");
            c = NewCard();
            HubToggle(c, "Quick toggles (Wi-Fi, Bluetooth, Night Light, volume)", "island-toggles", true);
            ControlsCardToggle(c);
            HubToggle(c, "Calculator and converter", "island-calc", true);
            Note("Currency and translation need Island Internet switches.");

            OnlineAndSearchSettings();

            Head("Shelf and clipboard");
            c = NewCard();
            HubToggle(c, "File shelf (drag files onto the island)", "island-shelf", true);
            HubToggle(c, "Drop actions (File Share, LocalSend, zip, copy path)", "island-actions", true);
            HubToggle(c, "Clipboard shelf (recent text, images and files)", "island-clipboard", false);

            ImageToolsSettings();

            PinnedAppSettings();

            AiAppsSettings();

            Head("System");
            c = NewCard();
            HubToggle(c, "System glance (CPU, memory, network, Bluetooth battery)", "island-glance", true);
            HubToggle(c, "Storage category breakdown", "island-storage-categories", true);

            LenovoSettings();

            IslandPlusSettings();
        }

        void IslandNowPlayingPage()
        {
            Head("Now Playing");
            SetCard c = NewCard();
            HubToggle(c, "Now Playing (artwork, scrubber, visualizer)", "island-media", true);
            HubToggle(c, "Now Playing on top (pinned above the Smart Stack)", "island-np-strip", true);
            HubToggle(c, "New song in Now Playing", "island-pop-track", true);

            Head("Music");
            c = NewCard();
            MusicAppPicker(c);
            Note("Opens when you press play and nothing is playing.");

            Head("Lyrics");
            c = NewCard();
            HubToggle(c, "Show lyrics in the expanded card", LyricsFeed.Key, true);
            HubToggle(c, "Show lyrics in the playing pill", LyricsFeed.PillKey, true);
            Note("Sends song details to lrclib.net; needs internet features.");
            c = NewCard();
            Link(c, "Internet features", null, () => GoTo("island-internet", true));
        }

        // "Last played" or one of the installed music players, each with its icon.
        void MusicAppPicker(SetCard c)
        {
            string chosen = SetCfg.Get(MediaFeed.MusicAppKey);
            // The scan of the Start menu takes a second or more: the page opens at once and fills the list when it is done.
            List<MusicApps.App> apps = MusicApps.Cached(chosen);
            if (apps == null)
            {
                apps = new List<MusicApps.App>();
                MusicApps.Warm(chosen, () => OnUi(() => { if (current == "island-nowplaying") BuildPage(current); }));
            }
            var names = new[] { "Last played" }.Concat(apps.Select(a => a.Name)).ToArray();
            int at = apps.FindIndex(a => a.Value == chosen) + 1;
            Program.Log("MUSIC apps: " + string.Join(", ", names));
            SetRow row = PickerRow(c, "Default music app", names, at, i => { SetCfg.Set(MediaFeed.MusicAppKey, i == 0 ? null : apps[i - 1].Value, true); return true; }, "Couldn't save");
            var picker = (SetPicker)row.Widget;
            var icons = picker.Icons = new Image[names.Length];
            var load = new System.Threading.Thread(() =>
            {
                for (int i = 0; i < apps.Count; i++)
                    try { icons[i + 1] = ShellIcons.Load(apps[i].Icon, 36); }
                    catch (Exception ex) { Program.Log(ex); }
                OnUi(() => { if (!picker.IsDisposed) picker.Invalidate(); });
            }) { IsBackground = true };
            load.SetApartmentState(System.Threading.ApartmentState.STA); // the shell's icon factory needs it
            load.Start();
        }

        void IslandAlertsPage()
        {
            Head("Notifications");
            SetCard c = NewCard();
            HubToggle(c, "App notifications", "island-notifs", true);
            HubToggle(c, "Group notifications by app", "island-notifs-group", true);
            HubToggle(c, "Show sender photos", "island-sender-photos", true);
            HubToggle(c, "Initials avatar fallback", "island-initials-avatar", true);
            HubToggle(c, "Quick look on tap (instead of opening the app)", "island-quicklook", true);
            HubToggle(c, "Swipe a notification right to snooze its app for 1 hour", "island-snooze", true);
            HubToggle(c, "Show notifications during Do Not Disturb", "island-notifs-dnd", false);
            Info(c, "Quick reply", "Unavailable");
            Link(c, "Windows notification settings", null, () => SetUi.OpenTarget("ms-settings:notifications"));
            Link(c, "Focus settings", null, () => SetUi.OpenTarget("ms-settings:quiethours"));
            Note("Follows your Windows notification and Focus settings.");
            c = NewCard();
            var styles = new[] { "island", "banner", "both" };
            Choice(c, "Show app notifications in", "notif-style", new[] { "Island", "Top-right banner", "Both" }, styles, Array.IndexOf(styles, ToastMirror.Style));
            Note("To avoid two banners, turn off an app's banners in Windows notification settings.");

            Head("Live activities");
            c = NewCard();
            HubToggle(c, "Live activities (timers, downloads, charging)", "island-activities", true);
            HubToggle(c, "File copy progress", "island-copyprogress", true);
            HubToggle(c, "Download tracker", "island-downloads", true);
            HubToggle(c, "Meeting controls", "island-meeting", true);
            HubToggle(c, "Screen recording controls", "island-capture", true);
            Note("Meeting mute switches the Windows microphone.");

            FocusModeSettings();
        }

        void IslandPopupsPage()
        {
            Head("Pop-ups");
            SetCard c = NewCard();
            HubToggle(c, "Volume pop-up", "island-volume", true);
            HubToggle(c, "Brightness pop-up", "island-brightness", true);
            HubToggle(c, "Caps Lock and Num Lock alerts", "island-locks", true);
            HubToggle(c, "Do Not Disturb pop-up", "island-dndpop", true);
            HubToggle(c, "Charging pop-up and activity (plug in or unplug)", "island-power", true);
            HubToggle(c, "Low battery pop-up (this PC)", "island-lowbattery", true);
            HubToggle(c, "Copied pop-up (clipboard)", "island-copypop", true);
            HubToggle(c, "Sounds", "island-sounds", false);
            HubToggle(c, "Timer and reminder sounds", "island-mac-sounds", true);

            DevicePopSettings(); // includes More pop-ups
        }

        void IslandGesturesPage()
        {
            Head("Gestures");
            SetCard c = NewCard();
            IslandGestureSettings(c);
            HubToggle(c, "Pinch to close, spread to open (touchpad)", "island-pinch", true);

            Head("Edit mode");
            c = NewCard();
            HubToggle(c, "Drag a card out of the island to pin it", "island-pinout", true);
            Link(c, "Card order and hidden cards", null, () => GoTo("island-widgets", true));

            Head("Keyboard shortcuts");
            c = NewCard();
            HotkeyRow(c, "Quick note", "hotkey-island-note", IslandForm.DefaultNoteKey);
            HotkeyRow(c, "Calculator", "hotkey-island-calc", IslandForm.DefaultCalcKey);
        }

        void IslandAdvancedPage()
        {
            Head("Privacy");
            SetCard c = NewCard();
            HubToggle(c, "Mic and camera in-use dots", "island-privacy", true);
            HubToggle(c, "Show which app uses mic, camera or screen", "island-privacy-apps", true);
        }
    }
}
