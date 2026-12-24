//! Island extras ported from C# IslandExtras.cs / Island.cs: toasts (volume, brightness, Caps/Num Lock, Focus, water,
//! stand-up), Pomodoro / water / stand-up reminders, the three-tab panel (Notifications, Clipboard, Focus), privacy
//! dots (microphone / camera in use) and the Pomodoro ring on the idle pill.
use crate::gfx::*;
use crate::icons::pack_for;
use crate::island::{Island, Mode};
use crate::*;
use std::collections::HashSet;
use std::time::{Duration, Instant};
use windows::Win32::UI::Input::KeyboardAndMouse::GetKeyState;

pub const T_EXTRA: usize = 27;

#[derive(Clone, PartialEq)]
pub enum Act {
    Tab(u8),
    PomoStart,
    PomoPause,
    PomoSkip,
    PomoStop,
    AddGlass,
    Copy(usize),
    Dismiss(i64),
    Open(String),
    ClearAll,
    MediaPlay,
    MediaNext,
    EditWidgets,
    OpenFiles,
    OpenApps,
    TimerMin(u32),
}

#[derive(Clone, Default)]
pub struct Toast {
    pub text: String,
    pub sub: String,
    pub color: u32,
    pub kind: u8, // 1 volume, 2 key cap, 3 water, 4 stand, 5 timer, 6 brightness
    pub bar: f32, // 0..1, or -1 for none
    pub glyph: String,
    pub click: Option<Act>,
}

pub struct Extras {
    pub toast: Toast,
    pub tab: u8,
    pub hits: Vec<(f32, f32, f32, f32, Act)>,
    pub pomo: u8, // 0 off, 1 focus, 2 break
    pub paused: bool,
    pub pomo_end: Instant,
    pub pomo_left: f32,
    pub pomo_total: f32,
    pub next_water: Option<Instant>,
    pub next_stand: Option<Instant>,
    pub last_slow: Instant,
    pub caps_init: bool,
    pub last_caps: bool,
    pub last_num: bool,
    pub vol_init: bool,
    pub last_vol: f32,
    pub last_muted: bool,
    pub bright_init: bool,
    pub last_bright: i32,
    pub mic_on: bool,
    pub cam_on: bool,
    pub last_priv: Instant,
    pub dismissed: HashSet<i64>,
    pub swipe: Option<(i64, f32, f32)>, // note id, start x, current dx
    pub hover_act: Option<Act>,
    pub was_down: bool,
    pub left_since: Option<Instant>,
    pub vol_rect: Option<(f32, f32, f32, f32)>,
}

impl Extras {
    pub fn new() -> Extras {
        Extras { toast: Toast::default(), tab: 0, hits: vec![], pomo: 0, paused: false, pomo_end: Instant::now(), pomo_left: 0.0, pomo_total: 0.0, next_water: None, next_stand: None, last_slow: Instant::now(), caps_init: false, last_caps: false, last_num: false, vol_init: false, last_vol: 0.0, last_muted: false, bright_init: false, last_bright: -1, mic_on: false, cam_on: false, last_priv: Instant::now() - Duration::from_secs(10), dismissed: crate::notify::load_dismissed(), swipe: None, hover_act: None, was_down: false, left_since: None, vol_rect: None }
    }
}

fn opt_i(key: &str, def: i32, min: i32, max: i32) -> i32 {
    app().cfg.get_opt(key).and_then(|v| v.trim().parse::<i32>().ok()).unwrap_or(def).clamp(min, max)
}
fn opt_b(key: &str, def: bool) -> bool {
    app().cfg.get_opt(key).map(|v| !(v.ends_with("off") || v.ends_with("false") || v.ends_with("no"))).unwrap_or(def)
}
fn focus_min() -> i32 {
    opt_i("island-pomo-focus", 25, 1, 180)
}
fn break_min() -> i32 {
    opt_i("island-pomo-break", 5, 1, 60)
}
fn water_goal() -> i32 {
    opt_i("island-water-goal", 8, 1, 30)
}
fn water_every() -> i32 {
    opt_i("island-water-every", 60, 5, 240)
}
fn stand_every() -> i32 {
    opt_i("island-stand-every", 45, 5, 240)
}
fn water_count() -> i32 {
    let today = today_key();
    app().cfg.get_opt("island-water-count").and_then(|v| v.trim().split_once(':').map(|(d, n)| (d.to_string(), n.to_string()))).filter(|(d, _)| *d == today).and_then(|(_, n)| n.parse().ok()).unwrap_or(0)
}
fn set_water_count(n: i32) {
    app().cfg.set_option("island-water-count", &format!("{}:{}", today_key(), n.max(0)));
}
fn today_key() -> String {
    use windows::Win32::System::SystemInformation::GetLocalTime;
    let t = unsafe { GetLocalTime() };
    format!("{:04}{:02}{:02}", t.wYear, t.wMonth, t.wDay)
}
fn clock(secs: f32) -> String {
    let s = secs.ceil().max(0.0) as i32;
    format!("{}:{:02}", s / 60, s % 60)
}

const RED: u32 = 0xFFFF453A;
const GREEN: u32 = 0xFF34C759;
const BLUE: u32 = 0xFF0A84FF;
const ORANGE: u32 = 0xFFFF9F0A;
const YELLOW: u32 = 0xFFFFD60A;
const WHITE: u32 = 0xFFFFFFFF;

impl Island {
    pub fn show_toast(&mut self, text: &str, sub: &str, color: u32, kind: u8, bar: f32, seconds: f32, glyph: &str, click: Option<Act>) {
        if !app().cfg.s.island_on || self.mode == Mode::Center || matches!(self.mode, Mode::Notif(_)) {
            return;
        }
        self.x.toast = Toast { text: text.into(), sub: sub.into(), color, kind, bar, glyph: glyph.into(), click };
        self.mode = Mode::Toast;
        self.until = Instant::now() + Duration::from_millis((seconds * 1000.0) as u64);
        self.need = true;
        self.kick_pub();
    }

    // ---------- Pomodoro ----------
    fn pomo_begin(&mut self, st: u8) {
        self.x.pomo = st;
        self.x.paused = false;
        self.x.pomo_total = (if st == 1 { focus_min() } else { break_min() }) as f32 * 60.0;
        self.x.pomo_end = Instant::now() + Duration::from_secs_f32(self.x.pomo_total);
        if st == 1 {
            self.x.next_stand = Some(self.x.pomo_end);
        }
    }
    fn pomo_remain(&self) -> f32 {
        if self.x.paused { self.x.pomo_left } else { self.x.pomo_end.saturating_duration_since(Instant::now()).as_secs_f32() }
    }
    fn pomo_start(&mut self) {
        self.pomo_begin(1);
        self.show_toast("Focus", &format!("{} min", focus_min()), RED, 5, -1.0, 2.5, "", None);
    }
    fn add_glass(&mut self) {
        let n = water_count() + 1;
        let goal = water_goal();
        set_water_count(n);
        self.x.next_water = Some(Instant::now() + Duration::from_secs(water_every() as u64 * 60));
        self.show_toast(if n >= goal { "Goal reached" } else { "Glass logged" }, &format!("{} / {}", n, goal), BLUE, 3, (n as f32 / goal as f32).min(1.0), 2.2, "", None);
    }

