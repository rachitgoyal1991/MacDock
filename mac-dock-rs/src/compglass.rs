//! GPU glass for the dock pill (technique from the Muelle dock): one click-through window drawn by the Windows
//! compositor. A host-backdrop brush (live blur of what is behind) plus a tint, clipped to a rounded rectangle.
//! Moving or resizing the pill per frame only changes visual properties on the GPU: no window moves, no CPU
//! drawing. Replaces the stack of 11 acrylic windows (`win::Glass`) whose per-frame DeferWindowPos cost ~12 ms.
//! Any failure (Windows 10 before 1903, compositor errors) leaves the caller on `win::Glass`.
use crate::util::*;
use windows::core::{w, Interface};
use windows_numerics::{Vector2, Vector3};
use windows::Win32::Foundation::*;
use windows::Win32::Graphics::Dwm::{DwmSetWindowAttribute, DWMWINDOWATTRIBUTE};
use windows::Win32::System::LibraryLoader::GetModuleHandleW;
use windows::Win32::System::WinRT::Composition::ICompositorDesktopInterop;
use windows::Win32::System::WinRT::{CreateDispatcherQueueController, DispatcherQueueOptions, DQTAT_COM_NONE, DQTYPE_THREAD_CURRENT};
use windows::Win32::UI::WindowsAndMessaging::*;
use windows::UI::Color;
use windows::UI::Composition::Desktop::DesktopWindowTarget;
use windows::UI::Composition::*;

thread_local! {
    static QUEUE: std::cell::RefCell<Option<windows::System::DispatcherQueueController>> = const { std::cell::RefCell::new(None) };
    static COMP: std::cell::RefCell<Option<Compositor>> = const { std::cell::RefCell::new(None) };
}

/// The UI thread's compositor (created once, with the dispatcher queue it needs).
pub fn compositor() -> Option<Compositor> {
    COMP.with(|c| {
        if c.borrow().is_none() {
            QUEUE.with(|q| {
                if q.borrow().is_none() {
                    let opts = DispatcherQueueOptions { dwSize: std::mem::size_of::<DispatcherQueueOptions>() as u32, threadType: DQTYPE_THREAD_CURRENT, apartmentType: DQTAT_COM_NONE };
                    match unsafe { CreateDispatcherQueueController(opts) } {
                        Ok(ctl) => *q.borrow_mut() = Some(ctl),
                        Err(e) => log(&format!("compositor: dispatcher queue failed {:?}", e)),
                    }
                }
            });
            match Compositor::new() {
                Ok(comp) => *c.borrow_mut() = Some(comp),
                Err(e) => log(&format!("compositor: create failed {:?}", e)),
            }
        }
        c.borrow().clone()
    })
}

pub fn color(argb: u32) -> Color {
    Color { A: (argb >> 24) as u8, R: (argb >> 16) as u8, G: (argb >> 8) as u8, B: argb as u8 }
}

pub struct CompGlass {
    pub hwnd: HWND,
    _target: DesktopWindowTarget,
    comp: Compositor,
    /// Liquid-glass sheen/rim over the blur (nine-grid: stretches horizontally without repainting).
    sheen: SpriteVisual,
    pub sheen_key: (i32, i32, bool, u8),
    /// Icons, running dots and separators, drawn by the GPU (None: the CPU path draws them into the dock window).
    pub icons: Option<IconLayer>,
    shape: ContainerVisual,
    geo: CompositionRoundedRectangleGeometry,
    tint: CompositionColorBrush,
    blur: SpriteVisual,
    win: (i32, i32, i32, i32),
    pill: (f32, f32, f32, f32, f32),
    shown: bool,
}

impl CompGlass {
    /// `tint` is 0xAARRGGBB.
    pub fn new(tint: u32) -> Option<CompGlass> {
        match Self::build(tint) {
            Ok(g) => Some(g),
            Err(e) => {
                log(&format!("compositor glass unavailable, using acrylic windows: {:?}", e));
                None
            }
        }
    }

