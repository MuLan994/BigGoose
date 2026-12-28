//! Panels of text the layer draws over the frame it presents: the settings
//! menu (`larp_hle::settings`) in the middle, the performance panel
//! ([`perf`]) in the top left corner, and the pipelines' progress
//! (`crate::pipeline`) across the bottom, each shown and hidden on
//! its own.
//! Drawn on the host side, at the output size, after the title's frame is
//! copied into the swap chain's buffer.
//!
//! A panel is opaque. It is drawn into pixels on the processor once per
//! change of its content, into an upload buffer of its own, and each
//! present while it shows copies that buffer into the back buffer
//! (`CopyTextureRegion`), on either path a picture reaches the swap chain
//! by (`Host::present`, and frame generation's own presents). With none
//! shown, the present reads one flag and nothing else is done; nothing runs
//! on the recording threads. The performance panel is rasterized and
//! uploaded by its own worker, so a present only records the copy.

pub mod advisor;
mod font;
pub mod locale;
mod moment;
pub mod perf;

use std::sync::{Mutex, OnceLock};
use std::sync::atomic::{AtomicBool, AtomicU32, AtomicU64, Ordering};
use std::time::{Duration, Instant};

/// The colour of a span of text.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Tone {
    Heading,
    Text,
    Dim,
    /// A value as it stands.
    Value,
    /// A value fixed elsewhere (by the environment).
    Fixed,
    /// "Takes effect at once".
    Now,
    /// "Takes effect at the next start".
    Later,
    /// A colour of its own (the performance panel's memory pools).
    Rgb([u8; 3]),
}

/// What a row is, which sets its height and its background.
#[derive(Debug, Clone, PartialEq, Eq)]
pub enum Band {
    Plain,
    /// The panel's title row.
    Title,
    /// F10's sidebar width, active page row and visible list range.
    Navigation { rail: u16, active: u16, first: u16, shown: u16, total: u16 },
    /// The row the cursor is on.
    Selected,
    /// A menu row with an inline track between two grid columns. The mark
    /// is in 65,535ths of the track.
    Slider { selected: bool, start: u16, end: u16, mark: u16 },
    /// A thin row with a line across.
    Rule,
    /// A bar graph across the row, oldest bar first, the newest against
    /// the right margin: each bar's height (255 the row's) and colour.
    /// Its spans are not drawn.
    Bars(Vec<(u8, Tone)>),
    /// A row of two lines' height whose first span is drawn at twice the
    /// size (each of its characters takes two columns); the other spans
    /// stand on its baseline.
    Head,
    /// A thin bar across the row, `thick` pixels high before scaling, a
    /// pixel below the row's top: a dim track, the parts laid on it from
    /// the left (each's length in 65,535ths of the track, and its colour),
    /// and a light mark across the row's height at `mark` (the same
    /// scale). The row is three pixels higher than the bar. Its spans are
    /// not drawn.
    Meter { parts: Vec<(u16, [u8; 3])>, mark: Option<u16>, thick: u8 },
}

/// Text at a column of the panel's grid.
#[derive(Debug, Clone, PartialEq)]
pub struct Span {
    pub column: u16,
    pub text: String,
    pub tone: Tone,
}

#[derive(Debug, Clone, PartialEq)]
pub struct Row {
    pub band: Band,
    pub spans: Vec<Span>,
}

/// A panel: rows of spans on a grid `columns` characters wide (what is
/// past the edge is cut).
#[derive(Debug, Clone, PartialEq)]
pub struct Panel {
    pub columns: u16,
    pub rows: Vec<Row>,
}

/// Each overlay owns an independent slot. Ctrl+F12 must not change F9's
/// visibility, reset the sampler, or overwrite a loading or settings panel.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
enum Place {
    Middle = 0,
    Corner = 1,
    Loading = 2,
    Marker = 3,
    Alert = 4,
}

// Fit F9 beside the menu or above the loading banner. Draw feedback last.
const PLACES: [Place; 5] = [Place::Middle, Place::Loading, Place::Corner, Place::Marker, Place::Alert];

/// A place's panel: whether it shows, and the panel with its number (one
/// more at each show, over all places).
struct Slot {
    shown: AtomicBool,
    panel: Mutex<Option<(u64, Panel)>>,
}

static SLOTS: [Slot; PLACES.len()] = [const { Slot { shown: AtomicBool::new(false), panel: Mutex::new(None) } }; PLACES.len()];
/// Whether any panel shows: the one thing the present reads while none does.
static SHOWN: AtomicBool = AtomicBool::new(false);
/// Held while a place's flag and [`SHOWN`] change together, so that one
/// place hiding does not clear [`SHOWN`] while the other is being shown.
static CHANGING: Mutex<()> = Mutex::new(());
static NUMBER: AtomicU64 = AtomicU64::new(0);

fn put(place: Place, mut panel: Panel) {
    // F9 localizes in the sampler, F10 before wrapping its help.
    if place == Place::Loading && locale::chinese() {
        locale::translate(&mut panel, place);
    }
    let slot = &SLOTS[place as usize];
    let number = NUMBER.fetch_add(1, Ordering::Relaxed) + 1;
    *slot.panel.lock().unwrap_or_else(|e| e.into_inner()) = Some((number, panel));
    mark_shown(place);
}

fn mark_shown(place: Place) {
    let slot = &SLOTS[place as usize];
    let _changing = CHANGING.lock().unwrap_or_else(|e| e.into_inner());
    slot.shown.store(true, Ordering::Release);
    SHOWN.store(true, Ordering::Release);
}

fn take_away(place: Place) {
    let _changing = CHANGING.lock().unwrap_or_else(|e| e.into_inner());
    SLOTS[place as usize].shown.store(false, Ordering::Release);
    SHOWN.store(SLOTS.iter().any(|s| s.shown.load(Ordering::Acquire)), Ordering::Release);
}

/// Shows `panel` in the middle from the next present on, in place of the
/// one shown there.
pub fn show(panel: Panel) {
    put(Place::Middle, panel);
}

/// Shows no panel in the middle from the next present on.
pub fn hide() {
    take_away(Place::Middle);
}

/// Shows `panel` in the top left corner from the next present on, in place
/// of the one shown there.
pub(crate) fn show_in_corner(panel: Panel) {
    put(Place::Corner, panel);
}

/// Shows no panel in the corner from the next present on.
pub(crate) fn hide_corner() {
    take_away(Place::Corner);
}

pub(crate) fn menu_shown() -> bool {
    SLOTS[Place::Middle as usize].shown.load(Ordering::Acquire)
}

pub(crate) fn show_alert(panel: Panel) {
    put(Place::Alert, panel);
}

pub(crate) fn hide_alert() {
    take_away(Place::Alert);
}

const MARKER_INTERVAL: Duration = Duration::from_secs(3);
const MARKER_VISIBLE: Duration = Duration::from_millis(1800);
static LAST_MARKER: Mutex<Option<Instant>> = Mutex::new(None);

fn accept_marker(last: &mut Option<Instant>, now: Instant) -> bool {
    if last.is_some_and(|then| now.saturating_duration_since(then) < MARKER_INTERVAL) {
        return false;
    }
    *last = Some(now);
    true
}

/// No screenshots, filenames or keyboard data are collected.
pub fn mark_moment() -> bool {
    let mut last = LAST_MARKER.lock().unwrap_or_else(|e| e.into_inner());
    if !accept_marker(&mut last, Instant::now()) {
        return false;
    }
    drop(last);
    moment::log();
    let text = if locale::chinese() { "已标记现场" } else { "Moment marked" };
    put(Place::Marker, Panel {
        columns: 4 + locale::display_width(text) as u16,
        rows: vec![Row { band: Band::Plain, spans: vec![
            Span { column: 0, text: "\u{e000}".into(), tone: Tone::Value },
            Span { column: 3, text: text.into(), tone: Tone::Now },
        ] }],
    });
    true
}

fn marker_visible() -> bool {
    if !SLOTS[Place::Marker as usize].shown.load(Ordering::Acquire) {
        return false;
    }
    let last = LAST_MARKER.lock().unwrap_or_else(|e| e.into_inner());
    if last.is_some_and(|then| then.elapsed() < MARKER_VISIBLE) {
        return true;
    }
    take_away(Place::Marker);
    false
}

/// F9 size relative to the monitor's text scale. At 96 DPI, 50% of the
/// normal 0.75 scale would be below the renderer's 0.5 glyph scale floor.
static PANEL_PERCENT: AtomicU32 = AtomicU32::new(100);

