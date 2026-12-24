//! The island's design tokens (C# IslandTheme.cs), as ARGB. Sizes are design units (times the DPI factor).
pub const PANEL: u32 = 0xEA1E1D22;
pub const PILL_ACTIVE: u32 = 0x34FFFFFF;
pub const CARD_TOP: u32 = 0x21FFFFFF;
pub const CARD_BOTTOM: u32 = 0x1CFFFFFF;
pub const BUTTON: u32 = 0x2CFFFFFF;
pub const RIM: u32 = 0x10FFFFFF;
pub const PANEL_RIM: u32 = 0x38FFFFFF;
pub const SHEET: u32 = 0xFF181818;
pub const TEXT: u32 = 0xFFFFFFFF;
pub const TEXT2: u32 = 0x96FFFFFF;
pub const TEXT3: u32 = 0x5AFFFFFF;
pub const ACCENT: u32 = 0xFF0A84FF;
pub const BADGE: u32 = 0xFFFF453A;

pub const PANEL_RADIUS: f32 = 34.0;
pub const CARD_INSET: f32 = 16.0;
pub const CARD_RADIUS: f32 = PANEL_RADIUS - CARD_INSET;
pub const CARD_HEIGHT: f32 = 96.0;

// critically damped springs only
pub const OPEN_SPRING: f32 = 22.0;
pub const PAGE_SPRING: f32 = 19.0;
pub const LIST_SPRING: f32 = 20.0;
pub const FADE_IN: f32 = 18.0;
/// Seconds of release speed that pick the page.
pub const CARRY: f32 = 0.18;
