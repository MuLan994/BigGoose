//! A new entry point that links the merged runtime into this process.
//! The shared modules below are compiled into this executable; no old binary is launched.

#[path = "../../larp/src/advisor.rs"]
mod advisor;
#[path = "../../larp/src/agility.rs"]
mod agility;
#[path = "../../larp/src/copyback.rs"]
mod copyback;
#[path = "../../larp/src/heap_events.rs"]
mod heap_events;
#[path = "../../larp/src/hooks.rs"]
mod hooks;
#[path = "../../larp/src/host_name.rs"]
mod host_name;
#[path = "../../larp/src/hud_virtual.rs"]
mod hud_virtual;
#[path = "../../larp/src/inspect.rs"]
mod inspect;
#[path = "../../larp/src/mips.rs"]
mod mips;
#[path = "../../larp/src/mods.rs"]
mod mods;
#[cfg(windows)]
#[path = "../../larp/src/nvprofile.rs"]
mod nvprofile;
#[path = "../../larp/src/pieces.rs"]
mod pieces;
#[path = "../../larp/src/run.rs"]
mod run;
#[path = "../../larp/src/subrender.rs"]
mod subrender;
#[path = "../../larp/src/ziplogs.rs"]
mod ziplogs;

use std::path::PathBuf;

use anyhow::Result;
use clap::{Parser, Subcommand, ValueEnum};

#[cfg(not(feature = "diagnostics"))]
#[global_allocator]
static HEAP: mimalloc::MiMalloc = mimalloc::MiMalloc;

#[cfg(feature = "diagnostics")]
#[global_allocator]
static HEAP: larp_gpu::Counting<mimalloc::MiMalloc> = larp_gpu::Counting(mimalloc::MiMalloc);

#[derive(Parser)]
#[command(
    name = "fusion-runtime",
    version,
    about = "Integrated Xbox Series host runtime"
)]
struct Cli {
    #[arg(long, global = true)]
    lang: Option<String>,
    #[command(subcommand)]
    command: Command,
}

#[derive(Subcommand)]
enum Command {
    /// Inspect a PE image before attempting to run it.
    Inspect {
        file: PathBuf,
        #[arg(long)]
        imports: bool,
        #[arg(long)]
        exports: bool,
    },
    /// Prepare and optionally execute a title in this process.
    Run {
        exe: PathBuf,
        #[arg(long)]
        execute: bool,
        /// Enable the WorldSmith code built into this runtime for this run.
        #[arg(long)]
        worldsmith: bool,
        #[arg(long, value_enum)]
        console: Option<Console>,
        #[arg(long)]
        strict: bool,
        #[arg(long, value_enum, default_value_t = Unimplemented::Trap)]
        unimplemented: Unimplemented,
        #[arg(long, value_parser = parse_budget_mb)]
        stream_budget: Option<u64>,
        #[arg(long, value_parser = parse_budget_mb)]
        card_budget: Option<u64>,
        #[arg(last = true)]
        title_args: Vec<String>,
    },
    /// Show the runtime's data and cache locations.
    Config,
    /// Check the packaged D3D12 runtime and create a host GPU device.
    #[cfg(windows)]
    GpuCheck,
    /// Bundle diagnostic logs and settings.
    ZipLogs,
    /// Inspect or set the NVIDIA shader heap for this executable.
    #[cfg(windows)]
    NvProfile {
        #[arg(long, conflicts_with = "remove")]
        mb: Option<u32>,
        #[arg(long, conflicts_with = "exes")]
        remove: bool,
        #[arg(long = "exe")]
        exes: Vec<String>,
    },
}

#[derive(Clone, Copy, ValueEnum)]
enum Unimplemented {
    Trap,
    Zero,
}

#[derive(Clone, Copy, PartialEq, Eq, ValueEnum)]
enum Console {
    SeriesX,
    SeriesS,
}

fn parse_budget_mb(value: &str) -> Result<u64, String> {
    const MAX: u64 = 1_048_576;
    let mb = value
        .parse::<u64>()
        .map_err(|_| "budget must be an integer in MB".to_owned())?;
    if (1..=MAX).contains(&mb) {
        Ok(mb)
    } else {
        Err(format!("budget must be in 1..={MAX} MB"))
    }
}

fn main() -> Result<()> {
    let cli = Cli::parse();
    #[cfg(windows)]
    if matches!(cli.command, Command::Run { execute: true, .. }) {
        if let Err(error) = redirect_run_output() {
            eprintln!("could not open run log: {error}");
        }
    }
    agility::choose();
    larp_core::logging::init();
    larp_tracy::thread_name("fusion-main");
    larp_tracy::wait_for_profiler();
    larp_core::i18n::initialize(cli.lang.as_deref());
    match cli.command {
        Command::Inspect {
            file,
            imports,
            exports,
        } => inspect::run(&file, imports, exports),
        Command::Run {
            exe,
            execute,
            worldsmith,
            console,
            strict,
            unimplemented,
            stream_budget,
            card_budget,
            title_args,
        } => launch(
            exe,
            execute,
            worldsmith,
            console,
            strict,
            unimplemented,
            stream_budget,
            card_budget,
            title_args,
        ),
        Command::Config => {
            let config = larp_core::Config::load()?;
            println!("data_dir  : {}", config.data_dir.display());
            println!("cache_dir : {}", config.cache_dir.display());
            Ok(())
        }
        #[cfg(windows)]
        Command::GpuCheck => {
            let caps = larp_gpu::probe_host_capabilities()?;
            let flag = |value: Option<bool>| match value {
                Some(true) => "1",
                Some(false) => "0",
                None => "?",
            };
            println!(
                "GPU_CAPS barycentrics={} mesh_shaders={} dxr_tier={}",
                flag(caps.barycentrics),
                flag(caps.mesh_shaders),
                caps.dxr_tier.map_or_else(|| "?".to_owned(), |tier| tier.to_string())
            );
            println!("D3D12 host device ready: {}", caps.adapter);
            println!("D3D12 core loaded: {}", loaded_d3d12_core_path()?.display());
            Ok(())
        }
        Command::ZipLogs => ziplogs::run(),
        #[cfg(windows)]
        Command::NvProfile { mb, remove, exes } => {
            let names =
                nvprofile::exe_names("fusion-runtime.exe", Some(&nvprofile::own_name()), &exes);
            if remove {
                nvprofile::remove()
            } else if let Some(mb) = mb {
                nvprofile::install(mb, &names)
            } else {
                nvprofile::status(&names)
            }
        }
    }
}