/// Resize the F9 panel on its next drawing, within 75% to 200%.
pub fn ask_panel_scale(percent: u32) {
    PANEL_PERCENT.store(percent.clamp(75, 200), Ordering::Relaxed);
}

/// The requested F9 size before fitting the panel to the output.
pub fn panel_scale() -> u32 {
    PANEL_PERCENT.load(Ordering::Relaxed)
}

/// Composite a full-width strip into the game's next presented frame.
pub(crate) fn show_loading(panel: Panel) {
    put(Place::Loading, panel);
}

pub(crate) fn hide_loading() {
    take_away(Place::Loading);
}

/// Whether a panel is to be drawn.
pub(crate) fn shown() -> bool {
    SHOWN.load(Ordering::Acquire)
}

/// A cell of the grid before scaling: the smoothed glyph (10 x 18) and a
/// pixel of space on either side and below it.
const CELL_W: u32 = 12;
const GLYPH_H: u32 = 18;
/// Rows' heights before scaling, and the panel's margin.
const ROW_H: u32 = 26;
const TITLE_H: u32 = 38;
const RULE_H: u32 = 12;
const MARGIN: u32 = 20;

/// How a panel is drawn: the scale of its pixels, and its spacing before
/// scaling.
#[derive(Debug, Clone, Copy, PartialEq)]
struct Look {
    /// Pixels of the picture for one before scaling; need not be whole.
    scale: f32,
    /// Around the rows, and between the panel's sides and its text.
    margin: u32,
    /// A plain row's height.
    row: u32,
    /// A line around the panel.
    border: bool,
}

impl Look {
    /// Menu grid before fractional scaling for smaller outputs.
    fn menu(scale: u32) -> Look {
        Look { scale: scale as f32, margin: MARGIN, row: ROW_H, border: true }
    }

    fn mini(scale: f32) -> Look {
        Look { scale, margin: 4, row: 22, border: false }
    }

    /// The corner panel: closer set, with a crisp launcher card border.
    fn corner(scale: f32) -> Look {
        Look { scale, margin: 12, row: 22, border: true }
    }

    /// A length before scaling, in the picture's pixels.
    fn px(&self, v: u32) -> u32 {
        (v as f32 * self.scale).round() as u32
    }
}

/// Theme palette for all in-game overlays (F9 performance HUD, F10 settings
/// menu, and pipeline compilation banner). The launcher supplies its
/// own palette via `LARP_OVERLAY_THEME`; previews use the same fallback.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
struct OverlayPalette {
    bg: [u8; 3],
    bg_elevated: [u8; 3],
    surface: [u8; 3],
    surface_hover: [u8; 3],
    border: [u8; 3],
    border_strong: [u8; 3],
    fg: [u8; 3],
    fg_muted: [u8; 3],
    fg_subtle: [u8; 3],
    accent: [u8; 3],
    ok: [u8; 3],
    warn: [u8; 3],
    danger: [u8; 3],
}

fn blend(a: [u8; 3], b: [u8; 3], t: f32) -> [u8; 3] {
    std::array::from_fn(|i| (f32::from(a[i]) + (f32::from(b[i]) - f32::from(a[i])) * t).round().clamp(0.0, 255.0) as u8)
}

fn parse_hex_rgb(value: &str) -> Option<[u8; 3]> {
    let hex = value.trim().strip_prefix('#').unwrap_or(value.trim());
    if hex.len() != 6 {
        return None;
    }
    let r = u8::from_str_radix(&hex[0..2], 16).ok()?;
    let g = u8::from_str_radix(&hex[2..4], 16).ok()?;
    let b = u8::from_str_radix(&hex[4..6], 16).ok()?;
    Some([r, g, b])
}

impl OverlayPalette {
    const BIGGOOSE: Self = Self {
        bg: [16,18,28], bg_elevated: [20,23,36], surface: [27,32,48],
        surface_hover: [40,51,74], border: [44,50,70], border_strong: [75,89,117],
        fg: [247,246,250], fg_muted: [169,177,200], fg_subtle: [137,148,175],
        accent: [164,207,255], ok: [121,232,198], warn: [255,178,140], danger: [255,153,145],
    };
    const EMBER: Self = Self {
        bg: [0x0c, 0x0b, 0x0a],
        bg_elevated: [0x14, 0x12, 0x10],
        surface: [0x1c, 0x19, 0x17],
        surface_hover: [0x26, 0x22, 0x1f],
        border: [0x2a, 0x25, 0x22],
        border_strong: [0x43, 0x3b, 0x35],
        fg: [0xf5, 0xf2, 0xee],
        fg_muted: [0xa8, 0x9f, 0x96],
        fg_subtle: [0x73, 0x6a, 0x62],
        accent: [0xf9, 0x73, 0x16],
        ok: [0x4a, 0xde, 0x80],
        warn: [0xfb, 0xbf, 0x24],
        danger: [0xf8, 0x71, 0x71],
    };

    const OBSIDIAN: Self = Self {
        bg: [0x0c, 0x0c, 0x0c],
        bg_elevated: [0x12, 0x12, 0x12],
        surface: [0x18, 0x18, 0x18],
        surface_hover: [0x22, 0x22, 0x22],
        border: [0x26, 0x26, 0x26],
        border_strong: [0x3e, 0x3e, 0x3e],
        fg: [0xf2, 0xf2, 0xf2],
        fg_muted: [0xa3, 0xa3, 0xa3],
        fg_subtle: [0x6e, 0x6e, 0x6e],
        accent: [0xf5, 0xf5, 0xf5],
        ok: [0x7f, 0xa6, 0x8a],
        warn: [0xbf, 0xa0, 0x6c],
        danger: [0xbf, 0x75, 0x75],
    };

    const PAPER: Self = Self {
        bg: [0xf7, 0xf6, 0xf3],
        bg_elevated: [0xfd, 0xfd, 0xfc],
        surface: [0xef, 0xed, 0xe8],
        surface_hover: [0xe5, 0xe2, 0xdb],
        border: [0xde, 0xdb, 0xd4],
        border_strong: [0xb5, 0xb0, 0xa6],
        fg: [0x14, 0x14, 0x13],
        fg_muted: [0x52, 0x50, 0x4c],
        fg_subtle: [0x82, 0x7f, 0x78],
        accent: [0x14, 0x14, 0x13],
        ok: [0x3f, 0x6b, 0x4b],
        warn: [0x8f, 0x6c, 0x2e],
        danger: [0x94, 0x3d, 0x3d],
    };

    const ZINC: Self = Self {
        bg: [0x18, 0x18, 0x1b],
        bg_elevated: [0x1f, 0x1f, 0x23],
        surface: [0x27, 0x27, 0x2c],
        surface_hover: [0x31, 0x31, 0x38],
        border: [0x32, 0x32, 0x3a],
        border_strong: [0x4d, 0x4d, 0x59],
        fg: [0xf4, 0xf4, 0xf6],
        fg_muted: [0xa1, 0xa1, 0xaa],
        fg_subtle: [0x71, 0x71, 0x7a],
        accent: [0xf4, 0xf4, 0xf6],
        ok: [0x7e, 0xa6, 0x8d],
        warn: [0xc2, 0xa4, 0x6e],
        danger: [0xc2, 0x78, 0x7c],
    };

    const CHALK: Self = Self {
        bg: [0xe6, 0xe6, 0xe4],
        bg_elevated: [0xf0, 0xf0, 0xee],
        surface: [0xdc, 0xdc, 0xd9],
        surface_hover: [0xd0, 0xd0, 0xcc],
        border: [0xc4, 0xc4, 0xc0],
        border_strong: [0x92, 0x92, 0x8d],
        fg: [0x17, 0x17, 0x17],
        fg_muted: [0x4a, 0x4a, 0x48],
        fg_subtle: [0x72, 0x72, 0x6f],
        accent: [0x1a, 0x1a, 0x1a],
        ok: [0x38, 0x61, 0x44],
        warn: [0x87, 0x64, 0x28],
        danger: [0x8c, 0x38, 0x38],
    };

    const INK: Self = Self {
        bg: [0x00, 0x00, 0x00],
        bg_elevated: [0x08, 0x08, 0x08],
        surface: [0x11, 0x11, 0x11],
        surface_hover: [0x1d, 0x1d, 0x1d],
        border: [0x2c, 0x2c, 0x2c],
        border_strong: [0x68, 0x68, 0x68],
        fg: [0xff, 0xff, 0xff],
        fg_muted: [0xc2, 0xc2, 0xc2],
        fg_subtle: [0x80, 0x80, 0x80],
        accent: [0xff, 0xff, 0xff],
        ok: [0xff, 0xff, 0xff],
        warn: [0xb8, 0xb8, 0xb8],
        danger: [0xff, 0xff, 0xff],
    };

