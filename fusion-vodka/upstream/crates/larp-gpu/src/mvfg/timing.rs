//! Run in a fresh process, setting FG_BENCH_BASE=1 for the MVFG comparison.
//! Time only the interpolation commands including their history copies. Read
//! back the same transition 64 times for each equal-depth collision pattern.
use super::*;

#[test]
#[ignore = "requires D3D12 timestamps, run separately"]
fn fg_feasibility() {
    let _exclusive = MVFG_TEST.lock().unwrap();
    let host = crate::host::host().expect("D3D12 host");
    let device = &host.device;
    let freq = host.graphics_timestamp_frequency().unwrap();
    let format = DXGI_FORMAT_R8G8B8A8_UNORM;
    let rt = D3D12_RESOURCE_STATE_RENDER_TARGET;
    let write = D3D12_RESOURCE_STATE_UNORDERED_ACCESS;
    let src = D3D12_RESOURCE_STATE_COPY_SOURCE;
    let baseline = std::env::var("FG_BENCH_BASE").as_deref() == Ok("1");
    let mut qh: Option<ID3D12QueryHeap> = None;
    // SAFETY: two timestamp slots and a live output pointer.
    unsafe {
        device
            .CreateQueryHeap(
                &D3D12_QUERY_HEAP_DESC {
                    Type: D3D12_QUERY_HEAP_TYPE_TIMESTAMP,
                    Count: 2,
                    NodeMask: 0,
                },
                &mut qh,
            )
            .unwrap();
    }
    let qh = qh.unwrap();
    let times = host
        .read_back_buffer(crate::hostmem::Pool::FrameGen, 16)
        .unwrap();
    let adapter = host.nr_adapter().unwrap();
    println!(
        "GPU adapter_id={:x} vendor={:x} timestamp_hz={freq}",
        adapter.DeviceId, adapter.VendorId
    );
    for (size, render, count, test) in [
        ([387u32, 219u32], [387u32, 219u32], 1usize, "cross"),
        ([387, 219], [387, 219], 1, "pan"),
        ([1920, 1080], [960, 540], 1, "move"),
        ([1920, 1080], [1120, 624], 1, "move"),
        ([2560, 1440], [1484, 836], 1, "move"),
        ([1920, 1080], [1920, 1080], 1, "move"),
        ([2560, 1440], [2560, 1440], 1, "move"),
    ] {
        let ctx = if baseline {
            Context::make(size, format, render).unwrap()
        } else {
            Context::make_goose(size, format, render).unwrap()
        };
        let input = |s, fmt| {
            make_resource(
                &texture_desc(s, fmt, D3D12_RESOURCE_FLAG_ALLOW_RENDER_TARGET),
                rt,
                "input",
            )
            .unwrap()
        };
        let picture = input(size, format);
        let depth = input(render, DXGI_FORMAT_R32_FLOAT);
        let vectors = input(render, DXGI_FORMAT_R16G16_FLOAT);
        let outputs: Vec<_> = (0..count)
            .map(|_| {
                make_resource(
                    &texture_desc(size, format, D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS),
                    write,
                    "output",
                )
                .unwrap()
            })
            .collect();
        let verify = test != "move";
        let mut hashes = std::collections::HashSet::new();
        let mut samples = Vec::new();
        let mut first: Vec<u8> = Vec::new();
        let mut max_diff = 0usize;
        let mut rgb_diff = 0usize;
        // SAFETY: each submission completes before the allocator, descriptor
        // heap, query heap and readback buffers are reused or released.
        unsafe {
            let fence: ID3D12Fence = device.CreateFence(0, D3D12_FENCE_FLAG_NONE).unwrap();
            let heap: ID3D12DescriptorHeap = device
                .CreateDescriptorHeap(&D3D12_DESCRIPTOR_HEAP_DESC {
                    Type: D3D12_DESCRIPTOR_HEAP_TYPE_RTV,
                    NumDescriptors: 3,
                    ..Default::default()
                })
                .unwrap();
            let step =
                device.GetDescriptorHandleIncrementSize(D3D12_DESCRIPTOR_HEAP_TYPE_RTV) as usize;
            let rtv = |n| D3D12_CPU_DESCRIPTOR_HANDLE {
                ptr: heap.GetCPUDescriptorHandleForHeapStart().ptr + step * n,
            };
            for (slot, res) in [&picture, &depth, &vectors].into_iter().enumerate() {
                device.CreateRenderTargetView(res, None, rtv(slot));
            }
            let kind = D3D12_COMMAND_LIST_TYPE_DIRECT;
            let alloc: ID3D12CommandAllocator = device.CreateCommandAllocator(kind).unwrap();
            let list: ID3D12GraphicsCommandList =
                device.CreateCommandList(0, kind, &alloc, None).unwrap();
            list.Close().unwrap();
            for i in 0..if verify { 130 } else { 100 } {
                alloc.Reset().unwrap();
                list.Reset(&alloc, None).unwrap();
                let phase = (i % 2) as i32;
                let w = render[0] as i32;
                let h = render[1] as i32;
                let ow = size[0] as i32;
                let oh = size[1] as i32;
                let rect = |l, r, b| windows::Win32::Foundation::RECT {
                    left: l,
                    right: r,
                    top: 0,
                    bottom: b,
                };
                list.ClearRenderTargetView(rtv(0), &[0.11, 0.24, 0.55, 1.], None);
                list.ClearRenderTargetView(rtv(1), &[0.005; 4], None);
                list.ClearRenderTargetView(rtv(2), &[0., 0., 0., 0.], None);
                if verify {
                    for stripe in 0..w / 16 {
                        let a = stripe * 16;
                        let color = if stripe % 2 == phase {
                            [0.91, 0.2, 0.05, 1.]
                        } else {
                            [0.2, 0.55, 0.33, 1.]
                        };
                        list.ClearRenderTargetView(rtv(0), &color, Some(&[rect(a, a + 16, h)]));
                        let motion = if test == "cross" && stripe % 2 == 1 {
                            -16.
                        } else {
                            16.
                        };
                        list.ClearRenderTargetView(
                            rtv(2),
                            &[motion, 0., 0., 0.],
                            Some(&[rect(a, a + 16, h)]),
                        );
                    }
                } else {
                    // Repeating foreground stripes, parallax and occlusion on a fixed background.
                    for stripe in 0..8 {
                        let a = stripe * (w / 8) + phase * 16;
                        let b = a + w / 16;
                        let l = (a * ow) / w;
                        let r = (b * ow) / w;
                        list.ClearRenderTargetView(
                            rtv(0),
                            &[0.8, 0.32, 0.05, 1.],
                            Some(&[rect(l, r, oh)]),
                        );
                        list.ClearRenderTargetView(rtv(1), &[0.03; 4], Some(&[rect(a, b, h)]));
                        list.ClearRenderTargetView(
                            rtv(2),
                            &[if phase == 1 { -16. } else { 16. }, 0., 0., 0.],
                            Some(&[rect(a, b, h)]),
                        );
                    }
                }
                for res in [&picture, &depth, &vectors] {
                    list.ResourceBarrier(&[transition(res, rt, HISTORY_REST)]);
                }
                let frame = Frame {
                    depth: &depth,
                    vectors: &vectors,
                    picture: &picture,
                    outputs: &outputs,
                    size,
                    format,
                    render,
                    vectors_scale: [1., 1.],
                    planes: [0.1, 500.],
                    depth_inverted: true,
                    reset: false,
                };
                list.EndQuery(&qh, D3D12_QUERY_TYPE_TIMESTAMP, 0);
                ctx.generate(&list, &frame).unwrap();
                list.EndQuery(&qh, D3D12_QUERY_TYPE_TIMESTAMP, 1);
                list.ResolveQueryData(&qh, D3D12_QUERY_TYPE_TIMESTAMP, 0, 2, &times, 0);
                for res in [&picture, &depth, &vectors] {
                    list.ResourceBarrier(&[transition(res, HISTORY_REST, rt)]);
                }
                let read = if verify && phase == 1 && i > 1 {
                    list.ResourceBarrier(&[transition(&outputs[0], write, src)]);
                    let data = crate::capture::read_back(device, &list, &outputs[0]).unwrap();
                    list.ResourceBarrier(&[transition(&outputs[0], src, write)]);
                    Some(data)
                } else {
                    None
                };
                list.Close().unwrap();
                let tick = i as u64 + 1;
                host.run_own(&list, &fence, tick).unwrap();
                let deadline = Instant::now() + std::time::Duration::from_secs(8);
                while fence.GetCompletedValue() < tick {
                    assert!(Instant::now() < deadline);
                    std::thread::yield_now();
                }
                assert_eq!(fence.GetCompletedValue(), tick);
                let mut ptr = std::ptr::null_mut();
                times.Map(0, None, Some(&mut ptr)).unwrap();
                let ts = ptr.cast::<[u64; 2]>().read_unaligned();
                times.Unmap(0, Some(&D3D12_RANGE::default()));
                assert!(ts[1] > ts[0]);
                if i >= 20 {
                    samples.push((ts[1] - ts[0]) as f64 * 1000.0 / (freq as f64));
                }
                if let Some((buffer, fp)) = read {
                    let mut p = std::ptr::null_mut();
                    buffer.Map(0, None, Some(&mut p)).unwrap();
                    let mut bytes = Vec::new();
                    for y in 0..size[1] as usize {
                        let row = p
                            .cast::<u8>()
                            .add(fp.Offset as usize + y * fp.Footprint.RowPitch as usize);
                        bytes.extend_from_slice(std::slice::from_raw_parts(
                            row,
                            size[0] as usize * 4,
                        ));
                    }
                    buffer.Unmap(0, Some(&D3D12_RANGE::default()));
                    if first.is_empty() {
                        first = bytes.clone();
                    }
                    let diff = first
                        .chunks_exact(4)
                        .zip(bytes.chunks_exact(4))
                        .filter(|(a, b)| a != b)
                        .count();
                    if diff > 0 {
                        rgb_diff += 1;
                    }
                    max_diff = max_diff.max(diff);
                    hashes.insert(blake3::hash(&bytes));
                }
            }
        }
        if verify && !baseline {
            assert_eq!(hashes.len(), 1, "unstable GooseFG output for {test}");
            assert_eq!(max_diff, 0, "changed pixels for {test}");
        }
        samples.sort_by(f64::total_cmp);
        println!(
            "FG_RESULT test={test} size={size:?} render={render:?} multiplier={} n={} gpu_ms_p50={:.4} gpu_ms_p95={:.4} ctx_bytes={} hashes={} diff_frames={} max_changed_pixels={} first={}",
            count + 1,
            samples.len(),
            samples[samples.len() / 2],
            samples[(samples.len() * 95 / 100) - 1],
            ctx.memory,
            hashes.len(),
            rgb_diff,
            max_diff,
            blake3::hash(&first).to_hex()
        );
    }
}
