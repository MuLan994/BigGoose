//! 日志分身：把进程的 stdout / stderr 同时写到控制台和 `logs\last.log`。
//!
//! **为什么要在进程里做**：以前由启动脚本用 PowerShell 的 `Tee-Object` 转存，结果那
//! 份文件是 UTF-16、每行带 `goose.exe : ` 前缀、还带 ANSI 颜色码、并且被硬换行——
//! 连我们自己的 `startup-report` 都读不动。转存是运行时的职责，不该由外壳代劳。
//!
//! 做法（Windows）：给 stdout/stderr 各建一根匿名管道，把进程的标准句柄换成管道的
//! 写端，再起一个线程从读端收字节，**原样**写到原来的控制台句柄和日志文件。
//! 因为是在字节层面转发，ANSI 颜色、进度条、换行都不会被改写。
//!
//! 失败时不影响启动：任何一步拿不到句柄就放弃分身，输出照旧走控制台。

use std::fs::File;
use std::io::Write as _;
use std::path::Path;
use std::sync::{Mutex, OnceLock};

/// 两个转发线程共用的日志文件。
static LOG: OnceLock<Mutex<std::io::BufWriter<File>>> = OnceLock::new();

/// 开始把 stdout/stderr 同时写进 `path`。失败就什么都不做。
pub fn start(path: &Path) {
    if let Some(parent) = path.parent() {
        let _ = std::fs::create_dir_all(parent);
    }
    // 允许别人同时只读打开：玩家/我们可以在游戏还在跑的时候查看日志。
    let mut options = std::fs::OpenOptions::new();
    options.create(true).write(true).truncate(true);
    #[cfg(windows)]
    {
        use std::os::windows::fs::OpenOptionsExt;
        const FILE_SHARE_READ: u32 = 0x0000_0001;
        const FILE_SHARE_WRITE: u32 = 0x0000_0002;
        options.share_mode(FILE_SHARE_READ | FILE_SHARE_WRITE);
    }
    let Ok(file) = options.open(path) else { return };
    // 256 KiB 缓冲：建管线时日志量极大，逐条落盘等于把日志变成 I/O 风暴。
    let _ = LOG.set(Mutex::new(std::io::BufWriter::with_capacity(256 * 1024, file)));

    // 定时落盘：缓冲不满时文件会一直是 0 字节，进程被强杀就全丢。
    // 每 2 秒刷一次，最坏丢 2 秒日志，系统调用仍然只有每秒半次。
    std::thread::Builder::new()
        .name("goose-log-flush".to_string())
        .spawn(|| loop {
            std::thread::sleep(std::time::Duration::from_secs(2));
            if let Some(log) = LOG.get() {
                if let Ok(mut file) = log.lock() {
                    let _ = file.flush();
                }
            }
        })
        .ok();

    #[cfg(windows)]
    {
        use windows_sys::Win32::System::Console::{GetStdHandle, STD_ERROR_HANDLE, STD_OUTPUT_HANDLE};
        for which in [STD_OUTPUT_HANDLE, STD_ERROR_HANDLE] {
            // SAFETY: 只是取一个标准句柄。
            let original = unsafe { GetStdHandle(which) };
            spawn_forwarder(which, original);
        }
    }
}