    fn from_preset(name: &str) -> Option<Self> {
        match name.trim().to_ascii_lowercase().as_str() {
            "ember" => Some(Self::EMBER),
            "obsidian" => Some(Self::OBSIDIAN),
            "paper" => Some(Self::PAPER),
            "zinc" => Some(Self::ZINC),
            "chalk" => Some(Self::CHALK),
            "ink" => Some(Self::INK),
            _ => None,
        }
    }

    fn parse(spec: &str) -> Self {
        let mut p = Self::EMBER;
        for part in spec.split(';').map(str::trim).filter(|s| !s.is_empty()) {
            if let Some((key, val)) = part.split_once('=') {
                if key.eq_ignore_ascii_case("preset") {
                    if let Some(preset) = Self::from_preset(val) {
                        p = preset;
                    }
                    continue;
                }
                let Some(rgb) = parse_hex_rgb(val) else { continue };
                match key.trim().to_ascii_lowercase().as_str() {
                    "bg" => p.bg = rgb,
                    "bg-elevated" => p.bg_elevated = rgb,
                    "surface" => p.surface = rgb,
                    "surface-hover" => p.surface_hover = rgb,
                    "border" => p.border = rgb,
                    "border-strong" => p.border_strong = rgb,
                    "fg" => p.fg = rgb,
                    "fg-muted" => p.fg_muted = rgb,
                    "fg-subtle" => p.fg_subtle = rgb,
                    "accent" => p.accent = rgb,
                    "ok" => p.ok = rgb,
                    "warn" => p.warn = rgb,
                    "danger" => p.danger = rgb,
                    _ => {}
                }
            } else if let Some(preset) = Self::from_preset(part) {
                p = preset;
            }
        }
        p
    }

    fn selected_band(&self) -> [u8; 3] {
        blend(self.surface, self.accent, 0.20)
    }

    fn text(&self) -> [u8; 3] {
        blend(self.fg, self.fg_muted, 0.12)
    }
}

fn palette() -> &'static OverlayPalette {
    static PALETTE: OnceLock<OverlayPalette> = OnceLock::new();
    PALETTE.get_or_init(|| {
        std::env::var("LARP_OVERLAY_THEME")
            .ok()
            .filter(|s| !s.trim().is_empty())
            .map(|s| OverlayPalette::parse(&s))
            .unwrap_or(OverlayPalette::BIGGOOSE)
    })
}

pub(crate) fn ok_rgb() -> [u8; 3] {
    palette().ok
}

pub(crate) fn danger_rgb() -> [u8; 3] {
    palette().danger
}

pub(crate) fn warn_rgb() -> [u8; 3] {
    palette().warn
}

pub(crate) fn free_rgb() -> [u8; 3] {
    palette().border_strong
}

pub(crate) fn other_rgb() -> [u8; 3] {
    palette().fg_subtle
}

pub(crate) fn unnamed_rgb() -> [u8; 3] {
    palette().surface_hover
}

fn tone(p: &OverlayPalette, t: Tone) -> [u8; 3] {
    match t {
        Tone::Heading => p.fg,
        Tone::Text => p.text(),
        Tone::Dim => p.fg_muted,
        Tone::Value => p.accent,
        Tone::Fixed => p.warn,
        Tone::Now => p.ok,
        Tone::Later => p.warn,
        Tone::Rgb(colour) => colour,
    }
}

fn row_height(band: &Band, look: &Look) -> u32 {
    match band {
        Band::Title | Band::Navigation { .. } => TITLE_H,
        Band::Rule => RULE_H,
        Band::Bars(_) | Band::Head => 2 * look.row,
        Band::Meter { thick, .. } => u32::from(*thick) + 3,
        Band::Plain | Band::Selected | Band::Slider { .. } => look.row,
    }
}

/// Where the first row starts before scaling: a title row against the
/// border, any other a margin below it.
fn top(panel: &Panel, look: &Look) -> u32 {
    if panel.rows.first().is_some_and(|r| matches!(r.band, Band::Title | Band::Navigation { .. })) { 1 } else { look.margin }
}

/// The panel's size in pixels before scaling.
fn size(panel: &Panel, look: &Look) -> (u32, u32) {
    let width = 2 * look.margin + u32::from(panel.columns) * CELL_W;
    let height = top(panel, look) + look.margin + panel.rows.iter().map(|r| row_height(&r.band, look)).sum::<u32>();
    (width, height)
}

/// Keep the whole settings card within the output. Mouse hit testing
/// must use this exact fit and the same rounded pixel extent as raster().
fn menu_look(panel: &Panel, width: u32, height: u32) -> Option<Look> {
    let mut look = Look::menu(1);
    let (w, h) = size(panel, &look);
    let preferred = (height as f32 / 960.0).max(1.0);
    look.scale = preferred.min(width as f32 * 0.94 / w as f32).min(height as f32 * 0.94 / h as f32);
    (look.scale >= 0.5).then_some(look)
}

fn rail_columns(panel: &Panel) -> u16 {
    match panel.rows.first().map(|r| &r.band) {
        Some(Band::Navigation { rail, .. }) => *rail,
        _ => 0,
    }
}

/// The pointer's fractional column on the settings slider row. During a
/// drag keep tracking horizontally even if the pointer leaves the row.
/// The cursor is normalized to the client area, which may stretch the output.
pub fn menu_slider_column(output: (u32, u32), cursor: [f32; 2], dragging: bool) -> Option<f32> {
    let slot = &SLOTS[Place::Middle as usize];
    if !slot.shown.load(Ordering::Acquire) {
        return None;
    }
    let guard = slot.panel.lock().unwrap_or_else(|e| e.into_inner());
    slider_column(&guard.as_ref()?.1, output, cursor, dragging)
}

fn slider_column(panel: &Panel, (width, height): (u32, u32), [x, y]: [f32; 2], dragging: bool) -> Option<f32> {
    let look = menu_look(panel, width, height)?;
    let (w, h) = size(panel, &look);
    let local = |v: f32, output, extent| {
        (v * output as f32 - ((output - look.px(extent)) / 2) as f32) / look.scale
    };
    let y = local(y, height, h);
    let mut at = top(panel, &look);
    for row in &panel.rows {
        let bottom = at + row_height(&row.band, &look);
        if matches!(row.band, Band::Slider { .. }) && (dragging || (at as f32..bottom as f32).contains(&y)) {
            return Some((local(x, width, w) - look.margin as f32) / CELL_W as f32 - f32::from(rail_columns(panel)));
        }
        at = bottom;
    }
    None
}

/// A panel drawn: `width` x `height` pixels, RGB, rows top to bottom.
pub(crate) struct Picture {
    pub(crate) width: u32,
    pub(crate) height: u32,
    pub(crate) pixels: Vec<[u8; 3]>,
}

/// Draws `panel` as `look` has it. An edge is its place before scaling
/// times the look's scale, rounded to a pixel. A glyph's pixels are laid
/// over the picture by how much of each of the picture's they cover, so
/// text keeps its shape at a scale that is not whole; at a whole scale
/// every pixel is covered wholly or not at all.
fn raster(panel: &Panel, look: Look) -> Picture {
    raster_with_palette(panel, look, palette())
}

/// Flat interior and clipped corners. All coordinates are in output pixels.
fn rounded(
    fill: &mut impl FnMut(u32, u32, u32, u32, [u8; 3]),
    [x0, y0, x1, y1]: [u32; 4],
    radius: u32,
    colour: [u8; 3],
) {
    let r = radius.min(x1.saturating_sub(x0) / 2).min(y1.saturating_sub(y0) / 2);
    fill(x0, y0 + r, x1, y1 - r, colour);
    for i in 0..r {
        let d = r - 1 - i;
        let inset = r - (r * r - d * d).isqrt();
        fill(x0 + inset, y0 + i, x1 - inset, y0 + i + 1, colour);
        fill(x0 + inset, y1 - i - 1, x1 - inset, y1 - i, colour);
    }
}

