//! AMD FSR in place of the title's FidelityFX upscaler: the second answer
//! of [`crate::dlss`], whose four entry points pass a context made for FSR
//! here. The title's descriptions are FidelityFX's public API, the same
//! structures AMD's PC runtime takes ([`crate::ffx`]), so FSR is the title's
//! own calls passed on with what names the console replaced by the host's:
//! the backend description, the command list and the resources.
//!
//! The runtime picks the newest upscaler the card has (FSR 4 on the AMD
//! cards that have it, else FSR 3.1); [`version`] says which.
//!
//! AMD's documents ask that every input be readable by a compute shader
//! when the dispatch is recorded, and the output writable
//! (`super-resolution-upscaler.md`, "Input resources"). A title texture's
//! host texture is driven by enhanced barriers alone (`crate::barriers`),
//! and is in the layout the title's barriers leave it in: the state the
//! title states in the description. So each resource is stated as the
//! title states it where that holds the read or unordered access the
//! runtime needs; one stated without (the title's reactive and
//! transparency masks, left as its mask pass wrote them,
//! `gctx_ffx_dispatch_pass_q`) is moved for the
//! dispatch and back by a transition of the title's kind
//! ([`crate::barriers::title_transition`]). Not known, the SDK having no
//! backend source: whether the runtime records barriers of its own on what
//! it is handed.

use std::ffi::c_void;
use std::sync::atomic::{AtomicBool, AtomicU64, Ordering::Relaxed};
use std::sync::{Arc, Mutex, OnceLock};

use windows::core::Interface;

use crate::ffx::{self, Header};
use crate::object::This;

/// `ffxCreateContextDescUpscale`.
#[repr(C)]
#[derive(Clone, Copy)]
struct CreateUpscale {
    header: Header,
    flags: u32,
    max_render: [u32; 2],
    max_upscale: [u32; 2],
    message: Option<Message>,
}

/// `ffxCreateContextDescUpscaleVersion`: the version of the headers the
/// descriptions' layout is from.
#[repr(C)]
struct UpscaleVersion {
    header: Header,
    version: u32,
}

/// `ffxApiMessage`.
type Message = unsafe extern "C" fn(kind: u32, text: *const u16);

/// `ffxDispatchDescUpscale` (its booleans as bytes, as the title writes
/// them).
#[repr(C)]
#[derive(Clone, Copy)]
struct DispatchUpscale {
    header: Header,
    command_list: *mut c_void,
    /// Colour, depth, motion vectors, exposure, reactive, transparency and
    /// composition, output.
    resources: [ffx::Resource; 7],
    jitter: [f32; 2],
    vectors_scale: [f32; 2],
    render: [u32; 2],
    upscale: [u32; 2],
    sharpen: u8,
    sharpness: f32,
    frame_ms: f32,
    pre_exposure: f32,
    reset: u8,
    planes: [f32; 2],
    fov: f32,
    meters: f32,
    flags: u32,
}

const _: () = {
    assert!(std::mem::size_of::<ffx::Resource>() == 0x30);
    assert!(std::mem::size_of::<CreateUpscale>() == 0x30);
    assert!(std::mem::offset_of!(DispatchUpscale, jitter) == 0x168);
    assert!(std::mem::offset_of!(DispatchUpscale, sharpness) == 0x18C);
    assert!(std::mem::offset_of!(DispatchUpscale, reset) == 0x198);
    assert!(std::mem::size_of::<DispatchUpscale>() == 0x1B0);
};

const OUTPUT: usize = 6;
/// The inputs the dispatch cannot do without: colour, depth, motion
/// vectors.
const REQUIRED: [usize; 3] = [0, 1, 2];

/// `FFX_UPSCALE_ENABLE_*` create flags the frame generation is told.
const DISPLAY_RESOLUTION_MV: u32 = 1 << 1;
const MV_JITTERED: u32 = 1 << 2;
const DEPTH_INVERTED: u32 = 1 << 3;

