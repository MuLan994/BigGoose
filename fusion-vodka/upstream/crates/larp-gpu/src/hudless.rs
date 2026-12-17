//! In-place interface composite detection, after larp-more-better v0.6.3.
//! Separate presentation planes never need this copy. A recording holds
//! its copy until retirement. Only submission publishes it, and the very
//! next present either consumes it once or discards it.
use super::*;
use std::sync::atomic::{AtomicUsize, Ordering::{Acquire, Release}};

const COMPOSITE: [&str; 2] = ["0602c2384acbb3b2", "a78d088fa55aa495"];
const MAX_SLOTS: usize = 4;
static TARGETS: [AtomicUsize; 4] = [const { AtomicUsize::new(0) }; 4];
static NEXT: AtomicUsize = AtomicUsize::new(0);
static EPOCH: AtomicU64 = AtomicU64::new(0);
static FSR_REJECTED: AtomicBool = AtomicBool::new(false);
static POOL: Mutex<Vec<Arc<ID3D12Resource>>> = Mutex::new(Vec::new());
static INBOX: Mutex<Option<Submitted>> = Mutex::new(None);

#[derive(Clone, Copy, PartialEq, Eq)]
struct Key {
    target: usize,
    size: [u32; 2],
    format: DXGI_FORMAT,
    generator: Generator,
    epoch: u64,
}

struct Submitted {
    key: Key,
    frame: u64,
    // Ambiguous (two composites) is a miss, never a guess about draw order.
    scene: Option<Arc<ID3D12Resource>>,
}

fn enabled(generator: Generator) -> bool {
    static ON: OnceLock<bool> = OnceLock::new();
    (generator == Generator::Goosefg || (generator == Generator::Fsr && !FSR_REJECTED.load(Relaxed)))
    && *ON.get_or_init(|| {
        !matches!(std::env::var("VODKA_FG_HUDLESS").ok().as_deref(), Some("off" | "0" | "false"))
    })
}

fn seen(target: usize) -> bool {
    TARGETS.iter().any(|t| t.load(Relaxed) == target)
}

fn eligible(desc: &D3D12_RESOURCE_DESC) -> Option<DXGI_FORMAT> {
    if desc.Dimension != D3D12_RESOURCE_DIMENSION_TEXTURE2D || desc.MipLevels != 1
        || desc.DepthOrArraySize != 1 || desc.SampleDesc.Count != 1 || desc.SampleDesc.Quality != 0
        || desc.Width == 0 || desc.Width > 16384 || desc.Height == 0 || desc.Height > 16384
    {
        return None;
    }
    crate::host::swap_format(desc.Format)
}

fn slot(mut desc: D3D12_RESOURCE_DESC, format: DXGI_FORMAT) -> Option<Arc<ID3D12Resource>> {
    desc.Format = format;
    desc.Flags = D3D12_RESOURCE_FLAG_NONE;
    desc.Alignment = 0;
    let mut pool = held(&POOL);
    let replace = match copy_slot(&pool, |texture| {
        // SAFETY: the pool keeps this texture alive.
        let d = unsafe { texture.GetDesc() };
        d.Width == desc.Width && d.Height == desc.Height && d.Format == format
    })? {
        CopySlot::Reuse(i) => return Some(pool[i].clone()),
        CopySlot::Replace(i) => Some(i),
        CopySlot::New if pool.len() < MAX_SLOTS => None,
        CopySlot::New => return None,
    };
    // Don't allocate an optional full-resolution buffer under VRAM pressure.
    let reserve = desc.Width * u64::from(desc.Height) * 8;
    if crate::cardmem::fresh_figures()
        .is_some_and(|f| f.budget != 0 && f.used.saturating_add(reserve) >= f.target())
    {
        return None;
    }
    let capture = Arc::new(texture(&desc, INPUT_REST)?);
    if let Some(i) = replace {
        pool[i] = capture.clone();
    } else {
        pool.push(capture.clone());
    }
    Some(capture)
}

fn matches_composite(stages: [&str; 2]) -> bool {
    stages == COMPOSITE || stages == [COMPOSITE[1], COMPOSITE[0]]
}

