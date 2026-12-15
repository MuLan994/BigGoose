//! `fusion-check`：离线自检工具。
//!
//! 不需要显卡、不需要游戏文件，只校验两样东西：
//!   1. 配置能不能被正确解析并翻译成上游的 ini/环境变量
//!   2. 着色器语料注册表有没有 hash 冲突、有没有丢溯源
//!
//! 用法：
//! ```text
//! fusion-check --config config\fusion.ini --registry shaders\registry.toml
//! fusion-check --config ... --registry ... --report > report.txt
//! ```
//!
//! 退出码：0 = 通过（可能有警告），1 = 有错误，2 = 用法错误。

use std::process::ExitCode;

use fusion_core::config::FusionConfig;
use fusion_core::registry::{Registry, Severity};

fn main() -> ExitCode {
    let args: Vec<String> = std::env::args().skip(1).collect();
    let mut config: Option<String> = None;
    let mut registry: Option<String> = None;
    let mut vendor = "nvidia".to_string();
    let mut emit_report = false;
    let mut emit_ini = false;
    let mut matrix: Option<String> = None;
    let mut matrix_layout = false;

    let mut i = 0;
    while i < args.len() {
        match args[i].as_str() {
            "--config" | "-c" => {
                i += 1;
                config = args.get(i).cloned();
            }
            "--registry" | "-r" => {
                i += 1;
                registry = args.get(i).cloned();
            }
            "--vendor" | "-v" => {
                i += 1;
                if let Some(v) = args.get(i) {
                    vendor = v.clone();
                }
            }
            "--report" => emit_report = true,
            "--emit-ini" => emit_ini = true,
            "--matrix" => {
                i += 1;
                matrix = args.get(i).cloned();
            }
            "--layout" => matrix_layout = true,
            "--version" | "-V" => {
                println!("fusion-check {}", fusion_core::VERSION);
                return ExitCode::from(0);
            }
            "--help" | "-h" => {
                println!("fusion-check --config <fusion.ini> --registry <registry.toml> [--vendor nvidia|amd|intel] [--report] [--emit-ini]");
                return ExitCode::from(0);
            }
            other => {
                eprintln!("不认识的参数：{other}");
                return ExitCode::from(2);
            }
        }
        i += 1;
    }

    let (config_src, registry_src) = match (config, registry) {
        (Some(c), Some(r)) => {
            let cs = match std::fs::read_to_string(&c) {
                Ok(s) => s,
                Err(e) => {
                    eprintln!("读不到配置 {c}：{e}");
                    return ExitCode::from(2);
                }
            };
            let rs = match std::fs::read_to_string(&r) {
                Ok(s) => s,
                Err(e) => {
                    eprintln!("读不到注册表 {r}：{e}");
                    return ExitCode::from(2);
                }
            };
            (cs, rs)
        }
        _ => {
            eprintln!("需要 --config 和 --registry 两个参数（--help 看用法）");
            return ExitCode::from(2);
        }
    };

    let mut errors = 0usize;
    let mut warnings = 0usize;

    // ---- 配置 ----
    println!("== 配置 ==");
    match FusionConfig::parse(&config_src) {
        Ok(c) => {
            println!("  解析          通过");
            for (k, line) in &c.unmapped {
                println!("  未识别的键     {k}（第 {line} 行，已忽略）");
                warnings += 1;
            }
            for k in c.untranslated() {
                println!("  无上游映射     {k}（本版不会生效）");
                warnings += 1;
            }
            if emit_ini {
                println!("\n--- settings.ini ---");
                print!("{}", c.to_settings_ini());
                println!("--- options.ini ---");
                print!("{}", c.to_options_ini());
                println!("--- 环境变量 ---");
                let paths = fusion_core::Paths {
                    cache: "<cache>".into(),
                    data: "<data>".into(),
                    dlss: "<dlss>".into(),
                    fsr: "<fsr>".into(),
                };
                for (k, v) in c.to_launch_env(&paths) {
                    println!("  {k}={v}");
                }
                println!();
            }
        }
        Err(diags) => {
            for d in diags {
                println!("  第 {} 行  {}", d.line, d.msg);
                errors += 1;
            }
        }
    }

    // ---- 语料 ----
    println!("\n== 着色器语料 ==");
    match Registry::parse(&registry_src) {
        Ok(r) => {
            println!("  条目           {}", r.entries.len());
            println!("  生效（{vendor}） {}", r.resolve(&vendor).len());
            for f in r.findings.iter().filter(|f| f.severity == Severity::Error) {
                println!("  错误 第 {} 行  {}", f.line, f.msg);
                errors += 1;
            }
            for f in r.findings.iter().filter(|f| f.severity == Severity::Warning) {
                println!("  警告 第 {} 行  {}", f.line, f.msg);
                warnings += 1;
            }
            println!("\n  实际生效清单：");
            for e in r.resolve(&vendor) {
                println!(
                    "    {} {} gate={} source={}",
                    e.hash,
                    e.kind,
                    e.gate.as_str(),
                    e.source
                );
            }
        }
        Err(diags) => {
            for d in diags {
                println!("  第 {} 行  {}", d.line, d.msg);
                errors += 1;
            }
        }
    }

    println!("\n== 结果 ==");
    println!("  错误 {errors}  警告 {warnings}");
    if errors == 0 {
        println!("  通过");
    } else {
        println!("  未通过：先修错误再启动");
    }

    // ---- 编译契约（可选：给一个基名就列出该编哪几份）----
    if let Some(base) = &matrix {
        println!("\n== 编译契约 ==");
        match fusion_core::ini::Doc::parse(&registry_src) {
            Ok(doc) => {
                let c = fusion_core::BuildContract::parse(&doc);
                for f in c.findings.iter().filter(|f| f.severity == Severity::Error) {
                    println!("  错误 第 {} 行  {}", f.line, f.msg);
                }
                println!("  profiles  {}", c.profiles.iter().map(|(a, b)| format!("{a}={b}")).collect::<Vec<_>>().join(" "));
                let stage = base.split_once('.').map(|(_, s)| s).unwrap_or("");
                match c.profile_for(stage) {
                    Some(p) => println!("  {base} → -T {p}，uses_layout={matrix_layout}"),
                    None => println!("  警告：`{stage}` 不在 profiles 里"),
                }
                println!("  该编的变体：");
                for r in c.resolve(base, matrix_layout) {
                    let dir = if r.dir.is_empty() { "(root)" } else { r.dir.as_str() };
                    let heap = match r.heap {
                        None => "(不定义堆宏)".to_string(),
                        Some(n) => format!("LARP_VIEW_HEAP_SIZE={n}u"),
                    };
                    println!("    {dir:<26} {:<4} {heap}", r.opt);
                    let args = c.dxc_args(
                        c.profile_for(stage).unwrap_or("ps_6_6"),
                        &r.opt,
                        r.heap,
                        &format!("src/{base}.hlsl"),
                    );
                    println!("      dxc {}", args.join(" "));
                }
            }
            Err(d) => println!("  第 {} 行  {}", d.line, d.msg),
        }
    }

    if emit_report {
        // 报告里不含硬件（离线自检拿不到），由 launcher 侧补齐。
        let reg = Registry::parse(&registry_src).ok();
        let ring = fusion_core::Ring::new(8);
        let mut cfg_lines: Vec<String> = Vec::new();
        if let Ok(c) = FusionConfig::parse(&config_src) {
            cfg_lines.extend(c.to_options_ini().lines().map(|s| s.to_string()));
            cfg_lines.extend(c.to_settings_ini().lines().map(|s| s.to_string()));
        }
        let shader = reg.as_ref().map(|r| r.summary());
        let input = fusion_core::ReportInput {
            fusion_version: fusion_core::VERSION.to_string(),
            game_build: "(未探测)".to_string(),
            profile_id: "(离线自检)".to_string(),
            hardware: Default::default(),
            config_lines: cfg_lines,
            shader,
            exit_code: None,
            log_tail: ring.tail(8).into_iter().map(|e| e.render()).collect(),
            home: std::env::var("USERPROFILE").unwrap_or_default(),
        };
        println!("\n{}", input.render());
    }

    if errors == 0 {
        ExitCode::from(0)
    } else {
        ExitCode::from(1)
    }
}