/// The runtime's answer, at the first ask.
static PREPARED: OnceLock<Result<String, String>> = OnceLock::new();

/// Makes the runtime ready ([`crate::ffx::prepare`]) and checks that it
/// offers an upscaler on the host device. Ok: the line to print; Err: why
/// FSR is not used.
pub fn prepare() -> Result<String, String> {
    PREPARED
        .get_or_init(|| {
            let line = ffx::prepare()?;
            if ffx::versions(ffx::CREATE_UPSCALE).is_empty() {
                return Err(format!("the FidelityFX runtime offers no upscaler on this device ({line})"));
            }
            Ok(line)
        })
        .clone()
}

/// FSR can answer: [`prepare`] found the runtime and an upscaler.
pub fn ready() -> bool {
    PREPARED.get().is_some_and(Result::is_ok)
}

/// The version the last context made runs, as the runtime names it.
static RUNNING: Mutex<Option<String>> = Mutex::new(None);

/// The FSR version that answers: the one the last context made runs, else
/// the newest the runtime offers (the one it picks).
pub fn version() -> Option<String> {
    let running = RUNNING.lock().unwrap_or_else(|e| e.into_inner()).clone();
    running.or_else(|| if ready() { ffx::versions(ffx::CREATE_UPSCALE).into_iter().next().map(|v| v.1) } else { None })
}

/// The runtime's context. Destroyed when the last share goes: the title's
/// context's, and each host list's that recorded a dispatch of it
/// ([`crate::host::HostList::hold`]), let go once it has run: the runtime
/// releases its resources at once.
struct Runtime {
    /// One caller at a time (`crate::ffx::Api`).
    context: Mutex<Upscaler>,
}

// Only a successful dispatch can consume a pending reset. Keep it per
// context and order it with dispatch under the existing runtime lock.
struct Upscaler {
    handle: ffx::Context,
    gap: bool,
}

impl Upscaler {
    fn record(&mut self, requested: bool, dispatch: impl FnOnce(&mut ffx::Context, bool) -> u32) -> (u32, bool) {
        let reset = requested || self.gap;
        let result = dispatch(&mut self.handle, reset);
        self.gap = result != ffx::OK;
        (result, reset)
    }
}

impl Runtime {
    fn missed(&self) {
        self.context.lock().unwrap_or_else(|e| e.into_inner()).gap = true;
    }
}

// SAFETY: the runtime's handle, used under its lock.
unsafe impl Send for Runtime {}
// SAFETY: as above.
unsafe impl Sync for Runtime {}

impl Drop for Runtime {
    fn drop(&mut self) {
        let Some(api) = ffx::api() else { return };
        let context = self.context.get_mut().unwrap_or_else(|e| e.into_inner());
        // SAFETY: a context the runtime made, used by nothing still to run.
        let result = unsafe { (api.destroy)(&mut context.handle, std::ptr::null()) };
        if result != ffx::OK {
            tracing::warn!(result, "FSR: a context could not be destroyed");
        }
        DESTROYED.fetch_add(1, Relaxed);
    }
}

/// The FSR side of a context the title made: the runtime's, if it made one.
pub(crate) struct Context {
    runtime: Option<Arc<Runtime>>,
}

/// Since the start: contexts made and destroyed, and refused.
static CREATED: AtomicU64 = AtomicU64::new(0);
static DESTROYED: AtomicU64 = AtomicU64::new(0);
static REFUSED: AtomicU64 = AtomicU64::new(0);
/// Since the last report: dispatches recorded, failed, and with nothing
/// recorded (no host list, resource or context).
static EVALUATED: AtomicU64 = AtomicU64::new(0);
static FAILED: AtomicU64 = AtomicU64::new(0);
static SKIPPED: AtomicU64 = AtomicU64::new(0);