/// Called only for a successful one-triangle draw on one colour target,
/// without depth. The list's preparation already marked this target used.
pub(crate) fn before_draw(list: &HostList, target: This, pipeline: This) {
    let Some(generator) = running().filter(|g| enabled(*g)) else { return };
    if crate::xefg::presents() { return; }
    let Some(p) = crate::pipeline::peek_host_pipeline(pipeline) else { return };
    let [a, b] = p.stages.as_slice() else { return };
    if p.compute || p.mesh || !matches_composite([&a.shader.hash, &b.shader.hash]) {
        return;
    }
    let epoch = EPOCH.load(Acquire);
    let Some(source) = crate::resource::host_copy(target) else { return };
    let identity = source.texture.as_raw() as usize;
    if !seen(identity) || source.rest().is_some() || source.shape() != [1, 1, 1] {
        return;
    }
    let Some(layout) = list.layout_of_now(&source, 0) else { return };
    if layout != crate::barriers::state_layout(D3D12_RESOURCE_STATE_RENDER_TARGET.0 as u32) {
        return;
    }
    // SAFETY: the host copy owns this texture.
    let desc = unsafe { source.texture.GetDesc() };
    let Some(format) = eligible(&desc) else { return };
    let Some(scene) = slot(desc, format) else { return };
    let key = Key { target: identity, size: [desc.Width as u32, desc.Height], format, generator, epoch };
    use crate::barriers::{ACCESS_COPY_SOURCE, WHOLE, around, record_textures};
    let [to, back] = around(&source.texture, WHOLE, layout, ACCESS_COPY_SOURCE);
    list.flush_pending_barriers();
    record_textures(&list.list, &[to]);
    // SAFETY: matching single-sampled 2D textures from the same format
    // family. Restore the scene for compute and the target for the draw.
    unsafe {
        list.list.ResourceBarrier(&[transition(&scene, INPUT_REST, D3D12_RESOURCE_STATE_COPY_DEST)]);
        list.list.CopyResource(scene.as_ref(), &source.texture);
        list.list.ResourceBarrier(&[transition(&scene, D3D12_RESOURCE_STATE_COPY_DEST, INPUT_REST)]);
    }
    record_textures(&list.list, &[back]);
    list.hold(Box::new(source));
    list.hold(Box::new(scene.clone()));
    list.defer_host(move || {
        let mut pending = held(&INBOX);
        if EPOCH.load(Acquire) != key.epoch { return; }
        let frame = crate::frame::current();
        if let Some(earlier) = pending.as_mut().filter(|earlier| earlier.frame == frame) {
            earlier.scene = None;
        } else {
            *pending = Some(Submitted { key, frame, scene: Some(scene.clone()) });
        }
    });
}

fn accepts(key: Key, submitted: u64, expected: Key, frame: u64, separate_allowed: bool) -> bool {
    separate_allowed && key == expected && submitted == frame
}

pub(super) fn presented(
    shown: &crate::resource::HostTexture,
    size: [u32; 2],
    format: DXGI_FORMAT,
    generator: Generator,
    separate_allowed: bool,
) -> Option<Arc<ID3D12Resource>> {
    if !enabled(generator) { return None; }
    let submitted = held(&INBOX).take();
    if !separate_allowed || shown.rest().is_some() {
        return None;
    }
    let target = shown.texture.as_raw() as usize;
    if !seen(target) {
        TARGETS[NEXT.fetch_add(1, Relaxed) % TARGETS.len()].store(target, Relaxed);
    }
    let capture = submitted?;
    let key = Key { target, size, format, generator, epoch: EPOCH.load(Acquire) };
    if !accepts(capture.key, capture.frame, key, crate::frame::current(), separate_allowed) {
        return None;
    }
    let scene = capture.scene?;
    static SAID: Once = Once::new();
    SAID.call_once(|| tracing::info!(?generator, ?size, "frame generation: matched submitted scene before the UI composite"));
    Some(scene)
}

/// A provider can reject the optional input. Do not re-dispatch after
/// partial recording. The caller shows the original and resets history.
pub(super) fn reject_fsr() {
    if !FSR_REJECTED.swap(true, Relaxed) {
        reset();
        tracing::warn!("FSR interpolation failed with a pre-UI input, falling back to the original image for this session");
    }
}

pub(super) fn reset() {
    EPOCH.fetch_add(1, Release);
    for t in &TARGETS { t.store(0, Relaxed); }
    held(&INBOX).take();
    // In-flight slots remain alive through their recording and FG fences.
    held(&POOL).clear();
}

#[cfg(test)]
mod tests {
    use super::*;
    use windows::Win32::Graphics::Dxgi::Common::DXGI_FORMAT_R8G8B8A8_UNORM;

    #[test]
    fn hudless_only_accepts_known_composite_and_matching_submit() {
        assert!(matches_composite(COMPOSITE));
        assert!(matches_composite([COMPOSITE[1], COMPOSITE[0]]));
        assert!(!matches_composite([COMPOSITE[1], COMPOSITE[1]]));
        let key = Key { target: 1, size: [1920, 1080], format: DXGI_FORMAT_R8G8B8A8_UNORM,
            generator: Generator::Goosefg, epoch: 4 };
        assert!(accepts(key, 8, key, 8, true));
        assert!(!accepts(key, 8, key, 9, true));
        assert!(!accepts(key, 8, key, 8, false));
        for other in [Key { target: 2, ..key }, Key { size: [1280, 720], ..key },
            Key { format: DXGI_FORMAT(0), ..key }, Key { epoch: 5, ..key },
            Key { generator: Generator::Fsr, ..key }]
        {
            assert!(!accepts(key, 8, other, 8, true));
        }
    }

    #[test]
    fn hudless_does_not_copy_msaa_arrays_or_unknown_formats() {
        let d = D3D12_RESOURCE_DESC {
            Width: 1280, Height: 720, MipLevels: 1, DepthOrArraySize: 1,
            Format: DXGI_FORMAT_R8G8B8A8_UNORM, Dimension: D3D12_RESOURCE_DIMENSION_TEXTURE2D,
            SampleDesc: DXGI_SAMPLE_DESC { Count: 1, Quality: 0 }, ..Default::default()
        };
        assert_eq!(eligible(&d), Some(d.Format));
        for bad in [D3D12_RESOURCE_DESC { MipLevels: 2, ..d }, D3D12_RESOURCE_DESC { DepthOrArraySize: 2, ..d },
            D3D12_RESOURCE_DESC { SampleDesc: DXGI_SAMPLE_DESC { Count: 4, Quality: 0 }, ..d },
            D3D12_RESOURCE_DESC { Format: DXGI_FORMAT(0), ..d }]
        {
            assert!(eligible(&bad).is_none());
        }
    }
}
