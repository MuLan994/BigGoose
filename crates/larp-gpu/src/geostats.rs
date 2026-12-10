//! The geometry a running title hands the card, counted per frame: what the
//! sibling `low-spec-path` workspace needs to size itself.
//!
//! With `LARP_GEOM_STATS=<folder>`, every frame with mesh work is appended to
//! `geom-stats.txt` (a block a frame, for reading) and `geom-stats.csv` (a row
//! a frame, for summing), holding:
//!
//! - mesh dispatches and their groups -- a group is a meshlet -- with the
//!   smallest, largest and median group count of each dispatch;
//! - indexed draws, the indices they ask for, and the spread of those counts;
//! - the index format of each indexed draw (16-bit or 32-bit indices) and the
//!   vertex strides bound with them;
//! - plain draws, and indirect executions by their kind.
//!
//! **Why these numbers.** The low-spec path replaces mesh shaders with
//! indexed draws: a compute pre-pass compacts each meshlet's vertices and
//! writes the draw's arguments, and the draw itself is the classic pipeline.
//! Its three open sizings are the meshlet sizes of this title (how many groups
//! a dispatch has, how much a group emits), how many indices a draw carries,
//! and whether those indices are 16 bits wide (which caps how many meshlets a
//! single vertex buffer may hold). The counts are taken where the commands
//! reach the host's list, so they are what the card runs, not what the title
//! intended.
//!
//! **Cost when off**: one `OnceLock` read and a branch per command.
//!
//! Counts are per frame and are written at the present that ends it; a frame
//! with no mesh dispatch is only written for the first two frames, so a menu
//! proves the hook works without filling the sample with UI-only frames.
//! `LARP_GEOM_STATS_FRAMES` caps how many blocks are written (24 default): the
//! file stops growing and the log says so once.

use std::collections::BTreeMap;
use std::path::PathBuf;
use std::sync::atomic::{AtomicU64, Ordering};
use std::sync::{Mutex, OnceLock};

/// Where statistics go, if `LARP_GEOM_STATS` names a folder.
fn folder() -> Option<&'static PathBuf> {
    static FOLDER: OnceLock<Option<PathBuf>> = OnceLock::new();
    FOLDER
        .get_or_init(|| std::env::var_os("LARP_GEOM_STATS").map(PathBuf::from))
        .as_ref()
}

/// Whether geometry statistics are being taken.
pub(crate) fn enabled() -> bool {
    static ON: OnceLock<bool> = OnceLock::new();
    *ON.get_or_init(|| folder().is_some())
}

/// The most blocks written before collection stops.
fn most_frames() -> u64 {
    static MOST: OnceLock<u64> = OnceLock::new();
    *MOST.get_or_init(|| {
        std::env::var("LARP_GEOM_STATS_FRAMES")
            .ok()
            .and_then(|n| n.parse().ok())
            .filter(|&n| n != 0)
            .unwrap_or(40)
    })
}

/// A count by size: `buckets[0]` counts the zeroes, `buckets[b]` counts the
/// values in `[2^(b-1), 2^b)`.
#[derive(Clone, Copy)]
struct Spread {
    buckets: [u64; 33],
    count: u64,
    sum: u64,
    max: u32,
}

impl Default for Spread {
    fn default() -> Self {
        Spread {
            buckets: [0; 33],
            count: 0,
            sum: 0,
            max: 0,
        }
    }
}

impl Spread {
    fn add(&mut self, value: u32) {
        // `leading_zeros` is 32 at zero, so zero lands in bucket 0.
        let bucket = 32 - value.leading_zeros() as usize;
        self.buckets[bucket] += 1;
        self.count += 1;
        self.sum += u64::from(value);
        self.max = self.max.max(value);
    }

    /// The bucket at half the count, as the power of two that starts it.
    fn median_power(&self) -> Option<u32> {
        if self.count == 0 {
            return None;
        }
        let half = self.count / 2;
        let mut seen = 0;
        for (bucket, &n) in self.buckets.iter().enumerate() {
            if seen + n > half {
                return Some(bucket as u32);
            }
            seen += n;
        }
        Some(32)
    }
}

/// One frame's counts.
#[derive(Default)]
struct Frame {
    mesh: Spread,
    mesh_groups: Spread,
    indexed: Spread,
    indexed_instances: u64,
    instanced: Spread,
    /// Index format of each indexed draw, by DXGI value (`57` 16-bit, `42`
    /// 32-bit).
    formats: BTreeMap<u32, u64>,
    /// Vertex stride of each indexed or plain draw.
    strides: BTreeMap<u32, u64>,
    /// Indirect executions by argument kind (PC numbering: 0 draw, 1 indexed,
    /// 2 dispatch, 10 mesh).
    indirect: BTreeMap<u32, u64>,
}