    /// Run an action (button / row / toast click).
    pub fn run_act(&mut self, act: Act) {
        let a = app();
        match act {
            Act::Tab(t) => self.x.tab = t,
            Act::PomoStart => self.pomo_start(),
            Act::PomoPause => {
                if self.x.pomo != 0 {
                    if self.x.paused {
                        self.x.pomo_end = Instant::now() + Duration::from_secs_f32(self.x.pomo_left);
                        self.x.paused = false;
                    } else {
                        self.x.pomo_left = self.pomo_remain();
                        self.x.paused = true;
                    }
                }
            }
            Act::PomoSkip => {
                if self.x.pomo == 1 {
                    self.pomo_begin(2);
                    self.show_toast("Break", &format!("{} min", break_min()), GREEN, 5, -1.0, 2.5, "", None);
                } else {
                    self.x.pomo = 0;
                }
            }
            Act::PomoStop => {
                self.x.pomo = 0;
                self.x.paused = false;
            }
            Act::AddGlass => self.add_glass(),
            Act::Copy(i) => {
                if let Some(t) = self.clips.get(i).cloned() {
                    crate::island::set_clipboard_text(&t);
                    self.mode = Mode::Idle;
                }
            }
            Act::Dismiss(id) => {
                self.x.dismissed.insert(id);
                crate::notify::save_dismissed(&self.x.dismissed);
            }
            Act::ClearAll => {
                for n in a.notes.recent() {
                    self.x.dismissed.insert(n.id);
                }
                crate::notify::save_dismissed(&self.x.dismissed);
            }
            Act::Open(id) => {
                // bring the app that sent the notification forward when it is running
                let low = id.split('!').next().unwrap_or("").split('_').next().unwrap_or("").to_lowercase();
                let link = a.notes.recent().into_iter().find(|n| n.app_id == id && !n.launch.is_empty()).map(|n| n.launch);
                if let Some(l) = link {
                    crate::sys::shell_open(&l);
                } else if let Some(w) = a.wins.iter().find(|w| !low.is_empty() && w.exe.contains(&low)) {
                    crate::dock::activate_hwnd(w.hwnd);
                } else {
                    crate::sys::shell_open(&format!("shell:AppsFolder\\{}", id));
                }
                self.mode = Mode::Idle;
            }
            Act::MediaPlay => crate::media::play_pause(),
            Act::MediaNext => crate::media::next(),
            Act::EditWidgets => self.x.tab = if self.x.tab == 2 { 0 } else { 2 },
            Act::OpenFiles => {
                if let Ok(p) = std::env::var("USERPROFILE") {
                    crate::sys::shell_open(&format!("{}\\Downloads", p));
                }
            }
            Act::OpenApps => app().lp.toggle(),
            Act::TimerMin(m) => {
                self.x.pomo = 1;
                self.x.paused = false;
                self.x.pomo_total = (m * 60) as f32;
                self.x.pomo_left = self.x.pomo_total;
                self.x.pomo_end = Instant::now() + Duration::from_secs((m * 60) as u64);
            }
        }
        self.need = true;
        self.kick_pub();
    }

    // ---------- periodic checks (100 ms timer) ----------
    pub fn extras_tick(&mut self) {
        let a = app();
        if !a.cfg.s.island_on {
            return;
        }
        if self.mode == Mode::Center {
            self.panel_poll();
        }
        let now = Instant::now();
        // lock keys (UI thread: GetKeyState reflects the toggle state)
        let (caps, num) = unsafe { (GetKeyState(0x14) & 1 != 0, GetKeyState(0x90) & 1 != 0) };
        if !self.x.caps_init {
            self.x.caps_init = true;
            self.x.last_caps = caps;
            self.x.last_num = num;
        } else if opt_b("island-locks", true) {
            if caps != self.x.last_caps {
                self.show_toast("Caps Lock", if caps { "On" } else { "Off" }, if caps { YELLOW } else { WHITE }, 2, -1.0, 1.8, "A", None);
            } else if num != self.x.last_num {
                self.show_toast("Num Lock", if num { "On" } else { "Off" }, if num { YELLOW } else { WHITE }, 2, -1.0, 1.8, "1", None);
            }
        }
        self.x.last_caps = caps;
        self.x.last_num = num;
        // volume HUD
        if let Some((vol, muted)) = crate::status::get_volume() {
            if !self.x.vol_init {
                self.x.vol_init = true;
                self.x.last_vol = vol;
                self.x.last_muted = muted;
            } else if (vol - self.x.last_vol).abs() > 0.004 || muted != self.x.last_muted {
                self.x.last_vol = vol;
                self.x.last_muted = muted;
                if opt_b("island-volume", true) {
                    self.show_toast(if muted { "Muted" } else { "Volume" }, &if muted { String::new() } else { format!("{}%", (vol * 100.0).round()) }, WHITE, 1, if muted { 0.0 } else { vol }, 1.6, "", None);
                }
            }
        }
        // brightness HUD (internal panel IOCTL; cheap)
        if let Some(b) = crate::status::brightness_ioctl() {
            if !self.x.bright_init {
                self.x.bright_init = true;
                self.x.last_bright = b;
            } else if (b - self.x.last_bright).abs() >= 2 {
                self.x.last_bright = b;
                if opt_b("island-brightness", true) {
                    self.show_toast("Brightness", &format!("{}%", b), WHITE, 6, b as f32 / 100.0, 1.6, "", None);
                }
            }
        }
        // privacy dots (consent store + live audio sessions + camera monitor, scanned off-thread by privacy.rs)
        if now.duration_since(self.x.last_priv).as_secs() >= 2 {
            self.x.last_priv = now;
            let (m, c) = crate::privacy::mic_cam();
            if (m, c) != (self.x.mic_on, self.x.cam_on) && opt_b("island-privacy", true) {
                self.x.mic_on = m;
                self.x.cam_on = c;
                self.need = true;
                self.kick_pub();
            }
        }
        // time-based: once a second
        if now.duration_since(self.x.last_slow).as_millis() < 1000 {
            return;
        }
        self.x.last_slow = now;
        if self.mode == Mode::Center && self.x.tab == 0 && self.stack.tick_cards() {
            self.need = true;
            self.kick_pub();
        }
        if self.x.pomo != 0 && !self.x.paused && now >= self.x.pomo_end {
            unsafe {
                let _ = windows::Win32::System::Diagnostics::Debug::MessageBeep(windows::Win32::UI::WindowsAndMessaging::MB_ICONASTERISK);
            }
            if self.x.pomo == 1 {
                self.pomo_begin(2);
                self.show_toast("Focus done", &format!("Break {} min", break_min()), GREEN, 5, -1.0, 4.0, "", None);
            } else {
                self.x.pomo = 0;
                self.show_toast("Break over", "Ready to focus?", RED, 5, -1.0, 4.0, "", Some(Act::PomoStart));
            }
        }
        if self.x.pomo != 0 {
            self.need = true;
            self.kick_pub();
        }
        if self.x.next_water.is_none() {
            self.x.next_water = Some(now + Duration::from_secs(water_every() as u64 * 60));
        }
        if self.x.next_stand.is_none() {
            self.x.next_stand = Some(now + Duration::from_secs(stand_every() as u64 * 60));
        }
        if opt_b("island-water", true) && now >= self.x.next_water.unwrap() {
            self.x.next_water = Some(now + Duration::from_secs(water_every() as u64 * 60));
            let (n, goal) = (water_count(), water_goal());
            if n < goal && self.mode != Mode::Center {
                self.show_toast("Time for water", &format!("{} / {}", n, goal), BLUE, 3, -1.0, 6.0, "", Some(Act::AddGlass));
            }
        }
        if opt_b("island-stand", true) && now >= self.x.next_stand.unwrap() && self.x.pomo != 1 {
            self.x.next_stand = Some(now + Duration::from_secs(stand_every() as u64 * 60));
            self.show_toast("Stand up", "Stretch for a minute", ORANGE, 4, -1.0, 6.0, "", None);
        }
    }

    // ---------- sizes ----------
    fn max_panel(&self) -> f32 {
        (self.scr.bottom - self.scr.top) as f32 - 12.0 * self.s
    }

