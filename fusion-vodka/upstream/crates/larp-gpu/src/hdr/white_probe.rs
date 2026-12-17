//! Opt-in scene diagnostics (BIGGOOSE_WHITE_PROBE=1). Sample the pre-UI
//! scene on the ordinary presenter, including native TAAU. No screenshot,
//! presentation changes, synchronous GPU wait or per-frame mapping.

use crate::host::Host;
use crate::hostmem::Pool;
use std::sync::{Mutex, OnceLock};
use windows::Win32::Graphics::Direct3D12::*;
use windows::Win32::Graphics::Dxgi::Common::*;

const PERIOD_MS: u64 = 500;
const ROWS: u32 = 5;
const COLUMNS: u32 = 32;
const SAMPLES: u32 = ROWS * COLUMNS;
const MAX_WIDTH: u32 = 4096;
// Fixed pitch and placement alignment, enough for a row of four half floats.
const PITCH: u32 = MAX_WIDTH * 8;
const BYTES: u64 = (PITCH * ROWS) as u64;

#[derive(Clone, Copy, Debug, PartialEq)]
struct Scene {
    format: DXGI_FORMAT,
    hdr: bool,
    size: [u32; 2],
    upscaler: u32,
}

impl Scene {
    fn bpp(self) -> usize {
        if self.format == DXGI_FORMAT_R16G16B16A16_FLOAT {
            8
        } else {
            4
        }
    }

    fn width(self) -> u32 {
        self.size[0].min(MAX_WIDTH)
    }

    fn rgb(self, pixel: &[u8]) -> [f32; 3] {
        match self.format {
            DXGI_FORMAT_R16G16B16A16_FLOAT => [0, 2, 4].map(|i| {
                crate::primitive::half_to_f32(u16::from_le_bytes([pixel[i], pixel[i + 1]]))
            }),
            DXGI_FORMAT_R10G10B10A2_UNORM => {
                let word = u32::from_le_bytes([pixel[0], pixel[1], pixel[2], pixel[3]]);
                [0, 10, 20].map(|i| ((word >> i) & 1023u32) as f32 / 1023.0)
            }
            // Only the neutral-white test uses these. RGBA and BGRA share it.
            _ => [pixel[0], pixel[1], pixel[2]].map(|c| f32::from(c) / 255.0),
        }
    }
}

#[derive(Default)]
struct Stats {
    white: u32,
    invalid: u32,
}

impl Stats {
    fn row(&mut self, scene: Scene, line: &[u8]) {
        // In PQ, regular display white (80–500 nits) must not look like
        // clipping. Count only bright, neutral pixels above ~1000 nits.
        let floor = if scene.hdr { 0.75 } else { 0.98 };
        for col in 0..COLUMNS {
            let x = (2 * col + 1) * scene.width() / (2 * COLUMNS);
            let rgb = scene.rgb(&line[x as usize * scene.bpp()..]);
            if !rgb.into_iter().all(f32::is_finite) {
                self.invalid += 1;
            } else if rgb.into_iter().all(|v| v >= floor) {
                self.white += 1;
            }
        }
    }

    fn suspect(&self) -> bool {
        self.invalid != 0 || self.white * 100 >= SAMPLES * 95
    }
}

struct Probe {
    buffer: ID3D12Resource,
    next_ms: u64,
    pending: Option<(Scene, u64)>,
    after: Option<u64>,
    streak: u32,
}

static PROBE: OnceLock<Option<Mutex<Probe>>> = OnceLock::new();

fn ready(after: Option<u64>, finished: u64) -> bool {
    after.is_some_and(|n| n <= finished)
}

impl Probe {
    /// Called only after the submission that supplied these rows completed.
    fn read(&self, scene: Scene) -> Option<Stats> {
        let mut ptr = std::ptr::null_mut();
        let range = D3D12_RANGE {
            Begin: 0,
            End: BYTES as usize,
        };
        // SAFETY: the single readback buffer is idle and the range is in bounds.
        unsafe { self.buffer.Map(0, Some(&range), Some(&mut ptr)) }.ok()?;
        if ptr.is_null() {
            return None;
        }
        let mut stats = Stats::default();
        for row in 0..ROWS {
            // SAFETY: read only the written part, never the row padding.
            let line = unsafe {
                std::slice::from_raw_parts(
                    ptr.cast::<u8>().add((row * PITCH) as usize),
                    scene.width() as usize * scene.bpp(),
                )
            };
            stats.row(scene, line);
        }
        // SAFETY: matched Map above, no CPU writes.
        unsafe { self.buffer.Unmap(0, Some(&D3D12_RANGE::default())) };
        Some(stats)
    }