static FRAME: Mutex<Option<Frame>> = Mutex::new(None);

fn with_frame(f: impl FnOnce(&mut Frame)) {
    let mut slot = FRAME.lock().unwrap_or_else(|e| e.into_inner());
    f(slot.get_or_insert_with(Frame::default));
}

/// A mesh dispatch of `groups` groups ran (`State::dispatch_mesh`): each group
/// is a meshlet.
pub(crate) fn mesh(groups: u32) {
    if !enabled() {
        return;
    }
    with_frame(|f| f.mesh.add(groups));
}

/// An indexed draw of `indices` indices ran with index buffer format `format`
/// and vertex stride `stride`.
pub(crate) fn indexed(indices: u32, instances: u32, format: u32, stride: u32) {
    if !enabled() {
        return;
    }
    with_frame(|f| {
        f.indexed.add(indices);
        f.indexed_instances += u64::from(instances.max(1));
        *f.formats.entry(format).or_default() += 1;
        *f.strides.entry(stride).or_default() += 1;
    });
}

/// A plain draw of `vertices` vertices ran with vertex stride `stride`.
pub(crate) fn instanced(vertices: u32, stride: u32) {
    if !enabled() {
        return;
    }
    with_frame(|f| {
        f.instanced.add(vertices);
        *f.strides.entry(stride).or_default() += 1;
    });
}

/// An indirect execution of argument kind `kind` ran, over `max` records.
pub(crate) fn indirect(kind: u32, max: u32) {
    if !enabled() {
        return;
    }
    with_frame(|f| {
        *f.indirect.entry(kind).or_default() += 1;
        // A mesh record's group count is inside the argument buffer, which
        // the GPU reads; only the record count is visible here.
        if kind == 10 {
            f.mesh.add(max);
        }
    });
}

/// Written blocks so far, and whether the cap has been reported.
static WRITTEN: AtomicU64 = AtomicU64::new(0);

/// Frame `frame` was presented: write its block if it has mesh work (or is
/// one of the first two frames), then start a new one.
pub(crate) fn presented(frame: u64) {
    if !enabled() {
        return;
    }
    let taken = {
        let mut slot = FRAME.lock().unwrap_or_else(|e| e.into_inner());
        slot.take().unwrap_or_default()
    };
    let nothing = taken.mesh.count == 0 && taken.indexed.count == 0 && taken.instanced.count == 0;
    if nothing {
        return;
    }
    let written = WRITTEN.load(Ordering::Relaxed);
    // A world frame is the one with mesh dispatches, and those are the point.
    // The first frames go in whatever they hold (a run that never leaves a
    // menu still proves the hook), and so does every power-of-two frame, which
    // shows the counters working while a title sits on one screen.
    let first = written < 4;
    let sampled = frame != 0 && frame.is_power_of_two();
    if taken.mesh.count == 0 && !first && !sampled {
        return;
    }
    if written >= most_frames() {
        static SAID: std::sync::Once = std::sync::Once::new();
        SAID.call_once(|| {
            tracing::info!(
                frames = most_frames(),
                "geometry statistics: enough frames taken; not writing more"
            )
        });
        return;
    }
    WRITTEN.store(written + 1, Ordering::Relaxed);
    let Some(folder) = folder() else {
        return;
    };
    let block = taken.block(frame);
    let row = taken.row(frame);
    if let Err(error) = append(&folder.join("geom-stats.txt"), &block) {
        tracing::warn!(%error, "geometry statistics: not written");
    }
    if let Err(error) = append_row(&folder.join("geom-stats.csv"), &row) {
        tracing::warn!(%error, "geometry statistics: not written");
    }
    if written == 0 {
        tracing::info!(
            folder = %folder.display(),
            "geometry statistics: writing geom-stats.txt and geom-stats.csv"
        );
    }
}

