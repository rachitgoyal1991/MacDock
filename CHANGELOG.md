# Changelog

## v3.7.0 (2026-12-29)
### New
- Workspaces: right-click the Dock > Workspaces > Save Open Windows. Clicking the new Dock tile puts the windows back in place and starts the apps that are missing. Websites, administrator apps and other virtual desktops are not included, and it has not been tested on a second display.
- Folder grid: sort by name, date or kind, move with the arrow keys, and press Space to preview a file.
- Dock menus: a list of the app's windows, New Window, Hide, Show in Explorer, Close Window and Close All Windows.
- Automatic dark mode at sunset or at fixed times (Settings > Appearance, off by default).
- Sticky notes you remove go to Recently Deleted in Notes.

### Improved
- Back up settings now covers all your settings, notes and reminders. Passwords, keys and secret calendar addresses are left out. A copy of your current settings is kept before a restore.
- Do Not Disturb also holds back MacDock's own notification pop-ups, including phone calls. Turn on "Show notifications during Do Not Disturb" to keep them.
- The menu bar, Clock panel, Island and Calendar follow Windows' 12 or 24-hour setting.
- Timers and snoozed alarms survive a restart. Reminders, calendar alerts and timers show a banner when the Dynamic Island is off.
- The menu bar names and quits the right app when a Store app is in front.
- Opening a file that was moved, or that no app can open, says so.
- Long notes in Settings wrap instead of being cut off.

### Fixed
- Force Quit on a web app could close the whole browser. It now asks first and ends only the app you chose.
- Close in a Dock menu closed every window of the app.
- Esc during a screen recording deleted the video. It now goes to the Recycle Bin.
- A cancelled or interrupted File Share transfer was saved as a finished file, and Cancel did not stop sending. Received folders keep their subfolders, and turning receiving off is remembered.
- A deleted clipboard pin came back after a restart.
- The Battery Saver tile lost your own battery level.
- Airplane Mode turned on radios that were off before.
- App icons could show a small icon or the MacDock logo after a start.
- Clicking a snapped pair behind another window minimized it instead of bringing it forward.
- A damaged settings file could not be restored.

## v3.6.0 (2026-12-27)
### New
- Folder grid: a folder in the Dock shown as a grid (right-click > View As > Grid) has everything in it and scrolls. Subfolders open in the same panel, with a button back.

### Improved
- Move to Recycle Bin asks before anything is deleted for good: files too big for the Recycle Bin, network folders and drives without one. This covers the Dock's Recycle Bin, folders in the Dock, Quick Look, the capture card, PC Manager and the uninstaller.
- Automatic clean-up leaves files the Recycle Bin can't take where they are.
- Less waiting when a monitor is connected: MacDock no longer stops to ask the display driver for its modes.

### Fixed
- Cancelling in the uninstaller stops there, instead of asking for administrator rights.

## v3.5.3 (2026-12-25)
### Improved
- Mac pointers redrawn in the style of macOS 26: a rounder arrow, a slimmer hand, resize triangles and a soft shadow. The beach ball spins.

### Fixed
- The Mac pointers were blurry: they are now drawn at the exact size for each display.
- Uninstalling puts the normal Windows pointers back at once.

## v3.5.2 (2026-12-25)
### New
- A full Dock shrinks its icons until all of them fit the display, and they grow back when apps close. The size you chose stays saved.

### Fixed
- MacDock could close when a very full Dock was on a second display wider than the main one.

## v3.5.1 (2026-12-24)
### Improved
- Check for Updates looks at this repository's releases (github.com/rachitgoyal1991/MacDock).

### Fixed
- Folder stacks (fan, grid and list) were half size on a display with a higher scale than the main one.
- Clicking a name high up in a folder fan could open the item above it, or nothing.