/// The runtime's messages, the first 50.
unsafe extern "C" fn message(kind: u32, text: *const u16) {
    static SAID: AtomicU64 = AtomicU64::new(0);
    if text.is_null() || SAID.fetch_add(1, Relaxed) >= 50 {
        return;
    }
    let mut len = 0;
    // SAFETY: the runtime passes a terminated string, valid for the call.
    while unsafe { text.add(len).read() } != 0 {
        len += 1;
    }
    // SAFETY: `len` characters, read above.
    let text = String::from_utf16_lossy(unsafe { std::slice::from_raw_parts(text, len) });
    let kind = if kind == 0 { "error" } else { "warning" };
    tracing::warn!(kind, "FSR: the runtime says: {}", text.trim_end());
}

/// The version description in the chain of the title's creation, if it has
/// one.
fn title_version(desc: *const u8) -> Option<u32> {
    // SAFETY: the title's description, its header first.
    let mut next = unsafe { desc.cast::<Header>().read_unaligned() }.next;
    // (The title chains two: its console backend's and the version.)
    for _ in 0..8 {
        if next.is_null() {
            return None;
        }
        // SAFETY: a description of the title's chain.
        let header = unsafe { next.read_unaligned() };
        if header.kind == ffx::CREATE_UPSCALE_VERSION {
            // SAFETY: `ffxCreateContextDescUpscaleVersion`.
            return Some(unsafe { next.cast::<UpscaleVersion>().read_unaligned() }.version);
        }
        next = header.next;
    }
    None
}

// Adapted from vodka-rdna v1.4.1-pre.2 (20b03d55). Match version components
// exactly so a request for 3.1 cannot accidentally select 3.10 or 4.3.1.
fn provider_matches(name: &str, requested: &str) -> bool {
    !requested.is_empty()
        && requested.split('.').all(|part| !part.is_empty() && part.bytes().all(|b| b.is_ascii_digit()))
        && name.split(|c: char| !c.is_ascii_digit() && c != '.').any(|part| {
            part == requested || part.strip_prefix(requested).is_some_and(|tail| tail.starts_with('.'))
        })
}

fn preferred_provider() -> Option<u64> {
    let requested = std::env::var("LARP_FSR_VERSION").ok()?;
    let requested = requested.trim();
    if requested.is_empty() || requested.eq_ignore_ascii_case("default") {
        return None;
    }
    let versions = ffx::versions(ffx::CREATE_UPSCALE);
    if let Some((id, name)) = versions.iter().find(|(_, name)| provider_matches(name, requested)) {
        tracing::info!(requested, %name, "FSR: selected upscaler provider");
        return Some(*id);
    }
    tracing::warn!(requested, "FSR: requested provider unavailable, using the device default");
    None
}

#[test]
fn provider_selection_uses_complete_version_components() {
    assert!(provider_matches("FSR 3.1.6", "3.1"));
    assert!(provider_matches("4.0.2", "4.0"));
    for version in ["3.10.0", "4.3.1", "13.1.0", "?"] {
        assert!(!provider_matches(version, "3.1"));
    }
    assert!(!provider_matches("3.1.6", ""));
}