    pub fn panel_size(&mut self) -> (f32, f32) {
        let s = self.s;
        let a = app();
        let media = a.media.get();
        let st = a.stat.get();
        let chg_h = if st.battery >= 0 && (st.charging || st.ac) && self.x.tab == 0 { 52.0 } else { 0.0 };
        let mut h = 178.0 + if media.active { 50.0 } else { 0.0 } + chg_h;
        if self.stack.editing() {
            return (388.0 * s, self.stack.edit_height(s).min(self.max_panel()));
        }
        if self.x.tab == 0 {
            let n = a.notes.recent().into_iter().filter(|n| !self.x.dismissed.contains(&n.id)).count().min(5);
            // room for timer card + notifications
            let extra = if n == 0 { 82.0 } else { 82.0 + n as f32 * 48.0 + 34.0 };
            self.stack.fit(self.max_panel() - (h + extra + 8.0) * s, s);
            h += self.stack.height(s) / s;
        }
        match self.x.tab {
            0 => {
                let n = a.notes.recent().into_iter().filter(|n| !self.x.dismissed.contains(&n.id)).count().min(5);
                h += 82.0 + if n == 0 { 0.0 } else { n as f32 * 48.0 + 34.0 };
            }
            1 => h += (self.clips.len().min(5).max(1)) as f32 * 40.0 + 10.0,
            _ => h += 3.0 * 44.0 + 10.0,
        }
        (388.0 * s, (h + 10.0) * s)
    }

    // ---------- drawing ----------
    pub fn draw_toast(&mut self, g: &mut Gfx, x: f32, y: f32, w: f32, h: f32) {
        let s = self.s;
        let t = self.x.toast.clone();
        let al = ((w - 200.0 * s) / (100.0 * s)).clamp(0.0, 1.0);
        let white = with_alpha(WHITE, al);
        let gray = with_alpha(argb(255, 160, 160, 168), al);
        let c = with_alpha(t.color, al);
        let mut ix = x + 18.0 * s;
        let cy = y + h / 2.0;
        match t.kind {
            1 => {
                g.fill_poly(&[(ix, cy - 3.0 * s), (ix + 5.0 * s, cy - 3.0 * s), (ix + 10.0 * s, cy - 8.0 * s), (ix + 10.0 * s, cy + 8.0 * s), (ix + 5.0 * s, cy + 3.0 * s), (ix, cy + 3.0 * s)], c);
                if t.bar > 0.01 {
                    g.arc(ix + 12.0 * s, cy, 4.0 * s, -60.0, 120.0, 1.6 * s, c);
                }
                if t.bar > 0.5 {
                    g.arc(ix + 12.0 * s, cy, 8.0 * s, -60.0, 120.0, 1.6 * s, c);
                }
            }
            2 => {
                g.stroke_round(ix, cy - 9.0 * s, 20.0 * s, 18.0 * s, 5.0 * s, 1.6 * s, c);
                g.text(&t.glyph, ix, cy - 9.0 * s, 20.0 * s, 19.0 * s, 10.0 * s, true, 1, true, false, c);
            }
            3 => {
                g.fill_poly(&[(ix + 8.0 * s, cy - 10.0 * s), (ix + 15.0 * s, cy + 1.0 * s), (ix + 1.0 * s, cy + 1.0 * s)], c);
                g.fill_circle(ix + 8.0 * s, cy + 3.0 * s, 7.0 * s, c);
            }
            4 => {
                g.fill_circle(ix + 9.5 * s, cy - 6.5 * s, 3.5 * s, c);
                for (a, b, d, e) in [(9.5, -3.0, 9.5, 4.0), (9.5, 4.0, 4.0, 10.0), (9.5, 4.0, 15.0, 10.0), (2.0, -7.0, 9.5, -1.0), (17.0, -7.0, 9.5, -1.0)] {
                    g.line(ix + a * s, cy + b * s, ix + d * s, cy + e * s, 1.6 * s, c);
                }
            }
            6 => {
                g.fill_circle(ix + 10.0 * s, cy, 5.0 * s, c);
                for i in 0..8 {
                    let an = i as f32 * std::f32::consts::PI / 4.0;
                    g.line(ix + 10.0 * s + an.cos() * 7.0 * s, cy + an.sin() * 7.0 * s, ix + 10.0 * s + an.cos() * 10.0 * s, cy + an.sin() * 10.0 * s, 1.6 * s, c);
                }
            }
            _ => {
                g.stroke_circle(ix + 9.0 * s, cy, 9.0 * s, 1.6 * s, c);
                g.line(ix + 9.0 * s, cy, ix + 9.0 * s, cy - 5.0 * s, 1.6 * s, c);
                g.line(ix + 9.0 * s, cy, ix + 13.0 * s, cy + 2.0 * s, 1.6 * s, c);
            }
        }
        ix += 32.0 * s;
        if t.bar >= 0.0 {
            g.text(&t.text, ix, y, 84.0 * s, h, 12.0 * s, true, 0, true, false, white);
            let (tx, tw) = (ix + 84.0 * s, x + w - 22.0 * s - (ix + 84.0 * s));
            g.fill_round(tx, cy - 3.0 * s, tw, 6.0 * s, 3.0 * s, with_alpha(argb(60, 255, 255, 255), al));
            if t.bar > 0.01 {
                g.fill_round(tx, cy - 3.0 * s, (tw * t.bar.min(1.0)).max(6.0 * s), 6.0 * s, 3.0 * s, with_alpha(WHITE, al));
            }
        } else {
            g.text(&t.text, ix, y, w - (ix - x) - 20.0 * s, h, 12.0 * s, true, 0, true, false, white);
            g.text(&t.sub, ix, y, w - (ix - x) - 20.0 * s, h, 11.0 * s, false, 2, true, false, gray);
        }
        if t.click.is_some() {
            self.x.hits.clear();
            self.x.hits.push((x, y, w, h, t.click.clone().unwrap()));
        }
    }

