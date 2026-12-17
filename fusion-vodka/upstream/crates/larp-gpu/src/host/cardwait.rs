use std::sync::OnceLock;
use std::time::{Duration, Instant};

use windows::Win32::Foundation::{HANDLE, WAIT_OBJECT_0, WAIT_TIMEOUT};
use windows::Win32::System::Threading::{INFINITE, WaitForSingleObject};

#[derive(Clone, Copy, PartialEq, Eq)]
pub(super) enum Mode {
    Off,
    Report,
    Watchdog,
}

pub(super) fn mode() -> Mode {
    static MODE: OnceLock<Mode> = OnceLock::new();
    *MODE.get_or_init(
        || match std::env::var("LARP_CARD_WAIT").as_deref().map(str::trim) {
            Ok("0" | "off") => Mode::Off,
            Ok("report") => Mode::Report,
            _ => Mode::Watchdog,
        },
    )
}

fn bound() -> Option<Duration> {
    static SECONDS: OnceLock<u64> = OnceLock::new();
    let seconds = *SECONDS.get_or_init(|| {
        std::env::var("LARP_CARD_WAIT_BOUND_S")
            .ok()
            .and_then(|v| v.trim().parse().ok())
            .unwrap_or(30)
    });
    (seconds != 0).then(|| Duration::from_secs(seconds))
}

/// The relay checks the front flight again after every wake. A late event
/// can be recovered from the *same queue's* completed fence; a submission
/// count or progress on another queue is never proof of completion.
pub(super) fn relay(event: Option<HANDLE>, queue: usize, target: u64) {
    if mode() != Mode::Watchdog {
        return match event {
            Some(event) => super::wait_card(event, "the relay"),
            None => std::thread::sleep(Duration::from_millis(1)),
        };
    }
    let _noted = crate::stall::doing(crate::stall::Doing::CardWait, target);
    wait_inner(event, "the relay", Some((queue, target)), || {
        #[cfg(feature = "diagnostics")]
        super::unfinished_flights();
    });
}

#[derive(Debug, PartialEq, Eq)]
enum Progress {
    Pending,
    Reached,
    Removed,
}

fn progress(queue: usize, target: u64, completed: [u64; 2]) -> Progress {
    if completed.contains(&u64::MAX) {
        Progress::Removed
    } else if completed[queue] >= target {
        Progress::Reached
    } else {
        Progress::Pending
    }
}

fn relay_details(queue: usize, target: u64, completed: [u64; 2]) -> String {
    let name = if queue == crate::queues::GRAPHICS { "graphics" } else { "compute" };
    // No waiting on the submitter or formatting while holding LINE.
    let counts = super::LINE.try_lock().ok().map(|line| (line.line.len(), line.lists));
    let line = match counts {
        Some((entries, lists)) => format!("entries={entries} lists={lists}"),
        None => "line=busy".to_owned(),
    };
    let outstanding = super::started().saturating_sub(super::finished());
    let [graphics, compute] = completed;
    format!(" queue={name} target={target} graphics_done={graphics} compute_done={compute} outstanding={outstanding} {line}")
}

pub(super) fn wait(event: HANDLE, what: &str, on_slow: impl FnOnce()) {
    wait_inner(Some(event), what, None, on_slow);
}

fn wait_slice(event: Option<HANDLE>, slice: u32) -> windows::Win32::Foundation::WAIT_EVENT {
    if let Some(event) = event {
        // SAFETY: the caller owns this event for the duration of the wait.
        unsafe { WaitForSingleObject(event, slice) }
    } else {
        // Registration failed. Poll the same target on the original clock,
        // never treating a stale notification as completion.
        std::thread::sleep(Duration::from_millis(1));
        WAIT_TIMEOUT
    }
}

/// Waits in one-second slices so removal and a stuck GPU are recognized
/// before the title's own watchdog times out.
fn wait_inner(event: Option<HANDLE>, what: &str, relay: Option<(usize, u64)>, on_slow: impl FnOnce()) {
    let mode = mode();
    let start = Instant::now();
    let bound = bound();
    let mut on_slow = Some(on_slow);
    let mut warned = false;
    loop {
        let slice = if mode == Mode::Watchdog {
            1000
        } else {
            INFINITE
        };
        let result = wait_slice(event, slice);
        if result == WAIT_OBJECT_0 {
            let elapsed = start.elapsed();
            if elapsed >= Duration::from_secs(1) {
                tracing::warn!(what, ms = elapsed.as_millis() as u64, "card wait ended");
            }
            return;
        }
        if result != WAIT_TIMEOUT {
            super::fail(format_args!(
                "card wait for {what} failed ({:#x})",
                result.0
            ));
        }
        let elapsed = start.elapsed();
        let expired = bound.is_some_and(|bound| elapsed >= bound);
        let mut details = String::new();
        if let Some(host) = super::host() {
            // SAFETY: plain queries on the live device and its two fences.
            if unsafe { host.device.GetDeviceRemovedReason() }.is_err() {
                super::fail(format_args!("host GPU device removed while waiting for {what}"));
            }
            if let Some((queue, target)) = relay {
                let completed = host.fences.each_ref().map(|f| unsafe { f.GetCompletedValue() });
                match progress(queue, target, completed) {
                    Progress::Removed => super::fail(format_args!(
                        "device removed while checking relay fences{}", relay_details(queue, target, completed)
                    )),
                    Progress::Reached => {
                        if event.is_some() {
                            tracing::warn!("relay fence reached before event wake{}", relay_details(queue, target, completed));
                        }
                        return;
                    }
                    Progress::Pending => {}
                }
                if expired || (!warned && elapsed >= Duration::from_secs(2)) {
                    details = relay_details(queue, target, completed);
                    if !expired {
                        warned = true;
                        tracing::warn!("relay fence still pending after {} ms{}", elapsed.as_millis(), details);
                    }
                }
            }
        }
        if expired {
            let context = format!(
                "card wait for {what} exceeded LARP_CARD_WAIT_BOUND_S after {} s, submissions started {}, finished {}{details}",
                elapsed.as_secs(),
                super::started(),
                super::finished(),
            );
            crate::stall::say(&context);
            super::fail(format_args!("{context}"));
        }
        if elapsed >= Duration::from_secs(5)
            && let Some(on_slow) = on_slow.take()
        {
            on_slow();
        }
    }
}

#[cfg(test)]
mod tests {
    use super::{Progress, progress};

    #[test]
    fn failed_registration_never_simulates_a_wake() {
        assert_eq!(super::wait_slice(None, 1000), super::WAIT_TIMEOUT);
    }

    #[test]
    fn relay_checks_only_its_target_and_never_accepts_removal() {
        assert_eq!(progress(0, 10, [9, 500]), Progress::Pending);
        assert_eq!(progress(1, 10, [500, 9]), Progress::Pending);
        assert_eq!(progress(0, 10, [10, 0]), Progress::Reached);
        assert_eq!(progress(1, 10, [0, 11]), Progress::Reached);
        for pair in [[u64::MAX, 11], [11, u64::MAX]] {
            assert_eq!(progress(0, 10, pair), Progress::Removed);
            assert_eq!(progress(1, 10, pair), Progress::Removed);
        }
    }

    #[test]
    fn relay_reports_queue_and_both_fences() {
        let line = super::relay_details(1, 140, [7, 130]);
        assert!(line.contains("queue=compute target=140 graphics_done=7 compute_done=130"));
        assert!(line.contains("outstanding="));
    }
}
