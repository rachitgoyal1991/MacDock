//! Launchpad: every installed app (shell:AppsFolder, enumerated on a worker thread), paged grid, type-to-search,
//! blur backdrop. Also the shared app index used by Spotlight, and the folder grid popup for dock folders.
use crate::gfx::*;
use crate::icons::pack_for;
use crate::sys::*;
use crate::util::*;
use crate::win;
use crate::*;
use std::sync::{Arc, Mutex};
use windows::core::PWSTR;
use windows::Win32::Graphics::Gdi::ClientToScreen;
use windows::Win32::System::Com::*;
use windows::Win32::UI::Controls::WM_MOUSELEAVE;
use windows::Win32::UI::Input::KeyboardAndMouse::*;
use windows::Win32::UI::Shell::*;

#[derive(Clone)]
pub struct AppEntry {
    pub name: String,
    pub target: String, // shell:AppsFolder\...
    pub lower: String,
    icon_key: String,
}

pub struct AppIndex {
    pub apps: Arc<Mutex<Vec<AppEntry>>>,
    started: bool,
}
impl AppIndex {
    pub fn new() -> AppIndex {
        AppIndex { apps: Arc::new(Mutex::new(vec![])), started: false }
    }
    pub fn ensure(&mut self, notify: isize) {
        if self.started {
            return;
        }
        self.started = true;
        let out = self.apps.clone();
        std::thread::spawn(move || unsafe {
            let _ = CoInitializeEx(None, COINIT_APARTMENTTHREADED);
            let list = enum_apps();
            log(&format!("app index: {} apps", list.len()));
            *out.lock().unwrap() = list;
            let _ = PostMessageW(Some(HWND(notify as *mut _)), crate::WM_ICONS_READY, WPARAM(2), LPARAM(0));
        });
    }
    pub fn snapshot(&self) -> Vec<AppEntry> {
        self.apps.lock().map(|g| g.clone()).unwrap_or_default()
    }
}

unsafe fn enum_apps() -> Vec<AppEntry> {
    let mut out: Vec<AppEntry> = vec![];
    let wp = wide("shell:AppsFolder");
    let Ok(folder) = SHCreateItemFromParsingName::<_, _, IShellItem>(pw(&wp), None) else { return out };
    let Ok(en) = folder.BindToHandler::<_, IEnumShellItems>(None, &BHID_EnumItems) else { return out };
    loop {
        let mut item: [Option<IShellItem>; 1] = [None];
        let mut fetched = 0u32;
        if en.Next(&mut item, Some(&mut fetched)).is_err() || fetched == 0 {
            break;
        }
        let Some(it) = item[0].take() else { break };
        let get = |s: SIGDN| -> String {
            match it.GetDisplayName(s) {
                Ok(p) => {
                    let v = p.to_string().unwrap_or_default();
                    CoTaskMemFree(Some(p.0 as *const _));
                    v
                }
                Err(_) => String::new(),
            }
        };
        let name = get(SIGDN_NORMALDISPLAY);
        let mut parse = get(SIGDN_DESKTOPABSOLUTEPARSING);
        if name.is_empty() || parse.is_empty() {
            continue;
        }
        if !parse.to_lowercase().starts_with("shell:appsfolder") {
            parse = format!("shell:AppsFolder\\{}", parse);
        }
        let l = name.to_lowercase();
        if l.contains("uninstall") || l.ends_with(" help") || l.contains("readme") || l.contains("release notes") || l == "documentation" || l.starts_with("documentation for ") {
            continue;
        }
        let icon_key = format!("t:{}", parse.to_lowercase());
        out.push(AppEntry { lower: l, name, target: parse, icon_key });
    }
    out.sort_by(|a, b| a.lower.cmp(&b.lower));
    out.dedup_by(|a, b| a.lower == b.lower);
    let _ = PWSTR::null();
    out
}

pub struct Launchpad {
    top: HWND,
    back: HWND,
    gfx: Option<Gfx>,
    w: i32,
    h: i32,
    scr: RECT,
    pub open: Spring,
    pub visible: bool,
    page: f32,
    page_goal: usize,
    query: String,
    hover: i32,
    timer: bool,
    last: std::time::Instant,
    cells: Vec<(f32, f32, f32, f32, usize)>, // x,y,w,h, index into filtered
    filtered: Vec<AppEntry>,
    cols: usize,
    rows: usize,
    pub index: AppIndex,
    need: bool,
    /// Pre-rendered pages (full opacity). The open/close fade only changes the window's opacity and a page slide
    /// only copies these, as C# MissionControl does (it re-renders just when content changes).
    cache: Vec<Option<Gfx>>,
    presented: bool,
    page_vel: f32,
    missing_icons: bool,
    rendered_at: std::time::Instant,
}