    /// Pomodoro ring around the idle pill and mic / camera dots.
    pub fn draw_idle_extras(&mut self, g: &mut Gfx, x: f32, y: f32, w: f32, h: f32) {
        let s = self.s;
        if self.x.pomo != 0 {
            let frac = if self.x.pomo_total <= 0.0 { 0.0 } else { (self.pomo_remain() / self.x.pomo_total).clamp(0.0, 1.0) };
            let c = if self.x.pomo == 1 { RED } else { GREEN };
            let (cx, cy, r) = (x + 14.0 * s, y + h / 2.0, h / 2.0 - 4.0 * s);
            g.stroke_circle(cx, cy, r, 2.0 * s, argb(50, 255, 255, 255));
            if frac > 0.002 {
                g.arc(cx, cy, r, -90.0, 360.0 * frac, 2.0 * s, if self.x.paused { argb(150, 255, 255, 255) } else { c });
            }
        }
        if self.x.mic_on || self.x.cam_on {
            let pulse = 0.65 + 0.35 * ((Instant::now().duration_since(self.born()).as_secs_f32() * 4.0).sin());
            let (cx, cy, r) = (x + w / 2.0, y + h / 2.0, 3.2 * s);
            let both = self.x.mic_on && self.x.cam_on;
            if self.x.mic_on {
                g.fill_circle(cx - r - if both { 4.5 * s } else { 0.0 }, cy, r, with_alpha(ORANGE, pulse));
            }
            if self.x.cam_on {
                g.fill_circle(cx - r + if both { 4.5 * s } else { 0.0 } + r, cy, r, with_alpha(GREEN, pulse));
            }
        } else if w > h + 16.0 * s {
            let st = app().stat.get();
            if st.battery >= 0 && (st.charging || st.ac) {
                // Charging takes priority over weather in the idle pill (matches C# IslandFeatures.cs:68 & 123)
                let col = argb(255, 48, 209, 88);
                let (bx, cy) = (x + 20.0 * s, y + h / 2.0);
                let bolt = [
                    (bx + 1.2 * s, cy - 6.2 * s),
                    (bx - 4.0 * s, cy + 1.0 * s),
                    (bx - 0.1 * s, cy + 1.0 * s),
                    (bx - 1.4 * s, cy + 6.2 * s),
                    (bx + 4.0 * s, cy - 1.0 * s),
                    (bx + 0.1 * s, cy - 1.0 * s),
                ];
                g.fill_poly(&bolt, col);
                g.text(&format!("{}%", st.battery), x + 28.0 * s, y, w - 38.0 * s, h, 12.0 * s, true, 2, true, false, col);
            } else {
                let wt = crate::status::weather();
                if let Some(temp) = wt.split_whitespace().next() {
                    let t = format!("{}°", temp.trim_start_matches('+').trim_end_matches(|c: char| c == 'C' || c == 'F' || c == '°'));
                    let low = wt.to_lowercase();
                    let (wx, cy) = (x + 20.0 * s, y + h / 2.0);
                    // Vector weather icon (C# WeatherArt.cs)
                    if low.contains("rain") || low.contains("drizzle") || low.contains("shower") {
                        g.fill_round(wx - 7.0 * s, cy - 3.5 * s, 14.0 * s, 7.0 * s, 3.5 * s, argb(235, 200, 210, 224));
                        g.fill_circle(wx - 2.0 * s, cy - 4.0 * s, 3.8 * s, argb(235, 200, 210, 224));
                        for dx in [-3.5, 0.0, 3.5] {
                            g.line(wx + dx * s, cy + 4.5 * s, wx + (dx - 1.0) * s, cy + 7.2 * s, 1.3 * s, argb(255, 90, 180, 255));
                        }
                    } else if low.contains("cloud") || low.contains("overcast") || low.contains("fog") || low.contains("mist") {
                        g.fill_circle(wx - 2.5 * s, cy - 2.0 * s, 4.2 * s, argb(245, 220, 226, 236));
                        g.fill_round(wx - 7.5 * s, cy - 2.5 * s, 15.0 * s, 7.5 * s, 3.7 * s, argb(245, 220, 226, 236));
                    } else {
                        let lt = unsafe { windows::Win32::System::SystemInformation::GetLocalTime() };
                        if lt.wHour >= 19 || lt.wHour < 6 {
                            g.fill_circle(wx, cy, 5.2 * s, argb(255, 235, 240, 255));
                            g.fill_circle(wx + 2.4 * s, cy - 1.4 * s, 4.6 * s, argb(255, 26, 26, 30));
                        } else {
                            g.fill_circle(wx, cy, 3.6 * s, argb(255, 255, 214, 10));
                            for i in 0..8 {
                                let ang = i as f32 * std::f32::consts::FRAC_PI_4;
                                g.line(wx + ang.cos() * 5.2 * s, cy + ang.sin() * 5.2 * s, wx + ang.cos() * 6.8 * s, cy + ang.sin() * 6.8 * s, 1.2 * s, argb(255, 255, 214, 10));
                            }
                        }
                    }
                    g.text(&t, x + 28.0 * s, y, w - 38.0 * s, h, 12.0 * s, true, 2, true, false, argb(245, 255, 255, 255));
                }
            }
        }
    }

