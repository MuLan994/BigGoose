//! `fusion-runtime`：融合运行时的启动前准备阶段。
//!
//! **当前状态：只做"进层之前"的全部工作，还没进层。**
//!
//! 已完成（可离线验证）：
//!   1. 读自有配置 → 校验 → 翻译成上游读的 settings.ini / options.ini / 环境变量
//!   2. 读语料注册表 → 冲突检测 → 解析出本机生效的变体清单
//!   3. 打印/写入启动计划
//!
//! 未完成（需要接上游 crate，且必须插卡验证）：
//!   4. 真正调用图形层的入口（等价于上游 `larp.exe run ... --execute --console series-s`）
//!
//! 用法：
//! ```text
//! fusion-runtime --config config\fusion.ini --registry shaders\registry.toml
//! fusion-runtime --config ... --registry ... --write --out <目录>
//! ```

use std::path::{Path, PathBuf};
use std::process::ExitCode;

use fusion_core::{profile_for, FusionConfig, Paths, Registry};

struct Args {
    config: PathBuf,
    registry: PathBuf,
    out: Option<PathBuf>,
    write: bool,
    vram_gb: u32,
    vendor: String,
}

fn usage() {
    eprintln!(
        "fusion-runtime --config <fusion.ini> --registry <registry.toml>\n\
         \x20              [--write --out <目录>] [--vram 8] [--vendor nvidia|amd|intel]"
    );
}

fn parse_args() -> Result<Args, String> {
    let mut config: Option<PathBuf> = None;
    let mut registry: Option<PathBuf> = None;
    let mut out: Option<PathBuf> = None;
    let mut write = false;
    let mut vram_gb = 8u32;
    let mut vendor = "nvidia".to_string();

    let argv: Vec<String> = std::env::args().skip(1).collect();
    let mut i = 0;
    while i < argv.len() {
        match argv[i].as_str() {
            "--config" | "-c" => {
                i += 1;
                config = argv.get(i).map(PathBuf::from);
            }
            "--registry" | "-r" => {
                i += 1;
                registry = argv.get(i).map(PathBuf::from);
            }
            "--out" | "-o" => {
                i += 1;
                out = argv.get(i).map(PathBuf::from);
            }
            "--write" => write = true,
            "--vram" => {
                i += 1;
                vram_gb = argv.get(i).and_then(|s| s.parse().ok()).unwrap_or(8);
            }
            "--vendor" | "-v" => {
                i += 1;
                if let Some(v) = argv.get(i) {
                    vendor = v.clone();
                }
            }
            "--help" | "-h" => {
                usage();
                std::process::exit(0);
            }
            other => return Err(format!("不认识的参数：{other}")),
        }
        i += 1;
    }

    Ok(Args {
        config: config.ok_or("缺少 --config")?,
        registry: registry.ok_or("缺少 --registry")?,
        out,
        write,
        vram_gb,
        vendor,
    })
}

fn read(p: &Path) -> Result<String, String> {
    std::fs::read_to_string(p).map_err(|e| format!("读不到 {}：{e}", p.display()))
}

fn main() -> ExitCode {
    let args = match parse_args() {
        Ok(a) => a,
        Err(e) => {
            eprintln!("{e}");
            usage();
            return ExitCode::from(2);
        }
    };

    let config_src = match read(&args.config) {
        Ok(s) => s,
        Err(e) => {
            eprintln!("{e}");
            return ExitCode::from(2);
        }
    };
    let registry_src = match read(&args.registry) {
        Ok(s) => s,
        Err(e) => {
            eprintln!("{e}");
            return ExitCode::from(2);
        }
    };

    // ---- 1. 启动自检：配置与语料任何一处 error 都不许继续 ----
    match fusion_core::startup_check(&config_src, &registry_src) {
        Ok(notes) => {
            for n in notes {
                println!("[check] {n}");
            }
        }
        Err(errs) => {
            for e in errs {
                eprintln!("[check] 失败 {e}");
            }
            eprintln!("\n启动中止：先修上面的错误。");
            return ExitCode::from(1);
        }
    }

    let cfg = match FusionConfig::parse(&config_src) {
        Ok(c) => c,
        Err(_) => return ExitCode::from(1), // startup_check 已经报过
    };
    let reg = match Registry::parse(&registry_src) {
        Ok(r) => r,
        Err(_) => return ExitCode::from(1),
    };

    // ---- 2. 选档，并与用户配置求交 ----
    let prof = profile_for(args.vram_gb);
    println!("[plan] vram={} GB → profile={}", args.vram_gb, prof.id);
    if prof.id == "vram-8gb-1080p" {
        // 8 GB 档的核心取舍：基帧 30 而不是 60。
        if cfg.frame.base_fps == Some(60) {
            println!(
                "[plan] 注意：8 GB 档把 base_fps 设成 60 通常到不了，\
                 结果是帧生成放大延迟而非流畅度。建议 30。"
            );
        }
        if matches!(cfg.frame.generation.as_str(), "3x" | "4x") {
            println!(
                "[plan] 注意：8 GB 档开 {} 时，基帧 30 的输入延迟约 {} ms。",
                cfg.frame.generation.as_str(),
                if cfg.frame.generation.as_str() == "3x" { 88 } else { 122 }
            );
        }
    }

    // ---- 3. 语料解析 ----
    let active = reg.resolve(&args.vendor);
    println!(
        "[plan] shaders: {} 条注册，{} 条对 {} 生效",
        reg.entries.len(),
        active.len(),
        args.vendor
    );

    // ---- 4. 生成上游真正读的东西 ----
    let settings = cfg.to_settings_ini();
    let options = cfg.to_options_ini();

    let paths = Paths {
        cache: "<cache_dir>".into(),
        data: "<data_dir>".into(),
        dlss: "<dlss_dir>".into(),
        fsr: "<fsr_dir>".into(),
    };
    let env = cfg.to_launch_env(&paths);

    println!("\n[plan] 将写入 <data_dir>/settings.ini：");
    for l in settings.lines() {
        println!("        {l}");
    }
    println!("[plan] 将写入 <pkg>/options.ini：");
    for l in options.lines() {
        println!("        {l}");
    }
    println!("[plan] 将设置的进程环境变量：");
    for (k, v) in &env {
        println!("        {k}={v}");
    }

    if !cfg.untranslated().is_empty() {
        println!("[plan] 以下配置暂无上游映射，本版不生效：{:?}", cfg.untranslated());
    }

    // ---- 5. 可选落盘 ----
    if args.write {
        let out = match &args.out {
            Some(o) => o.clone(),
            None => {
                eprintln!("--write 需要同时给 --out <目录>（避免误写真实安装目录）");
                return ExitCode::from(2);
            }
        };
        if let Err(e) = std::fs::create_dir_all(&out) {
            eprintln!("建目录失败 {}：{e}", out.display());
            return ExitCode::from(2);
        }
        for (name, body) in [("settings.ini", &settings), ("options.ini", &options)] {
            let p = out.join(name);
            if let Err(e) = std::fs::write(&p, body) {
                eprintln!("写 {} 失败：{e}", p.display());
                return ExitCode::from(2);
            }
            println!("[write] {}", p.display());
        }
    }

    println!("\n[plan] 到此为止——进层是下一步（接上游 crate 后启用）。");
    ExitCode::from(0)
}
