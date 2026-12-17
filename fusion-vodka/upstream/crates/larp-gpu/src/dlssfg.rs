//! Frame generation between the title's presented frames, by one of four
//! generators: NVIDIA's DLSS frame generation, through NVIDIA Streamline
//! ([`crate::streamline`]), AMD's FSR frame generation
//! ([`crate::fsrfg`]), MVFG, or GooseFG. Both local shaders use motion, depth and the same pacer. The number generated to each of
//! the title's (none or up to five, 2x to 6x) and by which
//! generator are asked for at any time ([`ask`], [`ask_generator`], from the
//! layer's settings: at the start and from its menu), within what the
//! generator offers ([`offered`]: DLSS as reported, FSR and GooseFG one, MVFG up to five); off until
//! asked. Unless one is named, DLSS generates where Streamline is loaded
//! and offers it, else FSR where AMD's runtime does. Each generator works
//! with either of the layer's upscalers: both answer the title's upscaler
//! dispatch, which gives frame generation its inputs.
//!
//! The two differ in who shows the frames. With DLSS, Streamline does: the
//! swap chain is its proxy, a frame's camera and inputs are given to it
//! ([`streamline_frame`]) and the title's present, made as it always is,
//! becomes the generated frames and the title's own, each shown at its time
//! by Streamline's pacing. With FSR the layer does: the context is made and
//! driven through AMD's runtime ([`crate::ffx`]), it writes into pictures of
//! ours, and a thread of ours shows them (below). Both need the same three
//! things of each of the title's frames:
//!
//! - its depth and motion vectors, which the title names in its upscaler
//!   dispatch and may write again before its present: [`dispatched`] copies
//!   them, in the title's list where the dispatch stands, into textures of
//!   ours;
//! - its camera, read from the title's viewport record at the same point
//!   (through what `apps/larp` set with [`set_camera_source`]);
//! - its final picture, which is what the title presents: [`present`].
//!
//! The title records a frame's dispatch, submits its lists and presents on
//! different threads, and it records the next frame while this one is still
//! to be presented; so what [`dispatched`] gathers waits by title list until
//! that list is submitted ([`submitted`], on the thread that also presents).
//!
//! With FSR, at a present the frames between the last picture and this one
//! are generated on a list of ours and the first is shown at once; the others
//! and the title's own picture, kept in a texture of ours, are shown at
//! even steps of the title's frame time by a thread of ours ([`pacer`]).
//! The title's present call never waits for any of it.
//!
//! Where the title presents more planes than its picture (`crate::planes`:
//! its interface, of another size), frames are generated from the picture
//! alone, at its own size. The other planes are copied into textures of
//! ours at the present, since the title draws into its own again before
//! the last of the frame's pictures is shown, and every picture shown is
//! drawn over the window with those copies blended over it: the generated
//! ones carry the interface of the frame they lead up to, and no interface
//! goes through the generation.
//!
//! A count asked for is taken at the title's next present ([`switch`]),
//! the one point where nothing of ours is between two of its frames but
//! what still waits to be shown of the last, which every present catches
//! up with:
//!
//! - FSR on: the presenting side ([`Presenting`]) is made there and the
//!   pacer started; inputs gathered before are let go, so the first frame
//!   generated to is one whose dispatch was copied after; the context is
//!   made at the first frame with inputs;
//! - FSR, MVFG or GooseFG off: finish displaying the last real frame, then
//!   drain the presenting side on subsequent presents without waiting for
//!   the GPU. The application can present immediately;
//! - DLSS on, off, or from one count to another: Streamline is given the
//!   new options ([`crate::streamline::dlssg`]). The SDK retains its own
//!   resources while off. Our images retire on the private fence;
//! - from one generator to the other: the one before goes off first, then
//!   the other comes on as above; the generation starts anew.
//!
//! FSR given up after failures ([`give_up`]) goes off at the next
//! present and stays off: a count asked of it later is not taken, and
//! [`offered`] says why. A context AMD's runtime refuses to make is not
//! asked of it again for the same picture, render size and flags; FSR
//! steps aside meanwhile, and DLSS does not take over.

use std::collections::VecDeque;
use std::sync::atomic::{AtomicBool, AtomicU32, AtomicU64, Ordering::Relaxed};
use std::sync::{Arc, Condvar, Mutex, MutexGuard, Once, OnceLock};
use std::time::{Duration, Instant};

use windows::Win32::Graphics::Direct3D12::{
    D3D12_COMMAND_LIST_TYPE_DIRECT, D3D12_FENCE_FLAG_NONE, D3D12_HEAP_FLAG_NONE, D3D12_HEAP_PROPERTIES,
    D3D12_HEAP_TYPE_DEFAULT, D3D12_RESOURCE_DESC, D3D12_RESOURCE_DIMENSION_TEXTURE2D,
    D3D12_RESOURCE_FLAG_ALLOW_DEPTH_STENCIL, D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS, D3D12_RESOURCE_FLAG_NONE,
    D3D12_RESOURCE_STATE_COPY_DEST, D3D12_RESOURCE_STATE_COPY_SOURCE, D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE,
    D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE, D3D12_RESOURCE_STATE_PRESENT, D3D12_RESOURCE_STATE_RENDER_TARGET,
    D3D12_RESOURCE_STATE_UNORDERED_ACCESS, D3D12_RESOURCE_STATES, ID3D12CommandAllocator, ID3D12Fence,
    ID3D12GraphicsCommandList, ID3D12Resource,
};
use windows::Win32::Graphics::Dxgi::Common::{DXGI_FORMAT, DXGI_SAMPLE_DESC};
use windows::Win32::Graphics::Dxgi::IDXGISwapChain3;
use windows::core::Interface;

use crate::host::{Host, HostList, transition};
use crate::object::This;

#[path = "hudless.rs"]
pub(crate) mod hudless;

/// Allow 6x only when the native provider reports it.
const MOST_GENERATED: u32 = 5;

/// The state our input copies are in between the lists that use them.
const INPUT_REST: D3D12_RESOURCE_STATES = D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE;

/// The state our pictures (the kept frame and the generated ones) are in
/// between the lists that use them: the two they are shown from, a copy
/// where a picture has the window's size and nothing lies over it, a draw
/// where not.
const PICTURE_REST: D3D12_RESOURCE_STATES =
    D3D12_RESOURCE_STATES(D3D12_RESOURCE_STATE_COPY_SOURCE.0 | D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE.0);

/// The state our copies of the planes over the picture are in between the
/// lists that use them: the one they are drawn from.
const OVER_REST: D3D12_RESOURCE_STATES = D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE;

/// Evaluations that fail in a row before a generator is given up for the
/// run.
const FAILURES_TO_GIVE_UP: u32 = 8;

/// The frames FSR generates to one of the title's: the one between two of
/// them (`frame-interpolation.md`).
const FSR_MOST: u32 = 1;

/// What generates the frames.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Generator {
    /// NVIDIA's, through Streamline ([`crate::streamline`]), which also
    /// shows the frames.
    Dlss,
    /// AMD's, through its FidelityFX runtime ([`crate::fsrfg`]).
    Fsr,
    /// Motion vectors and depth, using the layer pacer.
    Mvfg,
    /// BigGoose's single midpoint shader, using the layer pacer.
    Goosefg,
}

impl Generator {
    const ALL: [Generator; 4] = [Generator::Dlss, Generator::Fsr, Generator::Mvfg, Generator::Goosefg];

    fn local_shader(self) -> bool {
        matches!(self, Self::Mvfg | Self::Goosefg)
    }

    fn index(self) -> usize {
        self as usize
    }

    pub fn name(self) -> &'static str {
        match self {
            Generator::Dlss => "DLSS",
            Generator::Fsr => "FSR",
            Generator::Mvfg => "MVFG",
            Generator::Goosefg => "GooseFG",
        }
    }
}

/// The count last given to [`ask`].
static ASKED: AtomicU32 = AtomicU32::new(0);

/// The generator last given to [`ask_generator`]: 1 DLSS, 2 FSR, 3 XeSS, 4 MVFG,
/// 5 GooseFG, 0 the default. These IDs differ from the counter slots.
static ASKED_GENERATOR: AtomicU32 = AtomicU32::new(0);

/// [`prepare`]'s findings by generator: the most frames it generates to one
/// of the title's, or why it is not there.
static OFFERED: [OnceLock<Result<u32, String>>; Generator::ALL.len()] = [const { OnceLock::new() }; Generator::ALL.len()];

/// The versions of FSR frame generation AMD's runtime offers on the card,
/// newest first; and the one it runs for the last context made.
static FSR_VERSIONS: OnceLock<Vec<String>> = OnceLock::new();
static FSR_RUNS: Mutex<Option<String>> = Mutex::new(None);

/// Why a generator was given up for the run, once it was.
static GAVE_UP: [OnceLock<String>; Generator::ALL.len()] = [const { OnceLock::new() }; Generator::ALL.len()];

/// Frame generation does without [`prepare`] only where the layer does not
/// answer the title's upscaler.
const NO_UPSCALER: &str =
    "the layer does not answer the title's upscaler, and the frame's depth and motion vectors come from its dispatch";

const NO_CAMERA_HOOK: &str = "no hook for this build (the title's viewport records): no camera";

/// `generator` can generate in this run.
fn can(generator: Generator) -> bool {
    GAVE_UP[generator.index()].get().is_none() && matches!(OFFERED[generator.index()].get(), Some(Ok(_)))
}

/// The most frames `generator` can generate to one of the title's, or why
/// it cannot in this run.
fn offered_by(generator: Generator) -> Result<u32, String> {
    if let Some(why) = GAVE_UP[generator.index()].get() {
        return Err(format!("given up for the rest of the run: {why}"));
    }
    OFFERED[generator.index()]
        .get()
        .cloned()
        .unwrap_or_else(|| Err(NO_UPSCALER.to_owned()))
        .map(|most| most_now(generator, most))
}

/// The most frames DLSS generates to one of the title's, the highest
/// Streamline has said with its frame generation on (0: not said yet).
/// [`prepare`] asks before the swap chain is made, when Streamline may not
/// know. Only ever raised ([`raise_most`]), while an explicit driver step-down
/// cap (`streamline::stepped_down_max`) acts as a hard ceiling.
static DLSS_MOST: AtomicU32 = AtomicU32::new(0);

/// Takes `most`, a count Streamline just said, into `known` only where it
/// is more: a transient 1 (or 0) on resume or on a first poll never lowers
/// a 4x it said before.
fn raise_most(known: &AtomicU32, most: u32) {
    known.fetch_max(most, Relaxed);
}

/// `offered`, what [`prepare`] found for `generator`, or for DLSS what
/// Streamline has said since (capped only if Streamline explicitly stepped down).
fn most_now(generator: Generator, offered: u32) -> u32 {
    let base = most_for(generator, offered, DLSS_MOST.load(Relaxed));
    match (generator, crate::streamline::stepped_down_max()) {
        (Generator::Dlss, Some(cap)) => base.min(cap),
        _ => base,
    }
}

/// For DLSS the more of `offered` and `said` (what Streamline has said,
/// 0 not yet), held to [`MOST_GENERATED`]: a later lower report never takes
/// back an offered multiplier. For FSR `offered`.
fn most_for(generator: Generator, offered: u32, said: u32) -> u32 {
    match generator {
        Generator::Dlss => offered.max(said).min(MOST_GENERATED),
        Generator::Fsr | Generator::Mvfg => offered,
        Generator::Goosefg => offered.min(1),
    }
}

/// The generator [`ask_generator`] named; unless it named one, DLSS where it
/// can generate, else FSR where it can.
fn chosen() -> Generator {
    choose(ASKED_GENERATOR.load(Relaxed))
}

fn choose(id: u32) -> Generator {
    match id {
        1 => Generator::Dlss,
        2 => Generator::Fsr,
        4 => Generator::Mvfg,
        5 => Generator::Goosefg,
        _ if !can(Generator::Dlss) && can(Generator::Fsr) => Generator::Fsr,
        _ => Generator::Dlss,
    }
}

/// The generator that generates when frames are asked for, and the most
/// frames it can generate to one of the title's (DLSS 1 to 3, FSR 1); or
/// why there is no frame generation in this run (no upscaler of the
/// layer's, no camera hook, no Streamline, no AMD runtime, given up after
/// failures, ...).
pub fn offered() -> Result<(Generator, u32), String> {
    let generator = chosen();
    offered_by(generator).map(|most| (generator, most)).map_err(|why| {
        if ASKED_GENERATOR.load(Relaxed) == 0 {
            let fsr = offered_by(Generator::Fsr).err().unwrap_or_default();
            format!("DLSS: {why}; FSR: {fsr}")
        } else {
            format!("{}: {why}", generator.name())
        }
    })
}

/// Asks for `count` frames generated to each of the title's (0: off), from
/// any thread at any time; taken at the title's next present. What will be
/// generated: `count` within what [`offered`] says, 0 where it offers none.
pub fn ask(count: u32) -> u32 {
    ASKED.store(count.min(crate::mvfg::MOST), Relaxed);
    wanted().1
}

/// Asks for a generator (1 DLSS, 2 FSR, 3 XeSS, 4 MVFG, 5 GooseFG; `None`: the default, DLSS
/// where it can generate, else FSR), from any thread at any time; taken at the
/// title's next present (XeSS is picked up at startup by [`crate::xefg`]).
pub fn ask_generator(which: Option<u32>) {
    ASKED_GENERATOR.store(
        match which {
            Some(n @ (1..=5)) => n,
            _ => 0,
        },
        Relaxed,
    );
}

/// Multiplier (`2..=4`) requested via `settings.ini` when `frame_generator = xess`
/// (`3`) and `frame_generation` is non-zero (`1..=3` generated frames), else `0`.
pub(crate) fn asked_xess_multiplier() -> u32 {
    if ASKED_GENERATOR.load(Relaxed) != 3 {
        return 0;
    }
    let generated = ASKED.load(Relaxed);
    if (1..=3).contains(&generated) { generated + 1 } else { 0 }
}

fn unavailable_status(why: &str) -> String {
    if let Some(reason) = why
        .strip_prefix("DLSS: ")
        .and_then(|s| s.strip_prefix(crate::streamline::SUPPORT_RESULT))
    {
        return format!("DLSS error {reason}.");
    }
    format!("Not there: {why}.")
}

/// For the settings menu: how frame generation stands against what was
/// asked for, and which generator generates; empty while none is asked for.
pub fn status() -> String {
    if crate::xefg::presents() {
        let cap_note = match crate::xefg::capped() {
            Some((req, cap)) => format!(" ({req}x requested; Intel caps XeSS FG at {cap}x on non-Intel GPUs — 3x/4x require Intel Arc)"),
            None => String::new(),
        };
        return match crate::xefg::status() {
            Some((version, shown)) => {
                format!("Intel XeSS {version} {shown}x generates (chosen at startup){cap_note}; these entries count in a run without it.")
            }
            None => format!("Intel XeSS frame generation is on (chosen at startup){cap_note}, waiting for the upscaler's frames; these entries count in a run without it."),
        };
    }
    let asked = asked();
    if asked == 0 {
        return String::new();
    }
    if ASKED_GENERATOR.load(Relaxed) == 3 {
        return "XeSS frame generation is unavailable. Enable it at startup with libxess_fg.dll and libxell.dll installed.".to_owned();
    }
    let (generator, most) = match offered() {
        Ok(found) => found,
        Err(why) => return unavailable_status(&why),
    };
    // The layer's upscaler, whose dispatch gives the inputs: as the title
    // was last told, without fixing what it is told first.
    if !crate::dlss::on() {
        return "Needs the layer's upscaler (DLSS or FSR) on.".to_owned();
    }
    let count = asked.min(most);
    let active = (running(), generated_each()) == (Some(generator), count);
    if generator == Generator::Dlss {
        return dlss_status(asked, most, active.then(|| SL_PRESENTS.load(Relaxed)));
    }
    if active && generator == Generator::Fsr && FSR_PAUSED.load(Relaxed) {
        return if crate::overlay::locale::chinese() {
            "高速移动中，FSR 帧生成暂时停用，减速后自动恢复。"
        } else {
            "FSR interpolation paused during fast motion. It resumes at lower speeds."
        }
        .to_owned();
    }
    if generator == Generator::Goosefg {
        return match (crate::overlay::locale::chinese(), active) {
            (true, true) => "GooseFG 2x · 镜头切换或输入中断时只显示原帧。",
            (true, false) => "GooseFG 仅支持 2x，下一帧生效。",
            (false, true) => "GooseFG 2x. Original frames only on cuts or missing inputs.",
            (false, false) => "GooseFG supports 2x only. Applies on the next present.",
        }.to_owned();
    }
    let mut said = if active && generator == Generator::Mvfg {
        format!("MVFG generates {count} to each frame ({}x).", count + 1)
    } else if active {
        format!("FSR generates {count} to each frame ({}x), by {}.", count + 1, fsr_version())
    } else {
        format!("{}: taken at the title's next present.", generator.name())
    };
    if asked > most {
        said.push_str(&format!(" Its most is {}x.", most + 1));
    }
    said
}

/// The version of FSR frame generation that runs: the one AMD's runtime
/// named for the last context made, else the newest it offers, which it
/// makes unless told otherwise.
fn fsr_version() -> String {
    held(&FSR_RUNS).clone().unwrap_or_else(|| {
        FSR_VERSIONS.get().and_then(|v| v.first()).map_or_else(|| "?".to_owned(), |v| format!("{v} (offered)"))
    })
}

/// What was asked for.
fn asked() -> u32 {
    ASKED.load(Relaxed)
}

/// The generator asked for, and the count asked for within what it offers.
/// For XeSS, 0 (FSR's, which turns the layer's generation off): that is
/// Intel's swap chain (`crate::xefg`), taken at startup, and the layer's
/// own generators never stand in for it.
fn wanted() -> (Generator, u32) {
    if ASKED_GENERATOR.load(Relaxed) == 3 {
        return (Generator::Fsr, 0);
    }
    let generator = chosen();
    match OFFERED[generator.index()].get() {
        Some(Ok(most)) if can(generator) => (generator, asked().min(most_now(generator, *most))),
        _ => (generator, 0),
    }
}

/// The available generator that will handle the next present. XeSS owns
/// its own swap chain and is handled separately.
pub(crate) fn wanted_generator() -> Option<Generator> {
    if asked() == 0 || crate::xefg::on() {
        return None;
    }
    let (generator, count) = wanted();
    (count != 0).then_some(generator)
}

/// Whether DLSS Frame Generation through Streamline is currently requested.
pub(crate) fn dlss_wanted() -> bool {
    wanted_generator() == Some(Generator::Dlss)
}

/// The frames generated to each of the title's as of its last present (0:
/// off), and the generator (its index and one; 0: off); changed only by
/// [`switch`], under the lock of [`PRESENTING`], which holds a presenting
/// side exactly while they are not 0.
static GENERATED_EACH: AtomicU32 = AtomicU32::new(0);
static RUNNING: AtomicU32 = AtomicU32::new(0);

/// The frames generated to each of the title's now (0: off).
pub fn generated_each() -> u32 {
    GENERATED_EACH.load(Relaxed)
}

/// The generator that generates now.
pub fn running() -> Option<Generator> {
    Generator::ALL.into_iter().find(|g| g.index() as u32 + 1 == RUNNING.load(Relaxed))
}

fn held<T>(mutex: &Mutex<T>) -> MutexGuard<'_, T> {
    mutex.lock().unwrap_or_else(|e| e.into_inner())
}

/// The title's camera for the frame it is drawing: its camera matrix (rows
/// right, up, back and position in the world; a point of the camera's
/// space times the matrix is the point in the world) and its projection's
/// near and far distance, vertical field of view in degrees and aspect.
#[derive(Clone, Copy, Debug)]
pub struct Camera {
    pub matrix: [[f32; 4]; 4],
    pub near: f32,
    pub far: f32,
    pub fov_degrees: f32,
    pub aspect: f32,
}

static CAMERA_SOURCE: OnceLock<fn() -> Option<Camera>> = OnceLock::new();

/// Sets what reads the title's camera on the thread that records its
/// upscaler dispatch. Without one no frame is generated.
pub fn set_camera_source(source: fn() -> Option<Camera>) {
    let _ = CAMERA_SOURCE.set(source);
}

