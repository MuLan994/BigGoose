//! Known-time midpoint fixtures. Run separately with --ignored --nocapture.
//! Inputs are rendered at steps 0 and 2. Step 1 is a CPU rasterization of
//! the same scene and is never provided to either interpolation kernel.
use super::*;
use windows::Win32::Foundation::RECT;
#[path = "quality/road.rs"]
mod road;

const SIZE: [u32; 2] = [256, 144];
const FORMAT: DXGI_FORMAT = DXGI_FORMAT_R8G8B8A8_UNORM;
type Area = [i32; 4]; // left, top, right, bottom
type Rgb = [u8; 3];
const WHOLE: Area = [0, 0, 256, 144];
const HUD: Area = [180, 128, 204, 136];
const BG: Rgb = [21, 55, 99];
const CUT: Rgb = [66, 113, 178];

// Each rectangle can paint a surface with its own inverted depth and backward
// motion (full-frame pixels), or paint only colour over an existing surface.
fn scene(step: i32, mut paint: impl FnMut(Area, Rgb, Option<(f32, i32)>)) {
    if step == 3 {
        paint(WHOLE, CUT, Some((0.01, 0)));
        return;
    }
    paint(WHOLE, BG, Some((0.003, 0)));
    for x in (0..256).step_by(16) {
        paint([x, 0, x + 6, 72], [52, 92, 135], None);
    }
    let x = 56 + 20 * step;
    paint([x, 8, x + 64, 44], [216, 68, 22], Some((0.08, -40)));
    let pole = 60 + 16 * step;
    paint([pole, 48, pole + 4, 72], [198, 211, 155], Some((0.04, -32)));

    // Panning material with stationary lettering drawn into the image.
    paint([0, 72, 256, 144], BG, Some((0.02, -20)));
    for x in (0..224).step_by(24) {
        let l = x + step * 10;
        paint([l, 72, l + 8, 100], [76, 101, 161], None);
    }
    for x in [72, 84, 96, 108] {
        for area in [
            [x, 78, x + 2, 94],
            [x + 6, 78, x + 8, 94],
            [x + 2, 84, x + 6, 86],
        ] {
            paint(area, [247, 247, 247], None);
        }
    }
    // The highlight is fixed and varies in intensity. The reflected object
    // moves against the surface. Neither gets a matching motion vector.
    paint([56, 106, 62, 120], [176 + 32 * step as u8, 193, 217], None);
    let shine = 172 - 4 * step;
    paint([shine, 106, shine + 20, 120], [244, 182, 122], None);
}

// Holdout fixture: the striped marker moves down and right behind a nearer
// bar moving left. Dark lettering is fixed over an independently moving band.
// Even coordinates keep geometry and vectors exact on both guide grids.
const DIAGONAL: Area = [44, 8, 128, 90];
const CROSSING: Area = [80, 24, 128, 88];
const CAPTION: Area = [56, 108, 134, 136];

fn raster(step: i32, blind: bool, mut paint: impl FnMut(Area, Rgb, Option<(f32, [i32; 2])>)) {
    if !blind || step == 3 {
        scene(step, |area, rgb, surface| {
            paint(area, rgb, surface.map(|(z, dx)| (z, [dx, 0])));
        });
        return;
    }
    paint(WHOLE, [36, 67, 82], Some((0.004, [0, 0])));
    for row in 0..6 {
        for col in ((row % 2)..16).step_by(2) {
            let (x, y) = (16 * col, 16 * row);
            paint([x, y, x + 16, y + 16], [75, 104, 76 + 12 * row as u8], None);
        }
    }
    let (x, y) = (68 + 18 * step, 30 + 18 * step);
    for (dy, half) in [(-20, 8), (-12, 16), (-4, 24), (4, 16), (12, 8)] {
        paint(
            [x - half, y + dy, x + half, y + dy + 8],
            if dy == -4 {
                [248, 224, 82]
            } else {
                [210, 40, 68]
            },
            Some((0.065, [-36, -36])),
        );
    }
    let bar = 116 - 16 * step;
    paint(
        [bar, 0, bar + 10, 96],
        [29, 181, 164],
        Some((0.14, [32, 0])),
    );
    paint([bar + 2, 0, bar + 4, 96], [179, 245, 210], None);

    paint([0, 96, 256, 144], [218, 175, 92], Some((0.015, [12, 0])));
    for x in (0..224).step_by(24) {
        let l = x + 12 - 6 * step;
        paint([l, 96, l + 12, 144], [124, 196, 225], None);
    }
    for x in [64, 80, 96, 112] {
        for area in [[x, 112, x + 12, 116], [x + 4, 116, x + 8, 132]] {
            paint(area, [12, 16, 22], None);
        }
    }
}