    pub fn draw_panel(&mut self, g: &mut Gfx, x: f32, y: f32, w: f32, _h: f32) {
        let a = app();
        let s = self.s;
        let al = ((w - 300.0 * s) / (100.0 * s)).clamp(0.0, 1.0);
        let white = with_alpha(WHITE, al);
        let dim = with_alpha(argb(255, 160, 160, 168), al);
        self.x.hits.clear();
        if self.stack.editing() {
            let tw = 440.0 * s;
            let area = ((self.w as f32 - tw) / 2.0, y, tw, _h);
            self.stack.draw_edit(g, area, s);
            return;
        }
        // Hub header: clock + date (left), battery ring (right)
        let st = a.stat.get();
        let lt = unsafe { windows::Win32::System::SystemInformation::GetLocalTime() };
        let clock_big = format!("{:02}:{:02}", lt.wHour, lt.wMinute);
        let wd = ["Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"][(lt.wDayOfWeek as usize).min(6)];
        let mo = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"][(lt.wMonth.saturating_sub(1) as usize).min(11)];
        let date_str = format!("{}, {} {}", wd, lt.wDay, mo);
        let mut cy = y + 12.0 * s;
        g.text(&clock_big, x + 18.0 * s, cy - 2.0 * s, 140.0 * s, 30.0 * s, 26.0 * s, true, 0, true, false, white);
        g.text(&date_str, x + 18.0 * s, cy + 28.0 * s, 140.0 * s, 16.0 * s, 11.0 * s, false, 0, true, false, dim);
        if st.battery >= 0 {
            let (bcx, bcy, br) = (x + w - 34.0 * s, cy + 16.0 * s, 15.0 * s);
            let bcol = if st.charging || st.ac { GREEN } else if st.battery <= 20 { RED } else { WHITE };
            g.stroke_circle(bcx, bcy, br, 2.5 * s, with_alpha(argb(255, 255, 255, 255), al * 0.22));
            g.arc(bcx, bcy, br, -90.0, 360.0 * (st.battery as f32 / 100.0).clamp(0.02, 1.0), 2.5 * s, with_alpha(bcol, al));
            // White laptop icon inside the ring + green charging bolt cut into top of ring (exact C# IslandBatteryIcon.cs)
            g.stroke_round(bcx - 6.0 * s, bcy - 4.0 * s, 12.0 * s, 7.5 * s, 1.4 * s, 1.4 * s, white);
            g.line(bcx - 7.8 * s, bcy + 5.0 * s, bcx + 7.8 * s, bcy + 5.0 * s, 1.6 * s, white);
            if st.charging || st.ac {
                g.fill_circle(bcx, bcy - br, 5.2 * s, with_alpha(argb(255, 36, 36, 42), al));
                g.fill_poly(&[(bcx + 1.0 * s, bcy - br - 4.8 * s), (bcx - 2.6 * s, bcy - br + 0.6 * s), (bcx + 0.2 * s, bcy - br + 0.6 * s), (bcx - 1.0 * s, bcy - br + 4.8 * s), (bcx + 2.6 * s, bcy - br - 0.6 * s), (bcx - 0.2 * s, bcy - br - 0.6 * s)], with_alpha(GREEN, al));
            }
            g.text(&format!("{}%", st.battery), bcx - 24.0 * s, cy + 32.0 * s, 48.0 * s, 14.0 * s, 10.0 * s, false, 1, true, false, with_alpha(WHITE, al * 0.85));
        }
        cy += 50.0 * s;
        // Telemetry strip with vector icons (matches C# screenshot: chip, RAM, ↓, ↑)
        let sp = |k: f32| if k >= 1024.0 { format!("{:.1}MB/s", k / 1024.0) } else { format!("{:.0}KB/s", k) };
        g.fill_round(x + 14.0 * s, cy, w - 28.0 * s, 28.0 * s, 10.0 * s, with_alpha(argb(135, 16, 16, 20), al));
        let col_w = (w - 36.0 * s) / 4.0;
        let scy = cy + 14.0 * s;
        let sx0 = x + 18.0 * s;
        let vals = [
            (format!("{:.0}%", st.cpu), BLUE),
            (format!("{:.0}%", st.ram), argb(255, 191, 90, 242)),
            (sp(st.down_kbps), GREEN),
            (sp(st.up_kbps), ORANGE),
        ];
        for (idx, (val, col)) in vals.iter().enumerate() {
            let ix = sx0 + idx as f32 * col_w + 14.0 * s;
            let c = with_alpha(*col, al);
            match idx {
                0 => {
                    g.stroke_round(ix - 5.0 * s, scy - 5.0 * s, 10.0 * s, 10.0 * s, 1.8 * s, 1.3 * s, c);
                    g.fill_rect(ix - 2.2 * s, scy - 2.2 * s, 4.4 * s, 4.4 * s, c);
                }
                1 => {
                    g.stroke_round(ix - 6.0 * s, scy - 3.5 * s, 12.0 * s, 7.0 * s, 1.2 * s, 1.3 * s, c);
                    for d in [-3.0, 0.0, 3.0] {
                        g.line(ix + d * s, scy + 3.5 * s, ix + d * s, scy + 5.8 * s, 1.2 * s, c);
                    }
                }
                2 => {
                    g.line(ix, scy - 5.2 * s, ix, scy + 4.5 * s, 1.5 * s, c);
                    g.polyline(&[(ix - 3.5 * s, scy + 1.0 * s), (ix, scy + 5.0 * s), (ix + 3.5 * s, scy + 1.0 * s)], 1.5 * s, c);
                }
                _ => {
                    g.line(ix, scy + 5.2 * s, ix, scy - 4.5 * s, 1.5 * s, c);
                    g.polyline(&[(ix - 3.5 * s, scy - 1.0 * s), (ix, scy - 5.0 * s), (ix + 3.5 * s, scy - 1.0 * s)], 1.5 * s, c);
                }
            }
            g.text(val, ix + 8.0 * s, cy, col_w - 22.0 * s, 28.0 * s, 10.8 * s, true, 0, true, false, white);
        }
        cy += 36.0 * s;
        // Quick control row: clickable Wi-Fi, Bluetooth, Brightness circles + inline Volume slider
        let icons_x = [x + 30.0 * s, x + 68.0 * s, x + 106.0 * s];
        let qcy = cy + 16.0 * s;
        g.fill_circle(icons_x[0], qcy, 14.0 * s, with_alpha(if st.wifi || st.ethernet { BLUE } else { argb(180, 62, 62, 68) }, al));
        g.fill_circle(icons_x[1], qcy, 14.0 * s, with_alpha(argb(180, 62, 62, 68), al));
        g.fill_circle(icons_x[2], qcy, 14.0 * s, with_alpha(argb(180, 62, 62, 68), al));
        self.x.hits.push((icons_x[0] - 14.0 * s, qcy - 14.0 * s, 28.0 * s, 28.0 * s, Act::Open("ms-settings:network-wifi".into())));
        self.x.hits.push((icons_x[1] - 14.0 * s, qcy - 14.0 * s, 28.0 * s, 28.0 * s, Act::Open("ms-settings:bluetooth".into())));
        self.x.hits.push((icons_x[2] - 14.0 * s, qcy - 14.0 * s, 28.0 * s, 28.0 * s, Act::Open("ms-settings:display".into())));
        // Wi-Fi arcs
        let (wx, wy) = (icons_x[0], qcy + 4.5 * s);
        g.fill_circle(wx, wy, 1.3 * s, white);
        for r in [4.0, 7.2] {
            g.arc(wx, wy, r * s, 225.0, 90.0, 1.4 * s, white);
        }
        // Bluetooth rune
        let bx = icons_x[1];
        g.polyline(&[(bx - 3.2 * s, qcy - 3.0 * s), (bx + 3.2 * s, qcy + 3.0 * s), (bx, qcy + 6.0 * s), (bx, qcy - 6.0 * s), (bx + 3.2 * s, qcy - 3.0 * s), (bx - 3.2 * s, qcy + 3.0 * s)], 1.3 * s, white);
        // Brightness sun
        let sx = icons_x[2];
        g.fill_circle(sx, qcy, 3.4 * s, white);
        for i in 0..8 {
            let ang = i as f32 * std::f32::consts::FRAC_PI_4;
            g.line(sx + ang.cos() * 5.2 * s, qcy + ang.sin() * 5.2 * s, sx + ang.cos() * 7.0 * s, qcy + ang.sin() * 7.0 * s, 1.2 * s, white);
        }
        // Speaker glyph + interactive Volume slider
        let spx = x + 132.0 * s;
        g.fill_poly(&[(spx - 4.0 * s, qcy - 2.2 * s), (spx - 1.5 * s, qcy - 2.2 * s), (spx + 2.0 * s, qcy - 5.0 * s), (spx + 2.0 * s, qcy + 5.0 * s), (spx - 1.5 * s, qcy + 2.2 * s), (spx - 4.0 * s, qcy + 2.2 * s)], white);
        let vx0 = x + 146.0 * s;
        let vw = (x + w - 20.0 * s - vx0).max(60.0 * s);
        let vf = st.volume.clamp(0.0, 1.0);
        g.fill_round(vx0, qcy - 3.5 * s, vw, 7.0 * s, 3.5 * s, with_alpha(argb(140, 90, 90, 98), al));
        g.fill_round(vx0, qcy - 3.5 * s, (vw * vf).max(7.0 * s), 7.0 * s, 3.5 * s, white);
        g.fill_round(vx0 + vw * vf - 11.0 * s, qcy - 7.5 * s, 22.0 * s, 15.0 * s, 7.5 * s, white);
        self.x.vol_rect = Some((vx0, qcy - 14.0 * s, vw, 28.0 * s));
        cy += 40.0 * s;
        // Yellow Edit button (left) + recessed 5-icon pill tab bar (right), matching C# cs-island.png
        let edit_x = x + 14.0 * s;
        let edit_sz = 34.0 * s;
        g.fill_round(edit_x, cy, edit_sz, edit_sz, 10.0 * s, with_alpha(argb(180, 26, 26, 32), al));
        g.stroke_round(edit_x + 0.5, cy + 0.5, edit_sz - 1.0, edit_sz - 1.0, 10.0 * s, 1.0, with_alpha(YELLOW, al * 0.35));
        g.stroke_round(edit_x + 9.0 * s, cy + 10.0 * s, 14.0 * s, 14.0 * s, 3.0 * s, 1.5 * s, with_alpha(YELLOW, al));
        g.line(edit_x + 15.0 * s, cy + 19.0 * s, edit_x + 25.0 * s, cy + 9.0 * s, 1.8 * s, with_alpha(YELLOW, al));
        self.x.hits.push((edit_x, cy, edit_sz, edit_sz, Act::EditWidgets));

        let track_x = edit_x + edit_sz + 8.0 * s;
        let track_w = x + w - 14.0 * s - track_x;
        g.fill_round(track_x, cy, track_w, edit_sz, 17.0 * s, with_alpha(argb(165, 14, 14, 18), al));
        g.stroke_round(track_x + 0.5, cy + 0.5, track_w - 1.0, edit_sz - 1.0, 17.0 * s, 1.0, with_alpha(argb(255, 255, 255, 255), al * 0.14));
        // Slot 0 ("Alerts") is wider when active; slots 1..5 are crisp icon buttons
        let alerts_w = 78.0 * s;
        let rest_w = (track_w - 6.0 * s - alerts_w) / 4.0;
        let t0x = track_x + 3.0 * s;
        if self.x.tab == 0 {
            g.fill_round(t0x, cy + 3.0 * s, alerts_w, edit_sz - 6.0 * s, 14.0 * s, with_alpha(argb(255, 68, 68, 76), al));
        }
        let tc = cy + edit_sz / 2.0;
        // crisp bell icon + Alerts label
        let bx0 = t0x + 16.0 * s;
        let ac0 = if self.x.tab == 0 { white } else { dim };
        g.arc(bx0, tc - 1.2 * s, 3.6 * s, 180.0, 180.0, 1.3 * s, ac0);
        g.line(bx0 - 3.6 * s, tc - 1.2 * s, bx0 - 4.8 * s, tc + 3.0 * s, 1.3 * s, ac0);
        g.line(bx0 + 3.6 * s, tc - 1.2 * s, bx0 + 4.8 * s, tc + 3.0 * s, 1.3 * s, ac0);
        g.line(bx0 - 5.2 * s, tc + 3.0 * s, bx0 + 5.2 * s, tc + 3.0 * s, 1.3 * s, ac0);
        g.fill_circle(bx0, tc + 4.6 * s, 1.2 * s, ac0);
        g.text("Alerts", t0x + 26.0 * s, cy + 3.0 * s, alerts_w - 30.0 * s, edit_sz - 6.0 * s, 11.5 * s, self.x.tab == 0, 0, true, false, ac0);
        self.x.hits.push((t0x, cy, alerts_w, edit_sz, Act::Tab(0)));
        let icons = [
            (Act::Tab(1), self.x.tab == 1, 1u8),   // Clipboard
            (Act::Tab(2), self.x.tab == 2, 2u8),   // Timer
            (Act::OpenFiles, false, 3u8),          // Files
            (Act::OpenApps, false, 4u8),           // Apps
        ];
        for (idx, (act, on, kind)) in icons.into_iter().enumerate() {
            let ix = t0x + alerts_w + idx as f32 * rest_w;
            let icx = ix + rest_w / 2.0;
            if on {
                g.fill_round(ix + 2.0 * s, cy + 3.0 * s, rest_w - 4.0 * s, edit_sz - 6.0 * s, 14.0 * s, with_alpha(argb(255, 68, 68, 76), al));
            }
            let ic = if on { white } else { dim };
            match kind {
                1 => {
                    g.stroke_round(icx - 5.0 * s, tc - 5.5 * s, 10.0 * s, 12.0 * s, 2.0 * s, 1.3 * s, ic);
                    g.fill_round(icx - 2.5 * s, tc - 7.0 * s, 5.0 * s, 3.0 * s, 1.0 * s, ic);
                }
                2 => {
                    g.stroke_circle(icx, tc + 0.5 * s, 5.5 * s, 1.3 * s, ic);
                    g.line(icx, tc + 0.5 * s, icx, tc - 2.8 * s, 1.3 * s, ic);
                    g.line(icx, tc + 0.5 * s, icx + 2.5 * s, tc + 1.5 * s, 1.3 * s, ic);
                }
                3 => {
                    g.stroke_round(icx - 6.0 * s, tc - 4.0 * s, 12.0 * s, 9.0 * s, 2.0 * s, 1.3 * s, ic);
                    g.line(icx - 5.0 * s, tc - 4.5 * s, icx - 1.0 * s, tc - 4.5 * s, 1.5 * s, ic);
                }
                _ => {
                    for (dx, dy) in [(-4.0, -4.0), (1.0, -4.0), (-4.0, 1.0), (1.0, 1.0)] {
                        g.stroke_round(icx + dx * s, tc + dy * s, 3.8 * s, 3.8 * s, 1.0 * s, 1.1 * s, ic);
                    }
                }
            }
            self.x.hits.push((ix, cy, rest_w, edit_sz, act));
        }
        cy += 44.0 * s;
        // media row
        let m = a.media.get();
        if m.active {
            g.fill_round(x + 10.0 * s, cy, w - 20.0 * s, 44.0 * s, 12.0 * s, with_alpha(argb(255, 30, 30, 34), al));
            let t = if m.title.chars().count() > 30 { format!("{}...", m.title.chars().take(29).collect::<String>()) } else { m.title.clone() };
            g.text(&t, x + 22.0 * s, cy + 4.0 * s, w - 120.0 * s, 20.0 * s, 12.5 * s, true, 0, true, false, white);
            g.text(&m.artist, x + 22.0 * s, cy + 22.0 * s, w - 120.0 * s, 18.0 * s, 11.0 * s, false, 0, true, false, dim);
            let (bx, by) = (x + w - 66.0 * s, cy + 22.0 * s);
            if m.playing {
                g.fill_rect(bx - 4.0 * s, by - 7.0 * s, 3.5 * s, 14.0 * s, white);
                g.fill_rect(bx + 2.0 * s, by - 7.0 * s, 3.5 * s, 14.0 * s, white);
            } else {
                g.fill_poly(&[(bx - 5.0 * s, by - 7.0 * s), (bx - 5.0 * s, by + 7.0 * s), (bx + 7.0 * s, by)], white);
            }
            g.fill_poly(&[(bx + 22.0 * s, by - 6.0 * s), (bx + 22.0 * s, by + 6.0 * s), (bx + 31.0 * s, by)], white);
            g.fill_rect(bx + 32.0 * s, by - 6.0 * s, 2.0 * s, 12.0 * s, white);
            self.x.hits.push((bx - 12.0 * s, by - 14.0 * s, 28.0 * s, 28.0 * s, Act::MediaPlay));
            self.x.hits.push((bx + 16.0 * s, by - 14.0 * s, 30.0 * s, 28.0 * s, Act::MediaNext));
            cy += 50.0 * s;
        }
        if self.x.tab == 0 {
            // laid out at the panel's final width, so cards are not redrawn while it opens
            let tw = 360.0 * s;
            cy += self.stack.draw(g, (self.w as f32 - tw) / 2.0, cy, tw, y + _h, s, al);
        }
        match self.x.tab {
            0 => {
                // Charging live activity row (matches fixed C# IslandActivities.cs)
                if st.battery >= 0 && (st.charging || st.ac) {
                    let card_x = x + 14.0 * s;
                    let card_w = w - 28.0 * s;
                    let ch = 46.0 * s;
                    g.fill_round(card_x, cy, card_w, ch, 12.0 * s, with_alpha(argb(175, 26, 26, 32), al));
                    g.stroke_round(card_x + 0.5, cy + 0.5, card_w - 1.0, ch - 1.0, 12.0 * s, 1.0, with_alpha(argb(255, 255, 255, 255), al * 0.12));
                    let (bx, bcy) = (card_x + 19.0 * s, cy + ch / 2.0);
                    let gcol = with_alpha(GREEN, al);
                    g.fill_poly(&[(bx + 1.0 * s, bcy - 6.0 * s), (bx - 3.6 * s, bcy + 1.0 * s), (bx - 0.1 * s, bcy + 1.0 * s), (bx - 1.2 * s, bcy + 6.0 * s), (bx + 3.6 * s, bcy - 1.0 * s), (bx + 0.1 * s, bcy - 1.0 * s)], gcol);
                    let tx = card_x + 36.0 * s;
                    let right_edge = card_x + card_w - 14.0 * s;
                    let vw = 46.0 * s;
                    let vx = right_edge - vw;
                    g.text("Charging", tx, cy + 3.0 * s, vx - tx - 8.0 * s, ch - 20.0 * s, 12.5 * s, false, 0, true, false, white);
                    g.text(&format!("{}%", st.battery), vx, cy + 3.0 * s, vw, ch - 20.0 * s, 12.5 * s, true, 2, true, false, gcol);
                    let tw = (right_edge - tx).max(20.0 * s);
                    let ty = cy + ch - 13.5 * s;
                    g.fill_round(tx, ty, tw, 3.0 * s, 1.5 * s, with_alpha(argb(50, 255, 255, 255), al));
                    let fill_w = (tw * (st.battery as f32 / 100.0).clamp(0.0, 1.0)).max(3.0 * s);
                    g.fill_round(tx, ty, fill_w, 3.0 * s, 1.5 * s, gcol);
                    cy += ch + 6.0 * s;
                }
                // Compact Timer card (matches C# cs-island.png)
                let card_x = x + 14.0 * s;
                let card_w = w - 28.0 * s;
                let card_h = 74.0 * s;
                g.fill_round(card_x, cy, card_w, card_h, 16.0 * s, with_alpha(argb(175, 26, 26, 32), al));
                g.stroke_round(card_x + 0.5, cy + 0.5, card_w - 1.0, card_h - 1.0, 16.0 * s, 1.0, with_alpha(argb(255, 255, 255, 255), al * 0.12));
                g.text("Timer", card_x + 14.0 * s, cy + 8.0 * s, 120.0 * s, 18.0 * s, 13.0 * s, true, 0, true, false, with_alpha(ORANGE, al));
                if self.x.pomo != 0 {
                    let total = (if self.x.pomo == 1 { focus_min() } else { break_min() }).max(1) as f32 * 60.0;
                    let left = (self.pomo_remain() as f32 / total).clamp(0.0, 1.0);
                    timer_dial(g, card_x + card_w - 22.0 * s, cy + 17.0 * s, 16.0 * s, left, with_alpha(ORANGE, al));
                }
                let sub = if self.x.pomo != 0 { format!("{} remaining", clock(self.pomo_remain())) } else { "Start a countdown or the stopwatch".into() };
                g.text(&sub, card_x + 14.0 * s, cy + 25.0 * s, card_w - 28.0 * s, 16.0 * s, 10.5 * s, false, 0, true, false, dim);
                // Orange timer dial left of preset pills (exact C# screenshot layout)
                let presets = [("1 min", 1u32), ("5 min", 5), ("10 min", 10), ("25 min", 25), ("Stopwatch", 0)];
                let gap = 5.0 * s;
                let dial_x = card_x + 22.0 * s;
                let dial_y = cy + 57.0 * s;
                g.fill_circle(dial_x, dial_y, 11.0 * s, with_alpha(argb(120, 74, 42, 18), al));
                timer_dial(g, dial_x, dial_y, 14.0 * s, 0.72, with_alpha(ORANGE, al));
                let mut px = card_x + 40.0 * s;
                let avail = card_w - 52.0 * s - gap * 4.0;
                let widths = [avail * 0.175, avail * 0.175, avail * 0.19, avail * 0.19, avail * 0.27];
                for (i, (lbl, mins)) in presets.iter().enumerate() {
                    let pw = widths[i];
                    let py = cy + 46.0 * s;
                    g.fill_round(px, py, pw, 22.0 * s, 11.0 * s, with_alpha(argb(190, 68, 68, 76), al));
                    g.text(lbl, px, py, pw, 22.0 * s, 9.8 * s, true, 1, true, false, white);
                    let act = if *mins == 0 { Act::Tab(2) } else { Act::TimerMin(*mins) };
                    self.x.hits.push((px, py, pw, 22.0 * s, act));
                    px += pw + gap;
                }
                cy += card_h + 8.0 * s;
                let list: Vec<_> = a.notes.recent().into_iter().filter(|n| !self.x.dismissed.contains(&n.id)).take(5).collect();
                for (i, n) in list.iter().enumerate() {
                    let ry = cy + i as f32 * 48.0 * s;
                    let off = match self.x.swipe {
                        Some((id, _, dx)) if id == n.id => dx,
                        _ => 0.0,
                    };
                    let fade = 1.0 - (off.abs() / (160.0 * s)).min(1.0);
                    let rx = x + 10.0 * s + off;
                    g.fill_round(rx, ry, w - 20.0 * s, 44.0 * s, 12.0 * s, with_alpha(argb(255, 30, 30, 34), al * fade));
                    let key = format!("t:shell:appsfolder\\{}", n.app_id.to_lowercase());
                    let tgt = format!("shell:AppsFolder\\{}", n.app_id);
                    let pack = pack_for(&a.icons, &a.cfg, &n.app_id, &n.app);
                    if let Some(img) = a.icons.get_or_logo(&key, &tgt, pack) {
                        g.image(&img, rx + 10.0 * s, ry + 7.0 * s, 30.0 * s, 30.0 * s, al * fade);
                    }
                    g.text(&n.title, rx + 50.0 * s, ry + 3.0 * s, w - 90.0 * s, 20.0 * s, 12.5 * s, true, 0, true, false, with_alpha(WHITE, al * fade));
                    g.text(&format!("{}: {}", a.lp.index.name_for(&n.app_id).unwrap_or_else(|| n.app.clone()), n.body), rx + 50.0 * s, ry + 22.0 * s, w - 90.0 * s, 18.0 * s, 11.0 * s, false, 0, true, false, with_alpha(argb(255, 160, 160, 168), al * fade));
                    self.x.hits.push((x + 10.0 * s, ry, w - 20.0 * s, 44.0 * s, Act::Open(n.app_id.clone())));
                }
                if !list.is_empty() {
                    let fy = cy + list.len() as f32 * 48.0 * s;
                    g.text("Clear All", x + w - 110.0 * s, fy, 96.0 * s, 26.0 * s, 11.5 * s, true, 2, true, false, with_alpha(BLUE, al));
                    self.x.hits.push((x + w - 110.0 * s, fy, 96.0 * s, 26.0 * s, Act::ClearAll));
                }
            }
            1 => {
                if self.clips.is_empty() {
                    g.text("Nothing copied yet", x, cy, w, 40.0 * s, 12.5 * s, false, 1, true, false, dim);
                }
                for (i, c) in self.clips.iter().take(5).enumerate() {
                    let ry = cy + i as f32 * 40.0 * s;
                    g.fill_round(x + 10.0 * s, ry, w - 20.0 * s, 36.0 * s, 10.0 * s, with_alpha(argb(255, 30, 30, 34), al));
                    let t: String = c.replace('\n', " ");
                    g.text(&t, x + 22.0 * s, ry, w - 44.0 * s, 36.0 * s, 12.0 * s, false, 0, true, false, white);
                    self.x.hits.push((x + 10.0 * s, ry, w - 20.0 * s, 36.0 * s, Act::Copy(i)));
                }
            }
            _ => self.draw_focus(g, x, cy, w, al),
        }
    }