/// Asks each generator whether it is there, and keeps the answers for
/// [`offered`]: Streamline, set up when the host device was made, and AMD's
/// runtime, once [`crate::ffx::prepare`] loaded it. The lines to print:
/// each generator's answer, and what frame generation starts with.
pub fn prepare() -> Vec<String> {
    let mut lines = Vec::new();
    for generator in Generator::ALL {
        let found = OFFERED[generator.index()]
            .get_or_init(|| match generator {
                Generator::Dlss => available_dlss(),
                Generator::Fsr => available_fsr(),
                Generator::Mvfg => CAMERA_SOURCE.get().map(|_| crate::mvfg::MOST).ok_or_else(|| NO_CAMERA_HOOK.to_owned()),
                Generator::Goosefg => CAMERA_SOURCE.get().map(|_| 1).ok_or_else(|| NO_CAMERA_HOOK.to_owned()),
            })
            .clone();
        let name = generator.name();
        lines.push(match found {
            Ok(most) => format!(
                "frame generation by {name} available: at most {most} generated to each frame of the title ({}x){}",
                most + 1,
                match generator {
                    Generator::Dlss | Generator::Mvfg | Generator::Goosefg => String::new(),
                    Generator::Fsr => format!("; versions {}", FSR_VERSIONS.get().map_or(String::new(), |v| v.join(", "))),
                }
            ),
            Err(why) => format!("frame generation by {name} not there: {why}"),
        });
    }
    let ((generator, start), asked) = (wanted(), asked());
    let name = generator.name();
    lines.push(format!(
        "frame generation {}; changed in the layer's menu, made at the first present it is on for",
        match start {
            0 => "off at the start".to_owned(),
            n if n < asked => format!("by {name} at the start, {n} generated to each frame ({}x; asked {}x)", n + 1, asked + 1),
            n => format!("by {name} at the start, {n} generated to each frame ({}x)", n + 1),
        },
    ));
    lines
}

/// The most frames DLSS generates to one of the title's, or why it is not
/// there: Streamline with its frame generation, which it loads only on a
/// card and driver that support it.
fn available_dlss() -> Result<u32, String> {
    if !crate::streamline::active() {
        return Err(crate::streamline::status().unwrap_or_else(|| "Streamline is not set up".to_owned()));
    }
    if CAMERA_SOURCE.get().is_none() {
        return Err(NO_CAMERA_HOOK.to_owned());
    }
    // The MFG Unlocker generates up to 4x whatever Streamline reports (#198).
    if crate::streamline::mfg_unlocker_loaded() {
        return Ok(3);
    }
    // One until Streamline says more ([`DLSS_MOST`]).
    Ok(crate::streamline::dlssg_state().map_or(1, |(_, _, most)| most.clamp(1, MOST_GENERATED)))
}

/// The most frames FSR generates to one of the title's, or why it is not
/// there: AMD's runtime, and a version of its frame generation for the card.
fn available_fsr() -> Result<u32, String> {
    crate::ffx::prepare().map_err(|why| format!("AMD's FidelityFX runtime is not there: {why}"))?;
    if CAMERA_SOURCE.get().is_none() {
        return Err(NO_CAMERA_HOOK.to_owned());
    }
    let versions: Vec<String> = crate::ffx::versions(crate::ffx::CREATE_FRAMEGENERATION).into_iter().map(|(_, name)| name).collect();
    if versions.is_empty() {
        return Err("AMD's FidelityFX runtime offers no frame generation on this card".to_owned());
    }
    let _ = FSR_VERSIONS.set(versions);
    Ok(FSR_MOST)
}

/// What the layer's answer to the title's upscaler dispatch (DLSS's or
/// FSR's) knows of the frame.
pub(crate) struct Dispatched {
    /// The title's depth and motion vector textures.
    pub depth: This,
    pub vectors: This,
    pub render: [u32; 2],
    pub upscale: [u32; 2],
    pub vectors_scale: [f32; 2],
    /// As passed to the upscaler, in render pixels.
    pub jitter: [f32; 2],
    /// Time represented by this frame's motion, from the upscaler dispatch.
    pub frame_ms: f32,
    pub reset: bool,
    /// The two plane distances of the description (the title swaps them
    /// when its depth is inverted) and its vertical field of view, radians.
    pub planes: [f32; 2],
    pub fov: f32,
    pub depth_inverted: bool,
    pub vectors_jittered: bool,
    pub vectors_at_output: bool,
}

/// Our copies of a frame's depth and motion vectors. Whoever names them in
/// a list holds a share until the list has run.
struct InputCopies {
    depth: ID3D12Resource,
    vectors: ID3D12Resource,
    made_for: [D3D12_RESOURCE_DESC; 2],
}

/// Generation uses the presented picture, not necessarily the most recent
/// upscale target or the window. Check the active vector area too: a large
/// pooled texture does not make stale pixels outside that area valid.
fn fsr_guides_fit(
    picture: [u32; 2],
    render: [u32; 2],
    vectors_size: [u32; 2],
    vectors_at_output: bool,
    guides: &[D3D12_RESOURCE_DESC; 2],
) -> bool {
    let sizes = guides.each_ref().map(|d| [u32::try_from(d.Width).unwrap_or(u32::MAX), d.Height]);
    crate::fsr::covers(picture, render)
        && (!vectors_at_output || crate::fsr::covers(vectors_size, picture))
        && crate::fsr::guides_fit(render, picture, vectors_at_output, sizes)
}

/// Depth and motion can each have a different active rectangle in a pooled
/// texture. GooseFG samples both, so neither may address outside its copy.
fn goose_guides_fit(render: [u32; 2], motion: [u32; 2], guides: &[D3D12_RESOURCE_DESC; 2]) -> bool {
    guides.iter().zip([render, motion]).all(|(d, active)| {
        crate::fsr::covers([u32::try_from(d.Width).unwrap_or(u32::MAX), d.Height], active)
    })
}

/// A frame's inputs, from its dispatch to its present.
struct Inputs {
    copies: Arc<InputCopies>,
    render: [u32; 2],
    /// The part of the motion vector texture the frame uses.
    vectors_size: [u32; 2],
    vectors_scale: [f32; 2],
    jitter: [f32; 2],
    frame_ms: f32,
    reset: bool,
    planes: [f32; 2],
    fov: f32,
    depth_inverted: bool,
    vectors_jittered: bool,
    vectors_at_output: bool,
    camera: Option<Camera>,
    consumed: crate::framewarp::ConsumedInput,
    // An NR activation and its dispatch. Zero means NR was inactive.
    serial: u64,
    nr_epoch: u64,
}

/// A slot with no references outside the pool is safe to write again.
/// Sized with headroom for record-ahead lists, submitted inputs, and pacer/SL holds.
const COPY_SLOTS: usize = 12;
static COPIES: Mutex<Vec<Arc<InputCopies>>> = Mutex::new(Vec::new());
// Once the final input consumer stops, retry only while a recorded or
// in-flight list still holds an input. Keep the normal off path lock-free.
static POOLED: AtomicBool = AtomicBool::new(false);
static CAPTURE_EPOCH: AtomicU64 = AtomicU64::new(0);

fn trim_input_pool<T>(pool: &Mutex<Vec<Arc<T>>>, populated: &AtomicBool) {
    if !populated.load(std::sync::atomic::Ordering::Acquire) {
        return;
    }
    // An upscaler may still be allocating copies during a settings change.
    // Don't delay a real present on its allocator or release COM under lock.
    let Ok(mut slots) = pool.try_lock() else { return };
    let unused: Vec<_> = slots.extract_if(.., |slot| Arc::strong_count(slot) == 1).collect();
    populated.store(!slots.is_empty(), std::sync::atomic::Ordering::Release);
    drop(slots);
    drop(unused);
}

#[derive(Debug, PartialEq, Eq)]
enum CopySlot {
    Reuse(usize),
    Replace(usize),
    New,
}

fn copy_slot<T>(pool: &[Arc<T>], fits: impl Fn(&T) -> bool) -> Option<CopySlot> {
    let mut idle = None;
    for (index, copies) in pool.iter().enumerate() {
        if Arc::strong_count(copies) == 1 {
            if fits(copies) {
                return Some(CopySlot::Reuse(index));
            }
            idle = Some(index);
        }
    }
    idle.map(CopySlot::Replace).or_else(|| (pool.len() < COPY_SLOTS).then_some(CopySlot::New))
}

/// Inputs by title list until submission, or `None` if the upscale or
/// the input copy failed.
static PENDING: Mutex<Vec<(usize, Option<Inputs>)>> = Mutex::new(Vec::new());
static PENDING_ANY: AtomicBool = AtomicBool::new(false);

/// The last submitted dispatch, until present. Some(None) is an explicit
/// miss: a recovery before that same present cannot reuse pre-miss history.
static SUBMITTED: Mutex<Option<Option<Inputs>>> = Mutex::new(None);

fn take_submitted() -> Option<Inputs> {
    let submitted = held(&SUBMITTED).take();
    if matches!(submitted, Some(None)) && crate::framewarp::active() {
        crate::framewarp::missed_present();
    }
    submitted.flatten()
}

/// `None` means no earlier dispatch. A failed copy, like an explicit cut,
/// breaks continuity even if a later dispatch supplies usable resources.
fn carry_reset<T>(
    previous: Option<&mut Option<T>>,
    next: &mut Option<T>,
    reset: impl Fn(&mut T) -> &mut bool,
) {
    if let (Some(prior), Some(input)) = (previous, next) {
        *reset(input) |= prior.as_mut().is_none_or(|earlier| *reset(earlier));
    }
}

// Since the last report.
/// By generator ([`Generator::index`]).
static GENERATED: [AtomicU64; Generator::ALL.len()] = [const { AtomicU64::new(0) }; Generator::ALL.len()];
static PRESENTED: AtomicU64 = AtomicU64::new(0);
static TITLE_FRAMES: AtomicU64 = AtomicU64::new(0);
/// By generator.
static FAILED: [AtomicU64; Generator::ALL.len()] = [const { AtomicU64::new(0) }; Generator::ALL.len()];
static NO_INPUTS: AtomicU64 = AtomicU64::new(0);
static NO_CAMERA: AtomicU64 = AtomicU64::new(0);
static STEPPED_ASIDE: AtomicU64 = AtomicU64::new(0);
static FAST_FRAMES: AtomicU64 = AtomicU64::new(0);
// Status only. Keep the configured count live so we continue to capture the camera.
static FSR_PAUSED: AtomicBool = AtomicBool::new(false);
static RESETS: AtomicU64 = AtomicU64::new(0);
static LATE: AtomicU64 = AtomicU64::new(0);
static DROPPED: AtomicU64 = AtomicU64::new(0);
static COPIED: AtomicU64 = AtomicU64::new(0);
static UNSUBMITTED: AtomicU64 = AtomicU64::new(0);
/// Since the start; by generator.
static FEATURES: AtomicU64 = AtomicU64::new(0);
static COPIES_MADE: AtomicU64 = AtomicU64::new(0);

fn describe(texture: &ID3D12Resource) -> (D3D12_RESOURCE_DESC, (u64, u32, i32)) {
    // SAFETY: a live resource.
    let desc = unsafe { texture.GetDesc() };
    (desc, (desc.Width, desc.Height, desc.Format.0))
}

/// A texture of ours like `desc`, in `state`.
fn texture(desc: &D3D12_RESOURCE_DESC, state: D3D12_RESOURCE_STATES) -> Option<ID3D12Resource> {
    let host = crate::host::host()?;
    let heap = D3D12_HEAP_PROPERTIES { Type: D3D12_HEAP_TYPE_DEFAULT, ..Default::default() };
    let mut made: Option<ID3D12Resource> = None;
    // SAFETY: plain creation of a texture.
    match unsafe { host.device.CreateCommittedResource(&heap, D3D12_HEAP_FLAG_NONE, desc, state, None, &mut made) } {
        Ok(()) => made.inspect(|t| crate::hostmem::committed(crate::hostmem::Pool::FrameGen, &heap, t)),
        Err(e) => {
            static SAID: AtomicBool = AtomicBool::new(false);
            if !SAID.swap(true, Relaxed) {
                tracing::warn!(
                    error = %e,
                    width = desc.Width,
                    height = desc.Height,
                    format = desc.Format.0,
                    "frame generation: a texture of ours could not be made (said once)"
                );
            }
            None
        }
    }
}

/// Reuses idle copies of the same shape, or makes a pair in a free slot.
/// If all slots are held by lists or presents, this frame skips generation.
fn input_copies(depth: &ID3D12Resource, vectors: &ID3D12Resource) -> Option<Arc<InputCopies>> {
    let (depth_desc, depth_key) = describe(depth);
    let (vectors_desc, vectors_key) = describe(vectors);
    // As the title's, less what only its own use needs: a copy is written
    // by copies and read by the feature.
    let like = |mut desc: D3D12_RESOURCE_DESC| {
        desc.Alignment = 0;
        desc.Flags &= D3D12_RESOURCE_FLAG_ALLOW_DEPTH_STENCIL;
        desc
    };
    let made_for = [like(depth_desc), like(vectors_desc)];
    let mut pool = held(&COPIES);
    let replace = match copy_slot(&pool, |copies| copies.made_for == made_for)? {
        CopySlot::Reuse(index) => return Some(pool[index].clone()),
        CopySlot::Replace(index) => Some(index),
        CopySlot::New => None,
    };
    let made = Arc::new(InputCopies {
        depth: texture(&made_for[0], INPUT_REST)?,
        vectors: texture(&made_for[1], INPUT_REST)?,
        made_for,
    });
    COPIES_MADE.fetch_add(1, Relaxed);
    tracing::debug!(
        depth = format_args!("{}x{} format {}", depth_key.0, depth_key.1, depth_key.2),
        motion_vectors = format_args!("{}x{} format {}", vectors_key.0, vectors_key.1, vectors_key.2),
        "frame generation: copies of the frame's depth and motion vectors made"
    );
    if let Some(index) = replace {
        pool[index] = made.clone();
    } else {
        pool.push(made.clone());
    }
    POOLED.store(true, std::sync::atomic::Ordering::Release);
    Some(made)
}

fn wants_inputs() -> bool {
    generated_each() != 0 || guides_shared()
}

// CopyResource reads every mip, slice and plane. The submitted layout alone
// can be stale at this dispatch, even when it covers the whole texture.
fn guide_transitions(
    [mips, slices, planes]: [u32; 3],
    mut layout_now: impl FnMut(u32) -> Option<u32>,
    mut transition: impl FnMut([u32; 6], u32),
) -> Option<()> {
    for index in 0..mips.checked_mul(slices)?.checked_mul(planes)? {
        let layout = layout_now(index)?;
        if !crate::barriers::holds(layout, crate::barriers::ACCESS_COPY_SOURCE) {
            transition([index, 0, 0, 0, 0, 0], layout);
        }
    }
    Some(())
}

/// The title's upscaler dispatch was answered on `list`, the host side of
/// `title_list`: the frame's depth and motion vectors are copied where the
/// dispatch stands, and its camera is read.
pub(crate) fn dispatched(list: &HostList, title_list: This, d: &Dispatched) {
    let epoch = CAPTURE_EPOCH.load(std::sync::atomic::Ordering::Acquire);
    if !wants_inputs() {
        return;
    }
    let _zone = larp_tracy::zone!("frame generation: copy the frame's inputs");
    let (Some(depth), Some(vectors)) = (crate::resource::host_copy(d.depth), crate::resource::host_copy(d.vectors)) else {
        missed_upscale(Some(title_list));
        return;
    };
    let Some(copies) = input_copies(&depth.texture, &vectors.texture) else {
        missed_upscale(Some(title_list));
        return;
    };
    use crate::barriers::{ACCESS_COPY_SOURCE, ACCESS_SHADER_RESOURCE, around, holds, record_textures};
    let (mut read, mut restore) = (Vec::new(), Vec::new());
    let distinct_vectors = (depth.texture != vectors.texture).then_some(&vectors);
    for source in std::iter::once(&depth).chain(distinct_vectors) {
        // HostList::uses manages legacy states for layer-owned resources.
        if source.rest().is_some() {
            continue;
        }
        let result = guide_transitions(source.shape(), |i| list.layout_of_now(source, i), |sub, layout| {
            let [mut to, mut back] = around(&source.texture, sub, layout, ACCESS_COPY_SOURCE);
            if holds(layout, ACCESS_SHADER_RESOURCE) {
                to.access[0] = ACCESS_SHADER_RESOURCE;
                back.access[1] = ACCESS_SHADER_RESOURCE;
            }
            read.push(to);
            restore.push(back);
        });
        if result.is_none() {
            missed_upscale(Some(title_list));
            return;
        }
    }
    list.uses(d.depth, &depth, ACCESS_COPY_SOURCE);
    list.uses(d.vectors, &vectors, ACCESS_COPY_SOURCE);
    list.flush_pending_barriers();
    record_textures(&list.list, &read);
    // SAFETY: both guides are copy-readable here. Every list returns our
    // destinations to their resting state and restores the guides below.
    unsafe {
        list.list.ResourceBarrier(&[
            transition(&copies.depth, INPUT_REST, D3D12_RESOURCE_STATE_COPY_DEST),
            transition(&copies.vectors, INPUT_REST, D3D12_RESOURCE_STATE_COPY_DEST),
        ]);
        list.list.CopyResource(&copies.depth, &depth.texture);
        list.list.CopyResource(&copies.vectors, &vectors.texture);
        list.list.ResourceBarrier(&[
            transition(&copies.depth, D3D12_RESOURCE_STATE_COPY_DEST, INPUT_REST),
            transition(&copies.vectors, D3D12_RESOURCE_STATE_COPY_DEST, INPUT_REST),
        ]);
    }
    record_textures(&list.list, &restore);
    list.hold(Box::new(copies.clone()));
    COPIED.fetch_add(1, Relaxed);
    // COPIED resets at each diagnostics report and cannot identify a frame.
    static SERIAL: AtomicU64 = AtomicU64::new(0);
    let nr_epoch = crate::dlss::nr::epoch();
    let serial = if nr_epoch == 0 { 0 } else { SERIAL.fetch_add(1, Relaxed) + 1 };
    let inputs = Inputs {
        copies,
        render: d.render,
        vectors_size: if d.vectors_at_output { d.upscale } else { d.render },
        vectors_scale: d.vectors_scale,
        jitter: d.jitter,
        frame_ms: d.frame_ms,
        reset: d.reset,
        planes: d.planes,
        fov: d.fov,
        depth_inverted: d.depth_inverted,
        vectors_jittered: d.vectors_jittered,
        vectors_at_output: d.vectors_at_output,
        camera: CAMERA_SOURCE.get().and_then(|read| read()),
        consumed: crate::framewarp::snapshot_consumed(),
        serial,
        nr_epoch,
    };
    let warp = crate::framewarp::active().then(|| {
        let view = inputs.camera.as_ref().filter(|_| !inputs.reset).and_then(|c| View::of(c, &inputs));
        (view, inputs.consumed)
    });
    let cut = pending_input(title_list, Some(inputs), epoch);
    if let Some((view, consumed)) = warp {
        crate::framewarp::publish_view(view.filter(|_| !cut), consumed);
    }
}

/// Replace inputs from an earlier dispatch on this list. Clear the
/// submitted slot only if the list itself actually reaches submission.
pub(crate) fn missed_upscale(title_list: Option<This>) {
    let epoch = CAPTURE_EPOCH.load(std::sync::atomic::Ordering::Acquire);
    if let Some(title_list) = title_list && wants_inputs() {
        pending_input(title_list, None, epoch);
    }
    crate::framewarp::clear_view();
}

fn pending_input(title_list: This, mut inputs: Option<Inputs>, epoch: u64) -> bool {
    // (The list the submission will name: with calls written down, not the
    // title's, `crate::list::thin`.)
    let key = crate::list::submitted_as(title_list) as usize;
    if key == 0 {
        return true;
    }
    let mut pending = held(&PENDING);
    // A recording may finish after off -> on. Its list owns its copies
    // through the fence, but a new session must not consume its history.
    if epoch != CAPTURE_EPOCH.load(Relaxed) {
        return true;
    }
    let prior = pending.iter_mut().find(|(k, _)| *k == key).map(|(_, item)| item);
    carry_reset(prior, &mut inputs, |i| &mut i.reset);
    let cut = inputs.as_ref().is_none_or(|i| i.reset);
    record_pending(&mut pending, key, inputs);
    PENDING_ANY.store(true, Relaxed);
    cut
}

fn discard_pending<T>(pending: &mut Vec<(usize, Option<T>)>, key: usize) {
    pending.retain(|(k, _)| *k != key);
}

/// A discarded recording never reaches submitted(). Its pointer can be
/// reused for a list with no upscale at all, including a recycled back list.
pub(crate) fn discard_recording(list: This) {
    if PENDING_ANY.load(Relaxed) {
        let mut pending = held(&PENDING);
        let before = pending.len();
        discard_pending(&mut pending, list as usize);
        if pending.len() < before {
            UNSUBMITTED.fetch_add(1, Relaxed);
        }
        PENDING_ANY.store(!pending.is_empty(), Relaxed);
    }
}

