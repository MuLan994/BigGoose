//! D3D12 frame storage, input binding and history for two independent interpolation kernels.
//! GooseFG uses goosefg.hlsl and one projection map for 2x interpolation.
//! The original MVFG path keeps its own shader, dilation, pyramid and tuning flags.
//!
//! MVFG generates one to five frames per original (2x to 6x) from motion and depth.
//!
//! Ported from the frame generator written for the PS5 version of the same title (`mvfg.hlsl` says where from). Its
//! rules were tuned there against real frames: B's texels are carried to the time being generated (the nearest wins a
//! place), the gaps that leaves get their motion from a pyramid fill checked against A's own motion, and each pixel of
//! the generated frame is taken from A and B where both see it, from the one that does where only one does, and from
//! the same place in both where the title's motion does not describe what is shown (shading that stays in place on
//! screen, text outside the interface plane).
//!
//! It is given what FSR's generation is given ([`Frame`]) and keeps the rest itself: the frame before's picture,
//! depth and motion vectors, copied at the end of each generation into textures of its own. The first frame after it
//! is made, or after a reset, has no frame before: the generated frames are the title's picture.
//!
//! The passes are recorded on [`crate::dlssfg`]'s list, with a root signature, pipelines and a shader-visible heap of
//! their own. GooseFG can compile its passes in advance on a worker. The first context otherwise
//! compiles them on demand (`crate::host::compile`, cs_5_1). A failure there makes no context,
//! and [`crate::dlssfg`] says why.
//!

use std::sync::atomic::{AtomicBool, AtomicU32, Ordering::{Acquire, Relaxed, Release}};
use std::sync::{Mutex, OnceLock};

use windows::Win32::Graphics::Direct3D12::*;
use windows::Win32::Graphics::Dxgi::Common::*;

use crate::host::transition;

const SOURCE: &str = include_str!("mvfg.hlsl");
const GOOSE_SOURCE: &str = include_str!("goosefg.hlsl");
const GOOSE_PASSES: usize = 3;

#[derive(Clone, Copy, PartialEq, Eq)]
enum Kernel {
    Mvfg,
    Goose,
}

impl Kernel {
    fn constants(self) -> u32 {
        match self {
            Self::Mvfg => std::mem::offset_of!(Constants, depth_b) as u32 / 4,
            Self::Goose => CONSTANTS,
        }
    }

    fn program(self) -> (&'static str, &'static str, usize) {
        match self {
            Self::Mvfg => ("MVFG", SOURCE, PASSES),
            Self::Goose => ("GooseFG", GOOSE_SOURCE, GOOSE_PASSES),
        }
    }
}

// A single R32 atomic holds both the priority and the *entire* source
// index. At the D3D12 texture limit there are still four priority bits.
fn owner_bits(render: [u32; 2]) -> Option<u32> {
    let pixels = render[0].checked_mul(render[1])?;
    if pixels == 0 || pixels > 1 << 28 {
        return None;
    }
    Some((u32::BITS - (pixels - 1).leading_zeros()).max(1))
}

/// The most frames generated to one of the title's.
pub(crate) const MOST: u32 = 5;

/// Pyramid levels below the render size (7 textures in all).
const LEVELS: usize = 6;

/// Each base frame owns a single ring slot. The common table holds
/// t0-t5, u0-u1 and seven pyramid levels u2-u8. The separate u9 table
/// points at one of the following output views, one per generated frame.
const COMMON: u32 = 15;
const TABLE: u32 = COMMON + MOST;
const SRVS: u32 = 6;

/// Tables in our heap, used as a ring: each lasts until its list has run.
const TABLES: u32 = 96;

/// The constants' 32-bit values (`Constants` in the shader).
const CONSTANTS: u32 = 20;

/// The passes, by the shader's PASS number.
const CLEAR: usize = 0;
const PREP: usize = 1;
const KEYS: usize = 2;
const SCATTER: usize = 3;
const DOWN: usize = 4;
const UP: usize = 5;
const RESOLVE: usize = 6;
const PASSES: usize = 7;

// The shader's flags.
const F_DEPTH_INVERTED: u32 = 1;
const F_HDR: u32 = 2;
const F_SHOW_B: u32 = 4;
// GooseFG only. Plain MVFG uses slot 6 as its u0 and keeps its own flags.
const F_COMPOSITE: u32 = 8;

/// The rules turned off for comparing, as the shader's flag bits: `LARP_MVFG_OFF`, names separated by commas
/// (nogap, noedge, noshade, nocore, noboth, nofringe), and `mvflip` for vectors that point the other way.
fn switches() -> u32 {
    static FLAGS: OnceLock<u32> = OnceLock::new();
    *FLAGS.get_or_init(|| {
        let Ok(list) = std::env::var("LARP_MVFG_OFF") else {
            return 0;
        };
        let mut flags = 0;
        for name in list.split(',').map(str::trim) {
            flags |= match name {
                "nogap" => 8,
                "noedge" => 16,
                "noshade" => 32,
                "nocore" => 64,
                "noboth" => 128,
                "mvflip" => 256,
                "nofringe" => 0x8000_0000,
                _ => 0,
            };
        }
        if flags != 0 {
            tracing::info!(
                flags = format_args!("{flags:#x}"),
                "MVFG frame generation: rules off by LARP_MVFG_OFF={list}"
            );
        }
        flags
    })
}