fn raster_with_palette(panel: &Panel, look: Look, p: &OverlayPalette) -> Picture {
    let (w, h) = size(panel, &look);
    let px = |v: u32| look.px(v);
    let (width, height) = (px(w).max(1), px(h).max(1));
    let one = px(1).max(1);
    let mut pixels = vec![p.bg; (width * height) as usize];
    let mut fill = |x0: u32, y0: u32, x1: u32, y1: u32, colour: [u8; 3]| {
        let (x0, x1) = (x0.min(width), x1.min(width));
        for y in y0..y1.min(height) {
            let row = (y * width) as usize;
            if x0 < x1 {
                pixels[row + x0 as usize..row + x1 as usize].fill(colour);
            }
        }
    };
    if look.border {
        fill(0, 0, width, one, p.border_strong);
        fill(0, height - one, width, height, p.border_strong);
        fill(0, 0, one, height, p.border_strong);
        fill(width - one, 0, width, height, p.border_strong);
    }
    let mut y = top(panel, &look);
    // Text, drawn once the bands are down: column, top before scaling, the
    // glyphs' size (1, or 2 for a head row's first span), text, colour.
    let mut texts: Vec<(u32, u32, u32, &str, [u8; 3])> = Vec::new();
    let rail = u32::from(rail_columns(panel)) * CELL_W;
    let content = if rail == 0 { one } else { px(rail + look.margin / 2) };
    let nav = panel.rows.first().and_then(|r| match r.band {
        Band::Navigation { active, first, shown, total, .. } => Some((active, first, shown, total)),
        _ => None,
    });
    if let Some((_, first, shown, total)) = nav {
        fill(one, one, content, height - one, p.bg_elevated);
        fill(content, one, content + one, height - one, p.border);
        // The first three rows are title, subtitle and divider.
        if total > shown && shown > 0 {
            let track = y + TITLE_H + look.row + RULE_H;
            let len = u32::from(shown) * look.row;
            let thumb = (len * u32::from(shown) / u32::from(total)).max(10).min(len);
            let at = track + (len - thumb) * u32::from(first.min(total - shown)) / u32::from(total - shown);
            let right = width - px(7);
            let left = right.saturating_sub(px(3).max(1));
            fill(left, px(track), right, px(track + len), p.surface_hover);
            fill(left, px(at), right, px(at + thumb), p.accent);
        }
    }
    for (index, row) in panel.rows.iter().enumerate() {
        let rh = row_height(&row.band, &look);
        let (y0, y1) = (px(y), px(y + rh));
        if let Some((active, _, shown, _)) = nav {
            if usize::from(active) == index {
                let left = px(10);
                rounded(&mut fill, [left, px(y.saturating_sub(4)), content.saturating_sub(left), px(y + rh + 4)], px(8), p.selected_band());
                rounded(&mut fill, [left, px(y + 4), left + px(4), px(y + rh - 4)], px(2), p.accent);
            }
            // Page glyphs occupy the reserved gutter. Avoid depending on a
            // particular Windows icon font, including at fractional scales.
            if matches!(index, 3 | 5 | 7) && row.spans.iter().any(|s| s.column == 2) {
                let ink = if usize::from(active) == index { p.accent } else { p.fg_muted };
                let (x, mid) = (look.margin + 1, y + rh / 2 - 8);
                let mut stroke = |u: u32, v: u32, dx: u32, dy: u32| {
                    fill(px(x+u), px(mid+v), px(x+u+dx).max(px(x+u)+1), px(mid+v+dy).max(px(mid+v)+1), ink);
                };
                match index {
                    3 => {
                        stroke(0, 1, 16, 2); stroke(0, 10, 16, 2);
                        stroke(0, 3, 2, 7); stroke(14, 3, 2, 7);
                        stroke(7, 12, 2, 2); stroke(4, 14, 8, 2);
                    }
                    5 => {
                        for (u, v) in [(4, 2), (10, 7), (6, 12)] {
                            stroke(0, v, 16, 1); stroke(u, v-1, 3, 3);
                        }
                    }
                    _ => {
                        for v in [3, 7] {
                            for u in [0, 4, 8, 12] { stroke(u, v, 3, 2); }
                        }
                        stroke(2, 11, 11, 2);
                    }
                }
            }
            if (3..3 + usize::from(shown)).contains(&index) && index % 2 == 1 {
                fill(content + one, y0, width.saturating_sub(px(12)), y1, blend(p.bg, p.surface, 0.42));
            }
            if index + 1 == panel.rows.len() {
                fill(one, y0, width - one, height - one, p.bg_elevated);
            } else if index > 2 && index + 1 < panel.rows.len() && row.band == Band::Rule {
                fill(content + one, y1, width - one, height - one, p.bg_elevated);
                fill(px(look.margin), px(y + rh / 2), content.saturating_sub(px(look.margin)), px(y + rh / 2) + one, p.border);
            }
        } else if row.band == Band::Plain && row.spans.first().is_some_and(|s| s.column == 1)
            && let Some(Band::Meter { parts, thick: 2, .. }) = panel.rows.get(index + 1).map(|r| &r.band)
            && let Some(&(_, colour)) = parts.first()
        {
            let x = px(look.margin);
            rounded(&mut fill, [x, px(y + rh / 2 - 3), x + px(7), px(y + rh / 2 + 4)], px(2), colour);
        }
        match &row.band {
            Band::Navigation { .. } => {
                fill(content + one, y0, width - one, y1, p.surface);
                fill(one, y1.saturating_sub(one), width - one, y1, p.border);
            }
            Band::Title => {
                fill(one, y0, width - one, y1, p.bg_elevated);
                fill(one, y1.saturating_sub(one), width - one, y1, p.border);
            }
            Band::Selected | Band::Slider { selected: true, .. } => {
                let left = px(rail + look.margin);
                let right = width.saturating_sub(px(look.margin));
                rounded(&mut fill, [left, y0, right, y1], px(6), p.selected_band());
                rounded(&mut fill, [left, px(y + 3), left + px(4), px(y + rh - 3)], px(2), p.accent);
            }
            Band::Rule => {
                let line = px(y + rh / 2);
                fill(px(rail + look.margin), line, width - px(look.margin), line + one, p.border);
            }
            Band::Bars(bars) => {
                // A baseline, and the bars standing on it in slots of three
                // (two of bar, one of gap) before scaling.
                let (left, right) = (look.margin, w - look.margin);
                let base = y + rh - 1;
                for guide in [1, 2] {
                    let line = px(y + rh * guide / 3);
                    fill(px(left), line, px(right), line + one, p.surface);
                }
                fill(px(left), px(base), px(right), y1, p.border);
                let shown = bars.len().min(((right - left) / 3) as usize);
                let mut x = right - shown as u32 * 3;
                for &(tall, tone_of) in &bars[bars.len() - shown..] {
                    let bar = (u32::from(tall) * (rh - 2) / 255).max(u32::from(tall > 0));
                    fill(px(x), px(base - bar), px(x + 2), px(base), tone(p, tone_of));
                    x += 3;
                }
                y += rh;
                continue;
            }
            Band::Meter { parts, mark, thick } => {
                let (left, right) = (px(look.margin), px(w - look.margin));
                let (top, bottom) = (px(y + 1), px(y + 1 + u32::from(*thick)));
                let bottom = bottom.max(top + 1);
                fill(left, top, right, bottom, p.surface);
                let along = |at: u64| left + (at * u64::from(right - left) / u64::from(u16::MAX)) as u32;
                let mut at = 0u64;
                for &(len, colour) in parts {
                    let next = (at + u64::from(len)).min(u64::from(u16::MAX));
                    fill(along(at), top, along(next), bottom, colour);
                    at = next;
                }
                if let Some(mark) = mark {
                    let x = along(u64::from(*mark)).min(right - one);
                    fill(x, y0, x + one, y1, p.fg);
                }
                y += rh;
                continue;
            }
            Band::Plain | Band::Head | Band::Slider { selected: false, .. } => {}
        }
        if let Band::Slider { start, end, mark, .. } = row.band {
            let edge = |col| px(look.margin + u32::from(col) * CELL_W);
            let (left, right) = (edge(start), edge(end));
            let mid = y + rh / 2;
            fill(left, px(mid - 2), right, px(mid + 2), p.border_strong);
            let x = left + (u64::from(right.saturating_sub(left)) * u64::from(mark) / u64::from(u16::MAX)) as u32;
            fill(left, px(mid - 2), x, px(mid + 2), p.accent);
            rounded(&mut fill, [x.saturating_sub(px(8)), px(mid - 8), x + px(8), px(mid + 8)], px(8), p.accent);
            rounded(&mut fill, [x.saturating_sub(px(5)), px(mid - 5), x + px(5), px(mid + 5)], px(5), p.fg);
        }
        // Glyphs sit in the middle of their row. In a head row the first
        // span's are twice the size and the others stand on its baseline (a
        // glyph's is 14 of its 18 rows down).
        let head = row.band == Band::Head;
        let first = y + rh.saturating_sub(GLYPH_H * if head { 2 } else { 1 }) / 2;
        for (n, span) in row.spans.iter().enumerate() {
            let (big, at) = match (head, n) {
                (true, 0) => (2, first),
                (true, _) => (1, first + 14),
                (false, _) => (1, first),
            };
            let colour = tone(p, span.tone);
            if (matches!(row.band, Band::Title | Band::Navigation { .. }) && matches!(span.tone, Tone::Now | Tone::Dim | Tone::Value))
                || (nav.is_some() && span.tone == Tone::Now && span.column >= 76 && !span.text.is_empty()) {
                let left = look.margin + u32::from(span.column) * CELL_W;
                let right = left + locale::display_width(&span.text) as u32 * CELL_W;
                let pad = if rh == TITLE_H { 7 } else { 2 };
                rounded(&mut fill, [px(left.saturating_sub(8)), px(y + pad), px(right + 8).min(width - one), px(y + rh - pad)],
                    px(9), blend(p.surface, colour, 0.12));
            }
            texts.push((u32::from(span.column), at, big, span.text.as_str(), colour));
        }
        y += rh;
    }
    if look.border {
        let stripe = px(2).max(1);
        let end = if rail == 0 { px(look.margin + 5 * CELL_W) } else { content };
        fill(one, one, end.min(width.saturating_sub(one)), (one + stripe).min(height), p.accent);
    }
    for (column, top, big, text, colour) in texts {
        let mut next = column;
        for c in text.chars() {
            let column = next;
            let cells = locale::char_width(c) as u32 * big;
            next += cells;
            if next > u32::from(panel.columns) {
                break;
            }
            if c == ' ' {
                continue;
            }
            // Two cells reserved for the Biggoose mark on in-game panels.
            if c == '\u{e000}' {
                const MARK: [&str; 16] = [
                    "            +++++  ",
                    "           +++++++ ",
                    "          +++++.++ ",
                    "          ++++++++>",
                    "          ++++++>>>",
                    "           ++++    ",
                    "++         ++++    ",
                    " ++++++   ++++++   ",
                    "  +++++++++++++++  ",
                    "    ++......+++++  ",
                    " ++ +++++..++++++  ",
                    "  +++++...+++++++  ",
                    "  ++++++++++++++   ",
                    "   ++++++++++++    ",
                    "     ++++++++      ",
                    "                   ",
                ];
                let left = look.margin + column * CELL_W;
                for (row, line) in MARK.iter().enumerate() {
                    for (col, b) in line.bytes().enumerate() {
                        let ink = match b {
                            b'+' => [136,199,255], b'>' => [255,192,135], b'.' => [20,35,57], _ => continue
                        };
                        let (x, y) = (left + col as u32, top + row as u32 + 1);
                        // The beak is only two source rows tall. Keep fine details at fractional scales.
                        for yy in px(y)..px(y + 1).max(px(y) + 1).min(height) {
                            for xx in px(x)..px(x + 1).max(px(x) + 1).min(width) {
                                pixels[(yy * width + xx) as usize] = ink;
                            }
                        }
                    }
                }
                continue;
            }
            // Native monospace glyphs at readable sizes. The pixel font
            // remains available for very small outputs and non-Windows hosts.
            if !c.is_ascii() || (look.border && look.scale * big as f32 >= 0.75) {
                let left = look.margin + column * CELL_W;
                let (x0, y0) = (px(left), px(top));
                let cell_w_px = px(cells * CELL_W).max(1);
                let cell_h_px = px(GLYPH_H * big).max(1);
                if let Some(mask) = font::rasterize_unicode(c, cell_w_px, cell_h_px) {
                    let x1 = (x0 + cell_w_px).min(width);
                    let y1 = (y0 + cell_h_px).min(height);
                    for y in y0..y1 {
                        let my = (y - y0) as usize;
                        for x in x0..x1 {
                            let mx = (x - x0) as usize;
                            let alpha = mask[my * cell_w_px as usize + mx];
                            if alpha > 0 {
                                let cover = f32::from(alpha) / 255.0;
                                let at = (y * width + x) as usize;
                                let under = pixels[at];
                                pixels[at] = std::array::from_fn(|n| {
                                    (f32::from(under[n]) + (f32::from(colour[n]) - f32::from(under[n])) * cover).round()
                                        as u8
                                });
                            }
                        }
                    }
                    continue;
                }
            }
            let glyph = font::glyph(c);
            let left = look.margin + column * CELL_W + big;
            // The picture's pixels for one of the glyph's.
            let k = look.scale * big as f32;
            let (x0, y0) = (px(left), px(top));
            // Sampling below uses the rounded origin. Rounding the far
            // edge separately can lose the final partial column or row.
            let x1 = (x0 + (glyph[0].len() as f32 * k).ceil() as u32).min(width);
            let y1 = (y0 + (GLYPH_H as f32 * k).ceil() as u32).min(height);
            for y in y0..y1 {
                let (v0, v1) = ((y - y0) as f32 / k, (y + 1 - y0) as f32 / k);
                for x in x0..x1 {
                    let (u0, u1) = ((x - x0) as f32 / k, (x + 1 - x0) as f32 / k);
                    let mut cover = 0.0f32;
                    for gy in (v0 as usize)..glyph.len().min(v1.ceil() as usize) {
                        let tall = v1.min(gy as f32 + 1.0) - v0.max(gy as f32);
                        for gx in (u0 as usize)..glyph[gy].len().min(u1.ceil() as usize) {
                            if glyph[gy][gx] {
                                cover += tall * (u1.min(gx as f32 + 1.0) - u0.max(gx as f32));
                            }
                        }
                    }
                    let cover = (cover / ((u1 - u0) * (v1 - v0))).clamp(0.0, 1.0);
                    if cover > 0.0 {
                        let at = (y * width + x) as usize;
                        let under = pixels[at];
                        pixels[at] = std::array::from_fn(|n| {
                            (f32::from(under[n]) + (f32::from(colour[n]) - f32::from(under[n])) * cover).round() as u8
                        });
                    }
                }
            }
        }
    }
    Picture {
        width,
        height,
        pixels,
    }
}