fn record_pending<T>(pending: &mut Vec<(usize, Option<T>)>, key: usize, inputs: Option<T>) {
    // One entry per live recording, removed at submit, list reset or drop.
    // The copy pool limits the GPU resources. Misses still need their list
    // identity, since other recordings can be submitted first or abandoned.
    discard_pending(pending, key);
    pending.push((key, inputs));
}

/// The title submits `lists`, in this order, on the thread that presents:
/// on the card's queue now, or held by their queue and run by the next
/// present at the latest (`crate::queue::release_held`).
pub(crate) fn submitted(lists: &[This]) {
    if !PENDING_ANY.load(Relaxed) {
        return;
    }
    let mut pending = held(&PENDING);
    submit_pending(&mut pending, lists, |mut inputs| {
        let mut submitted = held(&SUBMITTED);
        // A dispatch no present took: its reset still counts.
        carry_reset(submitted.as_mut(), &mut inputs, |i| &mut i.reset);
        *submitted = Some(inputs);
    });
    PENDING_ANY.store(!pending.is_empty(), Relaxed);
}

fn submit_pending<T>(pending: &mut Vec<(usize, Option<T>)>, lists: &[This], mut submit: impl FnMut(Option<T>)) {
    for &list in lists {
        if let Some(i) = pending.iter().position(|(k, _)| *k == list as usize) {
            submit(pending.remove(i).1);
        }
    }
}

/// What XeSS frame generation ([`crate::xefg`]) takes of the frame the title presents next.
pub(crate) struct XefgInputs {
    pub(crate) depth: ID3D12Resource,
    pub(crate) vectors: ID3D12Resource,
    pub(crate) vectors_size: [u32; 2],
    pub(crate) vectors_scale: [f32; 2],
    pub(crate) jitter: [f32; 2],
    pub(crate) reset: bool,
    pub(crate) depth_inverted: bool,
    pub(crate) vectors_jittered: bool,
    pub(crate) vectors_at_output: bool,
    pub(crate) camera: Option<([[f32; 4]; 4], [[f32; 4]; 4])>,
}

/// What neural rendering ([`crate::dlss::nr`]) reads of the frame the title
/// presents next.
pub(crate) struct NrInputs {
    pub(crate) depth: ID3D12Resource,
    pub(crate) vectors: ID3D12Resource,
    /// The part of the depth texture the frame uses.
    pub(crate) render: [u32; 2],
    /// The part of the motion vector texture the frame uses.
    pub(crate) vectors_size: [u32; 2],
    pub(crate) vectors_scale: [f32; 2],
    pub(crate) reset: bool,
    pub(crate) depth_inverted: bool,
    /// Which dispatch they are of ([`Inputs::serial`]).
    pub(crate) serial: u64,
    /// The share of the copies: kept until the list that names them has
    /// run, or the pool writes them again.
    pub(crate) hold: Box<dyn std::any::Any + Send>,
}

/// The inputs of the last frame submitted, for neural rendering, which
/// runs at the present before any generator or Frame Warp: left where they
/// are, for the generator or warp that takes them at the same present, and
/// taken where none will (so a reset no present took is not counted
/// twice). Our copies rest in [`INPUT_REST`] between lists.
pub(crate) fn peek_for_nr(epoch: u64) -> Option<NrInputs> {
    let taken_later = crate::xefg::presents()
        || wanted().1 != 0
        || generated_each() != 0
        || crate::framewarp::active();
    read_nr(&mut held(&SUBMITTED), taken_later, |i| {
        if i.nr_epoch != epoch {
            return None;
        }
        Some(NrInputs {
            depth: i.copies.depth.clone(),
            vectors: i.copies.vectors.clone(),
            render: i.render,
            vectors_size: i.vectors_size,
            vectors_scale: i.vectors_scale,
            reset: i.reset,
            depth_inverted: i.depth_inverted,
            serial: i.serial,
            hold: Box::new(i.copies.clone()),
        })
    })
}

// Preserve both the input and an explicit miss for a later consumer.
// In particular take_submitted must still notify Frame Warp on a miss.
fn read_nr<T, R>(submitted: &mut Option<Option<T>>, shared: bool, read: impl FnOnce(&T) -> Option<R>) -> Option<R> {
    let result = submitted.as_ref().and_then(Option::as_ref).and_then(read);
    if !shared {
        *submitted = None;
    }
    result
}

pub(crate) fn release_nr_inputs() {
    if !wants_inputs() && wanted().1 == 0 {
        forget_inputs();
        clean_idle_inputs();
    }
}

/// The inputs of the last frame submitted, taken. Our copies rest in [`INPUT_REST`] between lists.
pub(crate) fn take_for_xefg() -> Option<XefgInputs> {
    let i = take_submitted()?;
    let camera = i
        .camera
        .as_ref()
        .and_then(|c| View::of(c, &i))
        .map(|v| (single(&v.from_world), single(&v.to_clip)));
    Some(XefgInputs {
        depth: i.copies.depth.clone(),
        vectors: i.copies.vectors.clone(),
        vectors_size: i.vectors_size,
        vectors_scale: i.vectors_scale,
        jitter: i.jitter,
        reset: i.reset,
        depth_inverted: i.depth_inverted,
        vectors_jittered: i.vectors_jittered,
        vectors_at_output: i.vectors_at_output,
        camera,
    })
}

/// Takes the submitted upscaler depth + camera inputs for Reflex 2 Frame Warp
/// when frame generation is not consuming them.
pub(crate) fn take_for_framewarp() -> Option<crate::framewarp::WarpFrameInputs> {
    let i = take_submitted()?;
    let view = i.camera.as_ref().and_then(|c| View::of(c, &i))?;
    Some(crate::framewarp::WarpFrameInputs {
        depth: i.copies.depth.clone(),
        depth_size: i.render,
        depth_inverted: i.depth_inverted,
        reset: i.reset,
        view,
        consumed: i.consumed,
    })
}

/// Warped HUDless texture produced inside `streamline_frame` when Frame Warp is
/// active alongside DLSS FG / MFG-Unlocker, consumed immediately by `host::present`
/// so Streamline's `HUDLessColor` tag and the swapchain backbuffer stay identical.
static SL_WARPED: Mutex<Option<ID3D12Resource>> = Mutex::new(None);

pub(crate) fn take_streamline_warped() -> Option<ID3D12Resource> {
    held(&SL_WARPED).take()
}

/// The state our input copies rest in between lists.
pub(crate) const XEFG_INPUT_STATE: D3D12_RESOURCE_STATES = INPUT_REST;

type M4 = [[f64; 4]; 4];

fn mul(a: &M4, b: &M4) -> M4 {
    let mut out = [[0.0; 4]; 4];
    for (i, row) in out.iter_mut().enumerate() {
        for (j, v) in row.iter_mut().enumerate() {
            *v = (0..4).map(|k| a[i][k] * b[k][j]).sum();
        }
    }
    out
}

fn single(m: &M4) -> [[f32; 4]; 4] {
    m.map(|row| row.map(|v| v as f32))
}

/// A camera as the feature wants it. Vectors are rows and a matrix stands
/// to their right, as in the title: translation in the fourth row.
#[derive(Clone, Copy)]
pub(crate) struct View {
    /// Camera space to the world, and back.
    pub(crate) to_world: M4,
    pub(crate) from_world: M4,
    /// Camera space to clip space without jitter, and back.
    pub(crate) to_clip: M4,
    pub(crate) from_clip: M4,
    pub(crate) near: f32,
    pub(crate) far: f32,
    /// Radians.
    pub(crate) fov: f32,
    pub(crate) aspect: f32,
}

impl View {
    /// From the title's camera, if it is one: finite, its axes of length
    /// one and at right angles, and its projection the one the dispatch
    /// names.
    fn of(camera: &Camera, inputs: &Inputs) -> Option<View> {
        let m = camera.matrix;
        let axis = |i: usize| [f64::from(m[i][0]), f64::from(m[i][1]), f64::from(m[i][2])];
        let (right, up, back, at) = (axis(0), axis(1), axis(2), axis(3));
        let dot = |a: [f64; 3], b: [f64; 3]| a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
        let all = [right, up, back, at];
        if !all.iter().flatten().all(|v| v.is_finite()) {
            return None;
        }
        let unit = |a: [f64; 3]| (dot(a, a) - 1.0).abs() < 0.02;
        let square = |a: [f64; 3], b: [f64; 3]| dot(a, b).abs() < 0.02;
        if !(unit(right) && unit(up) && unit(back) && square(right, up) && square(up, back) && square(back, right)) {
            return None;
        }
        // Whichever way round the record has them (the title swaps the
        // dispatch's two when its depth is inverted).
        let (near, far) = (f64::from(camera.near.min(camera.far)), f64::from(camera.near.max(camera.far)));
        let fov = f64::from(camera.fov_degrees).to_radians();
        let aspect = f64::from(camera.aspect);
        if !(near > 0.0 && far > near && far.is_finite() && fov > 0.01 && fov < 3.1 && aspect > 0.1 && aspect < 10.0) {
            return None;
        }
        // The dispatch's planes and field of view come from this record.
        let (least, most) = (f64::from(inputs.planes[0].min(inputs.planes[1])), f64::from(inputs.planes[0].max(inputs.planes[1])));
        let close = |a: f64, b: f64| (a - b).abs() <= 1e-3 * a.abs().max(b.abs());
        if !(close(near, least) && close(far, most) && close(fov, f64::from(inputs.fov))) {
            return None;
        }
        let to_world = [
            [right[0], right[1], right[2], 0.0],
            [up[0], up[1], up[2], 0.0],
            [back[0], back[1], back[2], 0.0],
            [at[0], at[1], at[2], 1.0],
        ];
        // The inverse of a rotation and a translation.
        let from_world = [
            [right[0], up[0], back[0], 0.0],
            [right[1], up[1], back[1], 0.0],
            [right[2], up[2], back[2], 0.0],
            [-dot(at, right), -dot(at, up), -dot(at, back), 1.0],
        ];
        // The camera looks down its negative third axis; depth runs from 0
        // at the near plane to 1 at the far one, or the other way round.
        let (sx, sy) = (1.0 / ((fov / 2.0).tan() * aspect), 1.0 / (fov / 2.0).tan());
        let (a, b) = if inputs.depth_inverted {
            (near / (far - near), near * far / (far - near))
        } else {
            (far / (near - far), near * far / (near - far))
        };
        let to_clip = [[sx, 0.0, 0.0, 0.0], [0.0, sy, 0.0, 0.0], [0.0, 0.0, a, -1.0], [0.0, 0.0, b, 0.0]];
        let from_clip = [[1.0 / sx, 0.0, 0.0, 0.0], [0.0, 1.0 / sy, 0.0, 0.0], [0.0, 0.0, 0.0, 1.0 / b], [0.0, 0.0, -1.0, a / b]];
        Some(View { to_world, from_world, to_clip, from_clip, near: near as f32, far: far as f32, fov: fov as f32, aspect: aspect as f32 })
    }

    /// This camera's clip space to `other`'s.
    pub(crate) fn clip_to_clip_of(&self, other: &View) -> M4 {
        mul(&mul(&mul(&self.from_clip, &self.to_world), &other.from_world), &other.to_clip)
    }

    // On a reset both transforms must use the current camera, even if a
    // previous present left a view behind (vaststudios #672, e52c97c1).
    fn set_history(&self, constants: &mut crate::streamline::Constants, earlier: Option<&View>, reset: bool) -> bool {
        let previous = earlier.filter(|_| !reset);
        let before = previous.unwrap_or(self);
        constants.clip_to_prev_clip = single(&self.clip_to_clip_of(before));
        constants.prev_clip_to_clip = single(&before.clip_to_clip_of(self));
        constants.reset = u8::from(previous.is_none());
        previous.is_none()
    }

    /// The camera in the world: its right, up and forward axes and its
    /// position.
    fn axes(&self) -> [[f32; 3]; 4] {
        let row = |i: usize, sign: f64| [0, 1, 2].map(|j| (self.to_world[i][j] * sign) as f32);
        [row(0, 1.0), row(1, 1.0), row(2, -1.0), row(3, 1.0)]
    }
}

/// Shared camera thresholds with FSR motion detection. GooseFG also detects
/// a roll via the up axis, and avoids interpolating across a stalled present.
fn goose_cut(previous: Option<&View>, current: &View, elapsed: Duration) -> bool {
    let Some(previous) = previous else { return true };
    let [_, old_up, old_forward, old_pos] = previous.axes();
    let [_, up, forward, pos] = current.axes();
    let moved = |a: [f32; 3], b: [f32; 3], limit: f32| {
        (0..3).map(|i| (a[i] - b[i]).powi(2)).sum::<f32>() > limit * limit
    };
    elapsed >= Duration::from_millis(150)
        || moved(pos, old_pos, 30.0)
        || moved(forward, old_forward, 0.60)
        || moved(up, old_up, 0.60)
        || (previous.fov - current.fov).abs() > 0.12
        || (previous.aspect - current.aspect).abs() > 0.05
}

// A stable GooseFG pair queues three lists: generate, midpoint, original.
// Two pairs can be in flight normally. Do not add a third when the
// presenter has already stalled, or a fourth even on a fast CPU.
fn goose_defer(pending: u64, blocked: Duration) -> bool {
    pending >= 9 || (pending >= 6 && blocked >= Duration::from_millis(50))
        || blocked >= Duration::from_millis(150)
}

fn pacing_interval(previous: Duration, step: Duration, goose: bool) -> Duration {
    // A suspension already invalidates the pair. Don't let it stretch
    // the first valid midpoint after recovery.
    if goose && step >= Duration::from_millis(150) {
        previous
    } else {
        (previous + step.clamp(Duration::from_millis(4), Duration::from_millis(100))) / 2
    }
}

enum Submission {
    Title,
    PrivateDisplay,
}

/// A list of ours and its allocator, and our fence's value behind its
/// last run.
struct OwnList {
    allocator: ID3D12CommandAllocator,
    list: ID3D12GraphicsCommandList,
    sent: u64,
}

/// The pictures of ours a frame goes through: the title's own, kept until
/// it is shown, and the generated ones; and our copies of the planes the
/// title lays over its picture, each with the format it is read in.
struct Pictures {
    kept: ID3D12Resource,
    generated: Vec<ID3D12Resource>,
    over: Vec<(ID3D12Resource, DXGI_FORMAT)>,
    made_for: (u32, u32, i32),
    /// Width, height and format of each of the title's planes over it.
    over_for: Vec<(u64, u32, i32)>,
}

/// What the layer-paced context is made for: one is made again when any of it
/// changes.
#[derive(Clone, Copy, PartialEq, Debug)]
struct Made {
    generator: Generator,
    /// The pictures' width, height and format.
    picture: (u32, u32, i32),
    render: [u32; 2],
    /// FSR's creation flags ([`crate::fsrfg::flags`]).
    flags: u32,
    // Both local shaders copy their guides into private history. Their backing texture
    // shapes can change even if the output and active viewport are identical.
    // Key by the normalized descriptors already used for InputCopies so the
    // old Feature (including its history) retires on the presentation fence.
    mvfg_guides: Option<[D3D12_RESOURCE_DESC; 2]>,
}

impl Made {
    fn for_dispatch(
        generator: Generator,
        picture: (u32, u32, i32),
        render: [u32; 2],
        vectors_size: [u32; 2],
        flags: u32,
        guides: &[D3D12_RESOURCE_DESC; 2],
    ) -> Self {
        let local = generator.local_shader();
        Self {
            generator,
            picture,
            // GooseFG passes each frame's active area separately. Size the
            // owner map to the validated backing texture so dynamic resolution
            // does not retire the history and skip every midpoint.
            render: match generator {
                Generator::Goosefg => [guides[1].Width as u32, guides[1].Height],
                Generator::Mvfg => vectors_size,
                _ => render,
            },
            flags,
            mvfg_guides: local.then(|| *guides),
        }
    }
}

enum Backend {
    Fsr(crate::fsrfg::Context),
    Local(crate::mvfg::Context),
}

struct Feature {
    context: Backend,
    made_for: Made,
}

/// One of our pictures to show.
#[derive(Clone, Copy, PartialEq)]
enum Shown {
    Generated(usize),
    Kept,
}

/// A caller may fall back to the title's own Present only if no call was
/// issued. A nonzero status (including occlusion) starts no new sequence.
#[derive(Clone, Copy)]
enum Show {
    NotSubmitted,
    Called { entered: Instant, hr: i32 },
}

impl Show {
    fn called(self) -> bool {
        matches!(self, Self::Called { .. })
    }

    /// Anchor the sequence to the first call, like VODKA's pair deadline.
    /// Time spent preparing the picture must not shorten the first gap.
    /// Time spent inside Present already counts toward that gap.
    fn queue_following(self, waiting: &mut VecDeque<(Instant, Shown)>, interval: Duration, each: u32) -> bool {
        let Self::Called { entered, hr: 0 } = self else { return false };
        let step = interval / (each + 1);
        for k in 1..each {
            waiting.push_back((entered + step * k, Shown::Generated(k as usize)));
        }
        waiting.push_back((entered + step * each, Shown::Kept));
        true
    }
}

/// Validated world-space camera. The forward vector is continuous through yaw wrap
/// and looking straight up, unlike a difference of Euler angles.
#[derive(Clone, Copy)]
struct FsrCamera {
    position: [f32; 3],
    forward: [f32; 3],
    fov: f32,
}

#[derive(Debug, PartialEq, Eq)]
enum MotionStep {
    Interpolate,
    /// Feed FSR a reset frame to prime its history, but display only the real picture.
    Prime,
    /// Keep the feature alive without submitting a generation.
    Pause,
}

/// RX 9070 XT startup reports (vodka #2977, #2775) place a device hang
/// directly after first-world-frame context creation. Defer that allocation
/// for one matching pair of usable frames. This does not establish the cause
/// of a hang, and the budget must not block dynamic resolutions indefinitely.
#[derive(Default)]
struct FsrStartup {
    previous: Option<Made>,
    deferred: u8,
}

impl FsrStartup {
    fn ready(&mut self, wanted: Made, cut: bool, step: Duration) -> bool {
        if self.deferred >= 3
            || (!cut && step <= Duration::from_millis(500) && self.previous == Some(wanted))
        {
            return true;
        }
        self.previous = Some(wanted);
        self.deferred += 1;
        false
    }
}

/// Translation follows vodka-rdna v1.4.1-pre.3's policy for vehicle shadow trails.
/// In-place turns have a separate, shorter hold to avoid losing a second of
/// interpolation after a brief mouse flick.
struct FsrMotion {
    threshold: f32,
    previous: Option<(FsrCamera, Instant)>,
    turn_start: Option<([f32; 3], Instant)>,
    last_turn: Option<Instant>,
    speed: f32,
    driving: bool,
    slow_frames: u8,
}

impl FsrMotion {
    fn new(generator: Generator, amd: bool, setting: &str) -> Option<Self> {
        if !amd || generator != Generator::Fsr {
            return None;
        }
        let threshold = match setting.trim().to_ascii_lowercase().as_str() {
            "" | "default" | "on" => 10.0,
            "off" | "false" | "no" => return None,
            value => value.parse::<f32>().ok()?,
        };
        if !threshold.is_finite() || threshold <= 0.0 {
            return None;
        }
        Some(Self {
            threshold,
            previous: None,
            turn_start: None,
            last_turn: None,
            speed: 0.0,
            driving: false,
            slow_frames: 0,
        })
    }

    fn clear(&mut self) {
        self.previous = None;
        self.turn_start = None;
        self.last_turn = None;
        self.speed = 0.0;
        self.driving = false;
        self.slow_frames = 0;
    }

    fn paused(&self) -> bool {
        self.driving || self.last_turn.is_some()
    }

