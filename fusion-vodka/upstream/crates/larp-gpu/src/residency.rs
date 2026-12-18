//! Asynchronous paging for committed, read-only textures.
//! Adapted from iPixzl/larp, a0267cf.

use std::sync::atomic::{AtomicBool, AtomicU64, Ordering};
use std::sync::{Mutex, OnceLock};

use windows::Win32::Graphics::Direct3D12::*;
use windows::core::Interface;

// Committed read-only textures can be created before paging completes.
// Submitted lists wait on the GPU. A descriptor rewritten in place may
// already be visible to an earlier list, so its writer waits on the CPU.
// Placed resources stay under their heap's existing residency policy.

struct PagingFence {
    fence: ID3D12Fence,
    value: u64,
}

/// Keep the resource alive until its fence signals. Record a wait only
/// once per queue, even across concurrent command list submissions.
struct Pending {
    resource: ID3D12Resource,
    fence: ID3D12Fence,
    value: u64,
    waited: Vec<usize>,
}

struct Paging {
    /// Fences whose last signal came, for the next enqueue (one fence per
    /// enqueue in flight: the paging queue need not signal them in order).
    free: Vec<PagingFence>,
    pending: Vec<Pending>,
}

// VODKA owns one device for the lifetime of the process.
static DEVICE: OnceLock<Option<ID3D12Device3>> = OnceLock::new();
static PAGING: Mutex<Paging> = Mutex::new(Paging {
    free: Vec::new(),
    pending: Vec::new(),
});

/// Entries in [`Paging::pending`]: 0 lets [`gate`] and [`settle`] go by
/// without the lock.
static PENDING: AtomicU64 = AtomicU64::new(0);

/// Textures made resident asynchronously, enqueues refused, CPU waits in
/// [`settle`], queue waits put by [`gate`].
static ASYNC_COUNTS: [AtomicU64; 4] = [const { AtomicU64::new(0) }; 4];

fn paging() -> std::sync::MutexGuard<'static, Paging> {
    PAGING.lock().unwrap_or_else(|e| e.into_inner())
}

/// A resource created with CREATE_NOT_RESIDENT must be enqueued before
/// publication. Older drivers keep the resident creation path.
pub(crate) fn texture_heap_flag(device: &ID3D12Device) -> D3D12_HEAP_FLAGS {
    let paging = DEVICE.get_or_init(|| {
        if !crate::perf_flags::async_resident() {
            return None;
        }
        device
            .cast::<ID3D12Device3>()
            .map_err(|err| {
                tracing::info!(%err, "ID3D12Device3 unavailable, using synchronous texture residency");
            })
            .ok()
    });
    if paging.is_some() {
        D3D12_HEAP_FLAG_CREATE_NOT_RESIDENT
    } else {
        D3D12_HEAP_FLAG_NONE
    }
}

/// Hands `resource`, created not resident ([`texture_heap_flag`]), to the
/// paging queue. `false` where that was refused: the caller lets it go and
/// creates it resident, as before.
pub(crate) fn enqueue(device: &ID3D12Device, resource: &ID3D12Resource) -> bool {
    let Ok(pageable) = resource.cast::<ID3D12Pageable>() else {
        return false;
    };
    let Some(Some(paging_device)) = DEVICE.get() else {
        return false;
    };
    // Creation and enqueue can enter the driver. Keep them out of the lock
    // used by queue submission. The caller has yet to publish the texture.
    let free = paging().free.pop();
    let mut f = match free {
        Some(f) => f,
        // SAFETY: a plain creation.
        None => match unsafe { device.CreateFence::<ID3D12Fence>(0, D3D12_FENCE_FLAG_NONE) } {
            Ok(fence) => PagingFence { fence, value: 0 },
            Err(_) => {
                ASYNC_COUNTS[1].fetch_add(1, Ordering::Relaxed);
                return false;
            }
        },
    };
    let value = f.value + 1;
    // SAFETY: a live pageable of the device and a fence of ours, used by
    // this enqueue alone; the paging queue signals `value` once it is resident.
    let asked = unsafe { paging_device.EnqueueMakeResident(D3D12_RESIDENCY_FLAG_NONE, &[Some(pageable)], &f.fence, value) };
    let mut p = paging();
    if let Err(e) = asked {
        p.free.push(f);
        ASYNC_COUNTS[1].fetch_add(1, Ordering::Relaxed);
        static SAID: AtomicBool = AtomicBool::new(false);
        if !SAID.swap(true, Ordering::Relaxed) {
            tracing::info!(error = %e, "residency: EnqueueMakeResident refused; that texture made resident at its creation (said once)");
        }
        return false;
    }
    f.value = value;
    p.pending.push(Pending {
        resource: resource.clone(),
        fence: f.fence,
        value,
        waited: Vec::new(),
    });
    PENDING.store(p.pending.len() as u64, Ordering::Release);
    ASYNC_COUNTS[0].fetch_add(1, Ordering::Relaxed);
    true
}

