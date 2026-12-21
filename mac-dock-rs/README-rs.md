# MacDock (Rust port)
Single build output: `MacDock-rs.exe` (build with `powershell -File build.ps1`; the exe is moved out of `target\`, never copied).
Shares `dock.txt`, `docksize.txt`, `itemnames.txt`, `iconmap.txt`, `iconchoice.txt`, `foldercolors.txt`, and the `icons` pack with the C# dock in `..\mac-dock`.
Test without touching the installed dock: `MacDock-rs.exe --test --lift 170` (no taskbar hiding, dock raised 170 px). `scratch\click.trigger` hook: item name, `@settings`, `@launchpad`, `@mission`, `@spotlight`, `@cc`, `@island`, `@quit`.
Deploy (only after explicit approval): stop the live C# dock, copy `MacDock-rs.exe` to `%LOCALAPPDATA%\MacDock\MacDock.exe`, verify `MacDockLogon` starts cleanly, and keep only one live install.
Ported subsystems (94 `.rs` files): GPU compositor glass & icon layer (`compglass.rs`), dock/topbar/control center/settings, Dynamic Island & widget stack/cards, Mission Control, Launchpad, Spotlight, LocalSend, folder Fan/Grid/List, icon fetching/theming/PWA split, screenshot/recording capture, media & lyrics, privacy indicators, welcome tour.
Still missing / partial vs C#: `Ctrl+Alt+D` focus-dock hotkey, `@stats-temp` readout in `topbar.rs`, parked hidden Mission Control/Search window, rounded bottom-corner shadow & frosted blur fallback on Island when GPU glass is unavailable.
Debug: `MACDOCK_PROFILE=1` logs startup stages to `dock-rs.log`. `cargo test` runs Rust unit tests.