impl Launchpad {
    pub fn new() -> Launchpad {
        Launchpad { top: HWND::default(), back: HWND::default(), gfx: None, w: 0, h: 0, scr: RECT::default(), open: Spring::new(0.0), visible: false, page: 0.0, page_goal: 0, query: String::new(), hover: -1, timer: false, last: std::time::Instant::now(), cells: vec![], filtered: vec![], cols: 7, rows: 5, index: AppIndex::new(), need: true, cache: vec![], presented: false, page_vel: 0.0, missing_icons: false, rendered_at: std::time::Instant::now() }
    }
    pub fn dirty(&mut self, index_changed: bool) {
        if self.visible {
            self.need = true;
            if index_changed {
                self.refilter();
            }
            self.kick();
        }
    }
    fn kick(&mut self) {
        if !self.timer && !self.top.is_invalid() {
            self.timer = true;
            self.last = std::time::Instant::now();
            unsafe {
                crate::clock::start(crate::clock::bit(T_LP));
            }
        }
    }
    fn ensure(&mut self) {
        if self.top.is_invalid() {
            self.back = win::create(ID_PILL, false, true, true, true, 0, 0, 10, 10);
            self.top = win::create(ID_LAUNCHPAD, true, true, false, false, 0, 0, 10, 10);
        }
        self.scr = screen_rect();
        let (w, h) = (self.scr.right - self.scr.left, self.scr.bottom - self.scr.top);
        if w != self.w || h != self.h || self.gfx.is_none() {
            self.w = w;
            self.h = h;
            self.gfx = Gfx::new(w, h);
        }
    }
    pub fn toggle(&mut self) {
        if self.visible {
            self.close();
        } else {
            self.show();
        }
    }
    pub fn show(&mut self) {
        let a = app();
        self.ensure();
        a.mc.close();
        a.spot.close();
        self.index.ensure(a.msg.0 as isize);
        self.query.clear();
        self.page = 0.0;
        self.page_goal = 0;
        self.visible = true;
        self.open = Spring::new(0.0);
        self.open.goal = 1.0;
        self.presented = false;
        self.page_vel = 0.0;
        self.refilter();
        unsafe {
            set_acrylic(self.back, if a.cfg.s.dark { 0x55101016 } else { 0x55F0F0F4 }, false);
            win::set_pos(self.back, self.scr.left, self.scr.top, self.w, self.h, Some(HWND_TOPMOST), SWP_NOACTIVATE);
            win::set_pos(self.top, self.scr.left, self.scr.top, self.w, self.h, Some(HWND_TOPMOST), SWP_NOACTIVATE);
            win::show_noactivate(self.back);
            let _ = ShowWindow(self.top, SW_SHOW);
        }
        crate::sys::activate(hv(self.top));
        self.need = true;
        self.kick();
    }
    pub fn close(&mut self) {
        if !self.visible {
            return;
        }
        self.visible = false;
        self.open.goal = 0.0;
        self.kick();
    }
    fn refilter(&mut self) {
        let all = self.index.snapshot();
        let q = self.query.to_lowercase();
        self.filtered = if q.is_empty() { all } else { all.into_iter().filter(|e| e.lower.contains(&q)).collect() };
    }
    fn per_page(&self) -> usize {
        self.cols * self.rows
    }
    fn pages(&self) -> usize {
        ((self.filtered.len() + self.per_page() - 1) / self.per_page()).max(1)
    }

