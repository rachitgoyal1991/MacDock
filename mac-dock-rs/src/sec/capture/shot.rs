//! The shared screenshot helper and screen recording (C# ScreenCapture.cs + Capture.cs). UI thread unless noted.
use super::util::{self, Ev, Kind};
use super::{picker, popup};
use crate::util::{log, wide};
use std::cell::RefCell;
use std::collections::HashSet;
use std::path::PathBuf;
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Arc, Condvar, Mutex};
use std::time::{Duration, Instant};
use windows::core::{GUID, PCWSTR};
use windows::Win32::Foundation::*;
use windows::Win32::Graphics::Gdi::*;
use windows::Win32::Graphics::GdiPlus::*;
use std::result::Result::Ok;
use windows::Win32::UI::Input::KeyboardAndMouse::*;
use windows::Win32::UI::WindowsAndMessaging::*;

#[derive(Clone, Copy, PartialEq, Debug)]
pub enum ShotKind {
    Full,
    Monitor,
    Region,
    Window,
    Repeat,
    Rect,
}

/// Top-down opaque BGRA picture.
pub struct Pic {
    pub w: i32,
    pub h: i32,
    pub px: Vec<u8>,
}
impl Pic {
    pub fn crop(&self, r: RECT) -> Pic {
        let (w, h) = (r.right - r.left, r.bottom - r.top);
        let mut px = Vec::with_capacity((w * h * 4) as usize);
        for y in r.top..r.bottom {
            let a = ((y * self.w + r.left) * 4) as usize;
            px.extend_from_slice(&self.px[a..a + (w * 4) as usize]);
        }
        Pic { w, h, px }
    }
}

#[derive(Clone)]
pub struct Shot {
    pub image: Arc<Pic>,
    /// None for clipboard-only. Shared: the path changes if the chosen folder refuses the write.
    pub path: Option<Arc<Mutex<PathBuf>>>,
    pub area: RECT,
}

pub fn save_to_file() -> bool {
    util::on("capture-save", true)
}
pub fn delay() -> i32 {
    util::os("capture-delay", "0").parse().unwrap_or(0).clamp(0, 10)
}

pub fn last_region() -> Option<RECT> {
    let v: Vec<i32> = util::opt("capture-region")?.split(',').filter_map(|p| p.trim().parse().ok()).collect();
    (v.len() == 4 && v[2] > 0 && v[3] > 0).then(|| RECT { left: v[0], top: v[1], right: v[0] + v[2], bottom: v[1] + v[3] })
}
pub fn set_last_region(r: RECT) {
    util::set("capture-region", &format!("{},{},{},{}", r.left, r.top, r.right - r.left, r.bottom - r.top));
}

pub fn virtual_screen() -> RECT {
    unsafe {
        let (x, y) = (GetSystemMetrics(SM_XVIRTUALSCREEN), GetSystemMetrics(SM_YVIRTUALSCREEN));
        RECT { left: x, top: y, right: x + GetSystemMetrics(SM_CXVIRTUALSCREEN), bottom: y + GetSystemMetrics(SM_CYVIRTUALSCREEN) }
    }
}
pub fn intersect(a: RECT, b: RECT) -> RECT {
    let r = RECT { left: a.left.max(b.left), top: a.top.max(b.top), right: a.right.min(b.right), bottom: a.bottom.min(b.bottom) };
    if r.right <= r.left || r.bottom <= r.top { RECT::default() } else { r }
}

/// (bounds, work area, scale) of the monitor under `p`.
pub fn monitor_at(p: POINT) -> (RECT, RECT, f32) {
    unsafe {
        let m = MonitorFromPoint(p, MONITOR_DEFAULTTONEAREST);
        let mut i = MONITORINFO { cbSize: std::mem::size_of::<MONITORINFO>() as u32, ..Default::default() };
        let _ = GetMonitorInfoW(m, &mut i);
        let (mut x, mut y) = (96u32, 96u32);
        let _ = windows::Win32::UI::HiDpi::GetDpiForMonitor(m, windows::Win32::UI::HiDpi::MDT_EFFECTIVE_DPI, &mut x, &mut y);
        (i.rcMonitor, i.rcWork, x as f32 / 96.0)
    }
}
pub fn primary() -> (RECT, RECT, f32) {
    monitor_at(POINT { x: 0, y: 0 })
}
pub fn cursor() -> POINT {
    crate::sys::cursor_pos()
}