    fn observe(&mut self, camera: FsrCamera, now: Instant, cut: bool) -> MotionStep {
        let Some((last, then)) = self.previous.replace((camera, now)) else {
            return MotionStep::Prime;
        };
        let paused = self.paused();
        let elapsed = now.saturating_duration_since(then);
        let distance = |a: [f32; 3], b: [f32; 3]| {
            (0..3).map(|i| (a[i] - b[i]).powi(2)).sum::<f32>().sqrt()
        };
        let moved = distance(camera.position, last.position);
        let turn = distance(camera.forward, last.forward);
        // A unit-vector chord of 0.60 is about 35 degrees. As in framewarp's
        // predictor, a very large single turn or lens change breaks history.
        if cut || elapsed > Duration::from_millis(500) || moved > 30.0
            || turn > 0.60 || (camera.fov - last.fov).abs() > 0.12
        {
            self.clear();
            self.previous = Some((camera, now));
            return MotionStep::Prime;
        }
        if !elapsed.is_zero() {
            let dt = elapsed.as_secs_f32().max(0.001);
            let sample = moved / dt;
            self.speed += (sample - self.speed) * 0.25;
            if self.speed > self.threshold {
                self.driving = true;
            }
            if self.driving && self.speed < self.threshold * 0.7 {
                self.slow_frames += 1;
                if self.slow_frames == 30 {
                    self.driving = false;
                    self.slow_frames = 0;
                }
            } else {
                self.slow_frames = 0;
            }

            // Unit-vector travel per second approximates radians/s for short
            // steps. Require two fast samples with net rotation so a timing
            // spike or a one-frame camera wobble cannot start a pause.
            const FAST: f32 = 4.0;
            let fast = turn > FAST * dt;
            let sustained = fast && self.turn_start.is_some_and(|(axis, start)| {
                distance(camera.forward, axis) > FAST * now.saturating_duration_since(start).as_secs_f32()
            });
            self.turn_start = fast.then_some((last.forward, then));
            if sustained || (self.last_turn.is_some() && turn > 2.5 * dt) {
                self.last_turn = Some(now);
            } else if self.last_turn.is_some_and(|t| now.saturating_duration_since(t) >= Duration::from_millis(120)) {
                self.last_turn = None;
            }
        }
        if self.paused() {
            MotionStep::Pause
        } else if paused {
            MotionStep::Prime
        } else {
            MotionStep::Interpolate
        }
    }
}

#[cfg(test)]
mod motion_tests {
    use super::{Duration, FsrCamera, FsrMotion, Generator, Instant, MotionStep};

    fn camera(yaw: f32) -> FsrCamera {
        FsrCamera { position: [0.0; 3], forward: [yaw.sin(), yaw.cos(), 0.0], fov: 1.0 }
    }

    fn drive(motion: &mut FsrMotion, position: [f32; 3], now: Instant) -> bool {
        motion.observe(FsrCamera { position, ..camera(0.0) }, now, false) == MotionStep::Pause
    }

    #[test]
    fn fsr_motion_only_applies_to_amd_fsr_and_can_be_disabled() {
        for generator in [Generator::Dlss, Generator::Mvfg, Generator::Goosefg] {
            assert!(FsrMotion::new(generator, true, "10").is_none());
        }
        assert!(FsrMotion::new(Generator::Fsr, false, "10").is_none());
        for setting in ["0", " OFF ", "false", "-1", "NaN", "inf", "invalid"] {
            assert!(FsrMotion::new(Generator::Fsr, true, setting).is_none());
        }
        assert_eq!(FsrMotion::new(Generator::Fsr, true, "").unwrap().threshold, 10.0);
        assert_eq!(FsrMotion::new(Generator::Fsr, true, "15").unwrap().threshold, 15.0);
    }

    #[test]
    fn fsr_motion_uses_speed_independent_of_frame_rate() {
        for fps in [24, 30, 60, 120, 144] {
            let mut motion = FsrMotion::new(Generator::Fsr, true, "").unwrap();
            let step = Duration::from_secs_f32(1.0 / fps as f32);
            let start = Instant::now();
            for i in 0..=fps {
                let y = 6.0 * (step * i).as_secs_f32();
                assert!(!drive(&mut motion, [0.0, y, 0.0], start + step * i));
            }
            for i in 1..=fps {
                let y = 6.0 + 20.0 * (step * i).as_secs_f32();
                drive(&mut motion, [0.0, y, 0.0], start + step * (fps + i));
            }
            assert!(motion.paused());
        }
    }

    #[test]
    fn fsr_motion_needs_thirty_consecutive_slow_frames() {
        let mut motion = FsrMotion::new(Generator::Fsr, true, "").unwrap();
        let (mut x, mut t) = (0.0, Instant::now());
        let mut advance = |meters: f32| {
            t += Duration::from_millis(100);
            x += meters;
            drive(&mut motion, [x, 0.0, 0.0], t)
        };
        assert!(!advance(0.0));
        assert!(advance(5.0)); // smoothed 12.5 m/s
        for _ in 0..30 {
            assert!(advance(0.9)); // just below the pause threshold
        }
        assert!(advance(0.0)); // smoothed < 7 m/s
        assert!(advance(3.0)); // interrupt the slow streak
        assert!(advance(0.0)); // 9.42 m/s
        assert!(advance(0.0)); // 7.07 m/s
        for _ in 0..29 {
            assert!(advance(0.0));
        }
        assert!(!advance(0.0));
    }

    #[test]
    fn fsr_motion_forgets_a_pause_after_a_cut_jump_or_stall() {
        for (cut, x, elapsed_ms) in [(true, 8.0, 16), (false, 500.0, 16), (false, 20.0, 501)] {
            let mut motion = FsrMotion::new(Generator::Fsr, true, "").unwrap();
            let t = Instant::now();
            assert!(!drive(&mut motion, [0.0; 3], t));
            let t = t + Duration::from_millis(16);
            assert!(drive(&mut motion, [2.0, 0.0, 0.0], t));
            let sample = FsrCamera { position: [x, 0.0, 0.0], ..camera(0.0) };
            let next = t + Duration::from_millis(elapsed_ms);
            assert_eq!(motion.observe(sample, next, cut), MotionStep::Prime);
            assert_eq!(motion.speed, 0.0);
            assert_eq!(motion.observe(sample, next + Duration::from_millis(16), false), MotionStep::Interpolate);
        }
    }

    #[test]
    fn fsr_motion_in_place_turn_needs_two_samples_and_a_quiet_interval() {
        use MotionStep::*;
        for fps in [24, 30, 60, 120, 144] {
            let mut motion = FsrMotion::new(Generator::Fsr, true, "").unwrap();
            let step = Duration::from_secs_f32(1.0 / fps as f32);
            let t = Instant::now();
            let angle = 6.0 * step.as_secs_f32();
            assert_eq!(motion.observe(camera(0.0), t, false), Prime);
            assert_eq!(motion.observe(camera(angle), t + step, false), Interpolate);
            let t = t + 2 * step;
            let yaw = angle * 2.0;
            assert_eq!(motion.observe(camera(yaw), t, false), Pause);
            assert_eq!(motion.speed, 0.0);
            // Below the entry threshold yet still moving too quickly to resume.
            let held = camera(yaw + 0.3);
            assert_eq!(motion.observe(held, t + Duration::from_millis(100), false), Pause);
            assert_eq!(motion.observe(held, t + Duration::from_millis(219), false), Pause);
            assert_eq!(motion.observe(held, t + Duration::from_millis(220), false), Prime);
            assert_eq!(motion.observe(held, t + Duration::from_millis(220) + step, false), Interpolate);
        }
    }

    #[test]
    fn fsr_motion_slow_pan_across_yaw_wrap_and_one_frame_wobble_keep_interpolating() {
        use MotionStep::*;
        let mut motion = FsrMotion::new(Generator::Fsr, true, "").unwrap();
        let mut t = Instant::now();
        assert_eq!(motion.observe(camera(3.13), t, false), Prime);
        for yaw in [-3.13, -3.11, -2.96, -3.11, -3.11, -3.1] {
            t += Duration::from_millis(16);
            assert_eq!(motion.observe(camera(yaw), t, false), Interpolate);
        }
    }

    #[test]
    fn fsr_motion_interruption_lens_change_and_camera_snap_prime_once() {
        use MotionStep::*;
        let mut motion = FsrMotion::new(Generator::Fsr, true, "").unwrap();
        let mut t = Instant::now();
        for sample in [camera(0.0), camera(1.2), FsrCamera { fov: 0.6, ..camera(1.2) }] {
            t += Duration::from_millis(16);
            assert_eq!(motion.observe(sample, t, false), Prime);
            t += Duration::from_millis(16);
            assert_eq!(motion.observe(sample, t, false), Interpolate);
        }
        motion.clear();
        let sample = FsrCamera { position: [10.0; 3], ..camera(1.2) };
        assert_eq!(motion.observe(sample, t + Duration::from_millis(16), false), Prime);
        assert_eq!(motion.observe(sample, t + Duration::from_millis(32), false), Interpolate);
    }
}

/// Everything the presenting side has, under one lock: the thread that
/// presents the title's frames and [`pacer`] take turns.
struct Presenting {
    swap_chain: IDXGISwapChain3,
    /// The size and format of the swap chain's buffers.
    window: ([u32; 2], DXGI_FORMAT),
    fence: ID3D12Fence,
    /// The value last signalled behind a list of ours.
    sent: u64,
    lists: Vec<OwnList>,
    pictures: Option<Arc<Pictures>>,
    // Window-sized HUD-less DLSS image. Its owner and fence must match.
    stretched: Option<(ID3D12Resource, [u32; 2], DXGI_FORMAT)>,
    feature: Option<Arc<Feature>>,
    /// What a feature that could not be made was asked for: not asked again.
    refused: Option<Made>,
    warp_field: Option<crate::framewarp::field::Field>,
    field_refused: bool,
    /// Things lists of ours name, each until our fence passes its value.
    retiring: Vec<(u64, Box<dyn std::any::Any + Send>)>,
    /// The pictures still to show of the title's last frame, with their times.
    waiting: VecDeque<(Instant, Shown)>,
    /// The title's last present, and the time between its presents.
    last: Option<Instant>,
    interval: Duration,
    /// The last frame's camera, if the frame before this one was generated to.
    earlier: Option<View>,
    motion: Option<FsrMotion>,
    // A transition between a baked interface and a separate scene must
    // seed history again. Otherwise old interface pixels can still warp.
    separated: bool,
    fsr_startup: Option<FsrStartup>,
    /// The next evaluation starts anew: the frame before it was not given
    /// to the feature.
    anew: bool,
    /// The time between the title's last two presents.
    step: Duration,
    failures: u32,
}

// SAFETY: host objects that are free-threaded (a swap chain, a fence, lists
// used by whoever holds the lock) and plain values.
unsafe impl Send for Presenting {}

static PRESENTING: Mutex<Option<Presenting>> = Mutex::new(None);

/// Told when [`Presenting::waiting`] gains a picture.
static WAITING: Condvar = Condvar::new();

impl Presenting {
    fn new(host: &Host, swap_chain: &IDXGISwapChain3, window: ([u32; 2], DXGI_FORMAT)) -> Option<Presenting> {
        // SAFETY: plain object creation.
        let fence = unsafe { host.device.CreateFence::<ID3D12Fence>(0, D3D12_FENCE_FLAG_NONE) }.ok()?;
        Some(Presenting {
            swap_chain: swap_chain.clone(),
            window,
            fence,
            sent: 0,
            lists: Vec::new(),
            pictures: None,
            stretched: None,
            feature: None,
            refused: None,
            warp_field: None,
            field_refused: false,
            retiring: Vec::new(),
            waiting: VecDeque::new(),
            last: None,
            interval: Duration::from_micros(33_333),
            earlier: None,
            motion: None,
            separated: false,
            fsr_startup: None,
            anew: true,
            step: Duration::from_micros(33_333),
            failures: 0,
        })
    }

    fn reap(&mut self) -> u64 {
        // SAFETY: our fence.
        let finished = unsafe { self.fence.GetCompletedValue() };
        if finished == u64::MAX {
            crate::host::fail(format_args!("frame generation fence: device removed, sent {}", self.sent));
        }
        crate::framewarp::finish_private(&self.fence, finished);
        self.retiring.retain(|(value, _)| *value > finished);
        finished
    }

    /// Records with `record` into a list of ours whose last run has
    /// finished (a new one if none has), runs it on the graphics queue and
    /// signals our fence behind it. False if there was no list or it did
    /// not run.
    fn run(&mut self, host: &Host, submission: Submission, record: impl FnOnce(&ID3D12GraphicsCommandList)) -> bool {
        let finished = self.reap();
        let index = match self.lists.iter().position(|l| l.sent <= finished) {
            Some(i) => i,
            None => {
                // SAFETY: plain object creation.
                let made = unsafe {
                    (|| -> windows::core::Result<OwnList> {
                        let allocator: ID3D12CommandAllocator = host.device.CreateCommandAllocator(D3D12_COMMAND_LIST_TYPE_DIRECT)?;
                        let list: ID3D12GraphicsCommandList =
                            host.device.CreateCommandList(0, D3D12_COMMAND_LIST_TYPE_DIRECT, &allocator, None)?;
                        list.Close()?;
                        Ok(OwnList { allocator, list, sent: 0 })
                    })()
                };
                match made {
                    Ok(list) => {
                        self.lists.push(list);
                        self.lists.len() - 1
                    }
                    Err(e) => {
                        tracing::warn!(error = %e, "frame generation: no host list");
                        return false;
                    }
                }
            }
        };
        let own = &mut self.lists[index];
        // SAFETY: the list's last run has finished and `record` records into an open list.
        let recorded = unsafe {
            (|| -> windows::core::Result<()> {
                own.allocator.Reset()?;
                own.list.Reset(&own.allocator, None)?;
                record(&own.list);
                own.list.Close()
            })()
        };
        if let Err(error) = recorded {
            tracing::warn!(%error, "frame generation: a list of ours did not record");
            return false;
        }
        // The queue may have accepted the list before signaling failed.
        // Its resources cannot be reclaimed without a completion fence.
        let Some(next) = next_signal(self.sent) else {
            crate::host::fail(format_args!("frame generation fence exhausted"));
        };
        let submitted = match submission {
            Submission::Title => host.run_own(&own.list, &self.fence, next),
            // SAFETY: only try_show selects this path. It reads resident
            // copies, never the title resources that fed those copies.
            Submission::PrivateDisplay => unsafe { host.run_private_display(&own.list, &self.fence, next) },
        };
        if let Err(error) = submitted {
            crate::host::fail(format_args!("frame generation: a submitted list could not be tracked ({error})"));
        }
        self.sent = next;
        own.sent = self.sent;
        true
    }

    /// Keeps `thing` until the list of ours run last has finished.
    fn retire(&mut self, thing: Box<dyn std::any::Any + Send>) {
        self.retiring.push((self.sent, thing));
    }

    /// Shows one of our pictures: put into the swap chain's buffer on a
    /// list of ours, with the planes over it, then presented.
    fn show(&mut self, host: &Host, shown: Shown) -> Show {
        let result = self.try_show(host, shown);
        if !matches!(result, Show::Called { hr: 0, .. }) {
            DROPPED.fetch_add(u64::from(!result.called()) + self.waiting.len() as u64, Relaxed);
            self.waiting.clear();
            self.anew = true;
            self.earlier = None;
        }
        result
    }

    fn try_show(&mut self, host: &Host, shown: Shown) -> Show {
        let Some(pictures) = self.pictures.clone() else { return Show::NotSubmitted };
        let source = match shown {
            Shown::Kept => &pictures.kept,
            Shown::Generated(i) => &pictures.generated[i],
        };
        // SAFETY: our swap chain.
        let back = unsafe {
            let index = self.swap_chain.GetCurrentBackBufferIndex();
            self.swap_chain.GetBuffer::<ID3D12Resource>(index)
        };
        let Ok(back) = back else { return Show::NotSubmitted };
        let (size, format) = self.window;
        // Copied where it has the window's size, drawn stretched where not.
        let whole = [pictures.made_for.0, pictures.made_for.1] == size;
        // The layer's panel over the picture, if one shows: its buffer.
        let mut panel = None;
        // The pictures and over planes are committed by texture() without
        // CREATE_NOT_RESIDENT. The overlay only copies its own upload buffer.
        let submission = if running() == Some(Generator::Goosefg) { Submission::PrivateDisplay } else { Submission::Title };
        let ran = self.run(host, submission, |list| {
            let mut state = D3D12_RESOURCE_STATE_PRESENT;
            let to = |state: &mut D3D12_RESOURCE_STATES, next: D3D12_RESOURCE_STATES| {
                if *state != next {
                    // SAFETY: an open list of ours and the swap chain's
                    // current buffer, in the state the list left it in.
                    unsafe { list.ResourceBarrier(&[transition(&back, *state, next)]) };
                    *state = next;
                }
            };
            // SAFETY: an open list of ours, the swap chain's current buffer
            // and textures of ours in their states of rest.
            unsafe {
                if whole {
                    to(&mut state, D3D12_RESOURCE_STATE_COPY_DEST);
                    list.CopyResource(&back, source);
                }
                if !whole || !pictures.over.is_empty() {
                    to(&mut state, D3D12_RESOURCE_STATE_RENDER_TARGET);
                    if !whole {
                        crate::planes::record(host, list, &back, size, format, source, DXGI_FORMAT(pictures.made_for.2), false);
                    }
                    for (plane, viewed) in &pictures.over {
                        crate::planes::record(host, list, &back, size, format, plane, *viewed, true);
                    }
                }
                if crate::overlay::shown() {
                    to(&mut state, D3D12_RESOURCE_STATE_COPY_DEST);
                    panel = crate::overlay::record(host, list, &back, format, size[0], size[1]);
                }
                to(&mut state, D3D12_RESOURCE_STATE_PRESENT);
            }
        });
        if let Some(panel) = panel {
            // Until that list has run (or at once, if it did not).
            self.retire(Box::new(panel));
        }
        if !ran { return Show::NotSubmitted; }
        self.present()
    }

    fn present(&self) -> Show {
        let _zone = larp_tracy::zone!("frame generation: swap chain Present");
        let (sync_interval, flags) = crate::host::present_params();
        let entered = Instant::now();
        // SAFETY: our swap chain, whose current buffer a list on the queue writes.
        let hr = unsafe { self.swap_chain.Present(sync_interval, flags) };
        crate::host::presented(hr);
        crate::host::slow::FG_PRESENT.since(entered);
        PRESENTED.fetch_add(1, Relaxed);
        Show::Called { entered, hr: hr.0 }
    }

    /// The title's next frame is here: of what still waits, the generated
    /// pictures are let go and the title's own picture is shown now.
    fn catch_up(&mut self, host: &Host) {
        while let Some((_, shown)) = self.waiting.pop_front() {
            match shown {
                Shown::Generated(_) => {
                    DROPPED.fetch_add(1, Relaxed);
                }
                Shown::Kept => {
                    LATE.fetch_add(1, Relaxed);
                    self.show(host, Shown::Kept);
                }
            }
        }
    }

    /// Waits until every list of ours has run (bounded: a removed device
    /// never signals).
    fn wait(&self) {
        let until = Instant::now() + Duration::from_secs(2);
        loop {
            // SAFETY: our live fence. An invalid device never completes a submission.
            let done = unsafe { self.fence.GetCompletedValue() };
            if done == u64::MAX || (done < self.sent && Instant::now() >= until) {
                crate::host::fail(format_args!("frame generation resize: fence did not settle, sent {}, observed {done}", self.sent));
            }
            if done >= self.sent { break; }
            std::thread::sleep(Duration::from_micros(200));
        }
    }

    /// Our pictures for a frame of this size and format, with `count`
    /// generated ones, and our copies for the planes `over` it.
    fn pictures_for(&mut self, size: [u32; 2], format: DXGI_FORMAT, count: usize, over: &[Over]) -> Option<Arc<Pictures>> {
        let key = (size[0], size[1], format.0);
        let (over_descs, over_for): (Vec<_>, Vec<_>) = over.iter().map(|plane| describe(&plane.0.texture)).unzip();
        if let Some(p) =
            self.pictures.as_ref().filter(|p| p.made_for == key && p.generated.len() == count && p.over_for == over_for)
        {
            return Some(p.clone());
        }
        let desc = D3D12_RESOURCE_DESC {
            Dimension: D3D12_RESOURCE_DIMENSION_TEXTURE2D,
            Width: u64::from(size[0]),
            Height: size[1],
            DepthOrArraySize: 1,
            MipLevels: 1,
            Format: format,
            SampleDesc: DXGI_SAMPLE_DESC { Count: 1, Quality: 0 },
            Flags: D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS,
            ..Default::default()
        };
        let kept = texture(&desc, PICTURE_REST)?;
        let generated = (0..count).map(|_| texture(&desc, PICTURE_REST)).collect::<Option<Vec<_>>>()?;
        // As the title's, less what only its own use needs: a copy is
        // written by copies and read by the draw.
        let over = over_descs
            .into_iter()
            .zip(over)
            .map(|(mut desc, plane)| {
                desc.Alignment = 0;
                desc.Flags = D3D12_RESOURCE_FLAG_NONE;
                Some((texture(&desc, OVER_REST)?, plane.1))
            })
            .collect::<Option<Vec<_>>>()?;
        let made = Arc::new(Pictures { kept, generated, over, made_for: key, over_for });
        if let Some(old) = self.pictures.replace(made.clone()) {
            self.retire(Box::new(old));
        }
        Some(made)
    }
}

