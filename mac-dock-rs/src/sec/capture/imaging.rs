//! Image and PDF size reducer and converter (C# ImageTools.cs, PngWriter.cs, PdfPages.cs). Originals are never
//! changed: results are new files with unique names. WebP is left out, as in C#.
use super::flate;
use super::pdf::PdfRewrite;
use super::util::{self, Ev};
use crate::util::{log, wide};
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicUsize, Ordering};
use std::sync::Mutex;
use windows::core::{GUID, PCWSTR};
use windows::Win32::Graphics::GdiPlus::*;
use std::result::Result::Ok;
use windows::Win32::System::Com::StructuredStorage::CreateStreamOnHGlobal;
use windows::Win32::System::Com::{IStream, STATFLAG_NONAME, STATSTG, STREAM_SEEK_SET};

pub const KB_PRESETS: [u32; 5] = [20, 50, 100, 200, 500];
pub const SIZE_PRESETS: [&str; 5] = ["keep", "200x230", "413x531", "140x60", "300x300"];
pub const FORMATS: [&str; 6] = ["jpg", "png", "bmp", "tiff", "gif", "pdf"];
const IMAGE_EXT: [&str; 8] = ["jpg", "jpeg", "jfif", "png", "bmp", "tif", "tiff", "gif"];
const ARGB32: i32 = 0x0026200A;
const RGB24: i32 = 0x00021808;
const BMP: u128 = 0x557cf400_1a04_11d3_9a73_0000f81ef32e;
const JPG: u128 = 0x557cf401_1a04_11d3_9a73_0000f81ef32e;
const GIF: u128 = 0x557cf402_1a04_11d3_9a73_0000f81ef32e;
const TIF: u128 = 0x557cf405_1a04_11d3_9a73_0000f81ef32e;

fn ext(p: &str) -> String {
    p.rfind('.').map(|i| p[i + 1..].to_ascii_lowercase()).unwrap_or_default()
}
pub fn is_pdf(p: &str) -> bool {
    ext(p) == "pdf"
}
pub fn is_image(p: &str) -> bool {
    IMAGE_EXT.contains(&ext(p).as_str())
}
fn accepted(p: &str) -> bool {
    is_image(p) || is_pdf(p)
}
pub fn accepts(files: &[String]) -> bool {
    !files.is_empty() && files.iter().all(|f| accepted(f))
}

// ---------- settings (UI thread) ----------

pub fn target_kb() -> u32 {
    util::os("img-kb", "50").parse().ok().filter(|v| *v > 0).unwrap_or(50)
}
pub fn parse_size(s: &str) -> Option<(i32, i32)> {
    let s = s.to_lowercase().replace('×', "x");
    let (a, b) = s.split_once('x')?;
    let (w, h): (i32, i32) = (a.trim().parse().ok()?, b.trim().parse().ok()?);
    ((8..=10000).contains(&w) && (8..=10000).contains(&h)).then_some((w, h))
}
pub fn pixel_size() -> String {
    let s = util::os("img-size", "keep");
    if parse_size(&s).is_some() { s } else { "keep".into() }
}
pub fn crop() -> bool {
    util::os("img-fit", "fit") == "crop"
}
pub fn format() -> String {
    let s = util::os("img-format", "jpg");
    if FORMATS.contains(&s.as_str()) { s } else { "jpg".into() }
}
pub fn a4() -> bool {
    util::on("img-a4", true)
}
/// None: next to the original.
pub fn out_dir() -> Option<PathBuf> {
    util::opt("img-dir").map(PathBuf::from).filter(|p| p.is_dir())
}
pub fn size_label(s: &str) -> String {
    match s {
        "keep" => "Original size".into(),
        "200x230" => "Photo 200×230".into(),
        "413x531" => "35×45 mm".into(),
        "140x60" => "Sign 140×60".into(),
        _ => s.replace('x', "×"),
    }
}
pub fn size_text(n: u64) -> String {
    if n >= 1024 * 1024 {
        format!("{:.1} MB", n as f64 / 1048576.0)
    } else {
        let v = format!("{:.1}", n as f64 / 1024.0);
        format!("{} KB", v.trim_end_matches(".0"))
    }
}

// ---------- GDI+ pictures ----------

