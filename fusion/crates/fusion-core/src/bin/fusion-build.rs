//! `fusion-build`：用编译契约把替换着色器编出来。
//!
//! 与上游 `apps/larp/build.rs` 的区别：
//!   - 契约来自 `registry.toml` 的数据，不是代码
//!   - 产物目录由 `--out` 指定（层用 `LARP_SHADER_REPLACE` 找它）
//!   - `--verify` 可以对着已发布包逐字节比对，确认没编错
//!
//! 用法：
//! ```text
//! fusion-build --registry shaders\registry.toml --src shaders --out build\shader-replace
//! fusion-build ... --verify "<包>\Larp\bin\shader-replace"
//! fusion-build ... --dry-run
//! ```

use std::collections::BTreeMap;
use std::path::{Path, PathBuf};
use std::process::{Command, ExitCode};

use fusion_core::ini::Doc;
use fusion_core::{BuildContract, Registry};

struct Args {
    registry: PathBuf,
    src: PathBuf,
    out: PathBuf,
    dxc: Option<PathBuf>,
    dry_run: bool,
    verify: Option<PathBuf>,
    limit: Option<usize>,
}

fn usage() {
    eprintln!(
        "fusion-build --registry <registry.toml> --src <语料目录> --out <输出目录>\n\
         \x20            [--dxc <dxc.exe>] [--dry-run] [--verify <已发布包目录>] [--limit N]"
    );
}

fn parse_args() -> Result<Args, String> {
    let mut a = Args {
        registry: PathBuf::new(),
        src: PathBuf::new(),
        out: PathBuf::new(),
        dxc: None,
        dry_run: false,
        verify: None,
        limit: None,
    };
    let argv: Vec<String> = std::env::args().skip(1).collect();
    let mut i = 0;
    while i < argv.len() {
        match argv[i].as_str() {
            "--registry" | "-r" => {
                i += 1;
                a.registry = argv.get(i).map(PathBuf::from).ok_or("--registry 缺值")?;
            }
            "--src" | "-s" => {
                i += 1;
                a.src = argv.get(i).map(PathBuf::from).ok_or("--src 缺值")?;
            }
            "--out" | "-o" => {
                i += 1;
                a.out = argv.get(i).map(PathBuf::from).ok_or("--out 缺值")?;
            }
            "--dxc" => {
                i += 1;
                a.dxc = argv.get(i).map(PathBuf::from);
            }
            "--verify" => {
                i += 1;
                a.verify = argv.get(i).map(PathBuf::from);
            }
            "--limit" => {
                i += 1;
                a.limit = argv.get(i).and_then(|s| s.parse().ok());
            }
            "--dry-run" => a.dry_run = true,
            "--help" | "-h" => {
                usage();
                std::process::exit(0);
            }
            other => return Err(format!("不认识的参数：{other}")),
        }
        i += 1;
    }
    if a.registry.as_os_str().is_empty() || a.src.as_os_str().is_empty() || a.out.as_os_str().is_empty()
    {
        return Err("需要 --registry / --src / --out".into());
    }
    Ok(a)
}