/// The title's `ffxCreateContextDescUpscale` made on the PC runtime: its
/// flags and sizes, its version description, the host device's backend in
/// place of its console's, and a message callback of ours (the title gives
/// none). Returns the context and the runtime's result; a refused context
/// has no runtime, and its dispatches record nothing.
pub(crate) fn create(desc: *const u8) -> (Context, u32) {
    let _zone = larp_tracy::zone!("upscaler: FSR context");
    // SAFETY: the title's description of this type.
    let title = unsafe { desc.cast::<CreateUpscale>().read_unaligned() };
    let refused = |why: &str, result: u32| {
        REFUSED.fetch_add(1, Relaxed);
        tracing::error!(
            result,
            "FSR: the title's upscaler context was not made: {why}; its dispatches record nothing and the output keeps \
             what it had"
        );
        (Context { runtime: None }, if result == ffx::OK { ffx::ERROR } else { result })
    };
    let Some(api) = ffx::api() else { return refused("no FidelityFX runtime", ffx::ERROR) };
    if ffx::device_removed() {
        return refused("the host device is removed", ffx::ERROR);
    }
    let Some(mut backend) = ffx::backend() else { return refused("no host device", ffx::ERROR) };
    let version = title_version(desc);
    let mut version_desc = UpscaleVersion { header: Header::new(ffx::CREATE_UPSCALE_VERSION), version: version.unwrap_or(0) };
    if version.is_some() {
        backend.header.next = &mut version_desc.header;
    }
    let mut provider = preferred_provider().map(|version_id| ffx::OverrideVersion {
        header: Header { kind: ffx::OVERRIDE_VERSION, next: backend.header.next },
        version_id,
    });
    if let Some(desc) = provider.as_mut() {
        backend.header.next = &mut desc.header;
    }
    let mut create = CreateUpscale {
        header: Header { kind: ffx::CREATE_UPSCALE, next: &mut backend.header },
        flags: title.flags,
        max_render: title.max_render,
        max_upscale: title.max_upscale,
        message: Some(message as Message),
    };
    let mut context: ffx::Context = std::ptr::null_mut();
    // (What the context takes of the card is in no pool of the account:
    // the system's figures around its making say it.)
    let memory = |when| {
        if let Some(host) = crate::host::host() {
            host.log_video_memory(when);
        }
    };
    memory("right before the FSR context is made");
    // SAFETY: the runtime's call with a chain of our descriptions, alive
    // for the call.
    let result = unsafe { (api.create)(&mut context, &mut create.header, std::ptr::null()) };
    memory("right after the FSR context is made");
    if result != ffx::OK || context.is_null() {
        return refused("the runtime refused it", result);
    }
    CREATED.fetch_add(1, Relaxed);
    let running = ffx::provider(&mut context);
    tracing::info!(
        flags = format_args!("{:#x}", title.flags),
        max_render = format_args!("{}x{}", title.max_render[0], title.max_render[1]),
        max_upscale = format_args!("{}x{}", title.max_upscale[0], title.max_upscale[1]),
        headers = version.map_or("none".to_owned(), |v| format!("{}.{}.{}", v >> 22, (v >> 12) & 0x3FF, v & 0xFFF)),
        runs = running.as_deref().unwrap_or("?"),
        "FSR: the title's upscaler context made"
    );
    *RUNNING.lock().unwrap_or_else(|e| e.into_inner()) = running;
    let upscaler = Upscaler { handle: context, gap: false };
    (Context { runtime: Some(Arc::new(Runtime { context: Mutex::new(upscaler) })) }, ffx::OK)
}

/// `ffxQuery` on an FSR context: the jitter phase count, jitter offset and
/// memory queries passed to the runtime on its context, with no chain (each
/// is a header, plain values and out pointers into the title's memory).
/// None: not passed (no runtime context, or another query), for
/// [`crate::dlss::query`] to answer.
pub(crate) fn query(ctx: &Context, desc: *mut u8) -> Option<u32> {
    let runtime = ctx.runtime.as_ref()?;
    let api = ffx::api()?;
    // SAFETY: the title's description, its header first.
    let kind = unsafe { desc.cast::<Header>().read_unaligned() }.kind;
    let size = match kind {
        ffx::QUERY_UPSCALE_JITTER_PHASE_COUNT => 0x20,
        ffx::QUERY_UPSCALE_JITTER_OFFSET => 0x28,
        ffx::QUERY_UPSCALE_GPU_MEMORY => 0x18,
        _ => return None,
    };
    let mut copy = [0u64; 5];
    // SAFETY: the title's description of `size` bytes, into ours of 40.
    unsafe { std::ptr::copy_nonoverlapping(desc.cast_const(), copy.as_mut_ptr().cast::<u8>(), size) };
    copy[1] = 0;
    let mut context = runtime.context.lock().unwrap_or_else(|e| e.into_inner());
    // SAFETY: the runtime's context and a description of the type it names.
    Some(unsafe { (api.query)(&mut context.handle, copy.as_mut_ptr().cast()) })
}