pub struct Bmp(*mut GpBitmap);
impl Drop for Bmp {
    fn drop(&mut self) {
        unsafe {
            GdipDisposeImage(self.0 as *mut GpImage);
        }
    }
}
impl Bmp {
    pub fn new(w: i32, h: i32, fmt: i32) -> Result<Bmp, String> {
        crate::gfx::init();
        let mut b = std::ptr::null_mut();
        unsafe {
            if GdipCreateBitmapFromScan0(w, h, 0, fmt, None, &mut b) != Status(0) || b.is_null() {
                return Err("The picture is too large".into());
            }
        }
        Ok(Bmp(b))
    }
    pub fn size(&self) -> (i32, i32) {
        let (mut w, mut h) = (0u32, 0u32);
        unsafe {
            GdipGetImageWidth(self.0 as *mut GpImage, &mut w);
            GdipGetImageHeight(self.0 as *mut GpImage, &mut h);
        }
        (w as i32, h as i32)
    }
    fn dpi(&self) -> (f32, f32) {
        let (mut x, mut y) = (0.0, 0.0);
        unsafe {
            GdipGetImageHorizontalResolution(self.0 as *mut GpImage, &mut x);
            GdipGetImageVerticalResolution(self.0 as *mut GpImage, &mut y);
        }
        (x, y)
    }
    /// Locked pixels in `fmt` (ARGB32 = B,G,R,A bytes; RGB24 = B,G,R).
    fn with_bits(&self, fmt: i32, write: bool, f: impl FnOnce(*mut u8, isize, i32, i32)) -> Result<(), String> {
        let (w, h) = self.size();
        let r = Rect { X: 0, Y: 0, Width: w, Height: h };
        let mut d = BitmapData::default();
        unsafe {
            let mode = if write { ImageLockModeWrite } else { ImageLockModeRead };
            if GdipBitmapLockBits(self.0, &r, mode.0 as u32, fmt, &mut d) != Status(0) {
                return Err("Can't read the picture".into());
            }
            f(d.Scan0 as *mut u8, d.Stride as isize, w, h);
            GdipBitmapUnlockBits(self.0, &mut d);
        }
        Ok(())
    }
    /// A 24-bit picture from tightly packed 8-bit samples (`channels` 1 = gray, 3 = RGB).
    pub fn from_samples(w: i32, h: i32, channels: usize, raw: &[u8]) -> Result<Bmp, String> {
        let b = Bmp::new(w, h, RGB24)?;
        b.with_bits(RGB24, true, |p, stride, w, h| unsafe {
            for y in 0..h as isize {
                for x in 0..w as isize {
                    let i = (y * w as isize + x) as usize * channels;
                    let d = p.offset(y * stride + x * 3);
                    *d = raw[i + if channels == 3 { 2 } else { 0 }];
                    *d.add(1) = raw[i + if channels == 3 { 1 } else { 0 }];
                    *d.add(2) = raw[i];
                }
            }
        })?;
        Ok(b)
    }
    /// Encoded bytes -> pictures (all TIFF pages when `all`), with the camera's rotation applied.
    pub fn decode(data: &[u8], all: bool) -> Result<Vec<Bmp>, String> {
        crate::gfx::init();
        let err = |_| "Can't read this picture".to_string();
        unsafe {
            let st = stream(data).map_err(err)?;
            let mut img: *mut GpBitmap = std::ptr::null_mut();
            if GdipCreateBitmapFromStream(&st, &mut img) != Status(0) || img.is_null() {
                return Err("Can't read this picture".into());
            }
            let src = Bmp(img);
            let page = GUID::from_u128(0x7462dc86_6180_4c7e_8e3f_ee7333a7a483);
            let tiff = data.starts_with(b"II*\0") || data.starts_with(b"MM\0*");
            let mut n = 1u32;
            if all && tiff {
                GdipImageGetFrameCount(img as *mut GpImage, &page, &mut n);
            }
            let turn = orientation(img as *mut GpImage);
            let mut out = vec![];
            for i in 0..n.max(1) {
                if all && tiff {
                    GdipImageSelectActiveFrame(img as *mut GpImage, &page, i);
                }
                let (w, h) = src.size();
                let copy = Bmp::new(w, h, ARGB32)?;
                copy.draw(&src, (0.0, 0.0, w as f32, h as f32), false)?;
                let (dx, dy) = src.dpi();
                if dx > 1.0 && dy > 1.0 {
                    GdipBitmapSetResolution(copy.0, dx, dy);
                }
                if turn != 0 {
                    GdipImageRotateFlip(copy.0 as *mut GpImage, RotateFlipType(turn));
                }
                out.push(copy);
            }
            drop(src);
            drop(st);
            Ok(out)
        }
    }
    fn draw(&self, src: &Bmp, dst: (f32, f32, f32, f32), smooth: bool) -> Result<(), String> {
        let (sw, sh) = src.size();
        unsafe {
            let mut g = std::ptr::null_mut();
            if GdipGetImageGraphicsContext(self.0 as *mut GpImage, &mut g) != Status(0) {
                return Err("Can't draw the picture".into());
            }
            let mut ia = std::ptr::null_mut();
            GdipCreateImageAttributes(&mut ia);
            if smooth {
                GdipSetSmoothingMode(g, SmoothingModeHighQuality);
                GdipSetCompositingQuality(g, CompositingQualityHighQuality);
                GdipSetInterpolationMode(g, InterpolationModeHighQualityBicubic);
                GdipSetImageAttributesWrapMode(ia, WrapModeTileFlipXY, 0, false); // no pale border
            } else {
                GdipSetInterpolationMode(g, InterpolationModeNearestNeighbor);
            }
            GdipSetPixelOffsetMode(g, PixelOffsetModeHighQuality);
            let st = GdipDrawImageRectRect(g, src.0 as *mut GpImage, dst.0, dst.1, dst.2, dst.3, 0.0, 0.0, sw as f32, sh as f32, UnitPixel, ia, 0, std::ptr::null_mut());
            GdipDisposeImageAttributes(ia);
            GdipDeleteGraphics(g);
            if st != Status(0) {
                return Err(format!("Can't draw the picture (GDI+ {})", st.0));
            }
        }
        Ok(())
    }
    /// A copy at exactly w x h: crop fills and trims the edges, otherwise the whole picture fits inside.
    pub fn scaled(&self, w: i32, h: i32, crop: bool, fmt: i32) -> Result<Bmp, String> {
        let b = Bmp::new(w, h, fmt)?;
        let (sw, sh) = self.size();
        unsafe {
            GdipBitmapSetResolution(b.0, 300.0, 300.0);
            let mut g = std::ptr::null_mut();
            GdipGetImageGraphicsContext(b.0 as *mut GpImage, &mut g);
            GdipGraphicsClear(g, if fmt == RGB24 { 0xFFFFFFFF } else { 0 });
            GdipDeleteGraphics(g);
        }
        if (w, h) == (sw, sh) {
            b.draw(self, (0.0, 0.0, w as f32, h as f32), false)?; // not resampled
            return Ok(b);
        }
        let (kx, ky) = (w as f64 / sw as f64, h as f64 / sh as f64);
        let k = if crop { kx.max(ky) } else { kx.min(ky) };
        let (mut dw, mut dh) = ((sw as f64 * k) as f32, (sh as f64 * k) as f32);
        // a rounding gap of under a pixel is stretched, not left white
        if (dw - w as f32).abs() < 1.5 {
            dw = w as f32;
        }
        if (dh - h as f32).abs() < 1.5 {
            dh = h as f32;
        }
        b.draw(self, ((w as f32 - dw) / 2.0, (h as f32 - dh) / 2.0, dw, dh), true)?;
        Ok(b)
    }
    pub fn flatten(&self, w: i32, h: i32, crop: bool) -> Result<Bmp, String> {
        self.scaled(w, h, crop, RGB24)
    }
    fn encode(&self, codec: u128, param: Option<(u128, u32)>) -> Result<Vec<u8>, String> {
        unsafe {
            let st = stream(&[]).map_err(|e| e.to_string())?;
            let mut value = param.map(|p| p.1).unwrap_or(0);
            let params = param.map(|(g, _)| EncoderParameters { Count: 1, Parameter: [EncoderParameter { Guid: GUID::from_u128(g), NumberOfValues: 1, Type: 4, Value: &mut value as *mut u32 as *mut _ }] });
            let clsid = GUID::from_u128(codec);
            let s = GdipSaveImageToStream(self.0 as *mut GpImage, &st, &clsid, params.as_ref().map(|p| p as *const _).unwrap_or(std::ptr::null()));
            if s != Status(0) {
                return Err(format!("Can't write the picture (GDI+ {})", s.0));
            }
            read_stream(&st).map_err(|e| e.to_string())
        }
    }
    /// GDI+ always writes 4:2:0 colour; it offers no setting for 4:4:4.
    pub fn jpeg(&self, quality: u32) -> Result<Vec<u8>, String> {
        self.encode(JPG, Some((0x1d5be4b5_fa4a_452d_9cdd_5db35105e7eb, quality)))
    }
    /// Smallest lossless PNG: indexed when 256 colours or fewer, else RGB / RGBA with per-row filters.
    pub fn png(&self) -> Result<Vec<u8>, String> {
        let (w, h) = self.size();
        let mut px = vec![0u32; (w * h) as usize];
        self.with_bits(ARGB32, false, |p, stride, w, h| unsafe {
            for y in 0..h as isize {
                std::ptr::copy_nonoverlapping(p.offset(y * stride) as *const u32, px.as_mut_ptr().offset(y * w as isize), w as usize);
            }
        })?;
        Ok(encode_png(w as usize, h as usize, &px))
    }
}