pub fn grab(r: RECT) -> Option<Pic> {
    let (w, h) = (r.right - r.left, r.bottom - r.top);
    if w < 1 || h < 1 {
        return None;
    }
    unsafe {
        let sdc = GetDC(None);
        let mdc = CreateCompatibleDC(Some(sdc));
        let mut bi = BITMAPINFO::default();
        bi.bmiHeader = BITMAPINFOHEADER { biSize: 40, biWidth: w, biHeight: -h, biPlanes: 1, biBitCount: 32, ..Default::default() };
        let mut bits: *mut std::ffi::c_void = std::ptr::null_mut();
        let out = CreateDIBSection(Some(sdc), &bi, DIB_RGB_COLORS, &mut bits, None, 0).ok().and_then(|bmp| {
            let old = SelectObject(mdc, bmp.into());
            let ok = BitBlt(mdc, 0, 0, w, h, Some(sdc), r.left, r.top, SRCCOPY | CAPTUREBLT).is_ok();
            let _ = GdiFlush();
            let px = ok.then(|| {
                let mut v = std::slice::from_raw_parts(bits as *const u8, (w * h * 4) as usize).to_vec();
                v.chunks_exact_mut(4).for_each(|p| p[3] = 255);
                v
            });
            SelectObject(mdc, old);
            let _ = DeleteObject(bmp.into());
            px.map(|px| Pic { w, h, px })
        });
        let _ = DeleteDC(mdc);
        ReleaseDC(None, sdc);
        out
    }
}

// ---------- countdown ----------

struct Wait {
    due: Instant,
    settle: bool,
    kind: ShotKind,
    save: bool,
    rect: RECT,
}
thread_local! { static WAIT: RefCell<Option<Wait>> = RefCell::new(None); }
pub const T_WAIT: usize = 1300;

/// Seconds left of a delayed shot (0: none).
pub fn countdown_left() -> i32 {
    WAIT.with(|w| w.borrow().as_ref().map(|w| w.due.saturating_duration_since(Instant::now()).as_secs_f32().ceil() as i32).unwrap_or(0))
}
pub fn cancel_countdown() {
    WAIT.with(|w| *w.borrow_mut() = None);
    unsafe {
        let _ = KillTimer(Some(super::msg()), T_WAIT);
    }
}

pub fn take(kind: ShotKind, delay_s: i32, save: bool) {
    take_rect(kind, delay_s, save, RECT::default())
}
pub fn take_rect(mut kind: ShotKind, delay_s: i32, save: bool, mut rect: RECT) {
    if picker::open() {
        return;
    }
    cancel_countdown();
    popup::close(); // the previous popup must not be in the new picture
    if kind == ShotKind::Repeat {
        rect = last_region().map(|r| intersect(r, virtual_screen())).unwrap_or_default();
        kind = if rect.right == rect.left { ShotKind::Region } else { ShotKind::Rect };
    }
    if delay_s <= 0 {
        run(kind, save, rect);
        return;
    }
    WAIT.with(|w| *w.borrow_mut() = Some(Wait { due: Instant::now() + Duration::from_secs(delay_s as u64), settle: false, kind, save, rect }));
    unsafe {
        SetTimer(Some(super::msg()), T_WAIT, 100, None);
    }
}

pub fn wait_tick() {
    let go = WAIT.with(|w| {
        let mut w = w.borrow_mut();
        let Some(x) = w.as_mut() else { return None };
        if !x.settle {
            if Instant::now() >= x.due {
                x.settle = true;
                unsafe {
                    SetTimer(Some(super::msg()), T_WAIT, 400, None); // let the countdown leave the screen
                }
            }
            return None;
        }
        Some((x.kind, x.save, x.rect))
    });
    super::redraw_island();
    if let Some((k, s, r)) = go {
        cancel_countdown();
        run(k, s, r);
    }
}

fn fail(why: &str) {
    log(&format!("Screenshot: {}", why));
    super::toast(&format!("Screenshot failed: {}", why));
}

fn run(kind: ShotKind, save: bool, rect: RECT) {
    let all = virtual_screen();
    let area = match kind {
        ShotKind::Monitor => monitor_at(cursor()).0,
        ShotKind::Rect => intersect(rect, all),
        _ => all,
    };
    if area.right <= area.left {
        return;
    }
    let Some(pic) = grab(area) else { return fail("the screen could not be read") };
    if kind == ShotKind::Region || kind == ShotKind::Window {
        picker::show(pic, all, kind == ShotKind::Window, save);
        return;
    }
    finish(pic, save, area);
}

/// The picker's answer: `picked` in the frozen picture's coordinates.
pub fn picked(frozen: &Pic, all: RECT, picked: RECT, windows: bool, save: bool) {
    let p = intersect(picked, RECT { left: 0, top: 0, right: frozen.w, bottom: frozen.h });
    if p.right - p.left <= 2 || p.bottom - p.top <= 2 {
        return;
    }
    let on = RECT { left: p.left + all.left, top: p.top + all.top, right: p.right + all.left, bottom: p.bottom + all.top };
    if !windows {
        set_last_region(on);
    }
    finish(frozen.crop(p), save, on);
}

