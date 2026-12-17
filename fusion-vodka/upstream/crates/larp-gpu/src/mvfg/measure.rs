//! Offscreen D3D12 tests. The recording benchmark does not submit its lists.
//! The timing and quality tests submit, wait on a fence and read back.
//! Run alone in a fresh test process, with --ignored --nocapture.
use super::*;
use std::time::Instant;

// Both tests use the process-wide descriptor heap. Recording must not
// wrap the ring while a readback dispatch is in flight on the GPU.
static MVFG_TEST: Mutex<()> = Mutex::new(());

#[path = "quality.rs"]
mod quality;
#[path = "timing.rs"]
mod timing;

#[test]
#[ignore = "requires a D3D12 GPU, explicitly run for before/after measurements"]
fn mvfg_recording_cost() {
    let _exclusive = MVFG_TEST.lock().unwrap();
    let device = &crate::host::host().expect("D3D12 host").device;
    let size = [1920, 1080];
    let render = [960, 540];
    let format = DXGI_FORMAT_R8G8B8A8_UNORM;
    let ctx = Context::make(size, format, render).unwrap();
    let input = |size, fmt| {
        make_resource(
            &texture_desc(size, fmt, D3D12_RESOURCE_FLAG_NONE),
            HISTORY_REST,
            "input",
        )
        .unwrap()
    };
    let depth = input(render, DXGI_FORMAT_R32_FLOAT);
    let vectors = input(render, DXGI_FORMAT_R16G16_FLOAT);
    let picture = input(size, format);
    let outputs: Vec<_> = (0..MOST)
        .map(|_| {
            make_resource(
                &texture_desc(size, format, D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS),
                D3D12_RESOURCE_STATE_UNORDERED_ACCESS,
                "output",
            )
            .unwrap()
        })
        .collect();
    // SAFETY: this benchmark only records, never executes. No command is in flight on reset.
    unsafe {
        let kind = D3D12_COMMAND_LIST_TYPE_DIRECT;
        let alloc: ID3D12CommandAllocator = device.CreateCommandAllocator(kind).unwrap();
        let list: ID3D12GraphicsCommandList =
            device.CreateCommandList(0, kind, &alloc, None).unwrap();
        list.Close().unwrap();
        for n in [1, 3, 5] {
            let f = Frame {
                depth: &depth,
                vectors: &vectors,
                picture: &picture,
                outputs: &outputs[..n],
                size,
                format,
                render,
                vectors_scale: [1., 1.],
                planes: [0.1, 500.],
                depth_inverted: true,
                reset: false,
            };
            let mut batches = Vec::new();
            for round in 0..=11 {
                let start = Instant::now();
                for _ in 0..256 {
                    alloc.Reset().unwrap();
                    list.Reset(&alloc, None).unwrap();
                    ctx.generate(&list, &f).unwrap();
                    list.Close().unwrap();
                }
                if round != 0 {
                    batches.push(start.elapsed().as_nanos() / 256);
                }
            }
            batches.sort_unstable();
            println!(
                "MVFG_BENCH rate={} median_ns={} samples_ns={:?}",
                n + 1,
                batches[5],
                batches
            );
        }
        device.GetDeviceRemovedReason().unwrap();
    }
}