/// Makes the frame generation context for `made`.
fn make_feature(made: Made) -> Option<Feature> {
    let _zone = larp_tracy::zone!("frame generation: make the feature");
    let (picture, render) = (made.picture, made.render);
    // (What the context takes of the card is in no pool of the account:
    // the system's figures around its making say it.)
    let memory = |when| {
        if let Some(host) = crate::host::host() {
            host.log_video_memory(when);
        }
    };
    memory("right before the frame generation feature is made");
    if made.generator.local_shader() {
        let make = if made.generator == Generator::Goosefg {
            crate::mvfg::Context::make_goose
        } else {
            crate::mvfg::Context::make
        };
        let result = make([picture.0, picture.1], DXGI_FORMAT(picture.2), render);
        memory("right after the frame generation feature is made");
        return match result {
            Ok(context) => {
                FEATURES.fetch_add(1, Relaxed);
                tracing::info!(?picture, ?render, memory_mb = context.memory >> 20, "{} frame generation: context made", made.generator.name());
                Some(Feature { context: Backend::Local(context), made_for: made })
            }
            Err(why) => {
                give_up(made.generator, format_args!("context: {why}"));
                None
            }
        };
    }
    let context = crate::fsrfg::Context::make([picture.0, picture.1], DXGI_FORMAT(picture.2), render, made.flags);
    memory("right after the frame generation feature is made");
    let context = match context {
        Ok(context) => context,
        Err(why) => {
            tracing::error!(
                picture = format_args!("{}x{} format {}", picture.0, picture.1, picture.2),
                render = format_args!("{}x{}", render[0], render[1]),
                flags = format_args!("{:#x}", made.flags),
                "FSR frame generation: {why}; the title's frames are presented as they are"
            );
            return None;
        }
    };
    FEATURES.fetch_add(1, Relaxed);
    *held(&FSR_RUNS) = Some(context.provider.clone());
    tracing::info!(
        picture = format_args!("{}x{} format {}", picture.0, picture.1, picture.2),
        render = format_args!("{}x{}", render[0], render[1]),
        flags = format_args!("{:#x}", made.flags),
        version = %context.provider,
        card_memory_mb = context.memory / (1 << 20),
        "FSR frame generation: context made"
    );
    Some(Feature { context: Backend::Fsr(context), made_for: made })
}

/// A plane the title lays over its picture (a title texture's host copy)
/// and the format it is read in.
pub(crate) type Over<'a> = (&'a crate::resource::HostTexture, DXGI_FORMAT);

/// `generator` goes off at the title's next present ([`switch`]) and stays
/// off: what failed would fail again.
fn give_up(generator: Generator, why: std::fmt::Arguments) {
    if GAVE_UP[generator.index()].set(why.to_string()).is_ok() {
        let after = if ASKED_GENERATOR.load(Relaxed) == 0 {
            "the other generator takes over where it can"
        } else {
            "the title's frames are presented as they are"
        };
        tracing::error!("{} frame generation is off for the rest of the run: {why}; {after}", generator.name());
    }
}

fn guides_shared() -> bool {
    crate::xefg::presents() || crate::framewarp::wants_inputs() || crate::dlss::nr::epoch() != 0
}

/// A later direct warp, neural evaluation or XeSS present may still need
/// this frame. Never invalidate an independent consumer's inputs.
fn forget_inputs() {
    if guides_shared() {
        return;
    }
    {
        let mut pending = held(&PENDING);
        CAPTURE_EPOCH.fetch_add(1, std::sync::atomic::Ordering::Release);
        pending.clear();
        PENDING_ANY.store(false, Relaxed);
        *held(&SUBMITTED) = None;
    }
}

fn clean_idle_inputs() {
    if !POOLED.load(Relaxed) || wants_inputs() {
        return;
    }
    // Warp alone may have kept pending recordings alive during FG shutdown.
    if PENDING_ANY.load(Relaxed) || held(&SUBMITTED).is_some() {
        forget_inputs();
    }
    trim_input_pool(&COPIES, &POOLED);
}

fn side_drained(sent: u64, finished: u64, queued: usize) -> bool {
    queued == 0 && finished != u64::MAX && finished >= sent
}

/// A queued presentation can use a texture even after its writer finished.
fn drop_finished(presenting: &mut Option<Presenting>) {
    if presenting.as_mut().is_some_and(|p| side_drained(p.sent, p.reap(), p.waiting.len())) {
        *presenting = None;
    }
}

fn start_worker(
    slot: &OnceLock<Result<(), String>>,
    spawn: impl FnOnce() -> Result<(), String>,
) -> Result<(), &str> {
    slot.get_or_init(spawn).as_ref().map(|_| ()).map_err(String::as_str)
}

/// Takes up `wanted`, the generator and count asked for, at this present
/// of the title's where they are not the ones in use (the module's comment
/// says what each change does); the count in use after.
fn switch(
    presenting: &mut Option<Presenting>,
    host: &Host,
    swap_chain: &IDXGISwapChain3,
    window: ([u32; 2], DXGI_FORMAT),
    (generator, wanted): (Generator, u32),
) -> u32 {
    let current = generated_each();
    if wanted == current && (wanted == 0 || running() == Some(generator)) {
        return current;
    }
    FSR_PAUSED.store(false, Relaxed);
    hudless::reset();
    if wanted == 0 {
        if let Some(p) = presenting.as_mut() {
            // Show the last frame's own picture before the caller presents this one.
            p.catch_up(host);
        }
        drop_finished(presenting);
        GENERATED_EACH.store(0, Relaxed);
        RUNNING.store(0, Relaxed);
        forget_inputs();
        tracing::info!("frame generation: off; the title's frames are presented as they are");
        return 0;
    }
    match presenting {
        Some(p) => {
            if running() != Some(generator) {
                // The next backend may have no inputs for many frames.
                // Retire the old context even if we never create a new one.
                if let Some(old) = p.feature.take() {
                    p.retire(Box::new(old));
                }
                p.last = None;
                p.refused = None;
                p.separated = false;
            }
            p.anew = true;
            p.earlier = None;
            p.failures = 0;
        }
        None => {
            // Of frames before it was on, and maybe of one long before.
            forget_inputs();
            let Some(made) = Presenting::new(host, swap_chain, window) else {
                give_up(generator, format_args!("no fence"));
                return 0;
            };
            static PACER: OnceLock<Result<(), String>> = OnceLock::new();
            if let Err(reason) = start_worker(&PACER, || {
                let host = crate::host::host().ok_or("no gameplay host")?;
                std::thread::Builder::new().name("larp-frame-pacer".into())
                    .spawn(move || pacer(host)).map(|_| ()).map_err(|e| e.to_string())
            }) {
                give_up(generator, format_args!("pacer startup failed: {reason}"));
                return 0;
            }
            *presenting = Some(made);
        }
    }
    if let Some(p) = presenting.as_mut() {
        if generator == Generator::Goosefg {
            crate::mvfg::warm_goose(&host.device);
        }
        let setting = std::env::var("LARP_FG_PAUSE_SPEED").unwrap_or_default();
        p.motion = FsrMotion::new(generator, crate::vendor::policy().fsr_motion_guard, &setting);
        p.fsr_startup = (generator == Generator::Fsr && crate::vendor::policy().fsr_motion_guard && held(&FSR_RUNS).is_none())
            .then(FsrStartup::default);
        if let Some(motion) = &p.motion {
            tracing::info!(threshold = motion.threshold, "AMD FSR interpolation: camera speed limit in m/s (LARP_FG_PAUSE_SPEED=0 disables)");
        }
    }
    GENERATED_EACH.store(wanted, Relaxed);
    RUNNING.store(generator.index() as u32 + 1, Relaxed);
    tracing::info!(
        generated_each = wanted,
        "{} frame generation: on, {wanted} generated to each frame of the title ({}x)",
        generator.name(),
        wanted + 1
    );
    wanted
}

/// The title presents `shown` (a title texture's host copy of `size`)
/// with the planes `over` it, in a window of `window`; `format` is the
/// swap chain's, which fits `shown`. True: its picture is shown by us,
/// after the frames generated before it. False: the caller presents it as
/// it always did (`plain`: it has to, the frame is read back at once), and
/// nothing of ours waits to be shown.
pub(crate) fn present(
    host: &Host,
    swap_chain: &IDXGISwapChain3,
    shown: &crate::resource::HostTexture,
    over: &[Over],
    size: [u32; 2],
    window: [u32; 2],
    format: DXGI_FORMAT,
    plain: bool,
) -> bool {
    crate::framewarp::finish_direct(host);
    if crate::xefg::presents() {
        // Intel's swap chain generates (`crate::xefg`): one generator at a time.
        return false;
    }
    let target = wanted();
    // DLSS: Streamline generates, presents and paces.
    if target.0 == Generator::Dlss && target.1 != 0 {
        {
            // The layer's own generation goes off first. Its fence may
            // need several normal DLSS presents to finish draining.
            let mut presenting = held(&PRESENTING);
            if matches!(running(), Some(Generator::Fsr | Generator::Mvfg | Generator::Goosefg)) {
                switch(&mut presenting, host, swap_chain, (window, format), (Generator::Fsr, 0));
            } else {
                drop_finished(&mut presenting);
            }
        }
        return streamline_frame(host, swap_chain, shown, over, size, window, format, plain, target.1);
    }
    // A zero count on either route means plain presentation. Continue
    // draining BOTH prior owners even when DLSS is still selected in F10.
    if SL_EACH.load(Relaxed) != 0 {
        streamline_off();
    }
    if SL_DRAIN.load(Relaxed) {
        let mut side = held(&SL_SIDE);
        drop_finished(&mut side);
        SL_DRAIN.store(side.is_some(), Relaxed);
    }
    let lock_start = Instant::now();
    let mut presenting = held(&PRESENTING);
    let lock_wait = lock_start.elapsed();
    crate::host::slow::FG_LOCK.record(lock_wait);
    if target.1 == 0 && generated_each() == 0 {
        drop_finished(&mut presenting);
        drop(presenting);
        clean_idle_inputs();
        return false;
    }
    let _zone = larp_tracy::zone!("frame generation: present");
    let each = switch(&mut presenting, host, swap_chain, (window, format), target);
    if each == 0 {
        drop(presenting);
        clean_idle_inputs();
        return false;
    }
    let generator = target.0;
    if crate::framewarp::active() {
        // FSR FG takes no distortion field, and this path records no warp.
        crate::framewarp::note(crate::framewarp::WarpState::BlockedByFg);
    }
    let Some(p) = presenting.as_mut() else { return false };
    // Resource safety and history resets still apply if the user turns off
    // the separate fast-motion policy.
    let amd_fsr = generator == Generator::Fsr && crate::vendor::policy().fsr_motion_guard;
    let goose = generator == Generator::Goosefg;
    let prime_on_reset = amd_fsr || goose;
    let changed_chain = p.swap_chain != *swap_chain;
    let changed_surface = changed_chain || p.window != (window, format);
    let scene = hudless::presented(
        shown, size, format, generator, !plain && over.is_empty() && !changed_surface,
    );
    let stale = goose && p.waiting.front().is_some_and(|(at, _)| at.elapsed() >= Duration::from_millis(150));
    if (changed_surface && prime_on_reset) || stale {
        // Never copy an old-size picture into the replacement back buffer,
        // or replay a long-expired picture ahead of a fresh original.
        DROPPED.fetch_add(p.waiting.len() as u64, Relaxed);
        p.waiting.clear();
        p.anew = true;
        p.earlier = None;
    }
    if changed_chain {
        p.swap_chain = swap_chain.clone();
    }
    // What still waits is shown in the window as it was when it was made.
    let catch_start = Instant::now();
    p.catch_up(host);
    let catch_wait = catch_start.elapsed();
    crate::host::slow::FG_CATCHUP.record(catch_wait);
    // Even a present with no captured inputs must free finished slots.
    let finished = p.reap();
    let pending = p.sent.saturating_sub(finished);
    if goose && pending != 0 {
        crate::host::slow::backlog(pending);
    }
    p.window = (window, format);
    TITLE_FRAMES.fetch_add(1, Relaxed);
    let now = Instant::now();
    if let Some(last) = p.last.replace(now) {
        p.step = now.duration_since(last);
        // Half the last step and half the one before: one long frame does
        // not double the next frame's steps.
        p.interval = pacing_interval(p.interval, p.step, goose);
    }
    let inputs = take_submitted();
    // Why this frame is presented as it is, if it is.
    let aside = |p: &mut Presenting, counter: &AtomicU64| {
        counter.fetch_add(1, Relaxed);
        if let Some(startup) = &mut p.fsr_startup {
            startup.previous = None;
        }
        p.anew = true;
        p.earlier = None;
        false
    };
    // A missing sample breaks continuity; deliberately paused frames still
    // have valid camera samples and must keep tracking motion for recovery.
    let interrupted = |p: &mut Presenting, counter: &AtomicU64| {
        if let Some(motion) = &mut p.motion {
            motion.clear();
            FSR_PAUSED.store(false, Relaxed);
        }
        aside(p, counter)
    };
    if plain {
        return interrupted(p, &STEPPED_ASIDE);
    }
    if goose && (crate::mvfg::goose_warming() || goose_defer(pending, lock_wait + catch_wait)) {
        // The queued original is already drained and take_submitted consumed
        // this sample. Let the host present this real frame immediately.
        // Keep allocated contexts alive; prime history on the next good pair.
        return interrupted(p, &STEPPED_ASIDE);
    }
    let Some(inputs) = inputs else { return interrupted(p, &NO_INPUTS) };
    if goose && (!goose_guides_fit(inputs.render, inputs.vectors_size, &inputs.copies.made_for)
        || !inputs.vectors_scale.into_iter().all(f32::is_finite)) {
        static SAID: Once = Once::new();
        SAID.call_once(|| tracing::warn!(
            render = ?inputs.render, motion = ?inputs.vectors_size, scale = ?inputs.vectors_scale,
            guides = ?inputs.copies.made_for.each_ref().map(|d| (d.Width, d.Height)),
            "GooseFG: invalid guide input, showing the original frame (said once; counted)"
        ));
        return interrupted(p, &NO_INPUTS);
    }
    if amd_fsr && !fsr_guides_fit(size, inputs.render, inputs.vectors_size, inputs.vectors_at_output, &inputs.copies.made_for) {
        static SAID: Once = Once::new();
        SAID.call_once(|| tracing::warn!(
            picture = ?size, render = ?inputs.render, motion = ?inputs.vectors_size,
            display_motion = inputs.vectors_at_output,
            guides = ?inputs.copies.made_for.each_ref().map(|d| (d.Width, d.Height)),
            "AMD FSR interpolation: incompatible guide dimensions, showing the original frame (said once; counted)"
        ));
        // This is a missing input, not an SDK failure. Do not give up on
        // generation during a resize. The next usable dispatch primes history.
        return interrupted(p, &NO_INPUTS);
    }
    let Some(view) = inputs.camera.as_ref().and_then(|camera| View::of(camera, &inputs)) else {
        static SAID: AtomicBool = AtomicBool::new(false);
        if !SAID.swap(true, Relaxed) {
            tracing::warn!(
                camera = ?inputs.camera,
                planes = ?inputs.planes,
                fov = inputs.fov,
                "frame generation: the title's viewport record is not the camera of its upscaler dispatch (no \
                 record, axes not of length one and at right angles, or other planes or field of view); such frames \
                 are presented as they are (said once; counted)"
            );
        }
        return interrupted(p, &NO_CAMERA);
    };
    let mut prime = goose && (goose_cut(p.earlier.as_ref(), &view, p.step)
        || crate::mvfg::goose_stalled(inputs.frame_ms));
    if let Some(motion) = &mut p.motion {
        let [_, _, forward, position] = view.axes();
        // View::of accepts a small axis-length error. Normalize it so changing
        // scale on a stationary camera cannot look like a turn at high FPS.
        let length = forward.iter().map(|v| v * v).sum::<f32>().sqrt();
        let sample = FsrCamera { position, forward: forward.map(|v| v / length), fov: view.fov };
        let before = motion.paused();
        let step = motion.observe(sample, now, changed_surface || inputs.reset);
        let paused = step == MotionStep::Pause;
        if paused != before {
            FSR_PAUSED.store(paused, Relaxed);
            tracing::debug!(paused, speed = motion.speed, turning = motion.last_turn.is_some(), "AMD FSR interpolation: camera motion transition");
        }
        if paused {
            // catch_up already drained pending pictures. Present the real frame,
            // and reset FSR history on the next evaluation without reallocating.
            return aside(p, &FAST_FRAMES);
        }
        prime = step == MotionStep::Prime;
    }
    {
        static SAID: AtomicBool = AtomicBool::new(false);
        if !SAID.swap(true, Relaxed) {
            tracing::debug!(
                camera = ?inputs.camera,
                render = format_args!("{}x{}", inputs.render[0], inputs.render[1]),
                motion_vectors = format_args!("{}x{} scale {} {}", inputs.vectors_size[0], inputs.vectors_size[1], inputs.vectors_scale[0], inputs.vectors_scale[1]),
                jitter = format_args!("{} {}", inputs.jitter[0], inputs.jitter[1]),
                depth_inverted = inputs.depth_inverted,
                picture = format_args!("{}x{} format {}", size[0], size[1], format.0),
                window = format_args!("{}x{}", window[0], window[1]),
                planes_over = over.len(),
                "frame generation: the first frame with inputs"
            );
        }
    }
    let failed = &FAILED[generator.index()];
    let picture = (size[0], size[1], format.0);
    let wanted = Made::for_dispatch(
        generator,
        picture,
        inputs.render,
        inputs.vectors_size,
        crate::fsrfg::flags(inputs.depth_inverted, inputs.vectors_jittered, inputs.vectors_at_output, format),
        &inputs.copies.made_for,
    );
    if p.refused == Some(wanted) {
        return aside(p, failed);
    }
    if let Some(startup) = &mut p.fsr_startup {
        if !startup.ready(wanted, changed_surface || inputs.reset || prime, p.step) {
            if startup.deferred == 1 {
                tracing::info!("AMD FSR interpolation: deferring first context while presenting original frames");
            }
            // The next input must remain comparable. Do not discard the
            // camera sample or reset the startup budget on a deliberate skip.
            p.anew = true;
            p.earlier = None;
            return false;
        }
        tracing::info!(deferred_frames = startup.deferred, "AMD FSR interpolation: requesting first context");
        p.fsr_startup = None;
    }
    let Some(pictures) = p.pictures_for(size, format, each as usize, over) else {
        give_up(generator, format_args!("no textures for the generated frames"));
        return aside(p, failed);
    };
    let mut feature = p.feature.clone().filter(|f| f.made_for == wanted);
    let separate_changed = p.separated != scene.is_some();
    let reset = p.anew || inputs.reset || p.earlier.is_none() || prime || separate_changed
        || (prime_on_reset && feature.is_none());
    let mut made = None;
    // Why the generation failed, if it did.
    let mut failure: Option<String> = None;
    let swap_chain = p.swap_chain.as_raw();
    let frame_ms = p.step.as_secs_f32() * 1000.0;
    let generate_start = Instant::now();
    let ran = p.run(host, Submission::Title, |list| {
        if feature.is_none() {
            made = Some(make_feature(wanted).map(Arc::new));
            feature = made.clone().flatten();
        }
        // SAFETY: an open list of ours; the title's textures, read where
        // the layouts they have hold a copy's read or bracketed to where
        // one does (`crate::barriers::bracket`); our pictures and copies in
        // their states of rest, which they are left in.
        unsafe {
            let (mut read, mut unread) = crate::barriers::bracket(shown, crate::barriers::ACCESS_COPY_SOURCE);
            for plane in over {
                let (there, from) = crate::barriers::bracket(plane.0, crate::barriers::ACCESS_COPY_SOURCE);
                read.extend(there);
                unread.extend(from);
            }
            crate::barriers::record_textures(list, &read);
            list.ResourceBarrier(&[transition(&pictures.kept, PICTURE_REST, D3D12_RESOURCE_STATE_COPY_DEST)]);
            list.CopyResource(&pictures.kept, &shown.texture);
            for ((ours, _), plane) in pictures.over.iter().zip(over) {
                list.ResourceBarrier(&[transition(ours, OVER_REST, D3D12_RESOURCE_STATE_COPY_DEST)]);
                list.CopyResource(ours, &plane.0.texture);
                list.ResourceBarrier(&[transition(ours, D3D12_RESOURCE_STATE_COPY_DEST, OVER_REST)]);
            }
            crate::barriers::record_textures(list, &unread);
            list.ResourceBarrier(&[transition(
                &pictures.kept,
                D3D12_RESOURCE_STATE_COPY_DEST,
                D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE,
            )]);
            if let Some(feature) = &feature {
                let to_write: Vec<_> = pictures
                    .generated
                    .iter()
                    .map(|g| transition(g, PICTURE_REST, D3D12_RESOURCE_STATE_UNORDERED_ACCESS))
                    .collect();
                list.ResourceBarrier(&to_write);
                match &feature.context {
                    Backend::Fsr(context) => {
                        let [right, up, forward, position] = view.axes();
                        let frame = crate::fsrfg::Frame {
                            swap_chain,
                            hudless: scene.as_deref(),
                            depth: &inputs.copies.depth,
                            vectors: &inputs.copies.vectors,
                            picture: &pictures.kept,
                            output: &pictures.generated[0],
                            size,
                            format,
                            render: inputs.render,
                            jitter: inputs.jitter,
                            vectors_scale: inputs.vectors_scale,
                            planes: inputs.planes,
                            fov: inputs.fov,
                            frame_ms,
                            reset,
                            position,
                            up,
                            right,
                            forward,
                        };
                        failure = context.generate(list, &frame).err();
                    }
                    Backend::Local(context) => {
                        let frame = crate::mvfg::Frame {
                            depth: &inputs.copies.depth,
                            vectors: &inputs.copies.vectors,
                            picture: scene.as_deref().unwrap_or(&pictures.kept),
                            outputs: &pictures.generated,
                            size,
                            format,
                            render: inputs.vectors_size,
                            vectors_scale: inputs.vectors_scale,
                            planes: inputs.planes,
                            depth_inverted: inputs.depth_inverted,
                            reset,
                        };
                        failure = if generator == Generator::Goosefg {
                            context.generate_scene(
                                list, &frame, inputs.render, inputs.frame_ms,
                                scene.as_ref().map(|_| &pictures.kept),
                            )
                        } else {
                            context.generate(list, &frame)
                        }.err();
                    }
                }
                let to_show: Vec<_> = pictures
                    .generated
                    .iter()
                    .map(|g| transition(g, D3D12_RESOURCE_STATE_UNORDERED_ACCESS, PICTURE_REST))
                    .collect();
                list.ResourceBarrier(&to_show);
            }
            list.ResourceBarrier(&[transition(&pictures.kept, D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE, PICTURE_REST)]);
        }
    });
    crate::host::slow::FG_GENERATE.since(generate_start);
    // What the list names, until it has run.
    let separated = scene.is_some();
    p.retire(Box::new((pictures.clone(), inputs.copies.clone(), feature.clone(), scene)));
    // NR can release its output on the very next present. Its own fence
    // covers evaluation, while this list has a later, independent fence.
    if shown.rest().is_some() {
        p.retire(Box::new(shown.texture.clone()));
    }
    match made {
        Some(Some(new)) => {
            if let Some(old) = p.feature.replace(new) {
                p.retire(Box::new(old));
            }
        }
        Some(None) => p.refused = Some(wanted),
        None => {}
    }
    if !ran {
        // Nothing of ours ran: the caller's copy shows the frame.
        give_up(generator, format_args!("a list of ours did not run"));
        return aside(p, failed);
    }
    if feature.is_none() || failure.is_some() {
        failed.fetch_add(1, Relaxed);
        if let Some(why) = failure {
            if generator == Generator::Fsr && separated {
                hudless::reject_fsr();
            }
            static SAID: [AtomicBool; Generator::ALL.len()] = [const { AtomicBool::new(false) }; Generator::ALL.len()];
            if !SAID[generator.index()].swap(true, Relaxed) {
                tracing::error!(
                    "{} frame generation: {why}; the frame is presented as it is (said once; counted)",
                    generator.name()
                );
            }
            p.failures += 1;
            if p.failures >= FAILURES_TO_GIVE_UP {
                give_up(generator, format_args!("{FAILURES_TO_GIVE_UP} generations failed in a row, the last: {why}"));
            }
        }
        // The title's picture is in ours: shown from there, once.
        p.anew = true;
        p.earlier = None;
        return p.show(host, Shown::Kept).called();
    }
    p.failures = 0;
    p.separated = separated;
    p.anew = false;
    p.earlier = Some(view);
    RESETS.fetch_add(u64::from(reset), Relaxed);
    if reset && (prime_on_reset || separate_changed) {
        // The dispatch seeded a new history. There is no continuous pair to
        // interpolate yet; show the real frame once and start pacing next time.
        return p.show(host, Shown::Kept).called();
    }
    // The first generated frame now; the others and the title's own at
    // even steps of its frame time.
    let first = p.show(host, Shown::Generated(0));
    if !first.called() {
        return aside(p, failed);
    }
    if !first.queue_following(&mut p.waiting, p.interval, each) {
        // Present was called. Leave the remaining pictures unqueued and
        // never let the host issue another Present for the same frame.
        return true;
    }
    if goose {
        static FIRST: Once = Once::new();
        FIRST.call_once(|| tracing::info!(
            picture = ?size,
            depth = ?inputs.render,
            motion = ?inputs.vectors_size,
            depth_format = inputs.copies.made_for[0].Format.0,
            motion_format = inputs.copies.made_for[1].Format.0,
            depth_inverted = inputs.depth_inverted,
            motion_at_output = inputs.vectors_at_output,
            motion_scale = ?inputs.vectors_scale.map(|v| if v == 0.0 { 1.0 } else { v }),
            motion_jittered = inputs.vectors_jittered,
            jitter = ?inputs.jitter,
            game_ms = inputs.frame_ms,
            host_ms = frame_ms,
            "GooseFG frame generation: first midpoint submitted (motion scale converts to motion-texture pixels)"
        ));
    }
    GENERATED[generator.index()].fetch_add(u64::from(each), Relaxed);
    drop(presenting);
    WAITING.notify_one();
    true
}