    fn draw_focus(&mut self, g: &mut Gfx, x: f32, top: f32, w: f32, al: f32) {
        let s = self.s;
        let white = with_alpha(WHITE, al);
        let dim = with_alpha(argb(255, 160, 160, 168), al);
        let rh = 40.0 * s;
        let right = x + w - 18.0 * s;
        let btn = |g: &mut Gfx, hits: &mut Vec<(f32, f32, f32, f32, Act)>, rx: f32, cy: f32, bw: f32, text: &str, act: Act| {
            let bh = 24.0 * s;
            g.fill_round(rx - bw, cy - bh / 2.0, bw, bh, bh / 2.0, with_alpha(argb(70, 255, 255, 255), al));
            g.text(text, rx - bw, cy - bh / 2.0, bw, bh, 11.0 * s, true, 1, true, false, white);
            hits.push((rx - bw, cy - bh / 2.0, bw, bh, act));
        };
        // Pomodoro row (with IslandTimerArt compact dial)
        let cy = top + rh / 2.0;
        g.fill_round(x + 10.0 * s, top, w - 20.0 * s, rh, 10.0 * s, with_alpha(argb(255, 30, 30, 34), al));
        let left_frac = if self.x.pomo == 0 {
            0.72
        } else {
            let total = (if self.x.pomo == 1 { focus_min() } else { break_min() }).max(1) as f32 * 60.0;
            (self.pomo_remain() as f32 / total).clamp(0.0, 1.0)
        };
        timer_dial(g, x + 28.0 * s, cy, 18.0 * s, left_frac, with_alpha(ORANGE, al));
        let t1 = if self.x.pomo == 0 { "Pomodoro".to_string() } else { format!("{}{}", if self.x.pomo == 1 { "Focus  " } else { "Break  " }, clock(self.pomo_remain())) };
        let t2 = if self.x.pomo == 0 { format!("{} min focus, {} min break", focus_min(), break_min()) } else if self.x.paused { "Paused".to_string() } else { "Running".to_string() };
        g.text(&t1, x + 46.0 * s, top + 2.0 * s, 168.0 * s, rh / 2.0 + 4.0 * s, 12.5 * s, true, 0, true, false, white);
        g.text(&t2, x + 46.0 * s, top + rh / 2.0 - 2.0 * s, 168.0 * s, rh / 2.0, 10.5 * s, false, 0, true, false, dim);
        let bw = 54.0 * s;
        if self.x.pomo == 0 {
            btn(g, &mut self.x.hits, right, cy, bw, "Start", Act::PomoStart);
        } else {
            btn(g, &mut self.x.hits, right, cy, bw, "Stop", Act::PomoStop);
            btn(g, &mut self.x.hits, right - bw - 6.0 * s, cy, bw, "Skip", Act::PomoSkip);
            btn(g, &mut self.x.hits, right - 2.0 * (bw + 6.0 * s), cy, bw, if self.x.paused { "Resume" } else { "Pause" }, Act::PomoPause);
        }
        // Water row (with IslandHubArt progress ring)
        let top2 = top + rh + 4.0 * s;
        let cy2 = top2 + rh / 2.0;
        g.fill_round(x + 10.0 * s, top2, w - 20.0 * s, rh, 10.0 * s, with_alpha(argb(255, 30, 30, 34), al));
        let (n, goal) = (water_count(), water_goal());
        hub_ring(g, x + 28.0 * s, cy2, 9.0 * s, 2.2 * s, BLUE, (n as f32 / goal.max(1) as f32).clamp(0.0, 1.0), al);
        g.text(&format!("Water  {} / {}", n, goal), x + 46.0 * s, top2 + 2.0 * s, 168.0 * s, rh / 2.0 + 4.0 * s, 12.5 * s, true, 0, true, false, white);
        g.text(&if opt_b("island-water", true) { format!("Reminds every {} min", water_every()) } else { "Reminders off".to_string() }, x + 46.0 * s, top2 + rh / 2.0 - 2.0 * s, 168.0 * s, rh / 2.0, 10.5 * s, false, 0, true, false, dim);
        btn(g, &mut self.x.hits, right, cy2, 70.0 * s, "+ Glass", Act::AddGlass);
        // Stand-up row
        let top3 = top2 + rh + 4.0 * s;
        g.fill_round(x + 10.0 * s, top3, w - 20.0 * s, rh, 10.0 * s, with_alpha(argb(255, 30, 30, 34), al));
        g.text("Stand up", x + 24.0 * s, top3 + 2.0 * s, 190.0 * s, rh / 2.0 + 4.0 * s, 12.5 * s, true, 0, true, false, white);
        let s2 = if !opt_b("island-stand", true) {
            "Reminders off".to_string()
        } else if self.x.pomo == 1 {
            "After this focus session".to_string()
        } else {
            let mins = self.x.next_stand.map(|t| t.saturating_duration_since(Instant::now()).as_secs() / 60 + 1).unwrap_or(stand_every() as u64);
            format!("Next in {} min", mins)
        };
        g.text(&s2, x + 24.0 * s, top3 + rh / 2.0 - 2.0 * s, 260.0 * s, rh / 2.0, 10.5 * s, false, 0, true, false, dim);
        let _ = cy;
    }