// Exercise all five UAVs on real hardware, including reset, 2x and 6x.
// Distinct temporal output catches stale output bindings or constants.
#[test]
#[ignore = "requires a D3D12 device, run in isolation"]
fn mvfg_output_readback() {
    let _exclusive = MVFG_TEST.lock().unwrap();
    let host = crate::host::host().expect("D3D12 host");
    let device = &host.device;
    let size = [192, 128];
    let format = DXGI_FORMAT_R8G8B8A8_UNORM;
    let ctx = Context::make(size, format, size).unwrap();
    let rt = D3D12_RESOURCE_STATE_RENDER_TARGET;
    let write = D3D12_RESOURCE_STATE_UNORDERED_ACCESS;
    let src = D3D12_RESOURCE_STATE_COPY_SOURCE;
    let input = |fmt| {
        make_resource(
            &texture_desc(size, fmt, D3D12_RESOURCE_FLAG_ALLOW_RENDER_TARGET),
            rt,
            "input",
        )
        .unwrap()
    };
    let picture = input(format);
    let depth = input(DXGI_FORMAT_R32_FLOAT);
    let vectors = input(DXGI_FORMAT_R16G16_FLOAT);
    let outputs: Vec<_> = (0..MOST)
        .map(|_| {
            make_resource(
                &texture_desc(size, format, D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS),
                write,
                "output",
            )
            .unwrap()
        })
        .collect();
    // SAFETY: resources and lists outlive the fence. The readback buffers are mapped
    // only after completion and are accessed within their reported row pitches.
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
        for (slot, res) in [&picture, &depth, &vectors].into_iter().enumerate() {
            device.CreateRenderTargetView(res, None, rtv(slot));
        }
        for (i, count) in [5usize, 5, 1, 3, 5].into_iter().enumerate() {
            let kind = D3D12_COMMAND_LIST_TYPE_DIRECT;
            let alloc: ID3D12CommandAllocator = device.CreateCommandAllocator(kind).unwrap();
            let list: ID3D12GraphicsCommandList =
                device.CreateCommandList(0, kind, &alloc, None).unwrap();
            let color = if i % 2 == 0 {
                [0.2, 0.4, 0.8, 1.]
            } else {
                [0.8, 0.2, 0.4, 1.]
            };
            for (n, (res, c)) in [(&picture, color), (&depth, [0.5; 4]), (&vectors, [0.; 4])]
                .into_iter()
                .enumerate()
            {
                list.ClearRenderTargetView(rtv(n), &c, None);
                if n == 0 {
                    let start = 28 + 8 * i as i32;
                    let rect = windows::Win32::Foundation::RECT {
                        left: start,
                        right: start + 50,
                        top: 18,
                        bottom: 91,
                    };
                    list.ClearRenderTargetView(rtv(n), &[0.8, 0.7, 0.4, 1.], Some(&[rect]));
                }
                list.ResourceBarrier(&[transition(res, rt, HISTORY_REST)]);
            }
            let frame = Frame {
                depth: &depth,
                vectors: &vectors,
                picture: &picture,
                outputs: &outputs[..count],
                size,
                format,
                render: size,
                vectors_scale: [1., 1.],
                planes: [0.1, 500.],
                depth_inverted: true,
                reset: i == 4,
            };
            if i == 1 {
                // Same viewport but incompatible backing format. Reject before
                // recording any work and preserve frame zero for interpolation.
                let bad = Frame { depth: &picture, ..frame };
                assert!(ctx.generate(&list, &bad).unwrap_err().contains("new context"));
                let bad = Frame { vectors: &picture, ..frame };
                assert!(ctx.generate(&list, &bad).unwrap_err().contains("new context"));
            }
            ctx.generate(&list, &frame).unwrap();
            for res in [&picture, &depth, &vectors] {
                list.ResourceBarrier(&[transition(res, HISTORY_REST, rt)]);
            }
            let mut reads = Vec::new();
            for res in &outputs[..count] {
                list.ResourceBarrier(&[transition(res, write, src)]);
                reads.push(crate::capture::read_back(device, &list, res).unwrap());
                list.ResourceBarrier(&[transition(res, src, write)]);
            }
            list.Close().unwrap();
            let tick = i as u64 + 1;
            host.run_own(&list, &fence, tick).unwrap();
            let deadline = Instant::now() + std::time::Duration::from_secs(10);
            while fence.GetCompletedValue() < tick {
                assert!(Instant::now() < deadline);
                std::thread::sleep(std::time::Duration::from_millis(1));
            }
            assert_eq!(fence.GetCompletedValue(), tick);
            let mut hashes = Vec::new();
            for (buffer, fp) in reads {
                let mut p = std::ptr::null_mut();
                buffer.Map(0, None, Some(&mut p)).unwrap();
                let mut hash = 0xcbf29ce484222325_u64;
                for y in 0..size[1] as usize {
                    let row = p
                        .cast::<u8>()
                        .add(fp.Offset as usize + y * fp.Footprint.RowPitch as usize);
                    let bytes = std::slice::from_raw_parts(row, size[0] as usize * 4);
                    if (i == 0 || i == 4) && y == 0 {
                        assert_eq!(&bytes[..4], &[51, 102, 204, 255]);
                    }
                    for &v in bytes {
                        hash = (hash ^ u64::from(v)).wrapping_mul(0x100000001b3);
                    }
                }
                buffer.Unmap(0, None);
                hashes.push(hash);
            }
            println!("MVFG_PIXELS frame={i} {hashes:x?}");
            if i == 0 || i == 4 {
                assert!(hashes.iter().all(|h| *h == hashes[0]));
            }
            if i == 1 {
                assert!(hashes.windows(2).all(|w| w[0] != w[1]));
            }
        }
    }
}