/// DLSS, through Streamline: the frames generated to each of the title's
/// as last given to it (0: off); the camera of the last frame given to
/// DLSS-G; our lists (and the HUD-less picture) for the tags, which are not
/// shown by us and start no pacer.
static SL_EACH: AtomicU32 = AtomicU32::new(0);
static SL_EARLIER: Mutex<Option<View>> = Mutex::new(None);
static SL_SIDE: Mutex<Option<Presenting>> = Mutex::new(None);
static SL_DRAIN: AtomicBool = AtomicBool::new(false);

// The presentation thread keeps the last eight valid Streamline counts, one
// per byte. F10 can read a single snapshot without another SDK call or lock.
static SL_PRESENTS: AtomicU64 = AtomicU64::new(0);

// Streamline reports the preceding present. Clear the old history on a
// reset and discard the reset present itself when its count arrives.
fn continuous_interval(skip_previous: &AtomicBool, reset: bool) -> bool {
    !skip_previous.swap(reset, Relaxed) && !reset
}

fn recent_presents(previous: u64, continuous: bool, state: Option<(u32, u32, u32)>) -> u64 {
    match state {
        Some((0, n @ 1..=255, _)) if continuous => (previous << 8) | u64::from(n),
        _ => 0,
    }
}

/// DLSS-G reports the preceding present. A camera cut, an options change
/// or coming back from an ungenerated screen can legitimately report a
/// single picture. Only count a continuous run of misses. Keep feeding
/// missing SDK results to recovery (#205).
fn missed_generation(continuous: bool, focused: bool, state: Option<(u32, u32, u32)>) -> bool {
    focused && state.is_none_or(|(_, presented, _)| continuous && presented < 2)
}

/// Counts are generated frames. Streamline's observations include the real
/// frame too. None means the requested mode hasn't taken effect yet.
fn dlss_status(asked: u32, most: u32, recent: Option<u64>) -> String {
    let configured = asked.min(most) + 1;
    let mut said = match recent {
        None => "DLSS: taken at the title's next present.".to_owned(),
        Some(0) => format!("DLSS {configured}x configured, waiting for samples."),
        Some(history) => {
            let counts = history.to_ne_bytes();
            let samples = counts.iter().filter(|&&n| n != 0).count();
            let shown: u32 = counts.into_iter().map(u32::from).sum();
            let average = f64::from(shown) / samples as f64;
            format!("DLSS {configured}x configured, recent average {average:.1}x.")
        }
    };
    if asked > most {
        said.push_str(&format!(" {}x requested, cap {}x.", asked + 1, most + 1));
    }
    said
}

/// Turn the SDK off immediately. Our resources follow the last fence.
fn streamline_off() {
    crate::streamline::dlssg(false, 1);
    SL_PRESENTS.store(0, Relaxed);
    SL_EACH.store(0, Relaxed);
    GENERATED_EACH.store(0, Relaxed);
    RUNNING.store(0, Relaxed);
    SL_DRAIN.store(true, Relaxed);
    *held(&SL_WARPED) = None;
    forget_inputs();
    *held(&SL_EARLIER) = None;
    tracing::info!("DLSS frame generation: off; the title's frames are presented as they are");
}

/// The HUD-less picture for Streamline where the title's picture is
/// stretched to the window: a render target of the window's size and
/// format, in [`PICTURE_REST`] between uses, made again when either changes.
fn sl_stretched(side: &mut Presenting, window: [u32; 2], format: DXGI_FORMAT) -> Option<ID3D12Resource> {
    if let Some((t, w, f)) = side.stretched.as_ref()
        && *w == window
        && *f == format
    {
        return Some(t.clone());
    }
    let desc = D3D12_RESOURCE_DESC {
        Dimension: D3D12_RESOURCE_DIMENSION_TEXTURE2D,
        Width: u64::from(window[0]),
        Height: window[1],
        DepthOrArraySize: 1,
        MipLevels: 1,
        Format: format,
        SampleDesc: DXGI_SAMPLE_DESC { Count: 1, Quality: 0 },
        Flags: windows::Win32::Graphics::Direct3D12::D3D12_RESOURCE_FLAG_ALLOW_RENDER_TARGET,
        ..Default::default()
    };
    let t = texture(&desc, PICTURE_REST)?;
    // The one made before may still be read by lists in flight.
    if let Some((old, _, _)) = side.stretched.replace((t.clone(), window, format)) {
        side.retire(Box::new(old));
    }
    Some(t)
}

// A field describes this frame's warp only. An unsuccessful warp can still
// have recorded GPU work, but its output must never reach either picture.
fn use_warped_picture(path: Option<crate::framewarp::WarpPath>, warped: bool, recorded: bool) -> bool {
    use crate::framewarp::WarpPath;
    warped && match path {
        Some(WarpPath::FrameGeneration) => true,
        Some(WarpPath::RotationField) => recorded,
        _ => false,
    }
}

/// The title presents a frame with DLSS chosen, `count` frames to be
/// generated to each: its camera and inputs are given to Streamline
/// for the present the caller then makes as it always does (false: the
/// caller presents), which Streamline turns into the generated frames and
/// this one, each shown at its time. A frame without inputs (a menu, the
/// loading screen, one read back at once) has DLSS-G off for its present.
#[allow(clippy::too_many_arguments)]
fn streamline_frame(
    host: &Host,
    swap_chain: &IDXGISwapChain3,
    shown: &crate::resource::HostTexture,
    _over: &[Over],
    size: [u32; 2],
    window: [u32; 2],
    format: DXGI_FORMAT,
    plain: bool,
    count: u32,
) -> bool {
    let _zone = larp_tracy::zone!("frame generation: Streamline's inputs");
    debug_assert_ne!(count, 0);
    let changed = count != SL_EACH.load(Relaxed);
    if changed {
        // A quick toggle may revive the same private side before it drained.
        SL_DRAIN.store(false, Relaxed);
        SL_PRESENTS.store(0, Relaxed);
        SL_EACH.store(count, Relaxed);
        GENERATED_EACH.store(count, Relaxed);
        RUNNING.store(Generator::Dlss.index() as u32 + 1, Relaxed);
        tracing::info!(
            generated_each = count,
            "DLSS frame generation: on, {count} generated to each frame of the title ({}x); Streamline presents \
             and paces",
            count + 1
        );
    }
    TITLE_FRAMES.fetch_add(1, Relaxed);
    let inputs = take_submitted();
    let frame = crate::reflex::presenting_frame();
    let mut earlier = held(&SL_EARLIER);
    let mut side = held(&SL_SIDE);
    if let Some(p) = side.as_mut() {
        p.reap();
    }
    static SL_WAS_ON: AtomicBool = AtomicBool::new(false);
    let off = |earlier: &mut Option<View>, counter: &AtomicU64, reason: &'static str| {
        counter.fetch_add(1, Relaxed);
        SL_PRESENTS.store(0, Relaxed);
        *earlier = None;
        if SL_WAS_ON.swap(false, Relaxed) {
            tracing::info!(reason, "DLSS frame generation: paused for frame");
        }
        crate::streamline::dlssg(false, count);
        false
    };
    if plain {
        return off(&mut earlier, &STEPPED_ASIDE, "plain");
    }
    let Some(inputs) = inputs else { return off(&mut earlier, &NO_INPUTS, "no_inputs") };
    let Some(view) = inputs.camera.as_ref().and_then(|camera| View::of(camera, &inputs)) else {
        return off(&mut earlier, &NO_CAMERA, "no_camera");
    };
    if frame == 0 {
        // No Reflex marker carries this present: its constants would
        // match none.
        static SAID: AtomicBool = AtomicBool::new(false);
        if !SAID.swap(true, Relaxed) {
            tracing::warn!("DLSS frame generation: a present without a Reflex frame; such frames are not generated to (said once)");
        }
        return off(&mut earlier, &FAILED[Generator::Dlss.index()], "no_reflex");
    }
    // Track window focus so Alt-Tabbing never permanently exhausts SL_STUCK_TRIES
    // and regaining focus immediately re-arms Streamline DLSS-G.
    let focused = unsafe {
        swap_chain.GetHwnd().ok().is_none_or(|hwnd| {
            let fg = windows::Win32::UI::WindowsAndMessaging::GetForegroundWindow();
            fg.0.is_null() || fg == hwnd
        })
    };
    static WAS_FOCUSED: AtomicBool = AtomicBool::new(true);
    let focus_regained = focused && !WAS_FOCUSED.swap(true, Relaxed);
    if !focused {
        WAS_FOCUSED.store(false, Relaxed);
    }
    if focus_regained {
        *earlier = None;
    }
    let [right, up, forward, position] = view.axes();
    let scale = |v: f32| if v == 0.0 { 1.0 } else { v };
    let mut constants = crate::streamline::Constants::default();
    constants.view_to_clip = single(&view.to_clip);
    constants.clip_to_view = single(&view.from_clip);
    let reset = view.set_history(&mut constants, earlier.as_ref(), inputs.reset);
    constants.jitter = inputs.jitter;
    // Streamline wants the vectors normalised (a screen's width is 1): the
    // upscaler's scale (to pixels of the vectors' texture) over that size,
    // as Darner gives it.
    constants.mvec_scale = [
        scale(inputs.vectors_scale[0]) / inputs.vectors_size[0].max(1) as f32,
        scale(inputs.vectors_scale[1]) / inputs.vectors_size[1].max(1) as f32,
    ];
    constants.position = position;
    constants.up = up;
    constants.right = right;
    constants.forward = forward;
    constants.near = view.near;
    constants.far = view.far;
    constants.fov = view.fov;
    constants.aspect = view.aspect;
    constants.depth_inverted = u8::from(inputs.depth_inverted);
    constants.camera_motion_included = 1;
    constants.motion_vectors_3d = 0;
    constants.motion_vectors_jittered = u8::from(inputs.vectors_jittered);
    if !crate::streamline::set_constants(frame, &constants) {
        return off(&mut earlier, &FAILED[Generator::Dlss.index()], "set_constants");
    }
    if side.is_none() {
        *side = Presenting::new(host, swap_chain, (window, format));
    }
    let Some(p) = side.as_mut() else { return off(&mut earlier, &FAILED[Generator::Dlss.index()], "presenting_new") };
    // The HUD-less colour, at the back buffer's size: the title's picture
    // before its interface planes and our panel go over it (a copy where it
    // has the window's size, drawn stretched where not). With it DLSS-G
    // leaves the interface and the panel out of what it moves.
    let hudless: Option<ID3D12Resource> = if size == window {
        p.pictures_for(size, format, 0, &[]).map(|pictures| pictures.kept.clone())
    } else {
        sl_stretched(p, window, format)
    };
    let stretch = size != window;
    let mut tagged = false;
    let mut warped_for_present: Option<ID3D12Resource> = None;
    let path = crate::framewarp::generation_path(p.field_refused);
    if crate::framewarp::active() {
        // Say why no warp is recorded under DLSS-G; a recorded one says its own.
        use crate::framewarp::{WarpState, note};
        if hudless.is_some() && stretch {
            note(WarpState::Stretched);
        } else if path.is_none() {
            note(if p.field_refused { WarpState::FieldRefused } else { WarpState::BlockedByFg });
        }
    }
    let mut work = crate::framewarp::WarpWork::default();
    let mut field = p.warp_field.take();
    let mut field_recorded = false;
    let mut field_failed = false;
    let ran = p.run(host, Submission::Title, |list| {
        // SAFETY: an open list of ours; the title's picture read where its
        // layout holds a copy's read or bracketed to where one does; our
        // picture and input copies in their states of rest, left in them.
        unsafe {
            if let Some(kept) = &hudless {
                if stretch {
                    let (read, unread) = crate::barriers::bracket(shown, crate::barriers::ACCESS_SHADER_RESOURCE);
                    crate::barriers::record_textures(list, &read);
                    list.ResourceBarrier(&[transition(kept, PICTURE_REST, D3D12_RESOURCE_STATE_RENDER_TARGET)]);
                    crate::planes::record(host, list, kept, window, format, &shown.texture, format, false);
                    list.ResourceBarrier(&[transition(kept, D3D12_RESOURCE_STATE_RENDER_TARGET, PICTURE_REST)]);
                    crate::barriers::record_textures(list, &unread);
                } else {
                    let target = path.and_then(|path| {
                        let fw_in = crate::framewarp::WarpFrameInputs {
                            depth: inputs.copies.depth.clone(),
                            depth_size: inputs.render,
                            depth_inverted: inputs.depth_inverted,
                            reset,
                            view,
                            consumed: inputs.consumed,
                        };
                        crate::framewarp::record_warp(
                            host,
                            list,
                            shown,
                            window,
                            format,
                            &fw_in,
                            path,
                            &mut work,
                        )
                    });
                    // After the first warp explicitly write a zero field on
                    // still frames. Never recycle the preceding rotation.
                    if path == Some(crate::framewarp::WarpPath::RotationField) && (target.is_some() || field.is_some()) {
                        match crate::framewarp::field::Field::ensure(&mut field, &host.device, window) {
                            Ok(()) => {
                                field_recorded = field.as_ref().is_some_and(|f| {
                                    f.record(list, &view, &target.unwrap_or(view), constants.mvec_scale)
                                });
                                field_failed = !field_recorded;
                            }
                            Err(error) => {
                                tracing::warn!(%error, "frame warp: could not create the DLSS-G distortion field");
                                field_failed = true;
                            }
                        }
                    }
                    let fw_src = work.output.as_ref().filter(|_| use_warped_picture(path, target.is_some(), field_recorded));
                    let (read, unread) = if fw_src.is_none() {
                        crate::barriers::bracket(shown, crate::barriers::ACCESS_COPY_SOURCE)
                    } else {
                        Default::default()
                    };
                    crate::barriers::record_textures(list, &read);
                    list.ResourceBarrier(&[transition(kept, PICTURE_REST, D3D12_RESOURCE_STATE_COPY_DEST)]);
                    list.CopyResource(kept, fw_src.unwrap_or(&shown.texture));
                    list.ResourceBarrier(&[transition(kept, D3D12_RESOURCE_STATE_COPY_DEST, PICTURE_REST)]);
                    crate::barriers::record_textures(list, &unread);
                    if fw_src.is_some() {
                        warped_for_present = Some(kept.clone());
                    }
                }
            }
        }
        let extent = |w: u32, h: u32| crate::streamline::Extent { top: 0, left: 0, width: w, height: h };
        tagged = crate::streamline::tag(
            frame,
            list,
            crate::streamline::Tag {
                texture: &inputs.copies.depth,
                state: INPUT_REST.0 as u32,
                extent: extent(inputs.render[0], inputs.render[1]),
            },
            crate::streamline::Tag {
                texture: &inputs.copies.vectors,
                state: INPUT_REST.0 as u32,
                extent: extent(inputs.vectors_size[0], inputs.vectors_size[1]),
            },
            hudless.as_ref().map(|kept| crate::streamline::Tag {
                texture: kept,
                state: PICTURE_REST.0 as u32,
                extent: extent(window[0], window[1]),
            }),
            field.as_ref().filter(|_| field_recorded).map(|f| crate::streamline::Tag {
                texture: &f.texture,
                state: crate::framewarp::field::REST.0 as u32,
                extent: extent(f.size[0], f.size[1]),
            }),
        );
    });
    work.bind_private(&p.fence, p.sent, ran);
    let has_hudless = hudless.is_some();
    p.retire(Box::new((hudless, inputs.copies.clone())));
    // NR can release its output on the very next present. Its own fence
    // covers evaluation, while this list has a later, independent fence.
    if shown.rest().is_some() {
        p.retire(Box::new(shown.texture.clone()));
    }
    if work.output.is_some() || field_recorded {
        p.retire(Box::new((work, field.as_ref().filter(|_| field_recorded).cloned())));
    }
    if field_failed || (field_recorded && !tagged) {
        p.field_refused = true;
        crate::framewarp::note(crate::framewarp::WarpState::FieldRefused);
        tracing::warn!("frame warp: distortion field unavailable, leaving DLSS-G unwarped until resize");
    } else {
        p.warp_field = field;
    }
    if !ran || !tagged {
        *held(&SL_WARPED) = None;
        return off(&mut earlier, &FAILED[Generator::Dlss.index()], "tag_failed");
    }
    *held(&SL_WARPED) = warped_for_present;
    static REARM_GRACE: AtomicU32 = AtomicU32::new(0);
    const POST_REARM_GRACE: u32 = 5;
    static SKIP_PREVIOUS: AtomicBool = AtomicBool::new(false);
    let continuous = continuous_interval(&SKIP_PREVIOUS, reset);
    let rearm = |requested, grace| {
        SL_PRESENTS.store(0, Relaxed);
        SKIP_PREVIOUS.store(true, Relaxed);
        let result = crate::streamline::dlssg_rearm(requested);
        // Only allow estimated presentations after a successful off call.
        REARM_GRACE.store(if result.is_some() { grace } else { 0 }, Relaxed);
        result
    };
    let active_count = if focus_regained {
        let Some(rearmed) = rearm(count, POST_REARM_GRACE) else {
            // Focus recovery already cleared the previous view and tried Off.
            // Do not send a second slDLSSGSetOptions on this frame (#227).
            FAILED[Generator::Dlss.index()].fetch_add(1, Relaxed);
            SL_WAS_ON.store(false, Relaxed);
            tracing::warn!(
                requested = count,
                "DLSS frame generation: window focus regained; re-arm failed, will retry on the next eligible present"
            );
            return false;
        };
        tracing::info!(
            generated_each = rearmed,
            "DLSS frame generation: window focus regained; DLSS-G re-enable scheduled"
        );
        rearmed
    } else {
        let Some(active) = crate::streamline::dlssg(true, count) else {
            return off(&mut earlier, &FAILED[Generator::Dlss.index()], "dlssg_on_failed");
        };
        active
    };
    SL_WAS_ON.store(true, Relaxed);
    if active_count != count {
        SL_EACH.store(active_count, Relaxed);
        GENERATED_EACH.store(active_count, Relaxed);
    }
    let continuous = continuous && focused && !changed && active_count == count;
    *earlier = Some(view);
    RESETS.fetch_add(u64::from(reset), Relaxed);
    GENERATED[Generator::Dlss.index()].fetch_add(u64::from(active_count), Relaxed);
    // How DLSS-G stands (as of the last present), each frame: a change of
    // status is said at once, the rest every ten seconds or so. As Darner
    // does: on, asked for 2 or more, yet showing one frame a present for
    // SL_STUCK_AFTER presents in a row, it is switched off (on again at the
    // next frame), at most SL_STUCK_TRIES times until it shows more again.
    let state = crate::streamline::dlssg_state();
    // This reading covers the preceding interval. Exclude transitions and
    // record it before F9 applies its post-rearm grace estimate.
    SL_PRESENTS.store(recent_presents(SL_PRESENTS.load(Relaxed), continuous, state), Relaxed);
    let (status, presented) = if let Some((status, presented, most)) = state {
        // The panel's shown rate (F9) counts only the frames Streamline actually
        // generated. Allow a brief post-rearm grace window (5 presents) so
        // Alt-Tab recovery does not flicker to 1x, but never fabricate generated
        // frames when DLSS-G has genuinely stopped (#157).
        let grace = REARM_GRACE.fetch_update(Relaxed, Relaxed, |n| Some(n.saturating_sub(1))).unwrap_or(0);
        let extra = if presented >= 2 {
            REARM_GRACE.store(0, Relaxed);
            presented - 1
        } else if status == 0 && focused && grace > 0 {
            active_count
        } else {
            0
        };
        crate::overlay::perf::presented_more(u64::from(extra));
        // What the menu offers and a count asked for is held to (monotonic: a
        // transient 1 on resume never downgrades an offered 4x).
        raise_most(&DLSS_MOST, most);
        static STATUS: AtomicU32 = AtomicU32::new(0);
        if STATUS.swap(status, Relaxed) != status {
            tracing::warn!(
                status = format_args!("{status:#x}"),
                "DLSS frame generation: DLSS-G status changed (0 fine; bits: 1 resolution too low, \
                 2 Reflex not seen, 4 HDR format, 8 constants invalid, 16 GetCurrentBackBufferIndex not called)"
            );
        }
        static LAST: Mutex<Option<Instant>> = Mutex::new(None);
        let mut last = held(&LAST);
        if last.is_none_or(|t| t.elapsed() >= Duration::from_secs(10)) {
            *last = Some(Instant::now());
            tracing::info!(
                status = format_args!("{status:#x}"),
                presented_each = presented,
                most_generated = most,
                hudless = has_hudless,
                "DLSS frame generation: running"
            );
        }
        (status, presented)
    } else {
        // Issue #205: persistent slDLSSGGetState failures must still feed stuck-FG recovery
        // rather than silently bypassing it.
        (u32::MAX, 1)
    };
    static STUCK: AtomicU32 = AtomicU32::new(0);
    static TRIES: AtomicU32 = AtomicU32::new(0);
    static LAST_RETRY: Mutex<Option<Instant>> = Mutex::new(None);
    const SL_STUCK_AFTER: u32 = 90;
    const SL_STUCK_TRIES: u32 = 3;
    const SL_RETRY_COOLDOWN: Duration = Duration::from_secs(15);
    if focus_regained || presented >= 2 {
        STUCK.store(0, Relaxed);
        // LAST_RETRY is only read after exhausting the retry budget.
        // The next retry will replace it. No lock on successful frames.
        TRIES.store(0, Relaxed);
    } else if !missed_generation(continuous, focused, state) {
        // A break in the streak must not spend or renew the retry budget.
        STUCK.store(0, Relaxed);
    } else if TRIES.load(Relaxed) < SL_STUCK_TRIES {
        let stuck = STUCK.fetch_add(1, Relaxed) + 1;
        if stuck >= SL_STUCK_AFTER {
            STUCK.store(0, Relaxed);
            let tries = TRIES.fetch_add(1, Relaxed) + 1;
            *held(&LAST_RETRY) = Some(Instant::now());
            // During stuck retries keep reporting only observed presentations.
            let outcome = if rearm(active_count, 0).is_some() {
                "DLSS-G re-enable scheduled"
            } else {
                "DLSS-G re-arm failed"
            };
            tracing::warn!(
                presents = SL_STUCK_AFTER,
                tries,
                state_ok = state.is_some(),
                status = format_args!("{status:#x}"),
                "DLSS frame generation: showed one frame per present; {outcome}"
            );
        }
    } else {
        // Issue #67 / #205: 30-fps pause/map screens or transient SDK errors can exhaust
        // SL_STUCK_TRIES while the window stays focused. After a cooldown, re-arm automatically
        // so gameplay recovers FG without needing an Alt-Tab cycle.
        let ready_to_rearm = held(&LAST_RETRY).is_some_and(|t| t.elapsed() >= SL_RETRY_COOLDOWN);
        if ready_to_rearm {
            STUCK.store(0, Relaxed);
            TRIES.store(0, Relaxed);
            *earlier = None;
            match rearm(active_count, POST_REARM_GRACE) {
                Some(rearmed) => tracing::info!(
                    generated_each = rearmed,
                    state_ok = state.is_some(),
                    status = format_args!("{status:#x}"),
                    "DLSS frame generation: cooldown elapsed after stuck retries; DLSS-G re-enable scheduled"
                ),
                None => tracing::warn!(
                    requested = active_count,
                    state_ok = state.is_some(),
                    status = format_args!("{status:#x}"),
                    "DLSS frame generation: cooldown re-arm failed; Streamline unavailable or refused slDLSSGSetOptions"
                ),
            }
        }
    }
    false
}