    fn build(tint: u32) -> windows::core::Result<CompGlass> {
        let comp = compositor().ok_or_else(|| windows::core::Error::from(E_FAIL))?;
        let hwnd = unsafe {
            let hi = GetModuleHandleW(None)?;
            // Click-through (transparent + layered) and never activated: input stays on the dock window above it.
            let ex = WS_EX_TOOLWINDOW | WS_EX_TOPMOST | WS_EX_NOACTIVATE | WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_NOREDIRECTIONBITMAP;
            let h = CreateWindowExW(ex, w!("MacDockRsWnd"), w!("MacDockGlass"), WS_POPUP, 0, 0, 1, 1, None, None, Some(hi.into()), None)?;
            SetWindowLongPtrW(h, GWLP_USERDATA, crate::ID_PILL);
            // Without this the host backdrop brush renders black (Windows 11; Windows 10 ignores it).
            let on: windows::core::BOOL = true.into();
            let _ = DwmSetWindowAttribute(h, DWMWINDOWATTRIBUTE(17), &on as *const _ as *const _, 4);
            h
        };
        let target = unsafe { comp.cast::<ICompositorDesktopInterop>()?.CreateDesktopWindowTarget(hwnd, true)? };
        let root = comp.CreateContainerVisual()?;
        root.SetRelativeSizeAdjustment(Vector2 { X: 1.0, Y: 1.0 })?;
        target.SetRoot(&root)?;
        let shape = comp.CreateContainerVisual()?;
        let geo = comp.CreateRoundedRectangleGeometry()?;
        shape.SetClip(&comp.CreateGeometricClipWithGeometry(&geo)?)?;
        let blur = comp.CreateSpriteVisual()?;
        blur.SetRelativeSizeAdjustment(Vector2 { X: 1.0, Y: 1.0 })?;
        blur.SetBrush(&comp.CreateHostBackdropBrush()?)?;
        let tint_brush = comp.CreateColorBrushWithColor(color(tint))?;
        let fill = comp.CreateSpriteVisual()?;
        fill.SetRelativeSizeAdjustment(Vector2 { X: 1.0, Y: 1.0 })?;
        fill.SetBrush(&tint_brush)?;
        shape.Children()?.InsertAtTop(&blur)?;
        shape.Children()?.InsertAtTop(&fill)?;
        root.Children()?.InsertAtTop(&shape)?;
        let sheen = comp.CreateSpriteVisual()?;
        root.Children()?.InsertAtTop(&sheen)?;
        let icons = match IconLayer::new(&comp, &root) {
            Ok(l) => Some(l),
            Err(e) => {
                log(&format!("GPU icon layer unavailable, icons stay on the CPU path: {:?}", e));
                None
            }
        };
        log(&format!("compositor glass ready (GPU blur, no per-frame window moves; GPU icons {})", if icons.is_some() { "on" } else { "off" }));
        Ok(CompGlass { hwnd, _target: target, comp: comp.clone(), sheen, sheen_key: (0, 0, false, 255), icons, shape, geo, tint: tint_brush, blur, win: (0, 0, 0, 0), pill: (0.0, 0.0, 0.0, 0.0, 0.0), shown: false })
    }

    pub fn set_tint(&mut self, tint: u32) {
        let _ = self.tint.SetColor(color(tint));
    }
    pub fn set_blur(&self, on: bool) {
        let _ = self.blur.SetIsVisible(on);
    }

    pub fn hide(&mut self) {
        crate::win::hide(self.hwnd);
        self.shown = false;
    }

