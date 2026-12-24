//! The Smart Stack on screen (C# IslandStack.cs, IslandRows.cs, IslandEdit.cs): up to six rows of tiles, swiped by
//! wheel, drag or dots; hold a card to edit (jiggle, reorder, remove, add from a searchable gallery).
//! Each card is drawn once into its own surface; motion frames only blit. All coordinates are canvas pixels.
use super::layout;
use super::textbox::TextBox;
use super::theme::*;
use crate::ext::{Card, CardCtx};
use crate::gfx::*;
use crate::util::Spring;
use std::collections::HashMap;
use std::time::Instant;

const DOTS_SHOWN: usize = 7;
const HOLD: f32 = 0.45;
const EDIT_SCALE: f32 = 0.82;

type R = (f32, f32, f32, f32);
fn inside(r: R, x: f32, y: f32) -> bool {
    x >= r.0 && x < r.0 + r.2 && y >= r.1 && y < r.1 + r.3
}
fn sp(v: f32) -> Spring {
    Spring::new(v)
}
fn fade(c: u32, a: f32) -> u32 {
    with_alpha(c, (c >> 24) as f32 / 255.0 * a.clamp(0.0, 1.0))
}

struct Press {
    x: f32,
    y: f32,
    from: f32,
    dragging: bool,
    at: Instant,
}

struct RowState {
    id: String, // the card being shown
    pos: Spring,
    rect: R,
    tile: R,
    cards: Vec<usize>,
    press: Option<Press>,
    vel: f32,
    vel_t: Instant,
    vel_pos: f32,
    wheel_sum: i32,
    wheel_t: Instant,
}
impl RowState {
    fn new() -> RowState {
        let n = Instant::now();
        RowState { id: String::new(), pos: sp(0.0), rect: (0.0, 0.0, 0.0, 0.0), tile: (0.0, 0.0, 0.0, 0.0), cards: vec![], press: None, vel: 0.0, vel_t: n, vel_pos: 0.0, wheel_sum: 0, wheel_t: n }
    }
}

struct Item {
    card: usize,
    slot: Spring,
    appear: Spring,
}

struct Gallery {
    cards: Vec<usize>,
    query: TextBox,
    scroll: Spring,
    rects: Vec<(R, usize)>,
}

pub struct Edit {
    row: usize,
    items: Vec<Item>,
    drag: Option<(usize, f32, f32)>, // item, its top, grab offset
    scroll: Spring,
    fade: Spring,
    closing: bool,
    gallery: Option<Gallery>,
    t: f32,
    area: R, // the edit panel as last drawn
    s: f32,
}

#[derive(Default)]
pub struct Stack {
    cards: Vec<Box<dyn Card>>,
    ids: Vec<String>,
    rows: Vec<RowState>,
    sprites: HashMap<usize, (Img, Instant, (i32, i32, bool))>,
    pub edit: Option<Edit>,
    row_limit: usize,
    loaded: bool,
    s: f32,
    /// The release that follows a long press (or an edit action) is not a click.
    swallow: bool,
}

impl Stack {
    pub fn load(&mut self) {
        if self.loaded {
            return;
        }
        self.loaded = true;
        self.row_limit = layout::MAX_ROWS;
        self.cards = crate::ext::cards();
        self.ids = self.cards.iter().map(|c| c.id().to_string()).collect();
        self.rows = (0..layout::MAX_ROWS).map(|_| RowState::new()).collect();
        super::register(self.cards.iter().map(|c| (c.id().to_string(), c.title())).collect());
    }

    fn row_count(&self) -> usize {
        layout::requested_rows().min(self.row_limit.max(1))
    }

    /// Rows that fit `room` pixels.
    pub fn fit(&mut self, room: f32, s: f32) {
        let slot = CARD_HEIGHT * s * layout::tile_scale();
        let gap = CARD_INSET * s;
        self.row_limit = (((room + gap) / (slot + gap)).floor() as i32).clamp(1, layout::MAX_ROWS as i32) as usize;
    }