/// How much to tighten the visibility test that grows with motion, to fight ghost trails when the
/// camera turns fast or the car drives. `LARP_MVFG_GHOST` 0..=100 (default 0 keeps the tuning the
/// rules were made with). Higher makes the depth test stricter: fewer ghosts, at the cost of a
/// little disocclusion fill on fast approaches. Carried to the shader in `pad0`.
fn ghost_tightness() -> u32 {
    static VALUE: OnceLock<u32> = OnceLock::new();
    *VALUE.get_or_init(|| {
        let n = std::env::var("LARP_MVFG_GHOST")
            .ok()
            .and_then(|v| v.trim().parse::<u32>().ok())
            .unwrap_or(0)
            .min(100);
        if n != 0 {
            tracing::info!(
                ghost = n,
                "MVFG frame generation: LARP_MVFG_GHOST tightens fast-motion ghosting"
            );
        }
        n
    })
}

/// `Constants` in the shader.
#[repr(C)]
#[derive(Clone, Copy, Default)]
struct Constants {
    rsz: [u32; 2],
    rsz_a: [u32; 2],
    osz: [u32; 2],
    vscale: [f32; 2],
    vscale_a: [f32; 2],
    t: f32,
    level: u32,
    flags: u32,
    near: f32,
    far: f32,
    pad: u32,
    depth_b: [u32; 2],
    depth_a: [u32; 2],
}
const _: () = assert!(size_of::<Constants>() == CONSTANTS as usize * 4);

/// What one generation is given.
pub(crate) struct Frame<'a> {
    /// Our copies of the frame's depth and motion vectors, in the state of a shader's read outside the pixel stage.
    pub depth: &'a ID3D12Resource,
    pub vectors: &'a ID3D12Resource,
    /// The title's picture, in the same state; and the generated ones' textures, in the state of unordered access.
    /// Each is left as it was.
    pub picture: &'a ID3D12Resource,
    pub outputs: &'a [ID3D12Resource],
    pub size: [u32; 2],
    pub format: DXGI_FORMAT,
    /// The part of the depth and motion vectors in use, and the vectors' scale to its pixels.
    pub render: [u32; 2],
    pub vectors_scale: [f32; 2],
    /// The two plane distances, in the title's order.
    pub planes: [f32; 2],
    pub depth_inverted: bool,
    pub reset: bool,
}

/// The root signature, the pipelines and the heap, made once for the run.
struct Shared {
    root: ID3D12RootSignature,
    pipelines: Vec<ID3D12PipelineState>,
    views: ID3D12DescriptorHeap,
    cpu: usize,
    gpu: u64,
    step: u32,
    next: AtomicU32,
}

// SAFETY: D3D12 objects are free-threaded.
unsafe impl Send for Shared {}
// SAFETY: as above.
unsafe impl Sync for Shared {}

static GOOSE: OnceLock<Result<Shared, String>> = OnceLock::new();
// Claim the worker once. Its lifetime is distinct from the shader cache:
// if spawning fails there is no cached result and normal creation can proceed.
static GOOSE_WORKER: OnceLock<AtomicBool> = OnceLock::new();

struct Warmup<'a>(&'a AtomicBool);

impl<'a> Warmup<'a> {
    fn claim(slot: &'a OnceLock<AtomicBool>) -> Option<Self> {
        slot.set(AtomicBool::new(true)).ok()?;
        slot.get().map(Self)
    }
}

impl Drop for Warmup<'_> {
    fn drop(&mut self) {
        // Also runs if the thread closure is dropped before it starts or
        // unwinds during compilation. Never strand the presenter in warmup.
        self.0.store(false, Release);
    }
}

/// Compile the shared GooseFG program off the presentation path. No frame
/// resources, command lists, swap chain or queue submissions are involved.
pub(crate) fn warm_goose(device: &ID3D12Device) {
    if GOOSE.get().is_some() {
        return;
    }
    let Some(worker) = Warmup::claim(&GOOSE_WORKER) else { return };
    let device = device.clone();
    let started = std::thread::Builder::new().name("goosefg-compile".into()).spawn(move || {
        let _worker = worker;
        tracing::info!("GooseFG frame generation: preparing pipelines in the background");
        if let Err(error) = shared(&device, Kernel::Goose) {
            tracing::warn!(%error, "GooseFG frame generation: background preparation failed");
        }
    });
    if let Err(error) = started {
        tracing::warn!(%error, "GooseFG frame generation: no worker, preparing on first use");
    }
}

/// Never wait on an initializing OnceLock from the presentation thread.
pub(crate) fn goose_warming() -> bool {
    GOOSE_WORKER.get().is_some_and(|active| active.load(Acquire)) && GOOSE.get().is_none()
}

fn shared(device: &ID3D12Device, kernel: Kernel) -> Result<&'static Shared, String> {
    static SHARED: OnceLock<Result<Shared, String>> = OnceLock::new();
    let slot = match kernel {
        Kernel::Mvfg => &SHARED,
        Kernel::Goose => &GOOSE,
    };
    slot.get_or_init(|| Shared::new(device, kernel))
        .as_ref()
        .map_err(Clone::clone)
}

