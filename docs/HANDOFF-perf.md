# Handoff: MacDock responsiveness work (branch `perf/cc-open`)

Last updated 2026-12-12 (sliders, panel widths, island light theme added). Spec: "MacDock responsiveness: spec and plan" (Claude Doc,
https://claude.ai/artifact/Nk2wxrpqSRnCZkad3SDLuT). This note covers what was done on this branch, how it was
measured, and what is left.

## Where things stand

- Branch `perf/cc-open`, 17 commits ahead of `main` (`a3169b2`), pushed to the fork (PR #13). Remotes: `origin` and `fork`
  are both rachitgoyal1991/MacDock; `upstream` is gadgetcue/MacDock (never push there). Open the PR into `main`
  on rachitgoyal1991/MacDock.
- Working tree clean. Build passes, 39 tests pass, deployed and running on the dev PC.

| Commit | What |
|---|---|
| `60df40b` | Faster Control Center open, much less background CPU |
| `6830e40` | Less idle UI-thread work: skip unchanged dock rebuilds (C1), cheaper idle ticks |
| `cbbc554` | Top bar: cheaper tick (C6); exact PERF timing (microseconds) |
| `6c1cf19` | Smoother dock and island: fullscreen check and island volume off the UI thread, cached dock pill, widget tile copies, nearest-size icons in motion, island paint fixes |
| `f2171e0` | Applications panel (search button / Win+Space): opens in ~0.3 s, no freeze, no colour flash |
| `3ad3398` | Click the wallpaper beside the dock to reveal the desktop (first version, used a window over the strip) |
| `c60cdc8` | Same feature without a window: a 16 ms poll of the left button (right-click menu now works) |
| `71a5eb0` | Control Center sliders: only the dragged slider is redrawn while dragging (5-10 fps -> ~25-30 ms a move) |
| `4f9d3ba` | Island volume slider: repaints only the toggles band while dragging (75-105 ms -> 10-19 ms) |
| `d8f8445`, `4c458fd` | Settings Size / Magnification sliders: cheaper repaint per move (see below) |
| `e71652a` | Menu bar panels (Wi-Fi, Battery, ...) use the scaled width, so labels are no longer cut off |
| `7691936`, `37514b1` | Dynamic Island: light panel in Windows' light theme (see below) |

Each commit message lists its changes in detail.

## Results (PERF line, per 10 minutes, UI thread)

Measured on the dev PC (125% scaling, ~20 dock items). Windows include normal use, so treat them as rough.

| Measure | Start of this work | Now |
|---|---|---|
| Dock 2 s refresh (`dock.refresh`) | 3.5-6.0 s | ~0.6 s (85% of refreshes skipped) |
| Fullscreen check (dock + island) | 12.3 s, single calls up to 3.3 s | ~0.2 s (on a worker) |
| Full dock repaint | ~39 ms a frame | ~21 ms a frame |
| Top bar tick | 3.7 s | 2.7 s |
| Island volume read | 2.0 s | 0.07 s (on a worker) |

Note: before `cbbc554`, Perf rounded each run down to whole milliseconds, so older PERF lines under-report
frequent short jobs (dock.step, island.tick, bar.tick) several times over. Compare only lines from builds after
that commit.

## Applications panel (search button) and dock sides

Applications panel (`MissionControl.cs`, `LaunchpadPanel.cs`):
- The hidden spare Mission Control instance no longer expires after 5 minutes (the age limit caused a cold build,
  ~1 s, on the first click after idle). It is only dropped when the screen size or style changes.
- The backdrop is grabbed on a worker (`BeginShot`): only the panel region, with the panel excluded from capture
  (`SetWindowDisplayAffinity` 0x11, reset to 0 after). A full-screen `CopyFromScreen` froze the UI for 450-590 ms.
- Until the blurred backdrop is ready the panel shows a flat grey sampled from the real screen (`SampleGlass`), so the
  colour matches the finished panel. The grid area used a fixed dark fill before; that was the dark flash.
- Measured with real clicks: first frame 280-420 ms (was over 1 s). The first open after a restart is slower (~540 ms).
- Known costs left: the Toggle path on the UI thread (~250 ms: `WinUtil.Focus`, show, `RaiseChrome`), and building the
  hidden spare after a close can block the UI for 0.3-3.5 s. `PresentFrame0` logs a `SEARCH first frame ...` line on every
  open (diagnostic; can be trimmed).

Dock sides (`DockSides.cs`): clicking bare wallpaper in the dock's reserved strip toggles Win+D (reveal / restore).
- No window may lie over the strip: one swallowed right and middle clicks, so the desktop menu would not open with
  windows showing (HTTRANSPARENT does not reach another process; replaying the click did not work either).
- A timer (16 ms) reads the left button; a click counts when it starts and ends on the desktop (`SysListView32`,
  `SHELLDLL_DefView`, `WorkerW`, `Progman`) inside the strip. Off with setting `click-wallpaper-reveals` = false.
- Not measured: the timer's idle CPU cost. It only calls `GetAsyncKeyState` per tick; check the PERF line if worried.
- The strip exists only while the dock reserves space (dock shown, not auto-hide).

## Sliders, panels and the island theme

Slider drags (measured with real mouse drags, `SLIDERDBG` timing logs added and removed again):
- Control Center (`Panels.cs`): `FastSlider` restores the row from a base picture and redraws only that slider, then
  presents. The base is built once per drag with the row skipped.
- Island volume slider (`Island.cs` Step): a drag frame on a panel at rest repaints only the toggles band
  (`PaintEffects(FxToggles)`). A full island paint is 75-105 ms; an occasional full repaint still happens (~1 frame in 4).
- Settings Size / Magnification (`MacDock.cs` `SetDockSize`): per move, the handler was 100-280 ms. Now: icons of a size
  not made yet are drawn from the nearest made size with the fastest GDI+ path (`sizeSliding`), the settings-file write,
  the `RefreshIcons` and the `ReserveBottom` (three Explorer calls) wait for a 400 ms pause, and a move that changes nothing
  returns early. Dock repaint per move is now ~40-70 ms (15-25 fps); not 60. Where the rest goes: the pill 8-27 ms and
  each icon 2-7 ms (a scaled DrawImage onto the layered surface); not explained.
- Not measured: the island's brightness/volume cards (`IslandControls.cs`), the brightness popup and the sheet sliders.

Menu bar panels (`Panels.cs`): every panel except the Control Center used a fixed 330 px width while its text scales, so
at 125% labels were cut. All panels now use `Sx(Width)`. Only Wi-Fi and Battery were looked at on screen.

Island light theme (`IslandTheme.cs`, `Island.cs` Step, `Anim.cs` `OverBlack`):
- The opened panel is light in Windows' light theme; the small pill stays black. `IslandTheme.Lt` is 0 or 1, set each Step
  from `targetH`/`curH` (> IdleH + 60 means a panel). Setting `island-light` = false keeps it black.
- Colours go through `IslandTheme.Ink`, `InkA(alpha)`, `InkBrush` and `Panel`. About 250 hard-coded `Color.White` /
  `Brushes.White` / `Color.FromArgb(n,255,255,255)` in `Island*.cs` and `DeskStyle.cs` were replaced by them; panel fills
  that were `Color.Black` / `Brushes.Black` use `IslandTheme.Panel`.
- `Surface.OverBlack` (page slides and content blits) now composites over the panel colour, not black.
- Left black on purpose: icon/sheet caches cleared to black (`IslandBatteryIcon`, `IslandIconSheet`), `PaintBars`, timer layer.
- Not checked on screen: calendar, media/lyrics, edit and widget sheets, toasts, notification list. The battery ring glyph
  at the top right looks faint (probably a cached white glyph). White icons on coloured buttons now draw dark in light mode.
- Cached pictures keep the colours of the theme they were made in; `Lt` flips only when a panel starts opening or has
  closed, so nothing cached should be drawn in the wrong theme, but a theme change while open repaints only on the next Step.

## What is left (in order of what users feel)

1. **Multi-second stalls.** 4-6 per 10 minutes ("stalls N (M ms)" in the PERF line), not traced yet. Start
   from the `UI SLOW ... mark=...` lines in dock.log around each stall; `Program.Mark` names the job running.
2. **Dock final present** (`dock.redraw:present`): ~4-9 ms per full repaint. The whole dock surface is sent with
   UpdateLayeredWindow; sending only the rows that changed (as `RedrawTiles` already does) would cut it.
3. **Island paint** (`island.paint`): ~4-9 s per 10 min, single paints up to ~1.4 s. A read-only analysis
   (35 proposals) found three safe fixes, all applied; the long single paints are not explained yet.
4. **Spec items not started:** C5 (island idle timer) and Phase 2 (remaining blocking calls off the UI thread).
5. Optional cleanup: the diagnostic counters (`island.why:*`, `dock.step-idle`, `dock.icon-*`, the per-part
   timers) can be removed once the work is done; they cost little.

## How to build, deploy and measure

- Build and test: `mac-dock\build.ps1 -Tests`, then run `out\tests\MacDock.Tests.exe` (39 tests).
- Deploy to the running install: `mac-dock\bi.ps1` (CLAUDE.md: always deploy this way).
- Real-click testing from the shell (scratch tools, not in the repo): a small C# exe that sets the cursor and calls
  `mouse_event`, one that prints the window under a point (`WindowFromPoint`), and the `shot.exe` screenshot. A
  capture-excluded window (the panel's first 330 ms) is invisible to screenshots. The shell menu can take over 1.6 s to appear.
- PERF line: in `%LOCALAPPDATA%\MacDock\dock.log`, first 10 minutes after start, then hourly. It lists:
  - threads by CPU
  - counts (`Perf.Count`)
  - UI jobs (`Perf.Run` / `Perf.Tick` / `Perf.Lap`): `n` runs, runs over 50 ms, total, max
  - background CPU (`Perf.Bg`)
- Each restart resets the 10-minute window: wait for a line before redeploying, or the numbers mix builds.
- To time a new section: `long t = Perf.Now(); ...; t = Perf.Lap("area:part", t);` (shows in the jobs list).

## Things that bit us

- Running scripts from Claude Code: the PowerShell tool failed on this PC ("cannot execute the specified
  program"); calling `powershell.exe -NoProfile -ExecutionPolicy Bypass -File ...` from Bash worked.
- Source files are CRLF with a UTF-8 BOM; keep both when editing with scripts.
- GDI+ is serialized process-wide: drawing on worker threads can still slow the UI thread.
- Window and audio calls (`SHQueryUserNotificationState`, Core Audio, battery status) can block for seconds:
  keep them off the UI thread and read their last result.
- Anything cached by size misses on every magnify frame (the pill width and icon sizes change each frame).
- CLAUDE.md rules still apply: fonts only via `Typography`, no PowerShell from the dock, test hooks only in
  SelfTest builds, MacDock must never quit when other apps close.