    /// Which cards each row shows now.
    fn refresh(&mut self) {
        if !layout::on() {
            for r in &mut self.rows {
                r.cards.clear();
                r.press = None;
            }
            return;
        }
        let n = self.row_count();
        let mut order: Vec<(usize, String)> = self.ids.iter().cloned().enumerate().filter(|(_, id)| layout::shown(id)).collect();
        layout::sort_ids(&mut order);
        let mut lists: Vec<Vec<usize>> = vec![vec![]; layout::MAX_ROWS];
        for (i, id) in order {
            lists[layout::row_of(&id, n)].push(i);
        }
        for (r, list) in self.rows.iter_mut().zip(lists) {
            if r.cards != list {
                // a card appearing or leaving ahead of the front one moves its number, not what is on screen
                let at = list.iter().position(|&i| self.ids[i] == r.id).unwrap_or(0);
                r.cards = list;
                r.pos = sp(at as f32);
                r.id = r.cards.get(at).map(|&i| self.ids[i].clone()).unwrap_or_default();
            }
        }
    }

    fn index(&self, r: usize) -> usize {
        let row = &self.rows[r];
        row.cards.iter().position(|&i| self.ids[i] == row.id).unwrap_or(0)
    }

    /// Height the stack takes under `s` (0 when off or empty).
    pub fn height(&mut self, s: f32) -> f32 {
        self.load();
        self.refresh();
        let n = self.rows.iter().filter(|r| !r.cards.is_empty()).count() as f32;
        if n == 0.0 { 0.0 } else { n * (CARD_HEIGHT * s * layout::tile_scale()) + n * CARD_INSET * s }
    }

    pub fn invalidate(&mut self) {
        self.sprites.clear();
    }

    /// Once a second while the panel is open. True = redraw.
    pub fn tick_cards(&mut self) -> bool {
        let front: Vec<usize> = self.rows.iter().enumerate().filter(|(_, r)| !r.cards.is_empty()).map(|(k, r)| r.cards[self.index(k)]).collect();
        let mut any = false;
        for i in front {
            if self.cards[i].tick() {
                self.sprites.remove(&i);
                any = true;
            }
        }
        any
    }

    fn sprite(&mut self, i: usize, w: f32, h: f32, s: f32) -> Option<&Img> {
        let key = (w.round() as i32, h.round() as i32, crate::app().cfg.s.dark);
        let stale = self.sprites.get(&i).map(|(_, t, k)| *k != key || t.elapsed().as_secs_f32() > 10.0).unwrap_or(true);
        if stale {
            let mut g = Gfx::new(key.0, key.1)?;
            g.clear(0);
            let (w, h) = (key.0 as f32, key.1 as f32);
            // the island is always black: cards draw in their dark look
            g.fill_round_grad(0.0, 0.0, w, h, CARD_RADIUS * s, CARD_TOP, CARD_BOTTOM);
            g.stroke_round(0.5, 0.5, w - 1.0, h - 1.0, CARD_RADIUS * s, 1.0, RIM);
            let size = layout::tile_size(self.cards[i].sizes());
            let ctx = CardCtx { dark: true, s: s * layout::tile_scale(), accent: accent() };
            self.cards[i].draw(&mut g, (0.0, 0.0, w, h), size, &ctx);
            let img = Img::from_gfx(&g)?;
            self.sprites.insert(i, (img, Instant::now(), key));
        }
        self.sprites.get(&i).map(|p| &p.0)
    }

    /// Draw the rows from `y` inside the panel (x, width w). Returns the height used.
    #[allow(clippy::too_many_arguments)]
    pub fn draw(&mut self, g: &mut Gfx, x: f32, y: f32, w: f32, bottom: f32, s: f32, al: f32) -> f32 {
        self.s = s;
        self.load();
        self.refresh();
        let slot = (CARD_HEIGHT * s * layout::tile_scale()).round();
        let gap = (CARD_INSET * s).round();
        let mut cy = y;
        for r in 0..self.rows.len() {
            if self.rows[r].cards.is_empty() {
                self.rows[r].rect = (0.0, 0.0, 0.0, 0.0);
                continue;
            }
            let tile = (x + gap, cy, w - 2.0 * gap, slot);
            self.rows[r].tile = tile;
            self.rows[r].rect = (x, cy, w, slot);
            let n = self.rows[r].cards.len();
            let pos = self.rows[r].pos.v.clamp(-0.35, n as f32 - 0.65);
            let pitch = slot + gap;
            // a row fades in as the opening panel reaches it
            let ra = al * ((bottom - cy) / slot - 0.2).clamp(0.0, 1.0);
            g.clip(tile.0 as i32 - 1, tile.1 as i32, tile.2 as i32 + 2, slot as i32);
            for k in 0..n {
                let off = ((k as f32 - pos) * pitch).round();
                if off.abs() >= pitch - 0.5 {
                    continue;
                }
                let away = off.abs() / pitch;
                let a = ra * (1.0 - 0.65 * away).max(0.0);
                let sc = if off < 0.0 { 1.0 - 0.06 * away } else { 1.0 }; // the card leaving upward shrinks
                let card = self.rows[r].cards[k];
                if let Some(img) = self.sprite(card, tile.2, tile.3, s) {
                    let (tw, th) = (tile.2 * sc, tile.3 * sc);
                    g.image(img, tile.0 + (tile.2 - tw) / 2.0, tile.1 + off + (tile.3 - th) / 2.0, tw, th, a);
                }
            }
            g.unclip();
            if n > 1 {
                dots(g, tile.0 + tile.2 + gap / 2.0, cy + slot / 2.0, n, pos, s, ra);
            }
            cy += pitch;
        }
        cy - y
    }

