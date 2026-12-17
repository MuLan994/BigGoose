//! Isolated, off-screen test. Set LARP_DLSS_PATH to the packaged model directory.
//! Exercises real NGX SR followed by GooseFG, without a swap chain or game assets.
use super::*;
use crate::{host::transition, mvfg};
use windows::Win32::Graphics::{Direct3D12::*, Dxgi::Common::*};

#[test]
#[ignore = "standalone NVIDIA D3D12 + NGX, run in a fresh process"]
fn dlss_sr_into_goosefg() {
    let host = crate::host::host().expect("D3D12 host");
    let device = &host.device;
    assert_eq!(host.nr_adapter().unwrap().VendorId, 0x10de);
    prepare().expect("NVIDIA DLSS SR unavailable");
    let ngx = NGX.get().unwrap();
    let render = [1120, 624];
    let size = [1920, 1080];
    let format = DXGI_FORMAT_R16G16B16A16_FLOAT;
    let rt = D3D12_RESOURCE_STATE_RENDER_TARGET;
    let write = D3D12_RESOURCE_STATE_UNORDERED_ACCESS;
    let read = D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE;
    let input = |fmt| mvfg::test_texture(render, fmt, D3D12_RESOURCE_FLAG_ALLOW_RENDER_TARGET, rt);
    let output = || {
        mvfg::test_texture(
            size,
            format,
            D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS,
            write,
        )
    };
    let color = input(format);
    let depth = input(DXGI_FORMAT_R32_FLOAT);
    let vectors = input(DXGI_FORMAT_R16G16_FLOAT);
    let picture = output();
    let outputs = [output()];
    let ctx = Context {
        flags: FFX_HDR | FFX_AUTO_EXPOSURE | FFX_DEPTH_INVERTED,
        max_render: render,
        max_upscale: size,
        feature: Mutex::default(),
        rr_feature: Mutex::default(),
        dispatches: AtomicU64::new(0),
        fsr: None,
        xess: None,
    };
    let request = feature_request(Console::SeriesS, None, render, render, size, true);
    let start = Instant::now();
    mvfg::warm_goose(device);
    while mvfg::goose_warming() {
        assert!(start.elapsed() < Duration::from_secs(30));
        std::thread::sleep(Duration::from_millis(1));
    }
    let goose = mvfg::Context::make_goose(size, format, render).unwrap();
    let mut steady = Vec::new();
    let mut hashes = std::collections::HashSet::new();
    // SAFETY: closed lists are submitted serially. All textures, NGX feature,
    // allocator, heap and readback resources outlive each completion signal.
    unsafe {
        let fence: ID3D12Fence = device.CreateFence(0, D3D12_FENCE_FLAG_NONE).unwrap();
        let heap: ID3D12DescriptorHeap = device
            .CreateDescriptorHeap(&D3D12_DESCRIPTOR_HEAP_DESC {
                Type: D3D12_DESCRIPTOR_HEAP_TYPE_RTV,
                NumDescriptors: 3,
                ..Default::default()
            })
            .unwrap();
        let step = device.GetDescriptorHandleIncrementSize(D3D12_DESCRIPTOR_HEAP_TYPE_RTV) as usize;
        let rtv = |n| D3D12_CPU_DESCRIPTOR_HANDLE {
            ptr: heap.GetCPUDescriptorHandleForHeapStart().ptr + step * n,
        };
        let inputs = [&color, &depth, &vectors];
        for (n, res) in inputs.iter().copied().enumerate() {
            device.CreateRenderTargetView(res, None, rtv(n));
        }
        let kind = D3D12_COMMAND_LIST_TYPE_DIRECT;
        let alloc: ID3D12CommandAllocator = device.CreateCommandAllocator(kind).unwrap();
        let list: ID3D12GraphicsCommandList =
            device.CreateCommandList(0, kind, &alloc, None).unwrap();
        list.Close().unwrap();
        for n in 1..=240u64 {
            let begin = Instant::now();
            alloc.Reset().unwrap();
            list.Reset(&alloc, None).unwrap();
            let x = (n as i32 * 8) % 896;
            let rect = [windows::Win32::Foundation::RECT {
                left: x,
                right: x + 200,
                top: 196,
                bottom: 360,
            }];
            list.ClearRenderTargetView(rtv(0), &[0.1, 0.2, 0.4, 1.], None);
            list.ClearRenderTargetView(rtv(1), &[0.01; 4], None);
            list.ClearRenderTargetView(rtv(2), &[0.; 4], None);
            list.ClearRenderTargetView(rtv(0), &[0.9, 0.2, 0.05, 1.], Some(&rect));
            list.ClearRenderTargetView(rtv(1), &[0.8; 4], Some(&rect));
            list.ClearRenderTargetView(rtv(2), &[-8., 0., 0., 0.], Some(&rect));
            for res in inputs {
                list.ResourceBarrier(&[transition(res, rt, read)]);
            }
            let raw = list.as_raw();
            let (feature, made) = ensure_feature(ngx, &ctx, &ctx.feature, raw, render, request);
            assert_eq!(made, n == 1, "unexpected DLSS rebuild");
            let feature = feature.unwrap();
            let reset = n == 1 || x == 0;
            let dt = 1000.0 / 30.0;
            {
                let _guard = lock();
                let map = Map {
                    params: feature.params as *mut Params,
                    layout: ngx.layout,
                };
                let evaluated = evaluate_with_history(&feature.last_evaluated, n, reset, |reset| {
                    set_eval_common(
                        &map,
                        color.as_raw(),
                        picture.as_raw(),
                        depth.as_raw(),
                        vectors.as_raw(),
                        None,
                        [0.; 2],
                        [1.; 2],
                        render,
                        dt,
                        1.0,
                        reset,
                    );
                    (ngx.evaluate)(
                        raw,
                        feature.handle as *const c_void,
                        map.params,
                        std::ptr::null(),
                    )
                });
                assert_eq!(evaluated, Ok(reset));
            }
            list.ResourceBarrier(&[transition(&picture, write, read)]);
            let frame = mvfg::Frame {
                depth: &depth,
                vectors: &vectors,
                picture: &picture,
                outputs: &outputs,
                size,
                format,
                render,
                vectors_scale: [1.; 2],
                planes: [0.1, 500.],
                depth_inverted: true,
                reset,
            };
            goose.generate_timed(&list, &frame, render, dt).unwrap();
            for res in inputs {
                list.ResourceBarrier(&[transition(res, read, rt)]);
            }
            list.ResourceBarrier(&[transition(&picture, read, write)]);
            let src = D3D12_RESOURCE_STATE_COPY_SOURCE;
            let capture = if n % 60 == 0 {
                list.ResourceBarrier(&[transition(&outputs[0], write, src)]);
                let capture = crate::capture::read_back(device, &list, &outputs[0]).unwrap();
                list.ResourceBarrier(&[transition(&outputs[0], src, write)]);
                Some(capture)
            } else {
                None
            };
            list.Close().unwrap();
            host.run_own(&list, &fence, n).unwrap();
            while fence.GetCompletedValue() < n {
                assert!(begin.elapsed() < Duration::from_secs(10));
                std::thread::yield_now();
            }
            assert_eq!(fence.GetCompletedValue(), n);
            let elapsed = begin.elapsed().as_secs_f64() * 1000.;
            if let Some((buffer, fp)) = capture {
                let mut p = std::ptr::null_mut();
                buffer.Map(0, None, Some(&mut p)).unwrap();
                // One row across the moving patch (RGBA16F, eight bytes per pixel).
                let row = p
                    .cast::<u8>()
                    .add(fp.Offset as usize + 480 * fp.Footprint.RowPitch as usize);
                let data = std::slice::from_raw_parts(row, size[0] as usize * 8);
                hashes.insert(blake3::hash(data));
                buffer.Unmap(0, Some(&D3D12_RANGE::default()));
            } else if n > 20 {
                steady.push(elapsed);
            }
        }
        device.GetDeviceRemovedReason().unwrap();
    }
    assert_eq!(hashes.len(), 4, "stale generated output");
    steady.sort_by(f64::total_cmp);
    println!(
        "NGX_GOOSE frames=240 readbacks=4 n={} wall_ms_p50={:.3} p95={:.3} max={:.3}",
        steady.len(),
        steady[steady.len() / 2],
        steady[steady.len() * 95 / 100],
        steady.last().unwrap()
    );
}