fn reference_for(step: i32, blind: bool) -> Vec<Rgb> {
    let mut pixels = vec![[0; 3]; (SIZE[0] * SIZE[1]) as usize];
    let mut fill = |[l, t, r, b]: Area, rgb| {
        for y in t..b {
            let row = (y * SIZE[0] as i32) as usize;
            pixels[row + l as usize..row + r as usize].fill(rgb);
        }
    };
    raster(step, blind, |area, rgb, _| fill(area, rgb));
    if step == 1 {
        fill(HUD, [255; 3]);
    }
    pixels
}

// RGB mean absolute error in 8-bit code values. A full-image average alone
// would hide errors in thin moving geometry and small highlights.
fn mae(got: &[Rgb], expected: &[Rgb], [l, t, r, b]: Area) -> f64 {
    let mut sum = 0u64;
    for y in t..b {
        for x in l..r {
            let i = (y * SIZE[0] as i32 + x) as usize;
            for c in 0..3 {
                sum += u64::from(got[i][c].abs_diff(expected[i][c]));
            }
        }
    }
    sum as f64 / f64::from(3 * (r - l) * (b - t))
}

const BODY: Area = [52, 8, 164, 44];

#[test]
fn goosefg_quality_reference_has_a_distinct_midpoint() {
    let reference = |step| reference_for(step, false);
    let mid = reference(1);
    assert_eq!(mae(&mid, &mid, WHOLE), 0.0);
    for endpoint in [0, 2] {
        assert!(mae(&reference(endpoint), &mid, BODY) > 20.0);
    }
    assert!(reference(3).iter().all(|&p| p == CUT));
}

#[test]
fn goosefg_holdout_has_a_distinct_diagonal_midpoint_and_occlusion() {
    let mid = reference_for(1, true);
    for step in [0, 2] {
        let end = reference_for(step, true);
        assert!(mae(&end, &mid, DIAGONAL) > 10.0);
        assert!(mae(&end, &mid, CROSSING) > 10.0);
    }
    let at = |x: usize, y: usize| mid[y * SIZE[0] as usize + x];
    assert_eq!(at(86, 48), [248, 224, 82]); // body
    assert_eq!(at(104, 48), [29, 181, 164]); // occluder in front
    assert_eq!(at(70, 120), [12, 16, 22]); // dark caption
}

fn rect([l, t, r, b]: Area, scale: i32) -> RECT {
    RECT {
        left: l / scale,
        top: t / scale,
        right: r / scale,
        bottom: b / scale,
    }
}

#[test]
#[ignore = "requires an SDR D3D12 device, run alone"]
fn goosefg_quality_midpoint_readback() {
    let _exclusive = MVFG_TEST.lock().unwrap();
    readback(None, false);
}

#[test]
#[ignore = "requires an SDR D3D12 device, run alone"]
fn goosefg_quality_road_readback() {
    let _exclusive = MVFG_TEST.lock().unwrap();
    for case in road::Case::ALL {
        readback(Some(case), false);
    }
    // The previous game interval was 30 ms, this one is 40 ms.
    // The true velocity is constant even though the measured offsets differ.
    readback(Some(road::Case::Missing), true);
}