    /// Advance springs. True while something moves (or a hold is being timed).
    pub fn step(&mut self, dt: f32) -> bool {
        if self.edit.is_some() {
            return self.step_edit(dt);
        }
        let mut moving = false;
        let mut hold = None;
        for r in 0..self.rows.len() {
            let to = self.index(r) as f32;
            let row = &mut self.rows[r];
            if let Some(p) = &row.press {
                moving = true;
                if !p.dragging && p.at.elapsed().as_secs_f32() >= HOLD {
                    hold = Some(r);
                }
                continue;
            }
            if row.cards.is_empty() || (row.pos.v == to && row.pos.vel == 0.0) {
                continue;
            }
            let before = row.pos.v - to;
            row.pos.goal = to;
            moving |= row.pos.step_zeta(dt, PAGE_SPRING, 1.0);
            if before * (row.pos.v - to) < 0.0 {
                row.pos = sp(to); // never past the card
            }
        }
        if let Some(r) = hold {
            self.enter_edit(r);
            return true;
        }
        moving
    }

    fn go(&mut self, r: usize, delta: i32) {
        let n = self.rows[r].cards.len() as i32;
        if n < 2 {
            return;
        }
        let to = (self.index(r) as i32 + delta).clamp(0, n - 1) as usize;
        self.rows[r].id = self.ids[self.rows[r].cards[to]].clone();
    }

    pub fn mouse_down(&mut self, x: f32, y: f32) -> bool {
        self.swallow = false;
        if self.edit.is_some() {
            self.edit_down(x, y);
            return true;
        }
        for row in &mut self.rows {
            if !row.cards.is_empty() && inside(row.tile, x, y) {
                row.press = Some(Press { x, y, from: row.pos.v, dragging: false, at: Instant::now() });
                row.pos.vel = 0.0;
                row.vel = 0.0;
                return true;
            }
        }
        false
    }

    pub fn mouse_move(&mut self, x: f32, y: f32, down: bool) -> bool {
        let s = self.s;
        if let Some(e) = &mut self.edit {
            if let Some((k, _, grab)) = e.drag {
                if down {
                    e.drag = Some((k, y - grab, grab));
                } else {
                    self.drop_drag();
                }
            }
            return true;
        }
        for r in 0..self.rows.len() {
            let row = &mut self.rows[r];
            let n = row.cards.len() as f32;
            let pitch = row.tile.3 + CARD_INSET * s;
            let Some(p) = &mut row.press else { continue };
            if !down {
                row.press = None;
                return false;
            }
            let mut dy = y - p.y;
            if !p.dragging && (dy.abs() > 4.0 * s || (x - p.x).abs() > 12.0 * s) {
                p.dragging = true;
                p.y += dy.signum() * dy.abs().min(4.0 * s); // take up the threshold so the card doesn't jump
                dy = y - p.y;
            }
            if p.dragging {
                let pos = (p.from - dy / pitch).clamp(0.0, (n - 1.0).max(0.0));
                let t = row.vel_t.elapsed().as_secs_f32();
                if t > 0.1 {
                    row.vel = 0.0;
                } else if t > 0.004 {
                    row.vel = row.vel * 0.4 + (pos - row.vel_pos) / t * 0.6;
                }
                if t > 0.004 {
                    row.vel_t = Instant::now();
                    row.vel_pos = pos;
                }
                row.pos = sp(pos);
            }
            return true;
        }
        false
    }