## v3.5.0 (2026-12-24)
### New
- App Switcher: Alt+Tab shows one row of app icons, like Command-Tab. Letting go opens the app; arrows and the pointer choose, Q quits, H hides, Esc cancels. Alt+` goes through the windows of the app in front.
- Show Desktop: click the wallpaper beside the Dock and the windows slide down, leaving a strip in view. Clears every display; click again to bring them back.
- Hot Corners (Settings > Dock, off by default): Mission Control, Application Windows, Desktop, Notification Center, Apps, Quick Note, screen saver, display sleep or lock.
- Drag an icon off the Dock to remove it.
- The Dock moves to another display when the pointer rests on that display's bottom edge.
- App icons bounce when an app wants attention, and carry red badges with unread counts.
- Mac-style mouse pointers while MacDock runs (Settings > Appearance > Pointer).

### Improved
- Liquid Glass look for the Dock and Control Center; Control Center tiles and text are larger.
- Dynamic Island: even near-black glass, softer icons and smoother text.
- Dock menu, Wi-Fi panel, switches and tabs are closer to macOS.
- Faster opening of Control Center, Search and the Applications panel, and less background work.
- Menu bar, Settings and Island are laid out properly on high-DPI displays.

### Fixed
- The Dock did not grow when several apps opened, so its ends were cut off.
- Dock names, the Dock menu, window previews and folder pop-ups were half size on a display with a higher scale than the main one.
- Reliability and security fixes across downloads, settings and File Share.

## v3.4.1 (2026-12-04)
### Removed
- The support/donation QR card, from the welcome tour, What's New, Settings > About and the README.

### New
- Phone notifications and Bluetooth pairing.
- Dictation (voice typing), recognised on the PC.
- Your own capture shortcuts, Share in Notes, Lock Menu Bar Items, and Create Memoji / Create Emoji.

### Improved
- Activity Monitor, Settings scrolling and search, and Uninstall in Launchpad.

### Fixed
- Pinned folders keep their icon when Windows is slow to deliver it; the Dock no longer jumps when its width changes; minimized windows show thumbnails; window previews no longer flash black.

## v3.4.0 (2026-12-02)
### New
- Island timer view: a ruler to set the time, a running view and a compact dial in the pill. Hover the compact timer to open it; the Control Center Timer tile opens it too.
- One timer and stopwatch shared by the Dynamic Island and the desktop widgets, with optional alert tones (off by default).
- Hover and press animation on desktop widgets and the Dynamic Island: a soft light follows the pointer, buttons lift slightly, and it keeps following while you scroll a stack.
- Launchpad: All Apps and Hidden categories, and single apps can now be hidden (right-click > Hide App).
- Now Playing: choose your music app in Settings; pressing Play with nothing playing opens it, or the last app you used.
- StandBy and the screensaver have a Wallpaper style, with a transition from the home screen to the lock screen (off by default).
- Wallpapers: 60 time-of-day sets, a choice of download location, right-click to delete a downloaded picture, and 258 aerial clips. A Memory saver switch (off by default) plays the 2K copy of an aerial clip to use less memory.

### Improved
- File Share is faster (about 150 MB/s measured on loopback), shows files as a list, grid or stack, and lets you choose the save folder.
- Uninstall questions are macOS-style glass alerts with the app's icon and readable buttons in Dark Mode.
- Launchpad icons grow smoothly under the pointer together with their names, with no wobble.
- The Dynamic Island has no shadow when closed or compact, and its symbols are drawn sharper.
- The installer keeps downloaded wallpapers and aerial clips in Pictures\MacDock Wallpapers, so updating never removes them.

### Fixed
- The Uninstall question in Launchpad no longer disappears together with Launchpad, which left Uninstall doing nothing.
- One touchpad swipe moved two Island cards; level sliders no longer take over a stack scroll; a fast sideways swipe no longer flips cards; a swipe on a single-card row no longer closes the Island.
- The Now Playing sheet no longer shows a doubled hover highlight.
- Long activity titles in the Island are truncated cleanly.

### Not yet verified
Physical touchpad scrolling, a real phone for File Share, idle start and locking with the new StandBy style, and 4K HEVC aerial playback as a desktop wallpaper.

## v3.3.0 (2026-12-01)
### New
- Wallpaper photos you download only when you want them (with pause and resume), an online gallery, aerial video wallpapers, automatic wallpaper change (off by default) and a choice of download folder.
- New drawn profile pictures: symbols and illustrations.
- A macOS-style slider knob that magnifies the track while you hold it.
- Check for Updates shows a notification banner.
- Swipe between apps with three or four fingers (part of Touchpad Gestures, off by default).
- Launchpad: hover and press animation, hide folders, and show folder apps on their own.
- Status bar can be switched off or auto-hidden.
- Desktop widgets: Edit Stack, a Screen Time widget, and widgets that keep their place across monitors.
- StandBy: choose which screens you swipe between, and which comes first.
- Sticky notes with formatting, lists and colours.

### Improved
- Control Center and other glass surfaces have a refined rim; menus and the expanded Dynamic Island use a softer one, and the island's outer edge has none.
- Smoother Settings transitions and widget, Dock and Island animations, at the same speed on every refresh rate.
- iPhone Share is now File Share: it works with any browser on the same Wi-Fi, and you can drop files on the Dynamic Island.
- Uninstall in Launchpad handles desktop, MSI, Store and portable apps.
- Settings are backed up before each new version, and damaged files are never overwritten automatically.
- Updates: the installer is downloaded, its SHA-256 checked, and run only when you click Yes.
- Start at login uses one standard sign-in entry; the scheduled task is gone.

### Fixed
- Pinned folders no longer turn into a tinted logo when Windows can't provide their icon.
- Minimized windows show a window picture, and the Dock no longer jumps when its width changes.
- Window previews no longer flash black rectangles.
- App swipes that did nothing or flashed the previous app, wallpaper or menu bar.
- Scrolling in the Dynamic Island with the mouse wheel.
- Edit Stack no longer freezes when closing, and stacks scroll for the whole touchpad swipe.

### Updating from 3.2.0 or earlier
Download `MacDock-Setup.exe` and run it. Your pins and settings are kept.

## v3.2.0 (2026-11-30)
### Desktop widgets
- macOS-style widgets on the wallpaper, over 40 kinds: Clock, Digital Clock, Calendar, Up Next, Weather, Reminders, Notes, Battery, Music, System, World Clock, Calculator, Screen Time, Photos, Stickies, Timer, Quick Actions, Island Card, Apple Music, Stocks, Gold Rate, Cricket, Mutual Funds and more. Three sizes, drag and snap, and an Edit Widgets gallery.
- Click a widget to expand it; drag one onto another to stack them, with Smart Stack.
- Online widgets (stocks, gold, cricket, fund prices, news) are off until you turn them on.
### Wallpapers and screensaver
- Settings > Wallpaper: five original MacDock wallpapers with light and dark versions.
- Screensaver with an iPhone-style StandBy: full-screen clock faces, calendar, weather, now playing and photos, widget stacks and a night look; it can also play your own video.
### Dynamic Island
- Siri-style assistant: type or speak a request (Windows offline speech, only after a click). It acts on this PC; an optional on-device model, downloaded only when you press Download, answers other questions.
- Sliding tab pill, iOS-style Reminders card and list, and Quick Note with multiple notes.
### Region
- Holidays, units, currency, markets and weather units follow your region, detected from Windows or chosen in Settings > Widgets.
### Dock and Launchpad
- Lock one icon's position or the whole dock; grouped right-click menu.
- Rename apps on their Launchpad tile; redesigned Launchpad; icon jitter fixed.
### Control Center and displays
- Rebuilt Edit Controls, many new tiles, expandable Media and Sound cards, wireless display and external monitor brightness.
- Mouse-wheel brightness and volume.
### More
- Stage Manager, screen recorder, screenshot pop-up, touchpad gestures with three-finger drag (off by default), iPhone Share, World Clock, calendar.
- "What's New" screen after an update (also in Settings > About).
### Fixed
- Settings scrolling and the weather city.
- Setup removes the start-up task through the Task Scheduler API.
### Menu bar
- Drag status icons to reorder them, as on macOS; drag one down off the bar to remove it. Reset order is in Settings > Menu bar.
- Network speed is now its own item, separate from the CPU and memory readouts.
### Dark Mode
- Switching light and dark now cross-fades the dock, menu bar and Control Center instead of jumping.
- Control Center colours follow macOS: bright glass in light, smoked glass in dark, white toggle circles with blue icons, a white Dark Mode pill, and dark slider fills in light.
### Control Center Display panel
- Click the Display card's title to expand it: brightness per screen, Dark Mode, Night Light and its warmth, Display Settings.
### Island tab bar
- Settings > Dynamic Island > Tab bar: hide the bar, choose and reorder tabs, hide the selected label or the note button, pick the opening tab.
- New tabs: Playing, Weather, Calendar, Timers, Activity, Battery, Note, Controls.
### Task Manager widget
- Activity Monitor-style dock widget: live CPU (user and system), memory pressure, network and disk graphs in small and medium sizes on live glass, plus top processes with a confirmed End Process. Switch: Settings > Widgets > System.
### Blur style
- New Settings > General option "Blur style": Custom glass (default) or Native acrylic (live Windows blur behind the menu bar and menus).
### Weather
- Temperatures are Celsius unless Fahrenheit is picked (Settings > Dynamic Island > Weather).
- With no city chosen, the city now comes from the internet connection (ipwho.is) instead of the time zone; search still overrides it, and there is a Refresh row.
- The menu bar weather readout uses the same city and unit.
### Quick Note button
- A small note button beside the Alerts tab in the island opens the note box (Return or Done saves, Esc cancels). Switch: Settings > Dynamic Island > Tab bar.
### Screenshots and recording
- New Settings page "Screenshots & Recording": choose, open or reset the screenshot and screen recording folders.
- Screen recordings made with ffmpeg now save to Videos\Screen Recordings by default. Game Bar recordings stay in Videos\Captures.
- The island screenshot sheet has a "Choose folder" button.
- After a screenshot or recording, and when clicking a recent screenshot: Open, Folder, Share, Copy and Delete (two clicks, to the Recycle Bin).

### Now Playing
- Shuffle and repeat (off, all, one) buttons on the expanded card, for players that support them.
- iOS-style expanded card: large cover, lyrics switch beside the title, favourite (kept on this PC), system volume and a sound output picker.
- Expanded lyrics scroll by wheel, touchpad or drag (following resumes after 3 s), and the lyrics button animates between the two layouts.

### Lyrics
- Dynamic Island: the current lyric line in the playing pill, and scrolling highlighted lyrics in the expanded Now Playing card (plain lyrics when no timing exists). From lrclib.net (title, artist, album, length are sent), cached on this PC. Settings > Dynamic Island has separate switches for the expanded card and the playing pill; needs "Allow internet features".

### Weather, iOS style
- Island card, expanded view and a new dock widget popover: current conditions, 24 hours, 7 days with range bars, feels like, precipitation, wind, humidity, UV, air quality, sunrise and sunset on a sky that follows the weather and time of day.
- Settings: city search or automatic by time zone, °C/°F, km/h or mph, 12/24-hour. Needs "Allow internet features" and "Fetch weather" (both off by default); fetched only while on screen, at most every 15 minutes.

### Image and PDF tools for upload forms
- **Reduce File Size**: JPEG under a limit (20/50/100/200/500 KB or your own), optional exact pixel size (200×230, 35×45 mm at 300 dpi, 140×60, 300×300, custom) with fit or crop. It keeps as much quality as the limit allows (metadata removed first, lossless PNG where it fits, JPEG at the highest fitting quality, fewer pixels only as a last resort) and says when quality or resolution had to drop. PDFs are rewritten so selectable text stays selectable; only PDFs without text can become page pictures.
- Fixed: Settings pickers for size limit, pixel size and save folder are now real drop-downs (they only stepped to the next value and jumped the page to the top).
- **Convert File**: JPG, PNG, BMP, TIFF, GIF and PDF both ways; several files become one PDF (A4 or picture-sized pages). WebP is not supported.
- Both are dock widgets (drop files on the tile) and Dynamic Island cards with drop tiles, each off by default (Settings > Widgets, and Settings > Dynamic Island > Image and PDF tools). Originals are never changed.

### Windows Defender false positives
- The task guard is managed through the Task Scheduler API (no `schtasks.exe` calls) and now checks every 5 minutes instead of every minute (after a crash the dock returns within 5 minutes).
- Clipboard changes are received only while clipboard history is on. Uninstalling an app never goes through `cmd.exe`.
- Version information names GadgetCue; builds are deterministic when VS Build Tools are present, are signed when `MACDOCK_PFX` or `MACDOCK_CERT_THUMBPRINT` is set, and an identical build is not reinstalled.

### Fonts
Settings > Appearance > Font: San Francisco style presets (SF Pro if you installed it, else Inter), Rounded, System, Mono, Serif, Compact and Large sizes, every installed font with a preview, .ttf/.otf import, text size 90-130% and Reset. Restart MacDock to apply.

### Widgets
New dock widgets, each with its own switch in Settings > Widgets (the new ones are off by default). **Productivity**: Focus Timer, Task List, Quick Note, Next Meeting, Habit Tracker. **System**: Clock, Calendar, Battery, System Monitor, Quick Actions, Drives and Trash, Top Apps, Wi-Fi, Display, Startup Apps, Printers. **Media and fun**: Dice and Coin, Photo Frame, Now Playing, Screen Time, Wallpaper Changer, Quote and Word of the Day. **Utilities**: Screenshot, Password Generator, Color Picker, Clipboard History, Calculator and Converter, Folder Stack, Text Snippets, Emoji Picker, Meeting Planner, Screen Ruler, QR Generator, Search Launcher, Link Tile. **Information** (Air Quality, Crypto and News go online only while on, as does Weather): Weather, Sun and Moon, Air Quality and UV, Crypto Ticker (delayed prices), News. **Not included** (they need keys or logins, keyboard hooks, or risky APIs, or have no reliable free source): stocks, sports, QR scanning, VPN toggle, mic and camera switches, Do Not Disturb scheduler, lyrics, podcast or YouTube player, GPU temperature or usage, speed test, OCR and voice capture, typing speed, package and flight tracking.

## v3.1
### New
- **Window previews, upgraded**: each preview has a title row with a close button, fades in and out, and peeks at the window you hover. Clicking an app with several windows shows its previews.
- **Show previews: On hover / On click**, a new choice in Settings.
- **Switch sound output** by clicking a device in the Sound panel.

### Improved
- **Settings regrouped** into clearer categories (including Windows & Previews, Dynamic Island, Control Center and Shortcuts & Gestures), with macOS 27 style pop-up menus.
- **Send with LocalSend** (right-click): folders can be sent, large selections keep the menu entry, items picked together or in quick succession collect in one popup, and no second MacDock process is started per send.
- **Sound panel** follows volume and mute changes made elsewhere while it is open.
- Donation card simplified.

### Fixed
- **Faster app launches**: apps opened from the dock no longer inherit the low disk and memory priority of the startup task.
- **Settings search** finds individual settings and jumps to them.
- **Sound panel**: the output device list no longer fails or stays on "Loading...", and a refresh no longer drops the slider you are dragging.
- **Night Light**: the switch and the strength slider now change the screen right away.
- **Peek** no longer hides the dock, menu bar or island.
- The old "MacDock LocalSend" *Send to* shortcut, which opened Windows' "Open with" box, is repaired at startup.

## v3.0
### Fixed
- **Explorer restarts** (Fixes #7): the dock and menu bar screen space and the taskbar auto-hide are registered again.
- **Genie effect** (Fixes #8): the Windows minimize animation is suppressed while the genie effect is on (for the session only; restored on exit and at the next start). Not yet verified on a second display.
- **Dynamic Island at startup** (Fixes #9): it stays hidden when switched off. The startup case is not yet verified.
- **Auto-hide** (Fixes #19): a 0.4 s grace period before the dock slides away.
- **Start at sign-in is now opt-in.** Answering *No* in setup, silent installs and zip installs no longer turn autostart on. The every-minute scheduled task is gone: when enabled, a single at-logon task (`MacDockGuard`) is used; older minute-only tasks are replaced or removed.
- **Status bar popups.** Opening a menu or status panel closes the island, and a closing panel no longer disturbs the newer one.
- **Night Light slider.** Strength is applied silently through Windows' own settings handler, with no hidden Settings window; the current value is re-read when the panel opens and failed changes are retried.
- **Freezes and lag.** MacDock no longer waits on other apps' windows: focusing, minimizing, restoring and window repositioning are asynchronous, and window scanning runs on its own thread.
- **Memory paging stalls.** The dock no longer trims its own working set. It keeps itself resident and runs at above-normal priority, so it stays responsive under heavy load.
- **Screen flashing.** The menu bar and island are no longer re-raised when they are already on top.
- **Wi-Fi panel.** Rebuilt on the native Windows Wi-Fi API: names with special characters display and connect correctly.
- Clicking empty menu bar space closes menus, and quick taps outside are picked up.

### Added
- **Menu bar and island display** setting (Fixes #10). Not yet verified on a second display.
- **Show Launchpad button in Dock** switch (Fixes #13).
- **Space reserved under the menu bar** setting (Fixes #14).
- **What's new popup:** shown once after an update.
- **Support card** (UPI QR) in the welcome tour's new *Follow and support* page and in Settings > About This PC.
- **Bluetooth scanning.** The Bluetooth panel finds and pairs new devices, with an activity spinner and a *Bluetooth Settings...* link.
- **Bluetooth status icon** in the menu bar shows off, on or connected.
- **Control Center icons** redrawn in the macOS 27 style: sharp vector glyphs and accent-coloured active toggles.
- Wi-Fi password prompt for new networks, and again when a saved password no longer works.
- The Wi-Fi panel shows the cached list at once, then a fresh scan; saved networks are marked, with a *Wi-Fi Settings...* link and a hint when Location access is off.
- "What's new in 3.0" page in the welcome tour.

### Changed
- Per-user installer asks before enabling start at sign-in, writes `install.log` and has a cleaner uninstaller.
- Long status text in menu bar panels gets the width it needs.

## v2.4
### Added
- **Focus tab in the Dynamic Island** (hover the island): a Pomodoro timer with a progress ring on the island, plus water and stand-up trackers. Focus length (15-60 min), break length, daily water goal, water interval and stand-up interval are click-to-step rows in Settings > Menu Bar & Island.
- **Volume and Brightness pop-ups** on the island, **Caps Lock / Num Lock alerts**, and **mic and camera in-use dots**. Each has its own on/off switch in Settings.
- **Notification layout**: the island now shows the app's icon, the title, and "App: preview" under it. MacDock's own alerts use its logo, and apps with no usable icon get a coloured letter badge.
- **Dock separators**: right-click an icon > *Add Separator After* / *Remove Separator*. They are stored as `===` lines in `dock.txt`, so they stay in place when icons are reordered and survive restarts and updates.
- **Settings window** is now a normal resizable window with Windows minimize/maximize/close buttons, the MacDock logo, and a title bar that follows the light or dark theme. Toggle switches animate and are green when on.
- **Installer (`MacDock-Setup.exe`)** now also: sets the dock to use the integrated GPU (power saving), registers start at login, creates the `MacDockGuard` scheduled task (restarts the dock within a minute if it is not running), and starts the dock through that task. The uninstaller removes the GPU preference.
- The installer bundles the fonts, the icon packs (light and dark) and the logo, so a fresh install has the same icons as the dev build.

### Fixed
- **Icon crash**: two threads copying the same cached icon bitmap could throw GDI+ "Object is currently in use elsewhere". Cached icons are now copied under a lock.
- **Dock no longer resizes pop-ups**: always-on-top windows such as Drive notifications are left alone, and small windows are slid out from under the bar but never shrunk.
- **No false hang restart after sleep**: the freeze watchdog ignores the gap when the PC was suspended instead of restarting the dock on wake.
- **Window list**: untitled but real app windows (captioned, or asking for a taskbar button) are listed, a captioned window with a hidden owner counts as the app's main window, and blank UWP shell frames are skipped.
- **Sharper menu bar and settings text** (grid-fitted anti-aliasing) and whole-pixel menu title widths.
- Faster cold start after wake or boot: the default-font warm-up now begins as soon as the app starts.

### Notes
- An idle-timer experiment (slower idle tick) was tried and reverted; idle behaviour is the same as v2.3.
- `mac-dock-rs/` (a Rust port, work in progress) is included as source only. It is not part of this release and the installer does not ship it. Not yet ported: LocalSend, folder Fan/Grid/List, macosicons.com lookup, welcome tour, window-title theming, PWA split.
- The in-app updater only installs a newer exe version, so v2.3 users get this build through *Check for Updates* (the `MacDock-v2.4.zip` asset).

## v2.3
### Performance
- **The menu bar no longer re-reads `dock.txt` on every tick.** It was reading and parsing the settings file about 100 times a second on the UI thread. Settings lookups are now remembered until the file changes. Measured on the dev PC with the dock idle: bar update cost fell from about 800 ms to about 130 ms of UI time per 10 s, and the whole dock's idle CPU fell from about 2.3 s to about 1.2 s per 20 s (roughly 45% less).
- Startup is unchanged: a warm restart shows the bar after about 2 s of CPU time. The first start after installing a new build is slower because icons are rebuilt once; they are cached on disk afterwards.

### Added
- **Status bar readouts**: optional disk usage, network speed, temperature (where the PC exposes it) and weather (looks up your city online). All off by default.
- **Minimize effect**: Genie, Scale or Fade (Settings > Dock).
- **Per-app hidden dock**: @hide-dock-apps=chrome.exe,code.exe in dock.txt auto-hides the dock while those apps are in front.
- **Usage color hints**: CPU/RAM turn orange above 80% and red above 90%; battery icon orange below 20%, red at 10%.
- **Trash shortcuts**: middle-click, or Ctrl/Shift-click, empties the Recycle Bin.
- **Menu bar double-click** on empty space maximizes or restores the front window.
- **Per-app volume** sliders in the Sound panel.
- **Settings no longer freezes the dock on first open** (the ~5 s Windows Forms default-font lookup now happens in the background at startup).
- **Crash and hang safety**: no 'Not responding' ghosting, background-thread errors are logged instead of ending the process, and a dock frozen for 60 s restarts itself through MacDockGuard.
- **Minimize into the Dock**: minimized windows appear as thumbnail tiles (app icon in the corner) before the Recycle Bin; click to restore. Toggle in Settings > Dock.
- **Hover previews switch**: Settings > Dock > Show window previews on hover.
- **Settings > Menu Bar & Island regrouped** into Status readouts, Menu bar buttons, Tray icons, Control Center, Dynamic Island & notifications, Keyboard shortcuts.
- **Menu bar item order and spacing**: move any right-side item (clock, battery, volume, tray icons...) and add extra spacing in Settings > Menu Bar & Island. Network speed can show download, upload or both, with or without arrows.
- **Fan thumbnails**: picture tiles pop on hover like icons; videos show a frame; thumbnails keep their aspect ratio.
- **Folder fan never shows a blank tile**: when Windows has no icon for an item (for example some subfolders), the fan falls back to the file-type icon, then a lettered tile.
- **Single-file installer** (installer\build-setup.ps1).
- **Redesigned welcome tour**: full-height, DPI-aware, with a clearer feature list.
- **Dynamic Island notifications** have a new layout with the app's artwork.
- **Smoother Genie** minimize and restore.

### Fixed
- **Settings is no longer a topmost window**, so other windows can sit above it like any normal app.
- **The Windows taskbar stays hidden across an auto-update** instead of flashing back while the dock restarts.

### Developer
- `mac-dock\scratch\click.trigger` accepts `@settings:<page>` (for example `@settings:menubar`) to open Settings on a page.
- `MacDock.exe --tour-shot <scale> <workAreaHeightPx> <page> <out.png>` renders the welcome tour offscreen.

## v2.2
### Fixed
- **Windows no longer cover the top status bar.** A window dragged or moved up under the bar (CPU/RAM, Bluetooth, volume, Wi-Fi, battery) used to draw its title bar and min/max/close buttons over the bar text. The dock now holds windows below the bar while you drag them, and slides any that end up there back down. Maximized and fullscreen windows are left alone, and elevated windows can't be moved by the dock.
- **Battery popup text overlap at 125% and higher display scaling.** The popup's rows were a fixed pixel height while the text scales with Windows DPI, so "Battery Saver", the large percentage and "Charging" ran into each other. Row heights now scale with the display.
- **Folder fan no longer freezes the dock.** Images are read to memory before decoding so a slow or cloud-backed file can't hold the paint lock, and the "Open in Explorer" arrow is drawn as a vector shape instead of building a symbol font on every open.
- **No more multi-second freezes with thousands of installed fonts.** Fonts are loaded from their files instead of being looked up by name, and text with glyphs Inter lacks falls back to Segoe UI instead of triggering a system-wide font search.
- A frozen app can no longer freeze the dock: window titles are read from cache and windows are restored asynchronously.

### Changed
- Folder fans warm up at startup so the first folder click opens instantly.
- Open windows come from a background scan (new `DockScan`), and icons are cached on disk and refreshed in the background, so the dock paints without waiting on slow apps.
- Pending elevated (UAC) prompts are brought forward more reliably.
- The LocalSend popup scanning label no longer shifts the layout.
- `MacDock.exe --fan-bench <folder>` writes folder fan frame timings for diagnosing slow opens.
## v2.1
### Added
- **Send with LocalSend from Explorer.** Right-click any file or a multi-selection and choose "Send with LocalSend" (also added to the Send to menu). A new popup lists nearby devices, shows Scanning while it looks, and sends the files to the one you pick. Downloads fan items have the same entry in their right-click menu.
- **New LocalSend popup** with a device list, progress and clean text alignment.
- **LocalSend port fallback.** If port 53317 is already taken by the LocalSend app or a stale instance, MacDock moves to the next free port and peers still find it.
- **Icon master switch and custom icon packs.** Settings > Icons has a "Use original app icons" switch that turns off MacDock's styled icons and any custom pack at once. Install your own pack from a folder or .zip of PNG, ICO, ICNS or JPG files named after each app (for example `Chrome.png`), open the pack folder, or remove it again.
- **Split view in the dock.** Windows tiled with Windows 11 snap layouts get one combined item; click it to bring the whole group forward together, click again to minimize it.
- **Welcome tour** for first-time users, reachable later from Settings.
- **Rename Control Center tiles** with the pencil chip when editing.
- **Pending UAC prompts surface automatically.** With the taskbar hidden, an elevation prompt that was waiting as a minimized button now comes to the front.

### Changed
- **Folder fan menus appear on top.** Right-click menus in a folder fan open above the fan instead of behind it. The "Open in Explorer" arrow stays at the top of the fan.
- **Tray icons: left click brings the app's own window forward**, instead of only opening the Windows flyout. Apps with no window get a click through UI Automation with the flyout kept invisible.
- **Mission Control** reopens faster through a pre-warmed window, and scrolling stays smooth.
- **Animation timing** follows the compositor refresh steadily, giving smoother hover, scroll and fade motion.
- **Control Center** opens instantly: Wi-Fi, WMI and radio state are cached and refreshed in the background.
- **Window previews** keep the close X on top after the layout changes.
- **Updater** rolls back and keeps the dock running if the restart cannot be scheduled, and shows the reason when an update fails.

### Fixed
- **Folder click hang.** Opening a folder fan could freeze the dock for seconds while big images decoded. Thumbnails now come from the shell's cache and Explorer hand-offs run off the UI thread.
- **Web app icons.** Aero Browser (Safari) web apps and Brave, Edge and Chrome web apps now keep their own icon in the dock and Launchpad, and a second click minimizes the right window. Web apps with a profile suffix also count as running.
- UWP windows that were minimized or suspended no longer fall back to the logo.
- Settings and Control Center no longer block on slow Wi-Fi, radio or WMI queries.
- Hung `netsh` calls can no longer stall the caller.
- Dock stays in sync while icons are being dragged.

## v2.0
### Added
- **Use original app icons** toggle (Settings > Icons): show each app's own icon instead of the MacDock icon pack; per-app choice and custom icons from the right-click menu.
- **Folders dropped on a dock icon are pinned** instead of being opened with the app; hold Shift or Ctrl to move or copy into a folder icon.

### Changed
- **Smoother scrolling** in Settings and Mission Control: a critically damped spring glides wheel notches together, and the page snapshot is reused instead of re-taken per notch.
- Window previews refresh when the exe changes, an entry is 10 minutes old, or a new window appears.
- Taskbar sync: owned windows (dialogs, pop-ups) are no longer shown as taskbar buttons, and UWP windows hosted by ApplicationFrameHost resolve to the real app.
- Mission Control: closing a window drops its tile and relayouts; thumbnails re-place correctly when cells move.
- Frame-time logging is off outside profiling, removing needless frame drops.

### Updating
- Apple menu > **Check for Updates...** downloads this release's zip and swaps in the new MacDock.exe automatically.
## v1.9
### Added
- **Tray icons in the status bar**, with a collapsible tray and an arrow toggle; sharper tray icons and fixed click routing.
- **Apple menu**: Auto-hide Dock and Check for Updates.
- **Battery saver** toggle.
- **CPU and RAM** status bar toggles.
- **Profile picture** support.
- New **iOS-style Settings sidebar icons**.

### Changed
- Settings: fade, tidier spacing, smooth scrolling and a consistent Inter type scale.
- Dark dock icons.
- Faster startup via an icon cache.
- Smoother dock hover magnify.
- Second click closes status bar menus.

### Fixed
- Idle Dynamic Island circle.
- Launchpad issue with dark icons.
- Web apps show their own icon in the running dock.
## v1.8
### Added
- **Screenshot and screen record** buttons, in the menu bar and as Control Center tiles. The status bar buttons and the Control Center tiles are independent toggles in Settings.
- **Launchpad sort by install date** (newest first).
- **Control Center dark mode tile.**
- **Customizable Control Center**: tiles can be edited, removed and added, reordered by drag and drop, and resized.
- **Hide Start icon** option in Settings.
- **Dock corner radius** setting.
- New **Recycle Bin icon**.

### Fixed
- Scrolling in folder fans and in Settings.
- Launchpad context menu now flips to stay on screen.
## v1.7
### Added
- **Folder fan redesign**: labels lean along the arc and thumbnails tilt like the macOS Dock; an "Open in Explorer" arrow sits at the top of the fan.
- **Click-to-pin folder fans**: clicking a folder stack opens its fan and keeps it open; click the folder or the chevron tile to fold it back.
- **Dock tile chevron**: while a fan is open its dock slot becomes a dark tile with a chevron, fading and scaling smoothly in and out.
- **Emoji in Dynamic Island** notifications (rendered with Segoe UI Emoji).
- **Uninstall from Launchpad** now finds uninstallers shipped next to apps that don't register one.

### Changed
- LocalSend uses TLS 1.2 and 1.3 and disables Expect: 100-continue for better compatibility with newer peers.
- Icons are never blank: fully transparent icons fall back to a rounded tile with the app's initial (also in Mission Control).

## v1.6
### Added
- **Show Dynamic Island** toggle in Settings (Menu Bar & Island): hide or show the Island pill live.
- **Admin apps in the dock**: elevated (run as administrator) apps now appear and show as running.
- **Dock clamp**: maximized windows no longer reach below the dock's top edge, even for apps that ignore the work area.
- **Settings fade**: the Settings window fades out when closed.

### Changed
- Smoother icon glide when apps open or close; running-only apps keep a stable order.
- Hover previews wait for the cursor to rest, so fast sweeps across the dock stay smooth.
- Preview card sits above the icon label, with a larger red close button in its corner.
- No icon magnify, preview pop-up or auto-hide reveal while dragging or resizing a window past the dock.
- The hovered icon in a folder fan now draws on top of its neighbours.
## v1.5
### Added
- **Close all windows** option in the dock icon context menu: closes every window of an app in one go.
- **Taskbar restore on exit**: quitting MacDock (or `MacDock.exe /restore`) brings the Windows taskbar back automatically, so it can no longer stay hidden after the dock exits.
- **Launchpad search pill**: the Launchpad search field is now a glass pill, with the sort button matched to it.
- **Dynamic Island text**: crisper, better-fitted text in the Island pill.
- **Auto-hide dock** option (`@auto-hide-dock on` in `dock.txt`).

### Changed
- **Sharper dock icons at high DPI**: icons are rendered at a size that follows the dock size, zoom and display scale (125%+) instead of being stretched, which removes the blurriness.
- **LocalSend panel blur**: the LocalSend panel uses the same background blur as the other panels.

### Fixed
- **Auto-hide dock**: the dock reliably slides back in/out and no longer gets stuck hidden after toggling.
- **Never quits**: closing or force-closing any app, including Claude, can no longer take MacDock down. Force quit only kills the target app's own processes, and a guard task relaunches the dock if it is ever killed.
- Every build embeds the MacDock logo icon (a build check fails if it is missing).

### Memory use (measured, v1.5 on Windows 11, 1920x1080)
About 7-43 MB working set while idle (average ~24 MB over a minute, because Windows trims it), ~92-103 MB private bytes, and a peak working set of ~140 MB since launch (start-up and opening Launchpad). Your numbers will vary with the number of pinned apps and icon packs.
## v1.4
### Added
- **Reworked Genie minimize**: slice-based effect with a bottom-first pull, an accelerating curve and even frame pacing, so windows are sucked into (and restored from) the dock icon more smoothly.
- **LocalSend from Explorer**: a "Send to > MacDock LocalSend" shortcut and `MacDock.exe --send <file>` queue files for the LocalSend panel; optional autosave to accept incoming files without a prompt.
- **Keyboard access**: `Ctrl+Alt+Shift+D` puts the keyboard on the dock (arrows, Home/End, Enter to open, Menu key for the context menu, Esc to leave).
- **Multi-monitor and DPI**: choose the dock monitor (`monitor=` in `docksize.txt`); layout and fonts follow the monitor's DPI (per-monitor DPI manifest).
- **Windows theme and Reduce Motion**: follows the Windows colour mode and "Animation effects" switch; with animations off the bounce and open/close effects are instant.
- **Start-menu style Launchpad/All Apps motion**: short rise-and-fade open/close, prewarmed hidden copy, background-blurred backdrop.
- **Uninstall from Launchpad**: uses the program's own uninstaller (UAC when needed) and hides leftovers of programs that no longer exist.
- Window preview close button and an updated app logo used for every MacDock window.

### Changed
- Launched apps are brought to the front once their window appears; a single short bounce acknowledges a launch.
- Dragging a dock icon starts immediately (no long press).
- Settings window stays above the dock and maximizes into the area above it.
- Popup menus capture a margin around them so the glass blur is correct at the edges.
- MacDock relaunches itself through Explorer when started from a terminal or another app, so it is never tied to that process.
- Notifications and window-preview improvements, Win32 interop cleanups.

### Fixed
- Window previews and focus helpers when a window is minimized or topmost.
- Stale or missing icons in Launchpad.

## v1.3### Added
- **Drag and drop**: drop files onto dock apps to open them with that app.
- **Launchpad sort icon** for ordering apps.
- Executable metadata (version info) and an application manifest.

### Changed
- **Antivirus hardening** to reduce false positives: the optional guard task is now opt-in; restarts no longer go through `cmd`/`ping`; the installer no longer uses PowerShell with `ExecutionPolicy Bypass`; installer output is transparent about what it does.
- Faster folder hover.
- Win32 interop cleanups and window preview improvements.

### Fixed
- Build error from missing keyboard-hook declarations in `Win32.cs`.
## v1.2
### Added
- **LocalSend**: AirDrop-style file sharing with nearby devices (LocalSend v2 protocol), with a built-in loopback self-test (`MacDock.exe --ls-selftest`).
- **Downloads and folder fan**: folders on the dock open as a Fan, Grid or List. Includes curve and grow options, hover grow, a right-click menu, and drag-to-Recycle-Bin.
- **Folder colors** and **rename** for dock folders (rename also works in Launchpad).
- **Media tile** in Control Center showing artwork and the current title.
- **New Control Center tiles**: Night light, Project, Battery saver and Airplane mode.
- **Dock size and magnification** sliders in Settings > Dock.
- **Fullscreen handling**: the dock, top bar and Dynamic Island step aside while a fullscreen app owns the display.
- **Settings open animation** and hover glyphs on the traffic-light buttons.

### Changed
- Menus now open above the title.
- Window preview and Win32 helper cleanups.

### Fixed
- Frosted-glass background on popup menus.
- Dock, bar and island visibility after sleep, unlock and display changes.

## v1.1
- Window previews on dock icon hover (DWM thumbnails, click to focus) and a jitter fix.
- Dynamic Island clipboard history.
- Pinned apps match running windows by shortcut target, AppUserModelID and Store package.
- `Install.bat` / `Uninstall.bat` and an install guide in the README.

## v1.0
- Initial release: dock with magnification and genie minimize, top menu bar, Dynamic Island, Control Center, Mission Control, Launchpad, Spotlight, Settings app, icon packs and notification capture.