fn encode_png(w: usize, h: usize, px: &[u32]) -> Vec<u8> {
    let mut palette = std::collections::HashMap::new();
    let mut order = vec![];
    let (mut alpha, mut indexed) = (false, true);
    for &c in px {
        if c >> 24 != 255 {
            alpha = true;
        }
        if indexed && !palette.contains_key(&c) {
            if palette.len() == 256 {
                indexed = false;
            } else {
                palette.insert(c, palette.len() as u8);
                order.push(c);
            }
        }
    }
    let bpp = if indexed { 1 } else if alpha { 4 } else { 3 };
    let row = w * bpp;
    let mut raw = Vec::with_capacity((row + 1) * h);
    let (mut cur, mut prev, mut best, mut trial) = (vec![0u8; row], vec![0u8; row], vec![0u8; row], vec![0u8; row]);
    for y in 0..h {
        for x in 0..w {
            let c = px[y * w + x];
            if indexed {
                cur[x] = palette[&c];
                continue;
            }
            cur[x * bpp] = (c >> 16) as u8;
            cur[x * bpp + 1] = (c >> 8) as u8;
            cur[x * bpp + 2] = c as u8;
            if alpha {
                cur[x * bpp + 3] = (c >> 24) as u8;
            }
        }
        let mut filter = 0u8;
        if indexed {
            best.copy_from_slice(&cur);
        } else {
            let mut score = u64::MAX;
            for f in 0..5u8 {
                let mut sum = 0u64;
                for i in 0..row {
                    let a = if i >= bpp { cur[i - bpp] as i32 } else { 0 };
                    let up = prev[i] as i32;
                    let c = if i >= bpp { prev[i - bpp] as i32 } else { 0 };
                    let sub = match f {
                        1 => a,
                        2 => up,
                        3 => (a + up) / 2,
                        4 => super::pdf::paeth(a, up, c),
                        _ => 0,
                    };
                    trial[i] = (cur[i] as i32 - sub) as u8;
                    sum += (trial[i] as i8).unsigned_abs() as u64;
                }
                if sum < score {
                    score = sum;
                    filter = f;
                    std::mem::swap(&mut best, &mut trial);
                }
            }
        }
        raw.push(filter);
        raw.extend_from_slice(&best);
        std::mem::swap(&mut prev, &mut cur);
    }
    let mut o = vec![137, 80, 78, 71, 13, 10, 26, 10];
    let mut chunk = |o: &mut Vec<u8>, t: &[u8; 4], d: &[u8]| {
        o.extend((d.len() as u32).to_be_bytes());
        o.extend(t);
        o.extend(d);
        o.extend(flate::crc32(flate::crc32(0, t), d).to_be_bytes());
    };
    let mut head = vec![];
    head.extend((w as u32).to_be_bytes());
    head.extend((h as u32).to_be_bytes());
    head.extend([8, if indexed { 3 } else if alpha { 6 } else { 2 }, 0, 0, 0]);
    chunk(&mut o, b"IHDR", &head);
    if indexed {
        let pal: Vec<u8> = order.iter().flat_map(|&c| [(c >> 16) as u8, (c >> 8) as u8, c as u8]).collect();
        chunk(&mut o, b"PLTE", &pal);
        if alpha {
            let t: Vec<u8> = order.iter().map(|&c| (c >> 24) as u8).collect();
            chunk(&mut o, b"tRNS", &t);
        }
    }
    chunk(&mut o, b"IDAT", &flate::zlib_pack(&raw));
    chunk(&mut o, b"IEND", &[]);
    o
}