fn once_failed(what: &str, result: u32) {
    FAILED.fetch_add(1, Relaxed);
    static SAID: AtomicBool = AtomicBool::new(false);
    if !SAID.swap(true, Relaxed) {
        tracing::error!(
            what,
            result,
            "FSR: a call failed; the title's upscaled picture is not written (said once; counted)"
        );
    }
}

/// Test the active rectangle, not the whole allocation. Padded textures and
/// smaller dynamic render sizes are valid, but both axes must be covered.
pub(crate) fn covers([w, h]: [u32; 2], [x, y]: [u32; 2]) -> bool {
    x != 0 && y != 0 && w >= x && h >= y
}

/// FFX_UPSCALE_ENABLE_DISPLAY_RESOLUTION_MOTION_VECTORS and its frame
/// generation counterpart change only the extent of the motion input.
pub(crate) fn guides_fit(
    render: [u32; 2],
    output: [u32; 2],
    display_motion: bool,
    [depth, vectors]: [[u32; 2]; 2],
) -> bool {
    covers(depth, render) && covers(vectors, if display_motion { output } else { render })
}

fn upscale_fits(
    render: [u32; 2],
    output: [u32; 2],
    max_render: [u32; 2],
    max_upscale: [u32; 2],
    display_motion: bool,
    [color, depth, vectors, target]: [[u32; 2]; 4],
) -> bool {
    covers(max_render, render)
        && covers(max_upscale, output)
        && covers(color, render)
        && covers(target, output)
        && guides_fit(render, output, display_motion, [depth, vectors])
}

/// ffxDispatchDescUpscale::upscaleSize may be omitted by the title. Apply
/// the SDK default for the bounds check and for the subsequent motion copy.
pub(crate) fn output_extent(requested: [u32; 2], max_upscale: [u32; 2]) -> [u32; 2] {
    if requested == [0, 0] { max_upscale } else { requested }
}

#[test]
fn omitted_ffx_target_uses_the_context_but_partial_extents_stay_invalid() {
    let max = [2560, 1440];
    assert_eq!(output_extent([0, 0], max), max);
    for invalid in [[0, 1440], [1920, 0]] {
        assert_eq!(output_extent(invalid, max), invalid);
    }
    assert_eq!(output_extent([1920, 1080], max), [1920, 1080]);
}

#[test]
fn amd_fsr_upscale_validates_active_extents_before_sdk_dispatch() {
    let render = [1280, 720];
    let output = [2560, 1440];
    let padded = [2560, 1472];
    let target = output_extent([0, 0], output);
    assert_eq!(target, output);
    assert_eq!(output_extent(render, output), render);
    let valid = |sizes| upscale_fits(render, target, render, output, true, sizes);
    let resources = [render, render, padded, padded];
    assert!(valid(resources));
    for i in 0..4 {
        for axis in 0..2 {
            let mut clipped = resources;
            clipped[i][axis] = if i < 2 { render[axis] - 1 } else { output[axis] - 1 };
            assert!(!valid(clipped));
        }
    }
    let low_mv = [render, render, render, output];
    assert!(!valid(low_mv));
    assert!(upscale_fits(render, target, output, output, false, low_mv));
    assert!(!upscale_fits(render, target, [1279, 720], output, false, low_mv));
    assert!(!upscale_fits(render, target, render, [2560, 1439], false, low_mv));
    for empty in [[0, 720], [1280, 0]] {
        assert!(!upscale_fits(empty, target, render, output, false, resources));
        assert!(!upscale_fits(render, output_extent(empty, output), render, output, false, resources));
    }
}