impl Shared {
    fn new(device: &ID3D12Device, kernel: Kernel) -> Result<Shared, String> {
        let (name, shader, passes) = kernel.program();
        let range = |kind, count, at, register| D3D12_DESCRIPTOR_RANGE {
            RangeType: kind,
            NumDescriptors: count,
            BaseShaderRegister: register,
            RegisterSpace: 0,
            OffsetInDescriptorsFromTableStart: at,
        };
        let ranges = [
            range(D3D12_DESCRIPTOR_RANGE_TYPE_SRV, SRVS + u32::from(kernel == Kernel::Goose), 0, 0),
            match kernel {
                Kernel::Mvfg => range(D3D12_DESCRIPTOR_RANGE_TYPE_UAV, COMMON - SRVS, SRVS, 0),
                // Only expose the owner map at u1. The unused MVFG slots
                // are deliberately not allocated or included in this table.
                Kernel::Goose => range(D3D12_DESCRIPTOR_RANGE_TYPE_UAV, 1, SRVS + 1, 1),
            },
        ];
        let output = [range(D3D12_DESCRIPTOR_RANGE_TYPE_UAV, 1, 0, 9)];
        let table = |ranges: &[D3D12_DESCRIPTOR_RANGE]| D3D12_ROOT_PARAMETER {
            ParameterType: D3D12_ROOT_PARAMETER_TYPE_DESCRIPTOR_TABLE,
            Anonymous: D3D12_ROOT_PARAMETER_0 {
                DescriptorTable: D3D12_ROOT_DESCRIPTOR_TABLE {
                    NumDescriptorRanges: ranges.len() as u32,
                    pDescriptorRanges: ranges.as_ptr(),
                },
            },
            ShaderVisibility: D3D12_SHADER_VISIBILITY_ALL,
        };
        let params = [crate::host::root_param_constants(0, kernel.constants()), table(&ranges), table(&output)];
        let sampler = D3D12_STATIC_SAMPLER_DESC {
            Filter: D3D12_FILTER_MIN_MAG_MIP_LINEAR,
            AddressU: D3D12_TEXTURE_ADDRESS_MODE_CLAMP,
            AddressV: D3D12_TEXTURE_ADDRESS_MODE_CLAMP,
            AddressW: D3D12_TEXTURE_ADDRESS_MODE_CLAMP,
            ComparisonFunc: D3D12_COMPARISON_FUNC_NEVER,
            MaxLOD: f32::MAX,
            ShaderRegister: 0,
            RegisterSpace: 0,
            ShaderVisibility: D3D12_SHADER_VISIBILITY_ALL,
            ..Default::default()
        };
        let desc = D3D12_ROOT_SIGNATURE_DESC {
            NumParameters: params.len() as u32,
            pParameters: params.as_ptr(),
            NumStaticSamplers: 1,
            pStaticSamplers: &sampler,
            Flags: D3D12_ROOT_SIGNATURE_FLAG_NONE,
        };
        let kind = D3D12_DESCRIPTOR_HEAP_TYPE_CBV_SRV_UAV;
        // SAFETY: the description points at the live parameters, ranges and sampler; the blob's bytes are used
        // before it is dropped; plain heap creation and queries.
        let (root, views) = unsafe {
            let mut blob: Option<windows::Win32::Graphics::Direct3D::ID3DBlob> = None;
            D3D12SerializeRootSignature(&desc, D3D_ROOT_SIGNATURE_VERSION_1, &mut blob, None)
                .map_err(|e| format!("its root signature ({e})"))?;
            let blob = blob.ok_or("its root signature (no blob)")?;
            let bytes = std::slice::from_raw_parts(
                blob.GetBufferPointer().cast::<u8>(),
                blob.GetBufferSize(),
            );
            let root: ID3D12RootSignature = device
                .CreateRootSignature(0, bytes)
                .map_err(|e| format!("its root signature ({e})"))?;
            let views: ID3D12DescriptorHeap = device
                .CreateDescriptorHeap(&D3D12_DESCRIPTOR_HEAP_DESC {
                    Type: kind,
                    NumDescriptors: TABLE * TABLES,
                    Flags: D3D12_DESCRIPTOR_HEAP_FLAG_SHADER_VISIBLE,
                    NodeMask: 0,
                })
                .map_err(|e| format!("its heap ({e})"))?;
            (root, views)
        };
        let started = std::time::Instant::now();
        let mut pipelines = Vec::with_capacity(passes);
        for pass in 0..passes {
            let source = format!("#define PASS {pass}\n{shader}");
            let code = crate::host::compile(
                &source,
                windows::core::s!("main"),
                windows::core::s!("cs_5_1"),
            )
            .map_err(|e| format!("its pass {pass} did not compile ({e})"))?;
            // SAFETY: the description points at the live code and root signature through the call.
            let pso = unsafe {
                device.CreateComputePipelineState(&D3D12_COMPUTE_PIPELINE_STATE_DESC {
                    pRootSignature: std::mem::transmute_copy(&root),
                    CS: D3D12_SHADER_BYTECODE {
                        pShaderBytecode: code.as_ptr().cast(),
                        BytecodeLength: code.len(),
                    },
                    ..Default::default()
                })
            }
            .map_err(|e| format!("its pass {pass}'s pipeline ({e})"))?;
            pipelines.push(pso);
        }
        tracing::info!(
            ms = started.elapsed().as_millis() as u64,
            "{name} frame generation: {passes} passes compiled"
        );
        // SAFETY: plain queries of a live heap and device.
        unsafe {
            Ok(Shared {
                cpu: views.GetCPUDescriptorHandleForHeapStart().ptr,
                gpu: views.GetGPUDescriptorHandleForHeapStart().ptr,
                step: device.GetDescriptorHandleIncrementSize(kind),
                views,
                root,
                pipelines,
                next: AtomicU32::new(0),
            })
        }
    }
}

/// The frame before: our copies of its picture, depth and motion vectors, the part of the latter in use and their
/// scale; `valid` once a generation has copied them.
struct History {
    depth_area: [u32; 2],
    picture: ID3D12Resource,
    depth: Option<ID3D12Resource>,
    vectors: Option<ID3D12Resource>,
    render: [u32; 2],
    vectors_scale: [f32; 2],
    // A reset seeds a valid picture and depth, but its motion still points
    // across the discontinuity. Keep that interval invalid for one more pair.
    motion_ms: Option<f32>,
    valid: bool,
}