    pub fn mouse_up(&mut self, x: f32, y: f32) -> bool {
        if self.edit.is_some() {
            self.drop_drag();
            return true;
        }
        if std::mem::take(&mut self.swallow) {
            return true;
        }
        let s = self.s;
        for r in 0..self.rows.len() {
            let Some(p) = self.rows[r].press.take() else { continue };
            if p.dragging {
                // like iOS: where the momentum would carry the card decides which one it settles on
                let row = &self.rows[r];
                let n = row.cards.len() as i32;
                let vel = if row.vel_t.elapsed().as_secs_f32() > 0.08 { 0.0 } else { row.vel };
                let start = p.from.round() as i32;
                let carried = row.pos.v + vel * CARRY;
                let step = if carried - start as f32 > 0.3 { 1 } else if carried - (start as f32) < -0.3 { -1 } else { 0 };
                let to = (start + step).clamp(0, (n - 1).max(0));
                let most = 8f32.min(PAGE_SPRING * (to as f32 - row.pos.v).abs());
                let id = self.ids[row.cards[to as usize]].clone();
                let row = &mut self.rows[r];
                row.pos.vel = if vel * (to as f32 - row.pos.v) > 0.0 { vel.signum() * vel.abs().min(most) } else { 0.0 };
                row.id = id;
                return true;
            }
            let (tile, at) = (self.rows[r].tile, self.index(r));
            if inside(tile, x, y) && !self.rows[r].cards.is_empty() {
                let card = self.rows[r].cards[at];
                let size = layout::tile_size(self.cards[card].sizes());
                if self.cards[card].click(x - tile.0, y - tile.1, (0.0, 0.0, tile.2, tile.3), size) {
                    self.sprites.remove(&card);
                }
            }
            return true;
        }
        // the page dots
        for r in 0..self.rows.len() {
            let (t, n) = (self.rows[r].tile, self.rows[r].cards.len());
            if n > 1 && inside((t.0 + t.2, t.1, CARD_INSET * s, t.3), x, y) {
                let centre = dot_centre(n, self.rows[r].pos.v);
                let i = (centre + (y - (t.1 + t.3 / 2.0)) / (7.5 * s)).round() as i32;
                let d = i.clamp(0, n as i32 - 1) - self.index(r) as i32;
                self.go(r, d);
                return true;
            }
        }
        false
    }

    /// `flip` = sideways wheel or Shift+wheel (one card per notch). `delta` > 0: wheel up / right.
    pub fn wheel(&mut self, x: f32, y: f32, delta: i32, sideways: bool) -> bool {
        if let Some(e) = &mut self.edit {
            let step = -(delta as f32) / 120.0 * 60.0 * e.s;
            let sc = match &mut e.gallery {
                Some(g) => &mut g.scroll,
                None => &mut e.scroll,
            };
            sc.goal = (sc.goal + step).max(0.0);
            return true;
        }
        let Some(r) = (0..self.rows.len()).find(|&r| !self.rows[r].cards.is_empty() && inside(self.rows[r].rect, x, y)) else { return false };
        let row = &mut self.rows[r];
        let quiet = row.wheel_t.elapsed().as_secs_f32();
        row.wheel_t = Instant::now();
        if quiet > 0.25 {
            row.wheel_sum = 0;
        }
        if row.wheel_sum == i32::MAX {
            return true; // this gesture already moved a card
        }
        row.wheel_sum += delta;
        if row.wheel_sum.abs() >= 100 {
            let up = row.wheel_sum > 0;
            row.wheel_sum = if delta.abs() >= 120 { 0 } else { i32::MAX };
            // down or right: the next card
            self.go(r, if up == sideways { 1 } else { -1 });
        }
        true
    }

    // ---------- edit view ----------

    pub fn editing(&self) -> bool {
        self.edit.is_some()
    }

    fn enter_edit(&mut self, r: usize) {
        let at = self.index(r);
        let press = self.rows[r].press.take();
        for row in &mut self.rows {
            row.press = None;
        }
        let items = self.rows[r].cards.iter().enumerate().map(|(k, &card)| Item { card, slot: sp(k as f32), appear: sp(1.0) }).collect();
        let s = self.s;
        let pitch = edit_pitch(s);
        let mut scroll = sp((at as f32 * pitch - 4.0).max(0.0));
        scroll.goal = scroll.v;
        let mut f = sp(0.0);
        f.goal = 1.0;
        let _ = press;
        self.swallow = true;
        self.sprites.clear();
        self.edit = Some(Edit { row: r, items, drag: None, scroll, fade: f, closing: false, gallery: None, t: 0.0, area: (0.0, 0.0, 0.0, 0.0), s });
    }