    pub fn tick(&mut self) {
        let now = std::time::Instant::now();
        let dt = crate::clock::frame_dt(now.duration_since(self.last).as_secs_f32());
        self.last = now;
        // C# MissionControl.Step: linear progress over OpenSecs 0.16 / CloseSecs 0.10, each step at most 17 ms.
        let dur = if self.open.goal < 0.5 { 0.10 } else { 0.16 };
        let goal = self.open.goal;
        let step = dt.min(0.017) / dur;
        let before = self.open.v;
        self.open.v = if before < goal { (before + step).min(goal) } else { (before - step).max(goal) };
        let mut moving = self.open.v != goal;
        // page glide: C# scroll.Step(goal, 16, 0.92) until settled within 0.3 px
        let pg_goal = self.page_goal as f32;
        let mut content = self.need;
        let settle = 0.3 / self.w.max(1) as f32;
        if (pg_goal - self.page).abs() > settle || self.page_vel.abs() > settle * 4.0 {
            let mut sp = Spring { v: self.page, vel: self.page_vel, goal: pg_goal };
            sp.step_zeta(dt, 16.0, 0.92);
            self.page = sp.v;
            self.page_vel = sp.vel;
            moving = true;
            content = true;
        } else {
            self.page = pg_goal;
            self.page_vel = 0.0;
        }
        if !self.visible && self.open.v <= 0.001 {
            win::hide(self.top);
            win::hide(self.back);
            self.timer = false;
            self.cache.clear(); // free the page bitmaps while closed
            self.presented = false;
            unsafe {
                let _ = crate::clock::stop(crate::clock::bit(T_LP));
            }
            return;
        }
        // icons still loading: look again every 150 ms
        if self.missing_icons && self.visible && now.duration_since(self.rendered_at).as_millis() > 150 {
            self.need = true;
            content = true;
        }
        if !moving && !content && !self.missing_icons {
            self.timer = false;
            unsafe {
                let _ = crate::clock::stop(crate::clock::bit(T_LP));
            }
            return;
        }
        let alpha = (ease_out(self.open.v.clamp(0.0, 1.0)) * 255.0).round() as u8;
        if !content && self.presented {
            if moving {
                Gfx::present_alpha(self.top, alpha); // only the fade runs: no redraw, no pixel upload
            }
            return;
        }
        if self.need {
            self.cache.clear();
            self.need = false;
        }
        let t0 = std::time::Instant::now();
        self.draw(alpha);
        if std::env::var_os("MACDOCK_PERF").is_some() {
            crate::util::log(&format!("launchpad frame {:.1} ms (dt {:.1} ms)", t0.elapsed().as_secs_f32() * 1000.0, dt * 1000.0));
        }
    }

    /// Render page `pg` (icons, labels, hover) at full opacity into its own layer.
    fn render_page(&mut self, pg: usize) {
        let a = app();
        let dark = a.cfg.s.dark;
        let s = a.scale;
        let Some(mut g) = Gfx::new(self.w, self.h) else { return };
        g.clear(argb(1, 0, 0, 0)); // hit-catching veil
        let (w, h) = (self.w as f32, self.h as f32);
        let fg = if dark { argb(255, 255, 255, 255) } else { argb(255, 20, 20, 20) };
        let (left, top, cell_w, cell_h, icon) = self.grid();
        let per = self.per_page();
        let _ = (w, h);
        for k in 0..per {
            let idx = pg * per + k;
            if idx >= self.filtered.len() {
                break;
            }
            let (c, r) = (k % self.cols, k / self.cols);
            let cx = left + c as f32 * cell_w + cell_w / 2.0;
            let cy = top + r as f32 * cell_h + cell_h / 2.0 - 8.0 * s;
            let e = &self.filtered[idx];
            if self.hover == idx as i32 {
                g.fill_round(cx - cell_w / 2.0 + 6.0 * s, cy - icon / 2.0 - 8.0 * s, cell_w - 12.0 * s, icon + 40.0 * s, 14.0 * s, argb(34, 255, 255, 255));
            }
            match a.icons.get_with_pack(&e.icon_key, &e.target, |icons| pack_for(icons, &a.cfg, &e.target, &e.name)) {
                Some(img) => g.image(&img, cx - icon / 2.0, cy - icon / 2.0, icon, icon, 1.0),
                None => {
                    self.missing_icons = true;
                    g.fill_round(cx - icon * 0.4, cy - icon * 0.4, icon * 0.8, icon * 0.8, icon * 0.18, argb(26, 255, 255, 255)) // skeleton until the icon is ready
                }
            }
            g.text(&e.name, cx - cell_w / 2.0 + 4.0 * s, cy + icon / 2.0 + 6.0 * s, cell_w - 8.0 * s, 20.0 * s, 12.5 * s, false, 1, false, false, fg);
        }
        while self.cache.len() <= pg {
            self.cache.push(None);
        }
        self.cache[pg] = Some(g);
    }

    /// (left, top, cell_w, cell_h, icon)
    fn grid(&self) -> (f32, f32, f32, f32, f32) {
        let s = app().scale;
        let (w, h) = (self.w as f32, self.h as f32);
        let grid_w = (w * 0.80).min(1700.0 * s);
        let top = 140.0 * s;
        let bottom = 96.0 * s;
        let cell_w = grid_w / self.cols as f32;
        let cell_h = (h - top - bottom) / self.rows as f32;
        let icon = (cell_w.min(cell_h) * 0.60).min(112.0 * s);
        ((w - grid_w) / 2.0, top, cell_w, cell_h, icon)
    }