pub(crate) fn goose_stalled(frame_ms: f32) -> bool {
    frame_ms.is_finite() && frame_ms >= 150.0
}

/// A's vectors point to A-1. To extrapolate them to B's interval at constant
/// velocity, multiply by dt(B)/dt(A). B's measured B-to-A vectors are untouched.
/// A large cadence change makes the prediction unreliable. Discard the prior
/// instead of clamping it to an arbitrary displacement.
fn goose_motion(previous_ms: Option<f32>, frame_ms: f32, reset: bool) -> (f32, Option<f32>) {
    if reset || !(1.0..150.0).contains(&frame_ms) {
        return (0.0, None);
    }
    let ratio = previous_ms
        .map(|previous| frame_ms / previous)
        .filter(|r| (0.5..=2.0).contains(r))
        .unwrap_or(0.0);
    (ratio, Some(frame_ms))
}

/// A frame generation context: for pictures of one size and format, and inputs of one render size at most.
pub(crate) struct Context {
    kernel: Kernel,
    program: &'static Shared,
    size: [u32; 2],
    format: DXGI_FORMAT,
    render: [u32; 2],
    dilated: Option<ID3D12Resource>,
    keys: ID3D12Resource,
    levels: Vec<ID3D12Resource>,
    level_size: Vec<[u32; 2]>,
    history: Mutex<History>,
    /// The card memory it took, in bytes.
    pub(crate) memory: u64,
}

// SAFETY: D3D12 objects are free-threaded; the history is behind its lock.
unsafe impl Send for Context {}
// SAFETY: as above.
unsafe impl Sync for Context {}

fn heap_default() -> D3D12_HEAP_PROPERTIES {
    D3D12_HEAP_PROPERTIES {
        Type: D3D12_HEAP_TYPE_DEFAULT,
        ..Default::default()
    }
}

fn make_resource(
    desc: &D3D12_RESOURCE_DESC,
    state: D3D12_RESOURCE_STATES,
    what: &str,
) -> Result<ID3D12Resource, String> {
    let host = crate::host::host().ok_or("no host device")?;
    let heap = heap_default();
    let mut made: Option<ID3D12Resource> = None;
    // SAFETY: plain creation of a resource.
    unsafe {
        host.device.CreateCommittedResource(
            &heap,
            D3D12_HEAP_FLAG_NONE,
            desc,
            state,
            None,
            &mut made,
        )
    }
    .map_err(|e| format!("{what} could not be made ({e})"))?;
    let made = made.ok_or_else(|| format!("{what} could not be made"))?;
    crate::hostmem::committed(crate::hostmem::Pool::FrameGen, &heap, &made);
    Ok(made)
}

fn texture_desc(
    size: [u32; 2],
    format: DXGI_FORMAT,
    flags: D3D12_RESOURCE_FLAGS,
) -> D3D12_RESOURCE_DESC {
    D3D12_RESOURCE_DESC {
        Dimension: D3D12_RESOURCE_DIMENSION_TEXTURE2D,
        Width: u64::from(size[0].max(1)),
        Height: size[1].max(1),
        DepthOrArraySize: 1,
        MipLevels: 1,
        Format: format,
        SampleDesc: DXGI_SAMPLE_DESC {
            Count: 1,
            Quality: 0,
        },
        Flags: flags,
        ..Default::default()
    }
}

/// The state our history copies rest in: a shader's read outside the pixel stage, as the inputs.
const HISTORY_REST: D3D12_RESOURCE_STATES = D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE;

/// A format a shader can read a texture of `format` through: depth formats and typeless ones by their data.
fn read_format(format: DXGI_FORMAT) -> DXGI_FORMAT {
    match format {
        DXGI_FORMAT_D32_FLOAT | DXGI_FORMAT_R32_TYPELESS => DXGI_FORMAT_R32_FLOAT,
        DXGI_FORMAT_D32_FLOAT_S8X24_UINT | DXGI_FORMAT_R32G8X24_TYPELESS => {
            DXGI_FORMAT_R32_FLOAT_X8X24_TYPELESS
        }
        DXGI_FORMAT_D24_UNORM_S8_UINT | DXGI_FORMAT_R24G8_TYPELESS => {
            DXGI_FORMAT_R24_UNORM_X8_TYPELESS
        }
        DXGI_FORMAT_D16_UNORM | DXGI_FORMAT_R16_TYPELESS => DXGI_FORMAT_R16_UNORM,
        DXGI_FORMAT_R16G16_TYPELESS => DXGI_FORMAT_R16G16_FLOAT,
        DXGI_FORMAT_R32G32_TYPELESS => DXGI_FORMAT_R32G32_FLOAT,
        DXGI_FORMAT_R16G16B16A16_TYPELESS => DXGI_FORMAT_R16G16B16A16_FLOAT,
        DXGI_FORMAT_R8G8B8A8_TYPELESS => DXGI_FORMAT_R8G8B8A8_UNORM,
        DXGI_FORMAT_B8G8R8A8_TYPELESS => DXGI_FORMAT_B8G8R8A8_UNORM,
        DXGI_FORMAT_R10G10B10A2_TYPELESS => DXGI_FORMAT_R10G10B10A2_UNORM,
        other => other,
    }
}

/// A format the generated pictures can be written through (no sRGB storage).
fn write_format(format: DXGI_FORMAT) -> DXGI_FORMAT {
    match read_format(format) {
        DXGI_FORMAT_R8G8B8A8_UNORM_SRGB => DXGI_FORMAT_R8G8B8A8_UNORM,
        DXGI_FORMAT_B8G8R8A8_UNORM_SRGB => DXGI_FORMAT_B8G8R8A8_UNORM,
        other => other,
    }
}