    fn poll(&mut self, next: Scene) -> bool {
        let Some((scene, frame)) = self.pending else {
            return true;
        };
        if !ready(self.after, crate::host::finished()) {
            return false;
        }
        self.pending = None;
        if let Some(stats) = self.read(scene) {
            if stats.suspect() {
                self.streak = self.streak.saturating_add(1);
                if self.streak.is_power_of_two() {
                    tracing::warn!(
                        frame,
                        ?scene,
                        samples = SAMPLES,
                        white = stats.white,
                        invalid = stats.invalid,
                        streak = self.streak,
                        "Biggoose white probe: bright or non-finite scene samples"
                    );
                }
            } else if self.streak != 0 {
                tracing::info!(
                    frame,
                    ?scene,
                    streak = self.streak,
                    "Biggoose white probe: scene samples recovered"
                );
                self.streak = 0;
            }
        }
        if next != scene {
            self.streak = 0;
        }
        true
    }
}

/// The host presenter serializes record and submitted. A busy sample is
/// skipped, never overwritten. The source is already bracketed for copying.
pub(crate) fn record(
    host: &Host,
    list: &ID3D12GraphicsCommandList,
    texture: &ID3D12Resource,
    frame: u64,
) -> bool {
    let Some(probe) = PROBE.get_or_init(|| {
        if std::env::var("BIGGOOSE_WHITE_PROBE").as_deref() != Ok("1") {
            return None;
        }
        let buffer = host.read_back_buffer(Pool::Diagnostics, BYTES)?;
        tracing::info!(
            period_ms = PERIOD_MS,
            samples = SAMPLES,
            "Biggoose white probe: enabled on the regular presenter"
        );
        Some(Mutex::new(Probe {
            buffer,
            next_ms: 0,
            pending: None,
            after: None,
            streak: 0,
        }))
    }) else {
        return false;
    };
    let Ok(mut p) = probe.try_lock() else {
        return false;
    };
    let now = crate::host::now_ms();
    if now < p.next_ms {
        return false;
    }
    p.next_ms = now + PERIOD_MS;
    // SAFETY: the scene is held by the presenter.
    let desc = unsafe { texture.GetDesc() };
    let Some(format) = crate::host::swap_format(desc.Format) else {
        return false;
    };
    if desc.Dimension != D3D12_RESOURCE_DIMENSION_TEXTURE2D
        || desc.SampleDesc.Count != 1
        || desc.Width < u64::from(COLUMNS)
        || desc.Width > 16384
        || desc.Height < ROWS
        || desc.Height > 16384
    {
        return false;
    }
    let size = [desc.Width as u32, desc.Height];
    let scene = Scene {
        format,
        size,
        hdr: super::hdr_active(),
        upscaler: crate::dlss::upscaler(),
    };
    if !p.poll(scene) {
        return false;
    }
    let from = D3D12_TEXTURE_COPY_LOCATION {
        // SAFETY: borrowed for the duration of recording. The location never releases it.
        pResource: unsafe { std::mem::transmute_copy(texture) },
        Type: D3D12_TEXTURE_COPY_TYPE_SUBRESOURCE_INDEX,
        Anonymous: D3D12_TEXTURE_COPY_LOCATION_0 {
            SubresourceIndex: 0,
        },
    };
    let width = scene.width();
    let left = (size[0] - width) / 2;
    for i in 0..ROWS {
        let y = (2 * i + 1) * size[1] / (2 * ROWS);
        let row = D3D12_BOX {
            left,
            top: y,
            front: 0,
            right: left + width,
            bottom: y + 1,
            back: 1,
        };
        let to = D3D12_TEXTURE_COPY_LOCATION {
            // SAFETY: the global slot keeps this readback alive through execution.
            pResource: unsafe { std::mem::transmute_copy(&p.buffer) },
            Type: D3D12_TEXTURE_COPY_TYPE_PLACED_FOOTPRINT,
            Anonymous: D3D12_TEXTURE_COPY_LOCATION_0 {
                PlacedFootprint: D3D12_PLACED_SUBRESOURCE_FOOTPRINT {
                    Offset: u64::from(i * PITCH),
                    Footprint: D3D12_SUBRESOURCE_FOOTPRINT {
                        Format: desc.Format,
                        Width: width,
                        Height: 1,
                        Depth: 1,
                        RowPitch: PITCH,
                    },
                },
            },
        };
        // SAFETY: one in-bounds, single-sampled scene row, aligned
        // destination footprint and an open presentation list.
        unsafe { list.CopyTextureRegion(&to, 0, 0, 0, &from, Some(&row)) };
    }
    p.pending = Some((scene, frame));
    p.after = None;
    true
}

