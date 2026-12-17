//! CPU wall times, including time descheduled. A dispatch can contain a
//! lock wait and an evaluation. Never add these maxima or label them GPU time.
//! Writers may hold the NGX or presentation lock: defer logging to the meter.
use std::sync::atomic::{AtomicU64, Ordering::Relaxed};
use std::time::{Duration, Instant};

pub(crate) struct Stage(&'static str, AtomicU64);

impl Stage {
    const fn new(name: &'static str) -> Self {
        Self(name, AtomicU64::new(0))
    }

    pub(crate) fn since(&self, start: Instant) {
        self.record(start.elapsed());
    }

    pub(crate) fn record(&self, elapsed: Duration) {
        if elapsed >= Duration::from_millis(50) {
            self.1.fetch_max(elapsed.as_millis() as u64, Relaxed);
        }
    }

    fn take(&self) -> u64 {
        if self.1.load(Relaxed) == 0 {
            0
        } else {
            self.1.swap(0, Relaxed)
        }
    }
}

pub(crate) static DLSS_LOCK: Stage = Stage::new("dlss_lock");
pub(crate) static DLSS_CREATE: Stage = Stage::new("dlss_create");
pub(crate) static DLSS_RELEASE: Stage = Stage::new("dlss_release");
pub(crate) static DLSS_SR: Stage = Stage::new("dlss_sr");
pub(crate) static DLSS_RR: Stage = Stage::new("dlss_rr");
pub(crate) static DLSS_DISPATCH: Stage = Stage::new("dlss_dispatch");
pub(crate) static FG_LOCK: Stage = Stage::new("fg_lock");
pub(crate) static FG_CATCHUP: Stage = Stage::new("fg_catchup");
pub(crate) static FG_GENERATE: Stage = Stage::new("fg_generate");
pub(crate) static FG_PRESENT: Stage = Stage::new("fg_present");
pub(crate) static FG_PACER: Stage = Stage::new("fg_pacer");
pub(crate) static TEXTURE_WAIT: Stage = Stage::new("texture_wait");
static PENDING: AtomicU64 = AtomicU64::new(0);

pub(crate) fn backlog(pending: u64) {
    PENDING.fetch_max(pending, Relaxed);
}

pub(super) fn finish(report: bool, gap_us: u32) {
    for sample in [
        &DLSS_LOCK,
        &DLSS_CREATE,
        &DLSS_RELEASE,
        &DLSS_SR,
        &DLSS_RR,
        &DLSS_DISPATCH,
        &FG_LOCK,
        &FG_CATCHUP,
        &FG_GENERATE,
        &FG_PRESENT,
        &FG_PACER,
        &TEXTURE_WAIT,
    ] {
        let elapsed_ms = sample.take();
        if report && elapsed_ms != 0 {
            tracing::warn!(stage = %sample.0, elapsed_ms, "Biggoose: slow stage");
        }
    }
    let pending = if PENDING.load(Relaxed) == 0 {
        0
    } else {
        PENDING.swap(0, Relaxed)
    };
    if report && gap_us >= 150_000 {
        let memory = crate::cardmem::system_memory();
        let card = crate::cardmem::figures();
        tracing::warn!(
            stage = %"frame_gap", elapsed_ms = gap_us / 1000, pending,
            pc_ram_free_mb = memory.as_ref().map(|m| m.ullAvailPhys >> 20),
            pc_commit_free_mb = memory.map(|m| m.ullAvailPageFile >> 20),
            card_mb = card.as_ref().map(|m| m.used >> 20),
            budget_mb = card.map(|m| m.budget >> 20),
            "Biggoose: slow stage"
        );
    }
}

#[test]
fn slow_sample_keeps_peak_once_without_accumulating_short_work() {
    let stage = Stage::new("test");
    for _ in 0..100 {
        stage.record(Duration::from_millis(49));
    }
    assert_eq!(stage.take(), 0);
    for ms in [50, 2417, 120] {
        stage.record(Duration::from_millis(ms));
    }
    assert_eq!(stage.take(), 2417);
    assert_eq!(stage.take(), 0);
}