/// `ffxDispatch` on an FSR context: the title's description recorded by the
/// runtime into the title's host list where the dispatch stands, with the
/// host list and host resources in place of the title's (each described as
/// the host texture is, the runtime's views being made of it), and the
/// layer's sharpening ([`crate::sharpen`]; the title asks none).
pub(crate) fn dispatch(
    ctx: &Context,
    ctx_flags: u32,
    max_render: [u32; 2],
    max_upscale: [u32; 2],
    desc: *const u8,
    title_list: This,
    scalars: crate::dlss::DispatchScalars,
) -> u32 {
    let _zone = larp_tracy::zone!("upscaler: FSR dispatch");
    // SAFETY: the title's description of this type.
    let mut title = unsafe { desc.cast::<DispatchUpscale>().read_unaligned() };
    title.jitter = scalars.jitter;
    title.vectors_scale = scalars.scale;
    title.frame_ms = scalars.frame_ms;
    title.pre_exposure = scalars.pre_exposure;
    title.reset = u8::from(scalars.reset);
    let mut code = ffx::ERROR;
    let mut ran = false;
    crate::list::with_state(title_list, |list, state| {
        ran = true;
        // A refused context can still receive dispatches. Resolve the list
        // first so its miss is attached to the correct deferred recording.
        // Match frame generation's device-loss guard. Keep the miss on this
        // list and skip resource transitions as well as the SDK dispatch.
        let api = ffx::api().filter(|_| !ffx::device_removed());
        let (Some(api), Some(runtime)) = (api, ctx.runtime.as_ref()) else {
            if let Some(runtime) = &ctx.runtime {
                runtime.missed();
            }
            SKIPPED.fetch_add(1, Relaxed);
            crate::dlssfg::missed_upscale(Some(title_list));
            return;
        };
        let named = title.resources.map(|r| r.resource as This);
        // Resolve aliases before transitions: input_resource can record a copy.
        // Keep all seven slots on the stack, including unused optional inputs.
        let host: [_; 7] = std::array::from_fn(|i| match i {
            OUTPUT => crate::dlss::output_resource(list, named[i]),
            _ => crate::dlss::input_resource(list, named[i]),
        });
        // Each resource stated as the title states it, where that holds
        // the runtime's use; else moved for the dispatch (module comment).
        let needs = |i: usize| if i == OUTPUT { ffx::STATE_UNORDERED_ACCESS } else { ffx::STATE_COMPUTE_READ };
        let mut result = None;
        let upscale = output_extent(title.upscale, max_upscale);
        if REQUIRED.into_iter().chain([OUTPUT]).all(|i| host[i].is_some()) {
            let mut moved = [false; 7];
            let mut d = title;
            d.upscale = upscale;
            d.header.next = std::ptr::null_mut();
            d.command_list = list.list.as_raw();
            for (i, resource) in d.resources.iter_mut().enumerate() {
                *resource = match host[i] {
                    Some(h) => ffx::resource(h, resource.state),
                    None => ffx::Resource::NONE,
                };
            }
            // Validate the resolved host copies before recording transitions or
            // asking the AMD runtime to use a stale target across a size change.
            if crate::vendor::policy().fsr_motion_guard {
                let sizes = [0, 1, 2, OUTPUT].map(|i| {
                    let desc = d.resources[i].description;
                    [desc.width, desc.height]
                });
                if !upscale_fits(title.render, upscale, max_render, max_upscale, ctx_flags & DISPLAY_RESOLUTION_MV != 0, sizes) {
                    static SAID: std::sync::Once = std::sync::Once::new();
                    SAID.call_once(|| tracing::warn!(
                        render = ?title.render, ?upscale, ?max_render, ?max_upscale, ?sizes,
                        "AMD FSR: skipping incompatible color, depth, motion or output dimensions (said once; counted)"
                    ));
                    runtime.missed();
                    SKIPPED.fetch_add(1, Relaxed);
                    crate::dlssfg::missed_upscale(Some(title_list));
                    return;
                }
            }
            for (i, resource) in d.resources.iter_mut().enumerate() {
                let original = title.resources[i].state;
                moved[i] = host[i].is_some() && original & needs(i) == 0 && crate::resource::host_side(named[i]).is_some();
                if moved[i] {
                    crate::barriers::title_transition(
                        list, named[i] as usize, u32::MAX, ffx::legacy_state(original), ffx::legacy_state(needs(i)),
                    );
                    resource.state = needs(i);
                }
            }
            let sharpness = crate::sharpen::strength();
            d.sharpen = u8::from(sharpness > 0.0);
            d.sharpness = sharpness;
            let mut context = runtime.context.lock().unwrap_or_else(|e| e.into_inner());
            result = Some(context.record(title.reset != 0, |handle, reset| {
                d.reset = u8::from(reset);
                // SAFETY: the runtime's context, an open host list and live host resources.
                unsafe { (api.dispatch)(handle, &d.header) }
            }));
            drop(context);
            for (i, changed) in moved.into_iter().enumerate() {
                if changed {
                    crate::barriers::title_transition(
                        list, named[i] as usize, u32::MAX, ffx::legacy_state(needs(i)), ffx::legacy_state(title.resources[i].state),
                    );
                }
            }
        } else {
            runtime.missed();
            SKIPPED.fetch_add(1, Relaxed);
            static SAID: AtomicBool = AtomicBool::new(false);
            if !SAID.swap(true, Relaxed) {
                let missing: Vec<_> = REQUIRED.into_iter().chain([OUTPUT]).filter(|&i| host[i].is_none()).collect();
                tracing::warn!(
                    missing = ?missing,
                    "FSR: a dispatch recorded nothing; a resource the title named (by its place: colour 0, depth 1, \
                     motion vectors 2, output 6) has no host copy, and the output keeps what it had (said once; counted)"
                );
            }
        }
        let Some((result, reset)) = result else {
            crate::dlssfg::missed_upscale(Some(title_list));
            return;
        };
        // The runtime left the list in a state of its own.
        state.after_foreign(list);
        // The list's run needs the context: destroyed only after it.
        list.hold(Box::new(runtime.clone()));
        if result != ffx::OK {
            crate::dlssfg::missed_upscale(Some(title_list));
            once_failed("dispatching", result);
            return;
        }
        EVALUATED.fetch_add(1, Relaxed);
        code = ffx::OK;
        // The frame's depth, motion vectors and camera, for the frame
        // generated at its present.
        crate::dlssfg::dispatched(
            list,
            title_list,
            &crate::dlssfg::Dispatched {
                depth: named[1],
                vectors: named[2],
                render: title.render,
                upscale,
                vectors_scale: title.vectors_scale,
                jitter: title.jitter,
                frame_ms: title.frame_ms,
                reset,
                planes: title.planes,
                fov: title.fov,
                depth_inverted: ctx_flags & DEPTH_INVERTED != 0,
                vectors_jittered: ctx_flags & MV_JITTERED != 0,
                vectors_at_output: ctx_flags & DISPLAY_RESOLUTION_MV != 0,
            },
        );
    });
    if !ran {
        if let Some(runtime) = &ctx.runtime {
            runtime.missed();
        }
        crate::dlssfg::missed_upscale(None);
        SKIPPED.fetch_add(1, Relaxed);
    }
    code
}

/// The FSR part of the upscaler's report line (diagnostics builds).
#[cfg(feature = "diagnostics")]
pub(crate) fn report(frames: f64) -> String {
    let per = |v: &AtomicU64| v.swap(0, Relaxed) as f64 / frames;
    format!(
        "FSR {:.2} dispatched, {:.2} failed, {:.2} with nothing recorded (no host list, resource or context); since \
         the start {} contexts made, {} destroyed, {} refused",
        per(&EVALUATED),
        per(&FAILED),
        per(&SKIPPED),
        CREATED.load(Relaxed),
        DESTROYED.load(Relaxed),
        REFUSED.load(Relaxed),
    )
}

#[cfg(test)]
mod history_tests;