#[cfg(windows)]
fn spawn_forwarder(which: u32, original: windows_sys::Win32::Foundation::HANDLE) {
    use windows_sys::Win32::Foundation::{HANDLE, INVALID_HANDLE_VALUE};
    use windows_sys::Win32::Storage::FileSystem::{ReadFile, WriteFile};
    use windows_sys::Win32::System::Console::SetStdHandle;
    use windows_sys::Win32::System::Pipes::CreatePipe;


    let mut read: HANDLE = INVALID_HANDLE_VALUE;
    let mut write: HANDLE = INVALID_HANDLE_VALUE;
    let mut attributes = windows_sys::Win32::Security::SECURITY_ATTRIBUTES {
        nLength: std::mem::size_of::<windows_sys::Win32::Security::SECURITY_ATTRIBUTES>() as u32,
        lpSecurityDescriptor: std::ptr::null_mut(),
        bInheritHandle: 0,
    };
    // 1 MiB 的管道缓冲：建管线时引擎一次能喷出几 MB 日志，
    // 缓冲太小会让**游戏自己的日志线程**阻塞在 write 上（这是真实的掉帧来源）。
    const PIPE_BYTES: u32 = 1024 * 1024;
    // SAFETY: 两个出参都是本栈上的有效 HANDLE。
    if unsafe { CreatePipe(&mut read, &mut write, &mut attributes, PIPE_BYTES) } == 0 {
        return;
    }
    // SAFETY: write 由 CreatePipe 成功返回，which 是一个标准句柄常量。
    if unsafe { SetStdHandle(which, write) } == 0 {
        return;
    }

    // 裸指针不能跨线程；按 usize 传进去再转回来（句柄值本身就是个整数）。
    let reader = read as usize;
    let console = original as usize;

    // 控制台写在一个**独立线程**上，并且队列满了就丢。
    //
    // 为什么必须这样：`WriteFile` 到控制台是同步的。窗口被最小化、被鼠标选中
    // （"标记"模式）、或者被拖到屏幕外时，写控制台会长时间不返回。以前这一跳在
    // 转发线程里，转发线程一卡，管道就满，**游戏的日志线程跟着卡**，表现为掉帧。
    // 现在文件永远完整写盘，控制台来不及就丢——宁可少几行屏幕输出，也不让游戏等。
    let (console_tx, console_rx) = std::sync::mpsc::sync_channel::<(Vec<u8>, usize)>(32);
    // A hidden launch still needs the file pipe, even without inherited console handles.
    let mirror = !original.is_null() && original != INVALID_HANDLE_VALUE
        && std::env::var_os("BIGGOOSE_BACKGROUND").is_none_or(|v| v != "1");
    if mirror {
        std::thread::Builder::new()
            .name("goose-log-console".to_string())
            .spawn(move || {
                while let Ok((bytes, handle)) = console_rx.recv() {
                    let mut written: u32 = 0;
                    // SAFETY: 句柄来自原标准句柄，失败也无妨。
                    unsafe {
                        WriteFile(
                            handle as HANDLE,
                            bytes.as_ptr().cast(),
                            bytes.len() as u32,
                            &mut written,
                            std::ptr::null_mut(),
                        );
                    }
                }
            })
            .ok();
    }

    let own_thread = std::thread::Builder::new()
        .name("goose-log-tee".to_string())
        .spawn(move || {
            let read = reader as HANDLE;
            let mut buffer = vec![0u8; 64 * 1024];
            loop {
                let mut got: u32 = 0;
                // SAFETY: 读端有效，缓冲区是有效内存。
                let ok = unsafe {
                    ReadFile(read, buffer.as_mut_ptr().cast(), buffer.len() as u32, &mut got, std::ptr::null_mut())
                };
                if ok == 0 || got == 0 {
                    // 写端关了（进程退出）或出错：这一路结束。
                    return;
                }
                let chunk = &buffer[..got as usize];

                // 文件优先，而且不让控制台拖住它。
                if let Some(log) = LOG.get() {
                    if let Ok(mut file) = log.lock() {
                        // 控制台要颜色，文件不要：写进去之前把 ANSI 序列去掉，
                        // 否则日志里全是 `[2m` `[0m` 这类噪音，grep 都难。
                        //
                        // 不在这里 flush：`BufWriter` 自己按容量落盘。
                        let plain = strip_ansi(chunk);
                        let _ = file.write_all(&plain);
                    }
                }

                // 控制台：队满就丢，绝不阻塞游戏。
                if mirror {
                    let _ = console_tx.try_send((chunk.to_vec(), console));
                }
            }
        });
    // 线程起不来就还原句柄，别把输出吞掉。
    if own_thread.is_err() {
        // SAFETY: 恢复原来的标准句柄。
        unsafe { SetStdHandle(which, original) };
    }
}

/// 去掉 ANSI 转义序列（`ESC [ ... 终止字母`）。
///
/// 只处理 CSI（颜色、光标）这一类，够用且不会误伤普通字节：
/// 日志里的中文与换行原样保留。
pub(crate) fn strip_ansi(bytes: &[u8]) -> Vec<u8> {
    let mut out = Vec::with_capacity(bytes.len());
    let mut i = 0;
    while i < bytes.len() {
        // ESC [ … @ 到 ~
        if bytes[i] == 0x1b && i + 1 < bytes.len() && bytes[i + 1] == b'[' {
            i += 2;
            while i < bytes.len() && !(0x40..=0x7e).contains(&bytes[i]) {
                i += 1;
            }
            // 跳过终止字节
            i += 1;
            continue;
        }
        out.push(bytes[i]);
        i += 1;
    }
    out
}

#[cfg(test)]
mod tests {
    use super::strip_ansi;

    #[test]
    fn colour_codes_are_removed_and_text_kept() {
        let input = b"\x1b[2m2026-12-12T09:38:31Z\x1b[0m \x1b[32m INFO\x1b[0m hello";
        let plain = strip_ansi(input);
        assert_eq!(String::from_utf8_lossy(&plain), "2026-12-12T09:38:31Z  INFO hello");
    }

    #[test]
    fn plain_text_is_untouched() {
        let input = "普通一行日志，没有颜色".as_bytes();
        assert_eq!(strip_ansi(input), input);
    }

    #[test]
    fn a_truncated_escape_does_not_loop_forever() {
        // 结尾只有 ESC [ 而没有终止字节：不能死循环，也不能丢后面的正文。
        let plain = strip_ansi(b"ok\x1b[");
        assert_eq!(String::from_utf8_lossy(&plain), "ok");
    }
}