    fn draw(&mut self, alpha: u8) {
        let a = app();
        let dark = a.cfg.s.dark;
        let s = a.scale;
        let (w, h) = (self.w as f32, self.h as f32);
        let pages = self.pages();
        let cur = self.page;
        if self.cache.iter().all(|c| c.is_none()) {
            self.missing_icons = false;
            self.rendered_at = std::time::Instant::now();
        }
        // pages on screen: render the ones not cached yet
        let vis: Vec<usize> = (0..pages).filter(|&pg| ((pg as f32 - cur) * w).abs() < w).collect();
        for &pg in &vis {
            if self.cache.get(pg).map(|c| c.is_none()).unwrap_or(true) {
                self.render_page(pg);
            }
        }
        let Some(mut g) = self.gfx.take() else { return };
        g.clear(argb(1, 0, 0, 0));
        for &pg in &vis {
            if let Some(Some(c)) = self.cache.get(pg) {
                g.copy_from(c, ((pg as f32 - cur) * w).round() as i32, 0);
            }
        }
        let fg = if dark { argb(255, 255, 255, 255) } else { argb(255, 20, 20, 20) };
        // search field
        let sw = 280.0 * s;
        let sh = 32.0 * s;
        let sx = (w - sw) / 2.0;
        let sy = 62.0 * s;
        g.fill_round(sx, sy, sw, sh, sh / 2.0, if dark { argb(40, 255, 255, 255) } else { argb(60, 0, 0, 0) });
        g.stroke_round(sx + 0.5, sy + 0.5, sw - 1.0, sh - 1.0, sh / 2.0, 1.0, argb(50, 255, 255, 255));
        g.stroke_circle(sx + 18.0 * s, sy + sh / 2.0 - 1.0, 5.0 * s, 1.5 * s, argb(170, 255, 255, 255));
        g.line(sx + 21.5 * s, sy + sh / 2.0 + 2.5 * s, sx + 25.0 * s, sy + sh / 2.0 + 6.0 * s, 1.5 * s, argb(170, 255, 255, 255));
        let (txt, col) = if self.query.is_empty() { ("Search".to_string(), argb(150, 255, 255, 255)) } else { (self.query.clone(), fg) };
        g.text(&txt, sx + 38.0 * s, sy, sw - 50.0 * s, sh, 14.0 * s, false, 0, true, false, col);
        if !self.query.is_empty() {
            let tw = g.measure(&self.query, 14.0 * s, false);
            g.fill_rect(sx + 38.0 * s + tw + 1.0, sy + 8.0 * s, 1.5 * s, sh - 16.0 * s, fg);
        }
        if self.filtered.is_empty() {
            g.text("No Results", 0.0, h / 2.0 - 20.0 * s, w, 40.0 * s, 20.0 * s, false, 1, true, false, argb(180, 255, 255, 255));
        }
        if pages > 1 {
            let dw = 18.0 * s;
            let x0 = (w - dw * pages as f32) / 2.0;
            for p in 0..pages {
                let on = (p as f32 - cur).abs() < 0.5;
                g.fill_circle(x0 + dw * p as f32 + dw / 2.0, h - 60.0 * s, 3.6 * s, if on { argb(255, 255, 255, 255) } else { argb(90, 255, 255, 255) });
            }
        }
        // hit cells of the current page
        self.cells.clear();
        let (left, top, cell_w, cell_h, icon) = self.grid();
        let per = self.per_page();
        let pg = self.page_goal;
        let po = (pg as f32 - cur) * w;
        for k in 0..per {
            let idx = pg * per + k;
            if idx >= self.filtered.len() {
                break;
            }
            let (c, r) = (k % self.cols, k / self.cols);
            let cx = left + c as f32 * cell_w + cell_w / 2.0 + po;
            let cy = top + r as f32 * cell_h + cell_h / 2.0 - 8.0 * s;
            self.cells.push((cx - cell_w / 2.0, cy - icon / 2.0 - 8.0 * s, cell_w, icon + 40.0 * s, idx));
        }
        g.present_layered(self.top, self.scr.left, self.scr.top, alpha);
        self.presented = true;
        self.gfx = Some(g);
    }

    fn cell_at(&self, x: f32, y: f32) -> i32 {
        for (cx, cy, cw, ch, idx) in &self.cells {
            if x >= *cx && x <= cx + cw && y >= *cy && y <= cy + ch {
                return *idx as i32;
            }
        }
        -1
    }

    fn launch(&mut self, idx: usize) {
        if let Some(e) = self.filtered.get(idx).cloned() {
            self.close();
            shell_open(&e.target);
        }
    }
}

pub fn open_folder_fan(_path: &str, _label: &str) -> bool {
    false
}