/// The swap chain's buffers are about to be made again: nothing of ours
/// waits to be shown, and no list of ours that names a buffer still runs.
pub(crate) fn before_resize() {
    hudless::reset();
    crate::framewarp::clear_view();
    if crate::streamline::active() && SL_EACH.load(Relaxed) != 0 {
        // Off for the resize (DLSS-G presents on a thread of its own while
        // on); the next frame with inputs turns it on again.
        crate::streamline::resizing();
        SL_PRESENTS.store(0, Relaxed);
        *held(&SL_EARLIER) = None;
    }
    if let Some(p) = held(&SL_SIDE).as_mut() {
        p.wait();
        p.reap();
        p.pictures = None;
        p.stretched = None;
        p.warp_field = None;
        p.field_refused = false;
        crate::framewarp::clear_field_refused();
    }
    let mut presenting = held(&PRESENTING);
    let Some(p) = presenting.as_mut() else { crate::framewarp::discard_timing(); return };
    DROPPED.fetch_add(p.waiting.len() as u64, Relaxed);
    p.waiting.clear();
    p.anew = true;
    p.earlier = None;
    if let Some(startup) = &mut p.fsr_startup {
        startup.previous = None;
    }
    p.wait();
    p.reap();
    crate::framewarp::discard_timing();
}

fn next_signal(sent: u64) -> Option<u64> {
    sent.checked_add(1).filter(|&n| n != u64::MAX)
}

#[test]
fn private_signal_never_aliases_device_removal() {
    assert_eq!(next_signal(0), Some(1));
    assert_eq!(next_signal(u64::MAX - 2), Some(u64::MAX - 1));
    assert_eq!(next_signal(u64::MAX - 1), None);
    assert_eq!(next_signal(u64::MAX), None);
}

/// The thread that shows the pictures that wait, each at its time.
fn pacer(host: &'static Host) {
    crate::host::frame_thread();
    let mut presenting = held(&PRESENTING);
    loop {
        let due = presenting.as_ref().and_then(|p| p.waiting.front().map(|(at, _)| *at));
        presenting = match due {
            None => WAITING.wait(presenting).unwrap_or_else(|e| e.into_inner()),
            Some(at) => {
                let now = Instant::now();
                if at > now {
                    WAITING.wait_timeout(presenting, at - now).unwrap_or_else(|e| e.into_inner()).0
                } else {
                    if let Some(p) = presenting.as_mut()
                        && let Some((_, shown)) = p.waiting.pop_front()
                    {
                        let _zone = larp_tracy::zone!("frame generation: show a waiting picture");
                        let started = Instant::now();
                        p.show(host, shown);
                        crate::host::slow::FG_PACER.since(started);
                    }
                    presenting
                }
            }
        };
    }
}

/// Sample the existing layer-pacer counters at the frame trace cadence.
/// Diagnostics builds already consume them in report(). A Present call
/// need not reach the display. A resize can discard queued originals too.
#[cfg(not(feature = "diagnostics"))]
pub(crate) fn pacing_sample(elapsed: std::time::Duration, startup: bool) {
    write_pacing(elapsed, startup, [
        &GENERATED[Generator::Mvfg.index()], &GENERATED[Generator::Fsr.index()], &PRESENTED, &DROPPED,
        &GENERATED[Generator::Goosefg.index()],
    ]);
}

#[cfg(not(feature = "diagnostics"))]
fn write_pacing(elapsed: std::time::Duration, startup: bool, counters: [&AtomicU64; 5]) {
    let [mvfg, fsr, calls, discarded, goosefg] = counters.map(|v| v.swap(0, Relaxed));
    tracing::info!(target: "larp_gpu::samples",
        "Biggoose pacing v1 ms={} startup={} mvfg={} fsr={} calls={} discarded={} goosefg={}",
        elapsed.as_millis(), u8::from(startup), mvfg, fsr, calls, discarded, goosefg);
}

/// The report's line (diagnostics builds): what was counted since the last;
/// none for a stretch it was off all through.
#[cfg(feature = "diagnostics")]
pub(crate) fn report(frames: f64) {
    static LAST: Mutex<Option<Instant>> = Mutex::new(None);
    let seconds = held(&LAST).replace(Instant::now()).map_or(0.0, |last| last.elapsed().as_secs_f64());
    if generated_each() == 0 && TITLE_FRAMES.load(Relaxed) == 0 {
        return;
    }
    let take = |v: &AtomicU64| v.swap(0, Relaxed) as f64;
    let per_second = |v: f64| if seconds > 0.0 { v / seconds } else { 0.0 };
    let [dlss, fsr, mvfg, goosefg] = Generator::ALL.map(|g| g.index());
    for (index, name) in [(mvfg, "MVFG"), (goosefg, "GooseFG")] {
        let (generated, failed) = (take(&GENERATED[index]), take(&FAILED[index]));
        if generated + failed > 0.0 {
            tracing::debug!(generated_per_second = per_second(generated), failed, "{name} sample");
        }
    }
    let (presented, title) = (take(&PRESENTED), take(&TITLE_FRAMES));
    tracing::debug!(
        "  frame generation {}: per second {:.1} frames generated by DLSS and {:.1} by FSR, {:.1} presented by \
         it, {:.1} of the title's frames; per frame of the title {:.2} input copies, {:.2} presented as they are \
         for no submitted dispatch, {:.2} for no camera, {:.2} read back at once, {:.2} for fast motion, {:.2} failed with DLSS and \
         {:.2} with FSR (generation, feature or list), {:.2} resets, {:.2} of its own pictures shown late (the \
         next frame was there), {:.2} generated pictures let go; {} inputs of lists never submitted; since the \
         start {} layer contexts made, {} input copy pairs",
        match (running(), generated_each()) {
            (Some(generator), n) if n != 0 => format!("{} {}x", generator.name(), n + 1),
            _ => "off".to_owned(),
        },
        per_second(take(&GENERATED[dlss])),
        per_second(take(&GENERATED[fsr])),
        per_second(presented),
        per_second(title),
        take(&COPIED) / frames,
        take(&NO_INPUTS) / frames,
        take(&NO_CAMERA) / frames,
        take(&STEPPED_ASIDE) / frames,
        take(&FAST_FRAMES) / frames,
        take(&FAILED[dlss]) / frames,
        take(&FAILED[fsr]) / frames,
        take(&RESETS) / frames,
        take(&LATE) / frames,
        take(&DROPPED) / frames,
        UNSUBMITTED.swap(0, Relaxed),
        FEATURES.load(Relaxed),
        COPIES_MADE.load(Relaxed),
    );
}

#[cfg(test)]
mod tests {
    use super::{Arc, AtomicBool, COPY_SLOTS, CopySlot, continuous_interval, copy_slot, dlss_status, recent_presents};

    #[test]
    fn fg_deferred_release_requires_present_and_fence_completion() {
        assert!(!super::side_drained(18, 17, 0));
        assert!(!super::side_drained(18, 18, 1));
        assert!(!super::side_drained(18, u64::MAX, 0));
        assert!(super::side_drained(18, 18, 0));
        assert!(super::side_drained(0, 0, 0));
    }

    #[test]
    fn fg_idle_inputs_retry_after_recording_and_present_release() {
        use std::sync::atomic::Ordering::Relaxed;
        let recorded = Arc::new(1u8);
        let presenting = Arc::new(2u8);
        let list = Arc::downgrade(&recorded);
        let display = Arc::downgrade(&presenting);
        let slots = std::sync::Mutex::new(vec![recorded.clone(), presenting.clone(), Arc::new(3)]);
        let dirty = AtomicBool::new(true);
        let allocating = slots.lock().unwrap();
        super::trim_input_pool(&slots, &dirty);
        assert_eq!(allocating.len(), 3);
        drop(allocating);
        super::trim_input_pool(&slots, &dirty);
        assert_eq!(slots.lock().unwrap().len(), 2);
        drop(recorded);
        super::trim_input_pool(&slots, &dirty);
        assert!(list.upgrade().is_none());
        assert!(display.upgrade().is_some());
        assert!(dirty.load(Relaxed));
        drop(presenting);
        super::trim_input_pool(&slots, &dirty);
        assert!(slots.lock().unwrap().is_empty());
        assert!(display.upgrade().is_none());
        assert!(!dirty.load(Relaxed));
    }

    #[test]
    fn pacer_startup_is_cached_including_failure() {
        for result in [Ok(()), Err("no gameplay host"), Err("OS spawn error")] {
            let slot = std::sync::OnceLock::new();
            assert_eq!(super::start_worker(&slot, || result.map_err(str::to_owned)), result);
            assert_eq!(super::start_worker(&slot, || panic!()), result);
        }
    }

    #[test]
    fn pacer_anchors_two_to_six_times_to_the_first_present_entry() {
        use super::{Duration, Instant, Show, Shown, VecDeque};
        let us = Duration::from_micros;
        let arrival = Instant::now();
        for period in [33_334, 25_000, 16_668] {
            for prep in [0, 6_000, 9_000] {
                let entered = arrival + us(prep);
                let first = Show::Called { entered, hr: 0 };
                for each in 1..=5 {
                    let step = us(period) / (each + 1u32);
                    let mut waiting = VecDeque::new();
                    assert!(first.queue_following(&mut waiting, us(period), each));
                    for k in 1..=each {
                        let (due, picture) = waiting.pop_front().unwrap();
                        assert_eq!(due - arrival, us(prep) + step * k);
                        assert!(picture == if k == each { Shown::Kept } else { Shown::Generated(k as usize) });
                        // A blocking Present already paid part or all of this wait.
                        for block in [Duration::ZERO, step / 2, step + us(2_000)] {
                            assert_eq!(due.saturating_duration_since(entered + block), (step * k).saturating_sub(block));
                        }
                    }
                    assert!(waiting.is_empty());
                }
            }
        }
    }

    #[test]
    fn pacer_rejects_failed_or_occluded_sequences_without_a_duplicate_present() {
        use super::{Duration, Instant, Show, VecDeque};
        let mut waiting = VecDeque::new();
        for hr in [-1, 0x087A0001] {
            let first = Show::Called { entered: Instant::now(), hr };
            assert!(first.called());
            assert!(!first.queue_following(&mut waiting, Duration::from_millis(20), 1));
        }
        assert!(!Show::NotSubmitted.called());
        assert!(!Show::NotSubmitted.queue_following(&mut waiting, Duration::from_millis(20), 5));
        assert!(waiting.is_empty());
    }

    #[test]
    fn goosefg_backpressure_recovers_as_soon_as_the_queue_drains() {
        use std::time::Duration;
        let defer = |pending, ms| super::goose_defer(pending, Duration::from_millis(ms));
        for in_flight in 0..=6 {
            assert!(!defer(in_flight, 16));
        }
        assert!(!defer(5, 55));
        assert!(defer(6, 50));
        assert!(defer(9, 0));
        assert!(defer(0, 2100));
        assert!(!defer(2, 0));
    }

    #[test]
    fn goosefg_does_not_spread_a_multi_second_hitch_over_the_next_frames() {
        use std::time::Duration;
        let ms = Duration::from_millis;
        let mut interval = ms(20);
        for step in [20, 150, 2400, 20] {
            interval = super::pacing_interval(interval, ms(step), true);
            assert_eq!(interval / 2, ms(10));
        }
        assert_eq!(super::pacing_interval(interval, ms(40), true), ms(30));
        assert_eq!(super::pacing_interval(interval, ms(2400), false), ms(60));
    }