unsafe fn stream(data: &[u8]) -> windows::core::Result<IStream> {
    let st = CreateStreamOnHGlobal(Default::default(), true)?;
    if !data.is_empty() {
        st.Write(data.as_ptr() as *const _, data.len() as u32, None).ok()?;
        st.Seek(0, STREAM_SEEK_SET, None)?;
    }
    Ok(st)
}
unsafe fn read_stream(st: &IStream) -> windows::core::Result<Vec<u8>> {
    let mut s = STATSTG::default();
    st.Stat(&mut s, STATFLAG_NONAME)?;
    let mut v = vec![0u8; s.cbSize as usize];
    st.Seek(0, STREAM_SEEK_SET, None)?;
    let mut n = 0u32;
    st.Read(v.as_mut_ptr() as *mut _, v.len() as u32, Some(&mut n)).ok()?;
    v.truncate(n as usize);
    Ok(v)
}

/// RotateFlipType value for the EXIF orientation tag (0 = none).
unsafe fn orientation(img: *mut GpImage) -> i32 {
    let mut size = 0u32;
    if GdipGetPropertyItemSize(img, 0x112, &mut size) != Status(0) || (size as usize) < std::mem::size_of::<PropertyItem>() {
        return 0;
    }
    let mut buf = vec![0u64; size as usize / 8 + 1];
    let p = buf.as_mut_ptr() as *mut PropertyItem;
    if GdipGetPropertyItem(img, 0x112, size, p) != Status(0) || (*p).value.is_null() || (*p).length == 0 {
        return 0;
    }
    match *((*p).value as *const u8) {
        2 => 4, // RotateNoneFlipX
        3 => 2, // Rotate180
        4 => 6, // Rotate180FlipX
        5 => 5, // Rotate90FlipX
        6 => 1, // Rotate90
        7 => 7, // Rotate270FlipX
        8 => 3, // Rotate270
        _ => 0,
    }
}

// ---------- reduce ----------

pub struct Outcome {
    pub path: PathBuf,
    pub before: u64,
    pub after: u64,
    pub quality: u32,
    /// The quality used, for people: "q92", "lossless PNG", "unchanged".
    pub how: String,
    /// Set when quality or resolution had to drop.
    pub notice: Option<String>,
}
const GOOD: u32 = 60; // below this, fewer pixels look better than rougher JPEG
const NOTICE: u32 = 80; // below this the result says quality was lowered

fn sentence(notes: &[String]) -> String {
    let s = notes.join(", ");
    let mut c = s.chars();
    c.next().map(|f| f.to_uppercase().chain(c).collect()).unwrap_or_default()
}

/// name + suffix + ext, then "name-suffix 2.ext"...; create_new means nothing is ever overwritten.
fn write_new(source: &str, out: Option<&Path>, suffix: &str, ext: &str, data: &[u8]) -> Result<PathBuf, String> {
    use std::io::Write;
    let src = Path::new(source);
    let dir = out.map(Path::to_path_buf).or_else(|| src.parent().map(Path::to_path_buf)).unwrap_or_default();
    let stem = format!("{}{}", src.file_stem().unwrap_or_default().to_string_lossy(), suffix);
    for i in 1.. {
        let name = if i == 1 { format!("{}{}", stem, ext) } else { format!("{} {}{}", stem, i, ext) };
        let target = dir.join(name);
        if target.exists() {
            continue;
        }
        match std::fs::OpenOptions::new().write(true).create_new(true).open(&target) {
            Ok(mut f) => {
                if let Err(e) = f.write_all(data) {
                    drop(f);
                    let _ = std::fs::remove_file(&target); // only our own half-written file
                    return Err(e.to_string());
                }
                return Ok(target);
            }
            Err(e) if target.exists() => log(&e.to_string()),
            Err(e) => return Err(e.to_string()),
        }
    }
    unreachable!()
}

fn done(source: &str, out: Option<&Path>, ext: &str, data: Vec<u8>, before: u64, quality: u32, how: &str, notice: Option<String>) -> Result<Outcome, String> {
    let path = write_new(source, out, "-reduced", ext, &data)?;
    Ok(Outcome { path, before, after: data.len() as u64, quality, how: how.into(), notice })
}