    // ---------- mouse ----------
    pub fn hit_act(&self, x: f32, y: f32) -> Option<Act> {
        self.x.hits.iter().rev().find(|h| x >= h.0 && x <= h.0 + h.2 && y >= h.1 && y <= h.1 + h.3).map(|h| h.4.clone())
    }
    pub fn mouse_down(&mut self, x: f32, y: f32) {
        if self.mode == Mode::Center {
            if let Some((vx, vy, vw, vh)) = self.x.vol_rect {
                if x >= vx - 8.0 && x <= vx + vw + 8.0 && y >= vy && y <= vy + vh {
                    let frac = ((x - vx) / vw).clamp(0.0, 1.0);
                    crate::status::set_volume(frac);
                    self.need = true;
                    self.kick_pub();
                    return;
                }
            }
        }
        if self.mode == Mode::Center && self.x.tab == 0 {
            if let Some(Act::Open(id)) = self.hit_act(x, y) {
                if let Some(n) = app().notes.recent().into_iter().find(|n| n.app_id == id && !self.x.dismissed.contains(&n.id)) {
                    self.x.swipe = Some((n.id, x, 0.0));
                }
            }
        }
    }
    pub fn mouse_move(&mut self, x: f32) {
        if let Some((id, x0, _)) = self.x.swipe {
            self.x.swipe = Some((id, x0, x - x0));
            self.need = true;
            self.kick_pub();
        }
    }
    /// Returns true when the click was consumed.
    pub fn mouse_up(&mut self, x: f32, y: f32) -> bool {
        let s = self.s;
        if let Some((id, _, dx)) = self.x.swipe.take() {
            if dx.abs() > 70.0 * s {
                self.x.dismissed.insert(id); // swiped away
                crate::notify::save_dismissed(&self.x.dismissed);
                self.need = true;
                self.kick_pub();
                return true;
            }
        }
        match self.mode {
            Mode::Center | Mode::Toast => {
                if let Some(act) = self.hit_act(x, y) {
                    if self.mode == Mode::Toast {
                        self.mode = Mode::Idle;
                    }
                    self.run_act(act);
                    return true;
                }
                false
            }
            _ => false,
        }
    }
}