/// How a back buffer's texel is laid out.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub(crate) enum Texel {
    Rgba8,
    Bgra8,
    Rgb10a2,
    /// Four half floats; the colours are made linear.
    Rgba16f,
}

impl Texel {
    pub(crate) fn bytes(self) -> usize {
        if self == Texel::Rgba16f { 8 } else { 4 }
    }
}

/// An f32 in [0, 1] as an IEEE half (normal values and zero only).
fn half(v: f32) -> u16 {
    if v <= 0.0 {
        return 0;
    }
    let bits = v.to_bits();
    let exp = ((bits >> 23) & 0xFF) as i32 - 127 + 15;
    if exp <= 0 {
        return 0;
    }
    ((exp as u16) << 10) | ((bits >> 13) & 0x3FF) as u16
}

/// Writes `picture` into `to`, rows `pitch` bytes apart, as `texel`s.
/// The colours are display values: stored as they are in the eight- and
/// ten-bit formats (which the title's frame fills with display values),
/// made linear for the float one.
///
/// # Safety
/// `to` must be writable for `pitch * picture.height` bytes, and `pitch`
/// at least `picture.width * texel.bytes()`.
pub(crate) unsafe fn encode(picture: &Picture, texel: Texel, to: *mut u8, pitch: usize) {
    let pq = (texel == Texel::Rgb10a2 && crate::hdr::hdr_active()).then(crate::hdr::paper_white);
    let mut pq_cache: std::collections::HashMap<[u8; 3], u32> = std::collections::HashMap::new();
    let linear = |v: u8| {
        let c = f32::from(v) / 255.0;
        if c <= 0.04045 {
            c / 12.92
        } else {
            ((c + 0.055) / 1.055).powf(2.4)
        }
    };
    for y in 0..picture.height as usize {
        let row = &picture.pixels[y * picture.width as usize..(y + 1) * picture.width as usize];
        // SAFETY: inside the caller's rows.
        let out = unsafe { to.add(y * pitch) };
        for (x, &[r, g, b]) in row.iter().enumerate() {
            // SAFETY: as above; `x` is below the width.
            unsafe {
                match texel {
                    Texel::Rgba8 => out
                        .add(4 * x)
                        .cast::<[u8; 4]>()
                        .write_unaligned([r, g, b, 255]),
                    Texel::Bgra8 => out
                        .add(4 * x)
                        .cast::<[u8; 4]>()
                        .write_unaligned([b, g, r, 255]),
                    Texel::Rgb10a2 => {
                        let ten = |v: u8| u32::from(v) * 1023 / 255;
                        let v = match pq {
                            Some(white) => *pq_cache
                                .entry([r, g, b])
                                .or_insert_with(|| crate::hdr::pq_word([r, g, b], white)),
                            None => ten(r) | ten(g) << 10 | ten(b) << 20 | 3 << 30,
                        };
                        out.add(4 * x).cast::<u32>().write_unaligned(v);
                    }
                    Texel::Rgba16f => {
                        let v = [half(linear(r)), half(linear(g)), half(linear(b)), half(1.0)];
                        out.add(8 * x).cast::<[u16; 4]>().write_unaligned(v);
                    }
                }
            }
        }
    }
}