    pub fn close_edit(&mut self) {
        if let Some(e) = &mut self.edit {
            e.closing = true;
            e.drag = None;
            e.gallery = None;
            e.fade.goal = 0.0;
        }
    }

    pub fn exit_edit(&mut self) {
        let Some(e) = self.edit.take() else { return };
        let order: Vec<String> = e.items.iter().map(|i| self.ids[i.card].clone()).collect();
        layout::save_order(&self.ids, &order);
        self.sprites.clear();
        self.refresh();
        let at = (e.scroll.v / edit_pitch(e.s)).round().max(0.0) as usize;
        if let Some(row) = self.rows.get_mut(e.row) {
            if !row.cards.is_empty() {
                let at = at.min(row.cards.len() - 1);
                row.id = self.ids[row.cards[at]].clone();
                row.pos = sp(at as f32);
            }
        }
    }

    /// Panel height of the edit view.
    pub fn edit_height(&self, s: f32) -> f32 {
        let Some(e) = &self.edit else { return 0.0 };
        match &e.gallery {
            Some(g) => 132.0 * s + gal_pitch(s) * (g.cards.len() as f32).clamp(1.0, 2.35),
            None => (58.0 + 88.0) * s + edit_pitch(s) * (e.items.len() as f32).clamp(1.3, 2.3),
        }
    }