impl Frame {
    fn block(&self, frame: u64) -> String {
        let mut out = String::new();
        out.push_str(&format!("frame {frame}\n"));
        out.push_str(&format!(
            "  mesh    : {} dispatches, {} groups{}, largest {}{}\n",
            self.mesh.count,
            self.mesh.sum,
            spread(&self.mesh_groups),
            self.mesh_groups.max,
            median(&self.mesh_groups),
        ));
        out.push_str(&format!(
            "  indexed : {} draws, {} indices{}, largest {}{}\n",
            self.indexed.count,
            self.indexed.sum,
            spread(&self.indexed),
            self.indexed.max,
            median(&self.indexed),
        ));
        out.push_str(&format!(
            "  formats : {}\n",
            names(&self.formats, format_name)
        ));
        out.push_str(&format!(
            "  strides : {}\n",
            names(&self.strides, |s| format!("{s}B"))
        ));
        if self.instanced.count != 0 {
            out.push_str(&format!(
                "  draws   : {} draws, {} vertices{}, largest {}\n",
                self.instanced.count,
                self.instanced.sum,
                spread(&self.instanced),
                self.instanced.max,
            ));
        }
        if !self.indirect.is_empty() {
            out.push_str(&format!(
                "  indirect: {}\n",
                names(&self.indirect, indirect_name)
            ));
        }
        out
    }

    fn row(&self, frame: u64) -> String {
        let at = |format: u32| self.formats.get(&format).copied().unwrap_or(0);
        let other = self.indexed.count - at(57) - at(42);
        let indirect = |kind: u32| self.indirect.get(&kind).copied().unwrap_or(0);
        [
            frame.to_string(),
            self.mesh.count.to_string(),
            self.mesh.sum.to_string(),
            self.mesh.max.to_string(),
            power(&self.mesh_groups),
            self.indexed.count.to_string(),
            self.indexed.sum.to_string(),
            self.indexed.max.to_string(),
            power(&self.indexed),
            self.indexed_instances.to_string(),
            at(57).to_string(),
            at(42).to_string(),
            other.to_string(),
            self.instanced.count.to_string(),
            self.instanced.sum.to_string(),
            indirect(1).to_string(),
            indirect(0).to_string(),
            indirect(10).to_string(),
            indirect(2).to_string(),
            self.strides.len().to_string(),
        ]
        .join(",")
            + "\n"
    }
}

/// ` (spread over N buckets)` when a count has more than one value.
fn spread(s: &Spread) -> String {
    if s.count <= 1 {
        return String::new();
    }
    format!(" (2^{}..2^{})", s.median_power().unwrap_or(0), s.max.ilog2())
}

/// ` (median 2^N)` when a count has more than one value.
fn median(s: &Spread) -> String {
    match s.median_power() {
        Some(power) if s.count > 1 => format!(" (median 2^{power})"),
        _ => String::new(),
    }
}

/// The median bucket's power, bare, for the CSV; empty when there is none.
fn power(s: &Spread) -> String {
    s.median_power()
        .map(|power| power.to_string())
        .unwrap_or_default()
}

fn names(map: &BTreeMap<u32, u64>, name: impl Fn(u32) -> String) -> String {
    let mut parts: Vec<String> = map
        .iter()
        .map(|(&key, &n)| format!("{}({n})", name(key)))
        .collect();
    if parts.is_empty() {
        parts.push("none".to_owned());
    }
    parts.join(" ")
}

fn format_name(format: u32) -> String {
    match format {
        0 => "none".to_owned(),
        57 => "R16_UINT".to_owned(),
        42 => "R32_UINT".to_owned(),
        other => format!("fmt{other}"),
    }
}

fn indirect_name(kind: u32) -> String {
    match kind {
        0 => "draw".to_owned(),
        1 => "indexed".to_owned(),
        2 => "dispatch".to_owned(),
        10 => "mesh".to_owned(),
        other => format!("kind{other}"),
    }
}

/// The CSV's header, written once with the file.
const HEADER: &str = "frame,mesh_dispatches,mesh_groups,mesh_group_max,mesh_group_median,\
indexed_draws,indexed_indices,indexed_max,indexed_median,indexed_instances,\
index_r16,index_r32,index_other,instanced_draws,instanced_vertices,\
indirect_indexed,indirect_draw,indirect_mesh,indirect_dispatch,strides\n";

fn append_row(path: &PathBuf, row: &str) -> std::io::Result<()> {
    if std::fs::metadata(path).map(|m| m.len() == 0).unwrap_or(true) {
        append(path, HEADER)?;
    }
    append(path, row)
}

fn append(path: &PathBuf, text: &str) -> std::io::Result<()> {
    use std::io::Write;
    if let Some(folder) = path.parent() {
        std::fs::create_dir_all(folder)?;
    }
    let mut file = std::fs::OpenOptions::new()
        .create(true)
        .append(true)
        .open(path)?;
    file.write_all(text.as_bytes())
}