fn finish(pic: Pic, save: bool, area: RECT) {
    let pic = Arc::new(pic);
    let copied = util::copy(Some((pic.w, pic.h, &pic.px)), &[]);
    let mut shot = Shot { image: pic.clone(), path: None, area };
    if save {
        let path = new_file(Kind::Shots.resolve());
        let shared = Arc::new(Mutex::new(path.clone()));
        shot.path = Some(shared.clone());
        save_png(pic, path, shared);
    }
    if !copied && !save {
        super::toast("Clipboard is busy");
    }
    super::on_shot(shot);
}

static PENDING: Mutex<Option<HashSet<PathBuf>>> = Mutex::new(None);
static SAVED: Condvar = Condvar::new();
fn pending(p: &PathBuf) -> bool {
    PENDING.lock().unwrap().as_ref().map(|s| s.contains(p)).unwrap_or(false)
}

/// An unused "Screenshot <time>.png" in `dir` (MacDock's folder when `dir` can't be made).
pub fn new_file(mut dir: PathBuf) -> PathBuf {
    if let Err(e) = std::fs::create_dir_all(&dir) {
        log(&format!("Screenshot folder: {}", e));
        dir = crate::util::data_dir().join("Screenshots");
        let _ = std::fs::create_dir_all(&dir);
    }
    let stem = format!("Screenshot {}", util::stamp("."));
    let mut p = dir.join(format!("{}.png", stem));
    let mut i = 2;
    while p.exists() || pending(&p) {
        p = dir.join(format!("{} {}.png", stem, i));
        i += 1;
    }
    p
}

/// Any thread. The file appears under its final name only when complete.
pub fn write_png(pic: &Pic, path: &PathBuf) -> Result<(), String> {
    let tmp = PathBuf::from(format!("{}.tmp", path.display()));
    crate::gfx::init();
    unsafe {
        let mut img: *mut GpBitmap = std::ptr::null_mut();
        // 32bppRGB: screen pixels carry no alpha
        if GdipCreateBitmapFromScan0(pic.w, pic.h, pic.w * 4, 0x00022009, Some(pic.px.as_ptr()), &mut img) != Status(0) || img.is_null() {
            return Err("no picture".into());
        }
        let png = GUID::from_u128(0x557cf406_1a04_11d3_9a73_0000f81ef32e);
        let w = wide(&tmp.to_string_lossy());
        let st = GdipSaveImageToFile(img as *mut GpImage, PCWSTR(w.as_ptr()), &png, std::ptr::null());
        GdipDisposeImage(img as *mut GpImage);
        if st != Status(0) {
            let _ = std::fs::remove_file(&tmp);
            return Err(format!("GDI+ status {}", st.0));
        }
    }
    std::fs::rename(&tmp, path).map_err(|e| e.to_string())
}

/// PNG encoding happens off the UI thread.
fn save_png(pic: Arc<Pic>, path: PathBuf, shared: Arc<Mutex<PathBuf>>) {
    PENDING.lock().unwrap().get_or_insert_with(HashSet::new).insert(path.clone());
    let fallback = Kind::Shots.fallback();
    std::thread::spawn(move || {
        if let Err(e) = write_png(&pic, &path) {
            log(&format!("Screenshot save to {}: {}", path.display(), e));
            let other = new_file(fallback);
            match write_png(&pic, &other) {
                Ok(()) => {
                    *shared.lock().unwrap() = other;
                    super::toast("That folder is blocked: screenshot saved in MacDock's folder");
                }
                Err(e) => super::toast(&format!("Screenshot failed: {}", e)),
            }
        }
        if let Some(s) = PENDING.lock().unwrap().as_mut() {
            s.remove(&path);
        }
        SAVED.notify_all();
        util::post(Ev::Redraw);
    });
}

/// For open and drag-out right after a capture: blocks until the file is on disk (5 s at most).
pub fn wait_saved(path: &PathBuf) -> bool {
    let g = PENDING.lock().unwrap();
    let _ = SAVED.wait_timeout_while(g, Duration::from_secs(5), |s| s.as_ref().map(|s| s.contains(path)).unwrap_or(false));
    path.exists()
}

// ---------- recording ----------

enum Rec {
    GameBar(std::time::SystemTime),
    Ffmpeg(Arc<AtomicBool>, Option<std::process::ChildStdin>, Arc<AtomicBool>),
}
static REC: Mutex<Option<(Rec, Instant)>> = Mutex::new(None);