    pub fn draw_edit(&mut self, g: &mut Gfx, area: R, s: f32) {
        let Some(mut e) = self.edit.take() else { return };
        e.area = area;
        e.s = s;
        let (x, y, w, h) = area;
        let al = e.fade.v;
        g.fill_round(x + CARD_INSET * s, y + CARD_INSET * s, w - 2.0 * CARD_INSET * s, h - 2.0 * CARD_INSET * s, CARD_RADIUS * s, fade(SHEET, al));
        let cw = (w - 40.0 * s) * EDIT_SCALE;
        let ch = CARD_HEIGHT * s * layout::tile_scale() * EDIT_SCALE;
        if let Some(gal) = &mut e.gallery {
            let search = (x + 34.0 * s, y + 24.0 * s, w - 68.0 * s, 28.0 * s);
            g.fill_round(search.0, search.1, search.2, search.3, 14.0 * s, fade(BUTTON, al));
            gal.query.draw(g, (search.0 + 12.0 * s, search.1, search.2 - 24.0 * s, search.3), 13.0 * s, fade(TEXT, al), ACCENT, "Search widgets", fade(TEXT3, al), true);
            let q = gal.query.text().to_lowercase();
            let list: Vec<usize> = gal.cards.iter().copied().filter(|&i| q.is_empty() || self.cards[i].title().to_lowercase().contains(&q)).collect();
            let top = y + 64.0 * s;
            let bottom = y + h - 64.0 * s;
            let most = (list.len() as f32 * gal_pitch(s) - (bottom - top)).max(0.0);
            gal.scroll.goal = gal.scroll.goal.min(most);
            gal.rects.clear();
            g.clip(x as i32, top as i32, w as i32, (bottom - top).max(1.0) as i32);
            for (k, &i) in list.iter().enumerate() {
                let cy = top + k as f32 * gal_pitch(s) - gal.scroll.v;
                if cy + gal_pitch(s) < top || cy > bottom {
                    continue;
                }
                let r = (x + (w - cw) / 2.0, cy + 4.0 * s, cw, ch);
                if let Some(img) = self.sprite(i, w - 40.0 * s, CARD_HEIGHT * s * layout::tile_scale(), s) {
                    g.image(img, r.0, r.1, r.2, r.3, al);
                }
                // text ignores the clip, so only captions fully inside are drawn
                if r.1 + ch + 22.0 * s <= bottom && r.1 + ch >= top {
                    g.text(&format!("+  {}", self.cards[i].title()), r.0, r.1 + ch + 2.0 * s, cw, 20.0 * s, 12.0 * s, true, 1, true, false, fade(TEXT, al));
                }
                gal.rects.push(((r.0, r.1, r.2, ch + 24.0 * s), i));
            }
            g.unclip();
            if list.is_empty() {
                g.text(if q.is_empty() { "Every widget is on" } else { "No matches" }, x, top, w, 40.0 * s, 12.5 * s, false, 1, true, false, fade(TEXT2, al));
            }
            let done = done_rect(area, s);
            g.fill_round(done.0, done.1, done.2, done.3, done.3 / 2.0, fade(BUTTON, al));
            g.text("Done", done.0, done.1, done.2, done.3, 12.5 * s, true, 1, true, false, fade(TEXT, al));
        } else {
            // round buttons: + (gallery) left, done (check) right
            for (k, r) in [plus_rect(area, s), check_rect(area, s)].into_iter().enumerate() {
                let (cx, cy, rad) = (r.0 + r.2 / 2.0, r.1 + r.3 / 2.0, r.2 / 2.0);
                g.fill_circle(cx, cy, rad, fade(if k == 1 { ACCENT } else { BUTTON }, al));
                let c = fade(TEXT, al);
                if k == 0 {
                    g.line(cx - 6.0 * s, cy, cx + 6.0 * s, cy, 1.8 * s, c);
                    g.line(cx, cy - 6.0 * s, cx, cy + 6.0 * s, 1.8 * s, c);
                } else {
                    g.polyline(&[(cx - 6.0 * s, cy), (cx - 1.5 * s, cy + 4.5 * s), (cx + 6.5 * s, cy - 4.5 * s)], 2.0 * s, c);
                }
            }
            g.text("Edit Widgets", x, y + 22.0 * s, w, 29.0 * s, 14.0 * s, true, 1, true, false, fade(TEXT, al));
            let (top, view) = list_view(area, s);
            g.clip(x as i32, top as i32, w as i32, view.max(1.0) as i32);
            let dragged = e.drag.map(|d| d.0);
            // the dragged card last, above the others
            let mut idx: Vec<usize> = (0..e.items.len()).filter(|&k| Some(k) != dragged).collect();
            idx.extend(dragged);
            for k in idx {
                let it = &e.items[k];
                let cy = match e.drag {
                    Some((d, dy, _)) if d == k => dy,
                    _ => top + 4.0 * s + it.slot.v * edit_pitch(s) - e.scroll.v,
                };
                if cy + edit_pitch(s) < top || cy > top + view {
                    continue;
                }
                let lift = if Some(k) == dragged { 1.04 } else { 1.0 };
                let grow = (0.6 + 0.4 * it.appear.v) * lift;
                let (tw, th) = (cw * grow, ch * grow);
                let (mx, my) = (x + w / 2.0, cy + ch / 2.0 + 6.0 * s);
                let ang = if Some(k) == dragged { 0.0 } else { (e.t * 19.0 + k as f32 * 2.4).sin() * 0.88f32.to_radians() * al };
                let (sn, cs) = ang.sin_cos();
                let rot = |dx: f32, dy: f32| (mx + dx * cs - dy * sn, my + dx * sn + dy * cs);
                let quad = [rot(-tw / 2.0, -th / 2.0), rot(tw / 2.0, -th / 2.0), rot(-tw / 2.0, th / 2.0)];
                let card = it.card;
                let a = al * it.appear.v;
                if let Some(img) = self.sprite(card, w - 40.0 * s, CARD_HEIGHT * s * layout::tile_scale(), s) {
                    g.image_quad(img, quad, a);
                }
                let (bx, by) = quad[0];
                let (bx, by) = (bx + 2.0 * s, by + 2.0 * s);
                g.fill_circle(bx, by, 9.0 * s, fade(BADGE, a));
                g.line(bx - 4.5 * s, by, bx + 4.5 * s, by, 2.0 * s, fade(TEXT, a));
                let ny = cy + ch + 10.0 * s;
                if ny >= top && ny + 18.0 * s <= top + view {
                    g.text(&self.cards[card].title(), x, ny, w, 18.0 * s, 11.5 * s, false, 1, true, false, fade(TEXT2, a));
                }
            }
            g.unclip();
            // footer: rows hint
            g.text("Drag to reorder. Tap Done or outside to finish.", x, y + h - 54.0 * s, w, 22.0 * s, 11.0 * s, false, 1, true, false, fade(TEXT3, al));
        }
        self.edit = Some(e);
    }