fn readback(road: Option<road::Case>, variable: bool) {
    let host = crate::host::host().expect("D3D12 host");
    // The preceding fixture's temporary back buffer has been released.
    // Its COM address may be recycled. Mirror a real swap-chain resize.
    crate::host::invalidate_target_views();
    let device = &host.device;
    let rt = D3D12_RESOURCE_STATE_RENDER_TARGET;
    let write = D3D12_RESOURCE_STATE_UNORDERED_ACCESS;
    let sample = D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE;
    let src = D3D12_RESOURCE_STATE_COPY_SOURCE;
    let target = |size, format| {
        make_resource(
            &texture_desc(size, format, D3D12_RESOURCE_FLAG_ALLOW_RENDER_TARGET),
            rt,
            "quality",
        )
        .unwrap()
    };
    let picture = target(SIZE, FORMAT);
    let hud = target(SIZE, FORMAT);
    let back = target(SIZE, FORMAT);
    let output = make_resource(
        &texture_desc(SIZE, FORMAT, D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS),
        write,
        "generated midpoint",
    )
    .unwrap();

    // SAFETY: the test serializes all submissions. Every resource, descriptor
    // and list lives through completion of its fence. The SRV and RTV states
    // for the separate interface plane match those in dlssfg::Presenting.
    unsafe {
        let fence: ID3D12Fence = device.CreateFence(0, D3D12_FENCE_FLAG_NONE).unwrap();
        let mut tick = 0;
        let heap: ID3D12DescriptorHeap = device
            .CreateDescriptorHeap(&D3D12_DESCRIPTOR_HEAP_DESC {
                Type: D3D12_DESCRIPTOR_HEAP_TYPE_RTV,
                NumDescriptors: 4,
                ..Default::default()
            })
            .unwrap();
        let stride =
            device.GetDescriptorHandleIncrementSize(D3D12_DESCRIPTOR_HEAP_TYPE_RTV) as usize;
        let rtv = |n| D3D12_CPU_DESCRIPTOR_HANDLE {
            ptr: heap.GetCPUDescriptorHandleForHeapStart().ptr + n * stride,
        };
        // Include mismatched guides and a dynamic viewport inside fixed
        // allocations. Neither case requires or permits a history reset.
        for (scale, depth_scale, dynamic) in
            [(1, 1, false), (2, 2, false), (1, 2, false), (1, 1, true)]
        {
            let render = SIZE.map(|n| n / scale as u32);
            let depth_size = SIZE.map(|n| n / depth_scale as u32);
            let depth = target(depth_size, DXGI_FORMAT_R32_FLOAT);
            let motion = target(render, DXGI_FORMAT_R16G16_FLOAT);
            let inputs = [&picture, &depth, &motion, &hud];
            for (slot, res) in inputs.iter().copied().enumerate() {
                device.CreateRenderTargetView(res, None, rtv(slot));
            }
            for (backend, blind) in [
                ("mvfg", false),
                ("goosefg", false),
                ("goosefg_composite", false),
                ("mvfg", true),
                ("goosefg", true),
            ] {
                let composite = backend == "goosefg_composite";
                if composite && (road.is_some() || dynamic || scale != 1 || depth_scale != 1) {
                    continue;
                }
                if backend == "mvfg" && (depth_size != render || dynamic) {
                    continue;
                }
                if road.is_some() && (blind || dynamic) {
                    continue;
                }
                if variable && (backend != "goosefg" || scale != 2) {
                    continue;
                }
                let reference = |step| match road {
                    Some(case) => case.reference(step).0,
                    None => reference_for(step, blind),
                };
                let mid = reference(1);
                let ctx = if backend == "goosefg" || composite {
                    Context::make_goose(SIZE, FORMAT, render)
                } else {
                    Context::make(SIZE, FORMAT, render)
                }
                .unwrap();
                // A cold context may synthesize a zero motion history. Feed
                // A again so the measured A -> B pair has real prior guides.
                for (pass, step) in [0, 0, 2, 3].into_iter().enumerate() {
                    let (scale, depth_scale) = if dynamic && step == 0 {
                        (2, 2)
                    } else {
                        (scale, depth_scale)
                    };
                    let render = SIZE.map(|n| n / scale as u32);
                    let depth_size = SIZE.map(|n| n / depth_scale as u32);
                    let kind = D3D12_COMMAND_LIST_TYPE_DIRECT;
                    let alloc: ID3D12CommandAllocator =
                        device.CreateCommandAllocator(kind).unwrap();
                    let list: ID3D12GraphicsCommandList =
                        device.CreateCommandList(0, kind, &alloc, None).unwrap();
                    let paint = |area, [r, g, b]: Rgb, surface: Option<(f32, [i32; 2])>| {
                        let color = [r, g, b, 255].map(|c| f32::from(c) / 255.);
                        list.ClearRenderTargetView(rtv(0), &color, Some(&[rect(area, 1)]));
                        if composite {
                            list.ClearRenderTargetView(rtv(3), &color, Some(&[rect(area, 1)]));
                        }
                        if let Some((z, [dx, dy])) = surface {
                            let mv = [(dx / scale) as f32, (dy / scale) as f32, 0., 0.];
                            list.ClearRenderTargetView(
                                rtv(1),
                                &[z; 4],
                                Some(&[rect(area, depth_scale)]),
                            );
                            list.ClearRenderTargetView(rtv(2), &mv, Some(&[rect(area, scale)]));
                        }
                    };
                    match road {
                        Some(case) => case.draw(step, paint),
                        None => raster(step, blind, paint),
                    }
                    // Keep the same expected image for either route: in-place
                    // UI in the final colour, or a separate transparent plane.
                    if !composite {
                        list.ClearRenderTargetView(rtv(3), &[0.; 4], None);
                    }
                    if step == 2 {
                        list.ClearRenderTargetView(rtv(3), &[1.; 4], Some(&[rect(HUD, 1)]));
                    }
                    let guides = &inputs[..if composite { 4 } else { 3 }];
                    for input in guides {
                        list.ResourceBarrier(&[transition(input, rt, HISTORY_REST)]);
                    }
                    ctx.generate_scene(
                        &list,
                        &Frame {
                            depth: &depth,
                            vectors: &motion,
                            picture: &picture,
                            outputs: std::slice::from_ref(&output),
                            size: SIZE,
                            format: FORMAT,
                            render,
                            // The mixed-resolution case also uses the SDK's
                            // omitted scale, equivalent to one on each axis.
                            vectors_scale: if variable && step == 0 {
                                [0.75, 0.75]
                            } else if scale != depth_scale {
                                [0., 0.]
                            } else {
                                [1., 1.]
                            },
                            planes: [0.1, 500.],
                            depth_inverted: true,
                            reset: step == 3,
                        },
                        depth_size,
                        if variable && step == 0 { 30.0 } else { 40.0 },
                        composite.then_some(&hud),
                    )
                    .unwrap();
                    for input in guides {
                        list.ResourceBarrier(&[transition(input, HISTORY_REST, rt)]);
                    }
                    list.ResourceBarrier(&[
                        transition(&output, write, sample),
                        transition(&hud, rt, sample),
                    ]);
                    assert!(crate::planes::record(
                        host, &list, &back, SIZE, FORMAT, &output, FORMAT, false
                    ));
                    if !composite {
                        assert!(crate::planes::record(
                            host, &list, &back, SIZE, FORMAT, &hud, FORMAT, true
                        ));
                    }
                    list.ResourceBarrier(&[
                        transition(&output, sample, write),
                        transition(&hud, sample, rt),
                        transition(&back, rt, src),
                    ]);
                    let (read, fp) = crate::capture::read_back(device, &list, &back).unwrap();
                    list.ResourceBarrier(&[transition(&back, src, rt)]);
                    list.Close().unwrap();
                    tick += 1;
                    host.run_own(&list, &fence, tick).unwrap();
                    let deadline = Instant::now() + std::time::Duration::from_secs(10);
                    while fence.GetCompletedValue() < tick {
                        assert!(Instant::now() < deadline);
                        std::thread::sleep(std::time::Duration::from_millis(1));
                    }
                    assert_eq!(fence.GetCompletedValue(), tick);
                    let mut p = std::ptr::null_mut();
                    read.Map(0, None, Some(&mut p)).unwrap();
                    let mut got = Vec::with_capacity(mid.len());
                    for y in 0..SIZE[1] as usize {
                        let row = p
                            .cast::<u8>()
                            .add(fp.Offset as usize + y * fp.Footprint.RowPitch as usize);
                        let bytes = std::slice::from_raw_parts(row, SIZE[0] as usize * 4);
                        got.extend(bytes.chunks_exact(4).map(|v| [v[0], v[1], v[2]]));
                    }
                    read.Unmap(0, Some(&D3D12_RANGE::default()));
                    if pass == 1 {
                        // The repeated A seeds history. Its nonzero motion
                        // does not describe a stationary pair of images.
                        continue;
                    }
                    if step != 2 {
                        assert!(
                            mae(&got, &reference(step), WHOLE) <= 1.,
                            "{backend} prime or reset"
                        );
                        continue;
                    }
                    if let Some(case) = road {
                        case.report(
                            if variable {
                                "goosefg_variable"
                            } else {
                                backend
                            },
                            scale,
                            depth_scale,
                            &got,
                        );
                        continue;
                    }
                    let hold_error = mae(&reference(2), &mid, if blind { DIAGONAL } else { BODY });
                    let error = |area| mae(&got, &mid, area);
                    if dynamic {
                        println!(
                            "FG_DYNAMIC backend={backend} diagonal={blind} rgb_mae={:.3}",
                            error(WHOLE)
                        );
                        assert!(error(WHOLE) < 2.6 && error(HUD) <= 1.0);
                        assert!(error(if blind { DIAGONAL } else { BODY }) < hold_error);
                        continue;
                    }
                    // Optional raw samples for visual inspection, never used as input.
                    if scale == 1
                        && depth_scale == 1
                        && let Some(dir) = std::env::var_os("GOOSEFG_TEST_OUTPUT")
                    {
                        let scene = if blind { "diagonal" } else { "pan" };
                        for (name, rgb) in [(backend, &got), ("reference", &mid)] {
                            let path =
                                std::path::Path::new(&dir).join(format!("{scene}-{name}.rgb"));
                            std::fs::write(path, rgb.as_flattened()).unwrap();
                        }
                    }
                    if blind {
                        println!(
                            "FG_BLIND backend={backend} guide_scale=1/{scale} depth_scale=1/{depth_scale} rgb_mae={:.3} diagonal={:.3} crossing={:.3} dark_text={:.3} hud={:.3} hold_diagonal={hold_error:.3}",
                            error(WHOLE),
                            error(DIAGONAL),
                            error(CROSSING),
                            error(CAPTION),
                            error(HUD),
                        );
                        assert!(error(HUD) <= 1., "{backend} holdout separate interface");
                        if backend == "goosefg" {
                            assert!(error(WHOLE) < 2.6 && error(DIAGONAL) < 8.0);
                            assert!(error(CAPTION) < 15.0 && error(CROSSING) < 10.0);
                            // Whole-frame error hardly moves when one narrow
                            // stripe disappears behind a crossing foreground.
                            assert!(error([66, 44, 76, 52]) < 10., "lost the occluded stripe");
                            assert!(
                                error([116, 62, 126, 70]) < 70.,
                                "copied a hidden foreground"
                            );
                        }
                        continue;
                    }
                    println!(
                        "FG_QUALITY backend={backend} guide_scale=1/{scale} depth_scale=1/{depth_scale} rgb_mae={:.3} body={:.3} reveal={:.3} cover={:.3} pole={:.3} text={:.3} glint={:.3} reflection={:.3} hud={:.3} hold_body={hold_error:.3}",
                        error(WHOLE),
                        error(BODY),
                        error([56, 8, 76, 44]),
                        error([120, 8, 140, 44]),
                        error([56, 48, 100, 72]),
                        error([60, 76, 128, 96]),
                        error([44, 104, 76, 122]),
                        error([144, 104, 208, 122]),
                        error(HUD),
                    );
                    assert!(error(HUD) <= 1., "{backend} interface preservation");
                    if backend == "goosefg" || composite {
                        assert!(error(WHOLE) <= 2.5, "GooseFG overall regression");
                        assert!(error([60, 76, 128, 96]) <= 18.0, "GooseFG text regression");
                        assert!(
                            error([44, 104, 76, 122]) <= 15.0,
                            "GooseFG glint regression"
                        );
                        assert!(
                            error([144, 104, 208, 122]) <= 5.0,
                            "GooseFG reflection regression"
                        );
                    }
                    assert!(
                        error(BODY) < hold_error,
                        "{backend} failed to beat holding the last frame"
                    );
                }
            }
        }
    }
}