    /// The glass window covers the dock window `(x, y, w, h)` exactly, directly below `above`; the pill is
    /// `(px, py, pw, ph)` in that window's coordinates with corner radius `r`. Only changed values are sent.
    pub fn place(&mut self, win: (i32, i32, i32, i32), pill: (f32, f32, f32, f32), r: f32, above: HWND) {
        if !self.shown || self.win != win {
            unsafe {
                let flags = SWP_NOACTIVATE | SWP_SHOWWINDOW | SWP_NOCOPYBITS;
                let _ = SetWindowPos(self.hwnd, Some(above), win.0, win.1, win.2.max(1), win.3.max(1), flags);
            }
            self.win = win;
            self.shown = true;
        }
        let p = (pill.0, pill.1, pill.2.max(1.0), pill.3.max(1.0), r);
        if p == self.pill {
            return;
        }
        let _ = self.shape.SetOffset(Vector3 { X: p.0, Y: p.1, Z: 0.0 });
        let _ = self.shape.SetSize(Vector2 { X: p.2, Y: p.3 });
        let _ = self.geo.SetSize(Vector2 { X: p.2, Y: p.3 });
        let _ = self.geo.SetCornerRadius(Vector2 { X: r, Y: r });
        self.pill = p;
    }

    /// The pill's sheen and rim: `img` is drawn once at width `2*inset + 8` and the pill height; a nine-grid brush keeps
    /// the `inset`-wide ends and stretches the middle to any pill width.
    pub fn set_sheen(&mut self, key: (i32, i32, bool, u8), img: &crate::gfx::Img, inset: f32) {
        if self.sheen_key == key {
            return;
        }
        let Some(layer) = self.icons.as_ref() else { return };
        let (w, h, px) = img.pixels();
        let Ok(src) = layer.gpu.brush_from(w as u32, h as u32, px, w as u32, h as u32) else { return };
        let ok = (|| -> windows::core::Result<()> {
            let nine = self.comp.CreateNineGridBrush()?;
            nine.SetSource(&src)?;
            nine.SetInsetsWithValues(inset, 0.0, inset, 0.0)?;
            self.sheen.SetBrush(&nine)?;
            Ok(())
        })();
        if ok.is_ok() {
            self.sheen_key = key;
        }
    }
    pub fn place_sheen(&mut self, x: f32, y: f32, w: f32, h: f32, visible: bool) {
        let _ = self.sheen.SetOffset(Vector3 { X: x, Y: y, Z: 0.0 });
        let _ = self.sheen.SetSize(Vector2 { X: if visible { w } else { 0.0 }, Y: h });
    }

    /// Re-stack below the dock on the next `place` (z-order may have changed).
    pub fn invalidate(&mut self) {
        self.shown = false;
    }
}

// ---------------------------------------------------------------------------------------------------------------
// GPU icons. Each icon image is uploaded once into two compositor surfaces (Direct2D high-quality downscale from the
// full-resolution pixels): one at the resting size, pixel-exact and sharp, and one at the largest magnified size.
// Per frame only sprite offsets, sizes and opacities change, so hover magnification costs almost no CPU time and
// runs at the monitor's refresh rate. Hardware Direct3D device, WARP (software) fallback.

use windows::Foundation::Size;
use windows::Graphics::DirectX::{DirectXAlphaMode, DirectXPixelFormat};
use windows::Win32::Graphics::Direct2D::Common::*;
use windows::Win32::Graphics::Direct2D::*;
use windows::Win32::Graphics::Direct3D::*;
use windows::Win32::Graphics::Direct3D11::*;
use windows::Win32::Graphics::Dxgi::Common::DXGI_FORMAT_B8G8R8A8_UNORM;
use windows::Win32::Graphics::Dxgi::IDXGIDevice;
use windows::Win32::System::WinRT::Composition::{ICompositionDrawingSurfaceInterop, ICompositorInterop};

pub struct Gpu {
    comp: Compositor,
    graphics: CompositionGraphicsDevice,
    _d3d: ID3D11Device,
    _d2d: ID2D1Device,
    pub hardware: bool,
}