/// Takes the entries whose fence came out of the table, their fences back
/// for the next enqueues.
fn prune(p: &mut Paging, retired: &mut Vec<ID3D12Resource>) {
    let mut i = 0;
    while i < p.pending.len() {
        // SAFETY: a plain query (`u64::MAX` once the device is removed).
        if unsafe { p.pending[i].fence.GetCompletedValue() } >= p.pending[i].value {
            let done = p.pending.swap_remove(i);
            retired.push(done.resource);
            p.free.push(PagingFence {
                fence: done.fence,
                value: done.value,
            });
        } else {
            i += 1;
        }
    }
    PENDING.store(p.pending.len() as u64, Ordering::Release);
}

/// Submit a host command list batch behind pending texture paging work.
///
/// # Safety
/// The lists must be closed, valid for this queue, and their resources
/// kept alive until the GPU completes the batch.
pub(crate) unsafe fn execute(queue: &ID3D12CommandQueue, lists: &[Option<ID3D12CommandList>]) {
    gate(queue);
    // Arc world entry (skuza-oss/vodka #3313): don't let the driver
    // overlap adjacent lists within one scope. Preserve queue order, the
    // caller's fence boundaries, and all existing residency waits.
    for scope in execution_scopes(lists, crate::vendor::policy().arc_windows) {
        // SAFETY: contiguous subset of the caller's closed lists.
        unsafe { queue.ExecuteCommandLists(scope) };
    }
}

fn execution_scopes<T>(lists: &[T], split: bool) -> std::slice::Chunks<'_, T> {
    lists.chunks(if split { 1 } else { lists.len().max(1) })
}

#[test]
fn arc_scopes_preserve_order_and_do_not_submit_empty_lists() {
    for n in [0, 1, 2, 37, 256] {
        let lists: Vec<_> = (0..n).collect();
        assert_eq!(execution_scopes(&lists, false).len(), usize::from(n > 0));
        assert_eq!(execution_scopes(&lists, true).len(), n);
        for split in [true, false] {
            assert!(execution_scopes(&lists, split).flatten().copied().eq(0..n));
        }
    }
}

fn gate(queue: &ID3D12CommandQueue) {
    if PENDING.load(Ordering::Acquire) == 0 {
        return;
    }
    let mut retired = Vec::new(); // Release COM references outside the paging lock.
    let key = queue.as_raw() as usize;
    let mut p = paging();
    prune(&mut p, &mut retired);
    let mut fallback = Vec::new();
    for e in &mut p.pending {
        if e.waited.contains(&key) {
            continue;
        }
        // SAFETY: our queue and a fence of ours.
        match unsafe { queue.Wait(&e.fence, e.value) } {
            Ok(()) => {
                e.waited.push(key);
                ASYNC_COUNTS[3].fetch_add(1, Ordering::Relaxed);
            }
            Err(err) => {
                // Never submit a reference to memory that is still being paged in.
                fallback.push((e.fence.clone(), e.value));
                static SAID: AtomicBool = AtomicBool::new(false);
                if !SAID.swap(true, Ordering::Relaxed) {
                    tracing::warn!(error = %err, "residency: a queue could not be told to wait for a texture's residency (said once)");
                }
            }
        }
    }
    drop(p);
    for (fence, value) in fallback {
        wait_for(&fence, value);
    }
}

/// Before a view of `resource` is written where a list already sent may
/// read it: waits (on this thread) until the resource is resident, if its
/// residency is still pending.
pub(crate) fn settle(resource: &ID3D12Resource) {
    if PENDING.load(Ordering::Acquire) == 0 {
        return;
    }
    let mut retired = Vec::new();
    let key = resource.as_raw() as usize;
    let wait = {
        let mut p = paging();
        prune(&mut p, &mut retired);
        p.pending
            .iter()
            .find(|e| e.resource.as_raw() as usize == key)
            .map(|e| (e.fence.clone(), e.value))
    };
    if let Some((fence, value)) = wait {
        ASYNC_COUNTS[2].fetch_add(1, Ordering::Relaxed);
        let _zone = larp_tracy::zone!("residency: a view waits for its texture");
        wait_for(&fence, value);
    }
}