    fn step_edit(&mut self, dt: f32) -> bool {
        let Some(e) = &mut self.edit else { return false };
        let s = e.s.max(0.5);
        e.t += dt;
        let pitch = edit_pitch(s);
        e.fade.step_zeta(dt, if e.closing { 26.0 } else { FADE_IN }, 1.0);
        if e.closing && e.fade.v < 0.02 {
            self.exit_edit();
            return true;
        }
        let (top, view) = list_view(e.area, s);
        let most = (e.items.len() as f32 * pitch - view).max(0.0);
        if let Some((k, dy, grab)) = e.drag {
            if dy < top - 2.0 {
                e.scroll.goal -= pitch * 3.0 * dt;
            } else if dy + CARD_HEIGHT * s * EDIT_SCALE > top + view {
                e.scroll.goal += pitch * 3.0 * dt;
            }
            // the dragged card takes the place it is over; the others make room
            let to = (((dy - top - 4.0 * s + e.scroll.v) / pitch).round().max(0.0) as usize).min(e.items.len() - 1);
            if to != k {
                let it = e.items.remove(k);
                e.items.insert(to, it);
                e.drag = Some((to, dy, grab));
            }
        }
        e.scroll.goal = e.scroll.goal.clamp(0.0, most);
        e.scroll.step_zeta(dt, LIST_SPRING, 1.0);
        for (k, it) in e.items.iter_mut().enumerate() {
            it.slot.goal = k as f32;
            it.slot.step_zeta(dt, LIST_SPRING, 1.0);
            it.appear.goal = 1.0;
            it.appear.step_zeta(dt, 16.0, 1.0);
        }
        if let Some(g) = &mut e.gallery {
            g.scroll.step_zeta(dt, LIST_SPRING, 1.0);
        }
        true // the cards jiggle for as long as the view is open
    }

    fn drop_drag(&mut self) {
        let Some(e) = &mut self.edit else { return };
        if let Some((k, dy, _)) = e.drag.take() {
            let (top, _) = list_view(e.area, e.s);
            // it settles from where the finger left it
            e.items[k].slot.v = (dy - top - 4.0 * e.s + e.scroll.v) / edit_pitch(e.s);
            let order: Vec<String> = e.items.iter().map(|i| self.ids[i.card].clone()).collect();
            layout::save_order(&self.ids, &order);
        }
    }

    fn edit_down(&mut self, x: f32, y: f32) {
        let Some(e) = &mut self.edit else { return };
        if e.closing {
            return;
        }
        let (s, area) = (e.s, e.area);
        if let Some(g) = &mut e.gallery {
            if inside(done_rect(area, s), x, y) {
                e.gallery = None;
            } else if y < area.1 + 60.0 * s && inside(area, x, y) {
                g.query.click(x);
            } else if let Some(&(_, card)) = g.rects.iter().find(|(r, _)| inside(*r, x, y) && y < area.1 + area.3 - 64.0 * s) {
                let at = ((e.scroll.v / edit_pitch(s)).round().max(0.0) as usize).min(e.items.len());
                let mut appear = sp(0.0);
                appear.goal = 1.0;
                e.items.insert(at, Item { card, slot: sp(at as f32), appear });
                e.gallery = None;
                let (row, id) = (e.row, self.ids[card].clone());
                let order: Vec<String> = e.items.iter().map(|i| self.ids[i.card].clone()).collect();
                if self.row_count() > 1 {
                    layout::set_row(&id, row);
                }
                layout::set_shown(&id, true);
                layout::save_order(&self.ids, &order);
            } else if !inside(area, x, y) {
                self.exit_edit();
            }
            return;
        }
        let grow = |r: R| (r.0 - 6.0 * s, r.1 - 6.0 * s, r.2 + 12.0 * s, r.3 + 12.0 * s);
        if inside(grow(check_rect(area, s)), x, y) {
            self.close_edit();
            return;
        }
        if inside(grow(plus_rect(area, s)), x, y) {
            let cards = (0..self.ids.len()).filter(|&i| !layout::shown(&self.ids[i])).collect();
            e.gallery = Some(Gallery { cards, query: TextBox::new(24), scroll: sp(0.0), rects: vec![] });
            return;
        }
        let (top, view) = list_view(area, s);
        if y >= top && y <= top + view {
            let cw = (area.2 - 40.0 * s) * EDIT_SCALE;
            let ch = CARD_HEIGHT * s * layout::tile_scale() * EDIT_SCALE;
            for k in 0..e.items.len() {
                let cy = top + 4.0 * s + e.items[k].slot.v * edit_pitch(s) - e.scroll.v;
                let r = (area.0 + (area.2 - cw) / 2.0, cy + 6.0 * s, cw, ch);
                let (dx, dy) = (x - (r.0 + 2.0 * s), y - (r.1 + 2.0 * s));
                if dx * dx + dy * dy <= (14.0 * s) * (14.0 * s) {
                    if e.items.len() > 1 {
                        // the stack keeps at least one card
                        let it = e.items.remove(k);
                        let id = self.ids[it.card].clone();
                        layout::set_shown(&id, false);
                    }
                    return;
                }
                if inside(r, x, y) {
                    e.drag = Some((k, cy, y - cy));
                    return;
                }
            }
        }
        self.close_edit(); // a press outside the cards finishes
    }