impl Gpu {
    pub fn new(comp: &Compositor) -> windows::core::Result<Gpu> {
        unsafe {
            // The compositor (DWM) blends and scales every visual on the graphics card whatever this device is; the
            // device only rasterises each icon surface once. "Let Windows decide" uses WARP for that (as Muelle does):
            // about 55 MB less memory and ~0.5 s faster start than loading the display driver. Choosing a chip in
            // Settings (gpu-choice) uses the hardware device on that chip.
            let choice = crate::app().cfg.os("gpu-choice", "auto");
            let mut hardware = choice != "auto";
            let mut d3d = None;
            let flags = D3D11_CREATE_DEVICE_BGRA_SUPPORT;
            if !hardware || D3D11CreateDevice(None, D3D_DRIVER_TYPE_HARDWARE, HMODULE::default(), flags, None, D3D11_SDK_VERSION, Some(&mut d3d), None, None).is_err() || d3d.is_none() {
                hardware = false;
                D3D11CreateDevice(None, D3D_DRIVER_TYPE_WARP, HMODULE::default(), flags, None, D3D11_SDK_VERSION, Some(&mut d3d), None, None)?;
            }
            let d3d: ID3D11Device = d3d.ok_or_else(|| windows::core::Error::from(E_FAIL))?;
            let dxgi: IDXGIDevice = d3d.cast()?;
            let d2d = D2D1CreateDevice(&dxgi, None)?;
            let graphics = comp.cast::<ICompositorInterop>()?.CreateGraphicsDevice(&d2d)?;
            Ok(Gpu { comp: comp.clone(), graphics, _d3d: d3d, _d2d: d2d, hardware })
        }
    }

    /// `sw` x `sh` premultiplied BGRA pixels drawn into a new `dw` x `dh` surface (high-quality cubic when scaled).
    pub fn brush_from(&self, sw: u32, sh: u32, px: &[u8], dw: u32, dh: u32) -> windows::core::Result<CompositionSurfaceBrush> {
        let (dw, dh) = (dw.max(1), dh.max(1));
        if px.len() < (sw * sh * 4) as usize || sw == 0 || sh == 0 {
            return Err(E_INVALIDARG.into());
        }
        let surface = self.graphics.CreateDrawingSurface(Size { Width: dw as f32, Height: dh as f32 }, DirectXPixelFormat::B8G8R8A8UIntNormalized, DirectXAlphaMode::Premultiplied)?;
        let interop: ICompositionDrawingSurfaceInterop = surface.cast()?;
        unsafe {
            let mut off = POINT::default();
            let dc: ID2D1DeviceContext = interop.BeginDraw(None, &mut off)?;
            dc.SetDpi(96.0, 96.0);
            dc.Clear(Some(&D2D1_COLOR_F { r: 0.0, g: 0.0, b: 0.0, a: 0.0 }));
            let props = D2D1_BITMAP_PROPERTIES1 {
                pixelFormat: D2D1_PIXEL_FORMAT { format: DXGI_FORMAT_B8G8R8A8_UNORM, alphaMode: D2D1_ALPHA_MODE_PREMULTIPLIED },
                dpiX: 96.0,
                dpiY: 96.0,
                bitmapOptions: D2D1_BITMAP_OPTIONS_NONE,
                ..Default::default()
            };
            let drawn = dc.CreateBitmap(D2D_SIZE_U { width: sw, height: sh }, Some(px.as_ptr() as *const _), sw * 4, &props).map(|bmp| {
                let (x, y) = (off.x as f32, off.y as f32);
                let mode = if sw == dw && sh == dh { D2D1_INTERPOLATION_MODE_NEAREST_NEIGHBOR } else { D2D1_INTERPOLATION_MODE_HIGH_QUALITY_CUBIC };
                dc.DrawBitmap(&bmp, Some(&D2D_RECT_F { left: x, top: y, right: x + dw as f32, bottom: y + dh as f32 }), 1.0, mode, None, None);
            });
            interop.EndDraw()?;
            drawn?;
        }
        let b = self.comp.CreateSurfaceBrushWithSurface(&surface)?;
        b.SetStretch(CompositionStretch::Fill)?;
        Ok(b)
    }
}