/// The same JPEG without EXIF, XMP, comments and thumbnails (the colour profile stays). None when it must be redrawn.
fn strip_jpeg(d: &[u8]) -> Option<Vec<u8>> {
    unsafe {
        let st = stream(d).ok()?;
        let mut img: *mut GpBitmap = std::ptr::null_mut();
        if GdipCreateBitmapFromStream(&st, &mut img) != Status(0) {
            return None;
        }
        let b = Bmp(img);
        if orientation(b.0 as *mut GpImage) != 0 {
            return None;
        }
    }
    let mut o = d[..2].to_vec();
    let mut p = 2;
    while p + 4 <= d.len() && d[p] == 0xFF {
        let m = d[p + 1];
        if m == 0xDA {
            o.extend_from_slice(&d[p..]);
            return Some(o);
        }
        let len = (d[p + 2] as usize) << 8 | d[p + 3] as usize;
        if len < 2 || p + 2 + len > d.len() {
            return None;
        }
        let drop = m == 0xFE || m == 0xE1 || (0xE3..=0xED).contains(&m) || m == 0xEF;
        if !drop {
            o.extend_from_slice(&d[p..p + len + 2]);
        }
        p += len + 2;
    }
    None
}

/// Highest quality (floor..100) that fits; the floor attempt when none does.
fn best_jpeg(b: &Bmp, limit: usize, floor: u32) -> Result<(Vec<u8>, u32), String> {
    let mut best = b.jpeg(floor)?;
    let mut q = floor;
    if best.len() > limit {
        return Ok((best, q));
    }
    let (mut lo, mut hi) = (floor + 1, 100u32);
    while lo <= hi {
        let mid = (lo + hi) / 2;
        let d = b.jpeg(mid)?;
        if d.len() <= limit {
            best = d;
            q = mid;
            lo = mid + 1;
        } else {
            hi = mid - 1;
        }
    }
    Ok((best, q))
}

/// At most `kb` (1 KB = 1024 bytes), losing as little as possible: the file itself without metadata, a lossless PNG
/// (PNG input), the best JPEG at full size, then fewer pixels. `exact`: output pixel size.
pub fn reduce(path: &str, kb: u32, exact: Option<(i32, i32)>, crop: bool, out: Option<&Path>) -> Result<Outcome, String> {
    let limit = kb as usize * 1024;
    let file = std::fs::read(path).map_err(|e| e.to_string())?;
    let before = file.len() as u64;
    let src = Bmp::decode(&file, false)?.remove(0);
    let (sw, sh) = src.size();
    let jpeg_in = file.starts_with(&[0xFF, 0xD8]);
    let png_in = file.starts_with(&[137, 80]);
    if jpeg_in && exact.is_none() {
        if let Some(bare) = strip_jpeg(&file) {
            if bare.len() <= limit {
                return done(path, out, ".jpg", bare, before, 0, "unchanged picture, metadata removed", None);
            }
        }
    }
    if png_in {
        let sized = exact.map(|(w, h)| src.scaled(w, h, crop, ARGB32)).transpose()?;
        let png = sized.as_ref().unwrap_or(&src).png()?;
        if png.len() <= limit {
            return done(path, out, ".png", png, before, 0, "lossless PNG", None);
        }
    }
    let mut work = match exact {
        None => src.flatten(sw, sh, false)?,
        Some((w, h)) => src.flatten(w, h, crop)?,
    };
    let floor = if exact.is_none() { GOOD } else { 1 };
    let (mut data, mut quality) = best_jpeg(&work, limit, floor)?;
    if data.len() > limit {
        if exact.is_some() {
            let (w, h) = work.size();
            return Err(format!("Can't reach {} KB at {}×{}", kb, w, h));
        }
        // The largest width that still fits at the lowest good quality.
        let (mut lo, mut hi, mut floor) = (16, sw - 1, GOOD);
        let fitted = loop {
            let mut fit = None;
            while lo <= hi {
                let mid = (lo + hi) / 2;
                let smaller = src.flatten(mid, ((sh as f64 * mid as f64 / sw as f64).round() as i32).max(1), false)?;
                if smaller.jpeg(floor)?.len() <= limit {
                    fit = Some(smaller);
                    lo = mid + 1;
                } else {
                    hi = mid - 1;
                }
            }
            if let Some(f) = fit {
                break f;
            }
            if floor == 1 {
                return Err(format!("Can't reach {} KB", kb));
            }
            floor = 1; // a tiny limit or an extremely thin picture
            lo = 1;
            hi = 16;
        };
        work = fitted;
        (data, quality) = best_jpeg(&work, limit, floor)?;
    }
    let (w, h) = work.size();
    let mut notes = vec![];
    if exact.is_none() && w < sw {
        notes.push(format!("resolution lowered to {}×{}", w, h));
    }
    if quality < NOTICE {
        notes.push("quality lowered".into());
    }
    if png_in {
        notes.push("saved as JPEG".into());
    }
    let notice = (!notes.is_empty()).then(|| sentence(&notes));
    done(path, out, ".jpg", data, before, quality, &format!("q{}", quality), notice)
}

/// PDF no larger than `kb`. First rewritten so text stays text; only a PDF without selectable text may become page
/// pictures, at the highest resolution that fits.
pub fn reduce_pdf(path: &str, kb: u32, out: Option<&Path>) -> Result<Outcome, String> {
    let limit = kb as usize * 1024;
    let file = std::fs::read(path).map_err(|e| e.to_string())?;
    let before = file.len() as u64;
    if file.len() <= limit {
        return done(path, out, ".pdf", file, before, 0, "unchanged, already small enough", None);
    }
    let mut doc = PdfRewrite::open(&file)?;
    doc.clean();
    let fitted = doc.fit(limit, &|b: &Bmp, w, h, q| b.flatten(w, h, false)?.jpeg(q))?;
    if let Some((made, quality, scale)) = fitted {
        let mut notes = vec![];
        if scale < 0.999 {
            notes.push(format!("picture resolution lowered to {}%", (scale * 100.0).round()));
        }
        if quality > 0 && quality < NOTICE {
            notes.push("picture quality lowered".into());
        }
        let how = format!("{}{}", if quality == 0 { "lossless".into() } else { format!("pictures q{}", quality) }, if doc.has_text { ", text selectable" } else { "" });
        let r = done(path, out, ".pdf", made, before, quality, &how, (!notes.is_empty()).then(|| sentence(&notes)))?;
        // A rewritten file that Windows can't open is removed rather than handed over.
        if pdf_pages::available() && pdf_pages::render(&r.path, &mut |_, _, _, _, _| Ok(())).is_err() {
            let _ = std::fs::remove_file(&r.path);
            return Err("This PDF can't be rewritten safely".into());
        }
        return Ok(r);
    }
    if doc.has_text {
        return Err(format!("Can't reach {} KB and keep the text selectable (smallest possible is above {} KB)", kb, kb));
    }
    rasterise(path, kb, out, before)
}