    /// Keyboard for the gallery search. True when used.
    pub fn key(&mut self, m: u32, wp: windows::Win32::Foundation::WPARAM) -> bool {
        let Some(e) = &mut self.edit else { return false };
        if m == windows::Win32::UI::WindowsAndMessaging::WM_KEYDOWN && wp.0 == 0x1B {
            match &mut e.gallery {
                Some(g) if !g.query.text().is_empty() => g.query.clear(),
                Some(_) => e.gallery = None,
                None => self.close_edit(),
            }
            return true;
        }
        match &mut e.gallery {
            Some(g) => {
                let used = g.query.message(m, wp);
                if used {
                    g.scroll = sp(0.0);
                }
                used
            }
            None => false,
        }
    }
    pub fn wants_keyboard(&self) -> bool {
        self.edit.as_ref().map(|e| e.gallery.is_some()).unwrap_or(false)
    }

    /// The panel went away.
    pub fn close(&mut self) {
        self.exit_edit();
        for r in &mut self.rows {
            r.press = None;
            r.wheel_sum = 0;
        }
        self.sprites.clear();
    }
}

fn edit_pitch(s: f32) -> f32 {
    CARD_HEIGHT * s * layout::tile_scale() * EDIT_SCALE + (12.0 + 6.0 + 20.0 + 8.0 + 4.0) * s
}
fn gal_pitch(s: f32) -> f32 {
    CARD_HEIGHT * s * layout::tile_scale() * EDIT_SCALE + 38.0 * s
}
fn list_view(a: R, s: f32) -> (f32, f32) {
    let top = a.1 + 58.0 * s;
    (top, (a.3 - (58.0 + 62.0) * s).max(1.0))
}
fn plus_rect(a: R, s: f32) -> R {
    (a.0 + 24.0 * s, a.1 + 22.0 * s, 29.0 * s, 29.0 * s)
}
fn check_rect(a: R, s: f32) -> R {
    (a.0 + a.2 - 53.0 * s, a.1 + 22.0 * s, 29.0 * s, 29.0 * s)
}
fn done_rect(a: R, s: f32) -> R {
    (a.0 + a.2 / 2.0 - 44.0 * s, a.1 + a.3 - 54.0 * s, 88.0 * s, 28.0 * s)
}

// The dot the window is centred on: it stops sliding near either end.
fn dot_centre(n: usize, pos: f32) -> f32 {
    if n <= DOTS_SHOWN { (n as f32 - 1.0) / 2.0 } else { pos.clamp(3.0, n as f32 - 4.0) }
}
/// Like iOS: at most seven dots, the current one larger and bright, shrinking towards ends that have more beyond.
fn dots(g: &mut Gfx, x: f32, cy: f32, n: usize, pos: f32, s: f32, al: f32) {
    let centre = dot_centre(n, pos);
    for i in (centre as i32 - 4).max(0)..(n as i32).min(centre as i32 + 6) {
        let from = (i as f32 - centre).abs();
        let mut size = 1.0f32;
        if n > DOTS_SHOWN {
            let more = if (i as f32) < centre { centre > 3.01 } else { centre < n as f32 - 4.01 };
            if more {
                size = (1.0 - (from - 1.0) * 0.32).clamp(0.0, 1.0);
            }
            if from > 3.0 {
                size *= (4.0 - from).max(0.0);
            }
        }
        if size < 0.05 {
            continue;
        }
        let k = (1.0 - (i as f32 - pos).abs()).max(0.0);
        let d = (3.6 + 1.4 * k) * s * size;
        g.fill_circle(x, cy + (i as f32 - centre) * 7.5 * s, d / 2.0, argb(((90.0 + 165.0 * k) * al) as u8, 255, 255, 255));
    }
}
