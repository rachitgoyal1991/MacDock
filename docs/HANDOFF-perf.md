# Handoff: MacDock responsiveness work (branch `perf/cc-open`)

Last updated 2026-12-11. Spec: "MacDock responsiveness: spec and plan" (Claude Doc,
https://claude.ai/artifact/Nk2wxrpqSRnCZkad3SDLuT). This note covers what was done on this branch, how it was
measured, and what is left.

## Where things stand

- Branch `perf/cc-open`, 5 commits ahead of `main` (`a3169b2`), pushed to the fork. Remotes: `origin` and `fork`
  are both rachitgoyal1991/MacDock; `upstream` is gadgetcue/MacDock (never push there). Open the PR into `main`
  on rachitgoyal1991/MacDock.
- Working tree clean. Build passes, 39 tests pass, deployed and running on the dev PC.

| Commit | What |
|---|---|
| `60df40b` | Faster Control Center open, much less background CPU |
| `6830e40` | Less idle UI-thread work: skip unchanged dock rebuilds (C1), cheaper idle ticks |
| `cbbc554` | Top bar: cheaper tick (C6); exact PERF timing (microseconds) |
| `6c1cf19` | Smoother dock and island: fullscreen check and island volume off the UI thread, cached dock pill, widget tile copies, nearest-size icons in motion, island paint fixes |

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
