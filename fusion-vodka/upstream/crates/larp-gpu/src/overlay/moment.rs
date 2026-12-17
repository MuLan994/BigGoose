//! A short window of real (pre-interpolation) frame times, also while F9
//! is hidden. The serialized host meter supplies the intervals. No clock
//! reads, allocation, logging, driver queries or locks on the frame path.
use std::sync::atomic::{AtomicU64, Ordering::{Acquire, Relaxed, Release}};

const WINDOW: usize = 120;
struct Recent {
    head: AtomicU64,
    slots: [AtomicU64; WINDOW],
}

impl Recent {
    const fn new() -> Self {
        Self { head: AtomicU64::new(0), slots: [const { AtomicU64::new(0) }; WINDOW] }
    }

    fn add(&self, us: u32, startup: bool) {
        if startup || us > 60_000_000 {
            self.head.store(0, Release);
        } else if us != 0 {
            let n = self.head.load(Relaxed);
            // Stamp each slot to reject a wrap during an input-side read.
            self.slots[n as usize % WINDOW].store((n << 32) | u64::from(us), Relaxed);
            self.head.store(n + 1, Release);
        }
    }

    fn intervals(&self) -> Vec<u32> {
        let end = self.head.load(Acquire);
        (end.saturating_sub(WINDOW as u64)..end).filter_map(|n| {
            let v = self.slots[n as usize % WINDOW].load(Relaxed);
            ((v >> 32) as u32 == n as u32).then_some(v as u32)
        }).collect()
    }
}

static RECENT: Recent = Recent::new();

#[inline]
pub(crate) fn note_interval(dt_us: u32, startup: bool) {
    RECENT.add(dt_us, startup);
}

fn statistics(us: &mut [u32]) -> String {
    us.sort_unstable();
    let frames = us.len();
    let span_ms = us.iter().map(|&v| f64::from(v)).sum::<f64>() / 1000.;
    let fps = if span_ms > 0. { 1000. * frames as f64 / span_ms } else { -1. };
    let ms = |sample: Option<&u32>| sample.map_or(-1., |&v| f64::from(v) / 1000.);
    let p99 = ms(us.get((frames * 99).div_ceil(100).saturating_sub(1)));
    let worst = ms(us.last());
    let [over50, over100] = [50_000, 100_000].map(|limit| frames - us.partition_point(|&v| v <= limit));
    format!("frames={frames} span_ms={span_ms:.1} fps={fps:.1} p99_ms={p99:.1} worst_ms={worst:.1} over50={over50} over100={over100}")
}

/// Only the explicit, debounced Ctrl+F12 action emits these two lines.
/// Keep the original marker for launchers using the previous export format.
pub(super) fn log() {
    let mut us = RECENT.intervals();
    let (fg, mult) = super::perf::active_generation().unwrap_or(("Off", 1));
    let gpu = super::perf::gpu_busy().unwrap_or(-1.);
    let memory = if us.is_empty() { None } else { crate::cardmem::fresh_figures() };
    let [used, target, budget] = memory.map_or([-1; 3], |v| {
        [v.used, v.target(), v.system].map(|bytes| (bytes >> 20) as i64)
    });
    let stats = statistics(&mut us);
    tracing::info!(target: "larp_hle::modules::gameinput", "Biggoose: user marker");
    tracing::info!(target: "larp_hle::modules::gameinput",
        "Biggoose: frame snapshot v1 {stats} fg={fg} fg_mult={mult} gpu_pct={gpu:.0} vram_used_mib={used} vram_target_mib={target} vram_budget_mib={budget}");
}

#[test]
fn marker_window_ignores_startup_expires_pauses_and_counts_only_real_intervals() {
    let r = Recent::new();
    r.add(99_999, false);
    r.add(10_000, true);
    assert!(r.intervals().is_empty());
    assert!(statistics(&mut []).contains("fps=-1.0 p99_ms=-1.0 worst_ms=-1.0"));
    for _ in 0..150 { r.add(20_000, false); }
    r.add(50_000, false);
    r.add(100_000, false);
    r.add(150_000, false);
    assert_eq!(statistics(&mut r.intervals()),
        "frames=120 span_ms=2640.0 fps=45.5 p99_ms=100.0 worst_ms=150.0 over50=2 over100=1");
    r.add(60_000_001, false);
    r.add(12_000, false);
    assert_eq!(r.intervals(), [12_000]);
}