struct Page {
    jpeg: Vec<u8>,
    w: i32,
    h: i32,
    /// (0, 0): sized from the pixels.
    pt: (f64, f64),
}

fn rasterise(path: &str, kb: u32, out: Option<&Path>, before: u64) -> Result<Outcome, String> {
    let limit = kb as usize * 1024;
    // Rendered once; lower resolutions are scaled from these pictures, held compressed to save memory.
    let mut sources = vec![];
    pdf_pages::render(Path::new(path), &mut |b, pw, ph, _, _| {
        let (w, h) = b.size();
        sources.push(Page { jpeg: b.flatten(w, h, false)?.jpeg(95)?, w, h, pt: (pw, ph) });
        Ok(())
    })?;
    let build = |k: f64, q: u32| -> Result<Option<Vec<u8>>, String> {
        let mut pages = vec![];
        let mut total = 0;
        for s in &sources {
            let full = Bmp::decode(&s.jpeg, false)?.remove(0);
            let (w, h) = (((s.w as f64 * k) as i32).max(1), ((s.h as f64 * k) as i32).max(1));
            let jpeg = full.flatten(w, h, false)?.jpeg(q)?;
            total += jpeg.len();
            if total > limit {
                return Ok(None);
            }
            pages.push(Page { jpeg, w, h, pt: s.pt });
        }
        let d = make_pdf(&pages, false);
        Ok((d.len() <= limit).then_some(d))
    };
    let lowest = 50.0 / pdf_pages::DPI;
    let (mut scale, mut quality) = (1.0, GOOD);
    let best = if let Some(mut best) = build(1.0, quality)? {
        let (mut lo, mut hi) = (quality + 1, 100u32);
        while lo <= hi {
            let mid = (lo + hi) / 2;
            match build(1.0, mid)? {
                Some(d) => {
                    best = d;
                    quality = mid;
                    lo = mid + 1;
                }
                None => hi = mid - 1,
            }
        }
        best
    } else if let Some(mut best) = build(lowest, quality)? {
        let (mut lo, mut hi) = (lowest, 1.0);
        scale = lowest;
        for _ in 0..6 {
            let mid = (lo + hi) / 2.0;
            match build(mid, quality)? {
                Some(d) => {
                    best = d;
                    scale = mid;
                    lo = mid;
                }
                None => hi = mid,
            }
        }
        best
    } else {
        quality = 25;
        scale = lowest;
        build(lowest, quality)?.ok_or_else(|| format!("Can't reach {} KB with {} page{}", kb, sources.len(), if sources.len() > 1 { "s" } else { "" }))?
    };
    let dpi = (pdf_pages::DPI * scale).round();
    let notice = format!("Pages saved as pictures at {} dpi{}", dpi, if quality < NOTICE { ", quality lowered" } else { "" });
    done(path, out, ".pdf", best, before, quality, &format!("q{} at {} dpi", quality, dpi), Some(notice))
}

// ---------- convert ----------

fn encode_as(src: &Bmp, format: &str) -> Result<Vec<u8>, String> {
    match format {
        "png" => src.png(),
        "gif" => src.encode(GIF, None), // first frame, 256 colours
        _ => {
            let (w, h) = src.size();
            let flat = src.flatten(w, h, false)?;
            let (dx, dy) = src.dpi();
            unsafe {
                GdipBitmapSetResolution(flat.0, dx, dy);
            }
            match format {
                "jpg" => flat.jpeg(92),
                "bmp" => flat.encode(BMP, None),
                "tiff" => flat.encode(TIF, Some((0xe09d739d_ccd4_44ee_8eba_3fbf8be4fc58, 2))), // LZW
                _ => Err(format!("Unknown format {}", format)),
            }
        }
    }
}