impl Context {
    /// A context for pictures of `size` and `format`, from inputs of `render` at most.
    pub(crate) fn make(
        size: [u32; 2],
        format: DXGI_FORMAT,
        render: [u32; 2],
    ) -> Result<Context, String> {
        Self::make_kernel(size, format, render, Kernel::Mvfg)
    }

    pub(crate) fn make_goose(size: [u32; 2], format: DXGI_FORMAT, render: [u32; 2]) -> Result<Context, String> {
        Self::make_kernel(size, format, render, Kernel::Goose)
    }

    fn make_kernel(size: [u32; 2], format: DXGI_FORMAT, render: [u32; 2], kernel: Kernel) -> Result<Context, String> {
        if kernel == Kernel::Goose && (owner_bits(render).is_none() || size.contains(&0)) {
            return Err("Invalid GooseFG guide or output dimensions".into());
        }
        let host = crate::host::host().ok_or("no host device")?;
        let program = shared(&host.device, kernel)?;
        let uav = D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS;
        let state = D3D12_RESOURCE_STATE_UNORDERED_ACCESS;
        let dilated = (kernel == Kernel::Mvfg).then(|| make_resource(
            &texture_desc(render, DXGI_FORMAT_R16G16B16A16_FLOAT, uav),
            state,
            "the dilated motion",
        )).transpose()?;
        let elements = u64::from(render[0].max(1)) * u64::from(render[1].max(1));
        let keys_desc = D3D12_RESOURCE_DESC {
            Dimension: D3D12_RESOURCE_DIMENSION_BUFFER,
            Width: elements * 4,
            Height: 1,
            DepthOrArraySize: 1,
            MipLevels: 1,
            Format: DXGI_FORMAT_UNKNOWN,
            SampleDesc: DXGI_SAMPLE_DESC {
                Count: 1,
                Quality: 0,
            },
            Layout: D3D12_TEXTURE_LAYOUT_ROW_MAJOR,
            Flags: uav,
            ..Default::default()
        };
        let keys = make_resource(&keys_desc, state, "the scatter keys")?;
        let layers = if kernel == Kernel::Mvfg { LEVELS + 1 } else { 0 };
        let mut levels = Vec::with_capacity(layers);
        let mut level_size = Vec::with_capacity(layers);
        let mut s = render;
        for l in 0..layers {
            if l > 0 {
                s = [s[0].div_ceil(2).max(1), s[1].div_ceil(2).max(1)];
            }
            levels.push(make_resource(
                &texture_desc(s, DXGI_FORMAT_R16G16B16A16_FLOAT, uav),
                state,
                "a motion level",
            )?);
            level_size.push(s);
        }
        let picture = make_resource(
            &texture_desc(size, format, D3D12_RESOURCE_FLAG_NONE),
            HISTORY_REST,
            "the picture before",
        )?;
        let memory = if kernel == Kernel::Mvfg { elements * 16 } else { 0 }
            + elements * 4
            + (if read_format(format) == DXGI_FORMAT_R16G16B16A16_FLOAT { 8 } else { 4 })
                * u64::from(size[0]) * u64::from(size[1]);
        Ok(Context {
            kernel,
            program,
            size,
            format,
            render,
            dilated,
            keys,
            levels,
            level_size,
            history: Mutex::new(History {
                depth_area: [0, 0],
                picture,
                depth: None,
                vectors: None,
                render: [0, 0],
                vectors_scale: [0.0, 0.0],
                motion_ms: None,
                valid: false,
            }),
            memory,
        })
    }

    /// Records the generation of `f.outputs.len()` frames between the frame before and `f`'s picture on `list`,
    /// at even steps; Err: what failed.
    pub(crate) fn generate(
        &self,
        list: &ID3D12GraphicsCommandList,
        f: &Frame,
    ) -> Result<(), String> {
        self.generate_with_depth(list, f, f.render)
    }

    /// Some upscalers provide output-resolution motion but render-resolution depth.
    pub(crate) fn generate_with_depth(
        &self,
        list: &ID3D12GraphicsCommandList,
        f: &Frame,
        depth_size: [u32; 2],
    ) -> Result<(), String> {
        // Synthetic pairs are evenly spaced. MVFG does not use this interval.
        self.generate_timed(list, f, depth_size, 1000.0 / 60.0)
    }

    pub(crate) fn generate_timed(
        &self,
        list: &ID3D12GraphicsCommandList,
        f: &Frame,
        depth_size: [u32; 2],
        frame_ms: f32,
    ) -> Result<(), String> {
        self.generate_scene(list, f, depth_size, frame_ms, None)
    }