/// Snapshot the new panel under the same lock as its generation. Fitting,
/// rasterizing and uploading all happen after releasing the lock.
fn changed_panel(place: Place, drawn: u64) -> Option<(u64, Panel)> {
    let panel = SLOTS[place as usize].panel.lock().unwrap_or_else(|e| e.into_inner());
    let (number, panel) = panel.as_ref()?;
    (*number != drawn).then(|| (*number, panel.clone()))
}

pub(crate) use copy::record;
use copy::{Output as CornerOutput, Prepared, prepare_corner};

/// The copy of the drawn panel into the back buffer (D3D12).
mod copy {
    use std::sync::Mutex;

    use windows::Win32::Graphics::Direct3D12::*;
    use windows::Win32::Graphics::Dxgi::Common::*;

    use super::{Look, PLACES, Panel, Picture, Place, SLOTS, Texel, changed_panel, encode, menu_look, perf, raster, size};

    /// A place's drawn panel: an upload buffer laid out as a texture of the
    /// back buffer's format, for one output, and the number of the panel in
    /// it. A changed panel is drawn into a new buffer; the one before lives
    /// on with the lists that copy from it.
    struct Drawn {
        output: Output,
        panel: Option<Prepared>,
        number: u64,
    }

    /// Both drawing paths key their uploads by the same snapshot. A size
    /// change also prevents the worker from publishing an old F9 upload.
    #[derive(Clone, Copy, Debug, PartialEq, Eq)]
    pub(super) struct Output {
        width: u32,
        height: u32,
        format: DXGI_FORMAT,
        panel_percent: Option<u32>,
    }

    impl Output {
        fn new(place: Place, width: u32, height: u32, format: DXGI_FORMAT) -> Self {
            Self { width, height, format, panel_percent: (place == Place::Corner).then(super::panel_scale) }
        }
    }

    #[derive(Clone)]
    pub(super) struct Prepared {
        buffer: ID3D12Resource,
        footprint: D3D12_PLACED_SUBRESOURCE_FOOTPRINT,
        inset: u32,
        strips: Option<std::sync::Arc<[D3D12_BOX]>>,
    }

    /// Between the corner's panel and the output's edges, before scaling.
    const CORNER_INSET: u32 = 16;

    /// Account for monitor DPI and stretching the back buffer into the
    /// window. Keep the original eighths at 100%. Sixteenths give exact
    /// 75% and 125% steps at 96 DPI.
    fn scale_for(dpi: u32, client_height: u32, back_height: u32, percent: u32) -> f32 {
        const AT_96_DPI: f32 = 0.75;
        let stretch = if client_height > 0 { back_height as f32 / client_height as f32 } else { 1.0 };
        let asked = percent as f32 / 100.0;
        let steps = if percent == 100 { 8.0 } else { 16.0 };
        ((dpi as f32 / 96.0 * AT_96_DPI * stretch * asked * steps).round() / steps).clamp(0.5, 4.0)
    }

    static DRAWN: [Mutex<Option<Drawn>>; PLACES.len()] = [const { Mutex::new(None) }; PLACES.len()];

    fn texel(format: DXGI_FORMAT) -> Option<Texel> {
        Some(match format {
            DXGI_FORMAT_R8G8B8A8_UNORM => Texel::Rgba8,
            DXGI_FORMAT_B8G8R8A8_UNORM => Texel::Bgra8,
            DXGI_FORMAT_R10G10B10A2_UNORM => Texel::Rgb10a2,
            DXGI_FORMAT_R16G16B16A16_FLOAT => Texel::Rgba16f,
            _ => return None,
        })
    }

    fn corner_look(panel: &Panel, output: Output) -> Option<Look> {
        let (dpi, client_height) = crate::host::shown_dpi().unwrap_or((96, output.height));
        fit_corner(panel, output, dpi, client_height)
    }

    // Use the available width for the progress track, not for enlarging
    // text on ultrawide monitors. Right-aligned values stay at the far edge.
    fn loading_strip(mut panel: Panel, width: u32, height: u32) -> Option<Picture> {
        let mut look = Look { scale: 1.0, margin: 16, row: 24, border: false };
        let target = (height as f32 / 960.0).clamp(0.875, 2.25);
        let columns = ((width as f32 / target - 2.0 * look.margin as f32) / super::CELL_W as f32).ceil() as u16;
        let extra = columns.saturating_sub(panel.columns);
        for row in &mut panel.rows {
            for span in &mut row.spans {
                if span.column > 0 && span.column as usize + super::locale::display_width(&span.text) == panel.columns as usize {
                    span.column += extra;
                }
            }
        }
        panel.columns += extra;
        let (w, h) = size(&panel, &look);
        look.scale = width as f32 / w as f32;
        if look.scale < 0.5 || look.px(h) > height || look.px(w) != width {
            return None;
        }
        let palette = super::OverlayPalette { bg: [13, 23, 39], surface: [43, 62, 85], ..*super::palette() };
        Some(super::raster_with_palette(&panel, look, &palette))
    }

    fn fit_corner(panel: &Panel, output: Output, dpi: u32, client_height: u32) -> Option<Look> {
        let Output { width, height, panel_percent, .. } = output;
        let at = |percent| scale_for(dpi, client_height, height, percent);
        let style = if mini(panel) { Look::mini } else { Look::corner };
        let mut look = style(at(panel_percent.unwrap_or(100)));
        let (w, h) = size(panel, &look);
        let fits = |look: Look| {
            look.px(w + 2 * CORNER_INSET) <= width && look.px(h + 2 * CORNER_INSET) <= height
        };
        if fits(look) {
            return Some(look);
        }

        // Only F9 can shrink. Try smaller presets first, then take smaller
        // steps for tall panels on small outputs at high desktop DPI.
        let requested = panel_percent?;
        for percent in [150, 125, 100, 75] {
            if percent < requested {
                look = style(at(percent));
                if fits(look) {
                    return Some(look);
                }
            }
        }
        while look.scale > 0.5 {
            look.scale -= 1.0 / 16.0;
            if fits(look) {
                return Some(look);
            }
        }
        None
    }

    fn prepare(
        host: &crate::host::Host,
        picture: &Picture,
        format: DXGI_FORMAT,
        texel: Texel,
        inset: u32,
    ) -> Option<Prepared> {
        let pitch = (u64::from(picture.width) * texel.bytes() as u64)
            .next_multiple_of(u64::from(D3D12_TEXTURE_DATA_PITCH_ALIGNMENT));
        let (buffer, data) = host.upload_buffer(crate::hostmem::Pool::Upload, pitch * u64::from(picture.height))?;
        let footprint = D3D12_PLACED_SUBRESOURCE_FOOTPRINT {
            Offset: 0,
            Footprint: D3D12_SUBRESOURCE_FOOTPRINT {
                Format: format,
                Width: picture.width,
                Height: picture.height,
                Depth: 1,
                RowPitch: pitch as u32,
            },
        };
        // SAFETY: the new mapped buffer holds pitch bytes for each row.
        unsafe { encode(picture, texel, data, pitch as usize) };
        Some(Prepared { buffer, footprint, inset, strips: None })
    }

    fn mini(panel: &Panel) -> bool {
        panel.columns == 8 && panel.rows.len() == 1
            && panel.rows[0].spans.last().is_some_and(|s| s.text == "FPS")
    }

    // COPY_DEST has no alpha blending. Leave every fourth background
    // scanline untouched, preserving glyphs and a one-pixel dark outline.
    // Compute boxes only when the counter changes, never during each present.
    fn mini_strips(pic: &Picture) -> std::sync::Arc<[D3D12_BOX]> {
        let mut boxes = Vec::new();
        let w = pic.width;
        for y in (0..pic.height).step_by(4) {
            let row = &pic.pixels[(y*w) as usize..((y+1)*w) as usize];
            let ink = |c: &[u8; 3]| *c != pic.pixels[0];
            if let (Some(l), Some(r)) = (row.iter().position(ink), row.iter().rposition(ink)) {
                boxes.push(D3D12_BOX { left: (l as u32).saturating_sub(1), right: (r as u32+2).min(w),
                    top: y, bottom: y+1, front: 0, back: 1 });
            }
            if y+1 < pic.height {
                boxes.push(D3D12_BOX { left: 0, right: w, top: y+1, bottom: (y+4).min(pic.height), front: 0, back: 1 });
            }
        }
        boxes.into()
    }