impl Island {
    /// The panel never grabs focus, so clicks elsewhere cannot reach it: poll the pointer (100 ms) and collapse it
    /// when the user clicks outside, or leaves it for a moment.
    pub fn panel_poll(&mut self) {
        use windows::Win32::UI::Input::KeyboardAndMouse::GetAsyncKeyState;
        let s = self.s;
        let p = crate::sys::cursor_pos();
        let scr = crate::sys::screen_rect();
        let cx = (scr.left + scr.right) as f32 / 2.0;
        let (hw_, top, bottom) = (self.sw.v / 2.0 + 10.0 * s, scr.top as f32, scr.top as f32 + 4.0 * s + self.sh.v + 12.0 * s);
        let inside = (p.x as f32 - cx).abs() <= hw_ && (p.y as f32) >= top && (p.y as f32) <= bottom;
        let down = unsafe { GetAsyncKeyState(0x01) as u16 & 0x8000 != 0 };
        let now = Instant::now();
        let outside_click = down && !self.x.was_down && !inside;
        self.x.was_down = down;
        if inside {
            self.x.left_since = None;
        } else if self.x.left_since.is_none() {
            self.x.left_since = Some(now);
        }
        let away = self.x.left_since.map(|t| now.duration_since(t).as_millis() > 1600).unwrap_or(false);
        if self.stack.editing() {
            // the edit view stays until Done; a click outside finishes it, not the panel
            if outside_click {
                self.stack.close_edit();
                self.kick_pub();
            }
            self.x.left_since = None;
            return;
        }
        if outside_click || (away && !down) {
            self.mode = Mode::Idle;
            self.x.left_since = None;
            self.x.swipe = None;
            self.need = true;
            self.kick_pub();
        }
    }
}

/// Port of C# IslandTimerArt.cs `Dial`: ring that empties with time remaining, hand inside the gap.
fn timer_dial(g: &mut Gfx, cx: f32, cy: f32, d: f32, left: f32, c: u32) {
    let w = (d * 0.125).max(1.2);
    let r = (d - w) / 2.0;
    let sweep = left.clamp(0.0, 1.0) * 325.0;
    if sweep > 0.5 {
        g.arc(cx, cy, r, -90.0, sweep, w, c);
    }
    let ang = (-90.0 + sweep + 17.0).to_radians();
    g.line(cx, cy, cx + ang.cos() * r * 0.58, cy + ang.sin() * r * 0.58, w, c);
}

/// Port of C# IslandHubArt.cs `Ring`: track circle + rounded progress arc (frac < 0 draws spinner arc).
fn hub_ring(g: &mut Gfx, cx: f32, cy: f32, r: f32, width: f32, c: u32, frac: f32, al: f32) {
    g.stroke_circle(cx, cy, r, width, with_alpha(WHITE, al * 0.22));
    if frac < 0.0 {
        let deg = ((std::time::SystemTime::now().duration_since(std::time::UNIX_EPOCH).unwrap_or_default().as_millis() as f32) * 0.333) % 360.0;
        g.arc(cx, cy, r, deg, 100.0, width, with_alpha(c, al));
    } else if frac > 0.002 {
        g.arc(cx, cy, r, -90.0, 359.9 * frac.min(1.0), width, with_alpha(c, al));
    }
}