/// Returns the files made. Everything chosen for PDF goes into one document (images one per page, PDFs merged as page
/// pictures); otherwise a PDF becomes one image per page.
pub fn convert(files: &[String], format: &str, a4: bool, out: Option<&Path>) -> Result<Vec<PathBuf>, String> {
    let mut made = vec![];
    if format == "pdf" {
        let chosen: Vec<&String> = files.iter().filter(|f| accepted(f)).collect();
        if chosen.is_empty() {
            return Err("Choose images or PDFs".into());
        }
        if chosen.len() == 1 && is_pdf(chosen[0]) {
            return Err("Already a PDF: pick an image format, or several files to merge".into());
        }
        let mut pages = vec![];
        for f in &chosen {
            if is_pdf(f) {
                pdf_pages::render(Path::new(f), &mut |b, pw, ph, _, _| {
                    let (w, h) = b.size();
                    pages.push(Page { jpeg: b.flatten(w, h, false)?.jpeg(90)?, w, h, pt: (pw, ph) });
                    Ok(())
                })?;
            } else {
                for frame in Bmp::decode(&std::fs::read(f).map_err(|e| e.to_string())?, true)? {
                    let (w, h) = frame.size();
                    pages.push(Page { jpeg: frame.flatten(w, h, false)?.jpeg(92)?, w, h, pt: (0.0, 0.0) });
                }
            }
        }
        let suffix = if chosen.iter().any(|f| is_pdf(f)) { "-merged" } else { "" };
        made.push(write_new(chosen[0], out, suffix, ".pdf", &make_pdf(&pages, a4))?);
        return Ok(made);
    }
    for f in files {
        if is_pdf(f) {
            pdf_pages::render(Path::new(f), &mut |b, _, _, i, n| {
                let suffix = if n > 1 { format!("-page{}", i + 1) } else { String::new() };
                made.push(write_new(f, out, &suffix, &format!(".{}", format), &encode_as(b, format)?)?);
                Ok(())
            })?;
            continue;
        }
        let src = Bmp::decode(&std::fs::read(f).map_err(|e| e.to_string())?, false)?.remove(0);
        made.push(write_new(f, out, "", &format!(".{}", format), &encode_as(&src, format)?)?);
    }
    Ok(made)
}

/// A minimal PDF 1.4: each page shows one JPEG. a4: A4 paper turned to match the picture, with a margin.
fn make_pdf(pages: &[Page], a4: bool) -> Vec<u8> {
    let mut o: Vec<u8> = b"%PDF-1.4\n%\xE2\xE3\xCF\xD3\n".to_vec();
    let mut offsets = vec![];
    let num = |v: f64| {
        let s = format!("{:.2}", v);
        s.trim_end_matches('0').trim_end_matches('.').to_string()
    };
    let mut obj = |o: &mut Vec<u8>, body: &[u8]| {
        offsets.push(o.len());
        o.extend(format!("{} 0 obj\n", offsets.len()).bytes());
        o.extend_from_slice(body);
        o.extend(b"\nendobj\n");
    };
    obj(&mut o, b"<< /Type /Catalog /Pages 2 0 R >>");
    let kids: Vec<String> = (0..pages.len()).map(|i| format!("{} 0 R", 3 + i * 3)).collect();
    obj(&mut o, format!("<< /Type /Pages /Count {} /Kids [{}] >>", pages.len(), kids.join(" ")).as_bytes());
    for (i, p) in pages.iter().enumerate() {
        let (mut pw, mut ph) = (p.w as f64 * 72.0 / 96.0, p.h as f64 * 72.0 / 96.0);
        let (w, h);
        if p.pt.0 > 0.0 {
            (pw, ph) = p.pt; // a page from a PDF keeps its size
            (w, h) = p.pt;
        } else if a4 {
            let wide = p.w > p.h;
            (pw, ph) = if wide { (841.89, 595.28) } else { (595.28, 841.89) };
            let k = ((pw - 48.0) / p.w as f64).min((ph - 48.0) / p.h as f64);
            (w, h) = (p.w as f64 * k, p.h as f64 * k);
        } else {
            let k = (14400.0 / pw.max(ph)).min(1.0); // the largest page readers accept
            pw *= k;
            ph *= k;
            (w, h) = (pw, ph);
        }
        let n = 3 + i * 3;
        obj(&mut o, format!("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {} {}] /Resources << /XObject << /Im0 {} 0 R >> >> /Contents {} 0 R >>", num(pw), num(ph), n + 2, n + 1).as_bytes());
        let draw = format!("q {} 0 0 {} {} {} cm /Im0 Do Q", num(w), num(h), num((pw - w) / 2.0), num((ph - h) / 2.0));
        obj(&mut o, format!("<< /Length {} >>\nstream\n{}\nendstream", draw.len(), draw).as_bytes());
        let mut body = format!("<< /Type /XObject /Subtype /Image /Width {} /Height {} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length {} >>\nstream\n", p.w, p.h, p.jpeg.len()).into_bytes();
        body.extend(&p.jpeg);
        body.extend(b"\nendstream");
        obj(&mut o, &body);
    }
    let xref = o.len();
    o.extend(format!("xref\n0 {}\n0000000000 65535 f \n", offsets.len() + 1).bytes());
    for at in &offsets {
        o.extend(format!("{:010} 00000 n \n", at).bytes());
    }
    o.extend(format!("trailer\n<< /Size {} /Root 1 0 R >>\nstartxref\n{}\n%%EOF\n", offsets.len() + 1, xref).bytes());
    o
}

/// PDF page pictures (C# PdfPages.cs). Needs the windows feature "Data_Pdf" and a --pdf-pages argument in main.rs
/// (see scratch/hook-requests-capture.md); until both exist, PDF -> picture work reports why it can't run.
pub mod pdf_pages {
    use super::Bmp;
    pub const DPI: f64 = 150.0;
    pub fn available() -> bool {
        false
    }
    /// page(picture at DPI, width pt, height pt, index, count).
    #[allow(clippy::type_complexity)]
    pub fn render(_path: &std::path::Path, _page: &mut dyn FnMut(&Bmp, f64, f64, usize, usize) -> Result<(), String>) -> Result<(), String> {
        Err("PDF pages can't be drawn in this build yet".into())
    }
}

// ---------- jobs: one at a time on a background thread ----------