    #[test]
    fn dlss_recovery_ignores_transitions_but_keeps_real_stalls_and_query_failures() {
        use super::missed_generation;
        let single = Some((0, 1, 5));
        let skip = AtomicBool::new(false);
        for (reset, expected) in [(false, true), (true, false), (false, false), (false, true)] {
            assert_eq!(missed_generation(continuous_interval(&skip, reset), true, single), expected);
        }
        assert!(!missed_generation(true, false, single));
        assert!(!missed_generation(true, true, Some((0, 2, 5))));
        assert!(missed_generation(true, true, Some((1, 0, 5))));
        assert!(!missed_generation(false, true, single));
        assert!(missed_generation(false, true, None));
        assert!(missed_generation(true, true, None));
        assert!(!missed_generation(true, false, None));
    }

    #[cfg(not(feature = "diagnostics"))]
    #[test]
    fn pacing_sample_drains_only_its_window() {
        use super::{AtomicU64, Relaxed, write_pacing};
        let counts = [410, 2, 551, 8, 61, 1].map(AtomicU64::new);
        let window = [&counts[0], &counts[1], &counts[2], &counts[3], &counts[4]];
        write_pacing(std::time::Duration::from_secs(5), false, window);
        assert_eq!(counts.each_ref().map(|n| n.load(Relaxed)), [0, 0, 0, 0, 0, 1]);
        counts[2].fetch_add(3, Relaxed);
        write_pacing(std::time::Duration::from_secs(6), true, window);
        assert_eq!(counts.each_ref().map(|n| n.load(Relaxed)), [0, 0, 0, 0, 0, 1]);
    }

    #[test]
    fn amd_fsr_startup_defers_once_and_survives_cuts_stalls_and_resizes() {
        use super::{Duration, FsrStartup, Generator, Made};
        let wanted = Made {
            generator: Generator::Fsr, picture: (2560, 1440, 28), render: [1712, 960], flags: 8, mvfg_guides: None,
        };
        let frame = Duration::from_millis(33);
        for first in [frame, Duration::from_millis(711)] {
            let mut startup = FsrStartup::default();
            assert!(!startup.ready(wanted, true, first));
            assert!(startup.ready(wanted, false, frame));
            assert_eq!(startup.deferred, 1);
        }
        for (next, cut, step) in [
            (wanted, true, frame),
            (wanted, false, Duration::from_millis(501)),
            (Made { render: [1280, 720], ..wanted }, false, frame),
            (Made { picture: (1920, 1080, 28), ..wanted }, false, frame),
            (Made { flags: 10, ..wanted }, false, frame),
        ] {
            let mut startup = FsrStartup::default();
            assert!(!startup.ready(wanted, false, frame));
            assert!(!startup.ready(next, cut, step));
            assert!(startup.ready(next, false, frame));
        }
        let mut startup = FsrStartup::default();
        for _ in 0..3 {
            assert!(!startup.ready(wanted, false, frame));
            startup.previous = None; // missing guide or camera between usable frames
        }
        assert!(startup.ready(wanted, true, frame));
        assert_eq!(startup.deferred, 3);
    }

    #[test]
    fn amd_fsr_requires_valid_motion_coverage_before_interpolating_again() {
        use super::{D3D12_RESOURCE_DESC, fsr_guides_fit};
        let render = [1280, 720];
        let picture = [2560, 1440];
        let texture = |[w, h]: [u32; 2]| D3D12_RESOURCE_DESC {
            Width: u64::from(w), Height: h, ..Default::default()
        };
        let guides = [texture(render), texture([2560, 1472])];
        let fits = |active, pair| fsr_guides_fit(picture, render, active, true, &pair);
        assert!(fits(picture, guides));
        assert!(!fits(render, guides)); // valid allocation, stale active rectangle
        for clipped in [[2559, 1440], [2560, 1439], render] {
            assert!(!fits(picture, [texture(render), texture(clipped)]));
            assert!(!fits(clipped, guides));
        }
        assert!(!fits(picture, [texture([1280, 719]), texture(picture)]));
        assert!(fsr_guides_fit(picture, render, render, false, &[texture(render); 2]));
        assert!(!fsr_guides_fit(render, picture, picture, false, &[texture(picture); 2]));
        assert!(fits(picture, guides));
    }

    #[test]
    fn goosefg_checks_both_active_areas_independently() {
        use super::{D3D12_RESOURCE_DESC, goose_guides_fit};
        let depth = D3D12_RESOURCE_DESC { Width: 1280, Height: 736, ..Default::default() };
        let motion = D3D12_RESOURCE_DESC { Width: 1920, Height: 1080, ..Default::default() };
        let fits = |r, m| goose_guides_fit(r, m, &[depth, motion]);
        assert!(fits([1280, 720], [1920, 1080]));
        assert!(fits([960, 540], [1280, 720]));
        assert!(!fits([1281, 720], [1920, 1080]));
        assert!(!fits([1280, 720], [1920, 1081]));
        assert!(!fits([0, 720], [1920, 1080]));
        assert!(!fits([1280, 720], [1920, 0]));
    }

    #[test]
    fn mvfg_history_tracks_both_guide_allocations_without_changing_fsr_keys() {
        use super::{D3D12_RESOURCE_DESC, Generator::{Fsr, Goosefg, Mvfg}, Made};
        use windows::Win32::Graphics::Dxgi::Common::{DXGI_FORMAT_R32_FLOAT, DXGI_FORMAT_R16G16_FLOAT};
        let depth = D3D12_RESOURCE_DESC {
            Width: 960, Height: 540, Format: DXGI_FORMAT_R32_FLOAT, MipLevels: 1, ..Default::default()
        };
        let motion = D3D12_RESOURCE_DESC { Width: 1920, Height: 1080, Format: DXGI_FORMAT_R16G16_FLOAT, ..depth };
        let pair = [depth, motion];
        let key = |g, guides: &[D3D12_RESOURCE_DESC; 2]| {
            Made::for_dispatch(g, (1920, 1080, 28), [960, 540], [1920, 1080], 1, guides)
        };
        let original = key(Mvfg, &pair);
        let goose = key(Goosefg, &pair);
        // Switching 2x backends changes the context key even if the
        // upscaler, output and pooled textures are all unchanged.
        assert_ne!(goose, original);
        assert_ne!(goose, key(Fsr, &pair));
        assert_eq!(goose.render, [1920, 1080]);
        let smaller = |g| Made::for_dispatch(g, (1920, 1080, 28), [832, 468], [1664, 936], 1, &pair);
        assert_eq!(goose, smaller(Goosefg));
        assert_ne!(original, smaller(Mvfg));
        assert_ne!(key(Fsr, &pair), smaller(Fsr));
        assert_eq!(original, key(Mvfg, &[depth, motion]));
        assert_eq!(original.render, [1920, 1080]);
        assert_eq!(key(Fsr, &pair).render, [960, 540]);
        for alternate in [
            [D3D12_RESOURCE_DESC { Width: 1024, ..depth }, motion],
            [depth, D3D12_RESOURCE_DESC { Height: 576, ..motion }],
            [depth, depth],
            [motion, motion],
            [D3D12_RESOURCE_DESC { MipLevels: 2, ..depth }, motion],
        ] {
            assert_ne!(original, key(Mvfg, &alternate));
            assert_ne!(goose, key(Goosefg, &alternate));
            assert_eq!(key(Fsr, &pair), key(Fsr, &alternate));
        }
    }

    #[test]
    fn provider_limits_are_independent() {
        use super::{most_for, Generator::*};
        assert_eq!(super::choose(5), Goosefg);
        assert_eq!(super::choose(4), Mvfg);
        assert_ne!(Goosefg.index(), Mvfg.index());
        assert_eq!(most_for(Goosefg, 5, 5), 1);
        assert_eq!(most_for(Goosefg, 0, 5), 0);
        assert_eq!(most_for(Mvfg, 5, 0), 5);
        assert_eq!(most_for(Fsr, 1, 5), 1);
        assert_eq!(most_for(Dlss, 1, 0), 1);
        assert_eq!(most_for(Dlss, 1, 9), 5);
    }

    #[test]
    fn guide_copy_brackets_queue_specific_srvs_on_the_recording_list() {
        use crate::barriers::{ACCESS_SHADER_RESOURCE, holds, resolve_subresource_layout};
        let shape = [2, 2, 2];
        let entries = [([1, 0, 0, 0, 0, 0], 21), ([7, 0, 0, 0, 0, 0], 27)];
        let mut changes = Vec::new();
        super::guide_transitions(
            shape,
            |i| resolve_subresource_layout(shape, if i < 4 { 19 } else { 25 }, entries, i),
            |sub, layout| changes.push((sub[0], layout)),
        ).unwrap();
        assert_eq!(changes, [(1, 21), (7, 27)]);
        assert!(changes.iter().all(|&(_, layout)| holds(layout, ACCESS_SHADER_RESOURCE)));
    }

    #[test]
    fn goosefg_skips_a_single_midpoint_after_cuts_or_missing_history() {
        use super::{Duration, View, goose_cut};
        let identity = [[1.0, 0.0, 0.0, 0.0], [0.0, 1.0, 0.0, 0.0], [0.0, 0.0, 1.0, 0.0], [0.0, 0.0, 0.0, 1.0]];
        let steady = View {
            to_world: identity, from_world: identity, to_clip: identity, from_clip: identity,
            near: 0.1, far: 100.0, fov: 1.0, aspect: 1.0,
        };
        let short = Duration::from_millis(40);
        assert!(goose_cut(None, &steady, short));
        assert!(!goose_cut(Some(&steady), &steady, short));
        assert!(goose_cut(Some(&steady), &steady, Duration::from_millis(150)));
        let mut pan = steady;
        pan.to_world[3][0] = 2.5;
        assert!(!goose_cut(Some(&steady), &pan, short));
        let mut jump = pan;
        jump.to_world[3][0] = 35.0;
        let mut turn = steady;
        turn.to_world[2] = [-1.0, 0.0, 0.0, 0.0];
        turn.to_world[0] = [0.0, 0.0, 1.0, 0.0];
        let mut roll = steady;
        roll.to_world[0] = [0.0, -1.0, 0.0, 0.0];
        roll.to_world[1] = [1.0, 0.0, 0.0, 0.0];
        for cut in [jump, turn, roll, View { fov: 1.2, ..steady }, View { aspect: 1.8, ..steady }] {
            assert!(goose_cut(Some(&steady), &cut, short));
            assert!(!goose_cut(Some(&cut), &cut, short));
        }
    }

    #[test]
    fn frame_history_ignores_the_old_camera_on_reset_then_resumes_motion() {
        use super::View;
        let translation = |x| [[1.0, 0.0, 0.0, 0.0], [0.0, 1.0, 0.0, 0.0], [0.0, 0.0, 1.0, 0.0], [x, 0.0, 0.0, 1.0]];
        let camera = |x: f64| View {
            to_world: translation(x),
            from_world: translation(-x),
            to_clip: translation(0.0),
            from_clip: translation(0.0),
            near: 0.1,
            far: 100.0,
            fov: 1.0,
            aspect: 1.0,
        };
        let mut constants = crate::streamline::Constants::default();
        let mut earlier = None;
        for (x, requested, expected_reset, motion) in [
            (2.0, false, true, 0.0),
            (5.0, false, false, 3.0),
            (90.0, true, true, 0.0),
            (91.0, false, false, 1.0),
        ] {
            let current = camera(x);
            assert_eq!(current.set_history(&mut constants, earlier.as_ref(), requested), expected_reset);
            assert_eq!(constants.reset, u8::from(expected_reset));
            assert_eq!(constants.clip_to_prev_clip, super::single(&translation(motion)));
            assert_eq!(constants.prev_clip_to_clip, super::single(&translation(-motion)));
            earlier = Some(current);
        }
    }

    #[test]
    fn nr_preserves_warp_only_inputs_and_explicit_misses() {
        for value in [Some(7), None] {
            let mut slot = Some(value);
            assert_eq!(super::read_nr(&mut slot, true, |i| Some(*i)), value);
            assert_eq!(slot, Some(value));
            assert_eq!(super::read_nr(&mut slot, false, |i| Some(*i)), value);
            assert_eq!(slot, None);
            assert_eq!(super::read_nr(&mut slot, false, |i| Some(*i)), None);
        }
    }

    #[test]
    fn distortion_field_and_warped_picture_are_paired() {
        use crate::framewarp::WarpPath::{FrameGeneration, RotationField};
        for recorded in [false, true] {
            assert!(!super::use_warped_picture(None, true, recorded));
            assert!(!super::use_warped_picture(Some(RotationField), false, recorded));
            assert!(!super::use_warped_picture(Some(FrameGeneration), false, recorded));
            assert!(super::use_warped_picture(Some(FrameGeneration), true, recorded));
            assert_eq!(super::use_warped_picture(Some(RotationField), true, recorded), recorded);
        }
    }

    #[test]
    fn dlss_support_status_fits_f10_and_preserves_other_failures() {
        // settings/menu.rs reserves one column at each edge of its 76-column panel.
        for code in [2, 3, 4, 6, 7, 42, i32::MIN, i32::MAX] {
            let why = format!("DLSS: {}", crate::streamline::support_error(code));
            let text = super::unavailable_status(&why);
            assert!(text.starts_with(&format!("DLSS error {code} - ")));
            assert!(text.chars().count() <= 74, "{text}");
            assert!(super::unavailable_status(&format!("{why}; FSR: missing")).ends_with("; FSR: missing."));
        }
        for why in ["FSR: missing", "DLSS: no camera", "DLSS: no camera; FSR: missing"] {
            assert_eq!(super::unavailable_status(why), format!("Not there: {why}."));
        }
    }

    #[test]
    fn abandoned_recording_cannot_clear_or_replay_inputs_after_pointer_reuse() {
        use super::{This, discard_pending, record_pending, submit_pending};
        let ids = [0u32; 2];
        let [a, b]: [This; 2] = ids.each_ref().map(|id| std::ptr::from_ref(id).cast());
        for stale in [None, Some("discarded")] {
            let mut pending = Vec::new();
            record_pending(&mut pending, a as usize, stale);
            record_pending(&mut pending, b as usize, Some("valid"));
            discard_pending(&mut pending, a as usize);
            let mut seen = Vec::new();
            submit_pending(&mut pending, &[b, a], |input| seen.push(input));
            assert_eq!(seen, [Some("valid")]);
        }
    }

    #[test]
    fn frame_history_recovers_after_a_missed_copy_with_one_reset() {
        use super::{This, carry_reset, discard_pending, record_pending, submit_pending};

        let ids = [0u32; 2];
        let [a, b]: [This; 2] = ids.each_ref().map(|id| std::ptr::from_ref(id).cast());
        // The bool represents the input's reset flag, without GPU resources.
        let mut pending = Vec::new();
        let record = |p: &mut Vec<(usize, Option<bool>)>, list: This, mut next: Option<bool>| {
            let key = list as usize;
            let prior = p.iter_mut().find(|(k, _)| *k == key).map(|(_, input)| input);
            carry_reset(prior, &mut next, |flag| flag);
            record_pending(p, key, next);
        };
        let present = |p: &mut Vec<(usize, Option<bool>)>, lists: &[This]| {
            let mut submitted: Option<Option<bool>> = None;
            for list in lists {
                submit_pending(p, std::slice::from_ref(list), |mut input| {
                    carry_reset(submitted.as_mut(), &mut input, |flag| flag);
                    submitted = Some(input);
                });
            }
            submitted.flatten()
        };
        for previous in [None, Some(true), Some(false)] {
            for same in [true, false] {
                record(&mut pending, a, previous);
                record(&mut pending, if same { a } else { b }, Some(false));
                assert_eq!(present(&mut pending, &[a, b]), Some(previous.unwrap_or(true)));
                record(&mut pending, b, Some(false));
                assert_eq!(present(&mut pending, &[b]), Some(false));
            }
        }
        record(&mut pending, a, None);
        discard_pending(&mut pending, a as usize);
        record(&mut pending, a, Some(false));
        assert_eq!(present(&mut pending, &[a]), Some(false));
        record(&mut pending, a, Some(true));
        record(&mut pending, b, None);
        assert_eq!(present(&mut pending, &[a, b]), None);
        let others = [0u32; COPY_SLOTS];
        record(&mut pending, a, None);
        for id in &others {
            record(&mut pending, std::ptr::from_ref(id).cast(), Some(false));
        }
        record(&mut pending, b, Some(false));
        assert_eq!(present(&mut pending, &[a, b]), Some(true));
        assert_eq!(pending.len(), COPY_SLOTS);
        record(&mut pending, a, None);
        record(&mut pending, b, Some(false));
        assert_eq!(present(&mut pending, &[b, a]), None);
    }

    #[test]
    fn missed_upscale_invalidates_only_the_matching_submission() {
        use super::{This, record_pending, submit_pending};

        // Only addresses are compared. No command list or GPU resources are needed.
        let ids = [0u32; 3];
        let [a, b, unrelated]: [This; 3] = ids.each_ref().map(|id| std::ptr::from_ref(id).cast());
        let mut pending = Vec::new();
        let mut submitted = Some("previous");
        record_pending(&mut pending, a as usize, Some("stale"));
        record_pending(&mut pending, b as usize, Some("other"));
        record_pending(&mut pending, a as usize, None);
        submit_pending(&mut pending, &[unrelated], |input| submitted = input);
        assert_eq!(submitted, Some("previous"));
        submit_pending(&mut pending, &[b], |input| submitted = input);
        assert_eq!(submitted, Some("other"));
        submit_pending(&mut pending, &[a], |input| submitted = input);
        assert_eq!(submitted, None);
        assert!(pending.is_empty());

        // A later success on the same list supersedes a miss. Submission order wins.
        record_pending(&mut pending, a as usize, None);
        record_pending(&mut pending, a as usize, Some("recovered"));
        record_pending(&mut pending, b as usize, None);
        let mut events = Vec::new();
        submit_pending(&mut pending, &[b, a, b], |input| events.push(input));
        assert_eq!(events, [None, Some("recovered")]);
        assert!(pending.is_empty());
    }

    #[test]
    fn dlss_status_separates_configured_and_reported_frames() {
        assert_eq!(dlss_status(3, 1, None), "DLSS: taken at the title's next present. 4x requested, cap 2x.");
        let mut seen = 0;
        assert!(dlss_status(1, 3, Some(seen)).contains("waiting for samples"));
        // A reported 1 stays 1 even during F9's five-present grace period.
        for _ in 0..5 {
            seen = recent_presents(seen, true, Some((0, 1, 1)));
        }
        assert_eq!(dlss_status(1, 3, Some(seen)), "DLSS 2x configured, recent average 1.0x.");
        assert_eq!(
            dlss_status(3, 1, Some(seen)),
            "DLSS 2x configured, recent average 1.0x. 4x requested, cap 2x."
        );
        for _ in 0..4 {
            seen = recent_presents(seen, true, Some((0, 2, 1)));
        }
        assert!(dlss_status(1, 3, Some(seen)).ends_with("1.5x."));
        for _ in 0..4 {
            seen = recent_presents(seen, true, Some((0, 2, 1)));
        }
        assert!(dlss_status(1, 3, Some(seen)).ends_with("2.0x."));
    }

    #[test]
    fn reset_present_is_discarded_when_its_count_arrives() {
        let skip = AtomicBool::new(false);
        let mut history = 0;
        for (reset, count, expected) in [(false, 3, 3), (true, 3, 0), (false, 1, 0), (false, 3, 3)] {
            history = recent_presents(history, continuous_interval(&skip, reset), Some((0, count, 3)));
            assert_eq!(history, expected);
        }
    }

    #[test]
    fn dlss_status_discards_stale_and_unavailable_counts() {
        let prior = recent_presents(0, true, Some((0, 4, 3)));
        assert!(dlss_status(3, 3, Some(prior)).ends_with("4.0x."));
        assert_eq!(recent_presents(prior, false, Some((0, 4, 3))), 0);
        for invalid in [None, Some((1, 2, 1)), Some((0, 0, 1)), Some((0, u32::MAX, 1))] {
            assert_eq!(recent_presents(prior, true, invalid), 0);
        }
    }

    #[test]
    fn input_copy_pool_uses_only_idle_slots() {
        let pool: Vec<_> = (0..COPY_SLOTS).map(Arc::new).collect();
        let mut in_flight = pool.clone();
        assert_eq!(copy_slot(&pool[..COPY_SLOTS - 1], |_| true), Some(CopySlot::New));
        assert_eq!(copy_slot(&pool, |_| true), None);

        let last = COPY_SLOTS - 1;
        in_flight.pop();
        assert_eq!(copy_slot(&pool, |&key| key == last), Some(CopySlot::Reuse(last)));
        assert_eq!(copy_slot(&pool, |&key| key == 0), Some(CopySlot::Replace(last)));
    }
}