#[cfg(windows)]
fn redirect_run_output() -> Result<()> {
    use std::fs::File;
    use std::os::windows::io::AsRawHandle;
    use std::sync::OnceLock;
    use windows_sys::Win32::System::Console::{STD_ERROR_HANDLE, STD_OUTPUT_HANDLE, SetStdHandle};

    static LOG: OnceLock<File> = OnceLock::new();
    let data = std::env::var_os("LARP_DATA_DIR")
        .map(PathBuf::from)
        .unwrap_or_else(|| {
            PathBuf::from(std::env::var_os("LOCALAPPDATA").unwrap_or_default())
                .join("FusionLarp")
                .join("data")
        });
    let directory = data.parent().unwrap_or(&data).join("logs");
    std::fs::create_dir_all(&directory)?;
    let path = directory.join(format!(
        "run-{}-{}.log",
        std::time::SystemTime::now()
            .duration_since(std::time::UNIX_EPOCH)?
            .as_secs(),
        std::process::id()
    ));
    let file = File::create(&path)?;
    let handle = file.as_raw_handle();
    let _ = LOG.set(file);
    // SAFETY: the File remains owned by LOG until process exit.
    if unsafe { SetStdHandle(STD_OUTPUT_HANDLE, handle) } == 0
        || unsafe { SetStdHandle(STD_ERROR_HANDLE, handle) } == 0
    {
        return Err(std::io::Error::last_os_error().into());
    }
    println!("run log        {}", path.display());
    Ok(())
}

#[cfg(windows)]
fn loaded_d3d12_core_path() -> Result<PathBuf> {
    use std::ffi::OsString;
    use std::os::windows::ffi::OsStringExt;

    use anyhow::{Context, bail};
    use windows_sys::Win32::System::LibraryLoader::{GetModuleFileNameW, GetModuleHandleW};

    let name: Vec<u16> = "D3D12Core.dll\0".encode_utf16().collect();
    // SAFETY: `name` is null-terminated and remains live for the call.
    let module = unsafe { GetModuleHandleW(name.as_ptr()) };
    if module.is_null() {
        return Err(std::io::Error::last_os_error()).context("D3D12Core.dll was not loaded");
    }
    let mut path = vec![0u16; 32_768];
    // SAFETY: `path` is a writable UTF-16 buffer and `module` is loaded.
    let len = unsafe { GetModuleFileNameW(module, path.as_mut_ptr(), path.len() as u32) } as usize;
    if len == 0 || len >= path.len() {
        bail!(
            "cannot read the loaded D3D12Core.dll path: {}",
            std::io::Error::last_os_error()
        );
    }
    Ok(PathBuf::from(OsString::from_wide(&path[..len])))
}

fn launch(
    exe: PathBuf,
    execute: bool,
    worldsmith: bool,
    console: Option<Console>,
    strict: bool,
    unimplemented: Unimplemented,
    stream_budget: Option<u64>,
    card_budget: Option<u64>,
    title_args: Vec<String>,
) -> Result<()> {
    // Prepare process-wide options before loading the title and its mods.
    larp_hle::settings::use_external_settings();
    #[cfg(windows)]
    let own = nvprofile::own_name();
    let host = execute.then(host_name::apply);
    #[cfg(windows)]
    let heap = nvprofile::query_heap_mb(&own);
    #[cfg(not(windows))]
    let heap = None;
    larp_hle::settings::shader_heap_is(heap);
    let (stream_budget, card_budget) = run::menu_choices(&exe, stream_budget, card_budget);
    if let Some(host) = host {
        advisor::check(heap);
        mods::load_all_for_fusion(host);
    }
    #[cfg(windows)]
    let trainer = worldsmith.then_some(run::TrainerHooks {
        start: worldsmith_core::start,
        stop: worldsmith_core::stop,
    });
    #[cfg(not(windows))]
    let trainer = if worldsmith {
        anyhow::bail!("built-in WorldSmith is Windows-only")
    } else {
        None
    };
    run::run(
        &exe,
        unimplemented,
        strict,
        execute,
        console,
        stream_budget,
        card_budget,
        &title_args,
        trainer,
    )
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn launcher_arguments_select_the_fused_runtime() {
        let cli = Cli::try_parse_from([
            "fusion-runtime",
            "run",
            r"C:\game files\game_scarlett_master.exe",
            "--execute",
            "--console",
            "series-s",
        ])
        .unwrap();
        let Command::Run {
            exe,
            execute,
            console,
            ..
        } = cli.command
        else {
            panic!("not a run command")
        };
        assert_eq!(
            exe,
            PathBuf::from(r"C:\game files\game_scarlett_master.exe")
        );
        assert!(execute);
        assert!(matches!(console, Some(Console::SeriesS)));
    }
}