pub unsafe fn proc(h: HWND, m: u32, wp: WPARAM, lp: LPARAM) -> LRESULT {
    let l = &mut app().lp;
    match m {
        WM_TIMER if wp.0 == T_LP => {
            l.tick();
            LRESULT(0)
        }
        WM_MOUSEMOVE => {
            let (x, y) = win::lparam_xy(lp);
            let c = l.cell_at(x as f32, y as f32);
            if c != l.hover {
                l.hover = c;
                l.need = true;
                l.kick();
            }
            LRESULT(0)
        }
        x if x == WM_MOUSELEAVE => LRESULT(0),
        WM_LBUTTONUP => {
            let (x, y) = win::lparam_xy(lp);
            let c = l.cell_at(x as f32, y as f32);
            if c >= 0 {
                l.launch(c as usize);
            } else {
                let s = app().scale;
                if (y as f32) > 110.0 * s {
                    l.close();
                }
            }
            LRESULT(0)
        }
        WM_RBUTTONUP => {
            let (x, y) = win::lparam_xy(lp);
            let c = l.cell_at(x as f32, y as f32);
            if c >= 0 {
                if let Some(e) = l.filtered.get(c as usize).cloned() {
                    let mut p = POINT { x, y };
                    let _ = ClientToScreen(h, &mut p);
                    let r = win::popup_menu(h, p.x, p.y, &[(1, "Open".into(), true, false), (2, "Keep in Dock".into(), true, false)]);
                    let a = app();
                    if r == 1 {
                        a.lp.launch(c as usize);
                    } else if r == 2 {
                        a.cfg.add_pin(&e.target, 0);
                        a.cfg.reload();
                        crate::refresh_windows();
                    }
                }
            }
            LRESULT(0)
        }
        WM_MOUSEWHEEL => {
            let d = ((wp.0 >> 16) & 0xFFFF) as i16 as i32;
            let pages = l.pages();
            if d < 0 && l.page_goal + 1 < pages {
                l.page_goal += 1;
            } else if d > 0 && l.page_goal > 0 {
                l.page_goal -= 1;
            }
            l.need = true;
            l.kick();
            LRESULT(0)
        }
        WM_KEYDOWN => {
            let vk = wp.0 as u16;
            if vk == VK_ESCAPE.0 {
                l.close();
            } else if vk == VK_RIGHT.0 && l.page_goal + 1 < l.pages() {
                l.page_goal += 1;
            } else if vk == VK_LEFT.0 && l.page_goal > 0 {
                l.page_goal -= 1;
            } else if vk == VK_RETURN.0 {
                l.launch(0);
            } else if vk == VK_BACK.0 {
                l.query.pop();
                l.page_goal = 0;
                l.refilter();
            }
            l.need = true;
            l.kick();
            LRESULT(0)
        }
        WM_CHAR => {
            let c = char::from_u32(wp.0 as u32).unwrap_or(' ');
            if !c.is_control() {
                l.query.push(c);
                l.page_goal = 0;
                l.refilter();
                l.need = true;
                l.kick();
            }
            LRESULT(0)
        }
        WM_KILLFOCUS | WM_ACTIVATE if m == WM_KILLFOCUS || (wp.0 & 0xFFFF) == 0 => {
            // clicking away (another app got focus) closes it
            if l.visible && l.open.v > 0.9 {
                let fgw = GetForegroundWindow();
                if fgw != h && !fgw.is_invalid() {
                    l.close();
                }
            }
            DefWindowProcW(h, m, wp, lp)
        }
        WM_ERASEBKGND => LRESULT(1),
        _ => DefWindowProcW(h, m, wp, lp),
    }
}

impl AppIndex {
    /// Display name of the app with this AppUserModelID (notification sender), e.g. WhatsApp.
    pub fn name_for(&self, aumid: &str) -> Option<String> {
        let want = aumid.to_lowercase();
        let g = self.apps.lock().ok()?;
        g.iter().find(|e| e.target.to_lowercase().ends_with(&want)).map(|e| e.name.clone())
    }
}

impl AppIndex {
    /// Installed app whose name equals / contains / is contained in `lab` (lower case) -> its AppsFolder target.
    pub fn find_by_name(&self, lab: &str) -> Option<String> {
        let g = self.apps.lock().ok()?;
        g.iter().find(|e| e.lower == lab).or_else(|| g.iter().find(|e| e.lower.starts_with(lab) || lab.starts_with(&e.lower))).map(|e| e.target.clone())
    }
}

/// Decelerating curve for the fade (cubic ease-out).
fn ease_out(t: f32) -> f32 {
    1.0 - (1.0 - t).powi(3)
}