    pub(super) fn prepare_corner(panel: &Panel, output: Output) -> Option<Prepared> {
        let host = crate::host::host()?;
        let format = output.format;
        let look = corner_look(panel, output)?;
        let picture = raster(panel, look);
        let mut ready = prepare(host, &picture, format, texel(format)?, look.px(CORNER_INSET))?;
        if mini(panel) { ready.strips = Some(mini_strips(&picture)); }
        Some(ready)
    }

    /// Records into `list` the copies of the panels shown into `back` (in
    /// the copy-destination state, `width` x `height` of `format`), drawing
    /// a panel first if it changed. Returns the buffers copied from, which
    /// the caller keeps until the list has run; `None` if nothing was
    /// recorded.
    pub(crate) fn record(
        host: &crate::host::Host,
        list: &ID3D12GraphicsCommandList,
        back: &ID3D12Resource,
        format: DXGI_FORMAT,
        width: u32,
        height: u32,
    ) -> Option<Vec<ID3D12Resource>> {
        let texel = texel(format)?;
        let menu = super::menu_shown();
        let marker = super::marker_visible();
        let mut available = height;
        let mut beside = width;
        let mut clear_left = 0;
        let buffers: Vec<ID3D12Resource> = PLACES
            .iter()
            .filter(|&&place| match place {
                Place::Middle => menu,
                Place::Loading if menu => false,
                Place::Marker => marker,
                Place::Alert if menu || marker => false,
                _ => SLOTS[place as usize].shown.load(std::sync::atomic::Ordering::Acquire),
            })
            .filter_map(|&place| {
                let limit = if place == Place::Corner { beside } else { width };
                let (buffer, [w, h]) = record_one(host, list, back, format, texel, limit, available, place, clear_left)?;
                match place {
                    Place::Middle => beside = width.saturating_sub(w) / 2,
                    Place::Loading => available = available.saturating_sub(h),
                    Place::Corner => clear_left = w + CORNER_INSET * 3,
                    _ => {}
                }
                Some(buffer)
            })
            .collect();
        (!buffers.is_empty()).then_some(buffers)
    }

    /// [`record`] for the panel at `place`.
    #[allow(clippy::too_many_arguments)]
    fn record_one(
        host: &crate::host::Host,
        list: &ID3D12GraphicsCommandList,
        back: &ID3D12Resource,
        format: DXGI_FORMAT,
        texel: Texel,
        width: u32,
        height: u32,
        place: Place,
        clear_left: u32,
    ) -> Option<(ID3D12Resource, [u32; 2])> {
        // The alert is anchored at the right above the loading strip.
        // Restrict fitting to space F9 leaves, but retain the true right edge.
        let fit_width = if place == Place::Alert { width.saturating_sub(clear_left) } else { width };
        let output = Output::new(place, fit_width, height, format);
        if place == Place::Corner && perf::off_present() {
            let ready = perf::drawn(output)?;
            return record_prepared(list, back, width, height, place, &ready);
        }
        let mut drawn = DRAWN[place as usize].lock().unwrap_or_else(|e| e.into_inner());
        if drawn.as_ref().is_some_and(|d| d.output != output) {
            *drawn = None;
        }
        let d = drawn.get_or_insert_with(|| Drawn { output, panel: None, number: 0 });
        if let Some((number, panel)) = changed_panel(place, d.number) {
            // An unrenderable replacement must not freeze the old panel.
            // Keep retrying transient upload failures on the next present.
            d.panel = None;
            let simple = place == Place::Corner && mini(&panel);
            let (picture, inset) = match place {
                Place::Middle => (raster(&panel, menu_look(&panel, width, height)?), 0),
                Place::Loading => (loading_strip(panel, width, height)?, 0),
                Place::Alert => {
                    let look = corner_look(&panel, Output { panel_percent: Some(100), ..output })?;
                    (raster(&panel, look), look.px(CORNER_INSET))
                }
                Place::Corner | Place::Marker => {
                    let look = corner_look(&panel, output)?;
                    (raster(&panel, look), look.px(CORNER_INSET))
                }
            };
            let mut ready = prepare(host, &picture, format, texel, inset)?;
            if simple { ready.strips = Some(mini_strips(&picture)); }
            d.panel = Some(ready);
            d.number = number;
        }
        record_prepared(list, back, width, height, place, d.panel.as_ref()?)
    }

    fn record_prepared(
        list: &ID3D12GraphicsCommandList,
        back: &ID3D12Resource,
        width: u32,
        height: u32,
        place: Place,
        panel: &Prepared,
    ) -> Option<(ID3D12Resource, [u32; 2])> {
        let Prepared { buffer, footprint, inset, strips } = panel;
        let inset = *inset;
        let f = footprint.Footprint;
        if f.Width + inset > width || f.Height + inset > height {
            return None;
        }
        let (x, y) = match place {
            Place::Middle => ((width - f.Width) / 2, (height - f.Height) / 2),
            Place::Corner if strips.is_some() => ((width - f.Width) / 2, inset),
            Place::Corner => (inset, inset),
            Place::Marker => (width - f.Width - inset, inset),
            Place::Alert => (width - f.Width - inset, height - f.Height - inset),
            Place::Loading => (0, height - f.Height),
        };
        let from = D3D12_TEXTURE_COPY_LOCATION {
            // SAFETY: a borrowed pointer the location never releases.
            pResource: unsafe { std::mem::transmute_copy(buffer) },
            Type: D3D12_TEXTURE_COPY_TYPE_PLACED_FOOTPRINT,
            Anonymous: D3D12_TEXTURE_COPY_LOCATION_0 { PlacedFootprint: *footprint },
        };
        let to = D3D12_TEXTURE_COPY_LOCATION {
            // SAFETY: as above.
            pResource: unsafe { std::mem::transmute_copy(back) },
            Type: D3D12_TEXTURE_COPY_TYPE_SUBRESOURCE_INDEX,
            Anonymous: D3D12_TEXTURE_COPY_LOCATION_0 { SubresourceIndex: 0 },
        };
        // SAFETY: an open list; the back buffer is a copy destination and
        // holds the footprint at (x, y); the caller keeps the buffer until
        // the list has run.
        if let Some(regions) = strips {
            for region in regions.iter() {
                // SAFETY: each strip is clipped to the uploaded picture.
                unsafe { list.CopyTextureRegion(&to, x + region.left, y + region.top, 0, &from, Some(region)) };
            }
        } else {
            unsafe { list.CopyTextureRegion(&to, x, y, 0, &from, None) };
        }
        Some((buffer.clone(), [f.Width, f.Height]))
    }

    #[cfg(test)]
    mod panel_scale_tests {
        use super::super::{Band, Row, Span, Tone, ask_panel_scale, panel_scale};
        use super::*;

        #[test]
        fn startup_strip_spans_the_back_buffer_at_native_and_wide_aspects() {
            let panel = Panel { columns: 50, rows: vec![
                Row { band: Band::Plain, spans: vec![
                    Span { column: 0, text: "\u{e000} Biggoose".into(), tone: Tone::Heading },
                    Span { column: 47, text: "50%".into(), tone: Tone::Rgb([119, 231, 197]) },
                ] },
                Row { band: Band::Plain, spans: vec![] },
                Row { band: Band::Meter { parts: vec![(32768, [119, 231, 197])], mark: None, thick: 5 }, spans: vec![] },
            ] };
            for (w, h) in [(320, 180), (640, 360), (1280, 720), (1920, 1080), (3440, 1440), (3840, 2160)] {
                let image = loading_strip(panel.clone(), w, h).unwrap();
                assert_eq!(image.width, w);
                assert!(image.height <= h / 3);
                assert_eq!(image.pixels[0], [13, 23, 39]);
                assert!(image.pixels.contains(&[255, 192, 135]), "missing logo at {w}");
                assert!(image.pixels.chunks_exact(w as usize).any(|row|
                    row[w as usize / 4] == [119, 231, 197] && row[3 * w as usize / 4] == [43, 62, 85]
                ));
            }
            assert!(loading_strip(panel, 0, 0).is_none());
        }