static RUNNING: AtomicUsize = AtomicUsize::new(0);
static GATE: Mutex<()> = Mutex::new(());
pub static LAST_REDUCE: Mutex<Option<String>> = Mutex::new(None);
pub static LAST_CONVERT: Mutex<Option<String>> = Mutex::new(None);
/// Set when the last reduce had to lower quality or resolution.
pub static LAST_NOTICE: Mutex<Option<String>> = Mutex::new(None);
pub fn busy() -> bool {
    RUNNING.load(Ordering::SeqCst) > 0
}

fn pop(t: &str, sub: &str, kind: u8) {
    util::post(Ev::Pop(t.into(), sub.into(), kind));
}
fn run(label: &str, work: impl FnOnce() + Send + 'static) {
    RUNNING.fetch_add(1, Ordering::SeqCst);
    super::pop(label, "", 0);
    std::thread::spawn(move || {
        {
            let _g = GATE.lock().unwrap_or_else(|e| e.into_inner());
            let r = std::panic::catch_unwind(std::panic::AssertUnwindSafe(work));
            if r.is_err() {
                pop("That file couldn't be processed", "", 2);
            }
        }
        RUNNING.fetch_sub(1, Ordering::SeqCst);
        util::post(Ev::Redraw);
    });
}

pub fn reduce_files(files: Vec<String>) {
    let files: Vec<String> = files.into_iter().filter(|f| accepted(f)).collect();
    if files.is_empty() {
        return super::pop("No images or PDFs", "", 2);
    }
    let (kb, exact, crop, dir) = (target_kb(), parse_size(&pixel_size()), crop(), out_dir());
    run("Reducing…", move || {
        let (mut ok, mut lowered, mut before, mut after) = (0, 0, 0u64, 0u64);
        let (mut last, mut error, mut notice): (Option<Outcome>, Option<String>, Option<String>) = (None, None, None);
        *LAST_NOTICE.lock().unwrap() = None;
        for f in &files {
            let r = if is_pdf(f) { reduce_pdf(f, kb, dir.as_deref()) } else { reduce(f, kb, exact, crop, dir.as_deref()) };
            match r {
                Ok(r) => {
                    ok += 1;
                    before += r.before;
                    after += r.after;
                    if let Some(n) = &r.notice {
                        lowered += 1;
                        notice = Some(n.clone());
                    }
                    log(&format!("image reduce: {} {} bytes, {}", r.path.display(), r.after, r.how));
                    last = Some(r);
                }
                Err(e) => {
                    log(&format!("image reduce: {}", e));
                    error = Some(e);
                }
            }
        }
        let sizes = format!("{} → {}", size_text(before), size_text(after));
        if lowered > 1 {
            notice = Some(format!("Quality or resolution lowered on {} files", lowered));
        }
        *LAST_NOTICE.lock().unwrap() = notice.clone();
        *LAST_REDUCE.lock().unwrap() = if ok == 0 {
            error.clone()
        } else {
            let tail = if error.is_some() { format!("{} failed", files.len() - ok) } else if ok > 1 { format!("{} files", ok) } else { last.as_ref().unwrap().how.clone() };
            Some(format!("{} · {}", sizes, tail))
        };
        if ok == 0 {
            return pop("Reduce failed", error.as_deref().unwrap_or(""), 2);
        }
        let q = last.as_ref().map(|l| l.quality).filter(|q| ok == 1 && *q > 0).map(|q| format!(" · q{}", q)).unwrap_or_default();
        let sub = format!("{}{}", sizes, q);
        match notice {
            // a pop-up title short enough to sit beside the sizes; the panels show the full notice
            Some(n) => {
                let t = if n.starts_with("Pages saved") { "Saved as pictures" } else if n.contains("esolution lowered") { "Resolution lowered" } else if n.contains("uality") { "Quality lowered" } else { "Saved as JPEG" };
                pop(t, &sub, 1)
            }
            None => pop(&if ok == files.len() { "Reduced".to_string() } else { format!("Reduced {} of {}", ok, files.len()) }, &sub, 0),
        }
    });
}

pub fn convert_files(files: Vec<String>) {
    let files: Vec<String> = files.into_iter().filter(|f| accepted(f)).collect();
    if files.is_empty() {
        return super::pop("No images", "", 2);
    }
    let (format, dir, a4) = (format(), out_dir(), a4());
    run("Converting…", move || match convert(&files, &format, a4, dir.as_deref()) {
        Ok(made) => {
            for m in &made {
                log(&format!("image convert: {}", m.display()));
            }
            let name = made.first().and_then(|m| m.file_name()).map(|n| n.to_string_lossy().into_owned()).unwrap_or_default();
            let s = if made.len() == 1 { super::files::shorten(&name, 24, 12, 9) } else { format!("{} files made", made.len()) };
            *LAST_CONVERT.lock().unwrap() = Some(s.clone());
            pop("Converted", &s, 0);
        }
        Err(e) => {
            log(&format!("image convert: {}", e));
            *LAST_CONVERT.lock().unwrap() = Some(e.clone());
            pop("Convert failed", &e, 2);
        }
    });
}

/// The file picker used by the cards and the dock widgets: chosen files go straight to the tool.
pub fn pick_files(convert: bool) {
    util::pick_files(if convert { "Convert images or PDFs" } else { "Reduce file size" }, move |v| {
        *PICKED.lock().unwrap() = Some((convert, v));
        util::post(Ev::Redraw);
    });
}
/// Handed to the UI thread, which reads the settings and starts the job.
pub static PICKED: Mutex<Option<(bool, Vec<String>)>> = Mutex::new(None);

#[allow(dead_code)]
fn _wide(s: &str) -> PCWSTR {
    PCWSTR(wide(s).as_ptr())
}
