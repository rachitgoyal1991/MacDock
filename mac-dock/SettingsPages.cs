// The settings window: what each page shows (FillPage). Split out of Settings.cs.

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
        void FillPage(string key)
        {
            SetCard c;
            switch (key)
            {
                case "general":
                    Head("Look");
                    SubPageCard("appearance", "icons");
                    Head("Startup");
                    c = NewCard();
                    Toggle(c, "Open MacDock at login", SetUi.GetAutostart(), SetUi.SetAutostart);
                    Head("Performance");
                    c = NewCard();
                    Toggle(c, "Use GPU rendering", SetCfg.GetBool("gpu-render", true), v => SetCfg.SetBool("gpu-render", v));
                    PickerRow(c, "Graphics processor", GpuChoice.Options, GpuChoice.Index, GpuChoice.Set, "Could not save the graphics choice.");
                    Note("Turn off if you see flicker; restart to change processor.");
                    Head("Backup & Restore");
                    c = NewCard();
                    Link(c, "Back up settings...", null, DoBackup);
                    Link(c, "Restore from backup...", null, DoRestore);
                    Note("A backup is a .zip of your settings, icons, notes and reminders. Keys and web calendar links are left out.");
                    break;

                case "advanced":
                    Head("Files");
                    c = NewCard();
                    Link(c, "Configuration file", "dock.txt", () => Process.Start("notepad.exe", "\"" + AppPaths.Config + "\""));
                    Link(c, "Open data folder", null, () => SetUi.OpenTarget(AppPaths.DataDir));
                    Note("Settings, pins and icons are saved in MacDock's data folder.");
                    Head("Stop or restart");
                    c = NewCard();
                    RestartRow(c);
                    Link(c, "Force stop MacDock", null, () =>
                    {
                        if (MacBox.Show("Stop MacDock completely?\n\nThe dock will close and will not come back on its own until you start MacDock yourself.", "MacDock", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                            SetUi.ForceStop();
                    });
                    break;

                case "tray":
                    Head("Tray icons shown in the menu bar");
                    c = NewCard();
                    {
                        var traySel = TrayIcons.Selected();
                        var trayItems = TrayIcons.Cached;
                        foreach (TrayItem ti in trayItems)
                        {
                            TrayItem t2 = ti;
                            Toggle(c, t2.Title + (t2.Hidden ? "  (hidden)" : ""), traySel.Contains(t2.Key), v => { TrayIcons.SetSelected(t2.Key, v); });
                        }
                        if (trayItems.Count == 0) Note("No tray icons yet. Press Scan tray icons.");
                        Link(c, "Scan tray icons (briefly opens the hidden-icons flyout)", null, () => TrayIcons.Scan(() => OnUi(() => BuildPage(current))));
                    }
                    break;

                case "profile":
                    Add(new SetAvatarHero { Tag = "grid" });
                    Head("Name");
                    c = NewCard();
                    bool resettingName = false; // a half-typed name must not come back when the page is rebuilt
                    Field(c, "Display name", ProfileName.Current(), null, false, v => { if (!resettingName) { ProfileName.Set(v); BeginInvoke(new Action(() => { if (current == "profile") BuildPage(current); })); } });
                    Link(c, "Reset to Windows name", Environment.UserName, () => { resettingName = true; ProfileName.Set(null); BuildPage(current); });
                    Note("Shown by MacDock only; your Windows name is unchanged.");
                    Head("Picture");
                    c = NewCard();
                    Toggle(c, "Avatar pictures", Avatars.Enabled, v => { Avatars.SetEnabled(v); BeginInvoke(new Action(() => { if (current == "profile") BuildPage(current); })); });
                    if (!Avatars.Enabled) { Note("Off: MacDock shows your Windows account picture."); break; }
                    Head("Photo");
                    Add(new SetAvatarGrid(Avatars.PictureIds()) { Tag = "grid" });
                    c = NewCard();
                    Link(c, "Choose photo...", null, () => { AvatarCrop.Choose(this); if (current == "profile") BuildPage(current); });
                    Note("The first choice is your Windows account picture.");
                    Head("Monogram");
                    Add(new SetAvatarGrid(Avatars.MonogramIds()) { Tag = "grid" });
                    Head("Illustrations");
                    Add(new SetAvatarGrid(Avatars.IllustrationIds()) { Tag = "grid" });
                    Head("Memoji");
                    c = NewCard();
                    Link(c, "Create Memoji...", null, () => { MemojiMaker.Choose(this); if (current == "profile") BuildPage(current); });
                    Add(new SetAvatarGrid(Avatars.MemojiIds()) { Tag = "grid" });
                    Note("Tapback Memojis, MIT License, © 2024 Wes Wimell.");
                    Head("Faces");
                    Add(new SetAvatarGrid(Avatars.FaceIds()) { Tag = "grid" });
                    Head("Emoji");
                    c = NewCard();
                    Link(c, "Create Emoji...", null, () => { MemojiMaker.Choose(this, true); if (current == "profile") BuildPage(current); });
                    Add(new SetAvatarGrid(Avatars.EmojiIds()) { Tag = "grid" });
                    break;

                case "appearance":
                    Head("Theme");
                    c = NewCard();
                    string theme = SetUi.ThemeSetting();
                    Toggle(c, "Match Windows appearance", theme == "system", v => { SetCfg.Set("theme", v ? "system" : (SetUi.Dark ? "dark" : "light"), false); ReapplyTheme(); });
                    Toggle(c, "Dark mode", SetUi.Dark, v => { SetCfg.Set("theme", AutoTheme.Mode != 0 && SetUi.ThemeSetting() == "system" ? "system" : v ? "dark" : "light", false); DarkMode.Set(v); ReapplyTheme(); });
                    AutoThemeRows(c);
                    Head("Icon and widget style");
                    c = NewCard();
                    PickerRow(c, "Widget style", Styles.WidgetNames, Styles.ClearWidgets ? 1 : 0, Styles.SetWidgetStyle, "Could not change the widget style.");
                    PickerRow(c, "App icon style", Styles.IconNames, Styles.IconStyle, i => { bool ok = Styles.SetIconStyle(i); OnUi(() => BuildPage("appearance")); return ok; }, "Could not change the icon style.");
                    if (Styles.IconStyle == IconGlass.Tinted)
                    {
                        PickerRow(c, "Tint colour", Styles.TintNames.Concat(new[] { "Custom" }).ToArray(), Styles.TintIndex < 0 ? Styles.TintNames.Length : Styles.TintIndex, i => i >= Styles.TintNames.Length || Styles.SetTint(i), "Could not change the tint.");
                        Link(c, "Choose a custom colour...", null, () =>
                        {
                            Color? picked = MacColorPicker.Pick(this, Styles.Tint);
                            if (picked != null) { Styles.SetTint(picked.Value); BuildPage("appearance"); }
                        });
                    }
                    Note("Clear widgets need the Live blur style.");
                    FontControls();
                    Head("Glass");
                    c = NewCard();
                    PickerRow(c, "Blur style", BlurStyle.Options, BlurStyle.Index, BlurStyle.Set, "Could not save the blur style.");
                    Toggle(c, "Glass rim", GlassRim.On, v => SetCfg.SetBool("glass-rim", v));
                    Note("Live blur moves with what is behind; Custom glass is still.");
                    Head("Motion");
                    c = NewCard();
                    Toggle(c, "Animate menus and panels", SetCfg.GetBool("cc-animation", true), v => SetCfg.SetBool("cc-animation", v));
                    Note("Off: menus and panels use a plain fade.");
                    Head("Pointer");
                    c = NewCard();
                    Toggle(c, "Mac cursor", MacCursor.On, v => { SetCfg.SetBool("mac-cursor", v); MacCursor.Set(v); });
                    Note("Mac-style arrow, text, hand and resize cursors while MacDock runs. Off puts the Windows ones back.");
                    break;

                case "wallpaper": WallpaperPage(); break;
                case "wallpaper-online": WallpaperOnlinePage(); break;
                case "wallpaper-aerial": WallpaperAerialPage(); break;
                case "wallpaper-credits": WallpaperCreditsPage(); break;
                case "wallpaper-auto": WallpaperAutoPage(); break;
                case "wallpaper-location": WallpaperLocationPage(); break;

                case "dock":
                    Head("Launchpad and corners");
                    SubPageCard("launchpad", "corners");
                    Head("Size and magnification");
                    {
                        var prev = new SetDockPreview();
                        prev.Tag = "card";
                        prev.DockSize = DockForm.CurrentSize; prev.Magnify = DockForm.CurrentMagnify;
                        Add(prev);
                        double lastMag = DockForm.CurrentMagnify > 1.0 ? DockForm.CurrentMagnify : 1.75;
                        double sizeSpan = DockForm.MaxSize - DockForm.MinSize, magLo = 1.2, magSpan = DockForm.MaxMagnify - 1.2;
                        SetCard dc = NewCard();
                        SetSlider magSlider = null;
                        Action<int, double> push = (sz, mg) => { prev.DockSize = sz; prev.Magnify = mg; prev.Invalidate(); DockForm.Instance.ApplyDockSize(sz, mg); };
                        SliderRow(dc, "Size", (DockForm.CurrentSize - DockForm.MinSize) / sizeSpan, true,
                            v => push((int)Math.Round(DockForm.MinSize + v * sizeSpan), DockForm.CurrentMagnify));
                        bool magOn = DockForm.CurrentMagnify > 1.0 + 0.001;
                        SetRow mt = null;
                        mt = Toggle(dc, "Magnification", magOn, on =>
                        {
                            if (magSlider != null) magSlider.Enabled = on;
                            push(DockForm.CurrentSize, on ? lastMag : 1.0);
                        });
                        SetRow mr = SliderRow(dc, "Magnification amount", Math.Max(0, (lastMag - magLo) / magSpan), magOn, v =>
                        {
                            lastMag = magLo + v * magSpan;
                            push(DockForm.CurrentSize, lastMag);
                        });
                        magSlider = (SetSlider)mr.Widget;
                        Note("The preview follows your pointer.");
                    }
                    Head("Visibility");
                    c = NewCard();
                    Toggle(c, "Show Dock", SetCfg.GetBool("show-dock", true), v => { SetCfg.SetBool("show-dock", v); DockForm.Instance.ApplyDockMode(); });
                    Toggle(c, "Auto-hide Dock", SetCfg.GetBool("auto-hide-dock", false), v => { SetCfg.SetBool("auto-hide-dock", v); DockForm.Instance.ApplyDockMode(); });
                    Toggle(c, "Move Dock to the display you push the pointer down on", SetCfg.GetBool("dock-follows-pointer", true), v => SetCfg.SetBool("dock-follows-pointer", v));
                    Note("Auto-hide slides the dock away while an app is in front.");
                    Head("Attention");
                    c = NewCard();
                    Toggle(c, "Show badges on app icons", SetCfg.GetBool("dock-badges", true), v => { SetCfg.SetBool("dock-badges", v); DockForm.Instance.UpdateBadges(); });
                    Toggle(c, "Bounce an app's icon when it wants attention", SetCfg.GetBool("dock-attention", true), v => SetCfg.SetBool("dock-attention", v));
                    Note("A number is the app's own unread count, or its notifications since you last opened it. A dot means it only asked for attention.");
                    Head("App switcher");
                    c = NewCard();
                    Toggle(c, "Alt+Tab switches between apps, like a Mac", AppSwitcher.On, v => SetCfg.SetBool("app-switcher", v));
                    Toggle(c, "Alt+` goes through the windows of the app in front", AppSwitcher.RoundOn, v => SetCfg.SetBool("window-round", v));
                    Note("Hold Alt and press Tab. Q quits the chosen app, H hides it, the down arrow shows its windows.");
                    Head("Buttons and folders");
                    c = NewCard();
                    Toggle(c, "Show Launchpad button in Dock", DockForm.Instance.LaunchpadPinned, v => DockForm.Instance.SetLaunchpadButton(v));
                    Toggle(c, "Show Start icon in Dock", SetCfg.GetBool("show-start-icon", true), v => DockForm.Instance.SetStartIcon(v));
                    Toggle(c, "Open folder fans on click instead of hover", SetCfg.GetBool("fan-click", false), v => SetCfg.SetBool("fan-click", v));
                    Toggle(c, "App folders (drag one app onto another)", SetCfg.GetBool("dock-folders", true), v => SetCfg.SetBool("dock-folders", v));
                    Toggle(c, "Lock Dock Positions (icons can't be dragged)", DockForm.LockAll, v => SetCfg.SetBool("dock-lock-all", v));
                    Head("Windows taskbar");
                    c = NewCard();
                    Toggle(c, "Hide the Windows taskbar while MacDock runs", SetCfg.GetBool("hide-taskbar", true), v => SetCfg.SetBool("hide-taskbar", v));
                    Note("The taskbar is restored when MacDock quits.");
                    Head("Pinned items");
                    c = NewCard();
                    Link(c, "Add folder to Dock...", null, () => DockForm.Instance.PromptAddFolder());
                    Link(c, "Add app or file to Dock...", null, () => DockForm.Instance.PromptAddApp());
                    Link(c, "Add website to Dock...", null, () => DockForm.Instance.PromptAddWebsite());
                    Link(c, "Edit Dock items...", "dock.txt", () => Process.Start("notepad.exe", "\"" + AppPaths.Config + "\""));
                    Note("Drag an app onto the dock to pin it.");
                    break;

                case "windows":
                    Head("Apps and files");
                    SubPageCard("windows-apps", "windows-quicklook");
                    Head("Windows");
                    SubPageCard("windows-stage", "windows-minimize", "windows-previews");
                    break;

                case "windows-apps":
                    Head("MacDock apps");
                    c = NewCard();
                    Toggle(c, "Notes", NotesApp.Enabled, v => { SetCfg.SetBool("notes-app", v); AppDirectory.Forget(NotesApp.Target.Substring(ShellIcons.AppsFolderPrefix.Length)); });
                    Note("Open from Launchpad or search. Shared with widgets and the Island.");
                    c = NewCard();
                    Toggle(c, "Calculator", CalculatorApp.Enabled, v => { SetCfg.SetBool("calculator-app", v); AppDirectory.Forget(CalculatorApp.Target.Substring(ShellIcons.AppsFolderPrefix.Length)); });
                    Note("MacDock's own Calculator. It shares sums and history with the Calculator widget.");
                    c = NewCard();
                    Toggle(c, "Reminders", RemindersApp.Enabled, v => { SetCfg.SetBool("reminders-app", v); AppDirectory.Forget(RemindersApp.Target.Substring(ShellIcons.AppsFolderPrefix.Length)); });
                    Note("The same reminders and alerts as the Island and the Reminders widget.");
                    c = NewCard();
                    Toggle(c, "Calendar", CalendarApp.Enabled, v => { SetCfg.SetBool("calendar-app", v); AppDirectory.Forget(CalendarApp.Target.Substring(ShellIcons.AppsFolderPrefix.Length)); });
                    Note("The same events as the Calendar widgets and the Island.");
                    c = NewCard();
                    Toggle(c, "PC Manager", PCManagerApp.Enabled, v => { SetCfg.SetBool("pcmanager-app", v); AppDirectory.Forget(PCManagerApp.Target.Substring(ShellIcons.AppsFolderPrefix.Length)); });
                    Note("Boost, cleanup, startup apps and security. It asks before deleting anything.");
                    c = NewCard();
                    Toggle(c, "Quiet MacDock during Game Boost", SetCfg.GetBool("pcmanager-game-quiet", false), v => { SetCfg.SetBool("pcmanager-game-quiet", v); PcGame.Apply(); });
                    Toggle(c, "Do Not Disturb during Game Boost", SetCfg.GetBool("pcmanager-game-dnd", false), v => SetCfg.SetBool("pcmanager-game-dnd", v));
                    Note("Pauses animations, widgets and banners. All come back when the boost stops.");
                    break;

                case "windows-quicklook":
                    Head("Quick Look");
                    c = NewCard();
                    Toggle(c, "Preview files with Space", QuickLook.Enabled, v => SetCfg.SetBool("quicklook", v));
                    Toggle(c, "Share, markup and info tools", QuickLookWindow.Tools, v => SetCfg.SetBool("quicklook-tools", v));
                    Note("Select a file in Explorer or on the desktop and press Space. Space or Esc closes it.");
                    break;

                case "windows-stage":
                    Head("Stage Manager");
                    c = NewCard();
                    Toggle(c, "Stage Manager", StageManager.On, v => StageManager.Set(v));
                    Toggle(c, "Show recent apps on the left", StageManager.ShowRecents, v => SetCfg.SetBool("stage-recents", v));
                    Toggle(c, "Show desktop items", StageManager.DesktopItems, v => { SetCfg.SetBool("stage-desktop-items", v); StageManager.Reapply(); });
                    PickerRow(c, "Show windows from an application", new[] { "All at once", "One at a time" }, StageManager.OneAtATime ? 1 : 0, i => { SetCfg.Set("stage-windows", i == 1 ? "one" : "all", false); StageManager.Reapply(); return true; }, "Couldn't change how windows are shown.");
                    Note("Other apps wait as cards on the left; click to switch.");
                    break;

                case "windows-minimize":
                    Head("Minimizing");
                    c = NewCard();
                    Toggle(c, "Genie effect", SetCfg.GetBool("genie", true), v => SetCfg.SetBool("genie", v));
                    { string[] gfx = { "genie", "scale", "fade" }; int gi = Array.IndexOf(gfx, SetCfg.Get("genie-style") ?? "genie"); PickerRow(c, "Minimize effect", new[] { "Genie", "Scale", "Fade" }, gi < 0 ? 0 : gi, i => { SetCfg.Set("genie-style", gfx[i], false); Program.Log("SET minimize effect " + gfx[i]); if (!SetCfg.GetBool("genie", true)) { SetCfg.SetBool("genie", true); OnUi(() => BuildPage(current)); } return SetCfg.Get("genie-style") == gfx[i]; }, "Couldn't change the minimize effect."); } // choosing an effect switches effects on
                    { string[] gsp = { "slow", "normal", "fast", "veryfast" }; int si = Array.IndexOf(gsp, SetCfg.Get("genie-speed") ?? "normal"); PickerRow(c, "Effect speed", new[] { "Slow", "Normal", "Fast", "Very fast" }, si < 0 ? 1 : si, i => { SetCfg.Set("genie-speed", gsp[i], false); Program.Log("SET minimize speed " + gsp[i]); return (SetCfg.Get("genie-speed") ?? "") == gsp[i]; }, "Couldn't change the effect speed."); } // read again at every effect
                    Link(c, "Preview effect", null, () =>
                    {
                        if (!SetCfg.GetBool("genie", true)) { SetStatus("Turn on Genie effect to preview it."); return; }
                        DockForm.Instance.BeginInvoke(new Action(() => { try { Genie.Preview(); } catch (Exception ex) { Program.Log(ex); } }));
                    });
                    Toggle(c, "Minimize windows into the Dock (as thumbnails)", MinimizedDock.On, v => { SetCfg.SetBool("minimize-to-dock", v); DockForm.Instance.RebuildSoon(); });
                    break;

                case "windows-previews":
                    Head("Window previews");
                    c = NewCard();
                    {
                        SetRow when = null, multi = null;
                        Toggle(c, "Show window previews", SetCfg.GetBool("window-previews", true), v => { SetCfg.SetBool("window-previews", v); if (when != null) when.Widget.Enabled = v; if (multi != null) multi.Widget.Enabled = v; });
                        string[] wtv = { "hover", "click" };
                        when = PickerRow(c, "Show previews", new[] { "On hover", "On click" }, SetCfg.Get("window-preview-trigger") == "click" ? 1 : 0, i => { SetCfg.Set("window-preview-trigger", wtv[i], false); return true; }, "Couldn't change when previews appear.");
                        when.Widget.Enabled = SetCfg.GetBool("window-previews", true);
                        multi = Toggle(c, "Only show previews for apps with multiple windows", SetCfg.GetBool("preview-multi-only", true), v => SetCfg.SetBool("preview-multi-only", v));
                        multi.Widget.Enabled = SetCfg.GetBool("window-previews", true);
                    }
                    Note("Previews show an app's open windows from its Dock icon.");
                    break;

                case "menubar":
                    Head("Status bar");
                    c = NewCard();
                    {
                        SetRow auto = null;
                        Toggle(c, "Show status bar", SetCfg.GetBool("bar-show", true), v => { SetCfg.SetBool("bar-show", v); auto.Widget.Enabled = v; TopBar.VisibilityNow(); });
                        auto = Toggle(c, "Automatically hide the status bar", SetCfg.GetBool("bar-autohide", false), v => { SetCfg.SetBool("bar-autohide", v); TopBar.VisibilityNow(); });
                        auto.Widget.Enabled = SetCfg.GetBool("bar-show", true);
                    }
                    Note("With auto-hide, point at the top edge to show the bar.");
                    StatusIconsCard();
                    Head("Date and time");
                    c = NewCard();
                    PickerRow(c, "Clicking the date opens", new[] { "MacDock calendar", "Windows calendar" }, TopBar.ClockOpensWindows ? 1 : 0, i => { SetCfg.SetBool("bar-clock-windows", i == 1); return true; }, "Couldn't change what the date and time opens.");
                    string[] timeKeys = { "clock", "calendar", "both" };
                    PickerRow(c, "Clicking the time opens", new[] { "Clock", "Same as the date", "Clock and calendar" }, Math.Max(0, Array.IndexOf(timeKeys, ClockCities.TimeOpens)), i => { SetCfg.Set("bar-time-opens", timeKeys[i], false); return true; }, "Couldn't change what the time opens.");
                    Head("Readouts and order");
                    SubPageCard("menubar-readouts", "menubar-order");
                    Head("Control Center");
                    SubPageCard("controlcenter");

                    Head("Display and spacing");
                    c = NewCard();
                        { int[] tr = { 0, 2, 4, 6, 8, 10 }; int tc; int.TryParse(SetCfg.Get("bar-reserve-trim"), out tc); int ti = Array.IndexOf(tr, tc); if (ti < 0) ti = 0;
                          PickerRow(c, "Space reserved under the menu bar", tr.Select(v => v == 0 ? "Full bar height" : "Bar height minus " + v + " px").ToArray(), ti, i => { SetCfg.Set("bar-reserve-trim", tr[i].ToString(), false); TopBar.ReserveNow(); return true; }, "Couldn't change the reserved space."); }
                        { var scr = Screen.AllScreens; string cm = SetCfg.Get("bar-monitor"); int mi = 0;
                          for (int k = 0; k < scr.Length; k++) if (string.Equals(scr[k].DeviceName, cm, StringComparison.OrdinalIgnoreCase)) mi = k + 1;
                          var mo = new List<string> { "Main display" };
                          for (int k = 0; k < scr.Length; k++) mo.Add("Display " + (k + 1) + " (" + scr[k].Bounds.Width + "x" + scr[k].Bounds.Height + ")" + (scr[k].Primary ? " - main" : ""));
                          PickerRow(c, "Menu bar and island display", mo.ToArray(), mi, i => { SetCfg.Set("bar-monitor", i == 0 ? "" : scr[i - 1].DeviceName, false); return true; }, "Couldn't change the display."); }
                        { int[] sp = { 0, 2, 4, 6, 8, 10, 14, 18, 24 }; int cur; int.TryParse(SetCfg.Get("bar-spacing"), out cur); int si = Array.IndexOf(sp, cur); if (si < 0) si = 0;
                          PickerRow(c, "Extra spacing between items", sp.Select(v => v == 0 ? "None" : v + " px").ToArray(), si, i => { SetCfg.Set("bar-spacing", sp[i].ToString(), false); return true; }, "Couldn't change the spacing."); }
                    Note("Extra spacing adds room after every item.");

                    Head("Padding");
                    c = NewCard();
                    PadRow(c, "Horizontal padding", "bar-pad-x", TopBar.MinPadX, TopBar.MaxPadX);
                    PadRow(c, "Vertical padding", "bar-pad-y", TopBar.MinPadY, TopBar.MaxPadY);
                    Link(c, "Reset padding", null, () => { SetCfg.Set("bar-pad-x", "0", false); SetCfg.Set("bar-pad-y", "0", false); TopBar.PadNow(); BuildPage(current); });

                    Head("Windows tray icons");
                    c = NewCard();
                    Toggle(c, "Show tray icons in the menu bar", TrayIcons.BarOn, v => { TrayIcons.BarOn = v; });
                    Toggle(c, "Show the tray arrow", TrayIcons.Arrow, v => { TrayIcons.Arrow = v; });
                    Toggle(c, "Fold tray icons into a small handle", TrayIcons.Collapsible, v => { TrayIcons.Collapsible = v; });
                    Toggle(c, "Keep them folded", TrayIcons.Collapsed, v => { TrayIcons.Collapsed = v; });
                    Link(c, "Choose tray icons", TrayIcons.Selected().Count + " shown", () => GoTo("tray", true));
                    Note("Click an icon to use it; scanning briefly opens the tray.");
                    break;

                case "menubar-clock": case "menubar-controls": case "menubar-status": case "menubar-tools": case "menubar-apps":
                    StatusIconsPage(key);
                    break;

                case "menubar-readouts":
                    Head("Show in the menu bar");
                    c = NewCard();
                    Toggle(c, "CPU usage", SetCfg.GetBool("stats-cpu", true), v => SetCfg.SetBool("stats-cpu", v));
                    Toggle(c, "Memory (RAM) usage", SetCfg.GetBool("stats-ram", true), v => SetCfg.SetBool("stats-ram", v));
                    Toggle(c, "Disk usage", SetCfg.GetBool("stats-disk", false), v => SetCfg.SetBool("stats-disk", v));
                    Toggle(c, "Network speed", SetCfg.GetBool("stats-net", false), v => SetCfg.SetBool("stats-net", v));
                    { string[] nmv = { "both", "down", "up" }; int ni = Array.IndexOf(nmv, SetCfg.Get("stats-net-mode") ?? "both"); PickerRow(c, "Network speed shows", new[] { "Download and upload", "Download only", "Upload only" }, ni < 0 ? 0 : ni, i => { SetCfg.Set("stats-net-mode", nmv[i], false); return true; }, "Couldn't change the network display."); }
                    Toggle(c, "Arrows next to network speed", SetCfg.GetBool("stats-net-arrows", true), v => SetCfg.SetBool("stats-net-arrows", v));
                    Toggle(c, "Temperature", SetCfg.GetBool("stats-temp", false), v => SetCfg.SetBool("stats-temp", v));
                    Toggle(c, "Weather as text with the readouts", SetCfg.GetBool("stats-weather", false), v => SetCfg.SetBool("stats-weather", v));
                    Toggle(c, "Use Activity Monitor", SetCfg.GetBool("taskmgr-own", true), v => SetCfg.SetBool("taskmgr-own", v));
                    Note("Click a readout to open Activity Monitor (Windows' Task Manager when the switch is off).");
                    break;

                case "menubar-order":
                    Head("Order of items on the right");
                    c = NewCard();
                    {
                        var names = BarLayout.Names;
                        var order = BarLayout.Order();
                        var posOpts = Enumerable.Range(1, order.Count).Select(n => n == 1 ? "1 (far right)" : n == order.Count ? n + " (leftmost)" : n.ToString()).ToArray();
                        for (int oi = 0; oi < order.Count; oi++)
                        {
                            string oid = order[oi];
                            PickerRow(c, names[oid], posOpts, oi, pos => { BarLayout.Move(oid, pos); BeginInvoke((Action)(() => BuildPage(current))); return true; }, "Couldn't move that item.");
                        }
                        Link(c, "Reset order", null, () => { SetCfg.Set("bar-order", string.Join(",", BarLayout.BarDefaultOrder), false); SetCfg.Set("bar-spacing", "0", false); BuildPage(current); });
                    }
                    Note("Drag icons on the menu bar, or set positions here.");
                    break;

                case "controlcenter":
                    Head("Layout");
                    c = NewCard();
                    Toggle(c, "Show camera, microphone and location use", CcPrivacy.On, v => SetCfg.SetBool("cc-privacy", v));
                    Link(c, "Reset Control Center to default", null, () => { CcLayout.Reset(); if (TopBar.CcHost != null) TopBar.CcHost.CcRefresh(); BeginInvoke((Action)(() => BuildPage("controlcenter"))); });
                    Note("Use \"Edit Controls\" in Control Center to arrange it.");

                    Head("Motion");
                    c = NewCard();
                    Toggle(c, "Animate Control Center icons", SetCfg.GetBool("cc-icon-animation", true), v => SetCfg.SetBool("cc-icon-animation", v));

                    Head("Capture tiles");
                    c = NewCard();
                    Toggle(c, "Screenshot tile", ScreenCapture.TileShot, v => Panels.CcSetMember("shot", v));
                    Toggle(c, "Screen record tile", ScreenCapture.TileRec, v => Panels.CcSetMember("rec", v));
                    Note("Choose which capture tiles appear in Control Center.");

                    Head("File Share");
                    c = NewCard();
                    Toggle(c, "Send and receive with phones and computers", PhoneShareServer.Enabled, v => { PhoneShareServer.Enabled = v; Panels.CcSetMember("iphone", v); });
                    Link(c, "Open File Share", null, () => ShareCard.Open(null));
                    Note("Shares over the same Wi-Fi by code or address; not AirDrop.");
                    c = NewCard();
                    FolderRows(c, "received files", PhoneShareServer.ChosenDir, PhoneShareServer.DefaultDir, PhoneShareServer.ChooseDir, PhoneShareServer.ResetDir, () =>
                    {
                        try { string d = PhoneShareServer.ChosenDir; System.IO.Directory.CreateDirectory(d); System.Diagnostics.Process.Start("explorer.exe", "\"" + d + "\""); }
                        catch (Exception ex) { Program.Log(ex); }
                    });

                    Head("Screen Mirroring");
                    c = NewCard();
                    Toggle(c, "Screen Mirroring tile", Panels.CcHas("cast"), v => Panels.CcSetMember("cast", v));
                    Note("Adds a tile to connect wireless (Miracast) displays.");
                    break;

                case "island":
                    IslandPage();
                    break;
                case "windows-settings":
                    Head("Windows settings");
                    Note("Each page opens the matching part of Windows Settings, or shows a few live controls.");
                    SubPageCard(WindowsPages);
                    break;
                case "island-widgets": IslandWidgetsPage(); break;
                case "island-nowplaying": IslandNowPlayingPage(); break;
                case "island-alerts": IslandAlertsPage(); break;
                case "island-popups": IslandPopupsPage(); break;
                case "island-gestures": IslandGesturesPage(); break;
                case "island-internet": InternetSettings(); break;
                case "island-siri": SiriSettings(); break;
                case "island-advanced": IslandAdvancedPage(); break;

                case "capture": CapturePage(); break;
                case "dictation": DictationPage(); break;
                case "dictation-engine": DictationEnginePage(); break;
                case "dictation-advanced": DictationAdvancedPage(); break;
                case "phone": PhonePage(); break;
                case "screensaver": ScreensaverPage(); break;

                case "widgets":
                    WidgetsPage();
                    break;
                case "widgets-gallery": WidgetGalleryPage(); break;
                case "widgets-data": WidgetDataSettings(); break;
                case "capture-recording": RecordingPage(); break;
                case "screensaver-standby": StandByPage(); break;
                case "screensaver-media": SaverMediaPage(); break;
                case "sys-display-sound": case "sys-network-wifi": case "sys-network-bluetooth": case "sys-network-advanced": case "sys-notif-apps": case "sys-privacy-permissions": case "sys-apps-startup": case "sys-apps-installed":
                    SysSubPage(key);
                    break;

                case "shortcuts":
                    Head("Apps and system");
                    c = NewCard();
                    HotkeyRow(c, "Search (Spotlight)", "hotkey-spotlight", HotkeyHook.DefaultSpotlight);
                    HotkeyRow(c, "Launchpad", "hotkey-launchpad", HotkeyHook.DefaultLaunchpad);
                    Info(c, "Lock screen", "Win + L");
                    Toggle(c, "Calculator key opens Calculator", CalculatorKey.On, v => { SetCfg.SetBool("calculator-key", v); CalculatorKey.Apply(); });
                    Note("Click a shortcut, then press keys with Win, Ctrl, Alt or Shift.");
                    Head("Emoji");
                    c = NewCard();
                    HotkeyRow(c, "Emoji & Symbols", EmojiKeys.CfgKey, EmojiKeys.Default);
                    Toggle(c, "Apple-style emoji in MacDock", EmojiFont.InText, v => EmojiFont.InText = v);
                    Toggle(c, "Suggest emoji while typing", EmojiSuggest.On, v => EmojiSuggest.On = v);
                    Note("Type : and two letters. Apps that share no text can't show it; passwords are skipped.");
                    c = NewCard();
                    Toggle(c, "Online GIFs", GifCfg.On, v => { if (v) MacBox.Show(this, GifCfg.Notice, "Online GIFs"); GifCfg.On = v; });
                    Note("From Wikimedia Commons, no key needed. They load only while the GIF tab is open.");
                    Note("Emoji are Google's Noto Color Emoji (SIL OFL); Apple's font can't be bundled.");
                    Head("Trackpad gestures");
                    SubPageCard("touchpad");
                    break;

                case "touchpad": TouchpadGesturesPage(); break;

                case "corners":
                    Head("When the pointer is pushed into a corner");
                    c = NewCard();
                    for (int k = 0; k < 4; k++)
                    {
                        int corner = k;
                        PickerRow(c, HotCorners.Places[k], HotCorners.Names, Array.IndexOf(HotCorners.Values, HotCorners.Chosen(k)), i =>
                        {
                            SetCfg.Set(HotCorners.Keys[corner], i == 0 ? null : HotCorners.Values[i], false);
                            DockForm.Instance.BeginInvoke((Action)HotCorners.Reload);
                            return true;
                        }, "Couldn't save");
                    }
                    Note("Push the pointer into the same corner again to close it.");
                    Note("A corner where two displays meet does nothing, nor does any over a full-screen film or game.");
                    break;

                case "launchpad":
                    Head("Appearance");
                    c = NewCard();
                    PickerRow(c, "Launchpad style", new[] { "Applications panel", "Classic", "Full screen" }, Array.IndexOf(new[] { "panel", "classic", "fullscreen" }, MissionControl.StyleName), i => { string s = new[] { "panel", "classic", "fullscreen" }[i]; SetCfg.Set("launchpad-style", s, false); return MissionControl.StyleName == s; }, "Couldn't change the Launchpad style.");
                    Note("Applications panel: a glass panel over the desktop with categories and a Grid or List view (the \"...\" button). Right-click an app to change its category. Classic: the earlier centred panel. Full screen: pages of large icons, as in older macOS; hold an icon to rearrange or remove.");
                    c = NewCard();
                    Toggle(c, "Hover animation", MissionControl.HoverSetting, v => SetCfg.SetBool("launchpad-hover", v));
                    Note("Icons lift under the pointer. Off: a plain highlight.");
                    Head("Folders");
                    c = NewCard();
                    Toggle(c, "Show folders in Launchpad", LaunchpadFolders.Shown, v => { SetCfg.SetBool("launchpad-folders", v); MissionControl.FoldersChanged(); });
                    Note("Right-click a folder or app in Launchpad to hide it.");
                    List<string> hiddenFolders = LaunchpadFolders.Names().Where(LaunchpadFolders.IsHidden).ToList();
                    if (hiddenFolders.Count > 0)
                    {
                        Head("Hidden folders");
                        c = NewCard();
                        foreach (string name in hiddenFolders)
                        {
                            string folder = name;
                            Link(c, folder, "Unhide", () => { LaunchpadFolders.SetHidden(folder, false); MissionControl.FoldersChanged(); BeginInvoke((Action)(() => { if (current == "launchpad") BuildPage(current); })); });
                        }
                    }
                    Head("Open now");
                    c = NewCard();
                    Link(c, "Launchpad (all apps)", null, () => MissionControl.Toggle(true));
                    Head("Related settings");
                    c = NewCard();
                    Link(c, "Launchpad shortcut", null, () => GoTo("shortcuts", true));
                    Link(c, "Launchpad button in the Dock", null, () => GoTo("dock", true));
                    break;

                case "icons":
                    Head("Icon style");
                    c = NewCard();
                    Toggle(c, "Use original app icons", SetCfg.GetBool("original-icons", false), v => { SetCfg.SetBool("original-icons", v); IconChoice.Changed(); });
                    Toggle(c, "Use macOS-style icons", SetCfg.GetBool("icons", true), v => SetCfg.SetBool("icons", v));
                    RestartRow(c);
                    Note("On: apps show their own icons instead of MacDock's.");
                    Head("Custom icon pack");
                    c = NewCard();
                    Info(c, "Installed icons", IconPack.CustomPackCount() + " in custom-pack");
                    Link(c, "Install icon pack from folder...", null, () =>
                    {
                        using (var fd = new MacFolderDialog { Description = "Choose a folder of icons (PNG, ICO or ICNS named after each app)" })
                            if (fd.ShowDialog(this) == DialogResult.OK) InstallIconPack(fd.SelectedPath);
                    });
                    Link(c, "Install icon pack from .zip...", null, () =>
                    {
                        using (var od = new MacOpenDialog { Title = "Choose an icon pack", Filter = "Zip archive (*.zip)|*.zip" })
                            if (od.ShowDialog(this) == DialogResult.OK) InstallIconPack(od.FileName);
                    });
                    Link(c, "Open custom pack folder", null, () => { try { Directory.CreateDirectory(IconPack.CustomDir); } catch (Exception ignoredEx) { DockLog.Swallowed(ignoredEx); } SetUi.OpenTarget(IconPack.CustomDir); });
                    Link(c, "Remove custom pack", null, () => { IconPack.RemovePack(); IconChoice.Changed(); BuildPage("icons"); });
                    Note("One image per app, named like the app (Chrome.png).");
                    Head("macOS icon downloads");
                    c = NewCard();
                    Field(c, "macosicons.com API key", SetCfg.Get("macosicons-key"), null, true, v => SetCfg.Set("macosicons-key", v.Length == 0 ? null : v, true));
                    Link(c, "Find macOS icons for Dock apps...", null, () => IconFetcher.FindIcons(DockForm.Instance.AppsWithoutMacIcon()));
                    Link(c, "Open icons folder", null, () => { try { Directory.CreateDirectory(AppPaths.IconsDir); } catch (Exception ignoredEx) { DockLog.Swallowed(ignoredEx); } SetUi.OpenTarget(AppPaths.IconsDir); });
                    break;

                case "sys-personal":
                    BuildSystemLinks(key);
                    break;

                case "sys-files":
                    Head("File Explorer");
                    c = NewCard();
                    Toggle(c, "Show file name extensions", SetUi.RegInt(Advanced, "HideFileExt", 1) == 0, v => { SetUi.RegSet(Advanced, "HideFileExt", v ? 0 : 1); SetUi.BroadcastSettingChange("ShellState"); });
                    Toggle(c, "Show hidden files and folders", SetUi.RegInt(Advanced, "Hidden", 2) == 1, v => { SetUi.RegSet(Advanced, "Hidden", v ? 1 : 2); SetUi.BroadcastSettingChange("ShellState"); });
                    Note("Press F5 in open Explorer windows to update them.");
                    Head("More");
                    c = NewCard();
                    Link(c, "Folder options", null, () => Process.Start("control.exe", "folders"));
                    Open(c, "Open This PC", "shell:MyComputerFolder");
                    break;

                case "sys-about":
                    Head("This PC");
                    c = NewCard();
                    Info(c, "Device name", Environment.MachineName);
                    Info(c, "User", Environment.UserName);
                    Info(c, "Windows", Environment.OSVersion.VersionString);
                    Info(c, "System type", Environment.Is64BitOperatingSystem ? "64-bit" : "32-bit");
                    Info(c, "Processors", Environment.ProcessorCount.ToString());
                    Head("More");
                    c = NewCard();
                    Open(c, "About (Windows Settings)", "ms-settings:about");
                    Link(c, "Task Manager", "Ctrl + Shift + Esc", () => Process.Start("taskmgr.exe"));
                    break;

                case "about":
                    Head("About MacDock");
                    c = NewCard();
                    Info(c, "Credits", null).Sub = Credits.Line; // under the title, wrapped, so it is never cut off
                    Link(c, "What's New...", null, () => WhatsNewForm.Open());
                    Link(c, "Welcome tour...", null, () => OnboardingForm.Open());
                    Head("Follow us");
                    c = NewCard();
                    foreach (string[] l in Credits.Links) { string u = l[1]; Link(c, l[0], null, () => SetUi.OpenTarget(u)); }
                    break;

                default:
                    BuildSystemLinks(key);
                    break;
            }
        }

        // "Switch automatically" under Dark mode, with the times or the city it goes by.
        void AutoThemeRows(SetCard c)
        {
            int mode = AutoTheme.Mode;
            PickerRow(c, "Switch automatically", AutoTheme.Names, mode, i => { AutoTheme.SetMode(i); ReapplyTheme(); return true; }, "Could not change this.");
            string how = "";
            if (mode == 2)
            {
                AutoThemeTime(c, "Light from", AutoTheme.LightKey, AutoTheme.LightAt);
                AutoThemeTime(c, "Dark from", AutoTheme.DarkKey, AutoTheme.DarkAt);
                how = AutoTheme.LightAt == AutoTheme.DarkAt ? " Choose two different times." : " Type a time such as 19:00 or 7 pm.";
            }
            else if (mode == 1)
            {
                Field(c, "City (empty: from time zone)", Wallpapers.City, null, false, v =>
                {
                    SetCfg.Set("wallpaper-city", v.Length == 0 ? null : v, false); // one city for this and the time of day wallpapers
                    Wallpapers.Sync();
                    AutoTheme.Changed();
                    OnUi(() => { if (current == "appearance") BuildPage(current); });
                });
                WpSun.Place place = WpSun.Current(Wallpapers.City);
                DateTime rise, noon, set;
                WpSun.Times(DateTime.Today.AddHours(12).ToUniversalTime().Date, place, out rise, out noon, out set);
                if (Wallpapers.City.Length > 0 && WpSun.Find(Wallpapers.City) == null) how = " \"" + Wallpapers.City + "\" isn't in the city list.";
                how += " Sunrise " + rise.ToLocalTime().ToString("HH:mm") + ", sunset " + set.ToLocalTime().ToString("HH:mm") + " (" + place.Name + ").";
            }
            Note("Dark mode also switches Windows apps." + (mode == 0 ? "" : " Switching by hand lasts until the next change." + how));
        }

        void AutoThemeTime(SetCard c, string label, string key, TimeSpan now)
        {
            SetRow row = null;
            row = Field(c, label, AutoTheme.TimeText(now), null, false, v =>
            {
                TimeSpan t = AutoTheme.ParseTime(v) ?? now; // something else typed: the old time comes back
                row.Widget.Text = AutoTheme.TimeText(t);
                if (t == now) return;
                bool same = AutoTheme.LightAt == AutoTheme.DarkAt;
                now = t;
                SetCfg.Set(key, AutoTheme.TimeText(t), true);
                AutoTheme.Changed();
                // Only when the note changes: a rebuild would take the caret out of the next field, or a click off its row.
                if (same != (AutoTheme.LightAt == AutoTheme.DarkAt)) OnUi(() => { if (current == "appearance") BuildPage(current); });
            });
        }
    }
}