struct IconSprite {
    visual: SpriteVisual,
    img: usize, // Rc<Img> address the brushes were made from
    small: Option<CompositionSurfaceBrush>,
    big: Option<CompositionSurfaceBrush>,
    on_big: bool,
    small_px: u32,
    seen: bool,
}

/// One frame's worth of icon state, from the dock's layout.
pub struct IconDraw<'a> {
    pub key: &'a str,
    pub img: Option<&'a std::rc::Rc<crate::gfx::Img>>,
    pub x: f32,
    pub y: f32,
    pub size: f32,
    pub opacity: f32,
    pub on_top: bool,
}

pub struct IconLayer {
    pub gpu: Gpu,
    comp: Compositor,
    icons: ContainerVisual,
    top: ContainerVisual,
    marks: ContainerVisual,
    sprites: std::collections::HashMap<String, IconSprite>,
    dots: Vec<(SpriteVisual, CompositionColorBrush, CompositionRoundedRectangleGeometry)>,
    lines: Vec<(SpriteVisual, CompositionColorBrush)>,
}

impl IconLayer {
    fn new(comp: &Compositor, root: &ContainerVisual) -> windows::core::Result<IconLayer> {
        let gpu = Gpu::new(comp)?;
        log(&format!("GPU icons: {} Direct3D device", if gpu.hardware { "hardware" } else { "WARP (software)" }));
        let marks = comp.CreateContainerVisual()?;
        let icons = comp.CreateContainerVisual()?;
        let top = comp.CreateContainerVisual()?;
        root.Children()?.InsertAtTop(&marks)?;
        root.Children()?.InsertAtTop(&icons)?;
        root.Children()?.InsertAtTop(&top)?;
        Ok(IconLayer { gpu, comp: comp.clone(), icons, top, marks, sprites: Default::default(), dots: vec![], lines: vec![] })
    }

    /// Places every icon; sprites for keys not in `list` are removed. `rest` is the resting icon size in px and
    /// `big` the largest magnified size (both pick the surface resolution).
    pub fn update(&mut self, list: &[IconDraw], rest: f32, big: f32) {
        for s in self.sprites.values_mut() {
            s.seen = false;
        }
        let rest_px = rest.round().max(8.0) as u32;
        let big_px = big.ceil().max(rest) as u32;
        for d in list {
            if !self.sprites.contains_key(d.key) {
                let Ok(v) = self.comp.CreateSpriteVisual() else { continue };
                let _ = self.icons.Children().and_then(|c| c.InsertAtTop(&v));
                self.sprites.insert(d.key.to_string(), IconSprite { visual: v, img: 0, small: None, big: None, on_big: false, small_px: 0, seen: false });
            }
            let Some(sp) = self.sprites.get_mut(d.key) else { continue };
            sp.seen = true;
            let ptr = d.img.map(|r| std::rc::Rc::as_ptr(r) as usize).unwrap_or(0);
            if ptr != sp.img || sp.small_px != rest_px {
                sp.img = ptr;
                sp.small_px = rest_px;
                sp.small = None;
                sp.big = None;
                sp.on_big = false;
                if let Some(img) = d.img {
                    let (w, h, px) = img.pixels();
                    sp.small = self.gpu.brush_from(w as u32, h as u32, px, rest_px, rest_px).ok();
                    if big_px > rest_px + 2 {
                        sp.big = self.gpu.brush_from(w as u32, h as u32, px, big_px, big_px).ok();
                    }
                }
                let _ = match &sp.small {
                    Some(b) => sp.visual.SetBrush(b),
                    None => sp.visual.SetBrush(None::<&CompositionBrush>),
                };
            }
            // sharp 1:1 surface at rest, the large one once magnified
            let want_big = sp.big.is_some() && d.size > rest * 1.06;
            if want_big != sp.on_big {
                sp.on_big = want_big;
                let b = if want_big { sp.big.as_ref() } else { sp.small.as_ref() };
                if let Some(b) = b {
                    let _ = sp.visual.SetBrush(b);
                }
            }
            let at_rest = (d.size - rest).abs() < 0.5;
            let (x, y, size) = if at_rest { (d.x.round(), d.y.round(), rest.round()) } else { (d.x, d.y, d.size) };
            let _ = sp.visual.SetOffset(Vector3 { X: x, Y: y, Z: 0.0 });
            let _ = sp.visual.SetSize(Vector2 { X: size.max(0.0), Y: size.max(0.0) });
            let _ = sp.visual.SetOpacity(d.opacity.clamp(0.0, 1.0));
            // the dragged icon floats above the others
            let parent = if d.on_top { &self.top } else { &self.icons };
            if let Ok(p) = sp.visual.Parent() {
                if p != *parent {
                    let _ = p.Children().and_then(|c| c.Remove(&sp.visual));
                    let _ = parent.Children().and_then(|c| c.InsertAtTop(&sp.visual));
                }
            }
        }
        let gone: Vec<String> = self.sprites.iter().filter(|(_, s)| !s.seen).map(|(k, _)| k.clone()).collect();
        for k in gone {
            if let Some(s) = self.sprites.remove(&k) {
                if let Ok(p) = s.visual.Parent() {
                    let _ = p.Children().and_then(|c| c.Remove(&s.visual));
                }
            }
        }
    }