pub(crate) fn submitted(recorded: bool, flown: u64) {
    if recorded && let Some(Some(probe)) = PROBE.get() {
        // A zero ordinal is the synchronous path. The next tick still
        // checks the latest started submission, as the pass recorder does.
        let after = if flown == 0 {
            crate::host::started().max(1)
        } else {
            flown
        };
        probe.lock().unwrap_or_else(|e| e.into_inner()).after = Some(after);
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn scene(format: DXGI_FORMAT, hdr: bool) -> Scene {
        Scene {
            format,
            hdr,
            size: [COLUMNS, ROWS],
            upscaler: crate::dlss::OWN,
        }
    }

    fn solid(scene: Scene, pixel: &[u8]) -> Stats {
        let line = pixel.repeat(COLUMNS as usize);
        let mut stats = Stats::default();
        for _ in 0..ROWS {
            stats.row(scene, &line);
        }
        stats
    }

    #[test]
    fn white_probe_requires_all_channels_and_ignores_isolated_highlights() {
        for fmt in [DXGI_FORMAT_R8G8B8A8_UNORM, DXGI_FORMAT_B8G8R8A8_UNORM] {
            let s = scene(fmt, false);
            assert!(solid(s, &[255, 255, 255, 0]).suspect());
            assert!(!solid(s, &[255, 255, 0, 255]).suspect());
            assert!(!solid(s, &[0, 0, 0, 255]).suspect());
            let mut patch = Stats::default();
            patch.row(s, &[255; (4 * COLUMNS) as usize]);
            assert_eq!(patch.white, COLUMNS);
            assert!(!patch.suspect());
        }
    }

    #[test]
    fn white_probe_distinguishes_hdr_paper_white_from_a_full_white_signal() {
        let s = scene(DXGI_FORMAT_R10G10B10A2_UNORM, true);
        for nits in [80.0, 203.0, 500.0] {
            let pixel = crate::hdr::pq_word([255; 3], nits);
            assert!(!solid(s, &pixel.to_le_bytes()).suspect());
        }
        assert_eq!(solid(s, &u32::MAX.to_le_bytes()).white, SAMPLES);
    }

    #[test]
    fn white_probe_counts_non_finite_half_float_colour_but_not_alpha() {
        let s = scene(DXGI_FORMAT_R16G16B16A16_FLOAT, false);
        for bad in [0x7c00u16, 0xfc00, 0x7e00] {
            let [lo, hi] = bad.to_le_bytes();
            let stats = solid(s, &[0, 0, lo, hi, 0, 0, 0, 0]);
            assert_eq!(stats.invalid, SAMPLES);
            assert!(stats.suspect());
            assert!(!solid(s, &[0, 0, 0, 0, 0, 0, lo, hi]).suspect());
        }
    }

    #[test]
    fn white_probe_waits_for_submission_and_completion_and_bounds_footprints() {
        assert!(!ready(None, 100));
        assert!(!ready(Some(22), 21));
        assert!(ready(Some(22), 22));
        let s = Scene {
            size: [7680, 4320],
            ..scene(DXGI_FORMAT_R16G16B16A16_FLOAT, false)
        };
        assert!(s.width() as usize * s.bpp() <= PITCH as usize);
        assert_eq!(PITCH % 512, 0);
        assert!(BYTES <= 160 * 1024);
    }
}
