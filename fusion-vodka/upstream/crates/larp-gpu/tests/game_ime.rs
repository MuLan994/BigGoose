//! Exercise the actual Win32 association without a game, keyboard layout change or visible window.
#![cfg(windows)]
use std::ffi::c_void;
use windows::Win32::Foundation::HWND;
use windows::Win32::UI::WindowsAndMessaging::*;
use windows::core::w;

#[link(name = "imm32")]
unsafe extern "system" {
    fn ImmCreateContext() -> *mut c_void;
    fn ImmDestroyContext(context: *mut c_void) -> i32;
    fn ImmAssociateContext(hwnd: HWND, context: *mut c_void) -> *mut c_void;
    fn ImmGetContext(hwnd: HWND) -> *mut c_void;
    fn ImmReleaseContext(hwnd: HWND, context: *mut c_void) -> i32;
}

fn context(hwnd: HWND) -> *mut c_void {
    // SAFETY: both test windows are live on this thread. Compare handles only.
    unsafe {
        let current = ImmGetContext(hwnd);
        if !current.is_null() {
            ImmReleaseContext(hwnd, current);
        }
        current
    }
}

#[test]
fn focus_and_layout_changes_detach_only_the_game_window() {
    // SAFETY: hidden STATIC windows and their temporary IME context belong to this thread.
    // Destroy the windows before releasing the context created for them.
    unsafe {
        let make = || CreateWindowExW(
            WINDOW_EX_STYLE(0), w!("STATIC"), w!(""), WS_POPUP,
            0, 0, 1, 1, None, None, None, None,
        ).unwrap();
        let game = make();
        let other = make();
        let ime = ImmCreateContext();
        assert!(!ime.is_null());
        ImmAssociateContext(other, ime);
        for msg in [WM_CREATE, WM_SETFOCUS, WM_ACTIVATE, WM_INPUTLANGCHANGE] {
            ImmAssociateContext(game, ime);
            assert_eq!(context(game), ime);
            assert_eq!(larp_gpu::window_input(game.0, WM_KEYDOWN, 0x57, 0), None);
            assert_eq!(context(game), ime);
            assert_eq!(larp_gpu::window_input(game.0, msg, 1, 0), None);
            assert!(context(game).is_null());
            assert_eq!(context(other), ime);
        }
        DestroyWindow(game).unwrap();
        DestroyWindow(other).unwrap();
        assert_ne!(ImmDestroyContext(ime), 0);
    }
}