fn wait_for(fence: &ID3D12Fence, value: u64) {
    use std::time::{Duration, Instant};
    use windows::Win32::Foundation::{CloseHandle, WAIT_FAILED, WAIT_OBJECT_0};
    use windows::Win32::System::Threading::{CreateEventW, WaitForSingleObject};
    let started = std::time::Instant::now();
    // A timeout is an observation point, never permission to use a pending texture.
    // The only cross-pool work here is setting an atomic bit (RDNA PR 213).
    // SAFETY: the fence stays alive, each registration owns a fresh event.
    // The wait consumes the signal before we close the event on the normal path.
    unsafe {
        if fence.GetCompletedValue() >= value { return; }
        let event = CreateEventW(None, false, false, None).ok();
        let mut poll = !event.is_some_and(|handle| fence.SetEventOnCompletion(value, handle).is_ok());
        let mut warned = false;
        let mut next = Duration::from_millis(50);
        loop {
            if let Some(handle) = event.filter(|_| !poll) {
                match WaitForSingleObject(handle, 50) {
                    WAIT_OBJECT_0 => break,
                    WAIT_FAILED => poll = true,
                    _ => {}
                }
            } else {
                std::thread::sleep(Duration::from_millis(1));
            }
            let done = fence.GetCompletedValue();
            if done == u64::MAX || (poll && done >= value) { break; }
            let elapsed = Instant::now().duration_since(started);
            if elapsed >= next {
                crate::cardmem::paging_stalled();
                next = elapsed + Duration::from_secs(1);
            }
            if !warned && elapsed >= Duration::from_secs(1) {
                warned = true;
                tracing::warn!(elapsed_ms = elapsed.as_millis() as u64, remaining = value.saturating_sub(done),
                    "Biggoose: still waiting for texture residency");
            }
        }
        if let Some(handle) = event { let _ = CloseHandle(handle); }
    }
    crate::host::slow::TEXTURE_WAIT.since(started);
}

/// For the line of `crate::made`: textures made resident asynchronously,
/// enqueues refused, views that waited, queue waits.
pub(crate) fn async_counts() -> [u64; 4] {
    ASYNC_COUNTS.each_ref().map(|c| c.load(Ordering::Relaxed))
}

#[test]
#[ignore = "requires D3D12, run alone in a fresh process (isolated paging queue)"]
fn private_display_skips_only_its_own_residency_gate() {
    use std::time::{Duration, Instant};
    use windows::Win32::Graphics::Dxgi::Common::DXGI_FORMAT_R8G8B8A8_UNORM;
    let host = crate::host::host().expect("D3D12 host");
    let device = &host.device;
    let unrelated = crate::mvfg::test_texture(
        [4, 4], DXGI_FORMAT_R8G8B8A8_UNORM, D3D12_RESOURCE_FLAG_NONE, D3D12_RESOURCE_STATE_COMMON,
    );
    // SAFETY: the direct list is closed and references no resources. Keep
    // its allocator alive and wait for each signal before reusing the list.
    unsafe {
        let kind = D3D12_COMMAND_LIST_TYPE_DIRECT;
        let alloc: ID3D12CommandAllocator = device.CreateCommandAllocator(kind).unwrap();
        let list: ID3D12GraphicsCommandList = device.CreateCommandList(0, kind, &alloc, None).unwrap();
        list.Close().unwrap();
        let fence: ID3D12Fence = device.CreateFence(0, D3D12_FENCE_FLAG_NONE).unwrap();
        let wait = |value| {
            let start = Instant::now();
            while fence.GetCompletedValue() < value {
                assert!(start.elapsed().as_secs() < 5, "submission {value} did not signal");
                std::thread::yield_now();
            }
            assert_eq!(fence.GetCompletedValue(), value);
        };
        host.run_own(&list, &fence, 1).unwrap();
        wait(1);

        // Emulate one unrelated upload arriving AFTER picture generation.
        // Always release the wait even if a regression blocks the submitter.
        let upload: ID3D12Fence = device.CreateFence(0, D3D12_FENCE_FLAG_NONE).unwrap();
        let (finish, release) = std::sync::mpsc::channel::<()>();
        let signal = upload.clone();
        let worker = std::thread::spawn(move || {
            let _ = release.recv_timeout(Duration::from_secs(2));
            signal.Signal(1).unwrap();
        });
        {
            let mut p = paging();
            assert!(p.pending.is_empty());
            p.pending.push(Pending {
                resource: unrelated.clone(), fence: upload.clone(), value: 1, waited: Vec::new(),
            });
            PENDING.store(1, Ordering::Release);
        }
        host.run_private_display(&list, &fence, 2).unwrap();
        wait(2);
        assert_eq!(upload.GetCompletedValue(), 0, "display waited on unrelated paging");
        host.run_own(&list, &fence, 3).unwrap();
        std::thread::sleep(Duration::from_millis(25));
        assert_eq!(fence.GetCompletedValue(), 2, "ordinary list must still wait");
        finish.send(()).unwrap();
        worker.join().unwrap();
        wait(3);
        settle(&unrelated);
        assert_eq!(PENDING.load(Ordering::Acquire), 0);
    }
}