    /// A verified pre-composite picture is both B and the next A. Bind
    /// the actual shown colour separately for the last pass, never to history.
    pub(crate) fn generate_scene(
        &self,
        list: &ID3D12GraphicsCommandList,
        f: &Frame,
        depth_size: [u32; 2],
        frame_ms: f32,
        composite: Option<&ID3D12Resource>,
    ) -> Result<(), String> {
        let host = crate::host::host().ok_or("no host device")?;
        let device = &host.device;
        let shared = self.program;
        let goose = self.kernel == Kernel::Goose;
        if goose && (f.outputs.len() != 1 || !f.vectors_scale.iter().all(|v| v.is_finite())) {
            return Err("GooseFG needs a single midpoint and finite motion scales".into());
        }
        if goose {
            let covers = |resource: &ID3D12Resource, area: [u32; 2]| {
                // SAFETY: the caller keeps the input alive throughout this submission.
                let desc = unsafe { resource.GetDesc() };
                !area.contains(&0) && desc.Width >= u64::from(area[0]) && desc.Height >= area[1]
            };
            if !covers(f.depth, depth_size) || !covers(f.vectors, f.render) {
                return Err("GooseFG active guides exceed the submitted textures".into());
            }
        }
        if f.size != self.size
            || f.format != self.format
            || f.render[0] > self.render[0]
            || f.render[1] > self.render[1]
        {
            return Err(format!(
                "the frame ({}x{} format {}, render {}x{}) does not fit the context",
                f.size[0], f.size[1], f.format.0, f.render[0], f.render[1]
            ));
        }
        let count = f.outputs.len().min(MOST as usize);
        if count == 0 {
            return Ok(());
        }
        let mut history = self.history.lock().unwrap_or_else(|e| e.into_inner());
        // Never replace guides inside a live context. Previously submitted lists
        // reference them until their fence completes. The presenter chooses a
        // fresh context when either backing resource descriptor changes.
        let like = |r: &ID3D12Resource| {
            // SAFETY: a live resource.
            let mut d = unsafe { r.GetDesc() };
            d.Alignment = 0;
            d.Flags &= D3D12_RESOURCE_FLAG_ALLOW_DEPTH_STENCIL;
            d
        };
        if history.depth.is_none() && history.vectors.is_none() {
            // Allocate both before publishing either so an allocation failure
            // leaves this context safe to retry.
            let depth = make_resource(&like(f.depth), HISTORY_REST, "the depth before")?;
            let vectors = make_resource(&like(f.vectors), HISTORY_REST, "the motion vectors before")?;
            history.depth = Some(depth);
            history.vectors = Some(vectors);
        }
        let (Some(depth_a), Some(vectors_a)) = (&history.depth, &history.vectors) else {
            return Err("no copies of the frame before".to_owned());
        };
        if like(depth_a) != like(f.depth) || like(vectors_a) != like(f.vectors) {
            return Err("Frame generation guide textures changed, a new context is required".to_owned());
        }
        let show_b = !history.valid || f.reset;
        let mut flags = if goose { 0 } else { switches() };
        if goose && composite.is_some() {
            flags |= F_COMPOSITE;
        }
        if f.depth_inverted {
            flags |= F_DEPTH_INVERTED;
        }
        if read_format(f.format) == DXGI_FORMAT_R16G16B16A16_FLOAT {
            flags |= F_HDR;
        }
        if show_b {
            flags |= F_SHOW_B;
        }
        let a_render = if history.valid {
            history.render
        } else {
            f.render
        };
        // An omitted scale is encoded as zero per axis by the upscalers.
        // Store the normalized value so subsequent frames use the same units.
        let scale = if goose {
            f.vectors_scale.map(|s| if s == 0.0 { 1.0 } else { s })
        } else {
            f.vectors_scale
        };
        // The local kernels share the constant layout. Only MVFG uses a
        // pyramid level. GooseFG reads that word as a float prior multiplier.
        let (prior_ratio, motion_ms) = if goose {
            goose_motion(history.motion_ms, frame_ms, f.reset)
        } else {
            (0.0, None)
        };
        let base = Constants {
            rsz: [f.render[0].max(1), f.render[1].max(1)],
            rsz_a: [a_render[0].max(1), a_render[1].max(1)],
            osz: f.size,
            vscale: scale,
            vscale_a: if history.valid { history.vectors_scale } else { scale },
            t: 0.5,
            level: prior_ratio.to_bits(),
            flags,
            near: f.planes[0],
            far: f.planes[1],
            pad: if goose { owner_bits(f.render).ok_or("Invalid GooseFG active area")? } else { ghost_tightness() },
            depth_b: depth_size,
            depth_a: if history.valid { history.depth_area } else { depth_size },
        };

        let slot = shared.next.fetch_add(1, Relaxed) % TABLES * TABLE;
        let gpu = |at: u32| D3D12_GPU_DESCRIPTOR_HANDLE {
            ptr: shared.gpu + u64::from((slot + at) * shared.step),
        };
        let srv =
            |resource: &ID3D12Resource, format: DXGI_FORMAT, at: D3D12_CPU_DESCRIPTOR_HANDLE| {
                let desc = D3D12_SHADER_RESOURCE_VIEW_DESC {
                    Format: read_format(format),
                    ViewDimension: D3D12_SRV_DIMENSION_TEXTURE2D,
                    Shader4ComponentMapping: D3D12_DEFAULT_SHADER_4_COMPONENT_MAPPING,
                    Anonymous: D3D12_SHADER_RESOURCE_VIEW_DESC_0 {
                        Texture2D: D3D12_TEX2D_SRV {
                            MostDetailedMip: 0,
                            MipLevels: 1,
                            ..Default::default()
                        },
                    },
                };
                // SAFETY: a live resource and a slot of our heap.
                unsafe { device.CreateShaderResourceView(resource, Some(&desc), at) };
            };
        let uav_tex = |resource: &ID3D12Resource,
                       format: DXGI_FORMAT,
                       at: D3D12_CPU_DESCRIPTOR_HANDLE| {
            let desc = D3D12_UNORDERED_ACCESS_VIEW_DESC {
                Format: format,
                ViewDimension: D3D12_UAV_DIMENSION_TEXTURE2D,
                Anonymous: D3D12_UNORDERED_ACCESS_VIEW_DESC_0 {
                    Texture2D: D3D12_TEX2D_UAV {
                        MipSlice: 0,
                        PlaneSlice: 0,
                    },
                },
            };
            // SAFETY: a live resource and a slot of our heap.
            unsafe {
                device.CreateUnorderedAccessView(resource, None::<&ID3D12Resource>, Some(&desc), at)
            };
        };
        let format_of = |r: &ID3D12Resource| {
            // SAFETY: a live resource.
            unsafe { r.GetDesc() }.Format
        };
        {
            let cpu = |at: u32| D3D12_CPU_DESCRIPTOR_HANDLE {
                ptr: shared.cpu + ((slot + at) * shared.step) as usize,
            };
            srv(&history.picture, f.format, cpu(0));
            srv(f.picture, f.format, cpu(1));
            srv(f.depth, format_of(f.depth), cpu(2));
            srv(f.vectors, format_of(f.vectors), cpu(3));
            srv(depth_a, format_of(depth_a), cpu(4));
            srv(vectors_a, format_of(vectors_a), cpu(5));
            if goose {
                srv(composite.unwrap_or(f.picture), f.format, cpu(6));
            }
            if let Some(dilated) = &self.dilated {
                uav_tex(dilated, DXGI_FORMAT_R16G16B16A16_FLOAT, cpu(6));
            }
            let keys = D3D12_UNORDERED_ACCESS_VIEW_DESC {
                Format: DXGI_FORMAT_R32_UINT,
                ViewDimension: D3D12_UAV_DIMENSION_BUFFER,
                Anonymous: D3D12_UNORDERED_ACCESS_VIEW_DESC_0 {
                    Buffer: D3D12_BUFFER_UAV {
                        FirstElement: 0,
                        NumElements: self.render[0].max(1) * self.render[1].max(1),
                        ..Default::default()
                    },
                },
            };
            // SAFETY: a live buffer and a slot of our heap.
            unsafe {
                device.CreateUnorderedAccessView(
                    &self.keys,
                    None::<&ID3D12Resource>,
                    Some(&keys),
                    cpu(7),
                )
            };
            for (l, level) in self.levels.iter().enumerate() {
                uav_tex(level, DXGI_FORMAT_R16G16B16A16_FLOAT, cpu(8 + l as u32));
            }
            for (k, output) in f.outputs[..count].iter().enumerate() {
                uav_tex(output, write_format(f.format), cpu(COMMON + k as u32));
            }
        }

        let groups = |s: [u32; 2]| (s[0].div_ceil(8), s[1].div_ceil(8));
        let all_uav = D3D12_RESOURCE_BARRIER {
            Type: D3D12_RESOURCE_BARRIER_TYPE_UAV,
            Flags: D3D12_RESOURCE_BARRIER_FLAG_NONE,
            Anonymous: D3D12_RESOURCE_BARRIER_0 {
                UAV: std::mem::ManuallyDrop::new(D3D12_RESOURCE_UAV_BARRIER {
                    pResource: std::mem::ManuallyDrop::new(None),
                }),
            },
        };
        // SAFETY: an open list; our heap, root signature and pipelines, live for the run; tables written above;
        // resources that live at least as long as the list (the context's, kept by the caller until its lists have
        // run; the caller's inputs and pictures, likewise).
        unsafe {
            // MVFG uses t0-t5 and u0-u8. GooseFG uses t0-t6 and u1.
            // Only u9 and time change between outputs.
            let dispatch = |size: [u32; 2]| {
                let (x, y) = groups(size);
                list.Dispatch(x, y, 1);
                list.ResourceBarrier(std::slice::from_ref(&all_uav));
            };
            const TIME_WORD: u32 = std::mem::offset_of!(Constants, t) as u32 / 4;
            const LEVEL_WORD: u32 = std::mem::offset_of!(Constants, level) as u32 / 4;
            list.SetDescriptorHeaps(&[Some(shared.views.clone())]);
            list.SetComputeRootSignature(&shared.root);
            list.SetComputeRootDescriptorTable(1, gpu(0));
            list.SetComputeRootDescriptorTable(2, gpu(COMMON));
            list.SetComputeRoot32BitConstants(0, self.kernel.constants(), (&base as *const Constants).cast(), 0);
            if goose {
                // Clear and elect one projection per active guide pixel,
                // then reconstruct each output pixel exactly once.
                if !show_b {
                    for pass in 0..2 {
                        list.SetPipelineState(&shared.pipelines[pass]);
                        dispatch(f.render);
                    }
                }
                list.SetPipelineState(&shared.pipelines[2]);
                dispatch(f.size);
            } else if !show_b {
                list.SetPipelineState(&shared.pipelines[PREP]);
                dispatch(f.render);
            }
            let mvfg_outputs = if goose { 0 } else { count };
            for k in 0..mvfg_outputs {
                if k > 0 {
                    list.SetComputeRootDescriptorTable(2, gpu(COMMON + k as u32));
                }
                if count > 1 {
                    let t = (k + 1) as f32 / (count + 1) as f32;
                    list.SetComputeRoot32BitConstant(0, t.to_bits(), TIME_WORD);
                }
                if !show_b {
                    for pass in [CLEAR, KEYS, SCATTER] {
                        list.SetPipelineState(&shared.pipelines[pass]);
                        dispatch(f.render);
                    }
                    // The first down starts at zero, the last up leaves zero.
                    list.SetPipelineState(&shared.pipelines[DOWN]);
                    for l in 0..LEVELS {
                        if l != 0 {
                            list.SetComputeRoot32BitConstant(0, l as u32, LEVEL_WORD);
                        }
                        dispatch(self.level_size[l + 1]);
                    }
                    list.SetPipelineState(&shared.pipelines[UP]);
                    for l in (0..LEVELS).rev() {
                        if l != LEVELS - 1 {
                            list.SetComputeRoot32BitConstant(0, l as u32, LEVEL_WORD);
                        }
                        dispatch(self.level_size[l]);
                    }
                }
                list.SetPipelineState(&shared.pipelines[RESOLVE]);
                dispatch(f.size);
            }
            // This frame becomes the frame before.
            let copy = |from: &ID3D12Resource, to: &ID3D12Resource| {
                list.ResourceBarrier(&[
                    transition(
                        from,
                        D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE,
                        D3D12_RESOURCE_STATE_COPY_SOURCE,
                    ),
                    transition(to, HISTORY_REST, D3D12_RESOURCE_STATE_COPY_DEST),
                ]);
                list.CopyResource(to, from);
                list.ResourceBarrier(&[
                    transition(
                        from,
                        D3D12_RESOURCE_STATE_COPY_SOURCE,
                        D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE,
                    ),
                    transition(to, D3D12_RESOURCE_STATE_COPY_DEST, HISTORY_REST),
                ]);
            };
            copy(f.picture, &history.picture);
            copy(f.depth, depth_a);
            copy(f.vectors, vectors_a);
        }
        history.render = f.render;
        history.depth_area = depth_size;
        history.vectors_scale = scale;
        history.motion_ms = motion_ms;
        history.valid = true;
        Ok(())
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn goose_warmup_has_one_owner_even_when_callers_race() {
        let slot = OnceLock::new();
        let start = std::sync::Barrier::new(4);
        std::thread::scope(|scope| {
            let calls: Vec<_> = (0..4).map(|_| scope.spawn(|| {
                start.wait();
                Warmup::claim(&slot)
            })).collect();
            let owners: Vec<_> = calls.into_iter().filter_map(|c| c.join().unwrap()).collect();
            assert_eq!(owners.len(), 1);
            assert!(slot.get().unwrap().load(Acquire));
        });
        assert!(!slot.get().unwrap().load(Acquire));
        assert!(Warmup::claim(&slot).is_none());
    }

    #[test]
    fn goose_warmup_releases_a_cancelled_or_panicking_worker() {
        let cancelled = OnceLock::new();
        let worker = Warmup::claim(&cancelled).unwrap();
        let task = move || drop(worker);
        drop(task);
        assert!(!cancelled.get().unwrap().load(Acquire));
        let failed = OnceLock::new();
        let result = std::panic::catch_unwind(|| {
            let _worker = Warmup::claim(&failed).unwrap();
            panic!("simulated compilation failure");
        });
        assert!(result.is_err());
        assert!(!failed.get().unwrap().load(Acquire));
        assert!(Warmup::claim(&failed).is_none());
    }

    #[test]
    fn goose_motion_uses_game_intervals_and_rejects_unreliable_predictions() {
        let first = goose_motion(None, 20.0, false);
        assert_eq!(first, (0.0, Some(20.0)));
        assert_eq!(goose_motion(first.1, 20.0, false).0, 1.0);
        assert_eq!(goose_motion(first.1, 30.0, false).0, 1.5);
        assert_eq!(goose_motion(first.1, 10.0, false).0, 0.5);
        assert_eq!(goose_motion(first.1, 40.0, false).0, 2.0);
        for ms in [9.0, 41.0] {
            let change = goose_motion(first.1, ms, false);
            assert_eq!(change, (0.0, Some(ms)));
            assert_eq!(goose_motion(change.1, ms, false).0, 1.0);
        }
    }

    #[test]
    fn goose_motion_never_predicts_across_a_reset_or_bad_interval() {
        for (ms, reset) in [
            (33.0, true), (0.0, false), (-1.0, false), (0.5, false),
            (150.0, false), (f32::INFINITY, false), (f32::NAN, false),
        ] {
            let gap = goose_motion(Some(33.0), ms, reset);
            assert_eq!(gap, (0.0, None));
            let recovery = goose_motion(gap.1, 30.0, false);
            assert_eq!(recovery, (0.0, Some(30.0)));
            assert_eq!(goose_motion(recovery.1, 36.0, false).0, 1.2);
        }
        assert!(goose_stalled(150.0));
        assert!(!goose_stalled(149.9));
        assert!(!goose_stalled(f32::NAN));
    }

    #[test]
    fn goose_owner_preserves_full_source_index() {
        for size in [[1, 1], [387, 219], [1484, 836], [4096, 4096], [16384, 16384]] {
            let bits = owner_bits(size).unwrap();
            let last = size[0] * size[1] - 1;
            assert!(bits <= 28 && last < (1 << bits));
            assert_eq!(((7 << bits) | last) & ((1 << bits) - 1), last);
        }
        assert_eq!(owner_bits([0, 2048]), None);
        assert_eq!(owner_bits([u32::MAX, 2]), None);
    }

    #[test]
    fn compile_goose_passes() {
        for pass in 0..GOOSE_PASSES {
            let src = format!("#define PASS {pass}\n{GOOSE_SOURCE}");
            crate::host::compile(&src, windows::core::s!("main"), windows::core::s!("cs_5_1"))
                .unwrap_or_else(|e| panic!("GooseFG pass {pass}: {e}"));
        }
    }

    #[test]
    fn compile_all_motion_passes() {
        for pass in 0..PASSES {
            let source = format!("#define PASS {pass}\n{SOURCE}");
            let code = crate::host::compile(&source, windows::core::s!("main"), windows::core::s!("cs_5_1"))
                .unwrap_or_else(|e| panic!("MVFG pass {pass} failed: {e}"));
            assert!(!code.is_empty());
        }
    }
}

#[cfg(test)]
mod measure;

#[cfg(test)]
pub(crate) fn test_texture(
    size: [u32; 2], format: DXGI_FORMAT, flags: D3D12_RESOURCE_FLAGS, state: D3D12_RESOURCE_STATES,
) -> ID3D12Resource {
    make_resource(&texture_desc(size, format, flags), state, "DLSS + GooseFG test image").unwrap()
}