    /// Running-app dots: (center x, center y, radius, argb).
    pub fn set_dots(&mut self, dots: &[(f32, f32, f32, u32)]) {
        while self.dots.len() < dots.len() {
            let Ok(v) = self.comp.CreateSpriteVisual() else { return };
            let Ok(b) = self.comp.CreateColorBrush() else { return };
            let Ok(g) = self.comp.CreateRoundedRectangleGeometry() else { return };
            let Ok(clip) = self.comp.CreateGeometricClipWithGeometry(&g) else { return };
            let _ = v.SetBrush(&b);
            let _ = v.SetClip(&clip);
            let _ = self.marks.Children().and_then(|c| c.InsertAtTop(&v));
            self.dots.push((v, b, g));
        }
        for (i, (v, b, g)) in self.dots.iter().enumerate() {
            match dots.get(i) {
                Some(&(cx, cy, r, c)) => {
                    let _ = v.SetOffset(Vector3 { X: cx - r, Y: cy - r, Z: 0.0 });
                    let _ = v.SetSize(Vector2 { X: 2.0 * r, Y: 2.0 * r });
                    let _ = g.SetSize(Vector2 { X: 2.0 * r, Y: 2.0 * r });
                    let _ = g.SetCornerRadius(Vector2 { X: r, Y: r });
                    let _ = b.SetColor(color(c));
                    let _ = v.SetIsVisible(true);
                }
                None => {
                    let _ = v.SetIsVisible(false);
                }
            }
        }
    }

    /// Section separators: (x, y0, y1, width, argb), vertical.
    pub fn set_lines(&mut self, lines: &[(f32, f32, f32, f32, u32)]) {
        while self.lines.len() < lines.len() {
            let Ok(v) = self.comp.CreateSpriteVisual() else { return };
            let Ok(b) = self.comp.CreateColorBrush() else { return };
            let _ = v.SetBrush(&b);
            let _ = self.marks.Children().and_then(|c| c.InsertAtTop(&v));
            self.lines.push((v, b));
        }
        for (i, (v, b)) in self.lines.iter().enumerate() {
            match lines.get(i) {
                Some(&(x, y0, y1, w, c)) => {
                    let _ = v.SetOffset(Vector3 { X: x - w / 2.0, Y: y0, Z: 0.0 });
                    let _ = v.SetSize(Vector2 { X: w, Y: (y1 - y0).max(0.0) });
                    let _ = b.SetColor(color(c));
                    let _ = v.SetIsVisible(true);
                }
                None => {
                    let _ = v.SetIsVisible(false);
                }
            }
        }
    }

    pub fn clear(&mut self) {
        self.update(&[], 48.0, 48.0);
        self.set_dots(&[]);
        self.set_lines(&[]);
    }
}