/// 找 dxc：`--dxc` → 最新 Windows Kits → PATH。
fn resolve_dxc(explicit: Option<&Path>) -> Option<PathBuf> {
    if let Some(p) = explicit
        && p.is_file()
    {
        return Some(p.to_path_buf());
    }
    let kits = Path::new(r"C:\Program Files (x86)\Windows Kits\10\bin");
    if let Ok(rd) = std::fs::read_dir(kits) {
        let mut found: Vec<PathBuf> = rd
            .flatten()
            .map(|e| e.path().join("x64").join("dxc.exe"))
            .filter(|p| p.is_file())
            .collect();
        found.sort();
        if let Some(p) = found.pop() {
            return Some(p);
        }
    }
    None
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

    let reg_text = match std::fs::read_to_string(&args.registry) {
        Ok(t) => t,
        Err(e) => {
            eprintln!("读不到 {}：{e}", args.registry.display());
            return ExitCode::from(2);
        }
    };
    let doc = match Doc::parse(&reg_text) {
        Ok(d) => d,
        Err(d) => {
            eprintln!("注册表第 {} 行：{}", d.line, d.msg);
            return ExitCode::from(2);
        }
    };

    let contract = BuildContract::parse(&doc);
    for f in &contract.findings {
        eprintln!(
            "[契约] {} 第 {} 行 {}",
            f.severity.as_str(),
            f.line,
            f.msg
        );
    }
    if contract.has_errors() {
        eprintln!("契约有错误，停止。");
        return ExitCode::from(1);
    }

    let reg = match Registry::parse(&reg_text) {
        Ok(r) => r,
        Err(diags) => {
            // Registry::parse 的错误是 Vec<Diag>
            for d in diags {
                eprintln!("注册表第 {} 行：{}", d.line, d.msg);
            }
            return ExitCode::from(2);
        }
    };
    let errs: Vec<String> = reg
        .errors()
        .map(|f| format!("第 {} 行 {}", f.line, f.msg))
        .collect();
    if !errs.is_empty() {
        for e in errs {
            eprintln!("[语料] 错误 {e}");
        }
        eprintln!("语料有错误，停止。");
        return ExitCode::from(1);
    }

    let planned = match fusion_core::plan_shaders(&reg, &contract, &args.src, &args.out) {
        Ok(p) => p,
        Err(e) => {
            for x in e {
                eprintln!("[规划] {x}");
            }
            return ExitCode::from(1);
        }
    };
    for (what, why) in &planned.skipped {
        println!("  跳过 {what}：{why}");
    }
    let mut plan = planned.outputs;
    if let Some(n) = args.limit {
        plan.truncate(n);
    }

    println!(
        "规划：{} 个源 → {} 份产物（契约 {} 个变体）",
        reg.entries.iter().filter(|e| !e.is_retired()).count(),
        plan.len(),
        contract.variants.len()
    );
    let mut by_dir: BTreeMap<String, usize> = BTreeMap::new();
    for p in &plan {
        let d = p.dir_rel().to_string_lossy().to_string();
        let key = if d.is_empty() { "(root)".to_string() } else { d };
        *by_dir.entry(key).or_default() += 1;
    }
    for (k, v) in &by_dir {
        println!("  {k:<26} {v}");
    }

    if args.dry_run {
        println!("--dry-run：不编译。");
        return ExitCode::from(0);
    }

    let dxc = match resolve_dxc(args.dxc.as_deref()) {
        Some(d) => d,
        None => {
            eprintln!("找不到 dxc.exe：用 --dxc 指定，或安装 Windows SDK。");
            return ExitCode::from(2);
        }
    };
    println!("dxc: {}", dxc.display());

    let report = fusion_core::shaderbuild_run(&plan, &args.out, |item| {
        let out = Command::new(&dxc)
            .args(&item.args)
            .output()
            .map_err(|e| format!("dxc 启动失败: {e}"))?;
        if out.status.success() {
            Ok(())
        } else {
            Err(String::from_utf8_lossy(&out.stderr).into_owned())
        }
    });

    println!("\n结果：成功 {} / 共 {}", report.built, plan.len());
    if !report.skipped.is_empty() {
        for (what, why) in &report.skipped {
            println!("  附注 {what}: {why}");
        }
    }
    if !report.failed.is_empty() {
        for (what, why) in report.failed.iter().take(10) {
            eprintln!("  失败 {what}: {why}");
        }
        return ExitCode::from(1);
    }

    // ---- 可选：对着已发布包逐字节比对 ----
    if let Some(pkg) = &args.verify {
        println!("\n比对 {}：", pkg.display());
        let mut same = 0;
        let mut diff = Vec::new();
        let mut missing = Vec::new();
        for p in &plan {
            let mine = args.out.join(&p.dest_rel);
            let theirs = pkg.join(&p.dest_rel);
            if !theirs.is_file() {
                missing.push(p.dest_rel.display().to_string());
                continue;
            }
            let a = std::fs::read(&mine).unwrap_or_default();
            let b = std::fs::read(&theirs).unwrap_or_default();
            if a == b {
                same += 1;
            } else {
                diff.push(p.dest_rel.display().to_string());
            }
        }
        println!("  字节一致 {same}");
        println!("  不一致   {}", diff.len());
        println!("  包内没有 {}", missing.len());
        for d in diff.iter().take(10) {
            eprintln!("  不一致 {d}");
        }
        if !diff.is_empty() {
            return ExitCode::from(1);
        }
    }

    ExitCode::from(0)
}