        #[test]
        fn panel_scale_preserves_default_rounding_and_accounts_for_desktop_scale() {
            for (percent, expected) in [(75, 0.5625), (100, 0.75), (125, 0.9375), (150, 1.125), (200, 1.5)] {
                assert_eq!(scale_for(96, 1080, 1080, percent), expected);
            }
            assert_eq!(scale_for(120, 1080, 1080, 100), 1.0);
            assert_eq!(scale_for(144, 2160, 2160, 200), 2.25);
            assert_eq!(scale_for(144, 2160, 1080, 200), 1.125);
            assert_eq!(scale_for(96, 2160, 720, 75), 0.5);
            assert_eq!(scale_for(96, 0, 720, 100), 0.75);
        }

        #[test]
        fn only_f9_uploads_are_invalidated_by_a_panel_scale_change() {
            let output = |place| Output::new(place, 1920, 1080, DXGI_FORMAT_R8G8B8A8_UNORM);
            let original = PLACES.map(output);
            assert_eq!(panel_scale(), 100);
            for (asked, kept) in [(50, 75), (75, 75), (125, 125), (200, 200), (900, 200), (100, 100)] {
                ask_panel_scale(asked);
                let [menu, banner, corner, marker, alert] = PLACES.map(output);
                assert_eq!(corner.panel_percent, Some(kept));
                assert_eq!(corner == original[2], kept == 100);
                assert_eq!(menu, original[0]);
                assert_eq!(banner, original[1]);
                assert_eq!(marker, original[3]);
                assert_eq!(alert, original[4]);
            }
        }

        #[test]
        fn large_panels_fit_both_axes_down_to_the_glyph_floor() {
            let row = Row { spans: vec![Span { column: 0, text: "x".repeat(30), tone: Tone::Text }], band: Band::Plain };
            let panel = Panel { columns: 30, rows: vec![row; 40] };
            let fit = |width, height, dpi, panel_percent| {
                let output = Output { width, height, format: DXGI_FORMAT_R8G8B8A8_UNORM, panel_percent };
                fit_corner(&panel, output, dpi, height)
            };
            for scale in [0.5, 0.5625, 0.75, 0.9375, 1.125, 1.5] {
                let look = Look::corner(scale);
                let (w, h) = size(&panel, &look);
                let width = look.px(w + 2 * CORNER_INSET);
                let height = look.px(h + 2 * CORNER_INSET);
                assert_eq!(fit(width, 2160, 96, Some(200)), Some(look));
                assert_eq!(fit(3840, height, 96, Some(200)), Some(look));
            }
            // Even 75% at 200% desktop DPI would exceed a 720p output.
            for percent in [75, 100, 200] {
                let look = fit(1280, 720, 192, Some(percent)).unwrap();
                let picture = raster(&panel, look);
                assert_eq!(look.scale, 0.75);
                assert!(picture.width + 2 * look.px(CORNER_INSET) <= 1280);
                assert!(picture.height + 2 * look.px(CORNER_INSET) <= 720);
            }
            assert!(fit(1280, 720, 192, None).is_none());
            assert!(fit(640, 360, 96, Some(200)).is_none());
        }
    }
}

#[cfg(test)]
mod preview;

#[cfg(test)]
mod theme_tests {
    use super::*;

    #[test]
    fn user_markers_are_rate_limited_even_after_the_notice_disappears() {
        let mut last = None;
        let now = Instant::now();
        assert!(accept_marker(&mut last, now));
        assert!(!accept_marker(&mut last, now));
        assert!(!accept_marker(&mut last, now + MARKER_VISIBLE));
        assert!(accept_marker(&mut last, now + MARKER_INTERVAL));
    }

    #[test]
    fn biggoose_logo_has_body_and_beak_at_game_scale() {
        let panel = Panel { columns: 16, rows: vec![Row { band: Band::Plain,
            spans: vec![Span { column: 0, text: "\u{e000} Biggoose".into(), tone: Tone::Value }],
        }] };
        for k in [0.5625, 1.0, 1.25] {
            let pix = raster(&panel, Look::corner(k));
            assert!(pix.pixels.contains(&[136,199,255]));
            assert!(pix.pixels.contains(&[255,192,135]));
        }
    }

    #[test]
    fn small_f9_glyphs_keep_the_last_partial_column() {
        let look = Look::corner(0.5625); // 75% at 96 DPI.
        let mut panel = Panel { columns: 5, rows: vec![Row { band: Band::Plain, spans: vec![] }] };
        let blank = raster(&panel, look);
        panel.rows[0].spans.push(Span { column: 2, text: "H".into(), tone: Tone::Text });
        let image = raster(&panel, look);
        let x = look.px(look.margin + 2 * CELL_W + 1) + 5;
        assert!((0..image.height).any(|y| {
            let i = (y * image.width + x) as usize;
            image.pixels[i] != blank.pixels[i]
        }));
    }

    #[test]
    fn slider_hit_testing_follows_the_rendered_grid() {
        let panel = Panel {
            columns: 76,
            rows: vec![
                Row { band: Band::Title, spans: vec![] },
                Row { band: Band::Rule, spans: vec![] },
                Row {
                    band: Band::Slider { selected: true, start: 34, end: 57, mark: u16::MAX },
                    spans: vec![],
                },
            ],
        };
        for (width, height) in [(1280, 720), (1920, 1080), (3840, 2160), (3440, 1440)] {
            let output = (width, height);
            let look = menu_look(&panel, width, height).unwrap();
            let image = raster(&panel, look);
            let x = look.px(MARGIN + 57 * CELL_W);
            let y = look.px(1 + TITLE_H + RULE_H + ROW_H / 2);
            assert_eq!(image.pixels[(y * image.width + x) as usize], palette().fg);
            let u = ((width - image.width) / 2 + x) as f32 / width as f32;
            let v = ((height - image.height) / 2 + y) as f32 / height as f32;
            let column = slider_column(&panel, output, [u, v], false).unwrap();
            assert!((column - 57.0).abs() < 0.1);
            assert_eq!(slider_column(&panel, output, [u, 0.0], false), None);
            assert_eq!(slider_column(&panel, output, [u, 0.0], true), Some(column));
        }
        assert_eq!(slider_column(&panel, (320, 180), [0.5; 2], true), None);
    }

    #[test]
    fn settings_rail_keeps_slider_hits_aligned_at_fractional_scale() {
        let mut rows = vec![Row {
            band: Band::Navigation { rail: 16, active: 3, first: 18, shown: 14, total: 54 },
            spans: vec![],
        }];
        rows.push(Row { band: Band::Plain, spans: vec![] });
        rows.push(Row { band: Band::Rule, spans: vec![] });
        rows.push(Row { band: Band::Slider { selected: true, start: 50, end: 73, mark: u16::MAX }, spans: vec![] });
        rows.extend((0..21).map(|_| Row { band: Band::Plain, spans: vec![] }));
        let panel = Panel { columns: 92, rows };
        for (width, height) in [(640, 360), (800, 600), (1280, 720), (2560, 1080), (3440, 1440), (3840, 2160)] {
            let look = menu_look(&panel, width, height).unwrap();
            let image = raster(&panel, look);
            assert!(image.width < width && image.height < height);
            let x = look.px(MARGIN + 73 * CELL_W);
            let y = look.px(1 + TITLE_H + ROW_H + RULE_H + ROW_H / 2);
            assert_eq!(image.pixels[(y * image.width + x) as usize], palette().fg);
            let point = [
                ((width - image.width) / 2 + x) as f32 / width as f32,
                ((height - image.height) / 2 + y) as f32 / height as f32,
            ];
            let col = slider_column(&panel, (width, height), point, false).unwrap();
            assert!((col - 57.0).abs() < 0.1);
        }
    }

    #[test]
    fn overlay_palette_parses_presets_and_token_overrides() {
        assert_eq!(OverlayPalette::parse("ember"), OverlayPalette::EMBER);
        assert_eq!(OverlayPalette::parse("paper"), OverlayPalette::PAPER);
        assert_eq!(OverlayPalette::parse("ink"), OverlayPalette::INK);
        assert_eq!(OverlayPalette::parse("unknown"), OverlayPalette::EMBER);

        let custom = OverlayPalette::parse("obsidian;accent=#ff5500;bg=#101010;ok=#00ff88");
        assert_eq!(custom.bg, [0x10, 0x10, 0x10]);
        assert_eq!(custom.accent, [0xff, 0x55, 0x00]);
        assert_eq!(custom.ok, [0x00, 0xff, 0x88]);
        assert_eq!(custom.fg, OverlayPalette::OBSIDIAN.fg);
    }
}