pub fn recording() -> bool {
    match REC.lock().unwrap().as_ref() {
        Some((Rec::Ffmpeg(_, _, dead), _)) => !dead.load(Ordering::Relaxed),
        Some(_) => true,
        None => false,
    }
}
pub fn rec_seconds() -> u64 {
    if !recording() {
        return 0;
    }
    REC.lock().unwrap().as_ref().map(|r| r.1.elapsed().as_secs()).unwrap_or(0)
}

pub fn find_ffmpeg() -> Option<PathBuf> {
    std::env::var("PATH").unwrap_or_default().split(';').map(|d| std::path::Path::new(d.trim()).join("ffmpeg.exe")).find(|p| p.exists())
}

fn win_alt_r() {
    let mk = |vk: VIRTUAL_KEY, up: bool| INPUT { r#type: INPUT_KEYBOARD, Anonymous: INPUT_0 { ki: KEYBDINPUT { wVk: vk, dwFlags: if up { KEYEVENTF_KEYUP } else { KEYBD_EVENT_FLAGS(0) }, ..Default::default() } } };
    let k = [VK_LWIN, VK_MENU, VK_R];
    let v: Vec<INPUT> = k.iter().map(|&k| mk(k, false)).chain(k.iter().rev().map(|&k| mk(k, true))).collect();
    unsafe {
        SendInput(&v, std::mem::size_of::<INPUT>() as i32);
    }
}

pub fn toggle_record() {
    use std::io::Write;
    use std::os::windows::process::CommandExt;
    popup::close();
    let live = recording();
    let old = REC.lock().unwrap().take();
    match old {
        Some((Rec::GameBar(since), _)) => {
            win_alt_r();
            show_gamebar_file(since);
        }
        Some((Rec::Ffmpeg(stop, stdin, _), _)) if live => {
            stop.store(true, Ordering::SeqCst);
            if let Some(mut s) = stdin {
                let _ = s.write_all(b"q");
                let _ = s.flush();
            }
        }
        _ => match find_ffmpeg() {
            None => {
                *REC.lock().unwrap() = Some((Rec::GameBar(std::time::SystemTime::now()), Instant::now()));
                win_alt_r();
                super::toast("Recording with Game Bar");
            }
            Some(ff) => {
                let path = Kind::Records.resolve().join(format!("Screen Recording {}.mp4", util::stamp("")));
                let child = std::process::Command::new(ff)
                    .args(["-y", "-f", "gdigrab", "-framerate", "30", "-i", "desktop", "-c:v", "libx264", "-preset", "ultrafast", "-pix_fmt", "yuv420p"])
                    .arg(&path)
                    .stdin(std::process::Stdio::piped())
                    .creation_flags(0x0800_0000)
                    .spawn();
                match child {
                    Err(e) => super::toast(&format!("Recording failed: {}", e)),
                    Ok(mut c) => {
                        let (stop, dead) = (Arc::new(AtomicBool::new(false)), Arc::new(AtomicBool::new(false)));
                        *REC.lock().unwrap() = Some((Rec::Ffmpeg(stop.clone(), c.stdin.take(), dead.clone()), Instant::now()));
                        std::thread::spawn(move || {
                            let mut asked: Option<Instant> = None;
                            while let Ok(None) = c.try_wait() {
                                if stop.load(Ordering::SeqCst) {
                                    // our own ffmpeg only, if it ignores "q" for 8 s
                                    if asked.get_or_insert_with(Instant::now).elapsed() > Duration::from_secs(8) {
                                        let _ = c.kill();
                                    }
                                }
                                std::thread::sleep(Duration::from_millis(100));
                            }
                            dead.store(true, Ordering::Relaxed);
                            if stop.load(Ordering::SeqCst) {
                                util::post(Ev::Recorded(path));
                            } else {
                                util::post(Ev::Redraw);
                            }
                        });
                        super::toast("Recording started");
                    }
                }
            }
        },
    }
    super::sync_recording();
}

/// Game Bar doesn't say where it saved: take the new mp4 in Videos\Captures once it stops growing.
fn show_gamebar_file(since: std::time::SystemTime) {
    let dir = util::videos().join("Captures");
    std::thread::spawn(move || {
        let mut size = u64::MAX;
        for _ in 0..20 {
            std::thread::sleep(Duration::from_secs(1));
            let newest = std::fs::read_dir(&dir)
                .into_iter()
                .flatten()
                .flatten()
                .filter(|f| f.path().extension().map(|x| x.eq_ignore_ascii_case("mp4")).unwrap_or(false))
                .filter_map(|f| f.metadata().ok().and_then(|m| Some((m.modified().ok()?, m.len(), f.path()))))
                .filter(|f| f.0 >= since)
                .max_by_key(|f| f.0);
            if let Some((_, len, p)) = newest {
                if len > 0 && len == size {
                    util::post(Ev::Recorded(p));
                    return;
                }
                size = len;
            }
        }
    });
}
